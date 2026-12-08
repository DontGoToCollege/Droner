using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using static Droner.Platform.Native;

namespace Droner.Platform;

public sealed record WinInfo(IntPtr Hwnd, string Exe, string Class, string Title, uint Pid)
{
    public static readonly WinInfo None = new(IntPtr.Zero, "", "", "", 0);
}

/// <summary>Everything about top-level windows: who they are, where they are, and bringing them forward.</summary>
public static partial class Win
{
    static readonly uint ourPid = (uint)Environment.ProcessId;
    static readonly Dictionary<uint, (string exe, long at)> exeCache = new();

    public static WinInfo Info(IntPtr h)
    {
        if (h == IntPtr.Zero) return WinInfo.None;
        GetWindowThreadProcessId(h, out var pid);
        return new WinInfo(h, ExeOf(pid), ClassOf(h), TitleOf(h), pid);
    }

    public static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, sb.Capacity); return sb.ToString(); }

    public static string TitleOf(IntPtr h)
    {
        int n = GetWindowTextLength(h);
        if (n <= 0) return "";
        var sb = new StringBuilder(n + 1); GetWindowText(h, sb, sb.Capacity); return sb.ToString();
    }

    public static string ExeOf(uint pid)
    {
        long now = Environment.TickCount64;
        lock (exeCache)
            if (exeCache.TryGetValue(pid, out var c) && now - c.at < 30_000) return c.exe;
        string exe;
        try { exe = Process.GetProcessById((int)pid).ProcessName + ".exe"; } catch { exe = ""; }
        lock (exeCache) exeCache[pid] = (exe, now);
        return exe;
    }

    public static bool IsOurs(IntPtr h) { GetWindowThreadProcessId(h, out var pid); return pid == ourPid; }

    public static IntPtr RootAt(int x, int y) => GetAncestor(WindowFromPoint(new POINT(x, y)), GA_ROOT);

    public static IntPtr Foreground() => GetForegroundWindow();

    public static IntPtr RootOwner(IntPtr h) => GetAncestor(h, GA_ROOTOWNER);

    /// <summary>Visible bounds in physical pixels (without the invisible resize border Windows 10 adds).</summary>
    public static RECT Bounds(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT r, System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0 && r.Width > 0) return r;
        GetWindowRect(h, out r);
        return r;
    }

    public static int DpiOf(IntPtr h) { var d = (int)GetDpiForWindow(h); return d > 0 ? d : 96; }

    public static double ScaleAt(int x, int y)
    {
        var mon = MonitorFromPoint(new POINT(x, y), 2 /* nearest */);
        return GetDpiForMonitor(mon, 0, out var dx, out _) == 0 && dx > 0 ? dx / 96.0 : 1.0;
    }

    static bool IsCloaked(IntPtr h) => DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int v, 4) == 0 && v != 0;

    /// <summary>Visible top-level windows, topmost first (Windows lists them in z-order).</summary>
    public static List<IntPtr> TopLevel()
    {
        var list = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && !IsCloaked(h)) { var r = Bounds(h); if (r.Width > 1 && r.Height > 1) list.Add(h); }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static long ExStyle(IntPtr h) => (long)GetWindowLongPtr(h, GWL_EXSTYLE);

    public static bool Activate(IntPtr h)
    {
        if (!IsWindow(h)) return false;
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        if (GetForegroundWindow() == h) return true;
        // Windows only lets the process that got the last input change the foreground: give ourselves that input
        Input.MaskMenuKey();
        var fg = GetForegroundWindow();
        uint fgThread = GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        BringWindowToTop(h);
        SetForegroundWindow(h);
        if (attached) AttachThreadInput(me, fgThread, false);
        for (int i = 0; i < 25 && GetForegroundWindow() != h; i++) Thread.Sleep(20);
        return GetForegroundWindow() == h;
    }

    /// <summary>Strips the parts of a class name that change between runs (addresses, GUIDs, [app;;id] tags).</summary>
    public static string NormClass(string? c) => string.IsNullOrEmpty(c) ? "" : Volatile().Replace(c, "#");

    [GeneratedRegex(@"\[[^\]]*\]|\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?|[0-9a-fA-F]{5,}|\d{3,}")]
    private static partial Regex Volatile();

    public static string AppName(string? exe) =>
        string.IsNullOrEmpty(exe) ? "any app" : Capital(Path.GetFileNameWithoutExtension(exe));

    static string Capital(string s) => s.Length > 0 && char.IsLower(s[0]) ? char.ToUpperInvariant(s[0]) + s[1..] : s;
}
