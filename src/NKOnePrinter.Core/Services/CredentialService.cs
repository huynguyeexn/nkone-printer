using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class CredentialService
    {
        /// <summary>The account the app fills in for printing, used without a password.</summary>
        public const string Guest = "guest";

        /// <summary>How Windows Credentials for other computers are labelled in the list.</summary>
        public const string DomainType = "Domain/SMB";

        private const int NetworkPathNotFound = 53;
        /// <summary>Long enough for Windows to look up a computer name without a DNS server.</summary>
        private const int ReachMs = 5000;

        public static bool IsGuest(string userName)
        {
            return Guest.Equals((userName ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public List<CredentialInfo> ListCredentials(string hostFilter = null)
        {
            int err;
            var all = CredManNative.EnumerateAll(out err);
            if (string.IsNullOrWhiteSpace(hostFilter))
                return all;

            string cleanHost = hostFilter.Trim().TrimStart('\\');
            return all.Where(c =>
                !string.IsNullOrEmpty(c.TargetName) &&
                c.TargetName.IndexOf(cleanHost, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        /// <summary>The accounts saved for one computer, or for any computer while none is named.</summary>
        public static IEnumerable<string> UsersFor(IEnumerable<CredentialInfo> saved, string host)
        {
            string name = (host ?? string.Empty).Trim().TrimStart('\\');
            return saved.Where(c => c.CredentialType == DomainType && !string.IsNullOrWhiteSpace(c.UserName))
                .Where(c => name.Length == 0 || name.Equals((c.TargetName ?? string.Empty).Split('=').Last(), StringComparison.OrdinalIgnoreCase))
                .Select(c => c.UserName).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public OperationResult SaveCredential(string host, string userName, string password)
        {
            if (string.IsNullOrWhiteSpace(host))
                return OperationResult.Fail("Vui lòng nhập tên máy chủ hoặc IP.");
            if (string.IsNullOrWhiteSpace(userName))
                return OperationResult.Fail("Vui lòng nhập tên tài khoản (Username).");

            string cleanHost = host.Trim().TrimStart('\\');
            int err;
            if (!CredManNative.SaveDomainCredential(cleanHost, userName.Trim(), password ?? string.Empty, out err))
            {
                var info = ErrorCodeCatalog.Lookup(err);
                return OperationResult.Fail("Không thể lưu Credential: " + info.SummaryVi, err);
            }

            return OperationResult.Ok(string.Format("Đã lưu Windows Credential cho {0} (User: {1}).", cleanHost, userName));
        }

        public OperationResult DeleteCredential(string targetName)
        {
            if (string.IsNullOrWhiteSpace(targetName))
                return OperationResult.Fail("Vui lòng chọn Credential cần xóa.");

            int err;
            if (!CredManNative.DeleteCredential(targetName, out err))
            {
                var info = ErrorCodeCatalog.Lookup(err);
                return OperationResult.Fail("Không thể xóa Credential: " + info.SummaryVi, err);
            }

            return OperationResult.Ok("Đã xóa Credential: " + targetName);
        }

        /// <summary>Ends every connection from this user to a host, so that another account can be used.</summary>
        public OperationResult DisconnectHost(string host)
        {
            string prefix = @"\\" + host.Trim().TrimStart('\\') + @"\";
            foreach (string path in NetUseNative.ListConnections().Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                NetUseNative.DisconnectSmb(path, true);
            }
            NetUseNative.DisconnectSmb(prefix + "IPC$", true);
            return OperationResult.Ok("Đã ngắt các phiên đăng nhập cũ tới " + host + ".");
        }

        /// <summary>
        /// Tests a login after asking whether the host answers at all, because Windows takes a long time to give up on a host that is off.
        /// Do not call it on the UI thread.
        /// </summary>
        public OperationResult TestReachableSmbLogin(string host, string userName, string password)
        {
            string cleanHost = (host ?? string.Empty).Trim().TrimStart('\\');
            if (cleanHost.Length > 0 && !AnswersOnSmb(cleanHost))
            {
                return OperationResult.Fail("Không vào được máy " + cleanHost + " qua mạng. Kiểm tra máy đó đã bật, cùng mạng, đúng tên và đã mở firewall cổng 445.",
                    NetworkPathNotFound);
            }
            return TestSmbLogin(host, userName, password);
        }

        private static bool AnswersOnSmb(string host)
        {
            // Port 139 is what very old Windows versions use for the same thing.
            var probes = new[] { 445, 139 }.Select(port => LanDiscoveryService.ProbeTcpAsync(host, port, ReachMs)).ToArray();
            return Task.WhenAll(probes).GetAwaiter().GetResult().Any(open => open);
        }

        public OperationResult TestSmbLogin(string host, string userName = null, string password = null)
        {
            string cleanHost = (host ?? string.Empty).Trim().TrimStart('\\');
            if (string.IsNullOrEmpty(cleanHost))
                return OperationResult.Fail("Vui lòng nhập tên máy chủ hoặc IP.");

            string ipcPath = @"\\" + cleanHost + @"\IPC$";
            int rc = NetUseNative.TestSmbConnection(ipcPath, userName, password);
            if (rc == 0)
            {
                return OperationResult.Ok("Đăng nhập SMB tới " + ipcPath + " thành công!");
            }

            // If error 1219 (multiple connections), try disconnecting stale IPC$ and retry once
            if (rc == 1219)
            {
                NetUseNative.DisconnectSmb(ipcPath, true);
                rc = NetUseNative.TestSmbConnection(ipcPath, userName, password);
                if (rc == 0)
                {
                    return OperationResult.Ok("Đã ngắt phiên cũ và đăng nhập lại SMB tới " + ipcPath + " thành công!");
                }
            }

            var errInfo = ErrorCodeCatalog.Lookup(rc);
            return OperationResult.Fail(
                string.Format("Đăng nhập SMB thất bại ({0}): {1}", errInfo.HexCode, errInfo.SummaryVi),
                rc,
                errInfo.RootCauseVi);
        }
    }
}
