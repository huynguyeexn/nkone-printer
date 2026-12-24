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
Shot '00_home'
Page 1; Target "\\$env:COMPUTERNAME\HPKETOAN"; Pick 'Không thấy máy in'; Start-Sleep 12; Shot '10_symptom'
Pick 'In không ra giấy'; Start-Sleep 6; Shot '11_notprinting'
Tab 'Kiểm tra 7 tầng'; Click '^Chạy kiểm tra'; Start-Sleep 15; Shot '12_trace'
Click 'Tra mã lỗi'; Start-Sleep 1; (Visible $CT::Edit | Select-Object -First 1).GetCurrentPattern($vp).SetValue('0x0000011b'); Click '^Tra$'; Start-Sleep 1; Shot '13_code'
Page 2; Start-Sleep 9; Shot '20_host'
Click '^Mở Firewall|^Đổi sang|^Bật tìm máy|^Giữ nguồn'; Start-Sleep 2; Shot '21_confirm'; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); [System.Windows.Forms.SendKeys]::SendWait('n'); Start-Sleep 2
Click '^Sửa \d+ mục'; Start-Sleep 2; Shot '22_fixall'; [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 25; Shot '23_fixed'
$x = Visible $CT::Group | Select-Object -First 1; if ($x) { $x.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 1; Shot '24_passed' }
Tab 'Tài khoản share'; Shot '25_account'
Tab 'Gửi cho máy khác'; Shot '26_export'
Tab 'Tự canh dịch vụ in'; Shot '27_watch'
Page 3; Shot '30_add'; Pick 'Mở file kết nối'; Shot '31_file'
Pick 'Tìm trong mạng'; Click '^Quét mạng'; Start-Sleep 20; Shot '32_scan'; Click '^Dùng máy này'; Start-Sleep 1; Shot '33_manual'
Pick 'Máy in share qua Local Port'; Shot '34_local'
Tab 'Điều kiện'; Click '^Kiểm tra'; Start-Sleep 12; Shot '35_client'
Tab 'Tài khoản đã lưu'; Shot '36_cred'
Tab 'Host đổi địa chỉ'; Click '^Kiểm tra$'; Start-Sleep 5; Shot '37_moved'
Page 4; Click '^Làm mới'; Start-Sleep 4; Shot '40_queue'; Click '^Hủy lệnh này'; Start-Sleep 4; Shot '41_cancelled'
Tab 'Driver'; Shot '42_driver'
Page 5; Shot '50_registry'
Tab 'So sánh hai máy'; Click '^Bật$'; Start-Sleep 3; Shot '51_compare'
Tab 'Hồ sơ công ty'; Shot '52_profiles'
Tab 'Mạng'; Shot '53_network'
Tab 'Windows'; Visible $CT::Group | ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() }; Start-Sleep 1; Shot '54_windows'
Click 'nhật ký lệnh'; Start-Sleep 1; Shot '55_log'
Alive; Write-Host 'alive'; Find-All $win $CT::ListItem | Select-Object -First 25 | ForEach-Object { Write-Host "  log: $($_.Current.Name)" }
Click 'nhật ký lệnh'
$win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Normal'); Start-Sleep 1
$win.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern).Resize(920, 580); Start-Sleep 1
Page 1; Shot '60_small_fix'; Page 2; Shot '61_small_host'; Tab 'Tài khoản share'; Shot '62_small_account'; Page 3; Shot '63_small_add'; Tab 'Tài khoản đã lưu'; Shot '64_small_cred'; Page 4; Shot '65_small_driver'; Page 5; Tab 'So sánh hai máy'; Shot '66_small_compare'; Tab 'Windows'; Shot '67_small_windows'
Stop-Process $p
