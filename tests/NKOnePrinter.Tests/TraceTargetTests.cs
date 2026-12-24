using System.Collections.Generic;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class TraceTargetTests
    {
        private static readonly List<PrinterInfoModel> Installed = new List<PrinterInfoModel>
        {
            new PrinterInfoModel { Name = "HP USB", PortName = "USB001", ShareName = "" },
            new PrinterInfoModel { Name = "Canon (Local Port)", PortName = @"\\PC-01\Canon", ShareName = "" },
            new PrinterInfoModel { Name = @"\\PC-02\Brother HL-L2320D", PortName = "USB001", ShareName = "Brother" }
        };

        private static List<string> Resolve(string host)
        {
            return host == "PC-02" || host == "10.0.0.2" ? new List<string> { "10.0.0.2" } : new List<string>();
        }

        private static PrinterInfoModel Find(string host, string share)
        {
            return TraceTargetResolver.FindInstalled(host, share, Installed, (a, b) => TraceTargetResolver.IsSameHost(a, b, Resolve));
        }

        [Theory]
        [InlineData(@"\\PC-09\Any", @"\\PC-09\Any")]
        [InlineData("PC-09", "PC-09")]
        [InlineData("canon (local port)", @"\\PC-01\Canon")]
        [InlineData("HP USB", null)]
        [InlineData(null, "")]
        public void ToHostPath_NeverTakesAPrinterNameForAHost(string target, string expected)
        {
            Assert.Equal(expected, TraceTargetResolver.ToHostPath(target, Installed));
        }

        [Fact]
        public void FindInstalled_MatchesPortShareNameAndIp()
        {
            Assert.Equal("Canon (Local Port)", Find("pc-01", "canon").Name);
            Assert.NotNull(Find("PC-02", "Brother"));
            Assert.NotNull(Find("10.0.0.2", "Brother"));
            Assert.Null(Find("PC-01", "Brother"));
            Assert.Null(Find("PC-02", "Canon"));
        }

        [Fact]
        public void Conclude_OffersToAddOnlyWhenEveryLayerWorks()
        {
            Assert.Equal(@"\\PC-09\Canon", TraceTargetResolver.Conclude("PC-09", "Canon", false, null, null).PrinterToAdd);
            Assert.Null(TraceTargetResolver.Conclude("PC-09", "Canon", true, null, null).PrinterToAdd);
        }

        [Fact]
        public void Conclude_WithOnlyAHost_OffersItsSingleShareOrAsksToChoose()
        {
            Assert.Equal(@"\\PC-09\Canon", TraceTargetResolver.Conclude("PC-09", "", false, new List<string> { "Canon" }, null).PrinterToAdd);
            var many = TraceTargetResolver.Conclude("PC-09", "", false, new List<string> { "Canon", "HP" }, null);
            Assert.Null(many.PrinterToAdd);
            Assert.Contains("Chọn một máy in", many.RecommendationText);
        }

        [Fact]
        public void Conclude_InstalledPrinter_IsOk()
        {
            var step = TraceTargetResolver.Conclude("PC-01", "Canon", false, null, Installed[1]);
            Assert.Equal(CheckStatus.Ok, step.Status);
            Assert.Null(step.PrinterToAdd);
        }
    }
}
