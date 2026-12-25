using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class HostFeaturesTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "nk_" + Guid.NewGuid().ToString("N"));

        public HostFeaturesTests()
        {
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            Directory.Delete(_folder, true);
        }

        private class FakeHosts : IHostProbe
        {
            public readonly Dictionary<string, List<string>> Names = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Macs = new Dictionary<string, string>();
            public readonly Dictionary<string, string> ComputerNames = new Dictionary<string, string>();
            public readonly Dictionary<string, List<string>> Shares = new Dictionary<string, List<string>>();

            public List<string> Resolve(string host)
            {
                if (HostRelocationService.IsIpv4(host)) return new List<string> { host };
                return Names.ContainsKey(host) ? Names[host] : new List<string>();
            }

            public bool IsPortOpen(string address, int port) { return Open.Contains(address); }
            public string GetMacAddress(string ip) { return Macs.ContainsKey(ip) ? Macs[ip] : null; }
            public string GetComputerName(string address) { return ComputerNames.ContainsKey(address) ? ComputerNames[address] : null; }
            public List<string> FindOpenPort(string nearIp, int port) { return Open.Where(HostRelocationService.IsIpv4).ToList(); }
            public List<string> ListShareNames(string address) { return Shares.ContainsKey(address) ? Shares[address] : new List<string>(); }
        }

        private static HostConnectionFile SampleFile()
        {
            return new HostConnectionFile
            {
                Format = "nkprinter",
                Version = 1,
                HostName = "KETOAN-PC",
                IpAddresses = { "192.168.1.10" },
                MacAddresses = { "AA-BB-CC-DD-EE-FF" },
                ShareUser = "mayin",
                Printers = { new HostConnectionPrinter { DisplayName = "HP phòng kế toán", ShareName = "HP", DriverName = "HP LaserJet" } }
            };
        }

        #region Connection file
        [Fact]
        public void ConnectionFile_RoundTrips()
        {
            string path = Path.Combine(_folder, "host.nkprinter");
            File.WriteAllText(path, SimpleJson.Serialize(SampleFile(), true));
            string problem;
            var file = ConnectionFileService.Read(path, out problem);
            Assert.Null(problem);
            Assert.Equal("KETOAN-PC", file.HostName);
            Assert.Equal("HP phòng kế toán", file.Printers.Single().DisplayName);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{}")]
        [InlineData("")]
        public void ConnectionFile_RejectsOtherContent(string content)
        {
            string path = Path.Combine(_folder, "bad.nkprinter");
            File.WriteAllText(path, content);
            string problem;
            Assert.Null(ConnectionFileService.Read(path, out problem));
            Assert.False(string.IsNullOrEmpty(problem));
        }

        [Fact]
        public void ConnectionFile_RejectsUnsafeValues()
        {
            Action<Action<HostConnectionFile>> rejects = change =>
            {
                var file = SampleFile();
                change(file);
                Assert.NotNull(ConnectionFileService.Validate(file, _folder));
            };
            Assert.Null(ConnectionFileService.Validate(SampleFile(), _folder));
            rejects(f => f.HostName = "evil.example.com");
            rejects(f => f.HostName = "pc\" & calc");
            rejects(f => f.IpAddresses[0] = "8.8.8.8");
            rejects(f => f.ShareUser = "a b\" /add");
            rejects(f => f.Printers[0].ShareName = @"..\C$");
            rejects(f => f.Printers[0].DisplayName = "HP\" /dl");
            rejects(f => f.Printers[0].InfRelativePath = @"..\..\evil.inf");
            rejects(f => f.Printers[0].InfRelativePath = @"\\8.8.8.8\x\evil.inf");
            rejects(f => f.Printers[0].InfRelativePath = @"drivers\setup.exe");
            rejects(f => f.Printers.Clear());
            rejects(f => f.Version = 2);
        }

        [Fact]
        public void ResolveInf_StaysInFolder()
        {
            Assert.Equal(Path.Combine(_folder, "drivers", "hp", "hp.inf"), ConnectionFileService.ResolveInf(_folder, @"drivers\hp\hp.inf"));
            Assert.Null(ConnectionFileService.ResolveInf(_folder, @"C:\Windows\inf\x.inf"));
        }

        [Fact]
        public void ChooseAddress_PrefersNameThenMatchingIp()
        {
            var probe = new FakeHosts();
            probe.Names["KETOAN-PC"] = new List<string> { "192.168.1.20" };
            probe.Open.Add("KETOAN-PC");
            Assert.Equal("KETOAN-PC", ConnectionFileService.ChooseAddress(SampleFile(), probe, _ => { }));

            probe.Open.Clear();
            Assert.Null(ConnectionFileService.ChooseAddress(SampleFile(), probe, _ => { }));

            probe.Open.Add("192.168.1.10");
            probe.Macs["192.168.1.10"] = "AA-BB-CC-DD-EE-FF";
            Assert.Equal("192.168.1.10", ConnectionFileService.ChooseAddress(SampleFile(), probe, _ => { }));
        }

        [Fact]
        public void ChooseAddress_SkipsPublicNameAndOtherMachine()
        {
            var probe = new FakeHosts();
            probe.Names["KETOAN-PC"] = new List<string> { "93.184.216.34" };
            probe.Open.Add("KETOAN-PC");
            probe.Open.Add("192.168.1.10");
            probe.ComputerNames["192.168.1.10"] = "OTHER-PC";
            Assert.Null(ConnectionFileService.ChooseAddress(SampleFile(), probe, _ => { }));
        }

        [Theory]
        [InlineData(",,HOST,HP LaserJet", @"\\HOST\HP LaserJet")]
        [InlineData(",,HOST,a,b", @"\\HOST\a,b")]
        [InlineData("Microsoft Print to PDF", null)]
        [InlineData(null, null)]
        public void ConnectionKey_IsParsed(string key, string expected)
        {
            Assert.Equal(expected, DesktopUserService.ParseConnectionKey(key));
        }
        #endregion

        #region Moved hosts
        private HostRelocationService Relocation(FakeHosts probe, out HostIdentityService identity)
        {
            identity = new HostIdentityService(new AppDataStore(_folder));
            return new HostRelocationService(probe, identity, null, null);
        }

        private static PrinterAddress SmbPrinter(string address)
        {
            return new PrinterAddress { PrinterName = @"\\" + address + @"\HP", Kind = PrinterAddressKind.Smb, Address = address, ShareName = "HP", TcpPort = 445 };
        }

        [Fact]
        public void Classify_RecognisesEachKind()
        {
            var ports = new Dictionary<string, KeyValuePair<string, int>> { { "IP_192.168.1.9", new KeyValuePair<string, int>("192.168.1.9", 9100) } };
            Assert.Equal(PrinterAddressKind.Smb, HostRelocationService.Classify(@"\\192.168.1.5\HP", "USB001", ports).Kind);
            var local = HostRelocationService.Classify("HP", @"\\192.168.1.5\HP", ports);
            Assert.Equal(PrinterAddressKind.LocalPort, local.Kind);
            Assert.Equal("192.168.1.5", local.Address);
            Assert.Equal(9100, HostRelocationService.Classify("HP", "IP_192.168.1.9", ports).TcpPort);
            Assert.Null(HostRelocationService.Classify("HP", "USB001", ports));
        }

        [Fact]
        public void Check_NameNeedsNoProbe()
        {
            HostIdentityService identity;
            Assert.Equal(CheckStatus.Ok, Relocation(new FakeHosts(), out identity).Check(SmbPrinter("KETOAN-PC")).Status);
        }

        [Fact]
        public void Check_FindsKnownHostAtNewIp()
        {
            var probe = new FakeHosts();
            HostIdentityService identity;
            var service = Relocation(probe, out identity);
            probe.Open.Add("192.168.1.5");
            probe.Macs["192.168.1.5"] = "AA";
            Assert.Equal(CheckStatus.Ok, service.Check(SmbPrinter("192.168.1.5")).Status);

            probe.Open.Clear();
            probe.Open.Add("192.168.1.77");
            probe.Macs["192.168.1.77"] = "AA";
            var item = service.Check(SmbPrinter("192.168.1.5"));
            Assert.Equal(CheckStatus.Error, item.Status);
            Assert.Equal("192.168.1.77", item.NewAddress);
        }

        [Fact]
        public void Check_NoticesAnotherMachineOnTheOldIp()
        {
            var probe = new FakeHosts();
            HostIdentityService identity;
            var service = Relocation(probe, out identity);
            identity.Remember("KETOAN-PC", "192.168.1.5", "AA");
            probe.Open.Add("192.168.1.5");
            probe.ComputerNames["192.168.1.5"] = "OTHER-PC";
            Assert.Equal(CheckStatus.Warning, service.Check(SmbPrinter("192.168.1.5")).Status);

            probe.Names["KETOAN-PC"] = new List<string> { "192.168.1.8" };
            probe.Open.Add("192.168.1.8");
            Assert.Equal("KETOAN-PC", service.Check(SmbPrinter("192.168.1.5")).NewAddress);
        }

        [Fact]
        public void Check_UnknownHost_OnlySuggestsAUniqueShareMatch()
        {
            var probe = new FakeHosts();
            HostIdentityService identity;
            var service = Relocation(probe, out identity);
            probe.Open.Add("192.168.1.6");
            probe.Shares["192.168.1.6"] = new List<string> { "hp" };
            Assert.Equal("192.168.1.6", service.Check(SmbPrinter("192.168.1.5")).NewAddress);

            probe.Open.Add("192.168.1.7");
            probe.Shares["192.168.1.7"] = new List<string> { "HP" };
            var item = service.Check(SmbPrinter("192.168.1.5"));
            Assert.Equal(CheckStatus.Warning, item.Status);
            Assert.Null(item.NewAddress);
        }
        #endregion

        #region Host watch
        [Fact]
        public void WatchPolicy_WaitsRetriesAndGivesUpOnce()
        {
            var policy = new SpoolerWatchPolicy();
            var t = new DateTime(2026, 1, 1);
            Assert.Equal(WatchDecision.None, policy.Decide(t, false, false));
            var seen = new List<WatchDecision>();
            for (int s = 5; s <= 300; s += 5) seen.Add(policy.Decide(t.AddSeconds(s), false, false));
            Assert.Equal(3, seen.Count(d => d == WatchDecision.Restart));
            Assert.Equal(1, seen.Count(d => d == WatchDecision.GiveUp));
        }

        [Fact]
        public void WatchPolicy_LeavesAPlannedStopAlone()
        {
            var policy = new SpoolerWatchPolicy();
            var t = new DateTime(2026, 1, 1);
            for (int s = 0; s <= 120; s += 5) Assert.Equal(WatchDecision.None, policy.Decide(t.AddSeconds(s), false, true));
        }

        [Fact]
        public void StuckJobs_ReportsFirstJobOnce()
        {
            var tracker = new StuckJobTracker();
            var t = new DateTime(2026, 1, 1);
            var jobs = new[] { new PrintJobInfoModel { JobId = 1, PrinterName = "HP" }, new PrintJobInfoModel { JobId = 2, PrinterName = "HP" } };
            Assert.Empty(tracker.Update(t, jobs));
            Assert.Empty(tracker.Update(t.AddMinutes(2), jobs));
            Assert.Equal(1u, tracker.Update(t.AddMinutes(3), jobs).Single().JobId);
            Assert.Empty(tracker.Update(t.AddMinutes(9), jobs));
        }

        [Fact]
        public void StuckJobs_ProgressResetsTheClock()
        {
            var tracker = new StuckJobTracker();
            var t = new DateTime(2026, 1, 1);
            for (uint page = 0; page < 10; page++)
                Assert.Empty(tracker.Update(t.AddMinutes(page * 2), new[] { new PrintJobInfoModel { JobId = 1, PrinterName = "HP", PagesPrinted = page } }));
        }

        [Fact]
        public void TaskXml_EscapesThePath()
        {
            string xml = HostWatchService.BuildTaskXml(@"C:\A & B\app.exe");
            var doc = XDocument.Parse(xml.Substring(xml.IndexOf("<Task", StringComparison.Ordinal)));
            Assert.Equal(@"C:\A & B\app.exe", doc.Descendants().Single(e => e.Name.LocalName == "Command").Value);
        }
        #endregion

        #region Symptoms
        private class FakeSymptoms : ISymptomProbe
        {
            public bool Spooler = true;
            public bool Port = true;
            public bool Saved = true;
            public int Login;
            public int Open;
            public int ShareError;
            public List<string> Shares = new List<string> { "HP" };
            public List<PrinterInfoModel> Printers = new List<PrinterInfoModel>();
            public List<PrintJobInfoModel> Jobs = new List<PrintJobInfoModel>();

            public bool IsSpoolerRunning() { return Spooler; }
            public List<string> Resolve(string host) { return new List<string> { "192.168.1.5" }; }
            public bool IsPortOpen(string host, int port) { return Port; }
            public bool HasSavedCredential(string host) { return Saved; }
            public int TryLogin(string host) { return Login; }
            public List<string> ListShares(string host, out int error) { error = ShareError; return Shares; }
            public int OpenPrinter(string name) { return Open; }
            public List<PrinterInfoModel> ListPrinters() { return Printers; }
            public List<PrintJobInfoModel> ListJobs(string printerName) { return Jobs; }
            public bool HasDriver(string driverName, out int error) { error = 0; return true; }
            public PrinterAddress GetAddress(PrinterInfoModel printer) { return null; }
            public string Default;
            public long FreeMb = 50000;
            public List<string> Drivers = new List<string>();
            public List<SpoolerCrash> Crashes = new List<SpoolerCrash>();
            public List<string> Broken = new List<string>();
            public int CountDuplicateSidEvents() { return 0; }
            public string GetDefaultPrinter() { return Default; }
            public bool IsThisComputer(string host) { return PrinterLocator.IsThisComputer(host, "KETOAN", () => new[] { "192.168.1.9" }); }
            public List<string> ListDrivers() { return Drivers; }
            public SpoolDisk GetSpoolDisk() { return new SpoolDisk { Drive = "C:", FreeBytes = FreeMb * 1024 * 1024 }; }
            public List<SpoolerCrash> ListSpoolerCrashes() { return Crashes; }
            public List<string> ListBrokenSpoolerDependencies() { return Broken; }
        }

        private static SymptomWizardService Wizard(FakeSymptoms probe, ShareConditionTests.FakePc pc = null)
        {
            return new SymptomWizardService(probe, new ShareConditionService(pc ?? new ShareConditionTests.FakePc(), probe));
        }

        private static SymptomStep Last(FakeSymptoms probe, SymptomId symptom, string target = @"\\HOST\HP")
        {
            return Wizard(probe).Run(symptom, target).Last();
        }

        [Fact]
        public void Symptoms_StopAtTheFirstCause()
        {
            var steps = Wizard(new FakeSymptoms { Spooler = false, Port = false }).Run(SymptomId.PrinterNotFound, @"\\HOST\HP");
            Assert.Equal(SymptomFix.StartSpooler, steps.Single().Fix);
        }

        [Fact]
        public void Symptoms_PrinterNotFound()
        {
            Assert.Equal(SymptomFix.ConnectPrinter, Last(new FakeSymptoms(), SymptomId.PrinterNotFound).Fix);
            Assert.Contains("Canon", Last(new FakeSymptoms { Shares = { "Canon" } }, SymptomId.PrinterNotFound, @"\\HOST\X").Finding);
            Assert.True(Last(new FakeSymptoms { Port = false }, SymptomId.PrinterNotFound).FixOnHost);
            Assert.Equal(SymptomFix.FindMovedHost, Last(new FakeSymptoms { Port = false }, SymptomId.PrinterNotFound, @"\\192.168.1.5\HP").Fix);
            Assert.Equal(CheckStatus.Error, Last(new FakeSymptoms(), SymptomId.PrinterNotFound, "").Status);
            Assert.Equal(SymptomFix.EnterCredential, Last(new FakeSymptoms { ShareError = 5 }, SymptomId.PrinterNotFound).Fix);
        }

        private static PrinterInfoModel Printer(string name, string port, string share = null)
        {
            return new PrinterInfoModel { Name = name, PortName = port, DriverName = name, IsShared = share != null, ShareName = share };
        }

        [Theory]
        [InlineData("Canon", PrinterPlace.ThisComputer, null, "Canon")]
        [InlineData("Brother", PrinterPlace.ThisComputer, null, "Brother")]
        [InlineData("Copied", PrinterPlace.OtherComputer, @"\\KHO\HP", "Copied")]
        [InlineData("Loop", PrinterPlace.ThisComputer, @"\\ketoan\LBP6030", "Canon")]
        [InlineData(@"\\KETOAN\LBP6030", PrinterPlace.ThisComputer, @"\\KETOAN\LBP6030", "Canon")]
        [InlineData(@"\\ketoan.congty.local\Canon", PrinterPlace.ThisComputer, @"\\ketoan.congty.local\Canon", "Canon")]
        [InlineData(@"\\192.168.1.9\LBP6030", PrinterPlace.ThisComputer, @"\\192.168.1.9\LBP6030", "Canon")]
        [InlineData(@"\\127.0.0.1\X", PrinterPlace.ThisComputer, @"\\127.0.0.1\X", null)]
        [InlineData(@"\\KETOAN2\LBP6030", PrinterPlace.OtherComputer, @"\\KETOAN2\LBP6030", null)]
        [InlineData(@"\\192.168.1.90", PrinterPlace.OtherComputer, @"\\192.168.1.90", null)]
        [InlineData("Unknown", PrinterPlace.Unknown, null, null)]
        [InlineData("", PrinterPlace.Unknown, null, null)]
        public void PrinterLocator_TellsThisPcFromOthers(string target, PrinterPlace place, string path, string printer)
        {
            var installed = new[] { Printer("Canon", "USB001", "LBP6030"), Printer("Brother", "IP_192.168.1.50"), Printer("Copied", @"\\KHO\HP"), Printer("Loop", @"\\ketoan\LBP6030") };
            var found = PrinterLocator.Locate(target, installed, new FakeSymptoms().IsThisComputer);
            Assert.Equal(place, found.Place);
            Assert.Equal(path, found.HostPath);
            Assert.Equal(printer, found.Printer == null ? null : found.Printer.Name);
        }

        [Theory]
        [InlineData(SymptomId.PrinterNotFound)]
        [InlineData(SymptomId.PasswordLoop)]
        public void Symptoms_PrinterOfThisPc_IsCheckedAsTheHost(SymptomId symptom)
        {
            // Nothing on the network may be asked: this PC would only answer itself.
            var probe = new FakeSymptoms { Port = false, Login = 1326, ShareError = 5, Printers = { Printer("Canon", "USB001") } };
            Assert.Equal(SymptomFix.OpenPrinterShares, Last(probe, symptom, "Canon").Fix);

            probe.Printers[0] = Printer("Canon", "USB001", "LBP6030");
            var pc = new ShareConditionTests.FakePc { Printers = new List<SharedPrinterInfo> { new SharedPrinterInfo { Name = "Canon", EveryoneCanPrint = true } } };
            var steps = Wizard(probe, pc).Run(symptom, "Canon");
            Assert.DoesNotContain(steps, s => s.Status == CheckStatus.Error);
            Assert.Contains(Environment.MachineName + @"\LBP6030", steps.Last().Advice);

            pc.Printers[0].EveryoneCanPrint = false;
            Assert.Contains(Wizard(probe, pc).Run(symptom, "Canon"), s => s.Title == "Quyền in" && s.Fix == SymptomFix.FixShareCondition);
            pc.Printers[0].AllowedAccounts.Add("in");
            Assert.Contains(Wizard(probe, pc).Run(symptom, "Canon"), s => s.Title == "Quyền in" && s.Status == CheckStatus.Ok && s.Finding.Contains("in."));

            pc.Stopped.Add("LanmanServer");
            var stopped = Wizard(probe, pc).Run(symptom, @"\\KETOAN\LBP6030").Last();
            Assert.Equal(ShareFix.StartServer, stopped.Condition.Fix);
            Assert.Equal("Bật dịch vụ", stopped.FixText);
        }

        [Fact]
        public void Symptoms_PrinterOfThisPc_FirewallAndMissingShare()
        {
            var probe = new FakeSymptoms { Printers = { Printer("Canon", "USB001", "LBP6030"), Printer("Microsoft Print to PDF", "PORTPROMPT:") } };
            var blocked = new ShareConditionTests.FakePc { Rules = new List<FirewallRuleInfo>() };
            Assert.Equal(ShareFix.OpenFirewall, Wizard(probe, blocked).Run(SymptomId.PrinterNotFound, "Canon").Last().Condition.Fix);
            Assert.Contains("LBP6030", Last(probe, SymptomId.PrinterNotFound, @"\\KETOAN\Cannon").Advice);
            Assert.Equal(SymptomFix.None, Last(probe, SymptomId.PrinterNotFound, "Microsoft Print to PDF").Fix);
            // Adding a printer of this PC to this PC makes no sense.
            Assert.Equal(SymptomFix.PrintTestPage, Last(probe, SymptomId.NotPrinting, @"\\KETOAN\LBP6030").Fix);
            Assert.Equal(SymptomFix.None, Last(probe, SymptomId.NotPrinting, @"\\KETOAN\Cannon").Fix);
        }

        [Fact]
        public void Symptoms_PrinterThroughLocalPort_ChecksTheHostBehindIt()
        {
            var probe = new FakeSymptoms { Login = 1326, Printers = { Printer("Canon", @"\\KHO\HP") } };
            Assert.Equal(CheckStatus.Ok, Last(probe, SymptomId.PrinterNotFound, "Canon").Status);
            var step = Last(probe, SymptomId.PasswordLoop, "Canon");
            Assert.Equal(SymptomFix.EnterCredential, step.Fix);
            Assert.Equal(@"\\KHO\HP", step.HostPath);
        }

        [Fact]
        public void Symptoms_PasswordLoop()
        {
            Assert.Equal(SymptomFix.EnterCredential, Last(new FakeSymptoms { Login = 1326 }, SymptomId.PasswordLoop).Fix);
            Assert.Equal(SymptomFix.DisconnectSession, Last(new FakeSymptoms { Login = 1219 }, SymptomId.PasswordLoop).Fix);
            var expired = Last(new FakeSymptoms { Login = 1330 }, SymptomId.PasswordLoop);
            Assert.True(expired.FixOnHost);
            Assert.Equal(SymptomFix.None, expired.Fix);
            Assert.True(Last(new FakeSymptoms { Open = 5 }, SymptomId.PasswordLoop).FixOnHost);
        }

        [Fact]
        public void Symptoms_NotPrinting()
        {
            var printer = new PrinterInfoModel { Name = @"\\HOST\HP", DriverName = "HP" };
            var probe = new FakeSymptoms { Printers = { printer } };
            Assert.Equal(SymptomFix.PrintTestPage, Last(probe, SymptomId.NotPrinting).Fix);
            probe.Jobs.Add(new PrintJobInfoModel { JobId = 1, DocumentName = "a", IsSuspectedStuck = true });
            Assert.Equal(SymptomFix.ClearPrinterJobs, Last(probe, SymptomId.NotPrinting).Fix);
            printer.StatusCode = 1;
            Assert.Equal(SymptomFix.ResumePrinter, Last(probe, SymptomId.NotPrinting).Fix);
            printer.IsWorkOffline = true;
            Assert.Equal(SymptomFix.SetPrinterOnline, Last(probe, SymptomId.NotPrinting).Fix);
        }

        [Theory]
        [InlineData(0x40u, 100u, true, false)] // Out of paper
        [InlineData(0x42u, 100u, true, false)] // Error because it is out of paper
        [InlineData(0x20u, 100u, true, false)] // Printer off
        [InlineData(0x28u, 0u, true, false)] // Still spooling to a printer that is off
        [InlineData(0x2u, 100u, false, true)]
        [InlineData(0x8u, 0u, false, true)]
        [InlineData(0x8u, 100u, false, false)]
        [InlineData(0x0u, 100u, false, false)]
        public void Jobs_WaitingForThePrinter_AreNotStuck(uint status, uint size, bool waiting, bool stuck)
        {
            Assert.Equal(waiting, WinSpoolNative.IsWaitingForPrinter(status));
            Assert.Equal(stuck, WinSpoolNative.IsStuck(status, size));
        }

        [Fact]
        public void Symptoms_NeverSuggestDeletingJobsThatWaitForThePrinter()
        {
            var printer = new PrinterInfoModel { Name = "HP", DriverName = "HP" };
            var probe = new FakeSymptoms { Printers = { printer } };
            probe.Jobs.Add(new PrintJobInfoModel { JobId = 1, DocumentName = "a", IsWaitingForPrinter = true });
            probe.Jobs.Add(new PrintJobInfoModel { JobId = 2, DocumentName = "b", IsSuspectedStuck = true });
            var step = Last(probe, SymptomId.NotPrinting, "HP");
            Assert.Equal(CheckStatus.Error, step.Status);
            Assert.Equal(SymptomFix.None, step.Fix);
            foreach (uint status in new uint[] { 0x8, 0x10, 0x40000, 0x400000 })
            {
                printer.StatusCode = status;
                Assert.Equal(SymptomFix.None, Last(probe, SymptomId.NotPrinting, "HP").Fix);
            }
        }

        [Fact]
        public void Symptoms_DiskAndDefaultPrinter()
        {
            var probe = new FakeSymptoms { Printers = { new PrinterInfoModel { Name = "HP", DriverName = "HP" } }, Default = "PDF", FreeMb = 500 };
            var fixes = Wizard(probe).Run(SymptomId.NotPrinting, "HP").Select(s => s.Fix).ToList();
            Assert.Contains(SymptomFix.SetDefaultPrinter, fixes);
            Assert.Contains(SymptomFix.CleanDisk, fixes);
            Assert.Contains(SymptomFix.PrintTestPage, fixes);
            probe.FreeMb = 10;
            probe.Default = "hp";
            Assert.Equal(SymptomFix.CleanDisk, Last(probe, SymptomId.NotPrinting, "HP").Fix);
            Assert.DoesNotContain(Wizard(probe).Run(SymptomId.NotPrinting, "HP"), s => s.Fix == SymptomFix.SetDefaultPrinter);
        }

        [Fact]
        public void Symptoms_WrongOutput()
        {
            var printer = new PrinterInfoModel { Name = "Canon LBP2900", DriverName = "Microsoft IPP Class Driver", PortName = "USB001" };
            var probe = new FakeSymptoms { Printers = { printer } };
            Func<SymptomStep> driver = () => Wizard(probe).Run(SymptomId.WrongOutput, "Canon LBP2900").Single(s => s.Title == "Loại driver");
            Assert.Equal(SymptomFix.OpenDriverPage, driver().Fix);
            probe.Drivers.AddRange(new[] { "Microsoft IPP Class Driver", "Canon LBP29000", "Canon LBP2900 CAPT" });
            Assert.Equal(SymptomFix.SwitchDriver, driver().Fix);
            Assert.Equal("Canon LBP2900 CAPT", driver().DriverName);
            printer.PortName = "WSD-1234"; // Takes only the driver Windows chose.
            Assert.Equal(SymptomFix.OpenDriverPage, driver().Fix);
            printer.IsNetwork = true;
            Assert.True(driver().FixOnHost);
            printer.DriverName = "Canon LBP2900 CAPT";
            Assert.Equal(CheckStatus.Ok, driver().Status);
            Assert.Contains(Wizard(probe).Run(SymptomId.WrongOutput, "Canon LBP2900"), s => s.Fix == SymptomFix.OpenGuides);
        }

        [Fact]
        public void Symptoms_SlowPrinting()
        {
            var printer = new PrinterInfoModel { Name = "HP", DriverName = "HP", UsesAdvancedPrinting = true };
            var probe = new FakeSymptoms { Printers = { printer } };
            Assert.Contains(Wizard(probe).Run(SymptomId.SlowPrinting, "HP"), s => s.Fix == SymptomFix.DisableAdvancedPrinting);
            printer.IsNetwork = true; // The setting belongs to the host.
            Assert.DoesNotContain(Wizard(probe).Run(SymptomId.SlowPrinting, "HP"), s => s.Fix == SymptomFix.DisableAdvancedPrinting);
        }

        [Fact]
        public void SpoolerCrashes_NameTheDriver()
        {
            var time = new DateTime(2026, 12, 24);
            var crash = SpoolerCrashService.Parse(time, new[] { "spoolsv.exe", "10.0", "x", "hpcdmc64.dll", "1" });
            Assert.Equal("hpcdmc64.dll", crash.Module);
            Assert.Null(SpoolerCrashService.Parse(time, new[] { "winword.exe", "10.0", "x", "hpcdmc64.dll" }));
            var files = new Dictionary<string, List<string>> { { "Canon", new List<string> { "a.dll" } }, { "HP Universal", new List<string> { "HPCDMC64.DLL" } } };
            Assert.Equal("HP Universal", SpoolerCrashService.FindDriver(crash.Module, files));
            Assert.Null(SpoolerCrashService.FindDriver("ntdll.dll", files));

            var probe = new FakeSymptoms { Spooler = false, Crashes = { crash } };
            Assert.Single(Wizard(probe).Run(SymptomId.NotPrinting, "HP")); // One crash can be chance.
            probe.Crashes.Add(crash);
            crash.DriverName = "HP Universal";
            probe.Broken.Add("LexBceS");
            var steps = Wizard(probe).Run(SymptomId.NotPrinting, "HP");
            Assert.Contains("HP Universal", steps[0].Finding);
            Assert.Equal(SymptomFix.RepairSpoolerDependencies, steps[1].Fix);
        }
        #endregion

        #region Windows updates
        private static InstalledUpdateItem Update(string kb, string date, string title = "Security Update")
        {
            return new InstalledUpdateItem { Kb = kb, Title = title, InstalledOn = DateTime.Parse(date) };
        }

        [Fact]
        public void Updates_AreRated()
        {
            var updates = new List<InstalledUpdateItem> { Update("KB5132061", "2026-11-12"), Update("KB1111111", "2026-11-20"), Update("KB2222222", "2026-10-01") };
            WindowsUpdateService.Rate(updates, new DateTime(2026, 11, 22));
            Assert.Equal(new[] { UpdateRelevance.KnownIssue, UpdateRelevance.NearFailure, UpdateRelevance.None }, updates.Select(u => u.Relevance));

            updates.Add(Update("KB5135566", "2026-11-25"));
            WindowsUpdateService.Rate(updates, null);
            Assert.All(updates, u => Assert.Equal(UpdateRelevance.None, u.Relevance));
        }

        [Fact]
        public void Updates_AreMergedByKb()
        {
            var merged = WindowsUpdateService.Merge(new[] { Update("KB1", "2026-01-02", "x"), Update("KB1", "2026-01-03", "long title"), Update(null, "2026-01-01", "Driver") });
            Assert.Equal(new[] { "long title", "Driver" }, merged.Select(u => u.Title));
        }

        [Fact]
        public void HotfixDates_AreParsed()
        {
            Assert.Equal(new DateTime(2026, 11, 12), WindowsUpdateService.ParseHotfixDate("11/12/2026"));
            Assert.Equal(2009, WindowsUpdateService.ParseHotfixDate("01ca03e4a7f8c000").Value.Year);
            Assert.Null(WindowsUpdateService.ParseHotfixDate(""));
        }
        #endregion

        [Theory]
        [InlineData(@"C:\Windows\System32\hp.dll", "hp.dll")]
        [InlineData("hp.dll", "hp.dll")]
        [InlineData("<none>|", "<none>|")]
        public void FileName_AcceptsNamesThatWindowsPathsRefuse(string path, string expected)
        {
            Assert.Equal(expected, SpoolerCrashService.FileName(path));
        }
    }
}
