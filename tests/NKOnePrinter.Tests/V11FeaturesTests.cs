using System.Collections.Generic;
using System.IO;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class V11FeaturesTests
    {
        [Theory]
        [InlineData("0x0000070d", 1805, FixPresetId.Fix0x0000070d)]
        [InlineData("70d", 1805, FixPresetId.Fix0x0000070d)]
        [InlineData("0x8007070d", 1805, FixPresetId.Fix0x0000070d)]
        [InlineData("0x00000040", 64, FixPresetId.FixSmbSigningWin11)]
        [InlineData("24H2", 64, FixPresetId.FixSmbSigningWin11)]
        public void ErrorCodeCatalog_Search_FindsExpectedEntry(string query, int expectedCode, FixPresetId expectedPreset)
        {
            var info = ErrorCodeCatalog.Search(query);
            Assert.NotNull(info);
            Assert.Equal(expectedCode, info.Code);
            Assert.Equal(expectedPreset, info.RecommendedPreset);
        }

        [Fact]
        public void SimpleJson_And_PrinterProfileService_RoundTrip()
        {
            string tmpFile = Path.Combine(Path.GetTempPath(), "nkone_test_printers_" + Path.GetRandomFileName() + ".json");
            try
            {
                var svc = new PrinterProfileService(null, null);
                var created = svc.CreateSampleProfiles(tmpFile);
                Assert.True(File.Exists(tmpFile));
                Assert.Equal(3, created.Count);

                var loaded = svc.LoadProfiles(tmpFile);
                Assert.Equal(3, loaded.Count);
                Assert.Equal("LocalPort", loaded[0].ConnectionType);
                Assert.Equal("Canon LBP2900", loaded[0].DriverName);
            }
            finally
            {
                if (File.Exists(tmpFile)) File.Delete(tmpFile);
            }
        }
    }
}
