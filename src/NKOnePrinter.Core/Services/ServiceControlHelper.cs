using System;
using System.ServiceProcess;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public static class ServiceControlHelper
    {
        /// <summary>Sets a service to start automatically and starts it now.</summary>
        public static OperationResult EnableAndStart(string serviceName)
        {
            try
            {
                using (var sc = new ServiceController(serviceName))
                {
                    var previous = sc.StartType;
                    if (previous != ServiceStartMode.Automatic)
                    {
                        var cfg = ProcessRunner.RunSync("sc.exe", "config " + serviceName + " start= auto", 10000);
                        if (cfg.ExitCode != 0)
                            return OperationResult.Fail(serviceName + ": không đặt được chế độ tự khởi động (mã " + cfg.ExitCode + ").", cfg.ExitCode);
                    }

                    sc.Refresh();
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        if (sc.Status != ServiceControllerStatus.StartPending) sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                    }
                    return OperationResult.Ok(serviceName + ": đang chạy, tự khởi động (trước đó: " + previous + ").");
                }
            }
            catch (Exception ex)
            {
                var cause = ex.InnerException ?? ex;
                return OperationResult.Fail(serviceName + ": " + cause.Message);
            }
        }
    }
}
