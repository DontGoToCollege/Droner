# Test scripts

Plain logic is in the app: `Droner.exe --selftest` (`publish.ps1` runs it).

- `playback-vm.ps1`: real recording and playback on the Hyper-V test PC (password boxes, identical icons, covered windows, picture fallback, Pause, hooks, script editor). Build with `.\publish.ps1 -Test`, then run it; it ends `PLAYBACK VM: N bad`. `-Hooks` runs only the hook checks (swallowed keys, a dropped hook, Droner in front; about 3 minutes). `-Repair` runs only what 0.1.5's first run failed; give it 15 minutes.
- `vm-app.ps1`: the windows and helpers `playback-vm.ps1` runs inside the test PC; it refuses to run anywhere else.
