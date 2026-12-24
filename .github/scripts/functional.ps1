$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$bin = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48).Path
Add-Type -Path "$bin\NKOnePrinter.Core.dll"
$S = 'NKOnePrinter.Core.Services'; $tmp = (New-Item -ItemType Directory -Force C:\nk).FullName
function Show($n, $r) { Write-Host "## $n => $($r.Success) | $($r.Win32ErrorCode) | $($r.Message) | $($r.Details)" }
function Check($n, $ok) { Write-Host "$(if ($ok) {'PASS'} else {'FAIL'}) $n" }
$reg = New-Object NKOnePrinter.Core.Native.WindowsRegistryProvider
$backup = New-Object "$S.RegistryBackupService" $tmp, $reg
$audit = New-Object "$S.RegistryAuditService" $reg, $backup
$sp = New-Object "$S.SpoolerService"; $lan = New-Object "$S.LanSharingService" $tmp; $user = New-Object "$S.DesktopUserService"
$sym = New-Object "$S.SystemSymptomProbe" (New-Object "$S.NetworkHostProbe"), (New-Object "$S.CredentialService"), $sp, (New-Object "$S.DriverService"), $user
$wiz = New-Object "$S.SymptomWizardService" $sym
$cond = New-Object "$S.ShareConditionService" (New-Object "$S.SystemShareProbe" $reg, $audit, $lan), $sym
$fix = New-Object "$S.ShareFixService" $audit, $lan, $sp, $backup
function Wizard($s, $t = 'HP Ke Toan') { Write-Host "-- $s"; $r = $wiz.Run($s, $t); $r | ForEach-Object { Write-Host "  $($_.Status) | $($_.Title) | $($_.Finding) | $($_.Advice) | $($_.Fix) $($_.DriverName)" }; $script:last = $r }
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name "$tmp\out.txt"
Add-Printer -Name 'HP Ke Toan' -DriverName 'Generic / Text Only' -PortName "$tmp\out.txt" -Shared -ShareName HPKETOAN
Get-PrinterDriver | ForEach-Object { Write-Host "  driver $($_.Name)" }

Wizard NotPrinting; Wizard WrongOutput; Check 'text-only driver is noticed' (@($last | Where-Object Title -eq 'Loại driver')[0].Status -eq 'Warning')
Wizard SlowPrinting; Check 'advanced printing offered' (@($last.Fix) -contains 'DisableAdvancedPrinting')
$r = $sp.DisableAdvancedPrinting('HP Ke Toan'); Show 'advanced off' $r
$w = Get-CimInstance Win32_Printer -Filter "Name='HP Ke Toan'"; Write-Host "  RawOnly=$($w.RawOnly) Shared=$($w.Shared) Attr=$($w.Attributes)"; Check 'advanced off' ($w.RawOnly -and $w.Shared)
Wizard SlowPrinting; Check 'not offered again' (@($last.Fix) -notcontains 'DisableAdvancedPrinting')

foreach ($n in 'Microsoft PCL6 Class Driver', 'Microsoft PS Class Driver', 'Microsoft XPS Document Writer') { Add-PrinterDriver -Name $n -ErrorAction SilentlyContinue }
Get-PrinterDriver | ForEach-Object { Write-Host "  v$($_.MajorVersion) $($_.Name)" }
$ways = [ordered]@{
  app = { param($d) $r = $sp.SwitchDriver('T', $d); "$($r.Success) $($r.Win32ErrorCode)" }
  cmdlet = { param($d) try { Set-Printer T -DriverName $d -ErrorAction Stop; 'ok' } catch { "$($_.Exception.Message) $($_.FullyQualifiedErrorId)" } }
  printui = { param($d) $q = Start-Process rundll32 "printui.dll,PrintUIEntry /Xs /q /n `"T`" DriverName `"$d`"" -PassThru; if (-not $q.WaitForExit(8000)) { $q.Kill(); 'hung' } }
}
foreach ($shared in $false, $true) { foreach ($from in 'Microsoft PCL6 Class Driver', 'Microsoft IPP Class Driver') { foreach ($w in $ways.Keys) {
  Add-Printer T -DriverName $from -PortName "$tmp\out.txt" -Shared:$shared -ShareName T -ErrorAction SilentlyContinue
  if (-not (Get-Printer T -ErrorAction SilentlyContinue)) { Write-Host "  cannot add with $from"; continue }
  $sd = (Get-Printer T -Full).PermissionSDDL; $m = & $ways[$w] 'Generic / Text Only'
  Write-Host "  SWITCH $from shared=$shared $w => $m => $((Get-Printer T).DriverName) shared=$((Get-Printer T).Shared) $((Get-Printer T).ShareName) | sddl same=$($sd -eq (Get-Printer T -Full).PermissionSDDL)"; Remove-Printer T
} } }
$sp.SwitchDriver('HP Ke Toan', 'Microsoft PCL6 Class Driver') | Out-Null; $want = 'Microsoft PCL6 Class Driver'
$g = Get-Printer 'HP Ke Toan'; Check "switched ($($g.DriverName), $($g.PortName), $($g.ShareName))" ($want -and $g.DriverName -eq $want -and $g.PortName -eq "$tmp\out.txt" -and $g.Shared)
Show 'switch to a driver that does not exist' $sp.SwitchDriver('HP Ke Toan', 'No Such Driver')
Show 'back' $sp.SwitchDriver('HP Ke Toan', 'Generic / Text Only')

Write-Host "  default now: $($user.GetDefaultPrinter())"
Show 'default' $user.SetDefaultPrinter('HP Ke Toan'); Check 'default' ((Get-CimInstance Win32_Printer -Filter 'Default=true').Name -eq 'HP Ke Toan')
Show 'default to nothing' $user.SetDefaultPrinter('Nope')

$k = 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\HP Ke Toan\CopyFiles\BIDI'
New-Item $k -Force | Out-Null; New-ItemProperty $k -Name Module -Value 'x.dll' -Force | Out-Null
$c = $cond.CheckHost() | Where-Object Fix -eq 'RemoveBidiFiles'; Write-Host "  $($c.StatusText) $($c.Title) | $($c.Finding)"; Check 'bidi seen' ($null -ne $c)
$list = New-Object "System.Collections.Generic.List[NKOnePrinter.Core.Models.ShareCondition]"; $list.Add($c)
Show 'bidi' $fix.Apply($list); Check 'bidi gone' (-not (Test-Path $k)); Check 'bidi row gone' (-not ($cond.CheckHost() | Where-Object Fix -eq 'RemoveBidiFiles'))
Show 'rollback' $backup.RestoreBackup($backup.ListBackups()[0]); Check 'bidi back after rollback' (Test-Path $k)

# Crashes written the way Windows Error Reporting writes them
$d = 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers\Version-3\NK Bad Driver'
New-Item $d -Force | Out-Null; New-ItemProperty $d -Name 'Dependent Files' -PropertyType MultiString -Value @('nkbad.dll') -Force | Out-Null
1..3 | ForEach-Object { [Diagnostics.EventLog]::WriteEvent('Application Error', [Diagnostics.EventInstance]::new(1000, 100, 'Error'), @('spoolsv.exe', '10.0.1', '0', 'nkbad.dll', '1.0', '0', 'c0000005', '10', '1', '0', 'C:\Windows\System32\spoolsv.exe', 'C:\x\nkbad.dll', 'id', '', '')) }
Wizard NotPrinting; Check 'crashing driver named' ($last[0].Finding -match 'NK Bad Driver')
Remove-Item $d -Recurse

sc.exe config Spooler depend= RPCSS/http/NkGone | Write-Host; Stop-Service Spooler -Force; Start-Service Spooler -ErrorAction SilentlyContinue; Write-Host "  spooler: $((Get-Service Spooler).Status)"
Wizard NotPrinting; Check 'broken dependency seen' ($last[-1].Fix -eq 'RepairSpoolerDependencies')
Show 'dependency' ([NKOnePrinter.Core.Services.SpoolerCrashService]::RemoveBrokenDependencies())
Check 'spooler runs again' ((Get-Service Spooler).Status -eq 'Running'); sc.exe qc Spooler | Select-String 'DEPEND|http' | Write-Host

# What a printer that is switched off looks like
Add-PrinterPort -Name DeadPort -PrinterHostAddress 192.0.2.1 -ErrorAction SilentlyContinue
Add-Printer -Name 'May tat' -DriverName 'Generic / Text Only' -PortName DeadPort; 'x' | Out-Printer 'May tat'; Start-Sleep 25
$sym.ListJobs('May tat') | ForEach-Object { Write-Host ("  job 0x{0:X} {1} stuck={2} waiting={3}" -f $_.StatusCode, $_.StatusText, $_.IsSuspectedStuck, $_.IsWaitingForPrinter) }
Wizard NotPrinting 'May tat'; Check 'no advice to delete' (@($last.Fix) -notcontains 'ClearPrinterJobs')
exit 0
