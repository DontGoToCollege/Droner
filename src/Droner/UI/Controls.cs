using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Droner.Core;
using Droner.Engine;
using Droner.Platform;

namespace Droner.UI;

static class Ui
{
    public static TextBlock Label(string text, bool muted = false, double size = 0)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        if (muted) t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        if (size > 0) t.FontSize = size;
        return t;
    }

    public static TextBlock Header(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };

    public static Button Button(string text, RoutedEventHandler click, bool accent = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6) };
        if (accent) b.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        b.Click += click;
        return b;
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>"Ctrl+Shift+S" as little key caps.</summary>
    public static StackPanel Keycaps(string keys, string empty = "No keys")
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (string.IsNullOrWhiteSpace(keys)) { p.Children.Add(Label(empty, muted: true)); return p; }
        foreach (var k in keys.Split('+'))
        {
            var cap = new Border { Child = new TextBlock { Text = k, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center } };
            cap.SetResourceReference(FrameworkElement.StyleProperty, "Keycap");
            p.Children.Add(cap);
        }
        return p;
    }

    public static Window Dialog(Window? owner, string title, double width, double height = 0)
    {
        var w = new Window
        {
            Title = title, Width = width, Owner = owner, ShowInTaskbar = false,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        if (height > 0) w.Height = height; else w.SizeToContent = SizeToContent.Height;
        return w;
    }

    /// <summary>Content with Save/Cancel at the bottom. onSave returns false to keep the dialog open.</summary>
    public static void WithButtons(Window w, UIElement content, Func<bool> onSave, string saveText = "Save")
    {
        var grid = new Grid { Margin = new Thickness(20) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(content);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = Button(saveText, (_, _) => { if (onSave()) w.DialogResult = true; }, accent: true);
        save.IsDefault = true;
        var cancel = Button("Cancel", (_, _) => w.DialogResult = false);
        cancel.IsCancel = true; cancel.Margin = new Thickness(0);
        buttons.Children.Add(save); buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 1);
        grid.Children.Add(buttons);
        w.Content = grid;
    }

    public static void Error(Window? owner, string msg) => MessageBox.Show(owner!, msg, "Droner", MessageBoxButton.OK, MessageBoxImage.Warning);
    public static bool Confirm(Window? owner, string msg) => MessageBox.Show(owner!, msg, "Droner", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
}

/// <summary>Click it, then press the keys (or a middle/side mouse button). Uses the global hook, so Win combos work too.</summary>
public sealed class KeyBox : Border
{
    readonly ContentControl shown = new();
    readonly TextBlock hint = Ui.Label("", muted: true);
    string keys = "";
    bool capturing;

    public KeyBox()
    {
        SetResourceReference(BackgroundProperty, "ControlFillColorDefaultBrush");
        SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(6); Padding = new Thickness(10, 7, 10, 7);
        Cursor = System.Windows.Input.Cursors.Hand;
        hint.Margin = new Thickness(10, 0, 0, 0); hint.VerticalAlignment = VerticalAlignment.Center;
        var dock = new DockPanel();
        var clear = new Button { Content = "Clear", Padding = new Thickness(8, 2, 8, 2) };
        clear.Click += (_, e) => { e.Handled = true; StopCapture(); Keys = ""; };
        DockPanel.SetDock(clear, Dock.Right);
        dock.Children.Add(clear);
        dock.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { shown, hint } });
        Child = dock;
        MouseLeftButtonUp += (_, _) => { if (capturing) StopCapture(); else StartCapture(); };
        Unloaded += (_, _) => StopCapture();
        Render();
    }

    public event Action? Changed;

    public string Keys { get => keys; set { keys = value; Render(); Changed?.Invoke(); } }

    void StartCapture()
    {
        capturing = true;
        Droner.Engine.Triggers.Capture = c => { StopCapture(); Keys = c.ToString(); };
        Render();
    }

    void StopCapture()
    {
        if (!capturing) return;
        capturing = false;
        Droner.Engine.Triggers.Capture = null;
        Render();
    }

    void Render()
    {
        shown.Content = Ui.Keycaps(keys, "Not set");
        hint.Text = capturing ? "Press the keys now…" : (keys.Length == 0 ? "Click here, then press keys or a middle/side mouse button" : "Click to change");
        if (capturing) SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
        else SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
    }
}

/// <summary>"Anywhere" or a specific window, picked by pointing at it.</summary>
public sealed class TargetBox : StackPanel
{
    readonly RadioButton anywhere = new() { Content = "Anywhere", Margin = new Thickness(0, 0, 0, 4) };
    readonly RadioButton specific = new() { Content = "Only in a specific window", Margin = new Thickness(0, 0, 0, 6) };
    readonly CheckBox useExe = new() { Content = "Program", VerticalAlignment = VerticalAlignment.Center };
    readonly CheckBox useTitle = new() { Content = "Title contains", VerticalAlignment = VerticalAlignment.Center };
    readonly CheckBox useClass = new() { Content = "Window type", VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox exe = new(), title = new(), cls = new();
    readonly StackPanel details = new() { Margin = new Thickness(24, 0, 0, 0) };
    static PickerOverlay? picker;

    public TargetBox(WindowMatch? value)
    {
        Children.Add(anywhere); Children.Add(specific); Children.Add(details);
        details.Children.Add(Ui.Row(Ui.Button("⌖  Pick a window…", (_, _) => Pick()), Ui.Label("Point at the window and click it.", muted: true)));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0;
        foreach (var (cb, tb) in new[] { (useExe, exe), (useTitle, title), (useClass, cls) })
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(cb, row); Grid.SetRow(tb, row); Grid.SetColumn(tb, 1);
            tb.Margin = new Thickness(0, 2, 0, 2);
            var box = cb;
            tb.TextChanged += (_, _) => { if (tb.IsFocused) box.IsChecked = tb.Text.Length > 0; };
            grid.Children.Add(cb); grid.Children.Add(tb);
            row++;
        }
        details.Children.Add(grid);
        details.Children.Add(Ui.Label("Tip: the program alone is usually best. Titles change with the open document.", muted: true));
        anywhere.Checked += (_, _) => details.IsEnabled = false;
        specific.Checked += (_, _) => details.IsEnabled = true;

        if (value == null || value.IsEmpty) anywhere.IsChecked = true;
        else
        {
            specific.IsChecked = true;
            exe.Text = value.Exe ?? ""; title.Text = value.Title ?? ""; cls.Text = value.Class ?? "";
            useExe.IsChecked = exe.Text.Length > 0; useTitle.IsChecked = title.Text.Length > 0; useClass.IsChecked = cls.Text.Length > 0;
        }
    }

    public WindowMatch? Value
    {
        get
        {
            if (anywhere.IsChecked == true) return null;
            var m = new WindowMatch
            {
                Exe = useExe.IsChecked == true && exe.Text.Trim().Length > 0 ? exe.Text.Trim() : null,
                Title = useTitle.IsChecked == true && title.Text.Trim().Length > 0 ? title.Text.Trim() : null,
                Class = useClass.IsChecked == true && cls.Text.Trim().Length > 0 ? cls.Text.Trim() : null,
            };
            return m.IsEmpty ? null : m;
        }
    }

    void Pick()
    {
        var owner = Window.GetWindow(this);
        // Move Droner's windows out of the way (hiding a modal dialog would end it)
        var all = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && (w.ShowInTaskbar || w.Owner != null)).Select(w => (w, w.Left)).ToList();
        foreach (var (w, _) in all) w.Left = -32000;
        picker ??= new PickerOverlay();
        picker.Start();
        Droner.Engine.Triggers.Picking = h =>
        {
            picker.Stop();
            foreach (var (w, left) in all) w.Left = left;
            owner?.Activate();
            if (h == IntPtr.Zero) return;
            var info = Win.Info(h);
            specific.IsChecked = true;
            exe.Text = info.Exe; title.Text = info.Title; cls.Text = info.Class;
            useExe.IsChecked = true; useTitle.IsChecked = false; useClass.IsChecked = false;
        };
    }
}

/// <summary>What a hotkey or slice does: play a recording, or its own steps/script.</summary>
public sealed class DoesBox : StackPanel
{
    readonly RadioButton playRec = new() { Content = "Play a recording", Margin = new Thickness(0, 0, 0, 4) };
    readonly RadioButton own = new() { Content = "Its own steps or script", Margin = new Thickness(0, 8, 0, 4) };
    readonly ComboBox recordings = new() { DisplayMemberPath = "Name", MinWidth = 280, Margin = new Thickness(24, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock ownSummary = Ui.Label("", muted: true);
    ActionDef ownAction;

    public DoesBox(ActionRef value, string ownName)
    {
        var lib = Store.Lib;
        recordings.ItemsSource = lib.Recordings;
        ownAction = value.Own?.Clone() ?? new ActionDef { Name = ownName };
        Children.Add(playRec);
        Children.Add(recordings);
        if (lib.Recordings.Count == 0) Children.Add(new TextBlock { Text = "No recordings yet: make one in Recordings first.", Margin = new Thickness(24, 4, 0, 0), Opacity = 0.7 });
        Children.Add(own);
        var edit = Ui.Button("Edit steps or script…", (_, _) => EditOwn());
        ownSummary.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Row(edit, ownSummary);
        row.Margin = new Thickness(24, 0, 0, 0);
        Children.Add(row);
        playRec.Checked += (_, _) => { recordings.IsEnabled = true; row.IsEnabled = false; };
        own.Checked += (_, _) => { recordings.IsEnabled = false; row.IsEnabled = true; };

        var rec = lib.Recording(value.RecordingId);
        if (rec != null || (value.Own == null && lib.Recordings.Count > 0)) { playRec.IsChecked = true; recordings.SelectedItem = rec ?? lib.Recordings[0]; }
        else own.IsChecked = true;
        ownSummary.Text = ownAction.Summary();
    }

    public string OwnName { set => ownAction.Name = value; }

    void EditOwn()
    {
        var copy = ownAction.Clone();
        if (new ActionEditor(copy, Window.GetWindow(this), showName: false).ShowDialog() == true)
        {
            ownAction = copy;
            ownSummary.Text = ownAction.Summary();
        }
    }

    public ActionRef? Value => playRec.IsChecked == true
        ? (recordings.SelectedItem is ActionDef r ? new ActionRef { RecordingId = r.Id } : null)
        : new ActionRef { Own = ownAction };

    public string? DefaultLabel => playRec.IsChecked == true ? (recordings.SelectedItem as ActionDef)?.Name : null;
}

/// <summary>A small form: one row per field. Returns the values, or null when cancelled.</summary>
public static class Prompt
{
    public enum Kind { Text, Multi, Number, Choice }
    public sealed record Field(string Label, string Value, Kind Kind = Kind.Text, string[]? Options = null, string? Hint = null);

    public static string[]? Show(Window? owner, string title, params Field[] fields)
    {
        var w = Ui.Dialog(owner, title, 520);
        var panel = new StackPanel();
        var getters = new List<Func<string>>();
        Control? firstInput = null;
        foreach (var f in fields)
        {
            panel.Children.Add(Ui.Label(f.Label));
            Control input;
            switch (f.Kind)
            {
                case Kind.Choice:
                    var cb = new ComboBox { ItemsSource = f.Options, SelectedItem = f.Value, MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
                    if (cb.SelectedIndex < 0 && f.Options?.Length > 0) cb.SelectedIndex = 0;
                    getters.Add(() => cb.SelectedItem as string ?? "");
                    input = cb;
                    break;
                case Kind.Multi:
                    var mt = new TextBox { Text = f.Value, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, Height = 180, FontFamily = new FontFamily("Cascadia Mono, Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    getters.Add(() => mt.Text);
                    input = mt;
                    break;
                default:
                    var tb = new TextBox { Text = f.Value };
                    getters.Add(() => tb.Text);
                    input = tb;
                    break;
            }
            firstInput ??= input;
            input.Margin = new Thickness(0, 0, 0, f.Hint == null ? 12 : 2);
            panel.Children.Add(input);
            if (f.Hint != null) { var h = Ui.Label(f.Hint, muted: true); h.Margin = new Thickness(0, 0, 0, 12); panel.Children.Add(h); }
        }
        string[]? result = null;
        Ui.WithButtons(w, panel, () =>
        {
            var vals = getters.Select(g => g()).ToArray();
            for (int i = 0; i < fields.Length; i++)
                if (fields[i].Kind == Kind.Number && !int.TryParse(vals[i], out _)) { Ui.Error(w, $"“{fields[i].Label}” needs a whole number."); return false; }
            result = vals;
            return true;
        }, "OK");
        // so the user can type the answer straight away (e.g. a name right after recording)
        w.Loaded += (_, _) => { firstInput?.Focus(); (firstInput as TextBox)?.SelectAll(); };
        return w.ShowDialog() == true ? result : null;
    }
}
