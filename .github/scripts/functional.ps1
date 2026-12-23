$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -Path (Resolve-Path src/NKOnePrinter.App/bin/Release/net48/NKOnePrinter.Core.dll)
$S = 'NKOnePrinter.Core.Services'
$script:bad = 0
function Show($name, $r) { Write-Host "## $name => $($r.Success) | $($r.Message) | $($r.Details)" }
function Check($name, $ok) { if (-not $ok) { $script:bad++ }; Write-Host "$(if ($ok) {'PASS'} else {'FAIL'}) $name" }
$tmp = (New-Item -ItemType Directory -Force "$env:TEMP\nk").FullName
$pw = 'Kho-Giay-27x!'
Show 'create' ((New-Object "$S.ShareAccountService").CreateShareUser('mayin', $pw))
$lock = New-Object "$S.AccountLockoutService" $tmp
function Pol { $p = $lock.GetPolicy(); "$($p.Threshold)/$($p.DurationSeconds)/$($p.WindowSeconds)" }
# NetUseAdd error through LogonUser, which has no client-side credential cache. 1326 = bad password, 1909 = locked out.
Add-Type 'using System; using System.Runtime.InteropServices; public static class L { [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool LogonUserW(string u,string d,string p,int t,int pr,out IntPtr h); public static int Try(string u,string p){ IntPtr h; return LogonUserW(u,".",p,3,0,out h) ? 0 : Marshal.GetLastWin32Error(); } }'
function Wrong($n) { (1..$n | ForEach-Object { [L]::Try('mayin', 'sai-mat-khau') }) -join ',' }
Write-Host "  start: $(Pol)"
Show 'undo with nothing saved' ($lock.UndoLockout())
net accounts /lockoutthreshold:3 /lockoutduration:15 /lockoutwindow:12 | Out-Host
$orig = Pol; Check "reads net accounts values ($orig)" ($orig -eq '3/900/720')
Write-Host "  wrong: $(Wrong 4)"; Check 'locked with right password' ([L]::Try('mayin', $pw) -eq 1909)
Show 'unlock' ($lock.UnlockAccounts()); Check 'logon after unlock' ([L]::Try('mayin', $pw) -eq 0)
Show 'unlock again' ($lock.UnlockAccounts())
Write-Host "  wrong: $(Wrong 4)"; Check 'locked again' ([L]::Try('mayin', $pw) -eq 1909)
Show 'disable' ($lock.DisableLockout()); Write-Host "  now: $(Pol)"
Check 'threshold 0' ($lock.GetPolicy().Threshold -eq 0); Check 'logon right after disable' ([L]::Try('mayin', $pw) -eq 0)
Write-Host "  wrong: $(Wrong 25)"; Check 'not locked after 25 wrong' ([L]::Try('mayin', $pw) -eq 0)
net use '\\127.0.0.1\IPC$' $pw "/user:$env:COMPUTERNAME\mayin" 2>&1 | Out-Host; Check 'SMB logon works' ($LASTEXITCODE -eq 0); net use '\\127.0.0.1\IPC$' /delete /y | Out-Null
Show 'disable again' ($lock.DisableLockout())
Show 'undo' ($lock.UndoLockout()); Check "undo restores ($(Pol))" ((Pol) -eq $orig)
Check 'not locked right after undo' ([L]::Try('mayin', $pw) -eq 0)
[void](Wrong 4); Check 'locks again after undo' ([L]::Try('mayin', $pw) -eq 1909)
Show 'undo twice' ($lock.UndoLockout())
$f = New-Object NKOnePrinter.Core.Models.LockoutPolicy; $f.Threshold = 3; $f.DurationSeconds = [uint32]::MaxValue; $f.WindowSeconds = 720; [NKOnePrinter.Core.Native.LocalAccountNative]::SetLockoutPolicy($f); $orig = Pol; Write-Host "  forever: $orig | $($lock::Describe($lock.GetPolicy()))"
Show 'disable forever' ($lock.DisableLockout()); Show 'undo forever' ($lock.UndoLockout()); Check "forever restored ($(Pol))" ((Pol) -eq $orig)
Get-LocalUser | ForEach-Object { Write-Host "  $($_.Name) enabled=$($_.Enabled)" }
Write-Host "failed checks: $script:bad"; exit $script:bad
