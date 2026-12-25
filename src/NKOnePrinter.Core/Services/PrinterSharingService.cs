using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Principal;
using System.Text;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>A printer of this PC, with what the person can do to share it.</summary>
    public class LocalPrinterShare
    {
        public string PrinterName { get; set; }
        public bool IsShared { get; set; }
        /// <summary>The name in use, or what the person types for a printer that is not shared.</summary>
        public string ShareName { get; set; }
        /// <summary>Names to choose from for a printer that is not shared yet.</summary>
        public List<string> SuggestedNames { get; set; } = new List<string>();
        /// <summary>Null when the permissions could not be read.</summary>
        public bool? EveryoneCanPrint { get; set; }
        /// <summary>Share accounts that may print although not everyone may.</summary>
        public List<string> AllowedAccounts { get; set; } = new List<string>();

        public bool IsRestricted { get { return IsShared && EveryoneCanPrint == false; } }
        public CheckStatus Status { get { return !IsShared ? CheckStatus.Skipped : IsRestricted && AllowedAccounts.Count == 0 ? CheckStatus.Warning : CheckStatus.Ok; } }
        public string StateText { get { return IsShared ? "● Đang share" : "– Chưa share"; } }

        public string Detail
        {
            get
            {
                if (!IsShared) return "Nhập hoặc chọn tên share rồi bấm \"Share\".";
                string path = @"\\" + Environment.MachineName + @"\" + ShareName + ". ";
                return path + (EveryoneCanPrint == null ? "Không đọc được quyền in."
                    : EveryoneCanPrint.Value ? "Mọi tài khoản vào được máy này đều in được."
                    : AllowedAccounts.Count > 0 ? "Chỉ một số tài khoản in được, trong đó có " + string.Join(", ", AllowedAccounts) + "."
                    : "Chưa cho tài khoản share nào in.");
            }
        }
    }

    /// <summary>Shares the printers of this PC and lets accounts print on them, without opening Printer properties.</summary>
    public class PrinterSharingService
    {
        private const int MaxShareName = 80;
        private const int MaxSuggestedName = 31;
        private const string InvalidShareChars = "\\/:*?\"<>|,=+[];";
        private static readonly string[] ReservedNames = { "print$", "ipc$", "admin$", "con", "prn", "nul", "aux" };
        // Printers that only make a file or a fax have nothing to share.
        private static readonly string[] VirtualPorts = { "PORTPROMPT:", "SHRFAX:", "nul:", "XPSPort:" };

        private readonly SpoolerService _spooler;
        private readonly ShareAccountService _accounts;

        public PrinterSharingService(SpoolerService spooler, ShareAccountService accounts)
        {
            _spooler = spooler;
            _accounts = accounts;
        }

        public List<LocalPrinterShare> List()
        {
            int error;
            var printers = WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out error)
                .Where(p => p.IsShared || !IsVirtual(p.PortName, p.DriverName)).OrderByDescending(p => p.IsShared).ThenBy(p => p.Name).ToList();
            var taken = printers.Where(p => p.IsShared).Select(p => p.ShareName).ToList();
            var result = new List<LocalPrinterShare>();
            foreach (var p in printers)
            {
                bool? everyone = p.IsShared ? PrinterPermissionService.EveryoneCanPrint(p.Name) : null;
                result.Add(new LocalPrinterShare
                {
                    PrinterName = p.Name,
                    IsShared = p.IsShared,
                    ShareName = p.IsShared ? p.ShareName : string.Empty,
                    SuggestedNames = p.IsShared ? new List<string>() : SuggestShareNames(p.Name, p.DriverName, taken),
                    EveryoneCanPrint = everyone,
                    AllowedAccounts = everyone == false ? AllowedAccounts(p.Name) : new List<string>()
                });
            }
            return result;
        }

        /// <summary>The accounts made by this app that may print on a printer closed to everyone else.</summary>
        public List<string> AllowedAccounts(string printerName)
        {
            return _accounts.ListAccounts().Where(a => !a.IsDisabled && PrinterPermissionService.CanPrint(printerName, a.Sid) == true).Select(a => a.Name).ToList();
        }

        public static bool IsVirtual(string port, string driver)
        {
            return VirtualPorts.Any(v => v.Equals(port, StringComparison.OrdinalIgnoreCase))
                || (driver ?? string.Empty).IndexOf("OneNote", StringComparison.OrdinalIgnoreCase) >= 0
                || (driver ?? string.Empty).IndexOf("Print To PDF", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The model alone, then the printer name, then the driver name: short, without accents or spaces, and not in use.</summary>
        public static List<string> SuggestShareNames(string printerName, string driverName, IEnumerable<string> taken)
        {
            var used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            foreach (string source in new[] { ModelIn(printerName) ?? ModelIn(driverName), printerName, driverName })
            {
                string clean = ToPlainName(source);
                if (clean.Length == 0 || names.Contains(clean, StringComparer.OrdinalIgnoreCase)) continue;
                string unique = clean;
                for (int n = 2; used.Contains(unique); n++) unique = clean + "-" + n;
                names.Add(unique);
            }
            return names;
        }

        /// <summary>The word that looks like a model, such as LBP2900, or null.</summary>
        private static string ModelIn(string name)
        {
            return (name ?? string.Empty).Split(' ', '(', ')', ',', '_')
                .FirstOrDefault(w => w.Length >= 4 && w.Any(char.IsDigit) && w.Any(char.IsLetter));
        }

        private static string ToPlainName(string text)
        {
            var name = new StringBuilder();
            foreach (char c in (text ?? string.Empty).Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                bool keep = c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_');
                if (keep) name.Append(c);
                else if (name.Length > 0 && name[name.Length - 1] != '-') name.Append('-');
            }
            string clean = name.ToString().Trim('-');
            return clean.Length > MaxSuggestedName ? clean.Substring(0, MaxSuggestedName).Trim('-') : clean;
        }

        /// <summary>Returns the first problem, or null when the name can be used.</summary>
        public static string ValidateShareName(string shareName, IEnumerable<string> taken)
        {
            string name = (shareName ?? string.Empty).Trim();
            if (name.Length == 0) return "Hãy nhập tên share.";
            if (name.Length > MaxShareName) return "Tên share dài tối đa " + MaxShareName + " ký tự.";
            if (name.Any(c => c < 32 || InvalidShareChars.IndexOf(c) >= 0)) return "Tên share không được có các ký tự " + InvalidShareChars;
            if (ReservedNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return "Windows đã dùng riêng tên " + name + ", hãy chọn tên khác.";
            if (taken.Contains(name, StringComparer.OrdinalIgnoreCase)) return "Đã có máy in khác share với tên " + name + ", hãy chọn tên khác.";
            return null;
        }

        public OperationResult Share(string printerName, string shareName)
        {
            string problem = ValidateShareName(shareName, List().Where(p => p.IsShared && p.PrinterName != printerName).Select(p => p.ShareName));
            if (problem != null) return OperationResult.Fail(problem);
            string name = shareName.Trim();
            AppLogBus.Emit("PRINTER", "Share " + printerName + " với tên " + name);
            var res = _spooler.Share(printerName, name);
            if (!res.Success) return res;

            var now = List().FirstOrDefault(p => p.PrinterName == printerName);
            if (now == null || !now.IsShared) return OperationResult.Fail("Windows chưa bật share cho \"" + printerName + "\". Có thể máy đang bị Group Policy của công ty quản lý.");
            return OperationResult.Ok(@"Đã share máy in: \\" + Environment.MachineName + @"\" + now.ShareName + "."
                + (now.Status == CheckStatus.Warning ? " Còn phải cho tài khoản share quyền in." : string.Empty));
        }

        public OperationResult StopSharing(string printerName)
        {
            AppLogBus.Emit("PRINTER", "Tắt share " + printerName);
            return _spooler.StopSharing(printerName);
        }

        /// <param name="account">A share account, or null for everyone.</param>
        public OperationResult AllowPrinting(string printerName, string account)
        {
            string who = account ?? "mọi tài khoản";
            try
            {
                var sid = account == null ? new SecurityIdentifier(WellKnownSidType.WorldSid, null) : LocalAccountNative.GetLocalAccountSid(account);
                AppLogBus.Emit("PRINTER", "Cho " + who + " in trên " + printerName);
                var res = PrinterPermissionService.Grant(printerName, sid);
                if (!res.Success) return res;
                bool? allowed = account == null ? PrinterPermissionService.EveryoneCanPrint(printerName) : PrinterPermissionService.CanPrint(printerName, sid);
                return allowed == true
                    ? OperationResult.Ok("Đã cho " + who + " in trên \"" + printerName + "\".")
                    : OperationResult.Fail("Đã thêm quyền nhưng " + who + " vẫn chưa in được, vì máy in còn một dòng cấm (Deny). Mở Printer properties, tab Security và bỏ dòng đó.");
            }
            catch (IdentityNotMappedException)
            {
                return OperationResult.Fail("Không tìm thấy tài khoản " + account + " trên máy này.");
            }
        }
    }
}
