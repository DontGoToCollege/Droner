# Runs INSIDE the test PC only: the windows Droner is tested against, and small helpers. -Do target|cover|wpf|watch|swallow|ui|freeze
param([string]$Do, [string]$Arg = '')
if ($env:USERNAME -ne 'tester') { throw 'test PC only' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, PresentationFramework, UIAutomationClient, UIAutomationTypes
function Log($t) { Add-Content C:\Test\target.log $t }
function Timer-Do([scriptblock]$s) { $t = New-Object Windows.Forms.Timer; $t.Interval = 200; $t.Add_Tick($s); $t.Start() }

if ($Do -eq 'target') {
    $f = New-Object Windows.Forms.Form -Property @{ Text = 'Droner target'; StartPosition = 'Manual'; Left = 60; Top = 60; Width = 700; Height = 760 }
    $go = New-Object Windows.Forms.Button -Property @{ Text = 'Go'; Left = 500; Top = 20; Width = 120; Height = 40 }
    $plain = New-Object Windows.Forms.TextBox -Property @{ Left = 200; Top = 30; Width = 250; TabIndex = 0 }
    $pw = New-Object Windows.Forms.TextBox -Property @{ Left = 200; Top = 80; Width = 250; TabIndex = 1; UseSystemPasswordChar = $true }
    $big = New-Object Windows.Forms.TextBox -Property @{ Left = 200; Top = 130; Width = 440; Height = 200; Multiline = $true; MaxLength = 0; TabIndex = 2 }
    # the same icon on every row, painted on the window itself (too big to count as a control), so only the picture can tell them apart
    $script:shift = 0
    $f.Add_Paint({ param($s, $e)
        foreach ($i in 0..11) { $y = $i * 50 + 26 + $script:shift
            $e.Graphics.FillRectangle([Drawing.Brushes]::Navy, 60, $y, 30, 30)
            $e.Graphics.DrawLine((New-Object Drawing.Pen ([Drawing.Color]::White), 4), 64, ($y + 4), 86, ($y + 26))
            $e.Graphics.FillEllipse([Drawing.Brushes]::Orange, 76, ($y + 4), 10, 10) } })
    $f.Add_MouseDown({ param($s, $e) if ($e.X -lt 180) { Log ('row ' + [math]::Floor(($e.Y - 20 - $script:shift) / 50)) } })
    $go.Add_Click({ Log 'go' })
    $f.Controls.AddRange(@($go, $plain, $pw, $big))
    $f.Add_MouseWheel({ Log 'wheel' })
    $f.Add_Shown({
        $f.Activate()
        function Mid($c, $x, $y) { $c.PointToScreen((New-Object Drawing.Point $x, $y)) }
        $at = foreach ($c in @(@('plain', $plain), @('pw', $pw), @('big', $big), @('go', $go))) { $p = Mid $c[1] ([int]($c[1].Width / 2)) ([int]($c[1].Height / 2)); "$($c[0]) $($p.X) $($p.Y)" }
        $p = Mid $f 75 391; $at = @($at) + "row7 $($p.X) $($p.Y)"
        $p = Mid $f 400 500; $at += "blank $($p.X) $($p.Y)"
        Set-Content C:\Test\at.txt $at })
    Timer-Do {
        if (Test-Path C:\Test\reset) { Remove-Item C:\Test\reset; $plain.Text = ''; $pw.Text = ''; $big.Text = ''; $script:shift = 12; $f.Invalidate() }
        if (Test-Path C:\Test\focusbig) { Remove-Item C:\Test\focusbig; $big.Clear(); $big.Focus() }
        Set-Content C:\Test\state.txt "plain=$($plain.Text)", "pw=$($pw.Text)", "big=$($big.TextLength)" }
    [Windows.Forms.Application]::Run($f)
}
elseif ($Do -eq 'cover') {
    $f = New-Object Windows.Forms.Form -Property @{ Text = 'cover'; StartPosition = 'Manual'; Left = 40; Top = 40; Width = 760; Height = 820 }
    $f.Add_Shown({ $f.Activate() }); $f.Add_MouseWheel({ Log 'cover wheel' }); $f.Add_Click({ Log 'cover click' })
    Remove-Item C:\Test\uncover -ErrorAction SilentlyContinue
    Timer-Do { if (Test-Path C:\Test\uncover) { $f.Close() } }
    [Windows.Forms.Application]::Run($f)
}
elseif ($Do -eq 'wpf') {
    $w = New-Object Windows.Window -Property @{ Title = 'wpf box'; Left = 800; Top = 620; Width = 400; Height = 200; WindowStartupLocation = 'Manual' }
    $b = New-Object Windows.Controls.PasswordBox -Property @{ FontSize = 30 }
    $b.Add_PasswordChanged({ Set-Content C:\Test\wpf.txt "wpf=$($b.Password)" })
    $w.Content = $b
    $t = New-Object Windows.Threading.DispatcherTimer; $t.Interval = [TimeSpan]::FromMilliseconds(200)
    $t.Add_Tick({ if (Test-Path C:\Test\resetwpf) { Remove-Item C:\Test\resetwpf; $b.Password = '' } }); $t.Start()
    [void]$w.ShowDialog()
}
elseif ($Do -eq 'watch') {
    # what is in front and which control class has the keys, each time it changes (Win32 only: no UI Automation)
    Add-Type 'using System;using System.Text;using System.Runtime.InteropServices;public static class W{[StructLayout(LayoutKind.Sequential)]struct G{public int size,flags;public IntPtr active,focus,capture,menu,move,caret;public int l,t,r,b;}[DllImport("user32")]static extern IntPtr GetForegroundWindow();[DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder s,int n);[DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder s,int n);[DllImport("user32")]static extern bool GetGUIThreadInfo(uint t,ref G g);public static string Now(){var h=GetForegroundWindow();var t=new StringBuilder(200);GetWindowText(h,t,200);var g=new G();g.size=Marshal.SizeOf(typeof(G));GetGUIThreadInfo(0,ref g);var c=new StringBuilder(200);GetClassName(g.focus,c,200);return "front=''"+t+"'' focus="+c;}}'
    $last = ''
    for ($i = 0; $i -lt 400 -and -not (Test-Path C:\Test\stopwatch); $i++) {
        $now = [W]::Now(); if ($now -ne $last) { Add-Content C:\Test\watch.log "$((Get-Date).ToString('HH:mm:ss.fff')) $now"; $last = $now }
        Start-Sleep -Milliseconds 250
    }
}
elseif ($Do -eq 'swallow') {
    # another program's newer hook that eats keys (what AutoHotkey does with its hotkeys)
    Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition 'using System;using System.Runtime.InteropServices;using System.Windows.Forms;public static class S{delegate IntPtr P(int n,IntPtr w,IntPtr l);[DllImport("user32")]static extern IntPtr SetWindowsHookEx(int i,P p,IntPtr m,uint t);[DllImport("kernel32",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string n);static P p;public static void Go(int ms){p=(n,w,l)=>(IntPtr)1;SetWindowsHookEx(13,p,GetModuleHandle(null),0);var t=new Timer{Interval=ms};t.Tick+=(a,b)=>Application.Exit();t.Start();Set("on");Application.Run();Set("off");}static void Set(string s){System.IO.File.WriteAllText(@"C:\Test\swallow.txt",s);}}'
    [S]::Go([int]$Arg)
}
elseif ($Do -eq 'freeze') {
    # holds Droner's hook thread still, so Windows drops its hooks, until C:\Test\thaw appears
    Add-Type 'using System;using System.Runtime.InteropServices;public static class T{[DllImport("kernel32")]static extern IntPtr OpenThread(uint a,bool i,uint id);[DllImport("kernel32")]static extern int GetThreadDescription(IntPtr t,out IntPtr s);[DllImport("kernel32")]public static extern uint SuspendThread(IntPtr t);[DllImport("kernel32")]public static extern uint ResumeThread(IntPtr t);public static IntPtr Named(int[] ids,string name){foreach(int id in ids){var h=OpenThread(0x0802,false,(uint)id);IntPtr s;if(h!=IntPtr.Zero&&GetThreadDescription(h,out s)>=0&&Marshal.PtrToStringUni(s)==name)return h;}return IntPtr.Zero;}}'
    $h = [T]::Named([int[]](Get-Process Droner).Threads.Id, 'Droner hooks')
    if ($h -eq [IntPtr]::Zero) { Set-Content C:\Test\freeze.txt 'no hook thread'; return }
    Remove-Item C:\Test\thaw -ErrorAction SilentlyContinue
    [void][T]::SuspendThread($h); Set-Content C:\Test\freeze.txt 'frozen'
    for ($i = 0; $i -lt 300 -and -not (Test-Path C:\Test\thaw); $i++) { Start-Sleep -Milliseconds 200 }
    [void][T]::ResumeThread($h); Set-Content C:\Test\freeze.txt 'thawed'
}
elseif ($Do -eq 'ui') {
    # "invoke|<button name part>" or "windows": Droner's windows and what's in them
    $verb, $name = $Arg -split '\|'
    $ae = [Windows.Automation.AutomationElement]
    $ids = @((Get-Process Droner -ErrorAction SilentlyContinue).Id)
    $any = [Windows.Automation.Condition]::TrueCondition
    $all = $ae::RootElement.FindAll('Children', $any) | Where-Object { $ids -contains $_.Current.ProcessId }
    $texts = foreach ($w in $all) { "window $($w.Current.Name)"; $w.FindAll('Descendants', $any) | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName) $($_.Current.Name)" } }
    if ($verb -eq 'invoke') {
        $isButton = New-Object Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
        :outer foreach ($w in $all) { foreach ($b in $w.FindAll('Descendants', $isButton)) {
            if ($b.Current.Name -like "*$name*") { $texts = @($texts) + "invoked $name"; Set-Content C:\Test\ui.txt ($texts + 'done'); $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); break outer } } }
    }
    if (-not (Test-Path C:\Test\ui.txt)) { Set-Content C:\Test\ui.txt (@($texts) + 'done') }
}
