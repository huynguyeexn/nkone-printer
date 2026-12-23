using System.Linq;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class InfParserTests
    {
        [Fact]
        public void ParseContent_CanonLbp2900Inf_ExtractsModelAndResolvesStrings()
        {
            string sampleInf = @"
[Version]
Signature=""$Windows NT$""
Class=Printer

[Manufacturer]
%CANON%=Canon,NTamd64

[Canon.NTamd64]
""%LBP2900%"" = CNAB4STD,USBPRINT\CanonLBP2900 ; Canon CAPT printer
""Canon LBP3000"" = CNAB4STD_3000,USBPRINT\CanonLBP3000

[Strings]
CANON=""Canon Inc.""
LBP2900=""Canon LBP2900""
";
            var parser = new InfParser();
            var result = parser.ParseContent(sampleInf, "CNAB4STD.INF");

            Assert.True(result.Success);
            Assert.Equal(2, result.Models.Count);
            Assert.Contains(result.Models, m => m.ModelName == "Canon LBP2900" && m.Architecture == "Windows x64" && m.Manufacturer == "Canon Inc.");
            Assert.Contains(result.Models, m => m.ModelName == "Canon LBP3000" && m.Architecture == "Windows x64");
        }

        [Fact]
        public void ParseContent_EmptyInf_ReturnsFailure()
        {
            var parser = new InfParser();
            var result = parser.ParseContent("[Version]\nSignature=\"$Windows NT$\"");

            Assert.False(result.Success);
            Assert.Empty(result.Models);
        }
    }
}
