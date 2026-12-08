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

    static readonly bool[] down = new bool[256];
    static HookProc? keyProc, mouseProc; // kept alive for the GC
    static readonly ManualResetEventSlim ready = new();

    public static void Start()
    {
        var t = new Thread(Loop) { IsBackground = true, Name = "Droner hooks", Priority = ThreadPriority.Highest };
        t.Start();
        ready.Wait(3000);
    }

    static void Loop()
    {
        var mod = GetModuleHandle(null);
        keyProc = KeyProc; mouseProc = MouseProc;
        var kh = SetWindowsHookEx(WH_KEYBOARD_LL, keyProc, mod, 0);
        var mh = SetWindowsHookEx(WH_MOUSE_LL, mouseProc, mod, 0);
        Installed = kh != IntPtr.Zero && mh != IntPtr.Zero;
        if (!Installed) Log.Info($"Hook install failed: {Marshal.GetLastWin32Error()}");
        ready.Set();
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(kh); UnhookWindowsHookEx(mh);
    }

    public static bool Installed { get; private set; }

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
        // Moves are by far the most common event: never do any work for them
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
