Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type 'using System;using System.Runtime.InteropServices; public static class M { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int hh,bool r);}'
Add-Type 'using System;using System.Runtime.InteropServices; public static class W { [DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,int d,UIntPtr e); }'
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
        if ($c.Name -and -not $c.IsOffscreen -and $q.Width -lt 5000 -and $q.Width -gt 0) { Write-Host ("UI $name|{0}|{1}|{2},{3},{4},{5}" -f $c.ControlType.ProgrammaticName.Substring(12), $c.Name, [int]($q.X - $r.X), [int]($q.Y - $r.Y), [int]$q.Width, [int]$q.Height) }
    }
}
function Keys($k) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep 1 }
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name 'C:\nkout.txt'
Add-Printer -Name 'May in Ke Toan' -DriverName 'Generic / Text Only' -PortName 'C:\nkout.txt' -Shared -ShareName 'KETOAN'
try { Set-DisplayResolution -Width 1366 -Height 768 -Force } catch { Write-Host "res $_" }
Start-Service Spooler
(New-Object -ComObject Shell.Application).MinimizeAll()
foreach ($t in 6, 7, 2) {
    $p = Start-Process rundll32 "printui.dll,PrintUIEntry /p /n`"May in Ke Toan`" /t$t" -PassThru
    ShotWin "prop$t" (Win 'May in Ke Toan'); Stop-Process $p -Force -EA 0; Start-Sleep 1
}
$pw = ConvertTo-SecureString 'Nk-9834-in!' -AsPlainText -Force; New-LocalUser -Name 'mayin' -Password $pw -FullName 'May in' -EA 0 | Out-Null; Disable-LocalUser mayin
Start-Process lusrmgr.msc; $w = Win 'lusrmgr'; Start-Sleep 2
if ($w) {
    [void][M]::MoveWindow([IntPtr]$w.Current.NativeWindowHandle, 20, 20, 820, 460, $true); [void][M]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle); Start-Sleep 1
    function DblClick($x, $y) { [void][M]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 300; 1..2 | % { [W]::mouse_event(2,0,0,0,[UIntPtr]::Zero); [W]::mouse_event(4,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 80 }; Start-Sleep 2 }
    DblClick 265 138; Keys 'mayin'; ShotWin 'lusr' $w
    Keys '%{ENTER}'; Start-Sleep 1; Shot 'after-enter'
    $d = $AE::FocusedElement; while ($d -and $d.Current.Name -notmatch 'Properties') { $d = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($d) }
    if ($d) { ShotWin 'userprops' $d } else { Shot 'userprops-screen' }
}
Get-Process mmc -EA 0 | Stop-Process -Force
New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers\WPP' -Force | Out-Null
foreach ($s in @('windowsupdate', 'storagesense', 'dateandtime', 'about')) {
    Start-Process "ms-settings:$s"; Start-Sleep 7; $w = Win '^Settings'; ShotWin "set-$s" $w @(1000, 700)
}
Get-Process SystemSettings -EA 0 | Stop-Process -Force
Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers\WPP' WindowsProtectedPrintMode 1 -Type DWord
Restart-Service Spooler -Force; Start-Sleep 3; Start-Process 'ms-settings:printers'; Start-Sleep 7; ShotWin 'set-wpp' (Win '^Settings') @(1000, 700)
exit 0
