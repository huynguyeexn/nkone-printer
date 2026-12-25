using System.Collections.Generic;

namespace NKOnePrinter.Core.Models
{
    public enum ShareNeed
    {
        Required,
        Recommended,
        /// <summary>Only needed in some setups. Turning it on without that need makes the PC less safe.</summary>
        Situational
    }

    public enum ShareFix
    {
        None,
        StartSpooler,
        StartServer,
        StartWorkstation,
        SetNetworkPrivate,
        OpenFirewall,
        EnableDiscovery,
        DisableSleep,
        DisableUsbSuspend,
        RepairSpoolFolder,
        RemoveBidiFiles,
        ApplyPreset,
        OpenPrinterShares,
        OpenPrinterSettings,
        OpenHostPage,
        OpenCredentialPage,
        FindMovedHost,
        AddPrinter
    }

    /// <summary>One thing that a PC needs before printers can be shared from it or used on it.</summary>
    public class ShareCondition
    {
        public string Title { get; set; }
        public ShareNeed Need { get; set; }
        public CheckStatus Status { get; set; }
        public string Finding { get; set; }
        /// <summary>What to turn on or off, and when.</summary>
        public string Advice { get; set; }
        public ShareFix Fix { get; set; }
        public FixPresetId Preset { get; set; }

        /// <summary>True when the app can repair it in one go without weakening the PC or opening a window.</summary>
        public bool CanFixInBulk
        {
            get
            {
                return Need != ShareNeed.Situational && (Status == CheckStatus.Error || Status == CheckStatus.Warning)
                    && Fix != ShareFix.None && Fix < ShareFix.OpenPrinterShares;
            }
        }

        /// <summary>The guide for the part that a person has to do by hand.</summary>
        public GuideId Guide { get; set; }
        public bool HasGuide { get { return Guide != GuideId.None; } }

        public bool CanFix { get { return Fix != ShareFix.None; } }

        /// <summary>A setting that lowers security when it is turned on.</summary>
        public bool IsRisky { get { return Need == ShareNeed.Situational && FixPresetCatalog.Get(Preset).WeakensSecurity; } }

        public string FixText
        {
            get
            {
                switch (Fix)
                {
                    case ShareFix.StartSpooler:
                    case ShareFix.StartServer:
                    case ShareFix.StartWorkstation: return "Bật dịch vụ";
                    case ShareFix.SetNetworkPrivate: return "Đổi sang Private";
                    case ShareFix.OpenFirewall: return "Mở Firewall";
                    case ShareFix.EnableDiscovery: return "Bật tìm máy";
                    case ShareFix.DisableSleep: return "Tắt tự ngủ";
                    case ShareFix.DisableUsbSuspend: return "Giữ nguồn USB";
                    case ShareFix.RepairSpoolFolder: return "Sửa quyền";
                    case ShareFix.RemoveBidiFiles: return "Bỏ file BIDI";
                    case ShareFix.ApplyPreset: return FixPresetCatalog.Get(Preset).ButtonText;
                    case ShareFix.OpenPrinterShares: return "Chọn máy in";
                    case ShareFix.OpenPrinterSettings: return "Mở Settings";
                    case ShareFix.OpenHostPage: return "Xem cài đặt";
                    case ShareFix.OpenCredentialPage: return "Nhập tài khoản";
                    case ShareFix.FindMovedHost: return "Tìm lại Host";
                    case ShareFix.AddPrinter: return "Thêm máy in";
                    default: return string.Empty;
                }
            }
        }

        public string NeedText
        {
            get { return Need == ShareNeed.Required ? "Bắt buộc" : Need == ShareNeed.Recommended ? "Nên có" : "Tùy trường hợp"; }
        }

        public string StatusText
        {
            get
            {
                if (Fix == ShareFix.ApplyPreset && Status == CheckStatus.Ok && FixPresetCatalog.IsUndo(Preset)) return "● Đang bật";
                return Status == CheckStatus.Ok ? "✓ Đạt" : Status == CheckStatus.Error ? "✕ Chưa đạt"
                    : Status == CheckStatus.Warning ? "⚠ Nên sửa" : "– Tùy chọn";
            }
        }
    }

    public class NetworkInfo
    {
        public const int Public = 0;
        public const int Private = 1;
        public const int Domain = 2;

        public string Name { get; set; }
        public int Category { get; set; }
    }

    public class FirewallRuleInfo
    {
        public bool Allow { get; set; }
        public int Profiles { get; set; }
        public int Protocol { get; set; }
        public string LocalPorts { get; set; }
        public string Application { get; set; }
    }

    public class SharedPrinterInfo
    {
        public string Name { get; set; }
        /// <summary>Null when the permissions could not be read.</summary>
        public bool? EveryoneCanPrint { get; set; }
        /// <summary>Share accounts made by this app that may print, although not everyone may.</summary>
        public List<string> AllowedAccounts { get; set; } = new List<string>();
        /// <summary>Clients are told to copy a two-way communication file, which can fail with 0x0000007e.</summary>
        public bool SendsBidiFile { get; set; }
    }
}
