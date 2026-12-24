using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class SharePathTests
    {
        [Theory]
        [InlineData(null, null, "")]
        [InlineData("KETOAN", null, "KETOAN")]
        [InlineData(@"\\KETOAN", null, "KETOAN")]
        [InlineData(@"\\KETOAN\", "KETOAN", "")]
        [InlineData(@" \\192.168.1.5\Canon LBP", "192.168.1.5", "Canon LBP")]
        [InlineData(@"KETOAN\Canon", "KETOAN", "Canon")]
        public void Parse_AsksForTheComputerFirst(string text, string host, string filter)
        {
            var query = SharePathQuery.Parse(text);
            Assert.Equal(host, query.Host);
            Assert.Equal(filter, query.Filter);
        }

        [Fact]
        public void AddressOf_UsesTheAddressOnlyWhenSearchedByIt()
        {
            var host = new LanHost { Name = "KETOAN", IpAddress = "192.168.1.5" };
            Assert.Equal("KETOAN", SharePathQuery.AddressOf(host, ""));
            Assert.Equal("KETOAN", SharePathQuery.AddressOf(host, "ketoan"));
            Assert.Equal("192.168.1.5", SharePathQuery.AddressOf(host, "1.5"));
            Assert.Equal("192.168.1.6", SharePathQuery.AddressOf(new LanHost { IpAddress = "192.168.1.6" }, ""));
        }

        [Fact]
        public void Merge_ShowsEachComputerOnce()
        {
            var hosts = new List<LanHost>();
            SharePathQuery.Merge(hosts, new LanHost { Name = "KETOAN" });
            SharePathQuery.Merge(hosts, new LanHost { IpAddress = "192.168.1.5" });
            SharePathQuery.Merge(hosts, new LanHost { IpAddress = "192.168.1.6" });
            SharePathQuery.Merge(hosts, new LanHost { Name = "ketoan", IpAddress = "192.168.1.5" });

            Assert.Equal(new[] { "192.168.1.5", "192.168.1.6" }, hosts.Select(h => h.IpAddress));
            Assert.Equal("KETOAN", hosts[0].Name);
        }

        [Fact]
        public void FromShares_LeavesOutHiddenOnes()
        {
            var list = SharedPrinterBrowser.FromShares(new Dictionary<string, string> { { "HP", "HP" }, { "print$", "Drivers" }, { "Canon", "Canon LBP2900" } });
            Assert.Equal(new[] { "Canon", "HP" }, list.Printers.Select(p => p.ShareName));
            Assert.Equal(new[] { "Canon LBP2900", "" }, list.Printers.Select(p => p.Description));
            Assert.Null(list.Error);
        }

        [Fact]
        public void Failed_AsksForAnAccountOnlyWhenThatHelps()
        {
            Assert.True(SharedPrinterBrowser.Failed("KETOAN", 5).NeedsLogin);
            Assert.True(SharedPrinterBrowser.Failed("KETOAN", 1326).NeedsLogin);
            Assert.False(SharedPrinterBrowser.Failed("KETOAN", 53).NeedsLogin);
        }
    }
}
