# Test scripts

Plain logic is in the app: `Droner.exe --selftest` (`publish.ps1` runs it).

- `playback-vm.ps1`: real recording and playback on the Hyper-V test PC (password boxes, identical icons, covered windows, picture fallback, Pause, hooks, script editor). Build with `.\publish.ps1 -Test`, then run it; it ends `PLAYBACK VM: N bad`. Not yet passed (0.1.5 unreleased): WPF password box, hotkeys after a dropped hook, identical icons and the Start menu check failed; the editor check never ran.
- `vm-app.ps1`: the windows and helpers `playback-vm.ps1` runs inside the test PC; it refuses to run anywhere else.
