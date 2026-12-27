using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Droner.Platform;

namespace Droner.Core;

public enum Lang { Steps, Lua, JavaScript, PowerShell }

public sealed class Library
{
    public int Format { get; set; } = 1;
    public List<ActionDef> Recordings { get; set; } = [];
    public List<HotkeyDef> Hotkeys { get; set; } = [];
    public List<RadialDef> Radials { get; set; } = [];
    public AppSettings Settings { get; set; } = new();

    public ActionDef? Recording(string? id) => id == null ? null : Recordings.FirstOrDefault(r => r.Id == id);
    public ActionDef? Resolve(ActionRef? r) => r == null ? null : r.RecordingId != null ? Recording(r.RecordingId) : r.Own;
}

public sealed class AppSettings
{
    public string StopKey { get; set; } = "Pause";
    public int WaitTimeoutMs { get; set; } = 5000;
    public bool HotkeysPaused { get; set; }
    public bool TrayHintShown { get; set; }
}

public static class Ids { public static string New() => Guid.NewGuid().ToString("N")[..12]; }

/// <summary>Something Droner can run: a list of steps, or code in one of the script languages.</summary>
public sealed class ActionDef
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public Lang Language { get; set; } = Lang.Steps;
    public List<Step> Steps { get; set; } = [];
    public string Code { get; set; } = "";
    /// <summary>1 = recorded pauses as-is, 0.5 = twice as fast, 0 = no recorded pauses (smart waits only).</summary>
    public double Speed { get; set; } = 1;
    public DateTime Created { get; set; } = DateTime.Now;

    public ActionDef Clone() => Store.Clone(this);

    public string Summary()
    {
        if (Language != Lang.Steps)
        {
            var first = Code.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("--") && !l.StartsWith("//") && !l.StartsWith('#'));
            return $"{LangName(Language)} script" + (first != null ? $" · {Trim(first, 50)}" : "");
        }
        if (Steps.Count == 0) return "No steps yet";
        if (Steps.Count == 1) return Steps[0].Describe(Store.Lib);
        var apps = Steps.Select(s => s.AppName()).Where(a => a != null).Distinct().Take(3).ToList();
        return $"{Steps.Count} step{(Steps.Count == 1 ? "" : "s")}" + (apps.Count > 0 ? " · " + string.Join(", ", apps) : "");
    }

    public static string LangName(Lang l) => l switch { Lang.Steps => "Steps", Lang.JavaScript => "JavaScript", _ => l.ToString() };
    public static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}

/// <summary>What a hotkey or radial slice does: play a recording, or its own action.</summary>
public sealed class ActionRef
{
    public string? RecordingId { get; set; }
    public ActionDef? Own { get; set; }
}

/// <summary>Which window something applies to. Empty fields match anything.</summary>
public sealed class WindowMatch
{
    public string? Exe { get; set; }
    public string? Title { get; set; }
    public string? Class { get; set; }

    [JsonIgnore] public bool IsEmpty => string.IsNullOrWhiteSpace(Exe) && string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Class);

    public bool Matches(WinInfo w) =>
        (string.IsNullOrWhiteSpace(Exe) || string.Equals(Exe, w.Exe, StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(Title) || w.Title.Contains(Title, StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(Class) || Win.NormClass(Class) == Win.NormClass(w.Class));

    /// <summary>"Photoshop", "Photoshop · title has “Export”", "windows titled “Notes”".</summary>
    public string Describe()
    {
        if (IsEmpty) return "Anywhere";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Exe)) parts.Add(Win.AppName(Exe));
        if (!string.IsNullOrWhiteSpace(Title)) parts.Add($"title has “{Title}”");
        if (!string.IsNullOrWhiteSpace(Class)) parts.Add($"type {Class}");
        return string.Join(" · ", parts);
    }

    /// <summary>A name typed in a script or step: "photoshop.exe" means the program, anything else part of the title.</summary>
    public static WindowMatch FromName(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new() { Exe = name.Trim() } : new() { Title = name.Trim() };
}

public sealed class HotkeyDef
{
    public string Id { get; set; } = Ids.New();
    public string Keys { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public WindowMatch? Target { get; set; }
    public ActionRef Does { get; set; } = new();
}

public enum HubStyle { Empty, Filled, Text, Image, None }

public sealed class RadialDef
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Keys { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public WindowMatch? Target { get; set; }
    public List<SliceDef> Slices { get; set; } = [];
    public HubStyle Hub { get; set; } = HubStyle.Filled;
    public double HubSize { get; set; } = 64;      // diameter
    public string HubText { get; set; } = "";
    public string HubImage { get; set; } = "";
    public bool AutoSize { get; set; } = true;      // grow the wheel as slices are added
    public double Size { get; set; } = 130;         // outer radius: the minimum when AutoSize, exact otherwise
    public double SliceWidth { get; set; } = 90;    // preferred width of each slice along its middle
}

public sealed class SliceDef
{
    public string Label { get; set; } = "";
    public ActionRef Does { get; set; } = new();
}

// ---------- Steps ----------

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ClickStep), "click")]
[JsonDerivedType(typeof(DragStep), "drag")]
[JsonDerivedType(typeof(ScrollStep), "scroll")]
[JsonDerivedType(typeof(KeysStep), "keys")]
[JsonDerivedType(typeof(TypeStep), "type")]
[JsonDerivedType(typeof(WaitStep), "wait")]
[JsonDerivedType(typeof(WaitWindowStep), "waitwindow")]
[JsonDerivedType(typeof(RunStep), "run")]
[JsonDerivedType(typeof(PlayStep), "play")]
[JsonDerivedType(typeof(CodeStep), "code")]
public abstract class Step
{
    /// <summary>Pause before this step, as recorded (ms).</summary>
    public int Delay { get; set; }
    public abstract string Describe(Library lib);
    public virtual string? AppName() => null;
}

/// <summary>A window as it was at record time.</summary>
public sealed class WinSnap
{
    public string Exe { get; set; } = "";
    public string Class { get; set; } = "";
    public string Title { get; set; } = "";
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int Dpi { get; set; } = 96;

    public string Describe()
    {
        var app = Win.AppName(Exe);
        return string.IsNullOrWhiteSpace(Title) || Title.Equals(app, StringComparison.OrdinalIgnoreCase) ? app : $"{app} · “{ActionDef.Trim(Title, 32)}”";
    }
}

public sealed class ElementInfo
{
    public string Name { get; set; } = "";
    public string AutomationId { get; set; } = "";
    public int ControlTypeId { get; set; }
    public string ControlType { get; set; } = "";
    public string ClassName { get; set; } = "";
    public double FracX { get; set; } = 0.5;   // where inside the element the click was
    public double FracY { get; set; } = 0.5;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsPassword { get; set; }
}

/// <summary>Everything recorded about a click spot, so playback can find it again.</summary>
public sealed class Target
{
    public WinSnap Window { get; set; } = new();
    public int X { get; set; }
    public int Y { get; set; }
    public ElementInfo? Element { get; set; }
    public string? Image { get; set; }

    public string Describe()
    {
        var e = Element;
        if (e != null && !string.IsNullOrWhiteSpace(e.Name) && e.Name.Length <= 40)
            return $"“{e.Name}”" + (string.IsNullOrEmpty(e.ControlType) ? "" : $" {e.ControlType}");
        var w = Window;
        if (w.Width > 0 && w.Height > 0)
            return $"a spot ({(X - w.Left) * 100 / w.Width}% across, {(Y - w.Top) * 100 / w.Height}% down)";
        return $"({X}, {Y})";
    }
}

public sealed class ClickStep : Step
{
    public MouseButton Button { get; set; }
    public int Count { get; set; } = 1;
    public Target At { get; set; } = new();
    public Mods Mods { get; set; } // held during the click; absent in old files = none
    public override string Describe(Library lib)
    {
        var kind = Count == 2 ? "Double-click" : Button switch { MouseButton.Right => "Right-click", MouseButton.Middle => "Middle-click", _ => "Click" };
        if (Mods != Mods.None) kind = KeyCombo.Prefix(Mods) + kind.ToLowerInvariant();
        return $"{kind} {At.Describe()} in {At.Window.Describe()}";
    }
    public override string? AppName() => Win.AppName(At.Window.Exe);
}

public sealed class DragStep : Step
{
    public MouseButton Button { get; set; }
    public Target From { get; set; } = new();
    public int Dx { get; set; }
    public int Dy { get; set; }
    public Mods Mods { get; set; } // held during the drag; absent in old files = none
    public override string Describe(Library lib) =>
        $"{(Mods == Mods.None ? "Drag" : KeyCombo.Prefix(Mods) + "drag")} from {From.Describe()} by ({Dx}, {Dy}) in {From.Window.Describe()}";
    public override string? AppName() => Win.AppName(From.Window.Exe);
}

public sealed class ScrollStep : Step
{
    public int Delta { get; set; }          // 120 per wheel notch; positive = up / right
    public bool Horizontal { get; set; }
    public Target At { get; set; } = new();
    public Mods Mods { get; set; } // held while scrolling; absent in old files = none
    public override string Describe(Library lib)
    {
        int notches = Math.Max(1, (int)Math.Round(Math.Abs(Delta) / 120.0));
        string dir = Horizontal ? (Delta > 0 ? "right" : "left") : (Delta > 0 ? "up" : "down");
        var kind = Mods == Mods.None ? "Scroll" : KeyCombo.Prefix(Mods) + "scroll";
        return $"{kind} {dir} {notches}× in {At.Window.Describe()}";
    }
    public override string? AppName() => Win.AppName(At.Window.Exe);
}

public sealed class KeysStep : Step
{
    public string Keys { get; set; } = "";
    public int Repeat { get; set; } = 1;
    public WinSnap? In { get; set; }
    public override string Describe(Library lib) => $"Press {Keys}" + (Repeat > 1 ? $" ×{Repeat}" : "") + (In != null ? $" in {In.Describe()}" : "");
    public override string? AppName() => In == null ? null : Win.AppName(In.Exe);
}

public sealed class TypeStep : Step
{
    public string Text { get; set; } = "";
    /// <summary>Set instead of Text for a password: encrypted so only this Windows user on this PC can read it.</summary>
    public string? Secret { get; set; }
    public WinSnap? In { get; set; }
    /// <summary>While recording: the focused box was confirmed to be an ordinary one / to hide what's typed.</summary>
    [JsonIgnore] public bool Normal, Password;

    public void Hide()
    {
        Secret = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(Text), null, DataProtectionScope.CurrentUser));
        Text = "";
    }

    /// <summary>The text to type. Throws CryptographicException or FormatException if this user can't read it.</summary>
    public string Reveal() =>
        Secret == null ? Text : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Secret), null, DataProtectionScope.CurrentUser));

    /// <summary>What the editor saves. It never shows hidden text, so an empty box keeps it.</summary>
    public void Edit(string text, bool hide)
    {
        if (text.Length == 0 && Secret != null) return;
        Secret = null;
        Text = text;
        if (hide && text.Length > 0) Hide();
    }

    public override string Describe(Library lib) =>
        (Secret != null ? "Type ••••••" : $"Type “{ActionDef.Trim(Text.Replace("\n", "⏎"), 48)}”") + (In != null ? $" in {In.Describe()}" : "");
    public override string? AppName() => In == null ? null : Win.AppName(In.Exe);
}

public sealed class WaitStep : Step
{
    public int Ms { get; set; } = 500;
    public override string Describe(Library lib) => $"Wait {Ms / 1000.0:0.##} s";
}

public sealed class WaitWindowStep : Step
{
    public string Window { get; set; } = "";
    public int TimeoutMs { get; set; } = 10000;
    public override string Describe(Library lib) => $"Wait for the “{Window}” window (up to {TimeoutMs / 1000} s)";
}

public sealed class RunStep : Step
{
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public override string Describe(Library lib) => $"Open {System.IO.Path.GetFileName(Path)}" + (Args.Length > 0 ? $" {Args}" : "");
}

public sealed class PlayStep : Step
{
    public string RecordingId { get; set; } = "";
    public override string Describe(Library lib) => $"Play “{lib.Recording(RecordingId)?.Name ?? "(deleted recording)"}”";
}

public sealed class CodeStep : Step
{
    public Lang Language { get; set; } = Lang.Lua;
    public string Code { get; set; } = "";
    public override string Describe(Library lib)
    {
        var first = Code.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "(empty)";
        return $"Run {ActionDef.LangName(Language)}: {ActionDef.Trim(first, 50)}";
    }
}
