$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$bin = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48).Path
Add-Type -Path "$bin\NKOnePrinter.Core.dll"
$S = 'NKOnePrinter.Core.Services'
function Show($name, $r) { Write-Host "## $name => $($r.Success) | $($r.Win32ErrorCode) | $($r.Message) | $($r.Details)" }
function Check($name, $ok) { Write-Host "$(if ($ok) {'PASS'} else {'FAIL'}) $name" }
$tmp = (New-Item -ItemType Directory -Force C:\nk).FullName
$reg = New-Object NKOnePrinter.Core.Native.WindowsRegistryProvider
$backup = New-Object "$S.RegistryBackupService" $tmp, $reg
$audit = New-Object "$S.RegistryAuditService" $reg, $backup
$sp = New-Object "$S.SpoolerService"; $lan = New-Object "$S.LanSharingService" $tmp
$sym = New-Object "$S.SystemSymptomProbe" (New-Object "$S.NetworkHostProbe"), (New-Object "$S.CredentialService"), $sp, (New-Object "$S.DriverService")
$pc = New-Object "$S.SystemShareProbe" $reg, $audit, $lan
$svc = New-Object "$S.ShareConditionService" $pc, $sym
$fix = New-Object "$S.ShareFixService" $audit, $lan, $sp
function Dump($list) { $list | ForEach-Object { Write-Host "  $($_.StatusText) | $($_.NeedText) | $($_.Title) | $($_.Finding) | $($_.Fix) $($_.Preset)" } }

Write-Host "build $($pc.WindowsBuild) home=$($pc.IsHomeEdition) server=$($pc.IsServerEdition)"
$sw = [Diagnostics.Stopwatch]::StartNew()
Write-Host '== Host as shipped'; Dump $svc.CheckHost(); Write-Host "  $($sw.ElapsedMilliseconds) ms"

Write-Host '== Host broken on purpose'
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name "$tmp\out.txt"
Add-Printer -Name 'NK Smoke' -DriverName 'Generic / Text Only' -PortName "$tmp\out.txt" -Shared -ShareName NKSMOKE
Get-NetConnectionProfile | ForEach-Object { Write-Host "  $($_.Name) $($_.NetworkCategory)" }
Get-NetConnectionProfile | Set-NetConnectionProfile -NetworkCategory Public
Get-NetFirewallPortFilter -Protocol TCP | Where-Object LocalPort -In 445, 'RPC', 'RPCEPMap' | Get-NetFirewallRule | Where-Object Direction -eq 'Inbound' | Disable-NetFirewallRule
Get-NetFirewallPortFilter -Protocol TCP | Where-Object LocalPort -In 445, 'RPC', 'RPCEPMap' | Get-NetFirewallRule | Where-Object { $_.Enabled -eq 'True' -and $_.Direction -eq 'Inbound' } | ForEach-Object { Write-Host "  still on: $($_.DisplayName) [$($_.DisplayGroup)] $($_.Profile)" }
powercfg /change standby-timeout-ac 30
New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers' -Force | Out-Null
Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers' RegisterSpoolerRemoteRpcEndPoint 2 -Type DWord
Stop-Service LanmanServer -Force; Stop-Service Spooler -Force; Set-Service Spooler -StartupType Disabled
$sw.Restart(); $rules = [NKOnePrinter.Core.Services.FirewallService]::ReadInboundRules(); Write-Host "  $($rules.Count) rules in $($sw.ElapsedMilliseconds) ms"
$left = (New-Object -ComObject HNetCfg.FwPolicy2).Rules | Where-Object { $_.Enabled -and $_.Direction -eq 1 -and $_.Protocol -in 6, 256 -and -not $_.LocalUserOwner -and ($_.LocalPorts -match '(^|,)(445|RPC|RPC-EPMap|135)(,|$)' -or ($_.LocalPorts -in $null, '', '*')) -and $_.ApplicationName -in $null, '', 'System', "$env:windir\system32\svchost.exe", "$env:windir\system32\spoolsv.exe" }
$left | ForEach-Object { Write-Host "  left: $($_.Name) | $($_.Grouping) | ports=$($_.LocalPorts) app=$($_.ApplicationName) svc=$($_.ServiceName) remote=$($_.RemoteAddresses) prof=$($_.Profiles)" }
$left | Where-Object { $_.LocalPorts -match '445' } | ForEach-Object { $_.Enabled = $false }
$broken = $svc.CheckHost(); Dump $broken; Check 'firewall seen as closed' (@($broken | Where-Object { $_.Fix -eq 'OpenFirewall' }).Count -eq 2)
Set-Service Spooler -StartupType Automatic; Start-Service Spooler
$broken = $svc.CheckHost()
Show 'fix all' ($fix.Apply([NKOnePrinter.Core.Models.ShareCondition[]]@($broken | Where-Object CanFixInBulk)))
$after = $svc.CheckHost(); Dump $after
Check 'no required item left' (-not ($after | Where-Object { $_.Status -eq 'Error' }))
Check 'network private' ((Get-NetConnectionProfile)[0].NetworkCategory -eq 'Private')
Check 'public profile not opened' (-not (Get-NetFirewallRule -Group '@FirewallAPI.dll,-28502' | Where-Object { $_.Enabled -eq 'True' -and ("$($_.Profile)" -match 'Public|Any') }))
Write-Host "  $([NKOnePrinter.Core.Models.ShareCondition].Name) $([NKOnePrinter.Core.Services.ShareConditionService]::Summarize($after, $true))"

Write-Host '== Situational and rollback'
$np = $after | Where-Object { $_.Preset -eq 'ListenRpcNamedPipes' }
Show 'named pipes' ($fix.Apply([NKOnePrinter.Core.Models.ShareCondition[]]@($np)))
$rpc = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC'
Check 'RpcProtocols 7' ((Get-ItemProperty $rpc).RpcProtocols -eq 7)
Show 'rollback' ($backup.RestoreBackup($backup.ListBackups()[0]))
Check 'RpcProtocols gone' ($null -eq (Get-ItemProperty $rpc -ErrorAction SilentlyContinue).RpcProtocols)

Write-Host '== Permissions'
$P = [NKOnePrinter.Core.Services.PrinterPermissionService]
Check 'everyone prints' ($P::EveryoneCanPrint('NK Smoke') -eq $true)
Set-Printer 'NK Smoke' -PermissionSDDL 'G:SYD:(A;;LCSWSDRCWDWO;;;BA)(A;OIIO;RPWPSDRCWDWO;;;BA)'
Check 'admins only' ($P::EveryoneCanPrint('NK Smoke') -eq $false)

Write-Host '== Client'
$sw.Restart(); Dump $svc.CheckClient("\\$env:COMPUTERNAME\NKSMOKE"); Write-Host "  $($sw.ElapsedMilliseconds) ms"
Dump $svc.CheckClient('\\KHONGCO\X')
Show 'auto setup' ((New-Object "$S.HostSetupService" $audit, $sp).RunHostAutoSetupAsync($null).Result)
exit 0
