using System.Windows;
using System.Windows.Controls;
using Droner.Core;

namespace Droner.UI;

public static class HotkeyEditor
{
    /// <summary>Edits a hotkey in place. Returns true when saved.</summary>
    public static bool Show(Window? owner, HotkeyDef h)
    {
        var w = Ui.Dialog(owner, h.Keys.Length == 0 ? "New hotkey" : "Edit hotkey", 640);
        var keys = new KeyBox { Keys = h.Keys };
        var target = new TargetBox(h.Target);
        var does = new DoesBox(h.Does, "Hotkey action");
        var panel = new StackPanel();
        panel.Children.Add(Ui.Header("Keys"));
        panel.Children.Add(keys);
        panel.Children.Add(Ui.Header("Does"));
        panel.Children.Add(does);
        panel.Children.Add(Ui.Header("Works in"));
        panel.Children.Add(target);
        Ui.WithButtons(w, new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, () =>
        {
            if (!KeyCombo.TryParse(keys.Keys, out var combo)) { Ui.Error(w, "Pick the keys first: click the Keys box, then press them."); return false; }
            if (combo.Vk is 1 or 2 && combo.Mods == Mods.None) { Ui.Error(w, "A plain left or right click can't be a hotkey: add Ctrl, Alt, Shift or Win."); return false; }
            var act = does.Value;
            if (act == null) { Ui.Error(w, "Choose a recording to play, or give the hotkey its own steps."); return false; }
            var tm = target.Value;
            var clash = Conflicts(combo.ToString(), tm, h.Id);
            if (clash != null && !Ui.Confirm(w, $"{combo} is already used {clash} in the same place. Use it here anyway? (The first one found wins.)")) return false;
            if (act.Own != null) act.Own.Name = $"{combo} action";
            h.Keys = combo.ToString(); h.Target = tm; h.Does = act;
            return true;
        });
        return w.ShowDialog() == true;
    }

    /// <summary>Another hotkey or menu with the same keys and the same target, described for a message.</summary>
    public static string? Conflicts(string keys, WindowMatch? target, string selfId)
    {
        string T(WindowMatch? m) => m == null || m.IsEmpty ? "" : $"{m.Exe}|{m.Title}|{m.Class}".ToLowerInvariant();
        var lib = Store.Lib;
        foreach (var o in lib.Hotkeys)
            if (o.Id != selfId && o.Keys == keys && T(o.Target) == T(target)) return "by another hotkey";
        foreach (var r in lib.Radials)
            if (r.Id != selfId && r.Keys == keys && T(r.Target) == T(target)) return $"by the “{r.Name}” radial menu";
        return null;
    }
}

public static class RadialEditor
{
    static readonly (string label, HubStyle style)[] hubs =
        [("Filled circle", HubStyle.Filled), ("Empty ring", HubStyle.Empty), ("Text", HubStyle.Text), ("Logo image", HubStyle.Image), ("No hub", HubStyle.None)];

    public static bool Show(Window? owner, RadialDef r)
    {
        var w = Ui.Dialog(owner, r.Name.Length == 0 ? "New radial menu" : "Edit radial menu", 1060, 760);
        var preview = new RadialView { Menu = r, FitToSize = true };
        void Redraw() => preview.Menu = r;

        var left = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
        var name = new TextBox { Text = r.Name };
        left.Children.Add(Ui.Label("Name"));
        left.Children.Add(name);
        var keys = new KeyBox { Keys = r.Keys };
        left.Children.Add(Ui.Header("Hold to open"));
        left.Children.Add(keys);
        left.Children.Add(Ui.Label("Hold the keys, move toward a slice and let go. Or tap them and click a slice.", muted: true));

        // Slices
        left.Children.Add(Ui.Header("Slices"));
        var slices = new ListBox { Height = 170 };
        void RefreshSlices(int sel = -1)
        {
            slices.ItemsSource = r.Slices.Select((s, i) => $"{i + 1}.  {s.Label}   —   {DoesText(s.Does)}").ToList();
            if (sel >= 0 && sel < r.Slices.Count) slices.SelectedIndex = sel;
            Redraw();
        }
        void EditSlice(SliceDef s, bool isNew)
        {
            var copy = Store.Clone(s);
            if (!SliceDialog(w, copy)) return;
            if (isNew) { r.Slices.Add(copy); RefreshSlices(r.Slices.Count - 1); }
            else { int i = r.Slices.IndexOf(s); r.Slices[i] = copy; RefreshSlices(i); }
        }
        slices.MouseDoubleClick += (_, _) => { if (slices.SelectedIndex >= 0) EditSlice(r.Slices[slices.SelectedIndex], false); };
        left.Children.Add(Ui.Row(
            Ui.Button("+ Add slice", (_, _) => EditSlice(new SliceDef(), true)),
            Ui.Button("Edit", (_, _) => { if (slices.SelectedIndex >= 0) EditSlice(r.Slices[slices.SelectedIndex], false); }),
            Ui.Button("Move up", (_, _) => MoveSlice(-1)),
            Ui.Button("Move down", (_, _) => MoveSlice(1)),
            Ui.Button("Remove", (_, _) => { int i = slices.SelectedIndex; if (i >= 0) { r.Slices.RemoveAt(i); RefreshSlices(Math.Min(i, r.Slices.Count - 1)); } })));
        void MoveSlice(int d)
        {
            int i = slices.SelectedIndex, j = i + d;
            if (i < 0 || j < 0 || j >= r.Slices.Count) return;
            (r.Slices[i], r.Slices[j]) = (r.Slices[j], r.Slices[i]);
            RefreshSlices(j);
        }
        left.Children.Add(slices);

        // Look
        left.Children.Add(Ui.Header("Look"));
        var hub = new ComboBox { ItemsSource = hubs.Select(h => h.label).ToList(), SelectedIndex = Array.FindIndex(hubs, h => h.style == r.Hub), MinWidth = 180 };
        var hubSize = Slider(16, 220, r.HubSize, v => { r.HubSize = v; Redraw(); });
        var hubText = new TextBox { Text = r.HubText, MinWidth = 160 };
        var hubImage = new TextBox { Text = r.HubImage, MinWidth = 220 };
        var browse = Ui.Button("Browse…", (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico" };
            if (dlg.ShowDialog(w) == true) hubImage.Text = dlg.FileName;
        });
        var textRow = Ui.Row(Ui.Label("Hub text  "), hubText);
        var imageRow = Ui.Row(Ui.Label("Image  "), hubImage, new Border { Width = 8 }, browse);
        void HubVisibility()
        {
            var st = hubs[Math.Max(0, hub.SelectedIndex)].style;
            textRow.Visibility = st == HubStyle.Text ? Visibility.Visible : Visibility.Collapsed;
            imageRow.Visibility = st == HubStyle.Image ? Visibility.Visible : Visibility.Collapsed;
            hubSize.IsEnabled = st != HubStyle.None;
        }
        hub.SelectionChanged += (_, _) => { r.Hub = hubs[Math.Max(0, hub.SelectedIndex)].style; HubVisibility(); Redraw(); };
        hubText.TextChanged += (_, _) => { r.HubText = hubText.Text; Redraw(); };
        hubImage.TextChanged += (_, _) => { r.HubImage = hubImage.Text.Trim().Trim('"'); Redraw(); };
        left.Children.Add(Ui.Row(Ui.Label("Center  "), hub));
        left.Children.Add(Labeled("Center size", hubSize));
        left.Children.Add(textRow);
        left.Children.Add(imageRow);
        HubVisibility();

        var auto = new CheckBox { Content = "Grow the wheel as slices are added", IsChecked = r.AutoSize, Margin = new Thickness(0, 8, 0, 4) };
        var sizeLabel = Ui.Label("");
        var size = Slider(60, 400, r.Size, v => { r.Size = v; Redraw(); });
        var sliceW = Slider(40, 220, r.SliceWidth, v => { r.SliceWidth = v; Redraw(); });
        var sliceRow = Labeled("Slice width", sliceW);
        void AutoChanged()
        {
            r.AutoSize = auto.IsChecked == true;
            sizeLabel.Text = r.AutoSize ? "Smallest size" : "Wheel size";
            sliceRow.IsEnabled = r.AutoSize;
            Redraw();
        }
        auto.Checked += (_, _) => AutoChanged(); auto.Unchecked += (_, _) => AutoChanged();
        left.Children.Add(auto);
        left.Children.Add(Ui.Row(sizeLabel)); left.Children.Add(size);
        left.Children.Add(sliceRow);
        left.Children.Add(Ui.Label("With growing off, the wheel keeps its size and slices get narrower as you add more.", muted: true));
        AutoChanged();

        var target = new TargetBox(r.Target);
        left.Children.Add(Ui.Header("Works in"));
        left.Children.Add(target);
        RefreshSlices();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        grid.Children.Add(new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var previewCard = new Border { Child = new DockPanel { Children = { Top(Ui.Label("Preview (real size when it fits)", muted: true)), preview } } };
        previewCard.SetResourceReference(FrameworkElement.StyleProperty, "Card");
        Grid.SetColumn(previewCard, 1);
        grid.Children.Add(previewCard);
        // Hovering the preview highlights slices, like the real menu
        preview.MouseMove += (_, e) =>
        {
            var p = e.GetPosition(preview);
            double outer = RadialLayout.Outer(r);
            double scale = Math.Min(1, Math.Min(preview.ActualWidth, preview.ActualHeight) / (2 * outer + 8));
            preview.Hover = RadialLayout.Hit(r, (p.X - preview.ActualWidth / 2) / scale, (p.Y - preview.ActualHeight / 2) / scale, false);
        };
        preview.MouseLeave += (_, _) => preview.Hover = -2;

        Ui.WithButtons(w, grid, () =>
        {
            if (name.Text.Trim().Length == 0) { Ui.Error(w, "Give the menu a name."); return false; }
            if (!KeyCombo.TryParse(keys.Keys, out var combo)) { Ui.Error(w, "Pick the keys that open the menu."); return false; }
            if (combo.Vk is 1 or 2 && combo.Mods == Mods.None) { Ui.Error(w, "A plain left or right click can't open a menu: add Ctrl, Alt, Shift or Win, or use the middle or a side button."); return false; }
            var tm = target.Value;
            var clash = HotkeyEditor.Conflicts(combo.ToString(), tm, r.Id);
            if (clash != null && !Ui.Confirm(w, $"{combo} is already used {clash} in the same place. Use it here anyway?")) return false;
            r.Name = name.Text.Trim(); r.Keys = combo.ToString(); r.Target = tm;
            return true;
        });
        return w.ShowDialog() == true;
    }

    static UIElement Top(UIElement e) { DockPanel.SetDock(e, Dock.Top); return e; }

    static Slider Slider(double min, double max, double value, Action<double> changed)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), MinWidth = 260, IsSnapToTickEnabled = true, TickFrequency = 2 };
        s.ValueChanged += (_, e) => changed(e.NewValue);
        return s;
    }

    static StackPanel Labeled(string label, Slider s)
    {
        var p = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        var t = Ui.Label($"{label}: {s.Value:0}");
        s.ValueChanged += (_, e) => t.Text = $"{label}: {e.NewValue:0}";
        p.Children.Add(t); p.Children.Add(s);
        return p;
    }

    public static string DoesText(ActionRef d)
    {
        var lib = Store.Lib;
        if (d.RecordingId != null) return $"plays “{lib.Recording(d.RecordingId)?.Name ?? "(deleted recording)"}”";
        return d.Own?.Summary() ?? "does nothing yet";
    }

    static bool SliceDialog(Window owner, SliceDef s)
    {
        var w = Ui.Dialog(owner, "Slice", 600);
        var label = new TextBox { Text = s.Label };
        var does = new DoesBox(s.Does, "Slice action");
        var p = new StackPanel();
        p.Children.Add(Ui.Label("Label"));
        p.Children.Add(label);
        p.Children.Add(Ui.Label("Leave it empty to use the recording's name.", muted: true));
        p.Children.Add(Ui.Header("Does"));
        p.Children.Add(does);
        Ui.WithButtons(w, p, () =>
        {
            var act = does.Value;
            if (act == null) { Ui.Error(w, "Choose a recording to play, or give the slice its own steps."); return false; }
            s.Label = label.Text.Trim().Length > 0 ? label.Text.Trim() : does.DefaultLabel ?? "Slice";
            if (act.Own != null) act.Own.Name = s.Label;
            s.Does = act;
            return true;
        });
        return w.ShowDialog() == true;
    }
}
