using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.ServiceProcess;
using System.Text;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Keeps the Spooler of a host running: Windows restarts it after a crash, and the app, started at logon, handles the rest.
    /// </summary>
    public class HostWatchService
    {
        private const string SettingsFile = "settings.json";
        private const string RecoveryFile = "spooler_recovery.json";
        public const string TaskName = "NKOnePrinterDoctor_Watch";
        private const string Spooler = "Spooler";

        private readonly AppDataStore _store;
        private readonly SpoolerService _spooler;
        private readonly SpoolerWatchPolicy _policy = new SpoolerWatchPolicy();
        private readonly StuckJobTracker _jobs = new StuckJobTracker();
        private DateTime _nextJobCheck = DateTime.MinValue;

        /// <summary>Raised with a title and a text that the person should see.</summary>
        public event Action<string, string> Alert;

        public HostWatchService(AppDataStore store, SpoolerService spooler)
        {
            _store = store;
            _spooler = spooler;
            IsEnabled = _store.Load<AppSettings>(SettingsFile).WatchEnabled;
        }

        public bool IsEnabled { get; private set; }

        /// <summary>Where the copy that starts with Windows lives. Only administrators can write there.</summary>
        public static string InstalledExePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NKOnePrinterDoctor", "NKOnePrinterDoctor.exe");
            }
        }

        public OperationResult Enable(string exePath)
        {
            try
            {
                // Keep the oldest value, so that enabling twice still undoes to the original.
                if (!File.Exists(_store.PathOf(RecoveryFile))) _store.Save(RecoveryFile, ServiceRecoveryNative.Get(Spooler));
                AppLogBus.Emit("WATCH", "Đặt Windows tự khởi động lại Spooler khi bị crash");
                var previous = _store.Load<ServiceRecovery>(RecoveryFile);
                ServiceRecoveryNative.Set(Spooler, new ServiceRecovery
                {
                    ResetPeriodSeconds = 3600,
                    RebootMessage = previous.RebootMessage,
                    Command = previous.Command,
                    Actions =
                    {
                        new[] { ServiceRecovery.ActionRestart, 5000 },
                        new[] { ServiceRecovery.ActionRestart, 15000 },
                        new[] { ServiceRecovery.ActionRestart, 60000 }
                    }
                });

                // The task runs elevated, so it must not point to a folder where any program could swap the exe.
                CopyExe(exePath);
                var task = RegisterTask();
                if (!task.Success) return task;

                SetEnabled(true);
                return OperationResult.Ok("Đã bật canh Host. App sẽ tự chạy dưới khay hệ thống khi đăng nhập Windows bằng tài khoản quản trị.",
                    "App được chép vào " + InstalledExePath + ".");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không bật được canh Host: " + ex.Message);
            }
        }

        public OperationResult Disable()
        {
            try
            {
                SetEnabled(false);
                ProcessRunner.RunSync("schtasks.exe", "/delete /tn \"" + TaskName + "\" /f", 15000);
                if (File.Exists(_store.PathOf(RecoveryFile)))
                {
                    ServiceRecoveryNative.Set(Spooler, _store.Load<ServiceRecovery>(RecoveryFile));
                    _store.Delete(RecoveryFile);
                }
                return OperationResult.Ok("Đã tắt canh Host và trả cấu hình tự khởi động lại của Spooler về như cũ.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Không tắt hết được canh Host: " + ex.Message);
            }
        }

        /// <summary>Brings the copy that starts with Windows up to date with the exe that is running now.</summary>
        public void RefreshInstalledCopy(string exePath)
        {
            try
            {
                if (!IsEnabled || !File.Exists(InstalledExePath)) return;
                var installed = new Version(FileVersionInfo.GetVersionInfo(InstalledExePath).FileVersion);
                var current = new Version(FileVersionInfo.GetVersionInfo(exePath).FileVersion);
                if (current > installed) CopyExe(exePath);
            }
            catch (Exception ex)
            {
                AppLogBus.Emit("WATCH", "Chưa cập nhật được bản app tự chạy: " + ex.Message);
            }
        }

        /// <summary>One round of watching. Call it every few seconds from a background thread, never twice at once.</summary>
        public void Tick(DateTime now)
        {
            if (!IsEnabled) return;
            bool running, disabled;
            using (var sc = new ServiceController(Spooler))
            {
                running = sc.Status == ServiceControllerStatus.Running;
                disabled = sc.StartType == ServiceStartMode.Disabled;
            }

            switch (_policy.Decide(now, running, disabled || SpoolerService.IsPlannedStop))
            {
                case WatchDecision.Restart:
                    AppLogBus.Emit("WATCH", "Spooler đang dừng, app khởi động lại");
                    var res = _spooler.RestartSpooler();
                    AppLogBus.Emit("WATCH", res.Message);
                    if (res.Success) RaiseAlert("Đã khởi động lại Print Spooler", "Dịch vụ in vừa bị dừng và app đã bật lại.");
                    break;
                case WatchDecision.GiveUp:
                    RaiseAlert("Print Spooler dừng liên tục", "App đã bật lại 3 lần trong 10 phút mà vẫn bị dừng, thường do driver máy in lỗi. Hãy mở app để kiểm tra.");
                    break;
            }

            if (!running || now < _nextJobCheck) return;
            _nextJobCheck = now.AddSeconds(30);
            foreach (var job in _jobs.Update(now, _spooler.ListLocalPrintJobs()))
            {
                RaiseAlert((job.IsWaitingForPrinter ? "Lệnh in đang chờ trên " : "Lệnh in bị kẹt trên ") + job.PrinterName,
                    "\"" + job.DocumentName + "\" của " + job.UserName + " không tiến triển hơn 3 phút (" + job.StatusText + ").");
            }
        }

        public static string BuildTaskXml(string exePath)
        {
            // S-1-5-32-544 is Administrators on every Windows language. PT0S keeps Windows from ending the app after three days.
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><GroupId>S-1-5-32-544</GroupId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
                "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(exePath) + "</Command><Arguments>--tray</Arguments></Exec></Actions>\r\n" +
                "</Task>";
        }

        private static OperationResult RegisterTask()
        {
            string xml = Path.GetTempFileName();
            try
            {
                File.WriteAllText(xml, BuildTaskXml(InstalledExePath), Encoding.Unicode);
                var run = ProcessRunner.RunSync("schtasks.exe", "/create /tn \"" + TaskName + "\" /xml \"" + xml + "\" /f", 15000);
                return run.ExitCode == 0
                    ? OperationResult.Ok(string.Empty)
                    : OperationResult.Fail("Không đăng ký được app tự chạy cùng Windows: " + run.StdErr, run.ExitCode);
            }
            finally
            {
                File.Delete(xml);
            }
        }

        private static void CopyExe(string exePath)
        {
            if (exePath.Equals(InstalledExePath, StringComparison.OrdinalIgnoreCase)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(InstalledExePath));
            File.Copy(exePath, InstalledExePath, true);
        }

        private void SetEnabled(bool enabled)
        {
            _store.Save(SettingsFile, new AppSettings { WatchEnabled = enabled });
            IsEnabled = enabled;
        }

        private void RaiseAlert(string title, string text)
        {
            AppLogBus.Emit("WATCH", title + ". " + text);
            var handler = Alert;
            if (handler != null) handler(title, text);
        }
    }
}
