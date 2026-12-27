namespace Droner.Core;

[Flags]
public enum Mods { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Win = 8 }

/// <summary>A key or mouse button plus modifiers, written like "Ctrl+Shift+S" or "Alt+XButton1".</summary>
public readonly record struct KeyCombo(Mods Mods, int Vk)
{
    public bool IsMouse => Vk is 1 or 2 or 4 or 5 or 6;
    public bool IsEmpty => Vk == 0;

    public override string ToString()
    {
        if (Vk == 0) return "";
        return Prefix(Mods) + KeyNames.Name(Vk);
    }

    /// <summary>"Ctrl+Shift+" (empty when no modifiers).</summary>
    public static string Prefix(Mods m)
    {
        var s = "";
        if (m.HasFlag(Mods.Ctrl)) s += "Ctrl+";
        if (m.HasFlag(Mods.Alt)) s += "Alt+";
        if (m.HasFlag(Mods.Shift)) s += "Shift+";
        if (m.HasFlag(Mods.Win)) s += "Win+";
        return s;
    }

    public static bool TryParse(string? text, out KeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var mods = Mods.None;
        int vk = 0;
        foreach (var raw in text.Trim().Split('+'))
        {
            var p = raw.Trim();
            if (p.Length == 0) return false;
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Mods.Ctrl; continue;
                case "alt": mods |= Mods.Alt; continue;
                case "shift": mods |= Mods.Shift; continue;
                case "win" or "windows": mods |= Mods.Win; continue;
            }
            if (vk != 0) return false; // two non-modifier keys
            var v = KeyNames.Vk(p);
            if (v == null) return false;
            vk = v.Value;
        }
        // Win or Alt on its own is a tap of that key
        if (vk == 0 && mods is Mods.Win or Mods.Alt) (vk, mods) = (mods == Mods.Win ? 0x5B : 0xA4, Mods.None);
        if (vk == 0) return false;
        combo = new KeyCombo(mods, vk);
        return true;
    }

    /// <summary>"ctrl+a ctrl+c enter" → three combos. Throws with a readable message on a bad name.</summary>
    public static List<KeyCombo> ParseSequence(string text)
    {
        var list = new List<KeyCombo>();
        foreach (var part in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParse(part, out var c)) throw new ArgumentException($"\"{part}\" isn't a key Droner knows. Examples: ctrl+s, enter, f5, alt+tab.");
            list.Add(c);
        }
        return list;
    }
}

public static class KeyNames
{
    static readonly Dictionary<string, int> byName = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<int, string> byVk = new();

    static void Add(int vk, params string[] names)
    {
        foreach (var n in names) byName[n] = vk;
        byVk.TryAdd(vk, names[0]);
    }

    static KeyNames()
    {
        for (char c = 'A'; c <= 'Z'; c++) Add(c, c.ToString());
        for (int i = 0; i <= 9; i++) Add('0' + i, i.ToString());
        for (int i = 1; i <= 24; i++) Add(0x6F + i, "F" + i);
        for (int i = 0; i <= 9; i++) Add(0x60 + i, "Numpad" + i);
        Add(0x0D, "Enter", "Return"); Add(0x09, "Tab"); Add(0x1B, "Esc", "Escape"); Add(0x20, "Space");
        Add(0x08, "Backspace", "Back"); Add(0x2E, "Delete", "Del"); Add(0x2D, "Insert", "Ins");
        Add(0x24, "Home"); Add(0x23, "End"); Add(0x21, "PgUp", "PageUp"); Add(0x22, "PgDn", "PageDown");
        Add(0x25, "Left"); Add(0x26, "Up"); Add(0x27, "Right"); Add(0x28, "Down");
        Add(0x2C, "PrintScreen", "PrtSc"); Add(0x13, "Pause", "Break"); Add(0x14, "CapsLock");
        Add(0x91, "ScrollLock"); Add(0x90, "NumLock"); Add(0x5D, "Apps", "Menu");
        Add(0xBA, ";", "Semicolon"); Add(0xBB, "=", "Equals"); Add(0xBC, "Comma", ","); Add(0xBD, "-", "Minus");
        Add(0xBE, ".", "Period"); Add(0xBF, "/", "Slash"); Add(0xC0, "`", "Backtick"); Add(0xDB, "[", "LBracket");
        Add(0xDC, "\\", "Backslash"); Add(0xDD, "]", "RBracket"); Add(0xDE, "'", "Quote");
        Add(0x6A, "NumpadMultiply"); Add(0x6B, "NumpadAdd", "NumpadPlus"); Add(0x6D, "NumpadSubtract", "NumpadMinus");
        Add(0x6E, "NumpadDecimal"); Add(0x6F, "NumpadDivide");
        Add(0xAD, "VolumeMute"); Add(0xAE, "VolumeDown"); Add(0xAF, "VolumeUp");
        Add(0xB0, "MediaNext"); Add(0xB1, "MediaPrev"); Add(0xB2, "MediaStop"); Add(0xB3, "MediaPlayPause");
        Add(0x01, "LButton"); Add(0x02, "RButton"); Add(0x04, "MButton", "MiddleButton");
        Add(0x05, "XButton1", "MouseBack"); Add(0x06, "XButton2", "MouseForward");
        Add(0x5B, "Win"); Add(0xA4, "Alt"); // tapped on their own
    }

    public static string Name(int vk) => byVk.TryGetValue(vk, out var n) ? n : $"Key{vk}";

    public static int? Vk(string name)
    {
        if (byName.TryGetValue(name, out var v)) return v;
        if (name.StartsWith("Key", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(3), out var n) && n is > 0 and < 256) return n;
        return null;
    }

    public static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C;
}
