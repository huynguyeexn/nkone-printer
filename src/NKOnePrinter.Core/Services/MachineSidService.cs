using System;
using System.Diagnostics.Eventing.Reader;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Reads the machine SID and detects PCs cloned without Sysprep. Since the August/September 2025 updates,
    /// Windows 11 24H2+ and Server 2025 refuse Kerberos/NTLM logons between PCs that share a SID (KB5070568).
    /// </summary>
    public static class MachineSidService
    {
        public const int FirstEnforcingBuild = 26100;

        public static string GetMachineSid()
        {
            try
            {
                var sid = LocalAccountNative.GetMachineSid();
                return sid == null ? null : sid.Value;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Counts LsaSrv event 6167 (machine ID mismatch) in the System log over the last 30 days.</summary>
        public static int CountMachineIdMismatchEvents()
        {
            const string filter = "*[System[(EventID=6167) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]";
            int count = 0;
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, filter)))
                {
                    EventRecord record;
                    while ((record = reader.ReadEvent()) != null)
                    {
                        using (record)
                        {
                            if ((record.ProviderName ?? string.Empty).IndexOf("lsa", StringComparison.OrdinalIgnoreCase) >= 0) count++;
                        }
                    }
                }
            }
            catch
            {
                // The log can be unreadable on locked-down PCs; the SID comparison still stands on its own.
            }
            return count;
        }

        public static P2PComparisonItem Compare(
            string clientName, string clientSid, int clientBuild, HostSnapshot host, int mismatchEvents = 0)
        {
            var item = new P2PComparisonItem
            {
                Category = "Machine SID (trùng do ghost Windows)",
                ClientValue = string.IsNullOrEmpty(clientSid) ? "(Không đọc được)" : clientSid,
                HostValue = string.IsNullOrEmpty(host.MachineSid) ? "(Không có)" : host.MachineSid
            };

            if (string.IsNullOrEmpty(clientSid) || string.IsNullOrEmpty(host.MachineSid))
            {
                item.Status = CheckStatus.Skipped;
                item.Analysis = "Không so được SID. Hãy cập nhật NKOne Printer Doctor trên cả hai máy rồi đối chiếu lại.";
                return item;
            }

            if (!string.Equals(clientSid, host.MachineSid, StringComparison.OrdinalIgnoreCase))
            {
                item.Status = CheckStatus.Ok;
                item.Analysis = "Hai máy có SID khác nhau.";
            }
            else if (string.Equals(clientName, host.MachineName, StringComparison.OrdinalIgnoreCase))
            {
                item.Status = CheckStatus.Skipped;
                item.Analysis = "Cùng tên máy và cùng SID: có vẻ bạn đang đối chiếu với chính máy này.";
            }
            else if (clientBuild >= FirstEnforcingBuild || host.OsBuild >= FirstEnforcingBuild)
            {
                item.Status = CheckStatus.Error;
                item.Analysis = "TRÙNG SID! Windows 11 24H2 trở lên từ chối đăng nhập giữa hai máy trùng SID nên sẽ hỏi mật khẩu liên tục dù nhập đúng. " +
                    "Cần cài lại một máy từ bản cài gốc hoặc bản ghost đã chạy Sysprep.";
            }
            else
            {
                item.Status = CheckStatus.Warning;
                item.Analysis = "Trùng SID. Hai bản Windows này chưa chặn, nhưng sẽ lỗi đăng nhập khi một máy lên Windows 11 24H2 trở lên.";
            }

            if (mismatchEvents > 0)
            {
                item.Analysis += string.Format(" Máy này có {0} sự kiện LsaSrv 6167 (sai mã định danh máy) trong 30 ngày qua.", mismatchEvents);
            }
            return item;
        }
    }
}
