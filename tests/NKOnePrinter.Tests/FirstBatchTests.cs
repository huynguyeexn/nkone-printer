using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    /// <summary>Backups per PC, the log file, test pages, sharing printers, and going back to Windows defaults.</summary>
    public class FirstBatchTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "nkone_" + Guid.NewGuid().ToString("N"));

        public FirstBatchTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { Directory.Delete(_dir, true); }

        private class MemoryRegistry : IRegistryProvider
        {
            public readonly Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public bool KeyExists(string path) { return true; }
            public object GetValue(string path, string name) { object v; return Values.TryGetValue(path + "::" + name, out v) ? v : null; }
            public void SetStringValue(string path, string name, string value) { Values[path + "::" + name] = value; }
            public void SetDwordValue(string path, string name, int value) { Values[path + "::" + name] = value; }
            public void EnsureKey(string path) { }
            public void DeleteValueIfExists(string path, string name) { Values.Remove(path + "::" + name); }
        }

        #region Backups
        [Fact]
        public void Backups_NameTheirPc_AndNeverShareAFile()
        {
            var service = new RegistryBackupService(_dir, new MemoryRegistry(), Path.Combine(_dir, "none"));
            var made = Enumerable.Range(0, 3).Select(i => service.CreateBackup("lần " + i)).ToList();

            Assert.Equal(3, made.Select(b => b.FilePath).Distinct().Count());
            var listed = service.ListBackups();
            Assert.Equal(new[] { "lần 2", "lần 1", "lần 0" }, listed.Select(b => b.Reason));
            Assert.All(listed, b => Assert.Equal(Environment.MachineName, b.MachineName));
            Assert.All(listed, b => Assert.True(Math.Abs((b.Timestamp - DateTime.Now).TotalMinutes) < 5, "The time is not local time."));
        }

        [Fact]
        public void Backups_OfAnotherPc_AreRefused()
        {
            string file = Path.Combine(_dir, "x.reg");
            File.WriteAllText(file, "Windows Registry Editor Version 5.00");
            var service = new RegistryBackupService(_dir, new MemoryRegistry());
            var res = service.RestoreBackup(new BackupRecord { FilePath = file, MachineName = "MAY-KHAC-1" });
            Assert.False(res.Success);
            Assert.Contains("MAY-KHAC-1", res.Message);
        }

        [Fact]
        public void Backups_LeftNextToTheExe_AreFoundAndMarkedAsUnknown()
        {
            string old = Path.Combine(_dir, "usb");
            Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old, "a.reg"), "x");
            // The drive letter was another one then, and the second file is gone.
            File.WriteAllText(Path.Combine(old, "backups.json"), "[{\"Id\":\"a\",\"Reason\":\"cũ\",\"FilePath\":\"" + (Path.DirectorySeparatorChar == '/' ? "/mnt/a.reg" : "Z:\\\\backups\\\\a.reg") + "\"},{\"Id\":\"b\",\"FilePath\":\"b.reg\"}]");
            var service = new RegistryBackupService(_dir, new MemoryRegistry(), old);

            var found = Assert.Single(service.ListBackups());
            Assert.True(found.IsFromUnknownMachine);
            Assert.False(found.IsFromOtherMachine);
            Assert.Equal(Path.Combine(old, "a.reg"), found.FilePath);

            service.CreateBackup("mới");
            Assert.Equal(new[] { "mới", "cũ" }, service.ListBackups().Select(b => b.Reason));
        }
        #endregion

        [Fact]
        public void FileLog_WritesOneFileADay_AndDropsOldOnes()
        {
            var log = new FileLog(Path.Combine(_dir, "logs"));
            log.Write("một");
            log.WriteLine("hai");
            string today = log.PathFor(DateTime.Now);
            Assert.Equal(2, File.ReadAllLines(today).Length);

            string old = log.PathFor(DateTime.Now.AddDays(-40));
            string foreign = Path.Combine(log.Folder, "khac.txt");
            foreach (string f in new[] { old, foreign })
            {
                File.WriteAllText(f, "x");
                File.SetLastWriteTime(f, DateTime.Now.AddDays(-40));
            }
            log.DeleteOld(DateTime.Now);
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(foreign));
            Assert.True(File.Exists(today));

            // A folder that cannot be made must not stop the app.
            string blocker = Path.Combine(_dir, "file");
            File.WriteAllText(blocker, "x");
            new FileLog(Path.Combine(blocker, "logs")).Write("ba");
        }

        [Fact]
        public void SampleProfiles_KeepTheListThatWasThere()
        {
            string file = Path.Combine(_dir, "printers.json");
            var service = new PrinterProfileService(null, null);
            Assert.False(service.HasProfiles(file));
            Assert.True(service.ReplaceWithSample(file).Success);
            Assert.Single(Directory.GetFiles(_dir));

            File.WriteAllText(file, "[]");
            Assert.True(service.HasProfiles(file));
            Assert.True(service.ReplaceWithSample(file).Success);
            Assert.Equal(3, service.LoadProfiles(file).Count);
            string kept = Assert.Single(Directory.GetFiles(_dir, "printers_cu_*.json"));
            Assert.Equal("[]", File.ReadAllText(kept));
        }

        [Fact]
        public void TestPrint_SaysOnlyWhatWasSeen()
        {
            Func<Action<TestPrintObservation>, OperationResult> say = set =>
            {
                var seen = new TestPrintObservation { PrinterName = "HP", CommandEnded = true, LastStatus = "hết giấy" };
                set(seen);
                return TestPrintService.Describe(seen);
            };
            Assert.Contains("gửi xong", say(s => s.SeenInQueue = true).Message);
            Assert.Contains("không kịp thấy", say(s => { }).Message);
            Assert.Contains("vẫn đang in", say(s => s.SeenInQueue = s.StillInQueue = true).Message);
            Assert.Contains("Chưa thấy lệnh in trên Host", say(s => { s.SeenInQueue = true; s.SeenOnHost = false; }).Message);

            var stuck = say(s => s.SeenInQueue = s.StillInQueue = s.IsStuck = true);
            Assert.False(stuck.Success);
            Assert.Contains("bị kẹt", stuck.Message);
            var waiting = say(s => s.SeenInQueue = s.StillInQueue = s.IsWaitingForPrinter = true);
            Assert.False(waiting.Success);
            Assert.Contains("hết giấy", waiting.Message);
            Assert.False(say(s => s.CommandEnded = false).Success);
            Assert.Equal(1801, say(s => s.OpenError = 1801).Win32ErrorCode);
        }

        [Fact]
        public void Firewall_LooksAtTheNetworksInUse()
        {
            Func<int, List<int>> profiles = category => FirewallService.ProfilesOf(new[] { new NetworkInfo { Category = category } });
            Assert.Equal(new[] { FirewallService.PublicProfile, FirewallService.PrivateProfile }, profiles(NetworkInfo.Public));
            Assert.Equal(new[] { FirewallService.PrivateProfile }, profiles(NetworkInfo.Private));
            Assert.Equal(new[] { FirewallService.DomainProfile }, profiles(NetworkInfo.Domain));
        }

        #region Sharing printers
        [Fact]
        public void SavedUsers_BelongToTheHost()
        {
            Func<string, string, string, CredentialInfo> saved = (target, user, type) => new CredentialInfo { TargetName = target, UserName = user, CredentialType = type };
            var all = new[]
            {
                saved("KETOAN", @"KETOAN\mayin", CredentialService.DomainType),
                saved("Domain:target=ketoan", @"ketoan\MAYIN", CredentialService.DomainType),
                saved("KHO", "kho", CredentialService.DomainType),
                saved("git:https://github.com", "someone", "Generic")
            };
            Assert.Equal(new[] { @"KETOAN\mayin" }, CredentialService.UsersFor(all, @"\\KETOAN"));
            Assert.Equal(new[] { @"KETOAN\mayin", "kho" }, CredentialService.UsersFor(all, null));
        }

        [Fact]
        public void KnownErrors_FindThemselves()
        {
            Assert.All(ErrorCodeCatalog.All, e => Assert.Same(e, ErrorCodeCatalog.Search(e.HexCode)));
        }

        [Theory]
        [InlineData("guest", true)]
        [InlineData(" Guest ", true)]
        [InlineData("mayin", false)]
        [InlineData(null, false)]
        public void Guest_IsRecognized(string user, bool expected)
        {
            Assert.Equal(expected, CredentialService.IsGuest(user));
        }

        [Theory]
        [InlineData("Canon LBP2900", "Canon LBP2900", "LBP2900|Canon-LBP2900")]
        [InlineData("Máy in Kế toán (Đen trắng)", "Brother HL-L2366DW", "HL-L2366DW|May-in-Ke-toan-Den-trang|Brother-HL-L2366DW")]
        [InlineData("佳能", "", "")]
        public void ShareNames_AreShortAndPlain(string printer, string driver, string expected)
        {
            var names = PrinterSharingService.SuggestShareNames(printer, driver, new string[0]);
            Assert.Equal(expected, string.Join("|", names));
            Assert.All(names, n => Assert.Null(PrinterSharingService.ValidateShareName(n, new string[0])));
        }

        [Fact]
        public void ShareNames_AvoidNamesInUse()
        {
            Assert.Equal("LBP2900-2", PrinterSharingService.SuggestShareNames("Canon LBP2900", null, new[] { "lbp2900" })[0]);
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("HP/1", false)]
        [InlineData("print$", false)]
        [InlineData("canon", false)]
        [InlineData("Canon LBP2900", true)]
        [InlineData("Máy in", true)]
        public void ShareName_Validation(string name, bool valid)
        {
            Assert.Equal(valid, PrinterSharingService.ValidateShareName(name, new[] { "Canon" }) == null);
        }

        [Fact]
        public void PrintPermission_IsAdded_AndTheRestStays()
        {
            var account = new SecurityIdentifier("S-1-5-21-1-2-3-1005");
            var other = new SecurityIdentifier("S-1-5-21-1-2-3-1009");
            // Administrators only, one denied account, and an earlier Deny for this account.
            var before = new RawSecurityDescriptor("D:(D;;SWRC;;;" + other + ")(D;;SWRC;;;" + account + ")(A;;LCSWSDRCWDWO;;;BA)(A;OIIO;GA;;;CO)");
            Assert.False(PrinterPermissionService.Allows(before, account));

            var after = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, null, null, null, PrinterPermissionService.WithPrintAccess(before.DiscretionaryAcl, account));
            Assert.True(PrinterPermissionService.Allows(after, account));
            Assert.False(PrinterPermissionService.Allows(after, other));
            Assert.False(PrinterPermissionService.AllowsEveryone(after));

            var aces = after.DiscretionaryAcl.Cast<CommonAce>().ToList();
            Assert.Equal(4, aces.Count);
            Assert.True(aces[0].AceQualifier == AceQualifier.AccessDenied && aces[0].SecurityIdentifier == other);
            Assert.True(aces[1].SecurityIdentifier == account && aces[1].AccessMask == 0x20008);

            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            var open = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, null, null, null, PrinterPermissionService.WithPrintAccess(before.DiscretionaryAcl, everyone));
            Assert.True(PrinterPermissionService.AllowsEveryone(open));
        }

        [Fact]
        public void PrinterRow_WarnsOnlyWhenNoShareAccountMayPrint()
        {
            var row = new LocalPrinterShare { PrinterName = "HP", ShareName = "HP", IsShared = true, EveryoneCanPrint = false };
            Assert.Equal(CheckStatus.Warning, row.Status);
            row.AllowedAccounts.Add("mayin");
            Assert.Equal(CheckStatus.Ok, row.Status);
            Assert.True(row.IsRestricted);
            Assert.True(PrinterSharingService.IsVirtual("PORTPROMPT:", "Microsoft Print To PDF"));
            Assert.False(PrinterSharingService.IsVirtual("USB001", "Canon LBP2900"));
        }
        #endregion

        #region Windows defaults
        [Fact]
        public void EveryOptionalSetting_CanGoBackToTheWindowsDefault()
        {
            var registry = new MemoryRegistry();
            var audit = new RegistryAuditService(registry);
            var optional = audit.AuditAll().Where(i => i.IsOptional).ToList();
            Assert.Equal(6, optional.Count);
            foreach (var item in optional)
            {
                Assert.False(item.IsTurnedOn);
                Assert.True(audit.ApplyPreset(item.OfferedPreset, false).Success);
                var on = audit.AuditAll().Single(i => i.Id == item.Id);
                Assert.True(on.IsTurnedOn);
                Assert.Equal("Về mặc định", on.FixText);
                Assert.False(on.IsRisky);
                Assert.True(FixPresetCatalog.IsUndo(on.OfferedPreset));
                Assert.True(audit.ApplyPreset(on.OfferedPreset, false).Success);
                Assert.Empty(registry.Values);
            }
        }
        #endregion
    }
}
