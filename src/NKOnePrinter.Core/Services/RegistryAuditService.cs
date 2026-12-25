using System;
using System.Collections.Generic;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class RegistryAuditService
    {
        public const string KeyLocalPort = @"SYSTEM\CurrentControlSet\Control\Print\Monitors\Local Port";
        public const string KeyEnvX64 = @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64";
        public const string KeyEnvX64Drivers = @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers";
        public const string KeyEnvX64DriversV3 = @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers\Version-3";
        public const string KeyEnvX64WinPrint = @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Print Processors\winprint";
        public const string KeyControlPrint = @"SYSTEM\CurrentControlSet\Control\Print";
        public const string KeyPolicyPrinters = @"SOFTWARE\Policies\Microsoft\Windows NT\Printers";
        public const string KeyPolicyRpc = @"SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC";
        public const string KeyPolicyPointAndPrint = @"SOFTWARE\Policies\Microsoft\Windows NT\Printers\PointAndPrint";
        public const string KeyLanmanParams = @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters";

        /// <summary>Every value that <see cref="ApplyPreset"/> can write. Backups record which of them did not exist.</summary>
        public static readonly IReadOnlyList<KeyValuePair<string, string>> ManagedValues = new[]
        {
            new KeyValuePair<string, string>(KeyLocalPort, "Driver"),
            new KeyValuePair<string, string>(KeyEnvX64, "Directory"),
            new KeyValuePair<string, string>(KeyEnvX64Drivers, "Directory"),
            new KeyValuePair<string, string>(KeyEnvX64DriversV3, "Directory"),
            new KeyValuePair<string, string>(KeyEnvX64WinPrint, "Driver"),
            new KeyValuePair<string, string>(KeyControlPrint, "RpcAuthnLevelPrivacyEnabled"),
            new KeyValuePair<string, string>(KeyPolicyRpc, "RpcUseNamedPipeProtocol"),
            new KeyValuePair<string, string>(KeyPolicyRpc, "RpcAuthentication"),
            new KeyValuePair<string, string>(KeyPolicyRpc, "RpcProtocols"),
            new KeyValuePair<string, string>(KeyPolicyPrinters, "RegisterSpoolerRemoteRpcEndPoint"),
            new KeyValuePair<string, string>(KeyPolicyPointAndPrint, "RestrictDriverInstallationToAdministrators"),
            new KeyValuePair<string, string>(KeyLanmanParams, "AllowInsecureGuestAuth"),
            new KeyValuePair<string, string>(KeyLanmanParams, "RequireSecuritySignature")
        };

        private readonly IRegistryProvider _registry;
        private readonly RegistryBackupService _backupService;

        public RegistryAuditService(IRegistryProvider registry, RegistryBackupService backupService = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _backupService = backupService;
        }

        public List<RegistryCheckItem> AuditAll()
        {
            var items = new List<RegistryCheckItem>();

            // 1. Local Port monitor (0x0000070d / missing Local Port in wizard)
            string localPortDriver = ConvertToString(_registry.GetValue(KeyLocalPort, "Driver"));
            items.Add(new RegistryCheckItem
            {
                Id = "LOCAL_PORT",
                Category = "0x0000070d / Local Port",
                KeyPath = @"HKLM\" + KeyLocalPort,
                ValueName = "Driver",
                ExpectedValue = "localspl.dll",
                ActualValue = localPortDriver ?? "(Thiếu khóa)",
                Status = string.Equals(localPortDriver, "localspl.dll", StringComparison.OrdinalIgnoreCase)
                    ? CheckStatus.Ok : CheckStatus.Error,
                Description = "Bắt buộc để hiển thị Local Port khi thêm máy in thủ công và kết nối máy in share.",
                RelatedPreset = FixPresetId.Fix0x0000070d
            });

            // 2. Environments\Windows x64
            string envDir = ConvertToString(_registry.GetValue(KeyEnvX64, "Directory"));
            items.Add(new RegistryCheckItem
            {
                Id = "ENV_X64",
                Category = "0x0000070d / Environment x64",
                KeyPath = @"HKLM\" + KeyEnvX64,
                ValueName = "Directory",
                ExpectedValue = "x64",
                ActualValue = envDir ?? "(Thiếu khóa)",
                Status = string.Equals(envDir, "x64", StringComparison.OrdinalIgnoreCase)
                    ? CheckStatus.Ok : CheckStatus.Error,
                Description = "Định nghĩa môi trường in 64-bit. Mất khóa này gây lỗi 0x0000070d (The specified environment is invalid / 指定的环境无效).",
                RelatedPreset = FixPresetId.Fix0x0000070d
            });

            // 3. Environments\Windows x64\Drivers
            // Windows stores Directory = 3 on the Version-3 subkey; the parent Drivers key has no such value.
            string drvDir = ConvertToString(_registry.GetValue(KeyEnvX64DriversV3, "Directory"));
            bool v3Exists = _registry.KeyExists(KeyEnvX64DriversV3);
            items.Add(new RegistryCheckItem
            {
                Id = "ENV_X64_DRIVERS",
                Category = "0x0000070d / Drivers v3",
                KeyPath = @"HKLM\" + KeyEnvX64DriversV3,
                ValueName = "Directory",
                ExpectedValue = "3",
                ActualValue = !v3Exists ? "(Thiếu khóa Version-3)" : (drvDir ?? "(Có khóa, thiếu Directory)"),
                Status = v3Exists && drvDir == "3" ? CheckStatus.Ok
                    : (v3Exists && drvDir == null ? CheckStatus.Warning : CheckStatus.Error),
                Description = "Thư mục lưu driver v3 (như Canon LBP2900 CAPT). Thiếu sẽ báo lỗi 0x8007070d khi chạy Get-PrinterDriver.",
                RelatedPreset = FixPresetId.Fix0x0000070d
            });

            // 4. Print Processors\winprint
            string winprintDrv = ConvertToString(_registry.GetValue(KeyEnvX64WinPrint, "Driver"));
            items.Add(new RegistryCheckItem
            {
                Id = "ENV_X64_WINPRINT",
                Category = "0x0000070d / Print Processor",
                KeyPath = @"HKLM\" + KeyEnvX64WinPrint,
                ValueName = "Driver",
                ExpectedValue = "winprint.dll",
                ActualValue = winprintDrv ?? "(Thiếu khóa)",
                Status = string.Equals(winprintDrv, "winprint.dll", StringComparison.OrdinalIgnoreCase)
                    ? CheckStatus.Ok : CheckStatus.Error,
                Description = "Print Processor mặc định winprint cho máy in Windows 64-bit.",
                RelatedPreset = FixPresetId.Fix0x0000070d
            });

            // 5. RpcAuthnLevelPrivacyEnabled (0x0000011b)
            object rpcPrivacy = _registry.GetValue(KeyControlPrint, "RpcAuthnLevelPrivacyEnabled");
            bool rpcPrivacyDisabled = rpcPrivacy != null && Convert.ToInt32(rpcPrivacy) == 0;
            items.Add(new RegistryCheckItem
            {
                Id = "RPC_PRIVACY_011B",
                Category = "0x0000011b / PrintNightmare",
                KeyPath = @"HKLM\" + KeyControlPrint,
                ValueName = "RpcAuthnLevelPrivacyEnabled",
                ExpectedValue = "0 (Khuyên dùng trên Host share LAN)",
                ActualValue = rpcPrivacy == null ? "(Chưa đặt - mặc định 1)" : rpcPrivacy.ToString(),
                Status = rpcPrivacyDisabled ? CheckStatus.Ok : CheckStatus.Warning,
                Description = "Chỉ bật trên máy Host, khi máy trạm báo 0x0000011b và không cập nhật Windows được. Giảm bảo vệ RPC của dịch vụ in.",
                RelatedPreset = FixPresetId.Fix0x0000011b,
                IsOptional = true,
                IsTurnedOn = rpcPrivacyDisabled
            });

            // 6. RPC Policy (Win11 22H2+ 0x00000709)
            object rpcPipe = _registry.GetValue(KeyPolicyRpc, "RpcUseNamedPipeProtocol");
            object rpcAuth = _registry.GetValue(KeyPolicyRpc, "RpcAuthentication");
            items.Add(new RegistryCheckItem
            {
                Id = "RPC_NAMED_PIPE_0709",
                Category = "0x00000709 / Win11 RPC Policy",
                KeyPath = @"HKLM\" + KeyPolicyRpc,
                ValueName = "RpcUseNamedPipeProtocol / RpcAuthentication",
                ExpectedValue = "Mặc định hoặc NamedPipe=1 (tùy Host)",
                ActualValue = string.Format("NamedPipe={0}, Auth={1}",
                    rpcPipe == null ? "Default" : rpcPipe.ToString(),
                    rpcAuth == null ? "Default" : rpcAuth.ToString()),
                Status = CheckStatus.Ok,
                Description = "Chỉ bật khi Windows 11 22H2 trở lên báo 0x00000709 lúc thêm máy in. Máy in share sẽ kết nối qua Named Pipes như Windows cũ.",
                RelatedPreset = FixPresetId.Fix0x00000709EnableNamedPipe,
                IsOptional = true,
                IsTurnedOn = rpcPipe != null && Convert.ToInt32(rpcPipe) == 1
            });

            object rpcListen = _registry.GetValue(KeyPolicyRpc, "RpcProtocols");
            items.Add(new RegistryCheckItem
            {
                Id = "RPC_LISTENER",
                Category = "0x00000709 / Nhận qua Named Pipes",
                KeyPath = @"HKLM\" + KeyPolicyRpc,
                ValueName = "RpcProtocols",
                ExpectedValue = "Mặc định hoặc 7 (Host Win11 22H2+)",
                ActualValue = rpcListen == null ? "(Chưa đặt)" : rpcListen.ToString(),
                Status = CheckStatus.Ok,
                Description = "Chỉ bật trên máy Host Windows 11 22H2 trở lên, khi máy trạm cũ báo 0x00000709. Host nhận lệnh in qua cả TCP và Named Pipes.",
                RelatedPreset = FixPresetId.ListenRpcNamedPipes,
                IsOptional = true,
                IsTurnedOn = rpcListen != null && Convert.ToInt32(rpcListen) == 7
            });

            // 7. Point and Print (0x00000bcb)
            object restrictDrv = _registry.GetValue(KeyPolicyPointAndPrint, "RestrictDriverInstallationToAdministrators");
            bool allowNonAdminDrv = restrictDrv != null && Convert.ToInt32(restrictDrv) == 0;
            items.Add(new RegistryCheckItem
            {
                Id = "POINT_AND_PRINT_0BCB",
                Category = "0x00000bcb / Point & Print",
                KeyPath = @"HKLM\" + KeyPolicyPointAndPrint,
                ValueName = "RestrictDriverInstallationToAdministrators",
                ExpectedValue = "0 (Cho phép kéo driver từ Host)",
                ActualValue = restrictDrv == null ? "(Chưa đặt - mặc định 1)" : restrictDrv.ToString(),
                Status = allowNonAdminDrv ? CheckStatus.Ok : CheckStatus.Warning,
                Description = "Chỉ bật khi người dùng thường thêm máy in và báo 0x00000bcb. Ai cũng cài được driver từ Host.",
                RelatedPreset = FixPresetId.Fix0x00000bcb,
                IsOptional = true,
                IsTurnedOn = allowNonAdminDrv
            });

            // 8. AllowInsecureGuestAuth (Access Denied on Guest SMB shares)
            object guestAuth = _registry.GetValue(KeyLanmanParams, "AllowInsecureGuestAuth");
            bool guestEnabled = guestAuth != null && Convert.ToInt32(guestAuth) == 1;
            items.Add(new RegistryCheckItem
            {
                Id = "SMB_GUEST_AUTH",
                Category = "Access Denied / SMB Guest",
                KeyPath = @"HKLM\" + KeyLanmanParams,
                ValueName = "AllowInsecureGuestAuth",
                ExpectedValue = "1 (Nếu Host share không mật khẩu)",
                ActualValue = guestAuth == null ? "(Chưa đặt - mặc định 0)" : guestAuth.ToString(),
                Status = guestEnabled ? CheckStatus.Ok : CheckStatus.Warning,
                Description = "Chỉ bật khi Host không đặt mật khẩu và không đổi được. An toàn hơn là dùng tài khoản share.",
                RelatedPreset = FixPresetId.FixAllowInsecureGuestAuth,
                IsOptional = true,
                IsTurnedOn = guestEnabled
            });

            // 9. SMB Signing (Windows 11 24H2 RequireSecuritySignature)
            object smbSign = _registry.GetValue(KeyLanmanParams, "RequireSecuritySignature");
            bool smbSignDisabled = smbSign != null && Convert.ToInt32(smbSign) == 0;
            items.Add(new RegistryCheckItem
            {
                Id = "SMB_SIGNING_24H2",
                Category = "Win11 24H2 / SMB Signing",
                KeyPath = @"HKLM\" + KeyLanmanParams,
                ValueName = "RequireSecuritySignature",
                ExpectedValue = "0 (Tương thích Host Share Win7/10 cũ)",
                ActualValue = smbSign == null ? "(Chưa đặt - Win11 24H2 mặc định 1)" : smbSign.ToString(),
                Status = smbSignDisabled ? CheckStatus.Ok : CheckStatus.Warning,
                Description = "Chỉ bật khi Windows 11 24H2 không vào được máy Host đời cũ. Kết nối share kém an toàn hơn.",
                RelatedPreset = FixPresetId.FixSmbSigningWin11,
                IsOptional = true,
                IsTurnedOn = smbSignDisabled
            });

            return items;
        }

        public OperationResult ApplyPreset(FixPresetId preset, bool createBackup = true)
        {
            if (preset == FixPresetId.None)
                return OperationResult.Fail("Không có Preset sửa lỗi nào được chọn.");

            try
            {
                string backupNote = string.Empty;
                if (createBackup && _backupService != null)
                {
                    var rec = _backupService.CreateBackup("Before " + preset);
                    backupNote = " (Đã backup: " + System.IO.Path.GetFileName(rec.FilePath) + ")";
                }

                switch (preset)
                {
                    case FixPresetId.Fix0x0000070d:
                        _registry.EnsureKey(KeyLocalPort);
                        _registry.SetStringValue(KeyLocalPort, "Driver", "localspl.dll");

                        _registry.EnsureKey(KeyEnvX64DriversV3);
                        _registry.EnsureKey(KeyEnvX64WinPrint);
                        _registry.SetStringValue(KeyEnvX64, "Directory", "x64");
                        _registry.SetStringValue(KeyEnvX64Drivers, "Directory", "3");
                        _registry.SetStringValue(KeyEnvX64DriversV3, "Directory", "3");
                        _registry.SetStringValue(KeyEnvX64WinPrint, "Driver", "winprint.dll");
                        return OperationResult.Ok("Đã khôi phục đầy đủ Local Port & Environments\\Windows x64 (Fix 0x0000070d)." + backupNote);

                    case FixPresetId.Fix0x0000011b:
                        _registry.EnsureKey(KeyControlPrint);
                        _registry.SetDwordValue(KeyControlPrint, "RpcAuthnLevelPrivacyEnabled", 0);
                        return OperationResult.Ok("Đã đặt RpcAuthnLevelPrivacyEnabled = 0 (Fix 0x0000011b)." + backupNote);

                    case FixPresetId.Fix0x00000709EnableNamedPipe:
                        _registry.EnsureKey(KeyPolicyRpc);
                        _registry.SetDwordValue(KeyPolicyRpc, "RpcUseNamedPipeProtocol", 1);
                        _registry.SetDwordValue(KeyPolicyRpc, "RpcAuthentication", 0);
                        return OperationResult.Ok("Đã bật RPC over Named Pipes (RpcUseNamedPipeProtocol = 1, RpcAuthentication = 0)." + backupNote);

                    case FixPresetId.Fix0x00000709RestoreDefault:
                        _registry.DeleteValueIfExists(KeyPolicyRpc, "RpcUseNamedPipeProtocol");
                        _registry.DeleteValueIfExists(KeyPolicyRpc, "RpcAuthentication");
                        return OperationResult.Ok("Đã hoàn tác chính sách RPC (NamedPipe/Auth) về mặc định Windows." + backupNote);

                    case FixPresetId.Fix0x00000bcb:
                        _registry.EnsureKey(KeyPolicyPointAndPrint);
                        _registry.SetDwordValue(KeyPolicyPointAndPrint, "RestrictDriverInstallationToAdministrators", 0);
                        return OperationResult.Ok("Đã đặt RestrictDriverInstallationToAdministrators = 0 (Fix 0x00000bcb)." + backupNote);

                    case FixPresetId.FixAllowInsecureGuestAuth:
                        _registry.EnsureKey(KeyLanmanParams);
                        _registry.SetDwordValue(KeyLanmanParams, "AllowInsecureGuestAuth", 1);
                        return OperationResult.Ok("Đã bật AllowInsecureGuestAuth = 1 cho SMB Guest Share." + backupNote);

                    case FixPresetId.FixSmbSigningWin11:
                        _registry.EnsureKey(KeyLanmanParams);
                        _registry.SetDwordValue(KeyLanmanParams, "RequireSecuritySignature", 0);
                        return OperationResult.Ok("Đã tắt bắt buộc SMB Signing (RequireSecuritySignature = 0) cho Win11 24H2." + backupNote);

                    case FixPresetId.AllowSpoolerClients:
                        _registry.DeleteValueIfExists(KeyPolicyPrinters, "RegisterSpoolerRemoteRpcEndPoint");
                        return OperationResult.Ok("Đã cho Print Spooler nhận kết nối từ máy khác." + backupNote);

                    case FixPresetId.ListenRpcNamedPipes:
                        _registry.EnsureKey(KeyPolicyRpc);
                        _registry.SetDwordValue(KeyPolicyRpc, "RpcProtocols", 7);
                        return OperationResult.Ok("Đã cho Print Spooler nhận lệnh in qua cả TCP và Named Pipes (RpcProtocols = 7)." + backupNote);

                    case FixPresetId.Fix0x0000011bRestoreDefault:
                        return RestoreDefault(KeyControlPrint, "RpcAuthnLevelPrivacyEnabled", backupNote);
                    case FixPresetId.Fix0x00000bcbRestoreDefault:
                        return RestoreDefault(KeyPolicyPointAndPrint, "RestrictDriverInstallationToAdministrators", backupNote);
                    case FixPresetId.GuestAuthRestoreDefault:
                        return RestoreDefault(KeyLanmanParams, "AllowInsecureGuestAuth", backupNote);
                    case FixPresetId.SmbSigningRestoreDefault:
                        return RestoreDefault(KeyLanmanParams, "RequireSecuritySignature", backupNote);
                    case FixPresetId.ListenRpcRestoreDefault:
                        return RestoreDefault(KeyPolicyRpc, "RpcProtocols", backupNote);

                    default:
                        return OperationResult.Fail("Preset không được hỗ trợ: " + preset);
                }
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi ghi Registry: " + ex.Message);
            }
        }

        /// <summary>Windows uses its own default as soon as the value is gone, whatever that is in this version.</summary>
        private OperationResult RestoreDefault(string key, string name, string backupNote)
        {
            _registry.DeleteValueIfExists(key, name);
            return _registry.GetValue(key, name) == null
                ? OperationResult.Ok("Đã đưa " + name + " về mặc định của Windows." + backupNote)
                : OperationResult.Fail("Windows chưa xóa được " + name + ". Có thể máy đang bị Group Policy của công ty quản lý.");
        }

        private static string ConvertToString(object value)
        {
            return value == null ? null : value.ToString();
        }
    }
}
