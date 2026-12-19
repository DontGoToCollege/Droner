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
        Check("reject two keys", !KeyCombo.TryParse("a+b", out _));
        Check("sequence", KeyCombo.ParseSequence("ctrl+a ctrl+c enter").Count == 3);
        bool threw = false; try { KeyCombo.ParseSequence("ctrl+nope"); } catch (ArgumentException) { threw = true; }
        Check("bad key name explains itself", threw);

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
        var (fx, fy, score) = Pixels.Find(hay, n, 1);
        Check("image: finds the exact spot", fx == 173 && fy == 91 && score == 0);
        Check("image: encode round trip", Pixels.Decode(Pixels.Encode(n)) is { W: 40, H: 40 } d && d.P.SequenceEqual(n.P));
        Check("image: flat area has no detail", !Pixels.HasDetail(new Gray(40, 40, new byte[1600])) && Pixels.HasDetail(n));

        // Speed on a real screen (reads pixels only)
        var screen = Pixels.Capture(0, 0, 1920, 1080);
        var snip = new byte[40 * 40];
        for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++) snip[y * 40 + x] = screen[x + 900, y + 500];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var found = Pixels.Find(screen, new Gray(40, 40, snip), 2);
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
