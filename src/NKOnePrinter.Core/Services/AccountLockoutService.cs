using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Account lockout policy of the host. A client that keeps retrying an old password locks the share account,
    /// which then cuts off every other PC that prints with it.
    /// </summary>
    public class AccountLockoutService
    {
        private const uint Forever = 0xFFFFFFFF;
        private const uint DomainController = 2;

        private readonly string _stateFile;

        public AccountLockoutService(string baseDir = null)
        {
            string root = string.IsNullOrWhiteSpace(baseDir) ? AppDomain.CurrentDomain.BaseDirectory : baseDir;
            _stateFile = Path.Combine(root, "backups", "lockout_policy.json");
        }

        /// <summary>Returns the current policy, or null when Windows does not report it.</summary>
        public LockoutPolicy GetPolicy()
        {
            try
            {
                return LocalAccountNative.GetLockoutPolicy();
            }
            catch
            {
                return null;
            }
        }

        public static string Describe(LockoutPolicy policy)
        {
            if (policy == null) return "Không đọc được";
            if (policy.Threshold == 0) return "Không khóa";
            string duration = policy.DurationSeconds == Forever || policy.DurationSeconds == 0
                ? "khóa đến khi mở tay"
                : "khóa " + Math.Max(1, policy.DurationSeconds / 60) + " phút";
            return "Sai " + policy.Threshold + " lần, " + duration;
        }

        public OperationResult DisableLockout()
        {
            try
            {
                // On a domain controller the same call would change the policy of the whole domain.
                if (IsDomainController())
                    return OperationResult.Fail("Máy này là Domain Controller nên app không đổi chính sách khóa: thay đổi sẽ áp dụng cho cả domain.");

                // Unlock first: with a threshold of 0 Windows stops reporting which accounts were locked.
                string unlocked = DescribeUnlocked(LocalAccountNative.UnlockLockedAccounts());

                var current = LocalAccountNative.GetLockoutPolicy();
                if (current.Threshold != 0)
                {
                    SaveState(current);
                    AppLogBus.Emit("ACCOUNT", "Tắt khóa tài khoản khi nhập sai mật khẩu (trước đó: " + Describe(current) + ")");
                    LocalAccountNative.SetLockoutPolicy(new LockoutPolicy
                    {
                        Threshold = 0,
                        DurationSeconds = current.DurationSeconds,
                        WindowSeconds = current.WindowSeconds
                    });
                    if (LocalAccountNative.GetLockoutPolicy().Threshold != 0)
                        return OperationResult.Fail("Windows chưa áp dụng thay đổi. Có thể máy đang bị Group Policy của công ty quản lý.");
                }
                return OperationResult.Ok(
                    (current.Threshold == 0 ? "Máy này vốn không khóa tài khoản khi nhập sai mật khẩu. " : "Đã tắt khóa tài khoản khi nhập sai mật khẩu. ") + unlocked,
                    "Chỉ áp dụng cho tài khoản tạo trên máy này. Nếu máy thuộc domain, Group Policy có thể đặt lại.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi tắt khóa tài khoản: " + ex.Message);
            }
        }

        public OperationResult UndoLockout()
        {
            try
            {
                var saved = File.Exists(_stateFile)
                    ? SimpleJson.Deserialize<LockoutPolicy>(File.ReadAllText(_stateFile, Encoding.UTF8))
                    : null;
                if (saved == null) return OperationResult.Fail("Chưa có thay đổi chính sách khóa nào do app thực hiện để hoàn tác.");

                AppLogBus.Emit("ACCOUNT", "Trả chính sách khóa tài khoản về: " + Describe(saved));
                LocalAccountNative.SetLockoutPolicy(saved);
                if (LocalAccountNative.GetLockoutPolicy().Threshold != saved.Threshold)
                    return OperationResult.Fail("Windows chưa áp dụng thay đổi. Có thể máy đang bị Group Policy của công ty quản lý.");

                File.Delete(_stateFile);
                return OperationResult.Ok("Đã trả chính sách khóa tài khoản về như cũ: " + Describe(saved) + ".");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi hoàn tác chính sách khóa: " + ex.Message);
            }
        }

        public OperationResult UnlockAccounts()
        {
            try
            {
                AppLogBus.Emit("ACCOUNT", "Mở các tài khoản đang bị khóa do nhập sai mật khẩu");
                return OperationResult.Ok(DescribeUnlocked(LocalAccountNative.UnlockLockedAccounts()));
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Lỗi khi mở khóa tài khoản: " + ex.Message);
            }
        }

        private static string DescribeUnlocked(List<string> names)
        {
            return names.Count == 0
                ? "Không có tài khoản nào đang bị khóa."
                : "Đã mở khóa: " + string.Join(", ", names) + ".";
        }

        private static bool IsDomainController()
        {
            using (var searcher = new ManagementObjectSearcher("SELECT ProductType FROM Win32_OperatingSystem"))
            {
                return searcher.Get().Cast<ManagementObject>().Any(os => Convert.ToUInt32(os["ProductType"]) == DomainController);
            }
        }

        private void SaveState(LockoutPolicy policy)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile));
            File.WriteAllText(_stateFile, SimpleJson.Serialize(policy, true), Encoding.UTF8);
        }
    }
}
