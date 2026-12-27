# Test scripts

Plain logic is in the app: `Droner.exe --selftest` (`publish.ps1` runs it).

- `playback-vm.ps1`: real recording and playback on the Hyper-V test PC (password boxes, identical icons, covered windows, picture fallback, Pause, hooks, script editor). Build with `.\publish.ps1 -Test`, then run it; it ends `PLAYBACK VM: N bad`. Not yet passed: its first real run hit two faults in the script itself, fixed since but not rerun.
- `vm-app.ps1`: the windows and helpers `playback-vm.ps1` runs inside the test PC; it refuses to run anywhere else.
