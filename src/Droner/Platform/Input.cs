using System.Runtime.InteropServices;
using Droner.Core;
using static Droner.Platform.Native;

namespace Droner.Platform;

public enum MouseButton { Left, Right, Middle }

/// <summary>Sends keyboard and mouse input. Everything is tagged with Hooks.Magic.</summary>
public static class Input
{
    static readonly int size = Marshal.SizeOf<INPUT>();

    static INPUT Key(int vk, bool up)
    {
        uint flags = up ? KEYEVENTF_KEYUP : 0;
        if (IsExtended(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
        return new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0), dwFlags = flags, dwExtraInfo = Hooks.Magic } } };
    }

    static INPUT Mouse(uint flags, uint data = 0) =>
        new() { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = Hooks.Magic } } };

    static bool IsExtended(int vk) => vk is >= 0x21 and <= 0x2E or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5 or >= 0xAD and <= 0xB3;

    static void Send(params INPUT[] inputs) { if (inputs.Length > 0) SendInput((uint)inputs.Length, inputs, size); }

    public static void KeyDown(int vk) => Send(Key(vk, false));
    public static void KeyUp(int vk) => Send(Key(vk, true));

    static readonly (Mods mod, int vk)[] modKeys = [(Mods.Ctrl, 0xA2), (Mods.Alt, 0xA4), (Mods.Shift, 0xA0), (Mods.Win, 0x5B)];

    /// <summary>Presses (or releases, in reverse order) the given modifiers.</summary>
    public static void HoldMods(Mods mods, bool up)
    {
        if (up) foreach (var (m, vk) in modKeys.Reverse()) { if (mods.HasFlag(m)) KeyUp(vk); }
        else foreach (var (m, vk) in modKeys) { if (mods.HasFlag(m)) KeyDown(vk); }
    }

    public static void Combo(KeyCombo c)
    {
        if (c.IsMouse)
        {
            HoldMods(c.Mods, false);
            MouseVk(c.Vk, false); MouseVk(c.Vk, true);
            HoldMods(c.Mods, true);
            return;
        }
        var list = new List<INPUT>();
        foreach (var (m, vk) in modKeys) if (c.Mods.HasFlag(m)) list.Add(Key(vk, false));
        list.Add(Key(c.Vk, false)); list.Add(Key(c.Vk, true));
        foreach (var (m, vk) in modKeys.Reverse()) if (c.Mods.HasFlag(m)) list.Add(Key(vk, true));
        Send([.. list]);
    }

    public static void Text(string text, CancellationToken ct)
    {
        foreach (var ch in text)
        {
            ct.ThrowIfCancellationRequested(); // between characters, so no key is ever left down
            if (ch == '\r') continue;
            if (ch == '\n') { Combo(new KeyCombo(Mods.None, 0x0D)); continue; }
            if (ch == '\t') { Combo(new KeyCombo(Mods.None, 0x09)); continue; }
            Send(
                new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE, dwExtraInfo = Hooks.Magic } } },
                new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, dwExtraInfo = Hooks.Magic } } });
        }
    }

    public static void MoveTo(int x, int y) => SetCursorPos(x, y);

    public static (int X, int Y) CursorPos() { GetCursorPos(out var p); return (p.X, p.Y); }

    public static void Button(MouseButton b, bool up) => Send(Mouse(b switch
    {
        MouseButton.Right => up ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_RIGHTDOWN,
        MouseButton.Middle => up ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_MIDDLEDOWN,
        _ => up ? MOUSEEVENTF_LEFTUP : MOUSEEVENTF_LEFTDOWN,
    }));

    static void MouseVk(int vk, bool up)
    {
        switch (vk)
        {
            case 1: Button(MouseButton.Left, up); break;
            case 2: Button(MouseButton.Right, up); break;
            case 4: Button(MouseButton.Middle, up); break;
            case 5 or 6: Send(Mouse(up ? MOUSEEVENTF_XUP : MOUSEEVENTF_XDOWN, vk == 5 ? 1u : 2u)); break;
        }
    }

    public static void Click(int x, int y, MouseButton b, int count)
    {
        MoveTo(x, y);
        Thread.Sleep(15); // let the app see the hover before the press
        for (int i = 0; i < Math.Max(1, count); i++)
        {
            Button(b, false); Button(b, true);
            if (i + 1 < count) Thread.Sleep(30);
        }
    }

    public static void Wheel(int delta, bool horizontal) =>
        Send(Mouse(horizontal ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL, unchecked((uint)delta)));

    /// <summary>Hides the Start menu / menu bar that Windows opens when Win or Alt is released alone.</summary>
    public static void MaskMenuKey() { KeyDown(0xE8); KeyUp(0xE8); }

    /// <summary>A hotkey's own modifiers are often still held when its action starts: wait briefly, then release them logically.</summary>
    public static void ReleaseHeldModifiers()
    {
        for (int i = 0; i < 20 && Hooks.CurrentMods() != Mods.None; i++) Thread.Sleep(20);
        foreach (var vk in new[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                if (vk is 0xA4 or 0xA5 or 0x5B or 0x5C) MaskMenuKey();
                KeyUp(vk);
            }
    }
}
