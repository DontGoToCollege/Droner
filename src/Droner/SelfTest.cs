using Droner.Core;
using Droner.Engine;
using Droner.Platform;

namespace Droner;

/// <summary>`Droner.exe --selftest`: checks the logic that doesn't need real input. Exit code = number of failures.</summary>
public static class SelfTest
{
    public static RadialDef SampleMenu() => new()
    {
        Name = "Sample",
        Slices = [new() { Label = "Undo" }, new() { Label = "Redo" }, new() { Label = "Brush" }, new() { Label = "Eraser" }, new() { Label = "Export as PNG" }, new() { Label = "Save" }],
    };

    public static int Run(TextWriter o)
    {
        int fails = 0;
        void Check(string name, bool ok) { o.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}"); if (!ok) fails++; }

        // Modified clicks survive saving; old files without Mods load as none
        var cs = Store.Clone<Step>(new ClickStep { Mods = Mods.Ctrl | Mods.Shift });
        Check("click mods round-trip", cs is ClickStep { Mods: Mods.Ctrl | Mods.Shift });
        var old = System.Text.Json.JsonSerializer.Deserialize<Step>("{\"kind\":\"click\",\"Button\":\"Left\"}", new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });
        Check("old click loads with no mods", old is ClickStep { Mods: Mods.None });

        // Key combos
        Check("parse Ctrl+Shift+S", KeyCombo.TryParse("ctrl+shift+s", out var c) && c.Mods == (Mods.Ctrl | Mods.Shift) && c.Vk == 'S' && c.ToString() == "Ctrl+Shift+S");
        Check("parse mouse button", KeyCombo.TryParse("Alt+XButton1", out var m) && m.IsMouse && m.ToString() == "Alt+XButton1");
        Check("parse minus key", KeyCombo.TryParse("Ctrl+-", out var mi) && mi.Vk == 0xBD);
        Check("comma survives a key sequence", KeyCombo.ParseSequence(new KeyCombo(Mods.Ctrl, 0xBC).ToString()) is [{ Vk: 0xBC }]);
        Check("reject two keys", !KeyCombo.TryParse("a+b", out _));
        Check("sequence", KeyCombo.ParseSequence("ctrl+a ctrl+c enter").Count == 3);
        bool threw = false; try { KeyCombo.ParseSequence("ctrl+nope"); } catch (ArgumentException) { threw = true; }
        Check("bad key name explains itself", threw);

        // Win or Alt tapped on their own
        foreach (var (key, code) in new[] { ("Win", 0x5B), ("Alt", 0xA4) })
            Check($"parse lone {key}", KeyCombo.TryParse(key.ToLowerInvariant(), out var lone) && lone is { Mods: Mods.None } && lone.Vk == code && lone.ToString() == key);
        Check("reject two lone modifiers", !KeyCombo.TryParse("ctrl+win", out _) && !KeyCombo.TryParse("ctrl", out _));
        var tap = new ModTap();
        int Tap(params (int vk, bool down)[] keys) { int got = 0; foreach (var (vk, down) in keys) got += tap.Key(vk, down, false); return got; }
        Check("tap: Win down and up", Tap((0x5B, true), (0x5B, true), (0x5B, false)) == 0x5B);
        Check("tap: Win+E isn't one", Tap((0x5B, true), ('E', true), ('E', false), (0x5B, false)) == 0);
        tap.Key(0xA4, true, false); tap.Spoil(); tap.Key(0xA4, true, false);
        Check("tap: Alt+click isn't one, even with auto-repeat", tap.Key(0xA4, false, false) == 0);
        tap.Key(0xA4, true, true);
        Check("tap: Ctrl+Alt isn't one", tap.Key(0xA4, false, false) == 0);

        // Waiting for the clicked thing
        Check("wait: a control gets the whole time left and is never clicked blind", Locator.Patience(true, true, 4200) == (4200, true));
        Check("wait: a picture alone gets a moment", Locator.Patience(false, true, 4200) == (1500, false) && Locator.Patience(false, true, 900) == (900, false));
        Check("wait: no clue, no wait", Locator.Patience(false, false, 4200) == (0, false));

        // Passwords: never plain in the library
        var pw = new TypeStep { Text = "hunter2-ÄÖ" };
        pw.Hide();
        var saved = System.Text.Json.JsonSerializer.Serialize<Step>(pw);
        Check("password: saved encrypted, reads back", pw.Text == "" && !saved.Contains("hunter2") && Store.Clone<Step>(pw) is TypeStep back && back.Reveal() == "hunter2-ÄÖ" && back.Describe(new Library()) == "Type ••••••");
        pw.Edit("", false);
        Check("password: an empty edit keeps it", pw.Secret != null && pw.Reveal() == "hunter2-ÄÖ");
        pw.Edit("new-one", true);
        var replaced = pw.Secret != null && pw.Text == "" && pw.Reveal() == "new-one";
        pw.Edit("plain", false);
        Check("password: typing replaces it", replaced && pw.Secret == null && pw.Text == "plain");
        ClickStep Box(bool password) => new() { At = new Target { Element = new ElementInfo { IsPassword = password } } };
        TypeStep Typed(bool normal = true, bool password = false) => new() { Text = "x", Normal = normal, Password = password };
        TypeStep user = Typed(), secret = Typed(password: true), unchecked_ = Typed(normal: false), clicked = Typed(), more = Typed(), after = Typed();
        Recorder.Seal([Box(false), user, new KeysStep { Keys = "Tab" }, secret, new KeysStep { Keys = "Enter" }, unchecked_,
            Box(true), clicked, new KeysStep { Keys = "Backspace" }, more, new KeysStep { Keys = "Tab" }, after]);
        Check("password: hidden when the box says so, when unchecked, or after clicking a password box",
            user.Text == "x" && after.Text == "x" && new[] { secret, unchecked_, clicked, more }.All(t => t.Secret != null && t.Text == ""));
        ClickStep Edit(bool password) => new() { At = new Target { Element = new ElementInfo { ControlType = "text box", IsPassword = password } } };
        TypeStep quick = Typed(normal: false), later = Typed(normal: false), seen = Typed(password: true), inPw = Typed(normal: false), elsewhere = Typed(normal: false);
        Recorder.Seal([Edit(false), quick, later, Edit(false), seen, Edit(true), inPw, Box(false), elsewhere]);
        Check("password: text straight after clicking an ordinary text box stays readable",
            quick.Text == "x" && new[] { later, seen, inPw, elsewhere }.All(t => t.Secret != null && t.Text == ""));

        // Scroll with modifiers
        var ss = Store.Clone<Step>(new ScrollStep { Delta = 120, Mods = Mods.Ctrl });
        Check("scroll mods round-trip", ss is ScrollStep { Mods: Mods.Ctrl } && ss.Describe(new Library()).StartsWith("Ctrl+scroll up"));

        Check("recording: no pause before the first step", Recorder.Pause(0, 2500) == 0 && Recorder.Pause(1, 2500) == 2500 && Recorder.Pause(1, 9000) == 3000);

        // Stop key inside long typing (only "\r", which is never sent, so a failure types nothing)
        bool typingStopped = false;
        try { Input.Text("\r\r", new CancellationToken(true)); } catch (OperationCanceledException) { typingStopped = true; }
        Check("stop key breaks off long typing", typingStopped);

        Check("PowerShell starter changes no files", !System.Text.RegularExpressions.Regex.IsMatch(Scripting.Starter(Lang.PowerShell), @"(Remove|Set|New|Move|Clear|Rename)-\w+|\bdel\b|\brm\b"));

        // The hook watchdog reinstalls only when Raw Input saw input a hook didn't
        Check("hooks: reinstall only when raw input runs ahead", Hooks.Dropped(9000, 5000) && !Hooks.Dropped(5010, 5000) && !Hooks.Dropped(5000, 9000) && Hooks.Dropped(int.MinValue + 3000, int.MaxValue - 100));

        // A trigger whose key-up was lost with the hooks must fire again afterwards
        int presses = 0;
        Triggers.Capture = _ => presses++;
        var f13 = new KeyEvent(0x7C, true, false);
        Triggers.OnKey(f13); Triggers.OnKey(f13); Triggers.Forget(); Triggers.OnKey(f13);
        Triggers.Capture = null; Triggers.Forget();
        Check("hooks: a lost key-up doesn't eat the next press", presses == 2);

        // Window classes
        Check("class: hex stripped", Win.NormClass("Afx:00400000:8:00010003:00000000:0") == Win.NormClass("Afx:00A30000:8:00010005:00000000:0"));
        Check("class: wpf tag stripped", Win.NormClass("HwndWrapper[Photoshop;;1b2c3d4e-0000-1111-2222-333344445555]") == Win.NormClass("HwndWrapper[Photoshop;;99999999-aaaa-bbbb-cccc-ddddeeeeffff]"));
        Check("class: plain kept", Win.NormClass("Chrome_WidgetWin_1") == "Chrome_WidgetWin_1");

        // Anchoring when a window resizes
        Check("axis: left edge keeps offset", Locator.Axis(50, 1000, 1400) == 50);
        Check("axis: right edge keeps distance", Locator.Axis(950, 1000, 1400) == 1350);
        Check("axis: middle scales", Locator.Axis(500, 1000, 1400) == 700);
        var t = new Target { Window = new WinSnap { Left = 100, Top = 100, Width = 1000, Height = 800, Dpi = 96 }, X = 1080, Y = 130 };
        var (px, py) = Locator.Predict(t, new Native.RECT { Left = 0, Top = 0, Right = 1600, Bottom = 900 }, 96);
        Check("predict: top-right button follows the corner", px == 1580 && py == 30);
        var (dx, dy) = Locator.Predict(t, new Native.RECT { Left = 100, Top = 100, Right = 2100, Bottom = 1700 }, 192);
        Check("predict: DPI doubles offsets", dx == 100 + 1960 && dy == 100 + 60);

        // Radial geometry
        var menu = SampleMenu();
        Check("radial: top-right of center is slice 0", RadialLayout.Hit(menu, 30, -100, false) == 0);
        Check("radial: top-left is the last slice", RadialLayout.Hit(menu, -30, -100, false) == 5);
        Check("radial: center is the hub", RadialLayout.Hit(menu, 2, 2, false) == -1);
        Check("radial: far away is outside", RadialLayout.Hit(menu, 900, 0, false) == -2 && RadialLayout.Hit(menu, 900, 0, true) >= 0);
        double small = RadialLayout.Outer(menu);
        for (int i = 0; i < 14; i++) menu.Slices.Add(new SliceDef { Label = "x" });
        double big = RadialLayout.Outer(menu);
        Check("radial: grows with slices", big > small);
        menu.AutoSize = false;
        Check("radial: fixed size stays put", RadialLayout.Outer(menu) == menu.Size);

        // Image matching
        var rnd = new Random(7);
        var hayBytes = new byte[300 * 200];
        for (int i = 0; i < hayBytes.Length; i++) hayBytes[i] = (byte)rnd.Next(256);
        var hay = new Gray(300, 200, hayBytes);
        var needle = new byte[40 * 40];
        for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++) needle[y * 40 + x] = hay[x + 173, y + 91];
        var n = new Gray(40, 40, needle);
        var (fx, fy, score) = Pixels.Find(hay, n, 1, 0, 0);
        Check("image: finds the exact spot", fx == 173 && fy == 91 && score == 0);
        // a list with the same button on every row, some at odd positions (between the steps of the whole-window search)
        var rows = new Gray(300, 1000, new byte[300 * 1000]);
        for (int r = 0; r < 20; r++)
            for (int y = 0; y < 40; y++) Array.Copy(needle, y * 40, rows.P, (r * 47 + 3 + y) * 300 + 101 + r % 2, 40);
        foreach (int stride in new[] { 1, 2 })
        {
            var (rx, ry, rs) = Pixels.Find(rows, n, stride, 100, 13 * 47 + 8);
            Check($"image: among identical icons, the one nearest where it should be (stride {stride})", rs == 0 && rx == 102 && ry == 13 * 47 + 3);
        }
        Check("image: encode round trip", Pixels.Decode(Pixels.Encode(n)) is { W: 40, H: 40 } d && d.P.SequenceEqual(n.P));
        Check("image: flat area has no detail", !Pixels.HasDetail(new Gray(40, 40, new byte[1600])) && Pixels.HasDetail(n));

        // Speed on a real screen (reads pixels only)
        var screen = Pixels.Capture(0, 0, 1920, 1080);
        var snip = new byte[40 * 40];
        for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++) snip[y * 40 + x] = screen[x + 900, y + 500];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var found = Pixels.Find(screen, new Gray(40, 40, snip), 2, 900, 500);
        sw.Stop();
        o.WriteLine($"     (whole-screen image search took {sw.ElapsedMilliseconds} ms, score {found.Score:0.#})");
        Check("image: whole-screen search is quick", sw.ElapsedMilliseconds < 8000); // only catches a pathologically slow search; varies 0.4-3 s on a busy PC

        // Scripts (no input sent: only wait and print)
        var lib = new Library();
        void Script(string name, Lang lang, string code, string? expectError = null)
        {
            try { Scripting.Run(lang, code, new ScriptApi(lib, CancellationToken.None, 0), CancellationToken.None); Check(name, expectError == null); }
            catch (StepFailed f) { Check(name + (expectError == null ? $" ({f.Message})" : ""), expectError != null && f.Message.Contains(expectError)); }
        }
        Script("lua runs", Lang.Lua, "local x = 0 for i=1,10 do x = x + i end wait(1) print('lua', x)");
        Script("js runs", Lang.JavaScript, "let x = 0; for (let i = 1; i <= 10; i++) x += i; wait(1); console.log('js', x);");
        Script("lua error has a line", Lang.Lua, "wait(1)\nthis is not lua", "Lua");
        Script("js error is reported", Lang.JavaScript, "nope();", "JavaScript");
        Script("play unknown recording explains", Lang.Lua, "play('missing')", "no recording");
        using (var cts = new CancellationTokenSource(300))
        {
            bool stopped = false;
            try { Scripting.Run(Lang.Lua, "while true do end", new ScriptApi(lib, cts.Token, 0), cts.Token); }
            catch (OperationCanceledException) { stopped = true; }
            Check("stop key breaks an endless Lua loop", stopped);
        }
        using (var cts = new CancellationTokenSource(300))
        {
            bool stopped = false;
            try { Scripting.Run(Lang.JavaScript, "while (true) {}", new ScriptApi(lib, cts.Token, 0), cts.Token); }
            catch (OperationCanceledException) { stopped = true; }
            Check("stop key breaks an endless JS loop", stopped);
        }
        Script("powershell runs", Lang.PowerShell, "$x = 1 + 1");
        Script("powershell error is reported", Lang.PowerShell, "Write-Error 'boom'", "boom");

        // Library round trip keeps step types
        var a = new ActionDef { Name = "t", Steps = [new ClickStep { At = t }, new KeysStep { Keys = "Ctrl+S" }, new CodeStep { Language = Lang.JavaScript, Code = "1" }] };
        var b = Store.Clone(a);
        Check("library: step kinds survive saving", b.Steps[0] is ClickStep && b.Steps[1] is KeysStep && b.Steps[2] is CodeStep { Language: Lang.JavaScript });

        o.WriteLine(fails == 0 ? "ALL PASSED" : $"{fails} FAILED");
        Log.Info($"selftest: {(fails == 0 ? "all passed" : fails + " failed")}");
        return fails;
    }
}
