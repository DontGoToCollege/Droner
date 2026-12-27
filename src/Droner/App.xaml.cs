using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Droner.Core;
using Droner.Engine;
using Droner.Platform;
using Droner.UI;
using Forms = System.Windows.Forms;

namespace Droner;

public partial class App : Application
{
    // From <Version> in the csproj; the SDK appends "+commit", which we drop
    public static readonly string Version = (typeof(App).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
    Mutex? single;
    Forms.NotifyIcon? tray;
    Forms.ToolStripMenuItem? pauseItem;
    MainWindow? main;
    RadialOverlay? overlay;

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToArray();
        DispatcherUnhandledException += (_, x) => { Log.Error("UI", x.Exception); x.Handled = true; Player.Say("Something went wrong: " + x.Exception.Message, true); };

        if (args.Contains("--snapshot")) { Snapshot.Run(e.Args); Shutdown(); return; }
        if (args.Contains("--selftest"))
        {
            AttachConsole(-1);
            int code = SelfTest.Run(Console.Out);
            Shutdown(code);
            return;
        }

        single = new Mutex(true, "Droner.SingleInstance", out bool first);
        var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Droner.Show");
        // --quit closes the running copy cleanly (used when a new build replaces it)
        var quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Droner.Quit");
        if (args.Contains("--quit")) { if (!first) quitSignal.Set(); Shutdown(); return; }
        // tools\tests only: the running copy loses its hooks and has to notice by itself
        var dropSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Droner.TestDropHooks");
        if (args.Contains("--test-drop-hooks")) { if (!first) dropSignal.Set(); Shutdown(); return; }
        if (!first && !args.Contains("--smoke")) { showSignal.Set(); Shutdown(); return; }
        new Thread(() => { while (showSignal.WaitOne()) Dispatcher.BeginInvoke(ShowMain); }) { IsBackground = true }.Start();
        if (first) new Thread(() => { quitSignal.WaitOne(); Dispatcher.BeginInvoke(Quit); }) { IsBackground = true }.Start();

        Store.Load();
        Log.Info($"Droner {Version} starting");
        Triggers.Ui = a => Dispatcher.BeginInvoke(a);
        Triggers.Rebuild(Store.Lib);
        Store.Changed += () => Triggers.Rebuild(Store.Lib);
        Hooks.KeyHandlers = [Recorder.OnKey, Triggers.OnKey];
        Hooks.MouseHandlers = [Recorder.OnMouse, Triggers.OnMouse];
        Hooks.Reinstalled = Triggers.Forget;
        Hooks.Start();
        if (first) new Thread(() => { while (dropSignal.WaitOne()) Hooks.TestDrop(); }) { IsBackground = true }.Start();

        overlay = new RadialOverlay();
        Triggers.ShowRadial = overlay.Open;
        Triggers.HideRadial = overlay.Close;
        Player.Notify += (msg, error) => Dispatcher.BeginInvoke(() => Notify(msg, error));

        SetupTray();
        if (Store.LoadNotice is { } loadNotice) Notify(loadNotice, true);
        main = new MainWindow();
        if (!args.Contains("--tray")) main.Show();

        if (args.Contains("--smoke"))
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                overlay.Open(new Triggers.RadialOpen(SelfTest.SampleMenu(), 400, 400, 1, 0, 0));
                Log.Info($"smoke ok: hooks={Hooks.Installed} recordings={Store.Lib.Recordings.Count} hotkeys={Store.Lib.Hotkeys.Count} radials={Store.Lib.Radials.Count} window={main.IsLoaded}");
                overlay.Close();
                Quit();
            };
            t.Start();
        }
    }

    void SetupTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Droner", null, (_, _) => ShowMain());
        pauseItem = new Forms.ToolStripMenuItem("Pause hotkeys and menus", null, (_, _) => TogglePause()) { Checked = Store.Lib.Settings.HotkeysPaused };
        menu.Items.Add(pauseItem);
        menu.Items.Add("Stop what's playing", null, (_, _) => Player.Stop());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Quit());
        tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "Droner",
            Visible = true,
            ContextMenuStrip = menu,
        };
        tray.MouseClick += (_, m) => { if (m.Button == Forms.MouseButtons.Left) ShowMain(); };
    }

    public void TogglePause()
    {
        Store.Lib.Settings.HotkeysPaused = !Store.Lib.Settings.HotkeysPaused;
        Store.Save();
        if (pauseItem != null) pauseItem.Checked = Store.Lib.Settings.HotkeysPaused;
        main?.RefreshStatus();
    }

    public void ShowMain()
    {
        main ??= new MainWindow();
        main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
    }

    /// <summary>Closing the window keeps Droner running in the tray, so hotkeys keep working.</summary>
    public void HiddenToTray()
    {
        if (Store.Lib.Settings.TrayHintShown) return;
        Store.Lib.Settings.TrayHintShown = true;
        Store.Save();
        Notify("Droner is still running in the tray, so your hotkeys and menus keep working. Right-click the tray icon to exit.", false);
    }

    public void Notify(string msg, bool error)
    {
        Log.Info((error ? "notify(error): " : "notify: ") + msg);
        tray?.ShowBalloonTip(4000, error ? "Droner: something didn't work" : "Droner", msg, error ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public static bool Quitting { get; private set; }

    public void Quit()
    {
        Quitting = true;
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        Shutdown();
    }
}
