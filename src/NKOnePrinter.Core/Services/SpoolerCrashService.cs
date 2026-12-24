using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using Microsoft.Win32;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Finds what makes the Print Spooler crash, or keeps it from starting.</summary>
    public static class SpoolerCrashService
    {
        public const int Days = 7;
        private const string KeySpooler = @"SYSTEM\CurrentControlSet\Services\Spooler";
        private const string KeyDrivers = RegistryAuditService.KeyControlPrint + @"\Environments\Windows x64\Drivers";

        // PrintIsolationHost runs drivers outside the Spooler, so its crashes point to a driver too.
        private static readonly string[] Processes = { "spoolsv.exe", "PrintIsolationHost.exe" };

        /// <summary>Crashes in the last days, newest first, from the Windows Application log.</summary>
        public static List<SpoolerCrash> ReadRecent()
        {
            var crashes = new List<SpoolerCrash>();
            string query = "*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= "
                + (long)TimeSpan.FromDays(Days).TotalMilliseconds + "]]]";
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, query) { ReverseDirection = true }))
                {
                    EventRecord record;
                    while ((record = reader.ReadEvent()) != null)
                    {
                        using (record)
                        {
                            var crash = Parse(record.TimeCreated, record.Properties.Select(p => p.Value as string).ToList());
                            if (crash != null) crashes.Add(crash);
                        }
                    }
                }
            }
            catch (EventLogException ex)
            {
                AppLogBus.Emit("SPOOLER", "Không đọc được Event Log Application: " + ex.Message);
            }
            if (crashes.Count == 0) return crashes;

            var drivers = ReadDriverFiles();
            foreach (var crash in crashes) crash.DriverName = FindDriver(crash.Module, drivers);
            return crashes;
        }

        /// <summary>Reads the fields of "Application Error" 1000: the program is first and the faulting module fourth.</summary>
        public static SpoolerCrash Parse(DateTime? time, IList<string> fields)
        {
            if (time == null || fields.Count < 4 || !Processes.Contains(fields[0], StringComparer.OrdinalIgnoreCase)) return null;
            return new SpoolerCrash { Time = time.Value, Module = fields[3] ?? string.Empty };
        }

        /// <summary>The driver that installed a file, or null. Two drivers of one brand can share it; the first is named.</summary>
        public static string FindDriver(string module, IDictionary<string, List<string>> driverFiles)
        {
            if (string.IsNullOrEmpty(module)) return null;
            return driverFiles.Where(d => d.Value.Contains(module, StringComparer.OrdinalIgnoreCase)).Select(d => d.Key).FirstOrDefault();
        }

        // Read from the registry because the Spooler cannot list its drivers while it is down.
        private static Dictionary<string, List<string>> ReadDriverFiles()
        {
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var versions = root.OpenSubKey(KeyDrivers))
            {
                if (versions == null) return result;
                foreach (string version in versions.GetSubKeyNames())
                {
                    using (var drivers = versions.OpenSubKey(version))
                    {
                        foreach (string name in drivers.GetSubKeyNames())
                        {
                            // Windows' own drivers share their files with most others.
                            if (PrinterDriverAdvisor.IsBuiltIn(name)) continue;
                            using (var driver = drivers.OpenSubKey(name))
                            {
                                var files = new List<string>(driver.GetValue("Dependent Files") as string[] ?? new string[0]);
                                files.AddRange(new[] { "Driver", "Configuration File", "Data File" }.Select(v => driver.GetValue(v) as string));
                                result[name] = files.Where(f => !string.IsNullOrEmpty(f)).Select(FileName).Where(f => !IsShared(f)).ToList();
                            }
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>Drivers can store names with characters that Path.GetFileName refuses.</summary>
        public static string FileName(string path)
        {
            return path.Substring(path.LastIndexOf('\\') + 1).Trim();
        }

        private static bool IsShared(string file)
        {
            return new[] { "UNIDRV.DLL", "UNIDRVUI.DLL", "UNIRES.DLL", "PSCRIPT5.DLL", "PS5UI.DLL", "mxdwdrv.dll", "PrintConfig.dll" }
                .Contains(file, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Services that a third-party program made the Spooler wait for and that are gone or disabled, so it cannot start.</summary>
        public static List<string> ListBrokenDependencies()
        {
            return ReadDependencies().Where(d => !IsStandard(d) && !CanStart(d)).ToList();
        }

        public static OperationResult RemoveBrokenDependencies()
        {
            var broken = ListBrokenDependencies();
            if (broken.Count == 0) return OperationResult.Ok("Không có dịch vụ phụ thuộc nào bị hỏng.");
            var keep = ReadDependencies().Except(broken, StringComparer.OrdinalIgnoreCase).ToList();
            if (keep.Count == 0) keep.Add("RPCSS");
            var run = ProcessRunner.RunSync("sc.exe", "config Spooler depend= \"" + string.Join("/", keep) + "\"", 10000);
            if (run.ExitCode != 0) return OperationResult.Fail("Không sửa được dịch vụ phụ thuộc của Print Spooler (mã " + run.ExitCode + ").", run.ExitCode);
            var start = ServiceControlHelper.EnableAndStart("Spooler");
            return start.Success ? OperationResult.Ok("Đã bỏ " + string.Join(", ", broken) + " khỏi dịch vụ phụ thuộc và bật lại Print Spooler.") : start;
        }

        // A name that starts with "+" is a group of services.
        private static bool IsStandard(string name)
        {
            return name.StartsWith("+") || name.Equals("RPCSS", StringComparison.OrdinalIgnoreCase) || name.Equals("http", StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> ReadDependencies()
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = root.OpenSubKey(KeySpooler))
            {
                var names = key == null ? null : key.GetValue("DependOnService") as string[];
                return names == null ? new List<string>() : names.Where(n => n.Length > 0).ToList();
            }
        }

        private static bool CanStart(string service)
        {
            try
            {
                using (var sc = new System.ServiceProcess.ServiceController(service))
                    return sc.StartType != System.ServiceProcess.ServiceStartMode.Disabled;
            }
            catch (InvalidOperationException)
            {
                return false; // The program was removed, but the Spooler still waits for it.
            }
        }
    }
}
