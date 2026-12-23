using System.Collections.Generic;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class ReportAndNetworkTests
    {
        [Theory]
        [InlineData(@"\\YN-SHICB-RUANSX\Canon LBP2900", "YN-SHICB-RUANSX", "Canon LBP2900")]
        [InlineData(@"YN-SHICB-RUANSX", "YN-SHICB-RUANSX", "")]
        [InlineData(@"\\192.168.1.50\HP LaserJet\", "192.168.1.50", "HP LaserJet")]
        public void ParseUncPrinterPath_ExtractsHostAndShare(string input, string expectedHost, string expectedShare)
        {
            string host;
            string share;
            NetworkTraceService.ParseUncPrinterPath(input, out host, out share);

            Assert.Equal(expectedHost, host);
            Assert.Equal(expectedShare, share);
        }

        [Fact]
        public void BuildMarkdownReport_ContainsExpectedSections()
        {
            var service = new ReportExportService();
            var steps = new List<TraceStepResult>
            {
                new TraceStepResult
                {
                    StepNumber = 1,
                    LayerName = "Registry Local",
                    Status = CheckStatus.Error,
                    Summary = "Thiếu Environments\\Windows x64",
                    Win32ErrorCode = 1805
                }
            };
            var reg = new List<RegistryCheckItem>
            {
                new RegistryCheckItem
                {
                    Category = "0x0000070d",
                    KeyPath = @"HKLM\SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64",
                    ValueName = "Directory",
                    ExpectedValue = "x64",
                    ActualValue = "(Thiếu khóa)",
                    Status = CheckStatus.Error
                }
            };

            string md = service.BuildMarkdownReport(@"\\YN-SHICB-RUANSX\Canon LBP2900", steps, reg);

            Assert.Contains("NKOne Printer Doctor", md);
            Assert.Contains("0x0000070D", md);
            Assert.Contains("YN-SHICB-RUANSX", md);
            Assert.Contains("Environments\\Windows x64", md);
        }
    }
}
