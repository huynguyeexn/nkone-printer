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
function Log($n = 6) { Find-All $win $CT::ListItem | Select-Object -First $n | ForEach-Object { Write-Host "  log: $($_.Current.Name)" } }
function Wait-Window($p) { $sw = [Diagnostics.Stopwatch]::StartNew(); while ($p.MainWindowHandle -eq 0) { if ($p.HasExited) { Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 2 } -MaxEvents 3 | Format-List | Out-String | Write-Host; throw 'exited' }; if ($sw.Elapsed.TotalSeconds -gt 60) { throw 'no window' }; Start-Sleep -Milliseconds 300; $p.Refresh() } }
$exe = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48/NKOnePrinterDoctor.exe).Path
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name 'C:\nkout.txt'
Add-Printer -Name 'HP Ke Toan' -DriverName 'Generic / Text Only' -PortName 'C:\nkout.txt' -Shared -ShareName 'HPKETOAN'
try { Set-DisplayResolution -Width 1366 -Height 768 -Force } catch { Write-Host "resolution: $_" }
icacls C:\Windows\System32\spool\PRINTERS | Write-Host
(Get-CimInstance Win32_Printer -Filter "Name='HP Ke Toan'") | Invoke-CimMethod -MethodName Pause | Out-Null
# A job that cannot leave the queue
(Get-CimInstance Win32_Printer -Filter "Name='HP Ke Toan'") | Invoke-CimMethod -MethodName Pause | Out-Null
'bao cao' | Out-Printer -Name 'HP Ke Toan'
New-Item 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\HP Ke Toan\CopyFiles\BIDI' -Force | Out-Null
(New-Object -ComObject Shell.Application).MinimizeAll()
$p = Start-Process $exe -PassThru; Wait-Window $p; Start-Sleep 4
$win = $AE::FromHandle($p.MainWindowHandle)
$win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); Start-Sleep 1
$sel = [System.Windows.Automation.SelectionItemPattern]::Pattern; $vp = [System.Windows.Automation.ValuePattern]::Pattern
function Alive { $p.Refresh(); if ($p.HasExited) { Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 2 } -MaxEvents 3 | Format-List | Out-String | Write-Host; throw 'app exited' } }
function Visible($type) { @(Find-All $win $type | Where-Object { -not $_.Current.IsOffscreen }) }
function Click($pattern) { $b = Visible $CT::Button | Where-Object { $_.Current.Name -match $pattern } | Select-Object -First 1; if (-not $b) { Write-Host "MISSING button $pattern"; return }; $b.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait(' ') }
function Page($i) { $script:n = $i; (Visible $CT::RadioButton)[$i].GetCurrentPattern($sel).Select(); Start-Sleep 1; Alive }
function Tab($name) { $t = Visible $CT::TabItem | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1; if (-not $t) { Write-Host "MISSING tab $name"; return }; $t.GetCurrentPattern($sel).Select(); Start-Sleep 1; Alive }
function Pick($name) { $r = Visible $CT::RadioButton | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1; if (-not $r) { Write-Host "MISSING choice $name"; return }; $r.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait(' '); Start-Sleep 1; Alive }
function Target($text) { $box = Visible $CT::ComboBox | Select-Object -First 1; (Find-All $box $CT::Edit | Select-Object -First 1).GetCurrentPattern($vp).SetValue($text) }

$win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); Start-Sleep 1
Page 2; Tab 'Tài khoản share'; Shot '1_host'
$e = Visible $CT::Edit | Select-Object -First 1; $e.GetCurrentPattern($vp).SetValue('mayin'); Click '^Tạo tài khoản'; Start-Sleep 2; Shot '2_confirm'
[System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
Click '^Cho phép'; Start-Sleep 2; Shot '3_allow'; [System.Windows.Forms.SendKeys]::SendWait('{LEFT} '); Start-Sleep 2; Shot '4_allowed'
Click '^Chặn lại'; Start-Sleep 2; Shot '5_blocked'
Page 3; Tab 'Tài khoản đã lưu'; Shot '6_saved'
Alive; Write-Host 'alive'; Stop-Process $p; exit 0
