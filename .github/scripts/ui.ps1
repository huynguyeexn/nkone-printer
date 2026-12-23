$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type 'using System.Runtime.InteropServices; public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,uint d,System.UIntPtr e); }'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$AE = [System.Windows.Automation.AutomationElement]; $CT = [System.Windows.Automation.ControlType]
function Find-All($root, $type) { @($root.FindAll('Descendants', [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, $type))) }
function Shot($name) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = [System.Drawing.Bitmap]::new($b.Width, $b.Height); $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $ms = [IO.MemoryStream]::new(); $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Jpeg); $g.Dispose(); $bmp.Dispose()
    $b64 = [Convert]::ToBase64String($ms.ToArray())
    for ($i = 0; $i -lt $b64.Length; $i += 4000) { Write-Host "IMG $name $($b64.Substring($i, [Math]::Min(4000, $b64.Length - $i)))" }
}
function Btn($pattern) { $r = Find-All $win $CT::Button | Where-Object { $_.Current.Name -match $pattern } | Select-Object -First 1; if (-not $r) { throw "no button $pattern" }; $r }
function Click($pattern) { (Btn $pattern).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Unused($el, $name) {
    [void][M]::SetCursorPos(500, 5); Start-Sleep 1
    $r = $el.Current.BoundingRectangle; $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    [void][M]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200; [M]::mouse_event(1, 2, 1, 0, [UIntPtr]::Zero); Start-Sleep 2; Shot $name
}
function Log($n = 6) { Find-All $win $CT::ListItem | Select-Object -First $n | ForEach-Object { Write-Host "  log: $($_.Current.Name)" } }
function Wait-Window($p) { $sw = [Diagnostics.Stopwatch]::StartNew(); while ($p.MainWindowHandle -eq 0) { if ($p.HasExited) { Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 2 } -MaxEvents 3 | Format-List | Out-String | Write-Host; throw 'exited' }; if ($sw.Elapsed.TotalSeconds -gt 60) { throw 'no window' }; Start-Sleep -Milliseconds 300; $p.Refresh() } }
$exe = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48/NKOnePrinterDoctor.exe).Path
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name 'C:\nkout.txt'
Add-Printer -Name 'HP Ke Toan' -DriverName 'Generic / Text Only' -PortName 'C:\nkout.txt' -Shared -ShareName 'HPKETOAN'
$json = '{"Format":"nkprinter","Version":1,"HostName":"KETOAN-PC","IpAddresses":["192.168.1.10"],"MacAddresses":["AA-BB-CC-DD-EE-FF"],"Is64BitOs":true,"ShareUser":"mayin","CreatedAt":"2026-12-24 09:00","Printers":[{"DisplayName":"Canon phòng kế toán","ShareName":"CANON","DriverName":"Canon LBP2900"}]}'
[IO.File]::WriteAllText('C:\test file.nkprinter', $json)

(New-Object -ComObject Shell.Application).MinimizeAll()
$p = Start-Process $exe '--tray' -PassThru; Start-Sleep 8; $p.Refresh()
Write-Host "tray: alive=$(-not $p.HasExited) window=$($p.MainWindowHandle)"
$q = Start-Process $exe -PassThru; Start-Sleep 5; $p.Refresh()
Write-Host "second start: exited=$($q.HasExited) first window=$($p.MainWindowHandle)"
$q = Start-Process $exe '"C:\test file.nkprinter"' -PassThru; Start-Sleep 4; Write-Host "file start: exited=$($q.HasExited)"
Shot 'startup'
Get-Process NKOnePrinterDoctor, WerFault -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $($_.Id) $($_.ProcessName) '$($_.MainWindowTitle)' threads=$($_.Threads.Count) cpu=$($_.CPU)" }
$cdb = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe' -ErrorAction SilentlyContinue; Write-Host "cdb: $cdb"
if ($cdb -and $p.MainWindowHandle -eq 0) { & $cdb.FullName -pv -p $p.Id -c '.loadby sos clr; ~*e !clrstack; ~0 kb 30; q' 2>&1 | Select-Object -Last 200 | Write-Host }
[IO.Directory]::GetFiles('\\.\pipe\') | Where-Object { $_ -match 'NKOne' } | Write-Host
Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 2 } -MaxEvents 3 -ErrorAction SilentlyContinue | Format-List | Out-String | Write-Host
Wait-Window $p
$win = $AE::FromHandle($p.MainWindowHandle)
Shot 'file_opened'
$nav = Find-All $win $CT::RadioButton; Write-Host "Nav: $($nav.Count)"
$sel = [System.Windows.Automation.SelectionItemPattern]::Pattern
$nav[0].GetCurrentPattern($sel).Select(); Start-Sleep 1
$vp = [System.Windows.Automation.ValuePattern]::Pattern
$box = Find-All $win $CT::ComboBox | Where-Object { -not $_.Current.IsOffscreen } | Select-Object -First 1
$edit = Find-All $box $CT::Edit | Select-Object -First 1
$edit.GetCurrentPattern($vp).SetValue("\\$env:COMPUTERNAME\HPKETOAN")
Click '^Kh.ng th.y'; Start-Sleep 8; Shot 'symptom_notfound'
$edit.GetCurrentPattern($vp).SetValue('HP Ke Toan')
Click '^In kh.ng ra'; Start-Sleep 5; Shot 'symptom_notprinting'
$nav[7].GetCurrentPattern($sel).Select(); Start-Sleep 1
Find-All $win $CT::Button | Where-Object { $_.Current.Name -match '^Ki.m tra ..a ch' } | Select-Object -First 1 | ForEach-Object { $_.SetFocus(); $_.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }; Start-Sleep 4; Shot 'moved_hosts'
$nav[8].GetCurrentPattern($sel).Select(); Start-Sleep 1
Find-All $win $CT::TabItem | Where-Object { $_.Current.Name -match 'Windows$' } | ForEach-Object { $_.GetCurrentPattern($sel).Select() }; Start-Sleep 1
Click '^Ki.m tra$'; Start-Sleep 10; Shot 'updates'
$win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); Start-Sleep 2
$nav[9].GetCurrentPattern($sel).Select(); Start-Sleep 1; Shot 'page9_max'
$p.Refresh(); Write-Host "alive: $(-not $p.HasExited)"; Log 8
Stop-Process $p
