Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type 'using System;using System.Runtime.InteropServices; public static class M { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int hh,bool r);}'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$AE = [System.Windows.Automation.AutomationElement]
function Emit($bmp, $name) {
    $ms = [IO.MemoryStream]::new(); $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $b64 = [Convert]::ToBase64String($ms.ToArray())
    for ($i = 0; $i -lt $b64.Length; $i += 4000) { Write-Host "IMG $name $($b64.Substring($i, [Math]::Min(4000, $b64.Length - $i)))" }
}
function Shot($name, $r) {
    if (-not $r) { $b = [System.Windows.Forms.SystemInformation]::VirtualScreen; $r = [System.Drawing.Rectangle]::new($b.X, $b.Y, $b.Width, $b.Height) }
    $bmp = [System.Drawing.Bitmap]::new([int]$r.Width, [int]$r.Height); $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); Emit $bmp $name; $g.Dispose(); $bmp.Dispose()
}
function Wins { @($AE::RootElement.FindAll('Children', [System.Windows.Automation.Condition]::TrueCondition)) }
function Win($pattern) { for ($i = 0; $i -lt 30; $i++) { $w = Wins | Where-Object { $_.Current.Name -match $pattern } | Select-Object -First 1; if ($w) { return $w }; Start-Sleep -Milliseconds 700 }; Write-Host "MISSING window $pattern; have: $((Wins | % { $_.Current.Name }) -join ' | ')"; $null }
function ShotWin($name, $w, $size) {
    if (-not $w) { Shot "$name-screen"; return }
    $h = [IntPtr]$w.Current.NativeWindowHandle
    if ($size) { [void][M]::MoveWindow($h, 20, 20, $size[0], $size[1], $true); Start-Sleep 2 }
    [void][M]::SetForegroundWindow($h); [void][M]::SetCursorPos(1, 1); Start-Sleep 1
    $r = $w.Current.BoundingRectangle; Shot $name $r
    foreach ($e in $w.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
        $c = $e.Current; $q = $c.BoundingRectangle
        if ($c.Name -and -not $c.IsOffscreen -and $q.Width -lt 5000) { Write-Host ("UI $name|{0}|{1}|{2},{3},{4},{5}" -f $c.ControlType.ProgrammaticName.Substring(12), $c.Name, [int]($q.X - $r.X), [int]($q.Y - $r.Y), [int]$q.Width, [int]$q.Height) }
    }
}
function Keys($k) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep 1 }
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name 'C:\nkout.txt'
Add-Printer -Name 'May in Ke Toan' -DriverName 'Generic / Text Only' -PortName 'C:\nkout.txt' -Shared -ShareName 'KETOAN'
try { Set-DisplayResolution -Width 1366 -Height 768 -Force } catch { Write-Host "res $_" }
Start-Service Spooler
(New-Object -ComObject Shell.Application).MinimizeAll()
foreach ($t in 1, 3, 4, 5) {
    $p = Start-Process rundll32 "printui.dll,PrintUIEntry /p /n`"May in Ke Toan`" /t$t" -PassThru
    ShotWin "prop$t" (Win 'May in Ke Toan'); Stop-Process $p -Force -EA 0; Start-Sleep 1
}
$p = Start-Process rundll32 'printui.dll,PrintUIEntry /e /n"May in Ke Toan"' -PassThru; ShotWin 'pref' (Win 'May in Ke Toan'); Stop-Process $p -Force -EA 0
Start-Process explorer 'shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}'; Start-Sleep 5; ShotWin 'devices' (Win 'Devices and Printers|Printers') @(900, 560)
$pw = ConvertTo-SecureString 'Nk-9834-in!' -AsPlainText -Force; New-LocalUser -Name 'mayin' -Password $pw -FullName 'May in' -EA 0 | Out-Null; Disable-LocalUser mayin
Start-Process lusrmgr.msc; $w = Win 'lusrmgr'; Start-Sleep 2
if ($w) {
    [void][M]::MoveWindow([IntPtr]$w.Current.NativeWindowHandle, 20, 20, 820, 460, $true); [void][M]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle); Start-Sleep 1
    $u = $w.FindAll('Descendants', [System.Windows.Automation.PropertyCondition]::new($AE::NameProperty, 'Users'))[0]
    try { $u.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { Write-Host "sel $_" }
    Start-Sleep 1; Keys '{TAB}'; Keys 'mayin'; ShotWin 'lusr' $w
    Keys '%{ENTER}'; Start-Sleep 2; $d = Win 'mayin Properties'; if (-not $d) { $d = $w.FindAll('Children', [System.Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.Name -match 'mayin' } | select -First 1 }
    if ($d) { ShotWin 'userprops' $d } else { Shot 'userprops-screen' }
}
Get-Process mmc -EA 0 | Stop-Process -Force
foreach ($s in @('printers', 'windowsupdate', 'storagesense', 'dateandtime', 'about')) {
    Start-Process "ms-settings:$s"; Start-Sleep 7; $w = Win '^Settings'; ShotWin "set-$s" $w @(1000, 700)
}
$w = Win '^Settings'; Start-Process 'ms-settings:printers'; Start-Sleep 4; [void][M]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle); [void][M]::SetCursorPos(700, 400)
Add-Type 'using System;using System.Runtime.InteropServices; public static class W { [DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,int d,UIntPtr e); }'
1..15 | % { [W]::mouse_event(0x800, 0, 0, -240, [UIntPtr]::Zero); Start-Sleep -Milliseconds 150 }; Start-Sleep 1; ShotWin 'set-printers2' $w
exit 0
