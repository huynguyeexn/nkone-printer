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
function Btn($pattern) { $r = Find-All $win $CT::Button | Where-Object { $_.Current.Name -match $pattern -and -not $_.Current.IsOffscreen } | Select-Object -First 1; if (-not $r) { throw "no button $pattern" }; $r }
function Click($pattern) { (Btn $pattern).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Hover($el, $name) {
    [void][M]::SetCursorPos(500, 5); Start-Sleep 1
    $r = $el.Current.BoundingRectangle; $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
    [void][M]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200; [M]::mouse_event(1, 2, 1, 0, [UIntPtr]::Zero); Start-Sleep 2; Shot $name
}
function Log($n = 6) { Find-All $win $CT::ListItem | Select-Object -First $n | ForEach-Object { Write-Host "  log: $($_.Current.Name)" } }

(New-Object -ComObject Shell.Application).MinimizeAll()
$p = Start-Process src/NKOnePrinter.App/bin/Release/net48/NKOnePrinterDoctor.exe -PassThru
$sw = [Diagnostics.Stopwatch]::StartNew()
while ($p.MainWindowHandle -eq 0) {
    if ($p.HasExited) { Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 2 } -MaxEvents 3 | Format-List | Out-String | Write-Host; throw 'exited' }
    if ($sw.Elapsed.TotalSeconds -gt 60) { throw 'no window' }
    Start-Sleep -Milliseconds 300; $p.Refresh()
}
Write-Host "Window '$($p.MainWindowTitle)'"
$win = $AE::FromHandle($p.MainWindowHandle)
$win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized'); Start-Sleep 2
$nav = Find-All $win $CT::RadioButton; Write-Host "Nav: $($nav.Count)"
$sel = [System.Windows.Automation.SelectionItemPattern]::Pattern
for ($i = 0; $i -lt $nav.Count; $i++) { $nav[$i].GetCurrentPattern($sel).Select(); Start-Sleep 1; Shot "page$($i + 1)" }

Hover $nav[2] 'hover_nav'
$nav[3].GetCurrentPattern($sel).Select(); Start-Sleep 1; Hover (Btn '0000011b') 'hover_fix'
$nav[7].GetCurrentPattern($sel).Select(); Start-Sleep 1; Hover (Btn 'Credential Manager') 'hover_tool'
Click '^Phi.n b.n Windows$'; Start-Sleep 3; Write-Host "winver running: $([bool](Get-Process winver -ErrorAction SilentlyContinue))"; Get-Process winver -ErrorAction SilentlyContinue | Stop-Process

$nav[2].GetCurrentPattern($sel).Select(); Start-Sleep 1
$vp = [System.Windows.Automation.ValuePattern]::Pattern
$edits = Find-All $win $CT::Edit | Where-Object { -not $_.Current.IsOffscreen }
$edits | ForEach-Object { Write-Host "  edit pwd=$($_.Current.IsPassword) y=$($_.Current.BoundingRectangle.Y)" }
$pwdBox = $edits | Where-Object { $_.Current.IsPassword } | Select-Object -First 1
$userBox = $edits | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Y - $pwdBox.Current.BoundingRectangle.Y) -lt 6 -and -not $_.Current.IsPassword } | Select-Object -First 1
$userBox.GetCurrentPattern($vp).SetValue('mayin2'); $pwdBox.GetCurrentPattern($vp).SetValue('Kho-Giay-27x!')
$create = Find-All $win $CT::Button | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Bottom - $pwdBox.Current.BoundingRectangle.Bottom) -lt 8 -and $_.Current.BoundingRectangle.X -gt $pwdBox.Current.BoundingRectangle.Right -and $_.Current.BoundingRectangle.X -lt ($pwdBox.Current.BoundingRectangle.Right + 60) } | Select-Object -First 1
$create.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 3
Write-Host "mayin2 exists: $([bool](Get-LocalUser mayin2 -ErrorAction SilentlyContinue))"; Log
$leak = Find-All $win $CT::ListItem | Where-Object { $_.Current.Name -match 'Kho-Giay' }; Write-Host "password in log: $([bool]$leak)"

$list = $win.FindFirst('Descendants', [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, $CT::DataGrid))
Click 'Host$'; Start-Sleep 3
$pin = Find-All $win $CT::Text | Where-Object { $_.Current.Name -match '^\d{6}$' } | Select-Object -First 1
$edits = Find-All $win $CT::Edit | Where-Object { -not $_.Current.IsOffscreen -and -not $_.Current.IsPassword } | Sort-Object { $_.Current.BoundingRectangle.Y }, { $_.Current.BoundingRectangle.X }
$row = $edits | Where-Object { [Math]::Abs($_.Current.BoundingRectangle.Y - (Btn 'P2P$').Current.BoundingRectangle.Y) -lt 10 } | Sort-Object { $_.Current.BoundingRectangle.X }
$row[-2].GetCurrentPattern($vp).SetValue('127.0.0.1'); $row[-1].GetCurrentPattern($vp).SetValue($pin.Current.Name)
Click 'P2P$'; Start-Sleep 5; Shot 'p2p'
Find-All $win $CT::DataItem | ForEach-Object { Write-Host ('  ' + ((Find-All $_ $CT::Text | ForEach-Object { $_.Current.Name }) -join ' | ')) }

$danger = Btn '^T.t$'
[void][M]::SetCursorPos([int]($danger.Current.BoundingRectangle.X + 10), [int]($danger.Current.BoundingRectangle.Y + 8)); [M]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [M]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep 2; Shot 'password_warning'
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2
Write-Host "guest after Enter on the warning: $((Get-LocalUser | Where-Object { $_.SID.Value -like '*-501' }).Enabled)"
$p.Refresh(); Write-Host "alive: $(-not $p.HasExited)"; Log 4
Stop-Process $p
