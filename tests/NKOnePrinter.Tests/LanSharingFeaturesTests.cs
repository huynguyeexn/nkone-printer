using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class LanSharingFeaturesTests
    {
        private const string SidA = "S-1-5-21-1-2-3";
        private const string SidB = "S-1-5-21-4-5-6";

        private class SingleValueRegistry : IRegistryProvider
        {
            private readonly string _existing;
            public SingleValueRegistry(string existingValueName) { _existing = existingValueName; }
            public bool KeyExists(string path) { return true; }
            public object GetValue(string path, string name) { return name == _existing ? (object)1 : null; }
            public void SetStringValue(string path, string name, string value) { throw new NotSupportedException(); }
            public void SetDwordValue(string path, string name, int value) { throw new NotSupportedException(); }
            public void EnsureKey(string path) { throw new NotSupportedException(); }
            public void DeleteValueIfExists(string path, string name) { throw new NotSupportedException(); }
        }

        [Fact]
        public void Backup_MarksOnlyMissingValuesForDeletion()
        {
            string section = RegistryBackupService.BuildAbsentValueSection(
                new SingleValueRegistry("AllowInsecureGuestAuth"), RegistryAuditService.ManagedValues);

            Assert.Contains(@"[HKEY_LOCAL_MACHINE\" + RegistryAuditService.KeyControlPrint + "]", section);
            Assert.Contains("\"RpcAuthnLevelPrivacyEnabled\"=-", section);
            Assert.Contains("\"RequireSecuritySignature\"=-", section);
            Assert.DoesNotContain("AllowInsecureGuestAuth", section);
        }

        [Fact]
        public void Rollback_ReportsOnlyManagedValuesThatDiffer()
        {
            var reg = new SingleValueRegistry("RpcAuthnLevelPrivacyEnabled");
            string section = "[HKEY_LOCAL_MACHINE\\" + RegistryAuditService.KeyControlPrint + "]\r\n\"Other\"=dword:00000009\r\n";

            Assert.Empty(RegistryBackupService.FindUnrestoredValues(section + "\"RpcAuthnLevelPrivacyEnabled\"=dword:00000001\r\n", reg));
            Assert.Single(RegistryBackupService.FindUnrestoredValues(section + "\"RpcAuthnLevelPrivacyEnabled\"=dword:00000000\r\n", reg));
            Assert.Single(RegistryBackupService.FindUnrestoredValues(section + "\"RpcAuthnLevelPrivacyEnabled\"=-\r\n", reg));
        }

        private class RecordingRegistry : IRegistryProvider
        {
            public readonly HashSet<string> Written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool KeyExists(string path) { return false; }
            public object GetValue(string path, string name) { return null; }
            public void SetStringValue(string path, string name, string value) { Written.Add(path + "::" + name); }
            public void SetDwordValue(string path, string name, int value) { Written.Add(path + "::" + name); }
            public void EnsureKey(string path) { }
            public void DeleteValueIfExists(string path, string name) { }
        }

        [Fact]
        public void EveryValueAPresetWrites_IsCoveredByRollback()
        {
            var reg = new RecordingRegistry();
            var audit = new RegistryAuditService(reg);
            foreach (FixPresetId preset in Enum.GetValues(typeof(FixPresetId))) audit.ApplyPreset(preset, false);

            var managed = RegistryAuditService.ManagedValues.Select(v => v.Key + "::" + v.Value).ToList();
            Assert.NotEmpty(reg.Written);
            Assert.Empty(reg.Written.Except(managed, StringComparer.OrdinalIgnoreCase));
        }

        [Theory]
        [InlineData(SidA, 26100, "HOST", SidB, 26100, CheckStatus.Ok)]
        [InlineData(SidA, 26100, "HOST", SidA, 19045, CheckStatus.Error)]
        [InlineData(SidA, 19045, "HOST", SidA, 26200, CheckStatus.Error)]
        [InlineData(SidA, 19045, "HOST", SidA, 22631, CheckStatus.Warning)]
        [InlineData(SidA, 26100, "CLIENT", SidA, 26100, CheckStatus.Skipped)]
        [InlineData(SidA, 26100, "HOST", null, 0, CheckStatus.Skipped)]
        [InlineData(null, 26100, "HOST", SidA, 26100, CheckStatus.Skipped)]
        public void MachineSid_Comparison(string clientSid, int clientBuild, string hostName, string hostSid, int hostBuild, CheckStatus expected)
        {
            var host = new HostSnapshot { MachineName = hostName, MachineSid = hostSid, OsBuild = hostBuild };
            Assert.Equal(expected, MachineSidService.Compare("CLIENT", clientSid, clientBuild, host).Status);
        }

        [Theory]
        [InlineData("mayin", "Kho-Giay-27", true)]
        [InlineData("", "Kho-Giay-27", false)]
        [InlineData("may/in", "Kho-Giay-27", false)]
        [InlineData("tentaikhoandaihon20kytu", "Kho-Giay-27", false)]
        [InlineData("HOST", "Kho-Giay-27", false)]
        [InlineData("mayin", "", true)]
        [InlineData("mayin", null, true)]
        [InlineData("", "", false)]
        [InlineData("mayin", "ngan", false)]
        [InlineData("mayin", "12345678", false)]
        [InlineData("mayin", "MayIn-2026", false)]
        public void ShareAccount_Validation(string user, string password, bool valid)
        {
            Assert.Equal(valid, ShareAccountService.Validate(user, password, "HOST") == null);
        }

        [Theory]
        [InlineData(0u, 600u, "Không khóa")]
        [InlineData(10u, 600u, "Sai 10 lần, khóa 10 phút")]
        [InlineData(5u, uint.MaxValue, "Sai 5 lần, khóa đến khi mở tay")]
        public void LockoutPolicy_SurvivesSaving_AndIsDescribed(uint threshold, uint duration, string expected)
        {
            var policy = new LockoutPolicy { Threshold = threshold, DurationSeconds = duration, WindowSeconds = 600 };
            var loaded = SimpleJson.Deserialize<LockoutPolicy>(SimpleJson.Serialize(policy, true));
            Assert.Equal(duration, loaded.DurationSeconds);
            Assert.Equal(expected, AccountLockoutService.Describe(loaded));
        }

        [Fact]
        public void WindowsTools_HideWhatThisPcCannotOpen()
        {
            var home = WindowsToolsService.Filter(f => f != "printmanagement.msc", true).Select(t => t.RequiredFile).ToList();
            Assert.DoesNotContain("lusrmgr.msc", home);
            Assert.DoesNotContain("printmanagement.msc", home);
            Assert.Contains("winver.exe", home);
            Assert.Contains("lusrmgr.msc", WindowsToolsService.Filter(f => true, false).Select(t => t.RequiredFile));
        }

        [Fact]
        public void Updater_ReplacesFile_InFolderWithVietnameseName()
        {
            string dir = Path.Combine(Path.GetTempPath(), "Máy in Kế toán ữ " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string src = Path.Combine(dir, "app.cmd.new");
                string dst = Path.Combine(dir, "app.cmd");
                string script = Path.Combine(dir, "updater.cmd");
                File.WriteAllText(src, "new");
                File.WriteAllText(dst, "old");
                // Leave out the relaunch: this test only covers the overwrite.
                File.WriteAllText(script, string.Join("\r\n", UpdateService.UpdaterScript
                    .Split(new[] { "\r\n" }, StringSplitOptions.None).Where(l => !l.StartsWith("start "))));

                var psi = new ProcessStartInfo("cmd.exe", "/c \"" + script + "\"") { UseShellExecute = false, CreateNoWindow = true };
                UpdateService.SetUpdaterVariables(psi, int.MaxValue, src, dst);
                using (var p = Process.Start(psi)) Assert.True(p.WaitForExit(20000));

                Assert.Equal("new", File.ReadAllText(dst));
                Assert.False(File.Exists(src));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
