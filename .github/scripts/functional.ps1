$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$bin = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48).Path
Add-Type -Path "$bin\NKOnePrinter.Core.dll"
$S = 'NKOnePrinter.Core.Services'
function Show($name, $r) { Write-Host "## $name => $($r.Success) | $($r.Win32ErrorCode) | $($r.Message) | $($r.Details)" }
$tmp = (New-Item -ItemType Directory -Force "C:\nk").FullName
Set-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -Enabled True
Add-Content C:\Windows\System32\drivers\etc\hosts "`n$((Get-NetIPConfiguration | Where-Object IPv4DefaultGateway | Select-Object -First 1).IPv4Address.IPAddress) nkhost"
$srv = 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters'; $wks = 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters'; $lsa = 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa'
Set-ItemProperty $srv DisableStrictNameChecking 1 -Type DWord
New-ItemProperty $srv OptionalNames -Value nkhost -PropertyType MultiString -Force | Out-Null
New-ItemProperty $lsa DisableLoopbackCheck -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Control\Print DnsOnWire -Value 1 -PropertyType DWord -Force | Out-Null
Add-PrinterDriver -Name 'Generic / Text Only'; Add-PrinterPort -Name "$tmp\out.txt"
Add-Printer -Name 'NK Smoke' -DriverName 'Generic / Text Only' -PortName "$tmp\out.txt" -Shared -ShareName 'NKSMOKE'
Restart-Service LanmanServer, Spooler -Force; Start-Sleep 3
Write-Host "OS $([Environment]::OSVersion.Version) LimitBlank=$((Get-ItemProperty $lsa).LimitBlankPasswordUse)"
Get-SmbClientConfiguration | Format-List EnableInsecureGuestLogons, RequireSecuritySignature | Out-String | Write-Host
Get-SmbServerConfiguration | Format-List RequireSecuritySignature | Out-String | Write-Host
$reg = New-Object NKOnePrinter.Core.Native.WindowsRegistryProvider
$acc = New-Object "$S.ShareAccountService" $reg
$audit = New-Object "$S.RegistryAuditService" $reg, (New-Object "$S.RegistryBackupService" $tmp, $reg)
$cred = New-Object "$S.CredentialService"; $probe = New-Object "$S.NetworkHostProbe"
$lan = New-Object "$S.LanSharingService" $tmp
$n = $env:COMPUTERNAME; $h = 'nkhost'
function Drop { cmd /c "net use * /delete /y >nul 2>&1"; [void]$cred.DisconnectHost($h) }

Write-Host '== Guest'
Show 'guest on' ($lan.SetPasswordRequired($false))
foreach ($limit in 1, 0) { foreach ($guest in 0, 1) { foreach ($sign in 1, 0) {
    Set-ItemProperty $lsa LimitBlankPasswordUse $limit -Type DWord
    Set-ItemProperty $wks AllowInsecureGuestAuth $guest -Type DWord; Set-ItemProperty $wks RequireSecuritySignature $sign -Type DWord
    Start-Sleep 1
    Show "guest: limit=$limit allowGuest=$guest signing=$sign" ($cred.TestSmbLogin($h, "$n\guest", '')); Drop
} } }
Write-Host '== Connect as Guest from the file'
Set-ItemProperty $lsa LimitBlankPasswordUse 1 -Type DWord; Set-ItemProperty $wks AllowInsecureGuestAuth 0 -Type DWord; Remove-ItemProperty $wks RequireSecuritySignature
$store = New-Object "$S.AppDataStore" "$tmp\data"
$cf = New-Object "$S.ConnectionFileService" (New-Object "$S.DriverService"), (New-Object "$S.PrinterProvisionService" $audit), $cred, (New-Object "$S.DesktopUserService"), (New-Object "$S.HostIdentityService" $store), $probe
Add-Type 'public static class Sink { public static System.Action<string> Log = s => System.Console.WriteLine("    " + s); }'
[void]$cf.ExportFolder($tmp, $cf.ListSharedPrinters(), 'guest', "$bin\NKOnePrinterDoctor.exe", $true)
$file = Get-ChildItem "$tmp\KetNoiMayIn_*\*.nkprinter"; $problem = ''
$data = $cf.GetType()::Read($file.FullName, [ref]$problem); $data.Printers | ForEach-Object { $_.IsSelected = $true }
Show 'before' ($cf.ConnectAsync($data, $file.FullName, 'guest', '', [Sink]::Log).Result)
$sc = New-Object "$S.ShareConditionService" (New-Object "$S.SystemShareProbe" $reg, $audit, $lan), $null
$presets = $sc.MissingGuestPresets(); Write-Host "  presets: $($presets -join ', ')"
foreach ($x in $presets) { Show $x ($audit.ApplyPreset($x, $true)) }
Show 'after' ($cf.ConnectAsync($data, $file.FullName, 'guest', '', [Sink]::Log).Result)
exit 0
