using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Lists installed Windows updates and points out those that may explain a printing problem.</summary>
    public class WindowsUpdateService
    {
        public const int DaysBeforeFailure = 7;

        private class KnownIssue
        {
            public string Kb;
            public string Problem;
            public string FixedBy;
        }

        // Only updates with a documented printing problem. Review this list with each release.
        private static readonly KnownIssue[] KnownIssues =
        {
            // https://thebackroomtech.com/microsoft-fixes-printing-failures-november-windows-security-updates/
            new KnownIssue { Kb = "KB5132061", Problem = "Tài liệu có ảnh rộng hoặc cao bằng 0 (ví dụ watermark trong Word) không in được.", FixedBy = "KB5135566" },
            new KnownIssue { Kb = "KB5131096", Problem = "Tài liệu có ảnh rộng hoặc cao bằng 0 (ví dụ watermark trong Word) không in được.", FixedBy = "KB5134642" },
            // https://support.microsoft.com/help/5135659
            new KnownIssue { Kb = "KB5132043", Problem = "Print Spooler không chạy được trên máy có Forcepoint DLP.", FixedBy = "KB5132061" }
        };

        private static readonly Regex KbPattern = new Regex(@"KB\d{6,8}", RegexOptions.IgnoreCase);

        public List<InstalledUpdateItem> ListInstalled()
        {
            var updates = new List<InstalledUpdateItem>();
            try { updates.AddRange(ReadUpdateHistory()); }
            catch (Exception ex) { AppLogBus.Emit("UPDATE", "Không đọc được lịch sử Windows Update: " + ex.Message); }
            try { updates.AddRange(ReadHotfixes()); }
            catch (Exception ex) { AppLogBus.Emit("UPDATE", "Không đọc được danh sách hotfix: " + ex.Message); }
            return Merge(updates);
        }

        /// <summary>Joins both sources. The same update appears in each, and again when Windows retried it.</summary>
        public static List<InstalledUpdateItem> Merge(IEnumerable<InstalledUpdateItem> updates)
        {
            return updates.GroupBy(u => u.Kb ?? u.Title, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(u => (u.Title ?? string.Empty).Length).ThenByDescending(u => u.InstalledOn).First())
                .OrderByDescending(u => u.InstalledOn).ToList();
        }

        public static void Rate(List<InstalledUpdateItem> updates, DateTime? failureDate)
        {
            var installed = new HashSet<string>(updates.Where(u => u.Kb != null).Select(u => u.Kb), StringComparer.OrdinalIgnoreCase);
            foreach (var update in updates)
            {
                update.Relevance = UpdateRelevance.None;
                update.Note = string.Empty;
                var issue = KnownIssues.FirstOrDefault(k => k.Kb.Equals(update.Kb, StringComparison.OrdinalIgnoreCase));
                if (issue != null)
                {
                    bool fixedNow = installed.Contains(issue.FixedBy);
                    update.Relevance = fixedNow ? UpdateRelevance.None : UpdateRelevance.KnownIssue;
                    update.Note = issue.Problem + (fixedNow
                        ? " Máy này đã có bản sửa " + issue.FixedBy + "."
                        : " Cách sửa: cài " + issue.FixedBy + " hoặc bản mới hơn từ Windows Update.");
                }
                else if (failureDate != null && update.InstalledOn.Date <= failureDate.Value.Date
                    && update.InstalledOn.Date >= failureDate.Value.Date.AddDays(-DaysBeforeFailure))
                {
                    update.Relevance = UpdateRelevance.NearFailure;
                    update.Note = "Cài trong " + DaysBeforeFailure + " ngày trước khi bắt đầu lỗi. Chưa chắc là nguyên nhân, hãy xem trang KB.";
                }
            }
        }

        /// <summary>First Spooler crash in the last 30 days, or null when there was none.</summary>
        public DateTime? FindFirstSpoolerCrash()
        {
            string displayName;
            using (var sc = new ServiceController("Spooler")) displayName = sc.DisplayName;
            const string recent = "TimeCreated[timediff(@SystemTime) <= 2592000000]";
            var crashes = ReadEvents("System", "*[System[Provider[@Name='Service Control Manager'] and (EventID=7031 or EventID=7034) and " + recent + "]]", displayName)
                .Concat(ReadEvents("Application", "*[System[Provider[@Name='Application Error'] and EventID=1000 and " + recent + "]]", "spoolsv.exe"))
                .ToList();
            return crashes.Count == 0 ? (DateTime?)null : crashes.Min();
        }

        public static string ExtractKb(string title)
        {
            var match = KbPattern.Match(title ?? string.Empty);
            return match.Success ? match.Value.ToUpperInvariant() : null;
        }

        /// <summary>Windows reports hotfix dates as US dates or as a hexadecimal FILETIME, whatever the display language.</summary>
        public static DateTime? ParseHotfixDate(string text)
        {
            DateTime date;
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return date;
            long fileTime;
            if (text != null && text.Length == 16 && long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out fileTime) && fileTime > 0)
                return DateTime.FromFileTimeUtc(fileTime);
            return null;
        }

        private static List<InstalledUpdateItem> ReadUpdateHistory()
        {
            var result = new List<InstalledUpdateItem>();
            dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
            dynamic searcher = session.CreateUpdateSearcher();
            int count = searcher.GetTotalHistoryCount();
            if (count == 0) return result;
            foreach (dynamic entry in searcher.QueryHistory(0, Math.Min(count, 300)))
            {
                // Installations (1) that succeeded (2) or succeeded with errors (3).
                if ((int)entry.Operation != 1 || ((int)entry.ResultCode != 2 && (int)entry.ResultCode != 3)) continue;
                string title = entry.Title;
                string kb = ExtractKb(title);
                if (string.IsNullOrEmpty(title) || kb == "KB2267602" || kb == "KB4052623") continue; // Daily Defender definitions.
                result.Add(new InstalledUpdateItem { Kb = kb, Title = title, InstalledOn = ((DateTime)entry.Date).ToLocalTime() });
            }
            return result;
        }

        private static List<InstalledUpdateItem> ReadHotfixes()
        {
            var result = new List<InstalledUpdateItem>();
            using (var searcher = new ManagementObjectSearcher("SELECT HotFixID, Description, InstalledOn FROM Win32_QuickFixEngineering"))
            {
                foreach (ManagementObject fix in searcher.Get())
                {
                    string kb = ExtractKb(fix["HotFixID"] as string);
                    var date = ParseHotfixDate(fix["InstalledOn"] as string);
                    if (kb != null && date != null)
                        result.Add(new InstalledUpdateItem { Kb = kb, Title = (fix["Description"] as string) + " " + kb, InstalledOn = date.Value });
                }
            }
            return result;
        }

        private static List<DateTime> ReadEvents(string log, string query, string firstValue)
        {
            var times = new List<DateTime>();
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query)))
                {
                    EventRecord record;
                    while ((record = reader.ReadEvent()) != null)
                    {
                        using (record)
                        {
                            if (record.TimeCreated != null && record.Properties.Count > 0
                                && firstValue.Equals(record.Properties[0].Value as string, StringComparison.OrdinalIgnoreCase))
                                times.Add(record.TimeCreated.Value);
                        }
                    }
                }
            }
            catch (EventLogException ex)
            {
                AppLogBus.Emit("UPDATE", "Không đọc được Event Log " + log + ": " + ex.Message);
            }
            return times;
        }
    }
}
