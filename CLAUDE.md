# Droner

A Windows automation suite: simple like AutoHotkey to start with, deep enough for serious scripting, and without AutoHotkey's picky language or its pile of rarely used features. It doesn't depend on AutoHotkey; it talks to Windows directly.

This is the owner's most important long-term project. Build it properly: every feature should hold up for real daily use, not only in a demo.

## The three sections
1. **Recordings** (used about 99% of the time). Record yourself, then play it back on demand, from a hotkey, or from a radial slice. Recordings must work again when windows move, resize, retitle, or when a click opens a popup with a different window class (the Photoshop-menu problem). The user never has to "activate the popup window first".
2. **Hotkeys.** A trigger (keys or a mouse button) plus what it does, optionally limited to a window (exe, title, class), so one combo can do different things in different apps. A hotkey either plays a recording or owns its own steps or script. Hotkeys made here do **not** show up in Recordings. A recording given a hotkey **does** show up here, and its card shows the hotkey chip. The UI must make three things readable at a glance: **keys → what it does → where it applies**. The list is grouped by app.
3. **Radial menus.** Hold the trigger and a wheel opens at the cursor. Release over a slice (or tap the trigger, then click a slice) to run it. The hub is configurable (none / empty ring / filled / text / logo image, any size). The wheel grows automatically as slices are added (`AutoSize`); the user can turn that off (slices squeeze together) or set the base size and preferred slice width themselves.

## Languages ("steps by default, go deeper if you want")
Every action (a recording, a hotkey's own action, a slice's own action) picks its language:
- **Steps** (default, no code): click, drag, scroll, press keys, type, wait, wait for a window, run a program, play another recording, and a **Code** step that runs a snippet in any language below.
- **Lua** (MoonSharp, built in) and **JavaScript** (Jint, built in) share one API with plain lowercase names: `press("ctrl+s")`, `type("hi")`, `click(x, y)`, `rightclick`, `doubleclick`, `move`, `wait(ms)`, `waitwindow("Export", 5000)`, `windowexists`, `activate`, `run(path, args)`, `play("Recording name")`, `clipboard()`, `setclipboard(t)`, `notify(t)`, `mousex()`, `mousey()`, `activewindow()`, `print`. Window names: anything ending in `.exe` matches the program, anything else matches part of the title.
- **PowerShell**: runs `powershell.exe` (ships with Windows), for system tasks. It has no Droner API yet.
- Candidates for later: C# scripting (Roslyn, about 15 MB) and Python (only when installed). Don't add a language without a clear use.

## How smart playback works (`Engine/Locator.cs`)
At record time each click stores a `Target`:
- the top-level window under the cursor at that moment (exe, class, title, rect, DPI), which may be a popup and not the main app;
- the UI Automation element under the cursor (name, automation id, control type, and where inside it the click was);
- a 40×40 grayscale image around the click;
- the raw screen point.

At playback:
1. Wait (up to the timeout) for a window with the same exe and **normalized** class (hex, GUID and `[...]` parts stripped), preferring a matching title, then the topmost.
   One timeout (`Settings.WaitTimeoutMs`) covers the window and then the clicked thing: steps 3 and 4 are retried until something is found (`Locator.Patience`), and the stop key cancels. A covered window is brought forward after the first miss.
2. Predict the point. Offsets near the left/top or right/bottom edge (outer third) keep their pixel distance to that edge; offsets in the middle scale proportionally; everything is scaled by the DPI ratio.
3. If the element is useful (it has a name or id and covers less than 25% of the window), check the element at the predicted point (fast path); otherwise search the window's UIA tree (1.5 s cap) and pick the match nearest the prediction.
4. Otherwise, try the image: first exactly at the prediction, then within about 220 px of it, then across the whole window. Accept a mean absolute difference of at most 20; among matches as good as the best (within 3, e.g. the same button on every row) take the one nearest the prediction. The whole-window search runs only on the first and last try.
5. Still nothing: with a useful element the step **fails** (never a blind click). With only an image (canvas apps), give up after 1.5 s, click the predicted point and log it. With no clue, use the predicted point at once.

Scroll steps only wait for the window (and bring it forward if it's covered).

Clicks never activate a window unless another window covers the point. Keys and Type steps make sure their recorded window (exe + class) is in front, activating it if needed and accepting it if it arrives by itself (the Start menu), and fail with a clear message rather than typing into the wrong app.

Win or Alt tapped alone is recorded as the key `Win` / `Alt` (`ModTap` in `Recorder.cs`; a Win tap has no window). After an Alt tap, keys in that window are menu shortcuts, recorded as Keys steps, until Enter, Esc, a click, another window or 5 s without a key.

Text recorded into a password field is kept only DPAPI-encrypted (`TypeStep.Secret`, `Text` empty): never log it, show it or write it plain. Detection is `Recorder.CheckPassword` (UIA `IsPassword` of the focused box, off the hook thread; unsure means hidden) plus the clicked box (`Recorder.Seal`; typing straight after a click in an ordinary text box is readable without the look).

## Code map (`src/Droner`)
- `Platform/`: `Native` (P/Invoke), `Hooks` (low-level keyboard and mouse hooks on their own thread; physical modifier state), `Input` (SendInput, tagged with `Hooks.Magic` so Droner ignores its own input), `Win` (windows: info, z-order, bounds, activate, class normalizing), `Pixels` (screen capture and template matching).
- `Core/`: `Model` (Library, ActionDef, steps, Target, hotkeys, radials; JSON polymorphic steps), `KeyCombo` (key names, parse/format), `Store` (load/save `Droner-Data\library.json` next to the exe, or `%LOCALAPPDATA%\Droner\Droner-Data` if that folder isn't writable; atomic write with `.bak`, which is loaded if library.json is unreadable), `Log`.
- `Engine/`: `Recorder`, `Locator`, `Uia`, `Player` (one action at a time, stop key cancels), `Scripting` (Lua/JS/PowerShell runners, shared API), `Triggers` (hotkey/radial matching in the hook, key capture for the editor, window picker).
- `UI/`: `MainWindow` (sidebar + three pages), `ActionEditor`, `HotkeyEditor`, `RadialEditor`, `RadialView` (draws the wheel; used for both preview and overlay), `RadialOverlay`, `PickerOverlay`, `RecorderPill`, `Controls` (KeyBox, TargetBox, DoesBox, Prompt).
- Theme: WPF Fluent (`ThemeMode="System"`, .NET 10). Use `DynamicResource` Fluent brushes, never hard-coded colors (except the radial wheel).

## Rules of thumb
- The hook callbacks must stay fast (Windows drops a hook that takes about 300 ms or more). No UIA or disk I/O in them; queue that work.
- The hook watchdog compares Raw Input with what the hooks saw (not `GetLastInputInfo`, which counts input other programs' hooks swallow). Raw **keyboard** input deafens our own keyboard hook while Droner is in front, so it's registered only while another program is. Tests drop the hooks with `--test-drop-hooks` (a real Windows drop can't be forced).
- The **Pause** key stops recording and stops playback (`Settings.StopKey`).
- Data must never be lost: `Store.Save` writes a temp file, then swaps it in, keeping `library.bak.json`.
- Testing: `Droner.exe --selftest` (parsers, geometry, image matching, Lua/JS) and `--smoke` (starts, installs hooks, renders, exits; writes `Droner-Data\droner.log`). Real recording and playback needs real input: `tools\tests\playback-vm.ps1` on the Hyper-V test PC (see the `pc-testing` skill).

## Build and release
- `.\publish.ps1` builds a self-contained single-file x64 exe into `dist\`, copies it to the root and to `Versions\Archive\Droner-<version>.exe`, and refuses a version that's already archived. Use `.\publish.ps1 -Test` for a scratch build (not archived). The version lives only in `src/Droner/Droner.csproj` (`App.Version` reads it from the build). `Droner.exe --quit` closes the running copy cleanly before a new build replaces it.
- Not compressed, because the app stays running in the tray.

## Known gaps / next up
- Conditionals in Steps (if a window exists / if an image is on screen), loops, variables.
- A "record more" button to append to an existing recording; editing a click's target by re-pointing at it.
- UIA3 (COM) client instead of the managed UIA2 client, for better coverage of modern apps.
- Running elevated (needed to automate admin windows: UIPI blocks input to them).
- A Droner API for PowerShell (CLI or named pipe).
