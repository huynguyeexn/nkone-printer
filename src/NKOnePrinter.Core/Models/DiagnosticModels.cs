using System;
using System.Collections.Generic;

namespace NKOnePrinter.Core.Models
{
    public enum CheckStatus
    {
        Pending,
        Running,
        Ok,
        Warning,
        Error,
        Skipped
    }

    public enum FixPresetId
    {
        None,
        Fix0x0000070d,
        Fix0x0000011b,
        Fix0x00000709EnableNamedPipe,
        Fix0x00000709RestoreDefault,
        Fix0x00000bcb,
        FixAllowInsecureGuestAuth,
        FixSmbSigningWin11,
        AllowSpoolerClients,
        ListenRpcNamedPipes,
        Fix0x0000011bRestoreDefault,
        Fix0x00000bcbRestoreDefault,
        GuestAuthRestoreDefault,
        SmbSigningRestoreDefault,
        ListenRpcRestoreDefault
    }

    public class TraceStepResult
    {
        public int StepNumber { get; set; }
        public string LayerName { get; set; }
        public string Title { get; set; }
        public CheckStatus Status { get; set; }
        public string Summary { get; set; }
        public string Details { get; set; }
        public int? Win32ErrorCode { get; set; }
        public FixPresetId RecommendedFix { get; set; }
        public string RecommendationText { get; set; }
        public long ElapsedMs { get; set; }
        /// <summary>Path of a share that works and is not added on this PC yet. Null when there is nothing to add.</summary>
        public string PrinterToAdd { get; set; }
        public bool CanFix { get { return RecommendedFix != FixPresetId.None; } }
        public string FixText { get { return FixPresetCatalog.Get(RecommendedFix).ButtonText; } }

        public string ErrorCodeHex
        {
            get
            {
                if (!Win32ErrorCode.HasValue || Win32ErrorCode.Value == 0)
                    return string.Empty;
                return string.Format("0x{0:X8}", Win32ErrorCode.Value);
            }
        }
    }

    public class RegistryCheckItem
    {
        public string Id { get; set; }
        public string Category { get; set; }
        public string KeyPath { get; set; }
        public string ValueName { get; set; }
        public string ExpectedValue { get; set; }
        public string ActualValue { get; set; }
        public CheckStatus Status { get; set; }
        public string Description { get; set; }
        public FixPresetId RelatedPreset { get; set; }

        /// <summary>True for a setting that Windows leaves off, to be changed only when a specific error shows up.</summary>
        public bool IsOptional { get; set; }
        /// <summary>For an optional setting: this PC no longer uses the Windows default.</summary>
        public bool IsTurnedOn { get; set; }

        /// <summary>What the button on this row applies, or None when the row needs no button.</summary>
        public FixPresetId OfferedPreset
        {
            get
            {
                if (!IsOptional) return Status == CheckStatus.Ok ? FixPresetId.None : RelatedPreset;
                return IsTurnedOn ? FixPresetCatalog.UndoOf(RelatedPreset) : RelatedPreset;
            }
        }

        public bool CanFix { get { return OfferedPreset != FixPresetId.None; } }
        public bool IsRisky { get { return FixPresetCatalog.Get(OfferedPreset).WeakensSecurity; } }
        public string FixText { get { return FixPresetCatalog.Get(OfferedPreset).ButtonText; } }

        /// <summary>An optional setting at its Windows default is not a problem, whatever the audit says about it.</summary>
        public CheckStatus DisplayStatus { get { return !IsOptional ? Status : IsTurnedOn ? CheckStatus.Warning : CheckStatus.Skipped; } }

        public string StateText
        {
            get
            {
                if (IsOptional) return IsTurnedOn ? "● Đang bật" : "– Mặc định";
                return Status == CheckStatus.Ok ? "✓ Đạt" : Status == CheckStatus.Error ? "✕ Lỗi" : "⚠ Nên sửa";
            }
        }
    }

    public class BackupRecord
    {
        public string Id { get; set; }
        public DateTime Timestamp { get; set; }
        public string Reason { get; set; }
        public string FilePath { get; set; }
        /// <summary>Null for a backup made by version 1.5.0 or older.</summary>
        public string MachineName { get; set; }

        public bool IsFromUnknownMachine { get { return string.IsNullOrEmpty(MachineName); } }
        public bool IsFromOtherMachine { get { return !IsFromUnknownMachine && !MachineName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase); } }
        public string OriginText { get { return IsFromUnknownMachine ? "Bản cũ, không ghi tên máy. Chỉ dùng nếu chắc chắn được tạo trên máy này." : "Máy " + MachineName; } }
    }

    public class CredentialInfo
    {
        public string TargetName { get; set; }
        public string UserName { get; set; }
        public string CredentialType { get; set; }
        public string Persistence { get; set; }
        public DateTime LastWritten { get; set; }
    }

    public class PrinterInfoModel
    {
        public string Name { get; set; }
        public string ShareName { get; set; }
        public string ServerName { get; set; }
        public string PortName { get; set; }
        public string DriverName { get; set; }
        public string PrintProcessor { get; set; }
        public uint StatusCode { get; set; }
        public string StatusText { get; set; }
        public uint JobCount { get; set; }
        public bool IsShared { get; set; }
        public bool IsNetwork { get; set; }
        public bool IsWorkOffline { get; set; }
        /// <summary>"Enable advanced printing features" in Printer properties.</summary>
        public bool UsesAdvancedPrinting { get; set; }
    }

    public class DriverInfoModel
    {
        public string Name { get; set; }
        public string Environment { get; set; }
        public uint Version { get; set; }
        public string DriverPath { get; set; }
        public string DataFile { get; set; }
        public string ConfigFile { get; set; }
    }

    public class PrintJobInfoModel
    {
        public uint JobId { get; set; }
        public string PrinterName { get; set; }
        public string DocumentName { get; set; }
        public string UserName { get; set; }
        public uint StatusCode { get; set; }
        public string StatusText { get; set; }
        public uint TotalPages { get; set; }
        public uint PagesPrinted { get; set; }
        public uint SizeBytes { get; set; }
        /// <summary>The job will not move until it is removed.</summary>
        public bool IsSuspectedStuck { get; set; }
        /// <summary>The printer is off, out of paper or needs somebody. The job prints by itself after that, so it must not be deleted.</summary>
        public bool IsWaitingForPrinter { get; set; }
        public string StateText { get { return IsWaitingForPrinter ? "⚠ Chờ máy in" : IsSuspectedStuck ? "✕ Bị kẹt" : "● Đang chờ"; } }
        public CheckStatus State { get { return IsWaitingForPrinter ? CheckStatus.Warning : IsSuspectedStuck ? CheckStatus.Error : CheckStatus.Skipped; } }
    }

    public class InfDriverModelEntry
    {
        public string ModelName { get; set; }
        public string Architecture { get; set; }
        public string Manufacturer { get; set; }
    }

    public class InfParseResult
    {
        public string InfPath { get; set; }
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public List<InfDriverModelEntry> Models { get; set; } = new List<InfDriverModelEntry>();
    }

    public class DriverCatalogEntry
    {
        public string DisplayName { get; set; }
        public string InfPath { get; set; }
        public string SourceRoot { get; set; }
    }

    public class OperationResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string Details { get; set; }
        public int Win32ErrorCode { get; set; }

        public static OperationResult Ok(string message, string details = null)
        {
            return new OperationResult { Success = true, Message = message, Details = details };
        }

        public static OperationResult Fail(string message, int win32ErrorCode = 0, string details = null)
        {
            return new OperationResult
            {
                Success = false,
                Message = message,
                Win32ErrorCode = win32ErrorCode,
                Details = details
            };
        }
    }

    public class ServiceStatusModel
    {
        public string ServiceName { get; set; }
        public string DisplayName { get; set; }
        public string Status { get; set; }
        public string StartType { get; set; }
        public CheckStatus Health { get; set; }
        public int ProcessId { get; set; }
        public double WorkingSetMb { get; set; }
    }

    public class EventLogEntryModel
    {
        public DateTime TimeCreated { get; set; }
        public int EventId { get; set; }
        public string Level { get; set; }
        public string Message { get; set; }
    }

    public class SystemHealthReport
    {
        public bool LocalSplExists { get; set; }
        public bool WinPrintExists { get; set; }
        /// <summary>Null when Windows Firewall could not be read, or the PC is on no network.</summary>
        public bool? FirewallSmb445Open { get; set; }
        public bool? FirewallRpc135Open { get; set; }
        public List<ServiceStatusModel> Services { get; set; } = new List<ServiceStatusModel>();
        public List<EventLogEntryModel> PrintEvents { get; set; } = new List<EventLogEntryModel>();
    }

    public class CaptDiagnosticResult
    {
        public bool IsCaptDetected { get; set; }
        public List<string> RunningCaptProcesses { get; set; } = new List<string>();
        public List<string> InstalledCaptPrinters { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public string Advice { get; set; }
    }

    public class HostSnapshot
    {
        public string MachineName { get; set; }
        public string OsVersion { get; set; }
        public int OsBuild { get; set; }
        public string MachineSid { get; set; }
        public bool Is64BitOs { get; set; }
        public DateTime CapturedAt { get; set; }
        public string SpoolerStatus { get; set; }
        public string RpcAuthnLevelPrivacyEnabled { get; set; }
        public string RpcUseNamedPipeProtocol { get; set; }
        public string RestrictDriverInstallToAdmins { get; set; }
        public bool FirewallSmb445Open { get; set; }
        public bool FirewallRpc135Open { get; set; }
        public List<PrinterInfoModel> SharedPrinters { get; set; } = new List<PrinterInfoModel>();
        public List<DriverInfoModel> InstalledDrivers { get; set; } = new List<DriverInfoModel>();
        public List<string> ActiveSmbSessions { get; set; } = new List<string>();
    }

    public class P2PComparisonItem
    {
        public string Category { get; set; }
        public string ClientValue { get; set; }
        public string HostValue { get; set; }
        public CheckStatus Status { get; set; }
        public string Analysis { get; set; }
    }

    public class LanDiscoveredDevice
    {
        public string IpAddress { get; set; }
        public string HostName { get; set; }
        public string DeviceType { get; set; }
        public string OpenPorts { get; set; }
        public string SharedPrintersSummary { get; set; }
        /// <summary>Printers of the computer that other computers cannot use.</summary>
        public string NotSharedPrintersSummary { get; set; }
        public string SuggestedTargetPath { get; set; }
        /// <summary>What a printer with an address of its own calls itself, otherwise null.</summary>
        public string PrinterModel { get; set; }
        /// <summary>The computer the app runs on.</summary>
        public bool IsThisComputer { get; set; }

        public string DisplayName
        {
            get { return IsThisComputer ? HostName + " (máy hiện tại)" : PrinterModel ?? HostName; }
        }

        public string DisplayNotShared
        {
            get { return string.IsNullOrEmpty(NotSharedPrintersSummary) ? null : "Chưa share: " + NotSharedPrintersSummary; }
        }

        public string DisplayDetail
        {
            // The name on the network gave its place to the model.
            get { return PrinterModel == null || HostName == IpAddress ? SharedPrintersSummary : HostName + " · " + SharedPrintersSummary; }
        }
    }

    public class PrinterProfileEntry
    {
        public bool IsSelected { get; set; }
        public string Department { get; set; }
        public string DisplayName { get; set; }
        public string ConnectionType { get; set; } // SMB, LocalPort, TcpIp
        public string TargetPath { get; set; }     // \\Host\Share or IP
        public int TcpPort { get; set; }
        public string DriverName { get; set; }
        public string InfRelativePath { get; set; }
    }

    public class NetbiosAdapterState
    {
        public string SettingId { get; set; }
        public string Description { get; set; }
        public uint Option { get; set; }
    }

    /// <summary>Windows account lockout policy. A threshold of 0 means accounts are never locked.</summary>
    public class LockoutPolicy
    {
        public uint Threshold { get; set; }
        public uint DurationSeconds { get; set; }
        public uint WindowSeconds { get; set; }
    }

    public class WindowsToolItem
    {
        public WindowsToolItem(string name, string fileName, string arguments, string requiredFile, string description, bool unavailableOnHome = false)
        {
            Name = name;
            FileName = fileName;
            Arguments = arguments;
            RequiredFile = requiredFile;
            Description = description;
            UnavailableOnHome = unavailableOnHome;
        }

        public string Name { get; private set; }
        public string FileName { get; private set; }
        public string Arguments { get; private set; }
        public string RequiredFile { get; private set; }
        public string Description { get; private set; }
        public bool UnavailableOnHome { get; private set; }
    }

    public class WsdPrinterItem
    {
        public string PrinterName { get; set; }
        public string CurrentPort { get; set; }
        public string DriverName { get; set; }
        public string ResolvedIp { get; set; }
        public string StatusText { get; set; }
    }
}
