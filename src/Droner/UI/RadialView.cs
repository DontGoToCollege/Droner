using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Droner.Core;
using Droner.Engine;
using Droner.Platform;

namespace Droner.UI;

/// <summary>Draws a radial menu. Used for the live preview in the editor and for the real overlay.</summary>
public sealed class RadialView : FrameworkElement
{
    RadialDef? menu;
    int hover = -2;

    public RadialDef? Menu { get => menu; set { menu = value; InvalidateVisual(); } }
    public int Hover { get => hover; set { if (hover != value) { hover = value; InvalidateVisual(); } } }
    /// <summary>Shrink to fit the control (previews); the overlay draws at real size.</summary>
    public bool FitToSize { get; set; }

    static readonly Brush Base = Frozen(new SolidColorBrush(Color.FromArgb(235, 30, 32, 42)));
    static readonly Brush HoverFill = Frozen(new SolidColorBrush(Color.FromRgb(77, 163, 255)));
    static readonly Brush HubFill = Frozen(new SolidColorBrush(Color.FromArgb(245, 46, 49, 64)));
    static readonly Brush HubEmpty = Frozen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)));
    static readonly Brush TextBrush = Frozen(new SolidColorBrush(Color.FromRgb(240, 242, 248)));
    static readonly Pen Line = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.5));
    static readonly Pen Rim = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 2));
    static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Dictionary<string, ImageSource?> images = new();

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    protected override void OnRender(DrawingContext dc)
    {
        var d = menu;
        if (d == null) return;
        double outer = RadialLayout.Outer(d), hub = RadialLayout.HubRadius(d);
        double scale = FitToSize ? Math.Min(1, Math.Min(ActualWidth, ActualHeight) / (2 * outer + 8)) : 1;
        dc.PushTransform(new TranslateTransform(ActualWidth / 2, ActualHeight / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var origin = new Point(0, 0);
        int n = d.Slices.Count;
        double inner = hub > 0 ? hub + 3 : 0;
        dc.DrawEllipse(Base, Rim, origin, outer, outer);

        if (n == 0)
        {
            DrawText(dc, "No slices yet", new Point(0, (outer + inner) / 2), outer, 1, dip, 13);
        }
        for (int i = 0; i < n; i++)
        {
            double a0 = RadialLayout.Start(d, i), sweep = RadialLayout.SliceAngle(d);
            if (i == hover) dc.DrawGeometry(HoverFill, null, Sector(inner, outer, a0, sweep));
            if (n > 1)
            {
                var (cx, cy) = Polar(inner, a0); var (ox, oy) = Polar(outer, a0);
                dc.DrawLine(Line, new Point(cx, cy), new Point(ox, oy));
            }
            double mid = (inner + outer) / 2, am = a0 + sweep / 2;
            double chord = n == 1 ? outer : 2 * mid * Math.Sin(Math.Min(Math.PI / 2, sweep * Math.PI / 360));
            double width = Math.Max(30, Math.Min((outer - inner) * 0.95, chord * 0.85));
            var (lx, ly) = Polar(n == 1 ? 0 : mid, am);
            if (n == 1) ly = (inner + outer) / 2;
            DrawText(dc, d.Slices[i].Label.Length > 0 ? d.Slices[i].Label : $"Slice {i + 1}", new Point(lx, ly), width, 3, dip, outer > 160 ? 14 : 13);
        }

        if (hub > 0)
        {
            switch (d.Hub)
            {
                case HubStyle.Empty:
                    dc.DrawEllipse(HubEmpty, Rim, origin, hub, hub);
                    break;
                case HubStyle.Image when LoadImage(d.HubImage) is { } img:
                    dc.PushClip(new EllipseGeometry(origin, hub, hub));
                    dc.DrawImage(img, new Rect(-hub, -hub, hub * 2, hub * 2));
                    dc.Pop();
                    dc.DrawEllipse(null, Rim, origin, hub, hub);
                    break;
                default:
                    dc.DrawEllipse(hover == -1 ? HoverFill : HubFill, Rim, origin, hub, hub);
                    if (d.Hub == HubStyle.Text && d.HubText.Length > 0) DrawText(dc, d.HubText, origin, hub * 1.7, 2, dip, Math.Max(10, Math.Min(16, hub / 2.2)));
                    break;
            }
        }
        dc.Pop(); dc.Pop();
    }

    static void DrawText(DrawingContext dc, string text, Point center, double maxWidth, int lines, double dip, double size)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, TextBrush, dip)
        { MaxTextWidth = maxWidth, MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        dc.DrawText(ft, new Point(center.X - maxWidth / 2, center.Y - ft.Height / 2));
    }

    static ImageSource? LoadImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        lock (images)
        {
            if (images.TryGetValue(path, out var cached)) return cached;
            ImageSource? img = null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit(); b.UriSource = new Uri(path); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 256; b.EndInit(); b.Freeze();
                img = b;
            }
            catch { }
            images[path] = img;
            return img;
        }
    }

    static (double, double) Polar(double r, double deg) { double a = deg * Math.PI / 180; return (r * Math.Cos(a), r * Math.Sin(a)); }

    static Geometry Sector(double r0, double r1, double a0, double sweep)
    {
        if (sweep >= 359.9)
        {
            var ring = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(), r1, r1), new EllipseGeometry(new Point(), r0, r0));
            ring.Freeze();
            return ring;
        }
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            Point P(double r, double a) { var (x, y) = Polar(r, a); return new Point(x, y); }
            c.BeginFigure(P(r0, a0), true, true);
            c.LineTo(P(r1, a0), true, false);
            c.ArcTo(P(r1, a0 + sweep), new Size(r1, r1), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            c.LineTo(P(r0, a0 + sweep), true, false);
            if (r0 > 0) c.ArcTo(P(r0, a0), new Size(r0, r0), 0, sweep > 180, SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>Helpers for small topmost windows that must never take focus away from the app being automated.</summary>
static class Overlay
{
    public static void NoActivate(Window w, bool clickThrough)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        long ex = Win.ExStyle(h) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        if (clickThrough) ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED;
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (IntPtr)ex);
    }

    public static Window Make(bool clickThrough)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize,
            Width = 10, Height = 10, Left = -10000, Top = -10000,
        };
        NoActivate(w, clickThrough);
        return w;
    }

    /// <summary>Places the window in physical pixels (DPI-correct on any monitor).</summary>
    public static void Place(Window w, int x, int y, int width, int height)
    {
        var h = new WindowInteropHelper(w).Handle;
        Native.SetWindowPos(h, new IntPtr(-1) /* topmost */, x, y, width, height, Native.SWP_NOACTIVATE);
    }
}

/// <summary>The radial menu shown at the cursor while its trigger is held.</summary>
public sealed class RadialOverlay
{
    readonly Window window = Overlay.Make(clickThrough: true);
    readonly RadialView view = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    Triggers.RadialOpen? open;

    public RadialOverlay()
    {
        window.Content = view;
        timer.Tick += (_, _) =>
        {
            if (open == null) return;
            var (x, y) = Input.CursorPos();
            view.Hover = Triggers.HitAt(open, x, y, anyDistance: true);
        };
    }

    public void Open(Triggers.RadialOpen r)
    {
        open = r;
        view.Menu = r.Menu;
        view.Hover = -2;
        double size = 2 * (RadialLayout.Outer(r.Menu) + 6);
        int px = (int)Math.Ceiling(size * r.Scale);
        window.Width = window.Height = size;
        if (!window.IsVisible) window.Show();
        Overlay.Place(window, r.Cx - px / 2, r.Cy - px / 2, px, px);
        // Moving onto a monitor with another DPI makes WPF rescale once; place it again after that
        window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (open == r) Overlay.Place(window, r.Cx - px / 2, r.Cy - px / 2, px, px); });
        timer.Start();
    }

    public void Close()
    {
        open = null;
        timer.Stop();
        window.Hide();
    }
}

/// <summary>Outlines the window under the cursor while the user picks one.</summary>
public sealed class PickerOverlay
{
    readonly Window window = Overlay.Make(clickThrough: true);
    readonly System.Windows.Controls.Border frame;
    readonly System.Windows.Controls.TextBlock label;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    IntPtr last;

    public PickerOverlay()
    {
        label = new System.Windows.Controls.TextBlock { Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(8, 4, 8, 4) };
        frame = new System.Windows.Controls.Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(77, 163, 255)), BorderThickness = new Thickness(3),
            Background = new SolidColorBrush(Color.FromArgb(30, 77, 163, 255)),
            Child = new System.Windows.Controls.Border
            {
                Background = new SolidColorBrush(Color.FromArgb(230, 30, 32, 42)), CornerRadius = new CornerRadius(0, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = label,
            },
        };
        window.Content = frame;
        timer.Tick += (_, _) => Track();
    }

    void Track()
    {
        var (x, y) = Input.CursorPos();
        var h = Win.RootAt(x, y);
        if (h == last) return;
        last = h;
        if (h == IntPtr.Zero || Win.IsOurs(h)) { window.Hide(); return; }
        var r = Win.Bounds(h);
        var info = Win.Info(h);
        label.Text = $"{Win.AppName(info.Exe)}{(info.Title.Length > 0 ? " · " + ActionDef.Trim(info.Title, 40) : "")}   —   click to pick, Esc to cancel";
        if (!window.IsVisible) window.Show();
        Overlay.Place(window, r.Left, r.Top, r.Width, r.Height);
    }

    public void Start() { last = IntPtr.Zero; timer.Start(); }
    public void Stop() { timer.Stop(); window.Hide(); }
}
