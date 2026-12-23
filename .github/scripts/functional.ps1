$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -Path (Resolve-Path src/NKOnePrinter.App/bin/Release/net48/NKOnePrinter.Core.dll)
$S = 'NKOnePrinter.Core.Services'
function Show($name, $r) { Write-Host "## $name => $($r.Success) | $($r.Message) | $($r.Details)" }
function Check($name, $ok) { Write-Host "$(if ($ok) {'PASS'} else {'FAIL'}) $name" }
$tmp = (New-Item -ItemType Directory -Force "$env:TEMP\nk").FullName

Write-Host '== Registry layout'
$d = 'HKLM\SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers'
reg query $d; reg query "$d\Version-3"
$reg = New-Object NKOnePrinter.Core.Native.WindowsRegistryProvider
$backup = New-Object "$S.RegistryBackupService" $tmp, $reg
$audit = New-Object "$S.RegistryAuditService" $reg, $backup
$audit.AuditAll() | ForEach-Object { Write-Host "  $($_.Category) | $($_.Status) | $($_.ActualValue)" }

Write-Host '== Rollback'
$k = 'HKLM:\SYSTEM\CurrentControlSet\Control\Print'
Check 'absent before' ($null -eq (Get-ItemProperty $k).RpcAuthnLevelPrivacyEnabled)
Show 'fix 011b' ($audit.ApplyPreset('Fix0x0000011b', $true))
Show 'fix 070d' ($audit.ApplyPreset('Fix0x0000070d', $true))
Check 'fix wrote 0' ((Get-ItemProperty $k).RpcAuthnLevelPrivacyEnabled -eq 0)
$oldest = @($backup.ListBackups())[-1]
Show 'fix guest' ($audit.ApplyPreset('FixAllowInsecureGuestAuth', $true))
Show 'rollback' ($backup.RestoreBackup($oldest))
Check 'absent after rollback' ($null -eq (Get-ItemProperty $k).RpcAuthnLevelPrivacyEnabled)
Check 'Drivers\Directory absent after rollback' ($null -eq (Get-ItemProperty "Registry::$d").Directory)
Get-Content $oldest.FilePath | Select-String '=-' | ForEach-Object { Write-Host "  $_" }

Write-Host '== SID'
Write-Host (Invoke-Expression "[$S.MachineSidService]::GetMachineSid()")
Check 'SID matches local accounts' ((Get-LocalUser | Select-Object -First 1).SID.AccountDomainSid.Value -eq (Invoke-Expression "[$S.MachineSidService]::GetMachineSid()"))
Write-Host "6167 events: $(Invoke-Expression "[$S.MachineSidService]::CountMachineIdMismatchEvents()")"

Write-Host '== Share account'
$acc = New-Object "$S.ShareAccountService"
$pw = 'Kho-Giay-27x!'
Show 'create' ($acc.CreateShareUser('mayin', $pw))
Show 'create again' ($acc.CreateShareUser('mayin', $pw))
$u = Get-LocalUser mayin; Check 'enabled, never expires' ($u.Enabled -and -not $u.PasswordExpires)
$groups = Get-LocalGroup | Where-Object { (net localgroup $_.Name) -contains 'mayin' }
Check "no groups ($($groups.Name -join ','))" (-not $groups)
net use '\\127.0.0.1\IPC$' $pw "/user:$env:COMPUTERNAME\mayin" 2>&1 | Out-Host
Check 'SMB logon works' ($LASTEXITCODE -eq 0)
cmd /c 'dir \\127.0.0.1\C$ >nul 2>&1'; Check 'admin share denied' ($LASTEXITCODE -ne 0)
net use '\\127.0.0.1\IPC$' /delete /y | Out-Null
try { Start-Process cmd '/c exit' -Credential (New-Object pscredential "$env:COMPUTERNAME\mayin", (ConvertTo-SecureString $pw -AsPlainText -Force)) -WorkingDirectory C:\ -ErrorAction Stop; Check 'interactive logon denied' $false }
catch { Write-Host "  $($_.Exception.Message)"; Check 'interactive logon denied' $true }

Write-Host '== Services, firewall, scan'
$lan = New-Object "$S.LanSharingService" $tmp
Show 'workgroup' ($lan.FixWorkgroupVisibility())
Get-Service fdPHost, FDResPub, SSDPSRV, upnphost | ForEach-Object { Write-Host "  $($_.Name) $($_.Status) $($_.StartType)" }
Get-NetFirewallRule -Group '@FirewallAPI.dll,-32752' | Group-Object Profile, Enabled | ForEach-Object { Write-Host "  rules $($_.Name): $($_.Count)" }
Show 'scan' ((New-Object "$S.SystemHealthService").FixScanService())

Write-Host '== NetBIOS'
function Nb { (Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=TRUE' | ForEach-Object { $_.TcpipNetbiosOptions }) -join ',' }
$before = Nb; Show 'enable' ($lan.EnableNetbios()); $on = Nb; Show 'undo' ($lan.UndoNetbios()); $after = Nb
Write-Host "  $before -> $on -> $after"; Check 'netbios undo' ($before -eq $after -and $on -notmatch '[02]')
Show 'undo again' ($lan.UndoNetbios())

Write-Host '== Password sharing'
Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -RequireSecuritySignature $false -Confirm:$false
Set-SmbServerConfiguration -RequireSecuritySignature $false -Confirm:$false
function GuestTry { cmd /c 'net use \\127.0.0.1\IPC$ x /user:nosuchuser >nul 2>&1'; $rc = $LASTEXITCODE; cmd /c 'net use \\127.0.0.1\IPC$ /delete /y >nul 2>&1'; $rc -eq 0 }
Write-Host "  required: $($lan.IsPasswordRequired())"
Show 'on (baseline)' ($lan.SetPasswordRequired($true)); Check 'stranger refused' (-not (GuestTry))
Show 'off' ($lan.SetPasswordRequired($false)); Check 'state off' ($lan.IsPasswordRequired() -eq $false); Check 'stranger admitted' (GuestTry)
Show 'on' ($lan.SetPasswordRequired($true)); Check 'state on' ($lan.IsPasswordRequired() -eq $true); Check 'stranger refused again' (-not (GuestTry))
Write-Host "  guest enabled: $((Get-LocalUser | Where-Object { $_.SID.Value -like '*-501' }).Enabled)"

Write-Host '== Windows tools'
(New-Object "$S.WindowsToolsService").ListAvailableTools() | ForEach-Object { Write-Host "  $($_.FileName) $($_.Arguments)" }
exit 0
