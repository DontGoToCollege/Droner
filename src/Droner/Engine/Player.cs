using System.Diagnostics;
using System.Security.Cryptography;
using Droner.Core;
using Droner.Platform;

namespace Droner.Engine;

/// <summary>Plays actions one at a time on a background thread. The stop key cancels.</summary>
public static class Player
{
    static readonly SemaphoreSlim gate = new(1, 1);
    static CancellationTokenSource? cts;

    public static bool Busy => gate.CurrentCount == 0;
    /// <summary>message, isError</summary>
    public static event Action<string, bool>? Notify;
    public static event Action<bool>? BusyChanged;

    public static void Say(string msg, bool error = false) => Notify?.Invoke(msg, error);

    public static void Stop() => cts?.Cancel();

    /// <summary>Starts an action unless another one is already playing.</summary>
    public static bool Start(ActionDef action, bool fromHotkey = true)
    {
        if (!gate.Wait(0)) return false;
        cts = new CancellationTokenSource();
        var ct = cts.Token;
        var lib = Store.Lib;
        BusyChanged?.Invoke(true);
        var t = new Thread(() =>
        {
            try
            {
                if (fromHotkey) Input.ReleaseHeldModifiers();
                Run(action.Clone(), lib, ct, 0); // a copy, made off the hook thread: editing the recording mid-run mustn't change the run
            }
            catch (OperationCanceledException) { Say($"Stopped “{Name(action)}”."); }
            catch (StepFailed f) { Say($"“{Name(action)}” stopped: {f.Message}", true); }
            catch (Exception ex) { Log.Error($"playing {Name(action)}", ex); Say($"“{Name(action)}” stopped: {ex.Message}", true); }
            finally { gate.Release(); BusyChanged?.Invoke(false); }
        })
        { IsBackground = true, Name = "Droner player" };
        t.SetApartmentState(ApartmentState.STA); // clipboard access from scripts
        t.Start();
        return true;
    }

    static string Name(ActionDef a) => a.Name.Length > 0 ? a.Name : "action";

    public static void Run(ActionDef a, Library lib, CancellationToken ct, int depth)
    {
        if (depth > 8) throw new StepFailed("Recordings are playing each other in a loop.");
        if (a.Language == Lang.Steps) RunSteps(a, lib, ct, depth);
        else Scripting.Run(a.Language, a.Code, new ScriptApi(lib, ct, depth), ct);
    }

    static void RunSteps(ActionDef a, Library lib, CancellationToken ct, int depth)
    {
        int timeout = lib.Settings.WaitTimeoutMs;
        for (int i = 0; i < a.Steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var step = a.Steps[i];
            int delay = (int)(step.Delay * a.Speed);
            if (delay > 0 && ct.WaitHandle.WaitOne(delay)) ct.ThrowIfCancellationRequested();
            try { RunStep(step, lib, ct, depth, timeout); }
            catch (StepFailed f) { throw new StepFailed($"step {i + 1} ({step.Describe(lib)}): {f.Message}"); }
        }
    }

    static void RunStep(Step step, Library lib, CancellationToken ct, int depth, int timeout)
    {
        switch (step)
        {
            case ClickStep c:
            {
                var at = Locator.Resolve(c.At, timeout, ct);
                Locator.CheckElevation(at.Hwnd);
                BringIfCovered(at);
                Input.HoldMods(c.Mods, false);
                try { Input.Click(at.X, at.Y, c.Button, c.Count); }
                finally { Input.HoldMods(c.Mods, true); } // never leave a modifier stuck down
                break;
            }
            case DragStep d:
            {
                var at = Locator.Resolve(d.From, timeout, ct);
                Locator.CheckElevation(at.Hwnd);
                BringIfCovered(at);
                double k = d.From.Window.Dpi > 0 ? Win.DpiOf(at.Hwnd) / (double)d.From.Window.Dpi : 1;
                Input.MoveTo(at.X, at.Y); Thread.Sleep(20);
                Input.HoldMods(d.Mods, false);
                try
                {
                    Input.Button(d.Button, false);
                    for (int s = 1; s <= 12; s++) { Input.MoveTo(at.X + (int)(d.Dx * k * s / 12), at.Y + (int)(d.Dy * k * s / 12)); Thread.Sleep(12); }
                    Input.Button(d.Button, true);
                }
                finally { Input.HoldMods(d.Mods, true); }
                break;
            }
            case ScrollStep s:
            {
                var h = Locator.FindWindow(s.At.Window, timeout, ct);
                if (h == IntPtr.Zero) throw new StepFailed($"The {s.At.Window.Describe()} window didn't appear.");
                Locator.CheckElevation(h);
                var (x, y) = Locator.Predict(s.At, Win.Bounds(h), Win.DpiOf(h));
                BringIfCovered(new(h, x, y, "")); // the wheel goes to whatever is on top
                Input.MoveTo(x, y); Thread.Sleep(15);
                Input.HoldMods(s.Mods, false);
                try { Input.Wheel(s.Delta, s.Horizontal); Thread.Sleep(s.Mods == Mods.None ? 0 : 15); }
                finally { Input.HoldMods(s.Mods, true); }
                break;
            }
            case KeysStep k:
            {
                if (k.In != null) Locator.EnsureFront(k.In, timeout, ct);
                var combos = KeyCombo.ParseSequence(k.Keys);
                for (int r = 0; r < Math.Max(1, k.Repeat); r++)
                    foreach (var c in combos) { ct.ThrowIfCancellationRequested(); Input.Combo(c); Thread.Sleep(10); }
                break;
            }
            case TypeStep t:
                string text;
                try { text = t.Reveal(); }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                { throw new StepFailed("This hidden text was saved by another Windows user or on another PC, so Droner can't read it. Edit the step and type it again."); }
                if (t.In != null) Locator.EnsureFront(t.In, timeout, ct);
                Input.Text(text, ct);
                break;
            case WaitStep w:
                if (ct.WaitHandle.WaitOne(w.Ms)) ct.ThrowIfCancellationRequested();
                break;
            case WaitWindowStep ww:
                if (Locator.FindByName(ww.Window, ww.TimeoutMs, ct) == IntPtr.Zero)
                    throw new StepFailed($"No “{ww.Window}” window within {ww.TimeoutMs / 1000} s.");
                break;
            case RunStep r:
                Process.Start(new ProcessStartInfo(r.Path, r.Args) { UseShellExecute = true });
                break;
            case PlayStep p:
                Run(lib.Recording(p.RecordingId) ?? throw new StepFailed("That recording was deleted."), lib, ct, depth + 1);
                break;
            case CodeStep code:
                Scripting.Run(code.Language, code.Code, new ScriptApi(lib, ct, depth), ct);
                break;
        }
    }

    /// <summary>Clicks go to whatever is on top at that spot: only bring the window forward when something else covers it.</summary>
    internal static void BringIfCovered(Located at)
    {
        var top = Win.RootAt(at.X, at.Y);
        if (top == at.Hwnd) return;
        if (Win.Info(top).Pid == Win.Info(at.Hwnd).Pid) return; // e.g. the app's own floating panel
        Win.Activate(at.Hwnd);
        Thread.Sleep(60);
    }
}
