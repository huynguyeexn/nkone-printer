using System;
using System.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Creates the local account that client PCs use to reach the printers shared by this host.</summary>
    public class ShareAccountService
    {
        public const int MinPasswordLength = 8;
        private const int MaxUserNameLength = 20;
        private const string InvalidNameChars = "\"/\\[]:;|=,+*?<>@";

        private static readonly string[] WeakPasswords =
        {
            "12345678", "123456789", "1234567890", "password", "matkhau123", "11111111", "00000000", "88888888", "qwertyui", "abcd1234"
        };

        /// <summary>Returns a message describing the first problem, or null when the input is acceptable.</summary>
        public static string Validate(string userName, string password, string machineName)
        {
            string name = (userName ?? string.Empty).Trim();
            if (name.Length == 0) return "Vui lòng nhập tên tài khoản share.";
            if (name.Length > MaxUserNameLength) return "Tên tài khoản dài tối đa " + MaxUserNameLength + " ký tự.";
            if (name.Any(c => c < 32 || InvalidNameChars.IndexOf(c) >= 0)) return "Tên tài khoản có ký tự không hợp lệ: " + InvalidNameChars;
            if (name.All(c => c == '.' || c == ' ')) return "Tên tài khoản không được chỉ gồm dấu chấm hoặc dấu cách.";
            if (name.Equals(machineName, StringComparison.OrdinalIgnoreCase)) return "Tên tài khoản không được trùng tên máy (" + machineName + ").";

            string pwd = password ?? string.Empty;
            if (pwd.Length < MinPasswordLength) return "Mật khẩu cần ít nhất " + MinPasswordLength + " ký tự.";
            if (pwd.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return "Mật khẩu không được chứa tên tài khoản.";
            if (WeakPasswords.Contains(pwd, StringComparer.OrdinalIgnoreCase)) return "Mật khẩu này quá dễ đoán, hãy chọn mật khẩu khác.";
            return null;
        }

        public OperationResult CreateShareUser(string userName, string password)
        {
            string machine = Environment.MachineName;
            string problem = Validate(userName, password, machine);
            if (problem != null) return OperationResult.Fail(problem);

            string name = userName.Trim();
            AppLogBus.Emit("ACCOUNT", "Tạo tài khoản share máy in: " + name);
            int rc = LocalAccountNative.AddUser(name, password, "Tai khoan share may in (NKOne Printer Doctor)");
            switch (rc)
            {
                case LocalAccountNative.NERR_Success:
                    string warning = DenySignInAtPc(name);
                    return OperationResult.Ok(
                        string.Format("Đã tạo tài khoản {0}. Trên máy trạm, mở \"Máy này cần in\", tab \"Tài khoản đã lưu\" và nhập: máy chủ {1}, tài khoản {1}\\{0}.", name, machine),
                        warning ?? "Tài khoản chỉ dùng qua mạng: không đăng nhập được tại máy này và không có quyền quản trị.");
                case LocalAccountNative.NERR_UserExists:
                    return OperationResult.Fail("Tài khoản " + name + " đã tồn tại. App không đổi tài khoản có sẵn, hãy chọn tên khác.", rc);
                case 2245:
                    return OperationResult.Fail("Mật khẩu chưa đạt chính sách của Windows trên máy này (độ dài hoặc độ phức tạp).", rc);
                default:
                    return OperationResult.Fail("Không tạo được tài khoản (mã " + rc + "): " + new System.ComponentModel.Win32Exception(rc).Message, rc);
            }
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
