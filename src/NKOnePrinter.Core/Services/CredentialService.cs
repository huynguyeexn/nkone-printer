using System;
using System.Collections.Generic;
using System.Linq;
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
