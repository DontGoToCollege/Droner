using Droner.Core;
using Droner.Platform;

namespace Droner.Engine;

public sealed class StepFailed(string message) : Exception(message);

public readonly record struct Located(IntPtr Hwnd, int X, int Y, string How);

/// <summary>
/// Finds a recorded click spot again, even when the window moved, resized, retitled, or is a popup
/// with a different class from the main app. Order: right window → UI element → image → anchored position.
/// </summary>
public static class Locator
{
    public static WinSnap Snap(IntPtr hwnd)
    {
        var info = Win.Info(hwnd);
        var r = Win.Bounds(hwnd);
        return new WinSnap { Exe = info.Exe, Class = info.Class, Title = info.Title, Left = r.Left, Top = r.Top, Width = r.Width, Height = r.Height, Dpi = Win.DpiOf(hwnd) };
    }

    /// <summary>Windows blocks input into administrator windows from a normal process: say so instead of failing silently.</summary>
    public static void CheckElevation(IntPtr h)
    {
        var w = Win.Info(h);
        if (!Win.SelfElevated && Win.IsElevated(w.Pid))
            throw new StepFailed($"{Win.AppName(w.Exe)} is running as administrator, so Windows won't let Droner control it. Run Droner as administrator to automate it.");
    }

    /// <summary>Same program and same (normalized) window type; a matching title wins ties, then the topmost.</summary>
    public static IntPtr FindWindow(WinSnap s, int timeoutMs, CancellationToken ct)
    {
        string cls = Win.NormClass(s.Class);
        var until = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            IntPtr best = IntPtr.Zero; int bestScore = -1;
            foreach (var h in Win.TopLevel())
            {
                if (Win.IsOurs(h)) continue;
                var w = Win.Info(h);
                if (!string.Equals(w.Exe, s.Exe, StringComparison.OrdinalIgnoreCase)) continue;
                if (cls.Length > 0 && Win.NormClass(w.Class) != cls) continue;
                int score = w.Title == s.Title ? 2 : (s.Title.Length > 0 && w.Title.Length > 0 && (w.Title.Contains(s.Title) || s.Title.Contains(w.Title))) ? 1 : 0;
                if (score > bestScore) { best = h; bestScore = score; } // z-order: first seen = topmost
            }
            if (best != IntPtr.Zero && Native.IsIconic(best))
            {
                // a minimized window's bounds are off-screen, so nothing could be located in it
                Native.ShowWindow(best, Native.SW_RESTORE);
                for (int i = 0; i < 25 && Native.IsIconic(best); i++) { ct.WaitHandle.WaitOne(20); ct.ThrowIfCancellationRequested(); }
            }
            if (best != IntPtr.Zero || Environment.TickCount64 >= until) return best;
            ct.WaitHandle.WaitOne(60);
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>Finds a window by a name typed in a script: "app.exe" or part of the title.</summary>
    public static IntPtr FindByName(string name, int timeoutMs, CancellationToken ct)
    {
        var m = WindowMatch.FromName(name);
        var until = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            foreach (var h in Win.TopLevel())
                if (!Win.IsOurs(h) && Win.TitleOf(h).Length > 0 && m.Matches(Win.Info(h))) return h;
            if (Environment.TickCount64 >= until) return IntPtr.Zero;
            ct.WaitHandle.WaitOne(60);
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Maps a recorded offset to a resized window. Near an edge (outer third) the distance to that edge is kept,
    /// because toolbars and panels stick to edges; in the middle the position scales with the window.
    /// </summary>
    public static int Axis(int offset, int size0, int size1)
    {
        if (size0 <= 0 || size0 == size1) return offset;
        int fromEnd = size0 - offset, v;
        if (offset <= size0 / 3) v = offset;
        else if (fromEnd <= size0 / 3) v = size1 - fromEnd;
        else v = (int)Math.Round(offset * (double)size1 / size0);
        return Math.Clamp(v, 0, Math.Max(0, size1 - 1));
    }

    public static (int X, int Y) Predict(Target t, Native.RECT now, int dpiNow)
    {
        var w = t.Window;
        double k = w.Dpi > 0 ? dpiNow / (double)w.Dpi : 1;
        int ox = (int)Math.Round((t.X - w.Left) * k), oy = (int)Math.Round((t.Y - w.Top) * k);
        int w0 = (int)Math.Round(w.Width * k), h0 = (int)Math.Round(w.Height * k);
        return (now.Left + Axis(ox, w0, now.Width), now.Top + Axis(oy, h0, now.Height));
    }

    public static Located Resolve(Target t, int timeoutMs, CancellationToken ct)
    {
        var hwnd = FindWindow(t.Window, timeoutMs, ct);
        if (hwnd == IntPtr.Zero)
            throw new StepFailed($"The {t.Window.Describe()} window didn't appear within {timeoutMs / 1000.0:0.#} s.");
        var r = Win.Bounds(hwnd);
        int dpi = Win.DpiOf(hwnd);
        var (px, py) = Predict(t, r, dpi);
        double k = t.Window.Dpi > 0 ? dpi / (double)t.Window.Dpi : 1;

        // 1. The UI element, if it's identifiable
        var e = t.Element;
        if (Uia.Useful(e, r.Width * r.Height))
        {
            var here = Uia.At(px, py);
            if (here != null && Uia.Same(here, e!)) return new(hwnd, px, py, "element");
            var rect = Uia.Find(hwnd, e!, px, py, 1500);
            if (rect is { } er)
                return new(hwnd, (int)(er.Left + er.Width * e!.FracX), (int)(er.Top + er.Height * e.FracY), "element (moved)");
        }

        // 2. The image around the click: right where we expect it, then nearby, then anywhere in the window
        var img = Pixels.Decode(t.Image);
        if (img != null && Pixels.HasDetail(img) && k > 0.9 && k < 1.1)
        {
            const double good = 20;
            int half = img.W / 2;
            var exact = Pixels.Capture(px - half, py - half, img.W, img.H);
            if (Pixels.Score(exact, img, 0, 0) <= good) return new(hwnd, px, py, "image");
            int rad = (int)(220 * k);
            var near = Clip(r, px - rad, py - rad, px + rad, py + rad);
            if (near.Width > img.W && near.Height > img.H)
            {
                var hay = Pixels.Capture(near.Left, near.Top, near.Width, near.Height);
                var (fx, fy, s) = Pixels.Find(hay, img, 1);
                if (s <= good) return new(hwnd, near.Left + fx + half, near.Top + fy + half, "image (moved)");
            }
            if (r.Width * r.Height <= 4_000_000)
            {
                var hay = Pixels.Capture(r.Left, r.Top, r.Width, r.Height);
                var (fx, fy, s) = Pixels.Find(hay, img, 2);
                if (s <= good) return new(hwnd, r.Left + fx + half, r.Top + fy + half, "image (searched)");
            }
        }

        // 3. Where it should be, given how the window moved and resized
        return new(hwnd, px, py, "position");
    }

    static Native.RECT Clip(Native.RECT r, int l, int t, int rr, int b) =>
        new() { Left = Math.Max(r.Left, l), Top = Math.Max(r.Top, t), Right = Math.Min(r.Right, rr), Bottom = Math.Min(r.Bottom, b) };

    /// <summary>Before typing: the recorded window (same program and type) must be in front.</summary>
    public static void EnsureFront(WinSnap s, int timeoutMs, CancellationToken ct)
    {
        if (IsMatch(Win.Foreground(), s)) { CheckElevation(Win.Foreground()); return; }
        var h = FindWindow(s, timeoutMs, ct);
        if (h == IntPtr.Zero) throw new StepFailed($"The {s.Describe()} window wasn't open, so Droner didn't type anything.");
        CheckElevation(h);
        Win.Activate(h);
        for (int i = 0; i < 25 && !IsMatch(Win.Foreground(), s); i++) { ct.WaitHandle.WaitOne(20); ct.ThrowIfCancellationRequested(); }
        if (!IsMatch(Win.Foreground(), s)) throw new StepFailed($"Couldn't bring {s.Describe()} to the front, so Droner didn't type anything.");
    }

    static bool IsMatch(IntPtr h, WinSnap s)
    {
        if (h == IntPtr.Zero) return false;
        var w = Win.Info(h);
        return string.Equals(w.Exe, s.Exe, StringComparison.OrdinalIgnoreCase) && Win.NormClass(w.Class) == Win.NormClass(s.Class);
    }
}
