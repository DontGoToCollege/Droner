using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Droner.Core;
using Droner.Platform;
using Droner.UI;

namespace Droner;

/// <summary>`Droner.exe --snapshot [folder]`: renders each page with sample data to PNGs, off-screen and without focus.</summary>
public static class Snapshot
{
    public static void Run(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals("--snapshot", StringComparison.OrdinalIgnoreCase));
        var dir = i + 1 < args.Length ? args[i + 1] : Path.Combine(Store.DataDir, "snapshots");
        Directory.CreateDirectory(dir);
        Store.Lib = Sample();
        var w = new MainWindow { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        w.Show();
        for (int p = 0; p < 3; p++)
        {
            w.ShowPage(p);
            Save(w, Path.Combine(dir, $"page{p}.png"));
        }
        w.Close();
    }

    static void Save(Window w, string path)
    {
        w.UpdateLayout();
        w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var el = (FrameworkElement)w.Content;
        var rtb = new RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
        {
            var brush = Application.Current.TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? Brushes.White;
            dc.DrawRectangle(brush, null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
        }
        rtb.Render(bg);
        rtb.Render(el);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }

    static Library Sample()
    {
        WinSnap ps = new() { Exe = "Photoshop.exe", Class = "Photoshop", Title = "Untitled-1 @ 100%", Width = 1600, Height = 900 };
        var export = new ActionDef { Name = "Export as PNG", Steps = [new KeysStep { Keys = "Ctrl+Alt+Shift+W", In = ps }, new ClickStep { At = new Target { Window = ps, X = 1400, Y = 820, Element = new ElementInfo { Name = "Export", ControlType = "button" } } }] };
        var reply = new ActionDef { Name = "Email: polite reply", Steps = [new TypeStep { Text = "Thanks, I'll take a look today!", In = new WinSnap { Exe = "OUTLOOK.EXE" } }] };
        var tidy = new ActionDef { Name = "Tidy downloads", Language = Lang.PowerShell, Code = "Get-ChildItem (Join-Path $env:USERPROFILE Downloads) -Filter *.tmp | Remove-Item" };
        return new Library
        {
            Recordings = [export, reply, tidy],
            Hotkeys =
            [
                new() { Keys = "Ctrl+Shift+E", Does = new() { RecordingId = export.Id }, Target = new() { Exe = "Photoshop.exe" } },
                new() { Keys = "Ctrl+Alt+R", Does = new() { RecordingId = reply.Id } },
                new() { Keys = "Win+Alt+T", Does = new() { RecordingId = tidy.Id } },
                new() { Keys = "F13", Does = new() { Own = new ActionDef { Language = Lang.Lua, Code = "press(\"ctrl+c\")\nnotify(clipboard())" } }, Target = new() { Exe = "chrome.exe" } },
                new() { Keys = "Ctrl+Shift+V", Enabled = false, Does = new() { Own = new ActionDef { Steps = [new TypeStep { Text = "hello" }] } } },
            ],
            Radials =
            [
                new() { Name = "Photoshop tools", Keys = "XButton1", Target = new() { Exe = "Photoshop.exe" }, Hub = HubStyle.Text, HubText = "PS",
                    Slices = [new() { Label = "Export as PNG", Does = new() { RecordingId = export.Id } }, new() { Label = "Brush" }, new() { Label = "Eraser" }, new() { Label = "Undo" }, new() { Label = "Redo" }, new() { Label = "New layer" }] },
                new() { Name = "Everyday", Keys = "Ctrl+Space", Hub = HubStyle.Empty,
                    Slices = Enumerable.Range(1, 12).Select(n => new SliceDef { Label = $"Item {n}" }).ToList() },
            ],
        };
    }
}
