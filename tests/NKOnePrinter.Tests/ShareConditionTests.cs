using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class ShareConditionTests
    {
        internal class FakePc : IShareProbe
        {
            public HashSet<string> Stopped = new HashSet<string>();
            public Dictionary<string, int> Registry = new Dictionary<string, int>();
            public List<NetworkInfo> Networks = new List<NetworkInfo> { new NetworkInfo { Name = "LAN", Category = NetworkInfo.Private } };
            public List<FirewallRuleInfo> Rules = new List<FirewallRuleInfo> { Rule("445", "System"), Rule("RPC-EPMap", null), Rule("RPC", @"%SystemRoot%\system32\spoolsv.exe") };
            public List<SharedPrinterInfo> Printers = new List<SharedPrinterInfo> { new SharedPrinterInfo { Name = "HP", EveryoneCanPrint = true } };
            public bool? PasswordRequired = true;
            public uint? Sleep = 0;
            public bool NetworkFails;

            public int WindowsBuild { get; set; } = 26100;
            public bool IsHomeEdition { get; set; }
            public bool IsServerEdition { get; set; }
            public bool IsServiceRunning(string name) { return !Stopped.Contains(name); }
            public bool IsServiceDisabled(string name) { return false; }
            public int? ReadRegistry(string key, string name) { int v; return Registry.TryGetValue(name, out v) ? v : (int?)null; }
            public List<NetworkInfo> ListNetworks() { if (NetworkFails) throw new InvalidOperationException("no network list"); return Networks; }
            public bool IsFirewallOn(int profile) { return true; }
            public bool BlocksAllInbound(int profile) { return false; }
            public List<FirewallRuleInfo> ReadInboundRules() { return Rules; }
            public List<SharedPrinterInfo> ListSharedPrinters() { return Printers; }
            public bool? IsPasswordRequired() { return PasswordRequired; }
            public uint? GetSleepTimeout() { return Sleep; }
            public bool? UsbSuspend = false;
            public bool? SpoolWritable = true;
            public bool? IsUsbSuspendOn() { return UsbSuspend; }
            public bool? GuestSpoolWritable = true;
            public bool? IsSpoolFolderWritableByGuest() { return GuestSpoolWritable; }
            public bool? IsSpoolFolderWritable() { return SpoolWritable; }
            public bool IsPrintEnvironmentIntact() { return true; }
        }

        private class FakeLan : ISymptomProbe
        {
            public bool Port = true;
            public int Login;
            public int Logins;
            public List<PrinterInfoModel> Printers = new List<PrinterInfoModel>();

            public bool IsSpoolerRunning() { return true; }
            public List<string> Resolve(string host) { return new List<string> { "192.168.1.5" }; }
            public bool IsPortOpen(string host, int port) { return Port; }
            public bool HasSavedCredential(string host) { return true; }
            public int TryLogin(string host) { Logins++; return Login; }
            public List<string> ListShares(string host, out int error) { error = 0; return new List<string>(); }
            public int OpenPrinter(string name) { return 0; }
            public List<PrinterInfoModel> ListPrinters() { return Printers; }
            public List<PrintJobInfoModel> ListJobs(string printerName) { return new List<PrintJobInfoModel>(); }
            public bool HasDriver(string driverName, out int error) { error = 0; return true; }
            public PrinterAddress GetAddress(PrinterInfoModel printer) { return null; }
            public int CountDuplicateSidEvents() { return 0; }
            public string GetDefaultPrinter() { return null; }
            public bool IsThisComputer(string host) { return false; }
            public List<string> ListDrivers() { return new List<string>(); }
            public SpoolDisk GetSpoolDisk() { return null; }
            public List<SpoolerCrash> ListSpoolerCrashes() { return new List<SpoolerCrash>(); }
            public List<string> ListBrokenSpoolerDependencies() { return new List<string>(); }
        }

        private static FirewallRuleInfo Rule(string ports, string app, int profiles = FirewallService.PrivateProfile, bool allow = true)
        {
            return new FirewallRuleInfo { Allow = allow, Profiles = profiles, Protocol = 6, LocalPorts = ports, Application = app };
        }

        private static List<ShareCondition> Host(FakePc pc) { return new ShareConditionService(pc, new FakeLan()).CheckHost(); }
        private static List<ShareCondition> Client(FakePc pc, FakeLan lan, string target = @"\\HOST\HP") { return new ShareConditionService(pc, lan).CheckClient(target); }
        private static List<ShareFix> Broken(IEnumerable<ShareCondition> list) { return list.Where(c => c.Status == CheckStatus.Error).Select(c => c.Fix).ToList(); }

        [Fact]
        public void Host_ReadyByDefault_AndLeavesRiskyOptionsOff()
        {
            var list = Host(new FakePc());
            Assert.DoesNotContain(list, c => c.Status == CheckStatus.Error || c.Status == CheckStatus.Warning);
            Assert.Contains(list, c => c.Preset == FixPresetId.Fix0x0000011b && c.Status == CheckStatus.Skipped);
            Assert.DoesNotContain(list, c => c.CanFixInBulk);
            Assert.Contains("đã đủ điều kiện", ShareConditionService.Summarize(list, true));
        }

        [Fact]
        public void Host_ReportsEachMissingCondition()
        {
            Assert.Equal(new[] { ShareFix.StartServer }, Broken(Host(new FakePc { Stopped = { "LanmanServer" } })));
            Assert.Equal(new[] { ShareFix.OpenPrinterShares }, Broken(Host(new FakePc { Printers = new List<SharedPrinterInfo>() })));
            Assert.Equal(new[] { ShareFix.OpenFirewall }, Broken(Host(new FakePc { Rules = { Rule("445", null, allow: false) } })));
            Assert.Equal(new[] { ShareFix.ApplyPreset }, Broken(Host(new FakePc { Registry = { { "RegisterSpoolerRemoteRpcEndPoint", 2 } } })));
            Assert.Equal(new[] { ShareFix.RepairSpoolFolder }, Broken(Host(new FakePc { SpoolWritable = false })));
            Assert.Contains(Host(new FakePc { UsbSuspend = true }), c => c.Fix == ShareFix.DisableUsbSuspend && c.CanFixInBulk);
            Assert.Contains(Host(new FakePc { Sleep = 1800 }), c => c.Fix == ShareFix.DisableSleep && c.Finding.Contains("30 phút"));

            // The rules above only cover private networks.
            var onPublic = Broken(Host(new FakePc { Networks = { new NetworkInfo { Name = "Wi-Fi", Category = NetworkInfo.Public } } }));
            Assert.Equal(new[] { ShareFix.OpenFirewall, ShareFix.OpenFirewall }, onPublic);

            // Rules for public networks only: the port closes as soon as the network becomes private.
            var publicRules = new FakePc { Networks = new List<NetworkInfo> { new NetworkInfo { Name = "Wi-Fi", Category = NetworkInfo.Public } } };
            publicRules.Rules.ForEach(r => r.Profiles = FirewallService.PublicProfile);
            Assert.Equal(new[] { ShareFix.OpenFirewall, ShareFix.OpenFirewall }, Broken(Host(publicRules)));
            Assert.Equal(new[] { ShareFix.StartSpooler, ShareFix.None }, Broken(Host(new FakePc { Stopped = { "Spooler" }, Printers = new List<SharedPrinterInfo>() })));
        }

        [Fact]
        public void Host_GuestCannotEnterWhenSigningIsRequired()
        {
            Assert.Equal(new[] { ShareFix.OpenHostPage }, Broken(Host(new FakePc { PasswordRequired = false })));
            Assert.Empty(Broken(Host(new FakePc { PasswordRequired = false, IsHomeEdition = true })));
            Assert.Empty(Broken(Host(new FakePc { PasswordRequired = false, IsServerEdition = true })));
            Assert.Empty(Broken(Host(new FakePc { PasswordRequired = false, WindowsBuild = 19045 })));
        }

        [Fact]
        public void Host_GuestNeedsTheSpoolFolder_OnlyWhenNoPasswordIsRequired()
        {
            Assert.Equal(new[] { ShareFix.RepairSpoolFolder }, Broken(Host(new FakePc { PasswordRequired = false, WindowsBuild = 19045, GuestSpoolWritable = false })));
            Assert.Empty(Broken(Host(new FakePc { GuestSpoolWritable = false })));
        }

        [Theory]
        [InlineData("D:(A;CI;0x10008e;;;BU)(A;;0x1f01df;;;SY)", false)]
        [InlineData("D:(A;CI;0x10008e;;;BU)(A;CI;0x10008e;;;BG)", true)]
        [InlineData("D:(A;OICI;0x1301bf;;;WD)", true)]
        public void SpoolFolder_GuestIsNotAnOrdinaryUser(string sddl, bool expected)
        {
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorSddlForm(sddl);
            Assert.Equal(expected, SpoolFolderService.AllowsGuest(security));
        }

        [Fact]
        public void Host_OneFailedCheckDoesNotHideTheOthers()
        {
            var list = Host(new FakePc { NetworkFails = true });
            Assert.Contains(list, c => c.Finding == "no network list");
            Assert.Contains(list, c => c.Fix == ShareFix.None && c.Title.StartsWith("Không tự ngủ"));
        }

        [Fact]
        public void Client_SuggestsAddingAReachablePrinter()
        {
            var lan = new FakeLan();
            Assert.Contains(Client(new FakePc(), lan), c => c.Fix == ShareFix.AddPrinter);
            Assert.Equal(1, lan.Logins);
            lan.Printers.Add(new PrinterInfoModel { Name = "HP", PortName = @"\\host\hp" });
            Assert.DoesNotContain(Client(new FakePc(), lan), c => c.Status == CheckStatus.Error || c.Status == CheckStatus.Warning);
        }

        [Fact]
        public void Client_GuestSettingsMatterOnlyWhenTheHostNeedsThem()
        {
            var wrongPassword = Client(new FakePc(), new FakeLan { Login = 1326 });
            Assert.Equal(new[] { ShareFix.OpenCredentialPage }, Broken(wrongPassword));

            var guestOnly = Client(new FakePc(), new FakeLan { Login = 1272 }).Where(c => c.Status == CheckStatus.Error).ToList();
            Assert.Equal(new[] { FixPresetId.None, FixPresetId.FixAllowInsecureGuestAuth, FixPresetId.FixSmbSigningWin11 }, guestOnly.Select(c => c.Preset));
            Assert.DoesNotContain(guestOnly, c => c.CanFixInBulk);
        }

        [Fact]
        public void Client_OffersOnlyTheGuestRepairsItStillNeeds()
        {
            Func<FakePc, List<FixPresetId>> missing = pc => new ShareConditionService(pc, new FakeLan()).MissingGuestPresets();
            Assert.Equal(new[] { FixPresetId.FixAllowInsecureGuestAuth, FixPresetId.FixSmbSigningWin11 }, missing(new FakePc()));
            Assert.Equal(new[] { FixPresetId.FixAllowInsecureGuestAuth }, missing(new FakePc { WindowsBuild = 19045 }));
            Assert.Empty(missing(new FakePc { Registry = { { "AllowInsecureGuestAuth", 1 }, { "RequireSecuritySignature", 0 } } }));
        }

        [Fact]
        public void Client_WithoutTargetOrHost()
        {
            Assert.Empty(Broken(Client(new FakePc(), new FakeLan(), "")));
            Assert.Equal(new[] { ShareFix.FindMovedHost }, Broken(Client(new FakePc(), new FakeLan { Port = false }, @"\\192.168.1.5\HP")));
        }

        [Fact]
        public void Firewall_MatchesPortsProgramsAndBlockRules()
        {
            Func<FirewallRuleInfo[], string, bool> open = (rules, port) => FirewallService.IsOpen(rules, FirewallService.PrivateProfile, port);
            Assert.True(open(new[] { Rule("139,440-450", null) }, "445"));
            Assert.True(open(new[] { Rule("*", null) }, FirewallService.RpcDynamicPort));
            Assert.True(open(new[] { Rule("135", null) }, FirewallService.RpcMapperPort));
            Assert.False(open(new[] { Rule("*", @"C:\app\zalo.exe") }, "445"));
            Assert.False(open(new[] { Rule("445", null, FirewallService.PublicProfile) }, "445"));
            Assert.False(open(new[] { Rule("445", null), Rule("*", "System", allow: false) }, "445"));
            Assert.False(open(new FirewallRuleInfo[0], "445"));
        }

        [Fact]
        public void Host_BidiFile_IsOfferedButNeverInBulk()
        {
            var pc = new FakePc();
            Assert.DoesNotContain(Host(pc), c => c.Fix == ShareFix.RemoveBidiFiles);
            pc.Printers[0].SendsBidiFile = true;
            Assert.False(Host(pc).Single(c => c.Fix == ShareFix.RemoveBidiFiles).CanFixInBulk);
        }

        [Fact]
        public void PrintRightForAShareAccountIsEnough()
        {
            var pc = new FakePc();
            pc.Printers[0].EveryoneCanPrint = false;
            Assert.Contains(Host(pc), c => c.Fix == ShareFix.OpenPrinterShares && c.Status == CheckStatus.Warning && !c.CanFixInBulk);
            pc.Printers[0].AllowedAccounts.Add("in");
            Assert.DoesNotContain(Host(pc), c => c.Fix == ShareFix.OpenPrinterShares);
        }

        [Fact]
        public void SettingsThatWereTurnedOn_OfferTheWayBack()
        {
            var pc = new FakePc { Registry = { { "RpcAuthnLevelPrivacyEnabled", 0 }, { "RpcProtocols", 7 }, { "RestrictDriverInstallationToAdministrators", 0 }, { "AllowInsecureGuestAuth", 1 }, { "RequireSecuritySignature", 0 } } };
            Func<IEnumerable<ShareCondition>, List<string>> undos = list => list.Where(c => FixPresetCatalog.IsUndo(c.Preset)).Select(c => c.Preset + " " + c.StatusText + " " + c.IsRisky).ToList();
            Assert.Equal(new[] { "ListenRpcRestoreDefault ● Đang bật False", "Fix0x0000011bRestoreDefault ● Đang bật False" }, undos(Host(pc)));
            Assert.Equal(new[] { "Fix0x00000bcbRestoreDefault ● Đang bật False", "GuestAuthRestoreDefault ● Đang bật False", "SmbSigningRestoreDefault ● Đang bật False" }, undos(Client(pc, new FakeLan())));

            // Windows 10 has this value at 0 from the start.
            Assert.DoesNotContain(Client(new FakePc { WindowsBuild = 19045, Registry = { { "RequireSecuritySignature", 0 } } }, new FakeLan()), c => c.Preset == FixPresetId.SmbSigningRestoreDefault);
        }

        [Fact]
        public void EveryOfferedRepair_HasAButtonText()
        {
            foreach (ShareFix fix in Enum.GetValues(typeof(ShareFix)))
            {
                var condition = new ShareCondition { Fix = fix, Preset = FixPresetId.Fix0x0000070d };
                Assert.Equal(condition.CanFix, condition.FixText.Length > 0);
            }
            foreach (SymptomFix fix in Enum.GetValues(typeof(SymptomFix)))
            {
                var step = new SymptomStep { Fix = fix, Preset = FixPresetId.Fix0x0000070d, Condition = new ShareCondition { Fix = ShareFix.OpenFirewall } };
                Assert.Equal(step.CanFix, step.FixText.Length > 0);
            }
            foreach (FixPresetId preset in Enum.GetValues(typeof(FixPresetId)))
            {
                var info = FixPresetCatalog.Get(preset);
                Assert.Equal(preset != FixPresetId.None, info.ButtonText.Length > 0 && info.Effect.Length > 0);
            }
        }

        [Theory]
        // What Windows ships with: SYSTEM has no execute right.
        [InlineData("D:(A;CI;0x10008e;;;BU)(A;;0x1f01df;;;SY)(A;OICIIO;0x1f01df;;;CO)(A;OICI;0x1f01df;;;BA)", true)]
        [InlineData("D:(A;OICI;FA;;;SY)(A;;0x2;;;BU)", true)]
        [InlineData("D:(A;OICI;FA;;;SY)", false)]
        [InlineData("D:(A;;0x2;;;BU)", false)]
        public void SpoolFolder_NeedsWindowsAndOrdinaryAccounts(string sddl, bool expected)
        {
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorSddlForm(sddl);
            Assert.Equal(expected, SpoolFolderService.AllowsPrinting(security));
        }

        [Theory]
        [InlineData("O:SYG:SYD:(A;;SWRC;;;WD)", true)]
        [InlineData("O:SYG:SYD:(A;OIIO;GA;;;WD)(A;;LCSWSDRCWDWO;;;BA)", false)]
        [InlineData("O:SYG:SYD:(A;;SWRC;;;WD)(D;;SWRC;;;BU)", false)]
        public void PrinterPermissions_AreRead(string sddl, bool expected)
        {
            Assert.Equal(expected, PrinterPermissionService.AllowsEveryone(new RawSecurityDescriptor(sddl)));
        }
    }
}
