using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class RegistryAuditServiceTests
    {
        private class FakeRegistryProvider : IRegistryProvider
        {
            private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            private static string MakeId(string path, string name)
            {
                return path + "::" + name;
            }

            public bool KeyExists(string hklmSubKeyPath)
            {
                return _keys.Contains(hklmSubKeyPath);
            }

            public object GetValue(string hklmSubKeyPath, string valueName)
            {
                object val;
                return _values.TryGetValue(MakeId(hklmSubKeyPath, valueName), out val) ? val : null;
            }

            public void EnsureKey(string hklmSubKeyPath)
            {
                _keys.Add(hklmSubKeyPath);
            }

            public void SetStringValue(string hklmSubKeyPath, string valueName, string value)
            {
                EnsureKey(hklmSubKeyPath);
                _values[MakeId(hklmSubKeyPath, valueName)] = value;
            }

            public void SetDwordValue(string hklmSubKeyPath, string valueName, int value)
            {
                EnsureKey(hklmSubKeyPath);
                _values[MakeId(hklmSubKeyPath, valueName)] = value;
            }

            public void DeleteValueIfExists(string hklmSubKeyPath, string valueName)
            {
                _values.Remove(MakeId(hklmSubKeyPath, valueName));
            }
        }

        [Fact]
        public void AuditAndApplyFix0x0000070d_RestoresAllRequiredKeys()
        {
            var fakeReg = new FakeRegistryProvider();
            var audit = new RegistryAuditService(fakeReg, null);

            // Initially empty -> all 4 core 0x0000070d keys should report Error
            var before = audit.AuditAll();
            Assert.Equal(4, before.Count(i => i.RelatedPreset == FixPresetId.Fix0x0000070d && i.Status == CheckStatus.Error));

            // Apply Fix 0x0000070d
            var res = audit.ApplyPreset(FixPresetId.Fix0x0000070d, createBackup: false);
            Assert.True(res.Success);

            // Re-audit -> all 4 core 0x0000070d keys should now be Ok
            var after = audit.AuditAll();
            Assert.Equal(4, after.Count(i => i.RelatedPreset == FixPresetId.Fix0x0000070d && i.Status == CheckStatus.Ok));
            Assert.Equal("localspl.dll", fakeReg.GetValue(RegistryAuditService.KeyLocalPort, "Driver"));
            Assert.Equal("x64", fakeReg.GetValue(RegistryAuditService.KeyEnvX64, "Directory"));
            Assert.Equal("3", fakeReg.GetValue(RegistryAuditService.KeyEnvX64DriversV3, "Directory"));
            Assert.Equal("winprint.dll", fakeReg.GetValue(RegistryAuditService.KeyEnvX64WinPrint, "Driver"));
            Assert.True(fakeReg.KeyExists(RegistryAuditService.KeyEnvX64DriversV3));
        }

        [Fact]
        public void ApplyPreset_0x00000709_EnableAndRestoreDefault_WorksCleanly()
        {
            var fakeReg = new FakeRegistryProvider();
            var audit = new RegistryAuditService(fakeReg, null);

            var enableRes = audit.ApplyPreset(FixPresetId.Fix0x00000709EnableNamedPipe, createBackup: false);
            Assert.True(enableRes.Success);
            Assert.Equal(1, fakeReg.GetValue(RegistryAuditService.KeyPolicyRpc, "RpcUseNamedPipeProtocol"));
            Assert.Equal(0, fakeReg.GetValue(RegistryAuditService.KeyPolicyRpc, "RpcAuthentication"));

            var restoreRes = audit.ApplyPreset(FixPresetId.Fix0x00000709RestoreDefault, createBackup: false);
            Assert.True(restoreRes.Success);
            Assert.Null(fakeReg.GetValue(RegistryAuditService.KeyPolicyRpc, "RpcUseNamedPipeProtocol"));
            Assert.Null(fakeReg.GetValue(RegistryAuditService.KeyPolicyRpc, "RpcAuthentication"));
        }
    }
}
