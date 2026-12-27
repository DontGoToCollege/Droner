using System.Diagnostics;
using System.Text;
using Droner.Core;
using Droner.Platform;
using Jint;
using MoonSharp.Interpreter;

namespace Droner.Engine;

public delegate object? ApiFn(params object?[] args);

/// <summary>The functions every script language gets. Same names everywhere, all lowercase.</summary>
public sealed class ScriptApi(Library lib, CancellationToken ct, int depth)
{
    public static readonly string[] Names =
        ["press", "type", "click", "doubleclick", "rightclick", "move", "wait", "waitwindow", "windowexists",
         "activate", "run", "play", "clipboard", "setclipboard", "notify", "print", "mousex", "mousey", "activewindow"];

    static string S(object?[] a, int i, string def = "") => i < a.Length && a[i] != null ? Convert.ToString(a[i], System.Globalization.CultureInfo.InvariantCulture)! : def;
    static int I(object?[] a, int i, int def = 0) => i < a.Length && a[i] != null ? Convert.ToInt32(a[i], System.Globalization.CultureInfo.InvariantCulture) : def;

    void Check() => ct.ThrowIfCancellationRequested();

    // Another app can hold the clipboard for a moment (CLIPBRD_E_CANT_OPEN)
    static T Clip<T>(Func<T> f)
    {
        for (int i = 0; ; i++)
            try { return f(); }
            catch (System.Runtime.InteropServices.COMException) when (i < 9) { Thread.Sleep(40); }
    }

    object? Click(object?[] a, MouseButton b, int count)
    {
        Check();
        var (x, y) = a.Length >= 2 ? (I(a, 0), I(a, 1)) : Input.CursorPos();
        Input.Click(x, y, b, count);
        return null;
    }

    public Dictionary<string, ApiFn> Functions() => new()
    {
        ["press"] = a => { Check(); foreach (var c in KeyCombo.ParseSequence(S(a, 0))) { Check(); Input.Combo(c); Thread.Sleep(10); } return null; },
        ["type"] = a => { Check(); Input.Text(S(a, 0), ct); return null; },
        ["click"] = a => Click(a, MouseButton.Left, 1),
        ["doubleclick"] = a => Click(a, MouseButton.Left, 2),
        ["rightclick"] = a => Click(a, MouseButton.Right, 1),
        ["move"] = a => { Check(); Input.MoveTo(I(a, 0), I(a, 1)); return null; },
        ["wait"] = a => { if (ct.WaitHandle.WaitOne(Math.Max(0, I(a, 0)))) Check(); return null; },
        ["waitwindow"] = a => Locator.FindByName(S(a, 0), I(a, 1, 10000), ct) != IntPtr.Zero,
        ["windowexists"] = a => Locator.FindByName(S(a, 0), 0, ct) != IntPtr.Zero,
        ["activate"] = a => { var h = Locator.FindByName(S(a, 0), I(a, 1, 0), ct); return h != IntPtr.Zero && Win.Activate(h); },
        ["run"] = a => { Process.Start(new ProcessStartInfo(S(a, 0), S(a, 1)) { UseShellExecute = true }); return null; },
        ["play"] = a =>
        {
            var name = S(a, 0);
            var r = lib.Recordings.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new StepFailed($"There's no recording called “{name}”.");
            Player.Run(r, lib, ct, depth + 1);
            return null;
        },
        ["clipboard"] = a => Clip(() => System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : ""),
        ["setclipboard"] = a => { Clip(() => { System.Windows.Clipboard.SetText(S(a, 0)); return 0; }); return null; },
        ["notify"] = a => { Player.Say(S(a, 0)); return null; },
        ["print"] = a => { Log.Info("script: " + string.Join(" ", a.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture)))); return null; },
        ["mousex"] = a => Input.CursorPos().X,
        ["mousey"] = a => Input.CursorPos().Y,
        ["activewindow"] = a => Win.TitleOf(Win.Foreground()),
    };
}

public static class Scripting
{
    public static void Run(Lang lang, string code, ScriptApi api, CancellationToken ct)
    {
        switch (lang)
        {
            case Lang.Lua: RunLua(code, api, ct); break;
            case Lang.JavaScript: RunJs(code, api, ct); break;
            case Lang.PowerShell: RunPowerShell(code, ct); break;
            default: throw new StepFailed("Steps can't run as code.");
        }
    }

    static void RunLua(string code, ScriptApi api, CancellationToken ct)
    {
        var script = new Script(CoreModules.Preset_Complete);
        foreach (var (name, fn) in api.Functions())
        {
            var f = fn;
            script.Globals[name] = new CallbackFunction((ctx, args) =>
            {
                var a = new object?[args.Count];
                for (int i = 0; i < args.Count; i++) a[i] = args[i].ToObject();
                return DynValue.FromObject(script, f(a));
            });
        }
        try
        {
            var co = script.CreateCoroutine(script.LoadString(code));
            co.Coroutine.AutoYieldCounter = 1000; // lets the stop key break out of endless loops
            var r = co.Coroutine.Resume();
            while (r.Type == DataType.YieldRequest) { ct.ThrowIfCancellationRequested(); r = co.Coroutine.Resume(); }
        }
        catch (InterpreterException ex) when (ex.InnerException is OperationCanceledException or StepFailed) { throw ex.InnerException; }
        catch (InterpreterException ex) { throw new StepFailed("Lua: " + (ex.DecoratedMessage ?? ex.Message)); }
    }

    static void RunJs(string code, ScriptApi api, CancellationToken ct)
    {
        var engine = new Jint.Engine(o => o.CancellationToken(ct));
        foreach (var (name, fn) in api.Functions())
        {
            var f = fn;
            engine.SetValue(name, new Jint.Runtime.Interop.ClrFunction(engine, name,
                (_, args) => Jint.Native.JsValue.FromObject(engine, f(args.Select(x => x.ToObject()).ToArray()))));
        }
        engine.Execute("var console = { log: print };");
        try { engine.Execute(code); }
        catch (Jint.Runtime.ExecutionCanceledException) { throw new OperationCanceledException(); }
        catch (Jint.Runtime.JavaScriptException ex) { throw new StepFailed($"JavaScript line {ex.Location.Start.Line}: {ex.Message}"); }
        catch (Exception ex) when (ex is not (OperationCanceledException or StepFailed) && (ex.GetType().Name.Contains("Parse") || ex.GetType().Name.Contains("Syntax")))
        { throw new StepFailed($"JavaScript: {ex.Message}"); }
    }

    static void RunPowerShell(string code, CancellationToken ct)
    {
        // A script file rather than -EncodedCommand, which reports errors as unreadable CLIXML
        var dir = Path.Combine(Path.GetTempPath(), "Droner");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"script-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(file, code, new UTF8Encoding(true));
        try { RunPowerShellFile(file, ct); }
        finally { try { File.Delete(file); } catch { } }
    }

    static void RunPowerShellFile(string file, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi) ?? throw new StepFailed("PowerShell didn't start.");
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Log.Info("powershell: " + e.Data); };
        p.BeginErrorReadLine(); p.BeginOutputReadLine();
        while (!p.WaitForExit(100))
            if (ct.IsCancellationRequested) { try { p.Kill(true); } catch { } ct.ThrowIfCancellationRequested(); }
        p.WaitForExit();
        string e;
        lock (err) e = err.ToString().Trim();
        if (p.ExitCode != 0 || e.Length > 0)
            throw new StepFailed("PowerShell: " + (e.Length > 0 ? e.Split('\n')[0].Trim().Replace(file + " : ", "") : $"exited with code {p.ExitCode}"));
    }

    public static string Starter(Lang lang) => lang switch
    {
        Lang.Lua => """
            -- Lua. Droner's functions: press, type, click, doubleclick, rightclick, move, wait,
            -- waitwindow, windowexists, activate, run, play, clipboard, setclipboard, notify, print,
            -- mousex, mousey, activewindow.  Window names: "app.exe" or part of the title.

            press("ctrl+c")
            wait(100)
            notify("Copied: " .. clipboard())
            """,
        Lang.JavaScript => """
            // JavaScript. Droner's functions: press, type, click, doubleclick, rightclick, move, wait,
            // waitwindow, windowexists, activate, run, play, clipboard, setclipboard, notify, print,
            // mousex, mousey, activewindow.  Window names: "app.exe" or part of the title.

            press("ctrl+c");
            wait(100);
            notify("Copied: " + clipboard());
            """,
        Lang.PowerShell => """
            # PowerShell (runs hidden). Good for files, programs and system settings.
            # Anything written to the error stream stops the action and shows the message.
            # Normal output goes to Droner's log.

            $free = (Get-PSDrive C).Free / 1GB
            Write-Output ("Free space on C: {0:N0} GB" -f $free)
            """,
        _ => "",
    };
}
