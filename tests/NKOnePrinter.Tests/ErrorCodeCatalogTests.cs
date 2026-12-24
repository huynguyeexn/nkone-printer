using NKOnePrinter.Core.Models;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class ErrorCodeCatalogTests
    {
        [Fact]
        public void Lookup_0x0000070d_AndHResult0x8007070d_ReturnSameFixPreset()
        {
            var win32 = ErrorCodeCatalog.Lookup(0x0000070d);
            var hresult = ErrorCodeCatalog.Lookup(unchecked((int)0x8007070d));

            Assert.Equal(1805, win32.Code);
            Assert.Equal(FixPresetId.Fix0x0000070d, win32.RecommendedPreset);
            Assert.Equal(win32.Code, hresult.Code);
            Assert.Equal(win32.RecommendedPreset, hresult.RecommendedPreset);
        }

        [Theory]
        [InlineData("0x0000007e", ErrorGuide.AddViaLocalPort)]
        [InlineData("7c", ErrorGuide.InstallDriver)]
        [InlineData("0x000006e4", ErrorGuide.InstallDriver)]
        public void DriverErrors_LeadToTheRightPlace(string query, ErrorGuide expected)
        {
            var info = ErrorCodeCatalog.Search(query);
            Assert.Equal(expected, info.Guide);
            Assert.NotEmpty(info.FixText);
        }

        [Theory]
        [InlineData(0x0000011b, FixPresetId.Fix0x0000011b)]
        [InlineData(0x00000709, FixPresetId.Fix0x00000709EnableNamedPipe)]
        [InlineData(0x00000bcb, FixPresetId.Fix0x00000bcb)]
        [InlineData(5, FixPresetId.FixAllowInsecureGuestAuth)]
        public void Lookup_KnownPrinterErrors_MapToExpectedPreset(int code, FixPresetId expected)
        {
            var info = ErrorCodeCatalog.Lookup(code);
            Assert.Equal(expected, info.RecommendedPreset);
        }
    }
}
