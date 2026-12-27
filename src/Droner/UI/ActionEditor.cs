using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Droner.Core;
using Droner.Engine;

namespace Droner.UI;

/// <summary>Edits one action: its steps (no code), or a script in Lua, JavaScript or PowerShell.</summary>
public sealed class ActionEditor : Window
{
    readonly ActionDef a;
    readonly Library lib = Store.Lib;
    readonly TextBox name = new() { FontSize = 15 };
    readonly ComboBox lang = new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox speed = new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ListBox list = new() { MinHeight = 200 };
    readonly TextBox code = new()
    {
        AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    readonly DockPanel stepsPanel = new(), codePanel = new();

    static readonly (string label, Lang lang)[] langs =
        [("Steps (no code)", Lang.Steps), ("Lua", Lang.Lua), ("JavaScript", Lang.JavaScript), ("PowerShell", Lang.PowerShell)];
    static readonly (string label, double speed)[] speeds =
        [("As recorded", 1), ("Twice as fast", 0.5), ("No recorded pauses", 0)];

    public ActionEditor(ActionDef action, Window? owner, bool showName)
    {
        a = action;
        Title = showName ? "Edit recording" : "Edit steps or script";
        Owner = owner; Width = 820; Height = 640; ShowInTaskbar = false;
        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;

        var top = new StackPanel();
        if (showName) { top.Children.Add(Ui.Label("Name")); name.Text = a.Name; name.Margin = new Thickness(0, 0, 0, 12); top.Children.Add(name); }

        lang.ItemsSource = langs.Select(l => l.label).ToList();
        lang.SelectedIndex = Array.FindIndex(langs, l => l.lang == a.Language);
        lang.SelectionChanged += (_, _) => LanguageChanged();
        var langHint = Ui.Label("Steps need no code. Pick a language when you want to go deeper.", muted: true);
        langHint.VerticalAlignment = VerticalAlignment.Center; langHint.Margin = new Thickness(12, 0, 0, 0);
        top.Children.Add(Ui.Label("Written as"));
        top.Children.Add(Ui.Row(lang, langHint));

        // Steps
        speed.ItemsSource = speeds.Select(s => s.label).ToList();
        speed.SelectedIndex = Math.Max(0, Array.FindIndex(speeds, s => Math.Abs(s.speed - a.Speed) < 0.01));
        var speedRow = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        speedRow.Children.Add(Ui.Label("Pauses between steps"));
        speedRow.Children.Add(speed);
        speedRow.Children.Add(Ui.Label("Droner always waits for the right window anyway, so fewer pauses is usually safe.", muted: true));
        DockPanel.SetDock(speedRow, Dock.Top);
        stepsPanel.Children.Add(speedRow);

        var addBtn = Ui.Button("+ Add step ▾", (_, _) => { });
        var menu = new ContextMenu();
        foreach (var (label, make) in StepKinds())
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => AddStep(make());
            menu.Items.Add(item);
        }
        addBtn.ContextMenu = menu;
        addBtn.Click += (_, _) => { menu.PlacementTarget = addBtn; menu.IsOpen = true; };
        var tools = Ui.Row(addBtn,
            Ui.Button("Edit", (_, _) => EditSelected()),
            Ui.Button("Move up", (_, _) => Move(-1)),
            Ui.Button("Move down", (_, _) => Move(1)),
            Ui.Button("Delete", (_, _) => DeleteSelected()));
        DockPanel.SetDock(tools, Dock.Top);
        stepsPanel.Children.Add(tools);
        list.MouseDoubleClick += (_, _) => EditSelected();
        list.KeyDown += (_, e) => { if (e.Key == Key.Delete) DeleteSelected(); };
        stepsPanel.Children.Add(list);

        // Code
        var codeHint = Ui.Label("", muted: true);
        codeHint.Text = "Droner's functions are listed at the top of a new script. The Pause key stops a running script.";
        DockPanel.SetDock(codeHint, Dock.Top);
        codePanel.Children.Add(codeHint);
        codePanel.Children.Add(code);
        code.Text = a.Code;

        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        var middle = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        middle.Children.Add(stepsPanel); middle.Children.Add(codePanel);
        body.Children.Add(middle);

        var test = Ui.Button("▶  Test run", (_, _) => TestRun());
        test.HorizontalAlignment = HorizontalAlignment.Left;
        var outer = new DockPanel();
        Ui.WithButtons(this, body, Save);
        // put Test run in the bottom-left of the button row
        if (Content is Grid g && g.Children[1] is StackPanel buttons)
        {
            g.Children.Remove(buttons);
            var bar = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            buttons.Margin = new Thickness(0);
            DockPanel.SetDock(buttons, Dock.Right);
            bar.Children.Add(buttons); bar.Children.Add(test);
            Grid.SetRow(bar, 1);
            g.Children.Add(bar);
        }
        RefreshList();
        LanguageChanged();
        opened = State();
        openedCode = code.Text;
        Closing += (_, e) =>
        {
            if (DialogResult != true && !App.Quitting && Changed() && !Ui.Confirm(this, "Throw away your changes?")) e.Cancel = true;
        };
    }

    readonly string opened, openedCode;

    string State() => $"{name.Text}\n{lang.SelectedIndex}\n{speed.SelectedIndex}\n{System.Text.Json.JsonSerializer.Serialize(a.Steps)}";

    // an untouched starter script that showed up by switching language isn't the user's work
    bool Changed() => State() != opened || (code.Text != openedCode && !langs.Any(l => l.lang != Lang.Steps && code.Text == Scripting.Starter(l.lang)));

    Lang Current => langs[Math.Max(0, lang.SelectedIndex)].lang;

    void LanguageChanged()
    {
        bool steps = Current == Lang.Steps;
        stepsPanel.Visibility = steps ? Visibility.Visible : Visibility.Collapsed;
        codePanel.Visibility = steps ? Visibility.Collapsed : Visibility.Visible;
        if (!steps && (code.Text.Trim().Length == 0 || langs.Any(l => l.lang != Lang.Steps && code.Text == Scripting.Starter(l.lang))))
            code.Text = Scripting.Starter(Current);
    }

    static (string, Func<Step>)[] StepKinds() =>
    [
        ("Press keys", () => new KeysStep { Keys = "Ctrl+S" }),
        ("Type text", () => new TypeStep()),
        ("Wait", () => new WaitStep()),
        ("Wait for a window", () => new WaitWindowStep()),
        ("Open a program, file or link", () => new RunStep()),
        ("Play another recording", () => new PlayStep()),
        ("Run a bit of code", () => new CodeStep { Code = "" }),
    ];

    void RefreshList(int select = -1)
    {
        list.ItemsSource = a.Steps.Select((s, i) => $"{i + 1}.   {s.Describe(lib)}" + (s.Delay >= 1000 ? $"   (after {s.Delay / 1000.0:0.#} s)" : "")).ToList();
        if (select >= 0 && select < a.Steps.Count) { list.SelectedIndex = select; list.ScrollIntoView(list.SelectedItem); }
    }

    void AddStep(Step s)
    {
        if (!EditStep(s)) return;
        int at = list.SelectedIndex >= 0 ? list.SelectedIndex + 1 : a.Steps.Count;
        a.Steps.Insert(at, s);
        RefreshList(at);
    }

    void EditSelected()
    {
        int i = list.SelectedIndex;
        if (i < 0) return;
        if (EditStep(a.Steps[i])) RefreshList(i);
    }

    void Move(int dir)
    {
        int i = list.SelectedIndex, j = i + dir;
        if (i < 0 || j < 0 || j >= a.Steps.Count) return;
        (a.Steps[i], a.Steps[j]) = (a.Steps[j], a.Steps[i]);
        RefreshList(j);
    }

    void DeleteSelected()
    {
        int i = list.SelectedIndex;
        if (i < 0) return;
        a.Steps.RemoveAt(i);
        RefreshList(Math.Min(i, a.Steps.Count - 1));
    }

    static readonly string[] buttons = ["Left", "Right", "Middle"];
    static readonly string[] langNames = ["Lua", "JavaScript", "PowerShell"];

    bool EditStep(Step s)
    {
        const string delayHint = "Pause before this step, in milliseconds.";
        string[]? v;
        switch (s)
        {
            case ClickStep c:
                v = Prompt.Show(this, "Click", new("Button", c.Button.ToString(), Prompt.Kind.Choice, buttons),
                    new("Clicks", c.Count.ToString(), Prompt.Kind.Choice, ["1", "2"]), new("Pause before (ms)", s.Delay.ToString(), Prompt.Kind.Number, Hint: delayHint));
                if (v == null) return false;
                c.Button = Enum.Parse<Platform.MouseButton>(v[0]); c.Count = int.Parse(v[1]); s.Delay = int.Parse(v[2]);
                return true;
            case DragStep d:
                v = Prompt.Show(this, "Drag", new("Move by X (pixels)", d.Dx.ToString(), Prompt.Kind.Number), new("Move by Y (pixels)", d.Dy.ToString(), Prompt.Kind.Number),
                    new("Pause before (ms)", s.Delay.ToString(), Prompt.Kind.Number, Hint: delayHint));
                if (v == null) return false;
                d.Dx = int.Parse(v[0]); d.Dy = int.Parse(v[1]); s.Delay = int.Parse(v[2]);
                return true;
            case ScrollStep sc:
                v = Prompt.Show(this, "Scroll", new("Notches (positive = up, negative = down)", ((int)Math.Round(sc.Delta / 120.0)).ToString(), Prompt.Kind.Number),
                    new("Pause before (ms)", s.Delay.ToString(), Prompt.Kind.Number, Hint: delayHint));
                if (v == null) return false;
                sc.Delta = int.Parse(v[0]) * 120; s.Delay = int.Parse(v[1]);
                return true;
            case KeysStep k:
                while (true)
                {
                    v = Prompt.Show(this, "Press keys", new("Keys", k.Keys, Hint: "Like Ctrl+S, Enter, Alt+Tab, F5. Several in a row: Ctrl+A Ctrl+C"),
                        new("How many times", k.Repeat.ToString(), Prompt.Kind.Number), new("Pause before (ms)", s.Delay.ToString(), Prompt.Kind.Number, Hint: delayHint));
                    if (v == null) return false;
                    try { KeyCombo.ParseSequence(v[0]); break; }
                    catch (ArgumentException ex) { Ui.Error(this, ex.Message); k.Keys = v[0]; }
                }
                k.Keys = v[0]; k.Repeat = Math.Max(1, int.Parse(v[1])); s.Delay = int.Parse(v[2]);
                return true;
            case TypeStep t:
                bool hidden = t.Secret != null;
                v = Prompt.Show(this, "Type text",
                    new("Text", t.Text, Prompt.Kind.Multi, Hint: hidden ? "Hidden. Leave this empty to keep it, or type new text to replace it." : null),
                    new("Hide this text", hidden ? "Yes" : "No", Prompt.Kind.Choice, ["No", "Yes"], "For passwords: saved encrypted, and only your Windows account on this PC can play it."),
                    new("Pause before (ms)", s.Delay.ToString(), Prompt.Kind.Number, Hint: delayHint));
                if (v == null) return false;
                t.Edit(v[0], v[1] == "Yes"); s.Delay = int.Parse(v[2]);
                return true;
            case WaitStep w:
                v = Prompt.Show(this, "Wait", new Prompt.Field("Milliseconds", w.Ms.ToString(), Prompt.Kind.Number, Hint: "1000 = one second"));
                if (v == null) return false;
                w.Ms = Math.Max(0, int.Parse(v[0]));
                return true;
            case WaitWindowStep ww:
                v = Prompt.Show(this, "Wait for a window", new("Window", ww.Window, Hint: "Part of its title, or the program like photoshop.exe"),
                    new("Give up after (seconds)", (ww.TimeoutMs / 1000).ToString(), Prompt.Kind.Number));
                if (v == null || v[0].Trim().Length == 0) return false;
                ww.Window = v[0].Trim(); ww.TimeoutMs = Math.Max(1, int.Parse(v[1])) * 1000;
                return true;
            case RunStep r:
                v = Prompt.Show(this, "Open", new("Program, file, folder or link", r.Path, Hint: "Like notepad.exe, C:\\Reports\\today.xlsx or https://example.com"),
                    new("Arguments (optional)", r.Args));
                if (v == null || v[0].Trim().Length == 0) return false;
                r.Path = v[0].Trim().Trim('"'); r.Args = v[1];
                return true;
            case PlayStep p:
                var others = lib.Recordings.Where(x => x.Id != a.Id).ToList();
                if (others.Count == 0) { Ui.Error(this, "There are no other recordings to play yet."); return false; }
                v = Prompt.Show(this, "Play another recording", new Prompt.Field("Recording", lib.Recording(p.RecordingId)?.Name ?? others[0].Name, Prompt.Kind.Choice, others.Select(x => x.Name).ToArray()));
                if (v == null) return false;
                p.RecordingId = others.First(x => x.Name == v[0]).Id;
                return true;
            case CodeStep cs:
                var langName = cs.Language == Lang.Steps ? "Lua" : ActionDef.LangName(cs.Language);
                v = Prompt.Show(this, "Run a bit of code", new("Language", langName, Prompt.Kind.Choice, langNames),
                    new("Code", cs.Code.Length > 0 ? cs.Code : "press(\"ctrl+s\")", Prompt.Kind.Multi, Hint: "Same functions as full scripts: press, type, click, wait, waitwindow, play, …"));
                if (v == null) return false;
                cs.Language = Enum.Parse<Lang>(v[0]); cs.Code = v[1];
                return true;
        }
        return false;
    }

    void Apply()
    {
        if (name.Text.Trim().Length > 0) a.Name = name.Text.Trim();
        a.Language = Current;
        a.Code = Current == Lang.Steps ? a.Code : code.Text;
        a.Speed = speeds[Math.Max(0, speed.SelectedIndex)].speed;
    }

    bool Save()
    {
        Apply();
        return true;
    }

    void TestRun()
    {
        Apply();
        if (!Player.Start(a,fromHotkey: false)) Ui.Error(this, "Something is already playing. Press Pause to stop it.");
    }
}
