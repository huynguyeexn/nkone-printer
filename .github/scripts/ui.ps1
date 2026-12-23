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
net accounts /lockoutthreshold:10 /lockoutduration:10 /lockoutwindow:10
$nav[2].GetCurrentPattern($sel).Select(); Start-Sleep 1
Click '^Ho.n t.c$'; Start-Sleep 2; Log 3; Shot 'page3'
$b = Btn '^T.t kh.a$'; Hover $b 'hover_lockout'
$r = $b.Current.BoundingRectangle
function Mouse { [void][M]::SetCursorPos([int]($r.X + 10), [int]($r.Y + 8)); [M]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [M]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 2 }
Mouse; Shot 'warning'; [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 2
Write-Host 'after Enter (default No):'; net accounts | Select-String 'threshold'
Mouse; [System.Windows.Forms.SendKeys]::SendWait('{LEFT}{ENTER}'); Start-Sleep 3
Write-Host 'after Yes:'; net accounts | Select-String 'threshold'; Shot 'disabled'
Click '^Ho.n t.c$'; Start-Sleep 3; Write-Host 'after undo:'; net accounts | Select-String 'threshold'; Shot 'undone'
Click '^M. kh.a$'; Start-Sleep 2; Log 6
$p.Refresh(); Write-Host "alive: $(-not $p.HasExited)"; Stop-Process $p

