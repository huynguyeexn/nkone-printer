using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NKOnePrinter.Core.Models;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class ManualGuideTests
    {
        private static string PictureDir()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (!File.Exists(Path.Combine(dir.FullName, "NKOnePrinter.sln"))) dir = dir.Parent;
            return Path.Combine(dir.FullName, "src", "NKOnePrinter.App", "Assets", "Guides");
        }

        [Fact]
        public void EveryGuideId_HasOneCompleteGuide()
        {
            var ids = Enum.GetValues(typeof(GuideId)).Cast<GuideId>().Where(i => i != GuideId.None).ToList();
            Assert.Equal(ids, ManualGuideCatalog.All.Select(g => g.Id).OrderBy(i => i));
            foreach (var guide in ManualGuideCatalog.All)
            {
                Assert.False(string.IsNullOrWhiteSpace(guide.Title) || string.IsNullOrWhiteSpace(guide.Symptom) || string.IsNullOrWhiteSpace(guide.Place), guide.Id.ToString());
                Assert.True(guide.Steps.Length >= 3, guide.Id + " has too few steps.");
                Assert.Equal(Enumerable.Range(1, guide.Steps.Length), guide.Steps.Select(s => s.Number));
                Assert.True(!guide.IsAtPrinter || guide.Sample != null, guide.Id + " has no sample picture.");
            }
        }

        [Fact]
        public void Pictures_AllExist_AndAllAreUsed()
        {
            var used = new HashSet<string>(ManualGuideCatalog.All
                .SelectMany(g => g.Steps.Select(s => s.Image).Concat(g.Animations).Concat(new[] { g.Sample })).Where(f => f != null));
            Assert.Equal(Directory.GetFiles(PictureDir()).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal), used.OrderBy(f => f, StringComparer.Ordinal));
        }

        [Fact]
        public void Links_AreSecureWebPages()
        {
            Assert.All(ManualGuideCatalog.All.SelectMany(g => g.Links), l => Assert.StartsWith("https://", l.Url));
        }

        [Theory]
        [InlineData("0x0000007c", GuideId.WindowsUpdate)]
        [InlineData("0x00000533", GuideId.HostAccount)]
        [InlineData("0x0000011b", GuideId.None)]
        public void ErrorCodes_PointToTheirGuide(string query, GuideId expected)
        {
            Assert.Equal(expected, ErrorCodeCatalog.Search(query).ManualGuide);
        }
    }
}
