using Droner.Core;
using Droner.Platform;

namespace Droner.Engine;

/// <summary>
/// Watches the hooks for hotkeys and radial-menu triggers, matches them to the window in front, and runs them.
/// Also hosts the editor's key capture and the window picker, which need the hooks too.
/// </summary>
public static class Triggers
{
    sealed record Entry(KeyCombo Keys, WindowMatch? Target, HotkeyDef? Hotkey, RadialDef? Radial);

    static volatile Entry[] entries = [];
    static int stopVk = 0x13;
    public static volatile bool Paused;

    /// <summary>Runs on the UI thread (set by the app).</summary>
    public static Action<Action> Ui = a => a();

    // Radial menu state (read by the overlay)
    public sealed record RadialOpen(RadialDef Menu, int Cx, int Cy, double Scale, int TriggerVk, long At);
    public static volatile RadialOpen? Radial;
    public static Action<RadialOpen>? ShowRadial;
    public static Action? HideRadial;

    /// <summary>When set, the next key combo or mouse button goes here instead of triggering anything.</summary>
    public static volatile Action<KeyCombo>? Capture;
    /// <summary>When set, the next left click picks the window under it (IntPtr.Zero = cancelled).</summary>
    public static volatile Action<IntPtr>? Picking;

    static int swallowKeyUp = -1, swallowMouseUp = -1;

    /// <summary>Forget swallowed triggers: after a missed key-up the next press would pass for auto-repeat.</summary>
    public static void Forget() => swallowKeyUp = swallowMouseUp = -1;

    public static void Rebuild(Library lib)
    {
        var list = new List<Entry>();
        foreach (var h in lib.Hotkeys)
            if (h.Enabled && KeyCombo.TryParse(h.Keys, out var k)) list.Add(new Entry(k, NullIfEmpty(h.Target), h, null));
        foreach (var r in lib.Radials)
            if (r.Enabled && KeyCombo.TryParse(r.Keys, out var k)) list.Add(new Entry(k, NullIfEmpty(r.Target), null, r));
        entries = [.. list];
        stopVk = KeyCombo.TryParse(lib.Settings.StopKey, out var s) ? s.Vk : 0x13;
        Paused = lib.Settings.HotkeysPaused;
    }

    static WindowMatch? NullIfEmpty(WindowMatch? m) => m == null || m.IsEmpty ? null : m;

    public static int StopVk => stopVk;

    public static bool OnKey(KeyEvent e)
    {
        if (e.Ours) return false;
        int vk = e.Vk;

        if (!e.Down)
        {
            if (vk != swallowKeyUp) return false;
            swallowKeyUp = -1;
            if (Radial is { } open && open.TriggerVk == vk) ReleaseRadial(open);
            return true;
        }
        if (vk == swallowKeyUp) return true; // auto-repeat of a held trigger

        if (Capture is { } cap && !KeyNames.IsModifier(vk))
        {
            var combo = new KeyCombo(Hooks.CurrentMods(), vk);
            swallowKeyUp = vk;
            Ui(() => cap(combo));
            return true;
        }
        if (Picking is { } pick && vk == 0x1B) { Picking = null; swallowKeyUp = vk; Ui(() => pick(IntPtr.Zero)); return true; }

        if (Radial != null && vk == 0x1B) { CloseRadial(); swallowKeyUp = vk; return true; }

        if (vk == stopVk && Player.Busy) { Player.Stop(); swallowKeyUp = vk; return true; }

        if (KeyNames.IsModifier(vk) || Paused || Recorder.Active || Picking != null) return false;
        return Fire(new KeyCombo(Hooks.CurrentMods(), vk), isMouse: false);
    }

    public static bool OnMouse(MouseEvent e)
    {
        if (e.Ours) return false;
        int vk = Hooks.ButtonVk(e);
        if (vk == 0) return false;

        if (Hooks.IsButtonUp(e))
        {
            if (vk != swallowMouseUp) return false;
            swallowMouseUp = -1;
            if (Radial is { } open && open.TriggerVk == vk) ReleaseRadial(open);
            return true;
        }

        if (Picking is { } pick && vk == 1)
        {
            var root = Win.RootAt(e.X, e.Y);
            if (Win.IsOurs(root)) return false;
            Picking = null; swallowMouseUp = vk;
            Ui(() => pick(root));
            return true;
        }

        if (Capture is { } cap && vk is 4 or 5 or 6)
        {
            var combo = new KeyCombo(Hooks.CurrentMods(), vk);
            swallowMouseUp = vk;
            Ui(() => cap(combo));
            return true;
        }

        if (Radial is { } r && vk is 1 or 2)
        {
            int hit = vk == 1 ? HitAt(r, e.X, e.Y, anyDistance: false) : -1;
            if (hit >= 0) { Select(r, hit); swallowMouseUp = vk; return true; }
            CloseRadial();
            if (hit == -1) { swallowMouseUp = vk; return true; } // hub or right-click: just close
            return false; // clicked elsewhere: close and let the click through
        }

        if (vk is 1 or 2 || Paused || Recorder.Active) return false; // plain left/right clicks are never triggers
        return Fire(new KeyCombo(Hooks.CurrentMods(), vk), isMouse: true);
    }

    static bool Fire(KeyCombo combo, bool isMouse)
    {
        var list = entries;
        Entry? best = null;
        WinInfo? fg = null, owner = null;
        foreach (var en in list)
        {
            if (en.Keys != combo) continue;
            if (en.Target != null)
            {
                if (fg == null)
                {
                    var h = Win.Foreground();
                    fg = Win.Info(h);
                    var o = Win.RootOwner(h);
                    owner = o != h ? Win.Info(o) : null;
                }
                if (!en.Target.Matches(fg) && (owner == null || !en.Target.Matches(owner))) continue;
                best = en; break; // a window-specific trigger beats an "anywhere" one
            }
            best ??= en;
        }
        if (best == null) return false;

        if (isMouse) swallowMouseUp = combo.Vk; else swallowKeyUp = combo.Vk;
        if (!isMouse && (combo.Mods.HasFlag(Mods.Win) || combo.Mods.HasFlag(Mods.Alt))) Input.MaskMenuKey();

        if (best.Radial is { } menu) OpenRadial(menu, combo.Vk);
        else if (best.Hotkey is { } hk && Store.Lib.Resolve(hk.Does) is { } action) StartOrSay(action);
        return true;
    }

    // ---------- Radial menus ----------

    static void OpenRadial(RadialDef menu, int vk)
    {
        var (x, y) = Input.CursorPos();
        var open = new RadialOpen(menu, x, y, Win.ScaleAt(x, y), vk, Environment.TickCount64);
        Radial = open;
        Ui(() => ShowRadial?.Invoke(open));
    }

    public static int HitAt(RadialOpen r, int x, int y, bool anyDistance) =>
        RadialLayout.Hit(r.Menu, (x - r.Cx) / r.Scale, (y - r.Cy) / r.Scale, anyDistance);

    /// <summary>Trigger released: pick the slice under the cursor; a quick tap leaves the wheel open for a click.</summary>
    static void ReleaseRadial(RadialOpen r)
    {
        var (x, y) = Input.CursorPos();
        int hit = HitAt(r, x, y, anyDistance: true);
        if (hit >= 0) Select(r, hit);
        else if (Environment.TickCount64 - r.At > 350) CloseRadial();
    }

    static void Select(RadialOpen r, int index)
    {
        CloseRadial();
        if (index < r.Menu.Slices.Count && Store.Lib.Resolve(r.Menu.Slices[index].Does) is { } action)
            StartOrSay(action);
    }

    // the key is swallowed either way, so say why nothing happened
    static void StartOrSay(ActionDef action)
    {
        if (!Player.Start(action)) Player.Say($"Something is already playing. Press {KeyNames.Name(StopVk)} to stop it.", true);
    }

    public static void CloseRadial()
    {
        Radial = null;
        Ui(() => HideRadial?.Invoke());
    }
}
