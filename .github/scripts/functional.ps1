$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$bin = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48).Path
Add-Type -Path "$bin\NKOnePrinter.Core.dll"
$S = 'NKOnePrinter.Core.Services'
function Show($name, $r) { Write-Host "## $name => $($r.Success) | $($r.Win32ErrorCode) | $($r.Message) | $($r.Details)" }
function Check($name, $ok) { Write-Host "$(if ($ok) {'PASS'} else {'FAIL'}) $name" }
$tmp = (New-Item -ItemType Directory -Force "C:\nk").FullName
Add-Type 'public static class Sink { public static System.Action<string> Log = s => System.Console.WriteLine("    " + s); }'
$log = [Sink]::Log
$store = New-Object "$S.AppDataStore" "$tmp\data"
$spooler = New-Object "$S.SpoolerService"

Write-Host '== Updates'
$wu = New-Object "$S.WindowsUpdateService"
$wu.ListInstalled() | Select-Object -First 8 | ForEach-Object { Write-Host "  $($_.Kb) $($_.InstalledOn) $($_.Title)" }

Write-Host '== Watch'
sc.exe qfailure Spooler > "$tmp\before.txt"; Get-Content "$tmp\before.txt" | Write-Host
$watch = New-Object "$S.HostWatchService" $store, $spooler
Register-ObjectEvent $watch Alert -Action { Write-Host "  ALERT $($args[0]) | $($args[1])" } | Out-Null
Show 'enable' ($watch.Enable("$bin\NKOnePrinterDoctor.exe"))
Show 'enable twice' ($watch.Enable("$bin\NKOnePrinterDoctor.exe"))
sc.exe qfailure Spooler | Write-Host
Check 'exe copied' (Test-Path "$env:ProgramFiles\NKOnePrinterDoctor\NKOnePrinterDoctor.exe")
$t = Get-ScheduledTask NKOnePrinterDoctor_Watch; Check 'task' ($t.Actions[0].Arguments -eq '--tray' -and $t.Principal.RunLevel -eq 'Highest'); Write-Host "  $($t.Principal.GroupId) $($t.Actions[0].Execute) $($t.Triggers[0].CimClass.CimClassName)"
taskkill /f /im spoolsv.exe | Out-Null; Start-Sleep 9
Check 'Windows restarts after a crash' ((Get-Service Spooler).Status -eq 'Running')
Stop-Service Spooler -Force; $now = Get-Date
$watch.Tick($now); Check 'waits' ((Get-Service Spooler).Status -eq 'Stopped')
$watch.Tick($now.AddSeconds(20)); Check 'app restarts it' ((Get-Service Spooler).Status -eq 'Running')
Show 'disable' ($watch.Disable())
sc.exe qfailure Spooler > "$tmp\after.txt"; Check 'recovery restored' (-not (Compare-Object (Get-Content "$tmp\before.txt") (Get-Content "$tmp\after.txt")))
Check 'task gone' (-not (Get-ScheduledTask NKOnePrinterDoctor_Watch -ErrorAction SilentlyContinue))
$c = $wu.FindFirstSpoolerCrash(); Check "crash found ($c)" ($null -ne $c)

Write-Host '== Host and client on one PC'
Set-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -Enabled True
Add-PrinterDriver -Name 'Generic / Text Only'
Add-PrinterPort -Name "$tmp\out.txt"
Add-Printer -Name 'NK Smoke' -DriverName 'Generic / Text Only' -PortName "$tmp\out.txt" -Shared -ShareName 'NKSMOKE'
$pw = 'Kho-Giay-27x!'
Show 'share user' ((New-Object "$S.ShareAccountService").CreateShareUser('mayin', $pw))
$reg = New-Object NKOnePrinter.Core.Native.WindowsRegistryProvider
$audit = New-Object "$S.RegistryAuditService" $reg, (New-Object "$S.RegistryBackupService" $tmp, $reg)
$cred = New-Object "$S.CredentialService"; $probe = New-Object "$S.NetworkHostProbe"; $ident = New-Object "$S.HostIdentityService" $store
$drv = New-Object "$S.DriverService"; $prov = New-Object "$S.PrinterProvisionService" $audit
$me = New-Object "$S.DesktopUserService"
try { Write-Host "  other user: '$($me.OtherUserName)'" } catch { Write-Host "  other user: $($_.Exception.Message)" }
$cf = New-Object "$S.ConnectionFileService" $drv, $prov, $cred, $me, $ident, $probe
$shared = $cf.ListSharedPrinters(); $shared | ForEach-Object { Write-Host "  shared: $($_.DisplayName) as $($_.ShareName), $($_.DriverName)" }
Show 'export folder' ($cf.ExportFolder($tmp, $shared, 'mayin', "$bin\NKOnePrinterDoctor.exe", $true))
$file = Get-ChildItem "$tmp\KetNoiMayIn_*\*.nkprinter"; Get-ChildItem $file.DirectoryName -Recurse -File | ForEach-Object { Write-Host "  $($_.FullName) $($_.Length)" }
Get-Content $file.FullName -Encoding UTF8 | Write-Host
$problem = ''; # Windows refuses \\self\printer, so this PC gets a second name that looks like another host.
Add-Content C:\Windows\System32\drivers\etc\hosts "`n$((Get-NetIPConfiguration | Where-Object IPv4DefaultGateway | Select-Object -First 1).IPv4Address.IPAddress) nkhost"
Set-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters DisableStrictNameChecking 1 -Type DWord
New-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters OptionalNames -Value nkhost -PropertyType MultiString -Force | Out-Null
New-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Control\Lsa DisableLoopbackCheck -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Control\Print DnsOnWire -Value 1 -PropertyType DWord -Force | Out-Null
Restart-Service LanmanServer, Spooler -Force; Start-Sleep 3
$realName = $env:COMPUTERNAME; $t = [IO.File]::ReadAllText($file.FullName) -replace """HostName"": ""$realName""", '"HostName": "nkhost"'; [IO.File]::WriteAllText($file.FullName, $t)
$data = $cf::Read($file.FullName, [ref]$problem); Check "read ($problem)" ($null -ne $data)
$data.Printers | ForEach-Object { $_.IsSelected = $true }
Show 'wrong password' ($cf.ConnectAsync($data, $file.FullName, 'mayin', 'sai', $log).Result)
$r = $cf.ConnectAsync($data, $file.FullName, 'mayin', $pw, $log).Result; Show 'connect' $r
Get-Printer | ForEach-Object { Write-Host "  $($_.Name) | $($_.PortName) | $($_.Type)" }
[NKOnePrinter.Core.Native.NetUseNative]::ListConnections() | ForEach-Object { Write-Host "  session $_" }

Show 'connect again' ($cf.ConnectAsync($data, $file.FullName, 'mayin', $pw, $log).Result)
Write-Host '== Symptoms'
$sym = New-Object "$S.SymptomWizardService" (New-Object "$S.SystemSymptomProbe" $probe, $cred, $spooler, $drv)
$h = "nkhost"
foreach ($case in @(@('PrinterNotFound', "\\$h\NKSMOKE"), @('PrinterNotFound', "\\$h\KHONGCO"), @('PrinterNotFound', '\\KHONGCOMAY\X'), @('PasswordLoop', "\\$h\NKSMOKE"), @('NotPrinting', 'NK Smoke'))) {
    Write-Host "  -- $($case[0]) $($case[1])"
    $sym.Run($case[0], $case[1], $null) | ForEach-Object { Write-Host "    $($_.StepNumber) $($_.Status) | $($_.Title) | $($_.Finding) | $($_.Advice) | $($_.Fix) $($_.FixLocation)" }
}
Show 'disconnect' ($cred.DisconnectHost($h))

Write-Host '== Queue'
$q = Get-CimInstance Win32_Printer -Filter "Name='NK Smoke'"; Invoke-CimMethod $q -MethodName Pause | Out-Null
'x' | Out-Printer 'NK Smoke'; Start-Sleep 2
Write-Host "  $(($sym.Run('NotPrinting', 'NK Smoke', $null))[-1].Fix)"
$jobs = $spooler.ListLocalPrintJobs(); Write-Host "  jobs: $($jobs.Count)"
Show 'clear' ($spooler.ClearPrinterJobs('NK Smoke')); Start-Sleep 1; Check 'queue empty' ($spooler.ListLocalPrintJobs().Count -eq 0)
Show 'resume' ($spooler.ResumePrinter('NK Smoke'))
Check 'resumed' ((Get-Printer 'NK Smoke').PrinterStatus -ne 'Paused')
$q = Get-CimInstance Win32_Printer -Filter "Name='NK Smoke'"; $q.WorkOffline = $true; Set-CimInstance $q
Write-Host "  $(($sym.Run('NotPrinting', 'NK Smoke', $null))[-1].Fix)"
Show 'online' ($spooler.SetPrinterOnline('NK Smoke'))
Check 'online' (-not (Get-CimInstance Win32_Printer -Filter "Name='NK Smoke'").WorkOffline)

Write-Host '== Moved host'
$rel = New-Object "$S.HostRelocationService" $probe, $ident, $cred, $me
$ip = $data.IpAddresses[0]
Show 'tcp printer' ($prov.AddTcpIpPrinter('NK TCP', '10.255.0.1', 445, 'Generic / Text Only'))
Show 'local port printer' ($prov.AddLocalPortSharePrinter('NK LOCAL', "\\$ip\NKSMOKE", 'Generic / Text Only'))
$rel.ListNetworkPrinters() | ForEach-Object { $i = if ($_.Address -eq '10.255.0.1') { [pscustomobject]@{ Status = 'skip'; Message = '' } } else { $rel.Check($_) }; Write-Host "  $($_.PrinterName) $($_.Kind) $($_.Address):$($_.TcpPort) $($i.Status) $($i.Message)" }
foreach ($p in @($rel.ListNetworkPrinters() | Where-Object { $_.Kind -ne 'Smb' })) {
    Show "dead address $($p.PrinterName)" ($rel.Repoint($p, '10.255.0.2'))
    Show "repoint $($p.PrinterName)" ($rel.Repoint($p, $(if ($p.Kind -eq 'TcpIp') { $ip } else { $h })))
}
Get-Printer | ForEach-Object { Write-Host "  $($_.Name) | $($_.PortName)" }
$smb = $rel.ListNetworkPrinters() | Where-Object { $_.Kind -eq 'Smb' } | Select-Object -First 1
if ($smb) { Show 'repoint smb' ($rel.Repoint($smb, $(if ($smb.Address -eq $ip) { $h } else { $ip }))); Get-Printer | ForEach-Object { Write-Host "  $($_.Name) | $($_.PortName)" } }

Write-Host '== Another user at the desktop'
$std = 'nhanvien'; $spw = 'Ban-Phim-31y!'
net user $std $spw /add | Out-Null
$sc = New-Object pscredential "$realName\$std", (ConvertTo-SecureString $spw -AsPlainText -Force)
$proc = Start-Process cmd '/c ping -n 200 127.0.0.1' -Credential $sc -WorkingDirectory C:\ -PassThru -LoadUserProfile
Start-Sleep 3
$other = New-Object "$S.DesktopUserService" $proc.Id, "$realName\$std"
Write-Host "  other: $($other.OtherUserName)"
Show 'cred' ($other.SaveCredential($cred, $h, "$realName\mayin", $pw))
Show 'hand over' ($other.HandOverConnection("\\$h\NKSMOKE"))
$list = $other.ListOtherUserConnections(); Write-Host "  connections: $($list -join ', ')"; Check 'handed over' ($list -contains "\\$h\NKSMOKE")
Show 'remove' ($other.RemoveConnection("\\$h\NKSMOKE"))
Check 'removed' (-not ($other.ListOtherUserConnections() -contains "\\$h\NKSMOKE"))
Stop-Process -Id $proc.Id -Force
exit 0
