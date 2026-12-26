using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Droner.Core;
using Droner.Engine;
using Microsoft.Win32;

namespace Droner.UI;

/// <summary>Sidebar with the three sections: Recordings, Hotkeys, Radial menus.</summary>
public sealed class MainWindow : Window
{
    enum Page { Recordings, Hotkeys, Radials }
    Page page = Page.Recordings;
    readonly StackPanel content = new() { Margin = new Thickness(32, 24, 32, 24), MaxWidth = 1100 };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    readonly Button pause = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
    RecorderPill? pill;
    readonly List<RadioButton> navButtons = [];
    static Library Lib => Store.Lib;

    public MainWindow()
    {
        Title = $"Droner {App.Version}";
        Width = 1180; Height = 780; MinWidth = 820; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/droner.png"));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new DockPanel { Margin = new Thickness(14, 18, 14, 14) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 22) };
        brand.Children.Add(new Image { Source = Icon, Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0) });
        brand.Children.Add(new TextBlock { Text = $"Droner {App.Version}", FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);

        var nav = new StackPanel();
        foreach (var (label, p) in new[] { ("●   Recordings", Page.Recordings), ("⌨   Hotkeys", Page.Hotkeys), ("◔   Radial menus", Page.Radials) })
        {
            var rb = new RadioButton { Content = label, GroupName = "nav", IsChecked = p == page };
            rb.SetResourceReference(StyleProperty, "Nav");
            rb.Checked += (_, _) => { page = p; undo = null; Refresh(); };
            nav.Children.Add(rb); navButtons.Add(rb);
        }
        DockPanel.SetDock(nav, Dock.Top);
        side.Children.Add(nav);

        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        bottom.Children.Add(status);
        pause.Click += (_, _) => ((App)Application.Current).TogglePause();
        bottom.Children.Add(pause);
        var startup = new CheckBox { Content = "Start with Windows", IsChecked = StartsWithWindows, Margin = new Thickness(0, 4, 0, 8) };
        startup.Checked += (_, _) => StartsWithWindows = true;
        startup.Unchecked += (_, _) => StartsWithWindows = false;
        bottom.Children.Add(startup);
        bottom.Children.Add(Ui.Label("Pause key stops playback", muted: true));
        side.Children.Add(bottom);

        var sideBorder = new Border { Child = side, BorderThickness = new Thickness(0, 0, 1, 0) };
        sideBorder.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
        sideBorder.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        grid.Children.Add(sideBorder);

        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        Content = grid;

        Store.Changed += () => Dispatcher.BeginInvoke(RefreshStatus);
        Closing += (_, e) => { if (App.Quitting) return; e.Cancel = true; Hide(); ((App)Application.Current).HiddenToTray(); };
        Refresh();
    }

    public void RefreshStatus()
    {
        bool paused = Lib.Settings.HotkeysPaused;
        status.Text = paused ? "⏸  Hotkeys and menus are paused" : $"✓  {Lib.Hotkeys.Count(h => h.Enabled)} hotkeys and {Lib.Radials.Count(r => r.Enabled)} menus are on";
        pause.Content = paused ? "Turn hotkeys back on" : "Pause hotkeys";
    }

    public void ShowPage(int i) { navButtons[i].IsChecked = true; page = (Page)i; undo = null; Refresh(); }

    void Refresh()
    {
        RefreshStatus();
        content.Children.Clear();
        if (undo != null)
        {
            var bar = new DockPanel();
            var b = Small("Undo", (_, _) => Undo(), accent: true);
            DockPanel.SetDock(b, Dock.Right);
            bar.Children.Add(b);
            bar.Children.Add(new TextBlock { Text = "Deleted. Changed your mind?", VerticalAlignment = VerticalAlignment.Center });
            var card = Card(bar);
            card.Margin = new Thickness(0, 0, 0, 14);
            content.Children.Add(card);
        }
        switch (page)
        {
            case Page.Recordings: BuildRecordings(); break;
            case Page.Hotkeys: BuildHotkeys(); break;
            case Page.Radials: BuildRadials(); break;
        }
    }

    // One level of undo: a copy of the whole library from before the last delete
    Library? undo;

    void Save(Library? undoSnapshot = null) { undo = undoSnapshot; Store.Save(); Refresh(); }

    void Undo()
    {
        if (undo == null) return;
        Store.Lib = undo; undo = null;
        Store.Save(); Refresh();
    }

    // ---------- shared bits ----------

    void PageHeader(string title, string subtitle, params Button[] actions)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var a in actions) right.Children.Add(a);
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        var left = new StackPanel();
        var t = new TextBlock { Text = title }; t.SetResourceReference(StyleProperty, "PageTitle");
        left.Children.Add(t);
        left.Children.Add(Ui.Label(subtitle, muted: true));
        dock.Children.Add(left);
        content.Children.Add(dock);
    }

    static Border Card(UIElement child)
    {
        var b = new Border { Child = child };
        b.SetResourceReference(StyleProperty, "Card");
        return b;
    }

    static Border Badge(string text)
    {
        var b = new Border { Child = new TextBlock { Text = text, FontSize = 12 } };
        b.SetResourceReference(StyleProperty, "Badge");
        return b;
    }

    static Button Small(string text, RoutedEventHandler click, bool accent = false)
    {
        var b = Ui.Button(text, click, accent);
        b.Padding = new Thickness(10, 4, 10, 4); b.Margin = new Thickness(6, 0, 0, 0);
        return b;
    }

    void Empty(string text)
    {
        var t = Ui.Label(text, muted: true, size: 14);
        t.Margin = new Thickness(0, 30, 0, 0); t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center;
        content.Children.Add(t);
    }

    // ---------- Recordings ----------

    void BuildRecordings()
    {
        PageHeader("Recordings", "Record what you do once, then replay it anytime: from here, a hotkey or a radial menu.",
            Ui.Button("+ Write one", (_, _) => NewWritten()),
            Ui.Button("●  Record", (_, _) => StartRecording(), accent: true));
        if (Lib.Recordings.Count == 0)
        {
            Empty("No recordings yet.\nPress Record, do the task like you normally would, then press Pause (or Stop) when you're done.\nDroner finds the right buttons again even if windows move, resize or change.");
            return;
        }
        foreach (var r in Lib.Recordings)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = r.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var sum = new TextBlock { Text = r.Summary() }; sum.SetResourceReference(StyleProperty, "Muted");
            info.Children.Add(sum);
            grid.Children.Add(info);

            var keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
            foreach (var h in Lib.Hotkeys.Where(h => h.Does.RecordingId == r.Id))
            {
                keys.Children.Add(Ui.Keycaps(h.Keys));
                if (h.Target is { IsEmpty: false } t) keys.Children.Add(Badge("in " + t.Describe()));
                keys.Children.Add(new Border { Width = 10 });
            }
            int slices = Lib.Radials.Sum(m => m.Slices.Count(s => s.Does.RecordingId == r.Id));
            if (slices > 0) keys.Children.Add(Badge(slices == 1 ? "in a radial menu" : $"in {slices} radial slices"));
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);

            var rec = r;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(Small("▶  Play", (_, _) => Play(rec), accent: true));
            buttons.Children.Add(Small("Edit", (_, _) => EditRecording(rec)));
            buttons.Children.Add(Small("Hotkey…", (_, _) => AssignHotkey(rec)));
            buttons.Children.Add(Small("Delete", (_, _) => DeleteRecording(rec)));
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);
            content.Children.Add(Card(grid));
        }
    }

    void Play(ActionDef r)
    {
        // Get out of the way first, so the recording sees the screen the way it was recorded
        WindowState = WindowState.Minimized;
        Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(400);
            if (!Player.Start(r, fromHotkey: false)) Ui.Error(this, "Something is already playing. Press Pause to stop it.");
        });
    }

    void EditRecording(ActionDef r)
    {
        var copy = r.Clone();
        if (new ActionEditor(copy, this, showName: true).ShowDialog() != true) return;
        Lib.Recordings[Lib.Recordings.IndexOf(r)] = copy;
        Save();
    }

    void NewWritten()
    {
        var a = new ActionDef { Name = $"Recording {Lib.Recordings.Count + 1}" };
        if (new ActionEditor(a, this, showName: true).ShowDialog() != true) return;
        Lib.Recordings.Add(a);
        Save();
    }

    void AssignHotkey(ActionDef r)
    {
        var existing = Lib.Hotkeys.FirstOrDefault(h => h.Does.RecordingId == r.Id);
        var h = existing != null ? Store.Clone(existing) : new HotkeyDef { Does = new ActionRef { RecordingId = r.Id } };
        if (!HotkeyEditor.Show(this, h)) return;
        if (existing != null) Lib.Hotkeys[Lib.Hotkeys.IndexOf(existing)] = h; else Lib.Hotkeys.Add(h);
        Save();
    }

    void DeleteRecording(ActionDef r)
    {
        int uses = Lib.Hotkeys.Count(h => h.Does.RecordingId == r.Id) + Lib.Radials.Sum(m => m.Slices.Count(s => s.Does.RecordingId == r.Id));
        var msg = $"Delete “{r.Name}”?" + (uses > 0 ? $"\n\nIt's used by {uses} hotkey(s) or slice(s); those will be removed too." : "");
        if (!Ui.Confirm(this, msg)) return;
        var snap = Store.Clone(Lib);
        Lib.Recordings.Remove(r);
        Lib.Hotkeys.RemoveAll(h => h.Does.RecordingId == r.Id);
        foreach (var m in Lib.Radials) m.Slices.RemoveAll(s => s.Does.RecordingId == r.Id);
        Save(snap);
    }

    void StartRecording()
    {
        if (Recorder.Active) return;
        pill ??= new RecorderPill(FinishRecording, CancelRecording);
        Recorder.StopRequested += OnStopRequested;
        Recorder.StepAdded += OnStepAdded;
        WindowState = WindowState.Minimized;
        pill.Show(KeyNames.Name(Droner.Engine.Triggers.StopVk));
        Recorder.Start(Droner.Engine.Triggers.StopVk);
    }

    void OnStopRequested() => Dispatcher.BeginInvoke(FinishRecording);
    void OnStepAdded(int n) => Dispatcher.BeginInvoke(() => pill?.SetCount(n));

    void EndRecording()
    {
        Recorder.StopRequested -= OnStopRequested;
        Recorder.StepAdded -= OnStepAdded;
        pill?.Hide();
        WindowState = WindowState.Normal;
        Activate();
    }

    void CancelRecording()
    {
        if (!Recorder.Active) return;
        Recorder.Stop();
        EndRecording();
    }

    void FinishRecording()
    {
        if (!Recorder.Active) return;
        var steps = Recorder.Stop();
        EndRecording();
        if (steps.Count == 0) { Ui.Error(this, "Nothing was recorded. Press Record, then click and type in the app you want to automate."); return; }
        var v = Prompt.Show(this, "Name this recording", new Prompt.Field("Name", $"Recording {Lib.Recordings.Count + 1}", Hint: $"{steps.Count} steps recorded."));
        if (v == null && !Ui.Confirm(this, "Throw this recording away?")) v = [$"Recording {Lib.Recordings.Count + 1}"];
        if (v == null) return;
        Lib.Recordings.Add(new ActionDef { Name = v[0].Trim().Length > 0 ? v[0].Trim() : $"Recording {Lib.Recordings.Count + 1}", Steps = steps });
        Save();
    }

    // ---------- Hotkeys ----------

    void BuildHotkeys()
    {
        PageHeader("Hotkeys", "Keys → what they do → where. The same keys can do different things in different apps.",
            Ui.Button("+ New hotkey", (_, _) => EditHotkey(null), accent: true));
        var rows = new List<(string group, UIElement row)>();
        foreach (var h in Lib.Hotkeys) rows.Add((GroupName(h.Target), HotkeyRow(h)));
        foreach (var r in Lib.Radials) rows.Add((GroupName(r.Target), RadialTriggerRow(r)));
        if (rows.Count == 0)
        {
            Empty("No hotkeys yet.\nMake one here, or give a recording a hotkey from the Recordings page.");
            return;
        }
        foreach (var g in rows.GroupBy(r => r.group).OrderBy(g => g.Key == "Anywhere" ? "" : g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var header = Ui.Header(g.Key == "Anywhere" ? "Anywhere" : $"In {g.Key}");
            content.Children.Add(header);
            foreach (var (_, row) in g) content.Children.Add(row);
        }
    }

    static string GroupName(WindowMatch? m) => m == null || m.IsEmpty ? "Anywhere" : !string.IsNullOrWhiteSpace(m.Exe) ? Platform.Win.AppName(m.Exe) : m.Describe();

    /// <summary>One row: [keys] → [what it does] · [where], with on/off and actions on the right.</summary>
    Border TriggerRow(string keys, string does, string badge, WindowMatch? target, bool enabled, Action<bool> setEnabled, Action edit, Action delete)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Ui.Keycaps(keys));
        var arrow = new TextBlock { Text = "→", FontSize = 16, VerticalAlignment = VerticalAlignment.Center }; arrow.SetResourceReference(StyleProperty, "Muted");
        Grid.SetColumn(arrow, 1); grid.Children.Add(arrow);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new TextBlock { Text = does, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(Badge(badge));
        mid.Children.Add(line);
        var where = new TextBlock { Text = target == null || target.IsEmpty ? "in any window" : "only in " + target.Describe() };
        where.SetResourceReference(StyleProperty, "Muted");
        mid.Children.Add(where);
        Grid.SetColumn(mid, 2); grid.Children.Add(mid);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var on = new CheckBox { Content = "On", IsChecked = enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        on.Checked += (_, _) => setEnabled(true); on.Unchecked += (_, _) => setEnabled(false);
        right.Children.Add(on);
        right.Children.Add(Small("Edit", (_, _) => edit()));
        right.Children.Add(Small("Delete", (_, _) => delete()));
        Grid.SetColumn(right, 3); grid.Children.Add(right);
        var card = Card(grid);
        if (!enabled) card.Opacity = 0.55;
        return card;
    }

    Border HotkeyRow(HotkeyDef h)
    {
        var rec = Lib.Recording(h.Does.RecordingId);
        string does = rec != null ? $"Play “{rec.Name}”" : h.Does.Own?.Summary() ?? "Does nothing yet";
        string badge = rec != null ? "Recording" : ActionDef.LangName(h.Does.Own?.Language ?? Lang.Steps);
        return TriggerRow(h.Keys, does, badge, h.Target, h.Enabled,
            on => { h.Enabled = on; Save(); }, () => EditHotkey(h),
            () => { if (Ui.Confirm(this, $"Delete the {h.Keys} hotkey?")) { var snap = Store.Clone(Lib); Lib.Hotkeys.Remove(h); Save(snap); } });
    }

    Border RadialTriggerRow(RadialDef r) =>
        TriggerRow(r.Keys, $"Open “{r.Name}”", $"Radial menu · {r.Slices.Count} slices", r.Target, r.Enabled,
            on => { r.Enabled = on; Save(); }, () => EditRadial(r),
            () => DeleteRadial(r));

    void EditHotkey(HotkeyDef? h)
    {
        var copy = h != null ? Store.Clone(h) : new HotkeyDef();
        if (!HotkeyEditor.Show(this, copy)) return;
        if (h != null) Lib.Hotkeys[Lib.Hotkeys.IndexOf(h)] = copy; else Lib.Hotkeys.Add(copy);
        Save();
    }

    // ---------- Radial menus ----------

    void BuildRadials()
    {
        PageHeader("Radial menus", "Hold one key, flick toward what you want. No need to remember fifty hotkeys.",
            Ui.Button("+ New radial menu", (_, _) => EditRadial(null), accent: true));
        if (Lib.Radials.Count == 0)
        {
            Empty("No radial menus yet.\nMake one, add a slice for each recording or script, and pick a key (or the middle / side mouse button) to hold.");
            return;
        }
        var wrap = new WrapPanel();
        foreach (var r in Lib.Radials)
        {
            var menu = r;
            var p = new StackPanel { Width = 250 };
            p.Children.Add(new RadialView { Menu = r, FitToSize = true, Height = 200, Margin = new Thickness(0, 0, 0, 10) });
            p.Children.Add(new TextBlock { Text = r.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var k = Ui.Keycaps(r.Keys); k.Margin = new Thickness(0, 6, 0, 6);
            p.Children.Add(k);
            var where = new TextBlock { Text = $"{r.Slices.Count} slices · {(r.Target == null || r.Target.IsEmpty ? "any window" : r.Target.Describe())}" };
            where.SetResourceReference(StyleProperty, "Muted");
            p.Children.Add(where);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 10, 0, 0) };
            var on = new CheckBox { Content = "On", IsChecked = r.Enabled, Margin = new Thickness(6, 0, 4, 0) };
            on.Checked += (_, _) => { menu.Enabled = true; Save(); }; on.Unchecked += (_, _) => { menu.Enabled = false; Save(); };
            buttons.Children.Add(on);
            buttons.Children.Add(Small("Edit", (_, _) => EditRadial(menu)));
            buttons.Children.Add(Small("Delete", (_, _) => DeleteRadial(menu)));
            p.Children.Add(buttons);
            var card = Card(p);
            card.Margin = new Thickness(0, 0, 12, 12);
            if (!r.Enabled) card.Opacity = 0.6;
            wrap.Children.Add(card);
        }
        content.Children.Add(wrap);
    }

    void EditRadial(RadialDef? r)
    {
        var copy = r != null ? Store.Clone(r) : new RadialDef();
        if (!RadialEditor.Show(this, copy)) return;
        if (r != null) Lib.Radials[Lib.Radials.IndexOf(r)] = copy; else Lib.Radials.Add(copy);
        Save();
    }

    void DeleteRadial(RadialDef r)
    {
        if (!Ui.Confirm(this, $"Delete the “{r.Name}” radial menu?")) return;
        var snap = Store.Clone(Lib);
        Lib.Radials.Remove(r);
        Save(snap);
    }

    // ---------- Start with Windows ----------

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool StartsWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Droner") is string; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("Droner", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("Droner", false);
        }
    }
}

/// <summary>The little "Recording…" bar at the top of the screen.</summary>
public sealed class RecorderPill
{
    readonly Window window = Overlay.Make(clickThrough: false);
    readonly TextBlock text = new() { Foreground = Brushes.White, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };

    public RecorderPill(Action stop, Action cancel)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.FromRgb(240, 70, 70)), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var stopBtn = new Button { Content = "Stop", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };
        stopBtn.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        stopBtn.Click += (_, _) => stop();
        var cancelBtn = new Button { Content = "Cancel", Padding = new Thickness(10, 4, 10, 4) };
        cancelBtn.Click += (_, _) => cancel();
        window.Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 30, 32, 42)), CornerRadius = new CornerRadius(22), Padding = new Thickness(18, 8, 8, 8),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text, stopBtn, cancelBtn } },
        };
        window.SizeToContent = SizeToContent.WidthAndHeight;
    }

    string stopKey = "Pause";

    public void Show(string stopKeyName)
    {
        stopKey = stopKeyName;
        SetCount(0);
        window.Show();
        var wa = SystemParameters.WorkArea;
        window.Left = wa.Left + (wa.Width - window.ActualWidth) / 2;
        window.Top = wa.Top + 12;
    }

    public void SetCount(int n) => text.Text = $"Recording · {n} step{(n == 1 ? "" : "s")} · press {stopKey} to stop";
    public void Hide() => window.Hide();
}
