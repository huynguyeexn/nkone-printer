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
        ApplyPreset,
        OpenPrinters,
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
                    && Fix != ShareFix.None && Fix < ShareFix.OpenPrinters;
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
                return Status == CheckStatus.Ok ? "✓ Đạt" : Status == CheckStatus.Error ? "✕ Chưa đạt"
                    : Status == CheckStatus.Warning ? "⚠ Nên sửa" : "– Đang tắt";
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
    }
}
