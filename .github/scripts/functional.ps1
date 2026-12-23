$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -Path (Resolve-Path src/NKOnePrinter.App/bin/Release/net48/NKOnePrinter.Core.dll)
$S = 'NKOnePrinter.Core.Services'
function Show($name, $r) { Write-Host "## $name => $($r.Success) | $($r.Message) | $($r.Details)" }
function Check($name, $ok) { Write-Host "$(if ($ok) {'PASS'} else {'FAIL'}) $name" }
$tmp = (New-Item -ItemType Directory -Force "$env:TEMP\nk").FullName


$lan = New-Object "$S.LanSharingService" $tmp
New-Item -ItemType Directory C:\pub -Force | Out-Null; 'hi' | Set-Content C:\pub\a.txt; icacls C:\pub /grant '*S-1-1-0:(OI)(CI)R' | Out-Null
New-SmbShare pub C:\pub -ReadAccess Everyone | Out-Null
Set-SmbClientConfiguration -EnableInsecureGuestLogons $true -RequireSecuritySignature $false -Confirm:$false
Set-SmbServerConfiguration -RequireSecuritySignature $false -Confirm:$false
Get-SmbClientConfiguration | Format-List EnableInsecureGuestLogons, RequireSecuritySignature, BlockNTLM | Out-String | Write-Host
Get-SmbServerConfiguration | Format-List RequireSecuritySignature, EncryptData, RejectUnencryptedAccess, RejectGuestAccess* | Out-String | Write-Host
auditpol /set /subcategory:Logon /success:enable /failure:enable | Out-Null
function Try-Guest($label, $h) {
    Write-Host "## $label via $h"
    $t = Get-Date
    cmd /c "net use \\$h\pub x$(Get-Random) /user:stranger$(Get-Random) 2>&1" | Where-Object { $_ } | ForEach-Object { Write-Host "  $_" }
    $rc = $LASTEXITCODE
    if ($rc -eq 0) { Write-Host "  read: $(Get-Content "\\$h\pub\a.txt" -ErrorAction SilentlyContinue)"; Get-SmbSession | ForEach-Object { Write-Host "  session user: $($_.ClientUserName)" } }
    cmd /c "net use \\$h\pub /delete /y >nul 2>&1"
    Start-Sleep 1
    Get-WinEvent -FilterHashtable @{LogName='Security';Id=4624,4625;StartTime=$t} -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Logon Type:\s+3' } | ForEach-Object { $x = [xml]$_.ToXml(); $h2 = @{}; $x.Event.EventData.Data | ForEach-Object { $h2[$_.Name] = $_.'#text' }; Write-Host "  evt $($_.Id) user=$($h2.TargetUserName) status=$($h2.Status) sub=$($h2.SubStatus) pkg=$($h2.AuthenticationPackageName)" }
    foreach ($l in 'Microsoft-Windows-SmbClient/Security','Microsoft-Windows-SMBServer/Security') { Get-WinEvent -FilterHashtable @{LogName=$l;StartTime=$t} -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $l $($_.Id): $(($_.Message -split "`n")[0])" } }
    $rc
}

$ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } | Select-Object -First 1).IPAddress
function Round($label) { foreach ($h in $env:COMPUTERNAME, $ip) { $r = Try-Guest $label $h; Write-Host "RESULT [$label] $($h -replace [regex]::Escape($ip),'LANIP') rc=$r" } }
$null = $lan.SetPasswordRequired($true); Round 'required'
Show 'off' ($lan.SetPasswordRequired($false)); Round 'off'
reg add HKLM\SYSTEM\CurrentControlSet\Control\Lsa /v everyoneincludesanonymous /t REG_DWORD /d 1 /f | Out-Null; Round 'off + everyoneincludesanonymous'
reg add HKLM\SYSTEM\CurrentControlSet\Control\Lsa /v everyoneincludesanonymous /t REG_DWORD /d 0 /f | Out-Null
$null = $lan.SetPasswordRequired($true); Round 'required again'
exit 0
