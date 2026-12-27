# Recording and playback for real, on the Hyper-V test PC (never on this one): password boxes, identical icons,
# scroll and click into a covered window, the picture fallback, Pause, and the hook watchdog. Ends "PLAYBACK VM: N bad".
# -Repair runs only what 0.1.5's first run failed (with the password checks on the same recording).
# -Hooks runs only the hook watchdog checks (about 3 minutes).
param([string]$Exe = "$PSScriptRoot\..\..\publish\test\Droner.exe", [switch]$Repair, [switch]$Hooks)
$ErrorActionPreference = 'Stop'
$module = 'G:\TestPC\TestPC.psm1', 'C:\TestPC\TestPC.psm1' | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $module) { 'CANNOT TEST: no test PC on this computer'; exit 1 }
if (-not (Test-Path $Exe)) { "CANNOT TEST: no build at $Exe (publish.ps1 -Test)"; exit 1 }
Import-Module $module
$script:bad = 0
function Check($name, $ok, $note = '') { if (-not $ok) { $script:bad++ }; "$(if ($ok) { 'ok  ' } else { 'FAIL' }) $name $(if (-not $ok) { $note })" }
function Vm([scriptblock]$s, $a) { Invoke-TestPC $s (, $a) }
function App($do, $arg = '') { Start-TestApp powershell.exe "-NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\Test\vm-app.ps1 -Do $do -Arg `"$arg`"" }
function Has($file, $pattern) { [bool](Vm { param($a) (Test-Path $a[0]) -and (Select-String -Quiet -Path $a[0] -Pattern $a[1]) } @($file, $pattern)) }
function Wait-Has($file, $pattern, $seconds = 15) { $until = (Get-Date).AddSeconds($seconds); while (-not (Has $file $pattern)) { if ((Get-Date) -gt $until) { return $false }; Start-Sleep -Milliseconds 300 }; $true }
function Flag($name) { Vm { param($n) Set-Content "C:\Test\$n" 1 } $name }
function Ui($arg) { Vm { Remove-Item C:\Test\ui.txt -ErrorAction SilentlyContinue }; App ui $arg; [void](Wait-Has C:\Test\ui.txt '^done$' 30); Vm { Get-Content C:\Test\ui.txt } }
function LogCount($pattern) { [int](Vm { param($p) if (Test-Path C:\Test\Droner-Data\droner.log) { @(Select-String -Path C:\Test\Droner-Data\droner.log -Pattern $p).Count } else { 0 } } $pattern) }
function Seen { (Vm { Get-Content C:\Test\target.log -ErrorAction SilentlyContinue }) -join ', ' }
function State($key) { Vm { param($k) (Get-Content C:\Test\state.txt | Where-Object { $_ -like "$k=*" }) -replace "^$k=", '' } $key }
# one key press per letter: nothing typed with Send-TestText was recorded in the first run (it seems to bypass keyboard hooks)
function Type-Keys($text) { foreach ($c in [char[]]$text) { if ([char]::IsUpper($c)) { Send-TestKeys 0x10, ([int]$c) } else { Send-TestKeys ([int][char]::ToUpper($c)) } } }
function Start-Droner($arg = '') {
    $was = LogCount 'starting'
    Start-TestApp C:\Test\Droner.exe $arg
    $until = (Get-Date).AddSeconds(60)
    while ((LogCount 'starting') -le $was) { if ((Get-Date) -gt $until) { throw 'CANNOT TEST: Droner did not start' }; Start-Sleep -Milliseconds 500 }
    Start-Sleep 4
}
function Stop-Droner {
    Start-TestApp C:\Test\Droner.exe '--quit'
    $until = (Get-Date).AddSeconds(20)
    while (Vm { [bool](Get-Process Droner -ErrorAction SilentlyContinue) }) {
        if ((Get-Date) -gt $until) { Check 'Droner quits when asked' $false; Dump; Vm { Stop-Process -Name Droner -Force }; break }
        Start-Sleep 1
    }
}
# what was recorded, without the hidden text
function Steps($recording) {
    $recording.Steps | ForEach-Object {
        $el = $_.At.Element
        "     step $($_.kind) $(if ($_.Secret) { '<hidden>' } else { "$($_.Text)$($_.Keys)" }) in='$($_.In.Title)$($_.At.Window.Title)'$(if ($el) { " on=$($el.ControlType) pw=$($el.IsPassword)" })"
    }
}
function Dump {
    '     --- droner.log'; Vm { Get-Content C:\Test\Droner-Data\droner.log -Tail 45 -ErrorAction SilentlyContinue }
    '     --- in front'; Vm { Get-Content C:\Test\watch.log -Tail 45 -ErrorAction SilentlyContinue }
}
function Save-Lib($lib) { Vm { param($j) Set-Content C:\Test\Droner-Data\library.json $j -Encoding UTF8 } ($lib | ConvertTo-Json -Depth 12) }
# F5 is a hotkey that only writes "notify: hk" to the log, so these checks need no window of their own
function Press-F5 { $was = LogCount 'notify: hk'; Send-TestKeys 0x74; $until = (Get-Date).AddSeconds(8); while ((LogCount 'notify: hk') -le $was) { if ((Get-Date) -gt $until) { return $false }; Start-Sleep -Milliseconds 300 }; $true }
function Test-Swallow {
    $was = LogCount 'reinstalling'
    Vm { Remove-Item C:\Test\swallow.txt -ErrorAction SilentlyContinue }
    App swallow 16000
    if (-not (Wait-Has C:\Test\swallow.txt 'on' 30)) { 'CANNOT TEST: the key-eating helper did not start'; $script:bad++; return }
    1..8 | ForEach-Object { Send-TestKeys 0x41; Start-Sleep -Milliseconds 1200 }
    [void](Wait-Has C:\Test\swallow.txt 'off' 20)
    Check "another program eating keys doesn't make Droner reinstall its hooks" ((LogCount 'reinstalling') -eq $was) "$((LogCount 'reinstalling') - $was) reinstalls"
}
# a second start brings Droner's own window to the front; without proof it did, this would prove nothing
function Test-InFront {
    Vm { Remove-Item C:\Test\watch.log, C:\Test\stopwatch -ErrorAction SilentlyContinue }; App watch; Start-Sleep 3
    Start-TestApp C:\Test\Droner.exe; Start-Sleep 4
    Invoke-TestClick 1450 870; Start-Sleep 2   # the tray copy may not take the front by itself: click its window, clear of the others
    $front = Vm { Get-Content C:\Test\watch.log -Tail 1 -ErrorAction SilentlyContinue }
    if ($front -notmatch "front='Droner \d") { "CANNOT TEST: Droner did not come to the front ($front)"; $script:bad++ }
    else { Check 'a hotkey works while Droner itself is in front' (Press-F5); "     $front" }
}
function Test-Hooks {
    Invoke-TestClick 300 700; Start-Sleep 1   # another program in front: the part of the target Droner's window doesn't cover
    Vm { Remove-Item C:\Test\watch.log, C:\Test\stopwatch -ErrorAction SilentlyContinue }; App watch
    Check 'setup: the F5 hotkey works' (Press-F5) 'CANNOT TEST'
    Test-Swallow

    Start-Sleep 3
    $was = LogCount 'reinstalling'; $back = LogCount 'Hooks reinstalled: True'
    Start-TestApp C:\Test\Droner.exe '--test-drop-hooks'
    $removed = Wait-Has C:\Test\Droner-Data\droner.log 'test: hooks removed: True' 15
    Start-Sleep 3
    # the proof that they're really gone: the same hotkey now does nothing
    $hk = LogCount 'notify: hk'; Send-TestKeys 0x74; Start-Sleep 1
    if (-not ($removed -and (LogCount 'notify: hk') -eq $hk)) { "CANNOT TEST: the hooks were not dropped (removed=$removed)"; $script:bad++ }
    else {
        $until = (Get-Date).AddSeconds(20)
        while ((LogCount 'Hooks reinstalled: True') -le $back -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 500 }
        Check 'a dropped hook is put back' ((LogCount 'reinstalling') -gt $was -and (LogCount 'Hooks reinstalled: True') -gt $back)
        Check 'hotkeys work afterwards' (Press-F5)
    }
    '     --- droner.log'; Vm { Get-Content C:\Test\Droner-Data\droner.log -Tail 12 }
    '     --- in front'; Vm { Get-Content C:\Test\watch.log -Tail 8 -ErrorAction SilentlyContinue }

    Test-InFront
}
$enter = 0x0D; $tab = 0x09; $pause = 0x13; $F = @{ 2 = 0x71; 3 = 0x72; 4 = 0x73; 6 = 0x75; 7 = 0x76; 8 = 0x77; 9 = 0x78 }

Enter-TestPC 'Droner playback check'
try { :run do {
    [void](Copy-ToTestPC (Resolve-Path $Exe).Path); [void](Copy-ToTestPC "$PSScriptRoot\vm-app.ps1")
    Vm { Set-Content C:\Test\pw.html '<html><head><title>web</title></head><body style="margin:0"><input id=u style="width:100%;height:45vh;font-size:30px"><input id=p type=password style="width:100%;height:45vh;font-size:30px"><script>oninput=()=>document.title="web u="+u.value+" p="+(p.value=="WebSecret7"?"ok":p.value.length)</script></body></html>' }
    $f5 = @{ Keys = 'F5'; Enabled = $true; Does = @{ Own = @{ Name = 'F5'; Language = 'Lua'; Code = 'notify("hk")' } } }
    if ($Hooks) {
        App target
        if (-not (Wait-Has C:\Test\at.txt 'blank' 60)) { throw 'CANNOT TEST: the target window did not open' }
        Vm { New-Item -ItemType Directory C:\Test\Droner-Data -Force | Out-Null }
        Save-Lib @{ Hotkeys = @($f5) }
        Start-Droner '--tray'
        Test-Hooks
        break run
    }
    App target; App wpf
    Start-TestApp 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' '--app=file:///C:/Test/pw.html --no-first-run --no-default-browser-check --window-position=1000,60 --window-size=700,500'
    if (-not (Wait-Has C:\Test\at.txt 'blank' 60)) { throw 'CANNOT TEST: the target window did not open' }
    $at = @{}; Vm { Get-Content C:\Test\at.txt } | ForEach-Object { $n, $x, $y = $_ -split ' '; $at[$n] = @([int]$x, [int]$y) }
    Start-Sleep 6
    Start-Droner
    App watch

    # ---- record for real ----
    if (-not ((Ui 'invoke|Record') -match '^invoked')) { throw 'CANNOT TEST: no Record button' }
    Start-Sleep 3
    Invoke-TestClick $at.plain[0] $at.plain[1]; Start-Sleep 1; Type-Keys 'plain1'; Send-TestKeys $tab; Start-Sleep 1
    Type-Keys 'Secret123'; Send-TestKeys $enter; Start-Sleep 2
    # twice: the first click may only bring the window forward
    Invoke-TestClick 1000 720; Start-Sleep 1; Invoke-TestClick 1000 720; Start-Sleep 1; Type-Keys 'Wpf999pw'; Start-Sleep 2
    Invoke-TestClick 1350 200; Start-Sleep 2; Type-Keys 'web1'; Send-TestKeys $tab; Start-Sleep 1; Type-Keys 'WebSecret7'; Send-TestKeys $enter; Start-Sleep 2
    Save-TestScreen "$env:TEMP\droner-vm.png"
    Invoke-TestClick $at.row7[0] $at.row7[1]; Start-Sleep 2
    Send-TestKeys $pause; Start-Sleep 4; Send-TestKeys $enter
    if (-not (Wait-Has C:\Test\Droner-Data\library.json 'Recording 1' 20)) { Ui 'windows' | Select-Object -First 30; throw 'CANNOT TEST: the recording was not saved' }
    Flag stopwatch
    $lib = (Vm { Get-Content C:\Test\Droner-Data\library.json -Raw }) | ConvertFrom-Json
    Steps $lib.Recordings[0]
    # a box that never got the keys would make its password checks prove nothing
    Check 'setup: the WPF box got the keys' (Has C:\Test\wpf.txt 'wpf=Wpf999pw$')
    Check 'setup: the Edge boxes got the keys' (Has C:\Test\watch.log 'web u=web1 p=ok')
    $typed = @($lib.Recordings[0].Steps | Where-Object { $_.kind -eq 'type' })
    "     recorded: $(($typed | ForEach-Object { if ($_.Secret) { '<hidden>' } else { $_.Text } }) -join ' | ')"
    if ($typed.Count -lt 5) { throw 'CANNOT TEST: the typed text was not recorded, so the password checks would prove nothing' }
    $raw = Vm { (Get-Content C:\Test\Droner-Data\library.json -Raw) + (Get-Content C:\Test\Droner-Data\droner.log -Raw) }
    Check 'password box (Win32): not saved or logged plain' ($raw -notmatch 'Secret123')
    Check 'password box (WPF): not saved or logged plain' ($raw -notmatch 'Wpf999pw')
    Check 'password box (Edge, Enter at once): not saved or logged plain' ($raw -notmatch 'WebSecret7')
    $readable = @($typed | Where-Object { -not $_.Secret } | ForEach-Object { $_.Text }) -join '|'
    Check 'ordinary text (Tab at once) stays readable, and nothing else does' ($readable -eq 'plain1|web1') "readable: $readable"

    # ---- play it back, with the rows moved down 12 px ----
    $win = @($lib.Recordings[0].Steps | Where-Object { $_.kind -eq 'click' -and $_.At.Window.Title -eq 'Droner target' })[0].At.Window
    function Target($x, $y, $image = $null) { @{ Window = $win; X = $x; Y = $y; Image = $image } }
    $noise = New-Object byte[] 1600; (New-Object Random 3).NextBytes($noise)
    $own = @{
        3 = @{ Steps = @([ordered]@{ kind = 'scroll'; Delta = -120; At = (Target $at.blank[0] $at.blank[1]) }) }
        4 = @{ Steps = @([ordered]@{ kind = 'click'; At = (Target $at.go[0] $at.go[1]) }) }
        6 = @{ Steps = @([ordered]@{ kind = 'click'; At = (Target $at.blank[0] $at.blank[1] ('40x40:' + [Convert]::ToBase64String($noise))) }) }
        7 = @{ Steps = @([ordered]@{ kind = 'keys'; Keys = 'A'; Repeat = 600 }) }
        8 = @{ Language = 'Lua'; Code = 'for i = 1, 600 do press("b") wait(10) end' }
        9 = @{ Language = 'Lua'; Code = 'type(string.rep("c", 60000))' }
    }
    $lib.Hotkeys = @(@{ Keys = 'F2'; Enabled = $true; Does = @{ RecordingId = $lib.Recordings[0].Id } }) +
        @($f5) + @(foreach ($k in $own.Keys) { @{ Keys = "F$k"; Enabled = $true; Does = @{ Own = $own[$k] + @{ Name = "F$k" } } } })
    Stop-Droner
    Save-Lib $lib
    Vm { Remove-Item C:\Test\target.log, C:\Test\wpf.txt -ErrorAction SilentlyContinue }
    Flag reset; Flag resetwpf; Start-Droner
    Vm { Remove-Item C:\Test\stopwatch -ErrorAction SilentlyContinue }; App watch
    Send-TestKeys $F[2]; [void](Wait-Has C:\Test\target.log '^row' 40); Start-Sleep 2
    Check 'playback types the hidden password (Win32)' ((State pw) -eq 'Secret123') "pw='$(State pw)' plain='$(State plain)'"
    Check 'playback types the hidden password (WPF)' (Has C:\Test\wpf.txt 'wpf=Wpf999pw$')
    Check 'identical icons: the one that was clicked (row 7 of 12)' (Has C:\Test\target.log '^row 7$') "got $(Seen)"

    if (-not $Repair) {
    # ---- covered window ----
    foreach ($case in @(@{ k = 3; want = '^wheel'; name = 'scroll reaches a covered window' }, @{ k = 4; want = '^go$'; name = 'click brings a covered window forward' })) {
        Vm { Remove-Item C:\Test\target.log -ErrorAction SilentlyContinue }
        App cover; Start-Sleep 5
        Send-TestKeys $F[$case.k]
        Check $case.name (Wait-Has C:\Test\target.log $case.want 12) "got $(Seen)"
        Flag uncover; Start-Sleep 2
    }

    # ---- picture-only fallback ----
    $from = Vm { (Get-Date).ToString('o') }; Send-TestKeys $F[6]
    $found = Wait-Has C:\Test\Droner-Data\droner.log 'find the picture' 15
    $ms = if ($found) { [int](Vm { param($f) $l = (Select-String C:\Test\Droner-Data\droner.log -Pattern 'find the picture' | Select-Object -Last 1).Line; ([datetime]$l.Substring(0, 23) - [datetime]$f).TotalMilliseconds } $from) } else { -1 }
    Check 'a picture that never appears: clicks the spot after about 1.5 s' ($found -and $ms -ge 1200 -and $ms -lt 4500) "after $ms ms"

    # ---- Pause during long key steps and scripts ----
    foreach ($case in @(@{ k = 7; name = 'a 600x key step'; max = 600; wait = 1500 }, @{ k = 8; name = 'press() in a script'; max = 600; wait = 1500 }, @{ k = 9; name = 'type() in a script'; max = 60000; wait = 300 })) {
        Flag focusbig; Start-Sleep 1
        $was = LogCount 'notify: Stopped'
        Send-TestKeys $F[$case.k]; Start-Sleep -Milliseconds $case.wait; Send-TestKeys $pause; Start-Sleep 3
        $a = [int](State big); Start-Sleep 2; $b = [int](State big)
        Check "Pause stops $($case.name)" ($a -gt 0 -and $a -lt $case.max -and $a -eq $b -and (LogCount 'notify: Stopped') -gt $was) "typed $a then $b"
    }
    }
    Test-Hooks

    # ---- a Start menu search with Enter at once: ordinary text stays readable ----
    [void](Ui 'invoke|Record'); Start-Sleep 3
    Send-TestKeys 0x5B; Start-Sleep 2; Type-Keys 'notepad'; Send-TestKeys $enter; Start-Sleep 3; Send-TestKeys $pause; Start-Sleep 4; Send-TestKeys $enter
    Check 'a Start menu search (Enter at once) stays readable' (Wait-Has C:\Test\Droner-Data\library.json '"Text":\s*"notepad"' 20)
    ((Vm { Get-Content C:\Test\Droner-Data\library.json -Raw }) | ConvertFrom-Json).Recordings | Select-Object -Skip 1 | ForEach-Object { Steps $_ }

    # ---- the script editor asks before throwing changes away ----
    Stop-Droner
    $lib.Hotkeys = @(); $lib.Recordings = @(@{ Id = 'script1'; Name = 'Script'; Language = 'Lua'; Code = 'wait(1)' })
    Save-Lib $lib; Start-Droner
    [void](Ui 'invoke|Edit'); Start-Sleep 4
    $screen = Ui 'windows'
    if (-not ($screen -match 'Edit recording')) { 'CANNOT TEST: the editor did not open' ; $screen | Where-Object { $_ -match 'window|Button' } }
    else {
        Invoke-TestClick 960 560; Start-Sleep 1; Type-Keys 'x'; Start-Sleep 1; Send-TestKeys 0x1B; Start-Sleep 2
        Save-TestScreen "$env:TEMP\droner-vm-editor.png"
        Check 'closing a changed script editor asks first' ([bool]((Ui 'windows') -match 'Throw away your changes'))
        Send-TestKeys 0x4E; Start-Sleep 2   # N keeps the editor
        $kept = [bool]((Ui 'windows') -match 'Edit recording')
        Send-TestKeys 0x1B; Start-Sleep 2; Send-TestKeys 0x59; Start-Sleep 2   # Y throws away
        $gone = -not ((Ui 'windows') -match 'Edit recording')
        Check 'No keeps the editor, Yes closes it' ($kept -and $gone) "kept=$kept closed=$gone"
    }
} while ($false) }
finally { if ($script:bad) { try { Dump } catch { "     (no log: $_)" } }; Exit-TestPC }
"PLAYBACK VM: $script:bad bad"
exit [int]($script:bad -gt 0)
