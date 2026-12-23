using System;
using System.IO;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class UpdateServiceTests
    {
        [Theory]
        [InlineData("v1.4.0", 1, 3, 0, true)]
        [InlineData("1.3.1", 1, 3, 0, true)]
        [InlineData("v1.3.0", 1, 3, 0, false)]
        [InlineData("v1.2.9", 1, 3, 0, false)]
        [InlineData("v2.0.0-beta1", 1, 9, 9, true)]
        public void IsNewerVersion_ComparesCorrectly(string tag, int maj, int min, int bld, bool expected)
        {
            Assert.Equal(expected, UpdateService.IsNewerVersion(tag, new Version(maj, min, bld, 0)));
        }

        [Fact]
        public void ParseGitHubReleaseJson_ExtractsExeAssetAndDetectsUpdate()
        {
            string sampleJson = @"{
  ""tag_name"": ""v1.4.0"",
  ""name"": ""NKOne Printer Doctor v1.4.0"",
  ""html_url"": ""https://github.com/huynguyeexn/nkone-printer/releases/tag/v1.4.0"",
  ""body"": ""Release notes"",
  ""assets"": [
    { ""name"": ""NKOnePrinterDoctor-win.zip"", ""browser_download_url"": ""https://example.com/app.zip"" },
    { ""name"": ""NKOnePrinterDoctor.exe"", ""browser_download_url"": ""https://example.com/NKOnePrinterDoctor.exe"" }
  ]
}";
            var res = UpdateService.ParseGitHubReleaseJson(sampleJson, new Version(1, 3, 0, 0));

            Assert.True(res.Success);
            Assert.True(res.UpdateAvailable);
            Assert.Equal("1.4.0", res.LatestVersion);
            Assert.Equal("https://example.com/NKOnePrinterDoctor.exe", res.DownloadUrl);
        }

        [Fact]
        public void IsValidWindowsPeFile_ValidatesMzHeaderAndSize()
        {
            string validFile = Path.Combine(Path.GetTempPath(), "nkone_pe_valid_" + Path.GetRandomFileName());
            string badFile = Path.Combine(Path.GetTempPath(), "nkone_pe_bad_" + Path.GetRandomFileName());
            try
            {
                byte[] good = new byte[5000];
                good[0] = 0x4D; // M
                good[1] = 0x5A; // Z
                File.WriteAllBytes(validFile, good);

                byte[] bad = new byte[5000];
                bad[0] = (byte)'<';
                bad[1] = (byte)'h';
                File.WriteAllBytes(badFile, bad);

                Assert.True(UpdateService.IsValidWindowsPeFile(validFile));
                Assert.False(UpdateService.IsValidWindowsPeFile(badFile));
            }
            finally
            {
                if (File.Exists(validFile)) File.Delete(validFile);
                if (File.Exists(badFile)) File.Delete(badFile);
            }
        }
    }
}
