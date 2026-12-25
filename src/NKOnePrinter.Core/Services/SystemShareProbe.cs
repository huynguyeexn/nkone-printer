using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    public class SystemShareProbe : IShareProbe
    {
        private const string KeyWindows = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        private readonly IRegistryProvider _registry;
        private readonly RegistryAuditService _audit;
        private readonly LanSharingService _lanSharing;
        private readonly PrinterSharingService _printerSharing;

        public SystemShareProbe(IRegistryProvider registry, RegistryAuditService audit, LanSharingService lanSharing, PrinterSharingService printerSharing)
        {
            _registry = registry;
            _audit = audit;
            _lanSharing = lanSharing;
            _printerSharing = printerSharing;
        }

        public int WindowsBuild
        {
            get
            {
                int build;
                return int.TryParse(_registry.GetValue(KeyWindows, "CurrentBuildNumber") as string, out build) ? build : 0;
            }
        }

        public bool IsHomeEdition { get { return WindowsToolsService.IsHomeEdition(); } }

        public bool IsServerEdition
        {
            get { return !"Client".Equals(_registry.GetValue(KeyWindows, "InstallationType") as string, StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsServiceRunning(string name)
        {
            return ReadService(name, sc => sc.Status == ServiceControllerStatus.Running);
        }

        public bool IsServiceDisabled(string name)
        {
            return ReadService(name, sc => sc.StartType == ServiceStartMode.Disabled);
        }

        private static bool ReadService(string name, Func<ServiceController, bool> read)
        {
            try
            {
                using (var sc = new ServiceController(name)) return read(sc);
            }
            catch (InvalidOperationException)
            {
                return false; // The service is not installed.
            }
        }

        public int? ReadRegistry(string key, string name)
        {
            object value = _registry.GetValue(key, name);
            return value is int ? (int)value : (int?)null;
        }

        public List<NetworkInfo> ListNetworks() { return NetworkCategoryService.List(); }
        public bool IsFirewallOn(int profile) { return FirewallService.IsFirewallOn(profile); }
        public bool BlocksAllInbound(int profile) { return FirewallService.BlocksAllInbound(profile); }
        public List<FirewallRuleInfo> ReadInboundRules() { return FirewallService.ReadInboundRules(); }
        public bool? IsPasswordRequired() { return _lanSharing.IsPasswordRequired(); }
        public uint? GetSleepTimeout() { return PowerNative.GetSleepTimeout(); }

        public bool? IsUsbSuspendOn()
        {
            uint? value = PowerNative.GetUsbSuspend();
            return value == null ? (bool?)null : value != 0;
        }

        public bool? IsSpoolFolderWritableByGuest() { return SpoolFolderService.IsWritableByGuest(); }
        public bool? IsSpoolFolderWritable() { return SpoolFolderService.IsWritable(); }

        public List<SharedPrinterInfo> ListSharedPrinters()
        {
            int err;
            return WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_LOCAL, null, out err)
                .Where(p => p.IsShared)
                .Select(p =>
                {
                    bool? everyone = PrinterPermissionService.EveryoneCanPrint(p.Name);
                    return new SharedPrinterInfo
                    {
                        Name = p.Name,
                        EveryoneCanPrint = everyone,
                        AllowedAccounts = everyone == false ? _printerSharing.AllowedAccounts(p.Name) : new List<string>(),
                        SendsBidiFile = PrinterBidiService.SendsBidiFile(p.Name)
                    };
                })
                .ToList();
        }

        public bool IsPrintEnvironmentIntact()
        {
            return _audit.AuditAll().All(i => i.RelatedPreset != FixPresetId.Fix0x0000070d || i.Status != CheckStatus.Error);
        }
    }
}
