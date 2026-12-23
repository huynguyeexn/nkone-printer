# Launches the built app, opens every tab, runs a trace and a loopback P2P check, and saves screenshots.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$out = New-Item -ItemType Directory -Force smoke
$AE = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]

function Find-All($root, $type) {
    $c = [System.Windows.Automation.PropertyCondition]::new($AE::ControlTypeProperty, $type)
    @($root.FindAll('Descendants', $c))
}
function Shot($name) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = [System.Drawing.Bitmap]::new($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save("$out/$name.png"); $g.Dispose(); $bmp.Dispose()
}
function Dump($label) {
    Write-Host "== $label"
    foreach ($row in (Find-All $win $CT::DataItem)) {
        Write-Host ('  ' + ((Find-All $row $CT::Text | ForEach-Object { $_.Current.Name }) -join ' | '))
    }
}
function Click($pattern) {
    $btn = Find-All $win $CT::Button | Where-Object { $_.Current.Name -match $pattern } | Select-Object -First 1
    if (-not $btn) { throw "Button not found: $pattern" }
    $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

(New-Object -ComObject Shell.Application).MinimizeAll()
$p = Start-Process src/NKOnePrinter.App/bin/Release/net48/NKOnePrinterDoctor.exe -PassThru
$sw = [Diagnostics.Stopwatch]::StartNew()
while ($p.MainWindowHandle -eq 0) {
    if ($p.HasExited) {
        Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 2 } -MaxEvents 5 | Format-List | Out-String | Write-Host
        throw "App exited at startup, code $($p.ExitCode)"
    }
    if ($sw.Elapsed.TotalSeconds -gt 60) { Shot 'no-window'; throw 'No window after 60s' }
    Start-Sleep -Milliseconds 300; $p.Refresh()
}
Write-Host "Window '$($p.MainWindowTitle)' after $($sw.ElapsedMilliseconds) ms"
$win = $AE::FromHandle($p.MainWindowHandle)
$win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Maximized')
Start-Sleep 2

$tabs = Find-All $win $CT::TabItem
Write-Host "Tabs: $($tabs.Count)"
$sel = [System.Windows.Automation.SelectionItemPattern]::Pattern
for ($i = 0; $i -lt $tabs.Count; $i++) {
    $tabs[$i].GetCurrentPattern($sel).Select(); Start-Sleep 1
    Shot "tab$($i + 1)"; Dump $tabs[$i].Current.Name
}

$tabs[0].GetCurrentPattern($sel).Select(); Start-Sleep 1
Click 'Trace 7'
$sw.Restart()
# The status bar text starts with "Trace " and holds a colon only once the run has finished.
while ($sw.Elapsed.TotalSeconds -lt 120) {
    Start-Sleep 1
    if (Find-All $win $CT::Text | Where-Object { $_.Current.Name -match '^Trace \S+ \S+: ' }) { break }
}
Write-Host "Trace took $([int]$sw.Elapsed.TotalSeconds) s"
Shot 'trace'; Dump 'Trace result'

$tabs[6].GetCurrentPattern($sel).Select(); Start-Sleep 1
Click 'Host Listener'; Start-Sleep 3
$pin = Find-All $win $CT::Text | Where-Object { $_.Current.Name -match '^\d{6}$' } | Select-Object -First 1
if (-not $pin) { Shot 'p2p'; throw 'Host listener showed no PIN' }
$vp = [System.Windows.Automation.ValuePattern]::Pattern
$edits = Find-All $win $CT::Edit
$edits[1].GetCurrentPattern($vp).SetValue('127.0.0.1')
$edits[2].GetCurrentPattern($vp).SetValue($pin.Current.Name)
$connect = Find-All $win $CT::Button | Where-Object { $_.Current.Name -match '&|i chi' -and $_.Current.Name -notmatch 'Listener' } | Select-Object -Last 1
$connect.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep 5
Shot 'p2p'; Dump 'P2P loopback'
Find-All $win $CT::ListItem | ForEach-Object { Write-Host "  log: $($_.Current.Name)" }

$p.Refresh(); if ($p.HasExited) { throw 'App crashed' }
[void]$p.CloseMainWindow()
if (-not $p.WaitForExit(10000)) { throw 'App did not close' }
Write-Host "Closed cleanly, exit code $($p.ExitCode)"

# Small JPEG copies in the log, so the screenshots can be read without the artifact download.
$jpg = [System.Drawing.Imaging.ImageFormat]::Jpeg
foreach ($f in Get-ChildItem $out -Filter *.png) {
    $img = [System.Drawing.Image]::FromFile($f.FullName); $ms = [IO.MemoryStream]::new()
    $img.Save($ms, $jpg); $img.Dispose()
    $b64 = [Convert]::ToBase64String($ms.ToArray())
    for ($i = 0; $i -lt $b64.Length; $i += 4000) {
        Write-Host "IMG $($f.BaseName) $($b64.Substring($i, [Math]::Min(4000, $b64.Length - $i)))"
    }
}
