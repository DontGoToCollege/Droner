using System.Text;
using Droner.Core;
using Droner.Platform;
using static Droner.Platform.Native;

namespace Droner.Engine;

/// <summary>Spots Win or Alt tapped on its own: down, then up, with nothing else in between.</summary>
public sealed class ModTap
{
    public int Held { get; private set; }
    bool clean;

    public void Spoil() => clean = false;

    /// <summary>Returns the key that was just tapped, or 0. otherHeld: another modifier or a mouse button is down.</summary>
    public int Key(int vk, bool down, bool otherHeld)
    {
        if (!down)
        {
            if (vk != Held) return 0;
            Held = 0;
            return clean ? vk : 0;
        }
        if (vk == Held) return 0; // auto-repeat
        if (vk is 0x5B or 0x5C or 0x12 or 0xA4 or 0xA5 && !otherHeld) { Held = vk; clean = true; }
        else clean = false;
        return 0;
    }
}

/// <summary>Turns the user's real clicks and keys into steps. Runs inside the hook: anything slow is queued.</summary>
public static class Recorder
{
    public static volatile bool Active;
    public static event Action? StopRequested;
    public static event Action<int>? StepAdded;

    static readonly List<Step> steps = [];
    static readonly List<Task> pending = [];
    static long lastTick;
    static int stopVk = 0x13;

    record Down(int Vk, int X, int Y, long Tick, Target Target, Mods Mods);
    static Down? down;

    static ModTap tap = new();
    static readonly int[] modsAndButtons = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C, 1, 2, 4, 5, 6];
    static WinSnap? menuIn; // after an Alt tap: letters in this window are menu shortcuts, not text
    static long menuTick;
    static int moves; // counts input that may move the keyboard focus
    static Task check = Task.CompletedTask; // the running look at the focused box

    public static void Start(int stopKeyVk)
    {
        lock (steps) { steps.Clear(); pending.Clear(); down = null; }
        tap = new(); menuIn = null;
        stopVk = stopKeyVk;
        // Run the hook's code paths once here, so the first recorded click isn't slowed by JIT and the hook isn't dropped
        var fg = Win.Foreground();
        _ = Locator.Snap(fg); _ = Pixels.Encode(Pixels.Capture(0, 0, Pixels.Snip, Pixels.Snip));
        _ = CharOf(0x41, false, fg); _ = new KeyCombo(Hooks.CurrentMods(), 0x41).ToString();
        _ = Task.Run(Uia.FocusedIsPassword); // the first UI Automation call is the slow one
        lastTick = Environment.TickCount64;
        Active = true;
    }

    public static List<Step> Stop()
    {
        Active = false;
        Task[] waits;
        lock (steps) waits = [.. pending];
        Task.WaitAll(waits, 3000); // element lookups still running
        lock (steps) { Seal(steps); return [.. steps]; }
    }

    /// <summary>
    /// Encrypts what was typed into a password field: the focused box said so or never got checked, or a password
    /// field was the last thing clicked (and no Tab, Enter or shortcut since). Typing straight after clicking an
    /// ordinary text box needs no check: Tab or Enter can come before a slow one is done.
    /// </summary>
    public static void Seal(IEnumerable<Step> recorded)
    {
        bool clicked = false, plain = false; // a password box was clicked / the step before was a click in an ordinary one
        foreach (var s in recorded)
        {
            switch (s)
            {
                case ClickStep c: clicked = c.At.Element?.IsPassword == true; break;
                case KeysStep k when k.Keys is not ("Backspace" or "Delete" or "Left" or "Right" or "Home" or "End"): clicked = false; break;
                case TypeStep t when t.Secret == null && (clicked || t.Password || !(t.Normal || plain)): t.Hide(); break;
            }
            plain = s is ClickStep { At.Element: { IsPassword: false, ControlType: "text box" } };
        }
    }

    /// <summary>
    /// Asks, off the hook thread, whether the text is going into a password field. The step's first look must say it
    /// isn't, before anything could have moved the focus: otherwise the text is hidden, even if Enter came at once.
    /// </summary>
    static void CheckPassword(TypeStep t, bool first)
    {
        if (!first && !check.IsCompleted) return; // one look at a time is enough
        int at = moves;
        check = Task.Run(() =>
        {
            long began = Environment.TickCount64;
            bool password = Uia.FocusedIsPassword();
            bool sure = at == moves; // otherwise the focus may have left before we looked: no verdict, so Seal decides
            if (sure && password) t.Password = true;
            else if (sure && first) t.Normal = true;
            if (first) Log.Info($"Typing check: password={password} sure={sure} after {Environment.TickCount64 - began} ms");
        });
        lock (steps) pending.Add(check);
    }

    /// <summary>The wait between pressing Record and the first action isn't part of the recording.</summary>
    public static int Pause(int stepsSoFar, long gap) => stepsSoFar == 0 ? 0 : (int)Math.Clamp(gap, 0, 3000);

    static int TakeDelay(long tick)
    {
        int count;
        lock (steps) count = steps.Count;
        var d = Pause(count, tick - lastTick);
        lastTick = tick;
        return d;
    }

    static void Add(Step s) { lock (steps) steps.Add(s); StepAdded?.Invoke(steps.Count); }
    static Step? Last { get { lock (steps) return steps.Count > 0 ? steps[^1] : null; } }

    static IntPtr lastSnapHwnd; static WinSnap? lastSnap; static long lastSnapAt;
    static WinSnap SnapOf(IntPtr h)
    {
        long now = Environment.TickCount64;
        if (h == lastSnapHwnd && lastSnap != null && now - lastSnapAt < 2000) return lastSnap;
        lastSnapHwnd = h; lastSnapAt = now;
        return lastSnap = Locator.Snap(h);
    }

    public static bool OnKey(KeyEvent e)
    {
        if (!Active || e.Ours) return false;
        if (e.Vk == stopVk) { if (e.Down) StopRequested?.Invoke(); return true; }
        // Not Hooks.CurrentMods() here: Windows doesn't count the key being handled as down yet
        bool other = false;
        foreach (var vk in modsAndButtons)
            if (vk != e.Vk && (GetAsyncKeyState(vk) & 0x8000) != 0) { other = true; break; }
        int tapped = tap.Key(e.Vk, e.Down, other);
        if (tapped != 0) Tapped(tapped);
        if (!e.Down || KeyNames.IsModifier(e.Vk)) return false;

        long now = Environment.TickCount64;
        var mods = Hooks.CurrentMods();
        if (e.Vk is 0x09 or 0x0D or 0x1B || (mods & (Mods.Ctrl | Mods.Alt | Mods.Win)) != 0) moves++;
        var fg = Win.Foreground();
        if (Win.IsOurs(fg)) return false;
        var win = SnapOf(fg);

        // The menu stays open until Enter or Esc, another window, a click (see OnMouse) or a long pause
        bool inMenu = menuIn != null && SameWin(menuIn, win) && now - menuTick < 5000;
        if (inMenu && e.Vk is not (0x0D or 0x1B)) menuTick = now;
        else menuIn = null;

        if ((mods & (Mods.Ctrl | Mods.Alt | Mods.Win)) == 0 && !inMenu)
        {
            var ch = CharOf(e.Vk, mods.HasFlag(Mods.Shift), fg);
            if (ch != null)
            {
                if (Last is TypeStep t && SameWin(t.In, win) && now - lastTick < 1500) // a longer pause may be something the app needed
                { t.Text += ch; lastTick = now; CheckPassword(t, false); }
                else
                {
                    var typed = new TypeStep { Text = ch, In = win, Delay = TakeDelay(now) };
                    CheckPassword(typed, true);
                    Add(typed);
                }
                return false;
            }
        }
        AddKeys(new KeyCombo(mods, e.Vk).ToString(), win, now);
        return false;
    }

    static void AddKeys(string keys, WinSnap? win, long now)
    {
        if (Last is KeysStep k && k.Keys == keys && (win == null ? k.In == null : SameWin(k.In, win)) && now - lastTick < 1500) { k.Repeat++; lastTick = now; }
        else Add(new KeysStep { Keys = keys, In = win, Delay = TakeDelay(now) });
    }

    static void Tapped(int vk)
    {
        long now = Environment.TickCount64;
        moves++;
        if (vk is 0x5B or 0x5C) { menuIn = null; AddKeys("Win", null, now); return; } // works from anywhere
        var fg = Win.Foreground();
        if (Win.IsOurs(fg)) return;
        var win = SnapOf(fg);
        menuIn = menuIn == null ? win : null; // a second tap closes the menu
        menuTick = now;
        AddKeys("Alt", win, now);
    }

    static bool SameWin(WinSnap? a, WinSnap b) => a != null && a.Exe == b.Exe && Win.NormClass(a.Class) == Win.NormClass(b.Class);

    static readonly byte[] keyState = new byte[256];
    static string? CharOf(int vk, bool shift, IntPtr fg)
    {
        if (vk is 0x0D or 0x09 or 0x08 or 0x1B or 0x2E || vk is >= 0x21 and <= 0x28 || vk is >= 0x70 and <= 0x87) return null; // keys, not text
        Array.Clear(keyState);
        if (shift) keyState[0x10] = 0x80;
        if ((GetKeyState(0x14) & 1) != 0) keyState[0x14] = 1;
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(fg, out _));
        var sb = new StringBuilder(8);
        // flag 4: don't disturb the keyboard state (dead keys) of the app being typed into
        int n = ToUnicodeEx((uint)vk, MapVirtualKey((uint)vk, 0), keyState, sb, sb.Capacity, 4, layout);
        if (n <= 0) return null;
        var s = sb.ToString(0, n);
        return s.All(c => !char.IsControl(c)) ? s : null;
    }

    public static bool OnMouse(MouseEvent e)
    {
        if (!Active || e.Ours) return false;
        tap.Spoil(); menuIn = null;
        long now = Environment.TickCount64;
        var root = Win.RootAt(e.X, e.Y);
        if (Win.IsOurs(root)) return false;
        int vk = Hooks.ButtonVk(e);
        if (Hooks.IsButtonDown(e)) moves++;

        if (e.Msg is WM_MOUSEWHEEL or WM_MOUSEHWHEEL)
        {
            int delta = (short)(e.Data >> 16);
            bool horiz = e.Msg == WM_MOUSEHWHEEL;
            var mods = Hooks.CurrentMods();
            if (Last is ScrollStep s && s.Mods == mods && s.Horizontal == horiz && Math.Sign(s.Delta) == Math.Sign(delta) && now - lastTick < 700 && s.At.Window.Exe == Win.Info(root).Exe)
            { s.Delta += delta; lastTick = now; }
            else Add(new ScrollStep { Mods = mods, Delta = delta, Horizontal = horiz, At = new Target { Window = SnapOf(root), X = e.X, Y = e.Y }, Delay = TakeDelay(now) });
            return false;
        }

        if (vk is 5 or 6) // back / forward buttons act like keys
        {
            if (Hooks.IsButtonDown(e)) Add(new KeysStep { Keys = KeyNames.Name(vk), In = SnapOf(root), Delay = TakeDelay(now) });
            return false;
        }

        if (Hooks.IsButtonDown(e) && vk is 1 or 2 or 4)
        {
            var t = new Target { Window = Locator.Snap(root), X = e.X, Y = e.Y };
            int half = Pixels.Snip / 2;
            t.Image = Pixels.Encode(Pixels.Capture(e.X - half, e.Y - half, Pixels.Snip, Pixels.Snip));
            // Ask UI Automation what's under the cursor right away, before the click changes the screen
            var task = Task.Run(() => t.Element = Uia.At(e.X, e.Y));
            lock (steps) pending.Add(task);
            down = new Down(vk, e.X, e.Y, now, t, Hooks.CurrentMods());
            return false;
        }

        if (Hooks.IsButtonUp(e) && down != null && down.Vk == vk)
        {
            var d = down; down = null;
            var button = vk switch { 2 => MouseButton.Right, 4 => MouseButton.Middle, _ => MouseButton.Left };
            int dx = e.X - d.X, dy = e.Y - d.Y;
            if (dx * dx + dy * dy > 36)
            {
                Add(new DragStep { Button = button, From = d.Target, Mods = d.Mods, Dx = dx, Dy = dy, Delay = TakeDelay(d.Tick) });
                return false;
            }
            if (Last is ClickStep c && c.Button == button && c.Count == 1 && c.Mods == d.Mods && d.Tick - lastTick < GetDoubleClickTime() &&
                Math.Abs(c.At.X - d.X) < 5 && Math.Abs(c.At.Y - d.Y) < 5)
            { c.Count = 2; lastTick = now; return false; }
            Add(new ClickStep { Button = button, Mods = d.Mods, At = d.Target, Delay = TakeDelay(d.Tick) });
            lastTick = now;
        }
        return false;
    }
}
