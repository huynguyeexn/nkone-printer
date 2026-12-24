$bin = (Resolve-Path src/NKOnePrinter.App/bin/Release/net48).Path; Add-Type -Path "$bin\NKOnePrinter.Core.dll"; $S = 'NKOnePrinter.Core.Services'
New-Item -ItemType Directory -Force C:\nk | Out-Null
$reg = New-Object NKOnePrinter.Core.Native.WindowsRegistryProvider
$audit = New-Object "$S.RegistryAuditService" $reg, (New-Object "$S.RegistryBackupService" 'C:\nk', $reg)
$cf = New-Object "$S.ConnectionFileService" (New-Object "$S.DriverService"), (New-Object "$S.PrinterProvisionService" $audit), (New-Object "$S.CredentialService"), (New-Object "$S.DesktopUserService"), (New-Object "$S.HostIdentityService" (New-Object "$S.AppDataStore" 'C:\nk\data')), (New-Object "$S.NetworkHostProbe")
$cf.ExportFolder('C:\nk', $cf.ListSharedPrinters(), 'guest', "$bin\NKOnePrinterDoctor.exe", $false).Message
Set-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -Enabled True
(New-Object "$S.LanSharingService" 'C:\nk').SetPasswordRequired($false).Message
