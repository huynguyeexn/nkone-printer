using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Creates and looks after the local accounts that client PCs use to reach the printers shared by this host.</summary>
    public class ShareAccountService
    {
        public const int MinPasswordLength = 8;
        private const int MaxUserNameLength = 20;
        private const int PasswordTooWeak = 2245;
        /// <summary>Marks the accounts made by this app. It never touches any other account.</summary>
        private const string Comment = "Tai khoan share may in (NKOne Printer Doctor)";
        private const string KeyLsa = @"SYSTEM\CurrentControlSet\Control\Lsa";
        private const string LimitBlankPassword = "LimitBlankPasswordUse";
        private const string InvalidNameChars = "\"/\\[]:;|=,+*?<>@";

        private static readonly string[] WeakPasswords =
        {
            "12345678", "123456789", "1234567890", "password", "matkhau123", "11111111", "00000000", "88888888", "qwertyui", "abcd1234"
        };

        private readonly IRegistryProvider _registry;

        public ShareAccountService(IRegistryProvider registry)
        {
            _registry = registry;
        }

        /// <summary>Returns a message describing the first problem, or null when the input is acceptable. The password may be empty.</summary>
        public static string Validate(string userName, string password, string machineName)
        {
            string name = (userName ?? string.Empty).Trim();
            if (name.Length == 0) return "Vui lòng nhập tên tài khoản share.";
            if (name.Length > MaxUserNameLength) return "Tên tài khoản dài tối đa " + MaxUserNameLength + " ký tự.";
            if (name.Any(c => c < 32 || InvalidNameChars.IndexOf(c) >= 0)) return "Tên tài khoản có ký tự không hợp lệ: " + InvalidNameChars;
            if (name.All(c => c == '.' || c == ' ')) return "Tên tài khoản không được chỉ gồm dấu chấm hoặc dấu cách.";
            if (name.Equals(machineName, StringComparison.OrdinalIgnoreCase)) return "Tên tài khoản không được trùng tên máy (" + machineName + ").";

            string pwd = password ?? string.Empty;
            if (pwd.Length == 0) return null;
            if (pwd.Length < MinPasswordLength) return "Mật khẩu cần ít nhất " + MinPasswordLength + " ký tự, hoặc để trống nếu không dùng mật khẩu.";
            if (pwd.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return "Mật khẩu không được chứa tên tài khoản.";
            if (WeakPasswords.Contains(pwd, StringComparer.OrdinalIgnoreCase)) return "Mật khẩu này quá dễ đoán, hãy chọn mật khẩu khác.";
            return null;
        }

        /// <summary>Whether Windows lets local accounts without a password in over the network. It does not by default.</summary>
        public bool IsBlankPasswordAllowed()
        {
            object value = _registry.GetValue(KeyLsa, LimitBlankPassword);
            return value is int && (int)value == 0;
        }

        public OperationResult SetBlankPasswordAllowed(bool allowed)
        {
            try
            {
                _registry.SetDwordValue(KeyLsa, LimitBlankPassword, allowed ? 0 : 1);
                if (IsBlankPasswordAllowed() != allowed) return OperationResult.Fail("Windows chưa áp dụng thay đổi.");
                return OperationResult.Ok(allowed
                    ? "Đã cho phép tài khoản không mật khẩu vào máy này qua mạng."
                    : "Đã chặn lại: tài khoản không mật khẩu không vào được máy này qua mạng.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không đổi được cấu hình tài khoản không mật khẩu: " + ex.Message);
            }
        }

        /// <summary>Creates the account. Without a password it also lets such accounts in over the network, or it would be useless.</summary>
        public OperationResult CreateShareUser(string userName, string password)
        {
            string machine = Environment.MachineName;
            string problem = Validate(userName, password, machine);
            if (problem != null) return OperationResult.Fail(problem);

            string name = userName.Trim();
            AppLogBus.Emit("ACCOUNT", "Tạo tài khoản share máy in: " + name);
            bool blank = string.IsNullOrEmpty(password);
            int rc = LocalAccountNative.AddUser(name, password ?? string.Empty, Comment);
            switch (rc)
            {
                case LocalAccountNative.NERR_Success:
                    string warning = DenySignInAtPc(name);
                    if (blank && !IsBlankPasswordAllowed())
                    {
                        var allow = SetBlankPasswordAllowed(true);
                        if (!allow.Success)
                            return OperationResult.Fail("Đã tạo tài khoản " + name + " nhưng máy khác chưa vào được bằng tài khoản này. " + allow.Message);
                    }
                    return OperationResult.Ok(
                        string.Format("Đã tạo tài khoản {0}. Trên máy trạm, mở \"Máy này cần in\", tab \"Tài khoản đã lưu\" và nhập: máy chủ {1}, tài khoản {1}\\{0}{2}.", name, machine,
                            blank ? ", mật khẩu để trống" : string.Empty),
                        warning ?? "Tài khoản chỉ dùng qua mạng: không đăng nhập được tại máy này và không có quyền quản trị.");
                case LocalAccountNative.NERR_UserExists:
                    return OperationResult.Fail("Tài khoản " + name + " đã tồn tại. Nếu do app tạo thì đổi mật khẩu ở danh sách bên dưới, nếu không thì chọn tên khác.", rc);
                case PasswordTooWeak:
                    return RejectedPassword(blank);
                default:
                    return OperationResult.Fail("Không tạo được tài khoản (mã " + rc + "): " + new System.ComponentModel.Win32Exception(rc).Message, rc);
            }
        }

        private static OperationResult RejectedPassword(bool blank)
        {
            return OperationResult.Fail(blank
                ? "Chính sách mật khẩu của Windows trên máy này không cho tài khoản không mật khẩu. Hãy đặt mật khẩu."
                : "Mật khẩu chưa đạt chính sách của Windows trên máy này (độ dài, độ phức tạp, hoặc trùng mật khẩu cũ).", PasswordTooWeak);
        }

        /// <summary>The accounts made by this app. Empty when Windows does not list any.</summary>
        public List<ShareAccountInfo> ListAccounts()
        {
            try
            {
                var accounts = LocalAccountNative.ListUsers(Comment);
                foreach (var account in accounts)
                {
                    try { account.Sid = LocalAccountNative.GetLocalAccountSid(account.Name); }
                    catch (IdentityNotMappedException) { }
                }
                return accounts.OrderBy(a => a.Name).ToList();
            }
            catch (Exception ex)
            {
                AppLogBus.Emit("ACCOUNT", "Không đọc được danh sách tài khoản: " + ex.Message);
                return new List<ShareAccountInfo>();
            }
        }

        public OperationResult ChangePassword(string name, string password)
        {
            string problem = Validate(name, password, Environment.MachineName);
            if (problem != null) return OperationResult.Fail(problem);
            return ChangeOwn(name, "Đổi mật khẩu tài khoản " + name, account =>
            {
                bool blank = string.IsNullOrEmpty(password);
                int rc = LocalAccountNative.SetPassword(name, password ?? string.Empty);
                if (rc == PasswordTooWeak) return RejectedPassword(blank);
                if (rc != LocalAccountNative.NERR_Success) return Failed("Không đổi được mật khẩu của " + name, rc);
                if (blank && !IsBlankPasswordAllowed())
                {
                    var allow = SetBlankPasswordAllowed(true);
                    if (!allow.Success) return OperationResult.Fail("Đã bỏ mật khẩu nhưng máy khác chưa vào được bằng tài khoản này. " + allow.Message);
                }
                return OperationResult.Ok("Đã đổi mật khẩu của " + name + ". Trên từng máy trạm, mở \"Máy này cần in\", tab \"Tài khoản đã lưu\" và nhập lại mật khẩu mới, nếu không máy đó sẽ không in được.");
            });
        }

        public OperationResult SetEnabled(string name, bool enabled)
        {
            return ChangeOwn(name, (enabled ? "Bật lại tài khoản " : "Tắt tài khoản ") + name, account =>
            {
                LocalAccountNative.SetAccountEnabled(account.Sid, enabled);
                return OperationResult.Ok(enabled
                    ? "Đã bật lại " + name + ", máy khác vào được như trước."
                    : "Đã tắt " + name + ". Máy đang kết nối sẵn có thể còn dùng được đến khi ngắt kết nối.");
            });
        }

        public OperationResult Delete(string name)
        {
            return ChangeOwn(name, "Xóa tài khoản " + name, account =>
            {
                int rc = LocalAccountNative.DeleteUser(name);
                if (rc != LocalAccountNative.NERR_Success) return Failed("Không xóa được tài khoản " + name, rc);
                string note = null;
                try
                {
                    // Windows would otherwise keep these entries for an account that no longer exists.
                    LocalAccountNative.SetAccountRight(account.Sid, LocalAccountNative.DenyInteractiveLogonRight, false);
                    LocalAccountNative.SetAccountRight(account.Sid, LocalAccountNative.DenyRemoteInteractiveLogonRight, false);
                }
                catch (Exception ex) { note = "Còn sót cấu hình quyền đăng nhập của tài khoản này: " + ex.Message; }
                return OperationResult.Ok("Đã xóa tài khoản " + name + ". Máy nào đang dùng tài khoản này phải nhập tài khoản khác.", note);
            });
        }

        /// <summary>Runs a change only on an account that this app made, looked up again right before the change.</summary>
        private OperationResult ChangeOwn(string name, string logText, Func<ShareAccountInfo, OperationResult> change)
        {
            try
            {
                var account = ListAccounts().FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (account == null || account.Sid == null) return OperationResult.Fail("Không tìm thấy tài khoản " + name + " do app tạo trên máy này.");
                AppLogBus.Emit("ACCOUNT", logText);
                return change(account);
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không đổi được tài khoản " + name + ": " + ex.Message);
            }
        }

        private static OperationResult Failed(string what, int code)
        {
            return OperationResult.Fail(what + " (mã " + code + "): " + new System.ComponentModel.Win32Exception(code).Message, code);
        }

        private static string DenySignInAtPc(string userName)
        {
            try
            {
                var sid = LocalAccountNative.GetLocalAccountSid(userName);
                LocalAccountNative.SetAccountRight(sid, LocalAccountNative.DenyInteractiveLogonRight, true);
                LocalAccountNative.SetAccountRight(sid, LocalAccountNative.DenyRemoteInteractiveLogonRight, true);
                return null;
            }
            catch (Exception ex)
            {
                return "Tài khoản không có quyền quản trị, nhưng chưa chặn được đăng nhập tại máy: " + ex.Message;
            }
        }
    }
}
