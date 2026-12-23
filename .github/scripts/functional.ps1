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
    cmd /c "net use \\$h\pub x /user:nosuchuser 2>&1" | Where-Object { $_ } | ForEach-Object { Write-Host "  $_" }
    $rc = $LASTEXITCODE
    if ($rc -eq 0) { Write-Host "  read: $(Get-Content "\\$h\pub\a.txt" -ErrorAction SilentlyContinue)"; Get-SmbSession | ForEach-Object { Write-Host "  session user: $($_.ClientUserName)" } }
    cmd /c "net use \\$h\pub /delete /y >nul 2>&1"
    Start-Sleep 1
    Get-WinEvent -FilterHashtable @{LogName='Security';Id=4624,4625;StartTime=$t} -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Logon Type:\s+3' } | ForEach-Object { $x = [xml]$_.ToXml(); $h2 = @{}; $x.Event.EventData.Data | ForEach-Object { $h2[$_.Name] = $_.'#text' }; Write-Host "  evt $($_.Id) user=$($h2.TargetUserName) status=$($h2.Status) sub=$($h2.SubStatus) pkg=$($h2.AuthenticationPackageName)" }
    foreach ($l in 'Microsoft-Windows-SmbClient/Security','Microsoft-Windows-SMBServer/Security') { Get-WinEvent -FilterHashtable @{LogName=$l;StartTime=$t} -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $l $($_.Id): $(($_.Message -split "`n")[0])" } }
    $rc
}
$null = $lan.SetPasswordRequired($true); $r = Try-Guest 'required' '127.0.0.1'; Check 'refused' ($r -ne 0)
Show 'off' ($lan.SetPasswordRequired($false))
$r = Try-Guest 'off' '127.0.0.2'; Check 'admitted' ($r -eq 0)
secedit /export /cfg "$tmp\s.inf" /areas USER_RIGHTS | Out-Null; Get-Content "$tmp\s.inf" | Select-String 'NetworkLogon' | ForEach-Object { Write-Host "  $_" }
reg query HKLM\SYSTEM\CurrentControlSet\Control\Lsa /v everyoneincludesanonymous; reg query HKLM\SYSTEM\CurrentControlSet\Control\Lsa /v forceguest
Restart-Service LanmanServer -Force; Start-Sleep 3
$r = Try-Guest 'off, server restarted' '127.0.0.3'; Check 'admitted after restart' ($r -eq 0)
$null = $lan.SetPasswordRequired($true); $r = Try-Guest 'required again' '127.0.0.4'; Check 'refused again' ($r -ne 0)
exit 0
