using System.Runtime.InteropServices;
using Droner.Core;
using static Droner.Platform.Native;

namespace Droner.Platform;

public readonly record struct KeyEvent(int Vk, bool Down, bool Ours);
public readonly record struct MouseEvent(int Msg, int X, int Y, uint Data, bool Ours);

/// <summary>Low-level keyboard and mouse hooks on their own thread. Handlers must return fast; true swallows the event.</summary>
public static class Hooks
{
    /// <summary>Tag on every input Droner sends, so it never reacts to itself.</summary>
    public static readonly IntPtr Magic = 0x44524E52;

    public static Func<KeyEvent, bool>[] KeyHandlers = [];
    public static Func<MouseEvent, bool>[] MouseHandlers = [];
    /// <summary>The hooks were just put back: any key-up in between was missed.</summary>
    public static Action? Reinstalled;

    static readonly bool[] down = new bool[256];
    static HookProc? keyProc, mouseProc; // kept alive for the GC
    static readonly ManualResetEventSlim ready = new();
    static IntPtr kh, mh;
    static uint hookThread;
    // the last event each hook saw (mouse moves included), and the last one Raw Input saw
    static int lastKey = Environment.TickCount, lastMouse = lastKey, rawKey = lastKey, rawMouse = lastKey;
    static Timer? watchdog; // kept alive for the GC
    static IntPtr rawWindow;
    static WinEventProc? foregroundProc; // kept alive for the GC
    static bool rawKeys;
    const uint WM_REINSTALL = WM_APP + 1, WM_SYNCRAW = WM_APP + 2, WM_TESTDROP = WM_APP + 3;

    public static void Start()
    {
        var t = new Thread(Loop) { IsBackground = true, Name = "Droner hooks", Priority = ThreadPriority.Highest };
        t.Start();
        ready.Wait(3000);
        // Windows silently drops hooks after a timeout, sleep or unlock: check now and then, and put them back
        watchdog = new Timer(Watchdog, null, 5000, 5000);
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) => { if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) Reinstall(); };
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Reinstall(); };
    }

    static void Reinstall() => PostThreadMessage(hookThread, WM_REINSTALL, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Test only (--test-drop-hooks): unhook behind the watchdog's back, as Windows does to a slow hook.</summary>
    public static void TestDrop() => PostThreadMessage(hookThread, WM_TESTDROP, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Raw Input is well ahead of a hook: Windows dropped that hook.</summary>
    public static bool Dropped(int raw, int hook) => raw - hook > 2000;

    static void Watchdog(object? _)
    {
        if (!Installed) { Reinstall(); return; }
        PostThreadMessage(hookThread, WM_SYNCRAW, IntPtr.Zero, IntPtr.Zero); // in case a foreground change slipped by
        // Passive on purpose: injecting a test key would reset the idle timer and stop the PC from locking or sleeping.
        // Input that another program's hook swallowed, or typed on the secure desktop, reaches neither Raw Input nor us,
        // so it isn't mistaken for a dropped hook (GetLastInputInfo counts it, which caused needless reinstalls).
        if (!Dropped(rawKey, lastKey) && !Dropped(rawMouse, lastMouse)) return;
        // Input into an admin window never reaches our hooks: that's not a dropped hook
        GetWindowThreadProcessId(Win.Foreground(), out var pid);
        if (!Win.SelfElevated && Win.IsElevated(pid)) return;
        lastKey = lastMouse = Environment.TickCount;
        Log.Info("Windows dropped a hook; reinstalling");
        Reinstall();
    }

    static void Install()
    {
        if (kh != IntPtr.Zero) UnhookWindowsHookEx(kh);
        if (mh != IntPtr.Zero) UnhookWindowsHookEx(mh);
        var mod = GetModuleHandle(null);
        kh = SetWindowsHookEx(WH_KEYBOARD_LL, keyProc!, mod, 0);
        mh = SetWindowsHookEx(WH_MOUSE_LL, mouseProc!, mod, 0);
        Installed = kh != IntPtr.Zero && mh != IntPtr.Zero;
        if (!Installed) Log.Info($"Hook install failed: {Marshal.GetLastWin32Error()}");
    }

    static void Loop()
    {
        keyProc = KeyProc; mouseProc = MouseProc;
        hookThread = GetCurrentThreadId();
        Install();
        rawWindow = CreateWindowEx(0, "Static", "Droner raw input", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        RawInput(RAW_MOUSE, true);
        foregroundProc = (_, _, _, _, _, _, _) => SyncRawKeys();
        SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, foregroundProc, 0, 0, 0);
        SyncRawKeys();
        ready.Set();
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
        {
            if (m.message == WM_REINSTALL) { Install(); Reinstalled?.Invoke(); Log.Info($"Hooks reinstalled: {Installed}"); }
            else if (m.message == WM_TESTDROP) Log.Info($"test: hooks removed: {UnhookWindowsHookEx(kh) & UnhookWindowsHookEx(mh)}");
            else if (m.message == WM_SYNCRAW) SyncRawKeys();
            else
            {
                if (m.message == WM_INPUT) OnRaw(m.lParam);
                DispatchMessage(ref m);
            }
        }
        UnhookWindowsHookEx(kh); UnhookWindowsHookEx(mh);
    }

    // Registering for raw keyboard input stops our own keyboard hook being called while Droner is the foreground app
    // (seen on Windows 11), so only listen while another program is in front. Raw mouse input has no such effect.
    static void SyncRawKeys()
    {
        GetWindowThreadProcessId(Win.Foreground(), out var pid);
        bool want = pid != Environment.ProcessId;
        if (want == rawKeys) return;
        rawKeys = want;
        RawInput(RAW_KEYBOARD, want);
    }

    static void RawInput(ushort usage, bool on)
    {
        var d = new RAWINPUTDEVICE { usUsagePage = 1, usUsage = usage, dwFlags = on ? RIDEV_INPUTSINK : RIDEV_REMOVE, hwndTarget = on ? rawWindow : IntPtr.Zero };
        if (!RegisterRawInputDevices(ref d, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>())) Log.Info($"Raw input registration failed: {Marshal.GetLastWin32Error()}");
    }

    static void OnRaw(IntPtr handle)
    {
        uint size = (uint)Marshal.SizeOf<RAWINPUT>();
        if (GetRawInputData(handle, RID_INPUT, out var r, ref size, RAWINPUT.HeaderSize) == uint.MaxValue) return;
        // empty reports and the placeholder key of an escape sequence never reach a hook
        if (r.type == RIM_TYPEKEYBOARD) { if (r.vkey != 0xFF) rawKey = Environment.TickCount; }
        else if (r.type == RIM_TYPEMOUSE && (r.buttons != 0 || r.dx != 0 || r.dy != 0)) rawMouse = Environment.TickCount;
    }

    public static volatile bool Installed;

    /// <summary>Modifiers the user is physically holding (Droner's own input doesn't count).</summary>
    public static Mods CurrentMods()
    {
        var m = Mods.None;
        if (Held(0xA2, 0xA3, 0x11)) m |= Mods.Ctrl;
        if (Held(0xA4, 0xA5, 0x12)) m |= Mods.Alt;
        if (Held(0xA0, 0xA1, 0x10)) m |= Mods.Shift;
        if (Held(0x5B, 0x5C)) m |= Mods.Win;
        return m;
    }

    static bool Held(params int[] vks)
    {
        foreach (var vk in vks)
        {
            if (!down[vk]) continue;
            // A key-up can be missed (e.g. while an admin window has focus), so double-check with Windows
            if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
            down[vk] = false;
        }
        return false;
    }

    static IntPtr KeyProc(int n, IntPtr w, IntPtr l)
    {
        if (n >= 0)
        {
            lastKey = Environment.TickCount;
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
            int msg = (int)w;
            bool isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool ours = k.dwExtraInfo == Magic;
            int vk = (int)(k.vkCode & 0xFF);
            if (!ours) down[vk] = isDown;
            var e = new KeyEvent(vk, isDown, ours);
            try { foreach (var h in KeyHandlers) if (h(e)) return 1; }
            catch (Exception ex) { Log.Error("key hook", ex); }
        }
        return CallNextHookEx(IntPtr.Zero, n, w, l);
    }

    static IntPtr MouseProc(int n, IntPtr w, IntPtr l)
    {
        if (n >= 0) lastMouse = Environment.TickCount;
        // Moves are by far the most common event: never do any more work for them
        if (n >= 0 && (int)w != WM_MOUSEMOVE)
        {
            var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(l);
            var e = new MouseEvent((int)w, m.pt.X, m.pt.Y, m.mouseData, m.dwExtraInfo == Magic);
            try { foreach (var h in MouseHandlers) if (h(e)) return 1; }
            catch (Exception ex) { Log.Error("mouse hook", ex); }
        }
        return CallNextHookEx(IntPtr.Zero, n, w, l);
    }

    /// <summary>The mouse button (as a virtual key) a button message is about, or 0.</summary>
    public static int ButtonVk(in MouseEvent e) => e.Msg switch
    {
        WM_LBUTTONDOWN or WM_LBUTTONUP => 1,
        WM_RBUTTONDOWN or WM_RBUTTONUP => 2,
        WM_MBUTTONDOWN or WM_MBUTTONUP => 4,
        WM_XBUTTONDOWN or WM_XBUTTONUP => (e.Data >> 16) == 1 ? 5 : 6,
        _ => 0,
    };

    public static bool IsButtonDown(in MouseEvent e) => e.Msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN;
    public static bool IsButtonUp(in MouseEvent e) => e.Msg is WM_LBUTTONUP or WM_RBUTTONUP or WM_MBUTTONUP or WM_XBUTTONUP;
}
