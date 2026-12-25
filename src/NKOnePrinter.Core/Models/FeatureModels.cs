using System;
using System.Collections.Generic;
using System.Security.Principal;

namespace NKOnePrinter.Core.Models
{
    /// <summary>What a host exports so that a client can connect to its shared printers. Never holds a password.</summary>
    public class HostConnectionFile
    {
        public const string FormatName = "nkprinter";
        public const int CurrentVersion = 1;

        public string Format { get; set; }
        public int Version { get; set; }
        public string HostName { get; set; }
        public List<string> IpAddresses { get; set; } = new List<string>();
        public List<string> MacAddresses { get; set; } = new List<string>();
        public bool Is64BitOs { get; set; }
        public string ShareUser { get; set; }
        public string CreatedAt { get; set; }
        public List<HostConnectionPrinter> Printers { get; set; } = new List<HostConnectionPrinter>();
    }

    public class HostConnectionPrinter
    {
        public bool IsSelected { get; set; }
        public string DisplayName { get; set; }
        public string ShareName { get; set; }
        public string DriverName { get; set; }
        public string InfRelativePath { get; set; }
    }

    /// <summary>An account that this app made for other PCs to print with.</summary>
    public class ShareAccountInfo
    {
        public string Name { get; set; }
        public bool IsDisabled { get; set; }
        /// <summary>Windows locked it for a while after too many wrong passwords.</summary>
        public bool IsLocked { get; set; }
        public DateTime PasswordSetAt { get; set; }
        /// <summary>Null when Windows cannot resolve the name.</summary>
        public SecurityIdentifier Sid { get; set; }

        public CheckStatus Status { get { return IsDisabled ? CheckStatus.Skipped : IsLocked ? CheckStatus.Warning : CheckStatus.Ok; } }
        public string StateText { get { return IsDisabled ? "– Đang tắt" : IsLocked ? "⚠ Bị khóa tạm" : "● Đang dùng"; } }
        public string Detail
        {
            get
            {
                return IsDisabled ? "Máy khác không vào được bằng tài khoản này."
                    : IsLocked ? "Có máy nhập sai mật khẩu nhiều lần. Sửa mật khẩu đã lưu trên máy đó, rồi bấm \"Mở khóa ngay\" bên dưới."
                    : "Đặt mật khẩu ngày " + PasswordSetAt.ToString("dd/MM/yyyy") + ".";
            }
        }
    }

    /// <summary>A host this PC has printed to, kept so that it can be found again after its IP changes.</summary>
    public class KnownHost
    {
        public string HostName { get; set; }
        public string LastIp { get; set; }
        public string MacAddress { get; set; }
    }

    public enum PrinterAddressKind
    {
        Smb,
        LocalPort,
        TcpIp
    }

    /// <summary>Where a printer on this PC points to.</summary>
    public class PrinterAddress
    {
        public string PrinterName { get; set; }
        public PrinterAddressKind Kind { get; set; }
        public string Address { get; set; }
        public string ShareName { get; set; }
        public int TcpPort { get; set; }
    }

    public class RelocationItem
    {
        public PrinterAddress Printer { get; set; }
        public CheckStatus Status { get; set; }
        public string NewAddress { get; set; }
        public string Message { get; set; }
        public string PrinterName { get { return Printer.PrinterName; } }
        public string OldAddress { get { return Printer.Address; } }
    }

    public enum SymptomId
    {
        PrinterNotFound,
        PasswordLoop,
        NotPrinting,
        WrongOutput,
        SlowPrinting
    }

    public enum SymptomFix
    {
        None,
        StartSpooler,
        FixWorkgroup,
        EnterCredential,
        DisconnectSession,
        ApplyPreset,
        ConnectPrinter,
        ResumePrinter,
        SetPrinterOnline,
        ClearPrinterJobs,
        FindMovedHost,
        PrintTestPage,
        OpenDriverPage,
        SetDefaultPrinter,
        CleanDisk,
        DisableAdvancedPrinting,
        SwitchDriver,
        RepairSpoolerDependencies,
        OpenGuides,
        OpenPrinterShares,
        FixShareCondition
    }

    /// <summary>One crash of the Print Spooler or of the process that runs drivers for it.</summary>
    public class SpoolerCrash
    {
        public System.DateTime Time { get; set; }
        /// <summary>File that crashed, such as "hpcdmc64.dll".</summary>
        public string Module { get; set; }
        /// <summary>Installed driver that owns the file, or null.</summary>
        public string DriverName { get; set; }
    }

    /// <summary>The drive that holds waiting print jobs.</summary>
    public class SpoolDisk
    {
        public string Drive { get; set; }
        public long FreeBytes { get; set; }
    }

    public class SymptomStep
    {
        public int StepNumber { get; set; }
        public string Title { get; set; }
        public CheckStatus Status { get; set; }
        public string Finding { get; set; }
        public string Advice { get; set; }
        /// <summary>True when the repair has to be done on the host, which this app cannot reach.</summary>
        public bool FixOnHost { get; set; }
        public SymptomFix Fix { get; set; }
        public FixPresetId Preset { get; set; }
        public string PrinterName { get; set; }
        /// <summary>\\host\share of the printer that was checked, also when a person chose it by its name on this PC.</summary>
        public string HostPath { get; set; }
        /// <summary>For <see cref="SymptomFix.FixShareCondition"/>: what this PC still needs as the host.</summary>
        public ShareCondition Condition { get; set; }
        /// <summary>For <see cref="SymptomFix.SwitchDriver"/>: the driver to use.</summary>
        public string DriverName { get; set; }

        /// <summary>The guide for the part that a person has to do by hand.</summary>
        public GuideId Guide { get; set; }
        public bool HasGuide { get { return Guide != GuideId.None; } }

        public bool CanFix { get { return Fix != SymptomFix.None; } }

        public string FixText
        {
            get
            {
                switch (Fix)
                {
                    case SymptomFix.StartSpooler: return "Bật dịch vụ in";
                    case SymptomFix.FixWorkgroup: return "Bật dịch vụ tìm máy";
                    case SymptomFix.EnterCredential: return "Nhập tài khoản";
                    case SymptomFix.DisconnectSession: return "Ngắt phiên cũ";
                    case SymptomFix.ApplyPreset: return FixPresetCatalog.Get(Preset).ButtonText;
                    case SymptomFix.ConnectPrinter: return "Thêm máy in";
                    case SymptomFix.ResumePrinter: return "Cho in tiếp";
                    case SymptomFix.SetPrinterOnline: return "Tắt chế độ Offline";
                    case SymptomFix.ClearPrinterJobs: return "Xóa hàng đợi";
                    case SymptomFix.FindMovedHost: return "Tìm lại Host";
                    case SymptomFix.PrintTestPage: return "In trang thử";
                    case SymptomFix.OpenDriverPage: return "Mở phần Driver";
                    case SymptomFix.SetDefaultPrinter: return "Đặt làm mặc định";
                    case SymptomFix.CleanDisk: return "Dọn ổ đĩa";
                    case SymptomFix.DisableAdvancedPrinting: return "Tắt in nâng cao";
                    case SymptomFix.SwitchDriver: return "Dùng driver của hãng";
                    case SymptomFix.RepairSpoolerDependencies: return "Sửa và bật dịch vụ in";
                    case SymptomFix.OpenGuides: return "Xem hướng dẫn";
                    case SymptomFix.OpenPrinterShares: return "Mở phần Share";
                    case SymptomFix.FixShareCondition: return Condition.FixText;
                    default: return string.Empty;
                }
            }
        }

        public string FixLocation
        {
            get
            {
                if (Status == CheckStatus.Ok && Fix == SymptomFix.None) return string.Empty;
                return FixOnHost ? "Máy Host" : "Máy này";
            }
        }
    }

    public enum UpdateRelevance
    {
        None,
        NearFailure,
        KnownIssue
    }

    public class InstalledUpdateItem
    {
        public string Kb { get; set; }
        public string Title { get; set; }
        public System.DateTime InstalledOn { get; set; }
        public UpdateRelevance Relevance { get; set; }
        public string Note { get; set; }

        public CheckStatus Status
        {
            get
            {
                return Relevance == UpdateRelevance.KnownIssue ? CheckStatus.Error
                    : Relevance == UpdateRelevance.NearFailure ? CheckStatus.Warning
                    : CheckStatus.Skipped;
            }
        }

        public string RelevanceText
        {
            get
            {
                return Relevance == UpdateRelevance.KnownIssue ? "Từng gây lỗi in"
                    : Relevance == UpdateRelevance.NearFailure ? "Có thể liên quan"
                    : "Không rõ";
            }
        }
    }

    public class AppSettings
    {
        public bool WatchEnabled { get; set; }
    }
}
