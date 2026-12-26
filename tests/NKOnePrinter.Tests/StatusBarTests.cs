using System;
using NKOnePrinter.Core.Models;
using Xunit;

namespace NKOnePrinter.Tests
{
    public class StatusBarTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 26, 9, 42, 0);

        [Theory]
        [InlineData("Đã khởi động lại dịch vụ in.", " · 09:42")]
        [InlineData("Đang khởi động lại dịch vụ in...", "")]
        [InlineData("Sẵn sàng", "")]
        [InlineData(null, "")]
        public void OnlyAResult_ShowsItsTime(string message, string expected)
        {
            Assert.Equal(expected, StatusBarText.TimeOf(message, Now));
        }

        [Theory]
        [InlineData(null, "Không đọc được lệnh in")]
        [InlineData(0, "Không có lệnh in chờ")]
        [InlineData(3, "3 lệnh in đang chờ")]
        public void Jobs_TellAnEmptyQueueFromAnUnknownOne(int? count, string expected)
        {
            Assert.Equal(expected, StatusBarText.Jobs(count));
        }

        [Theory]
        [InlineData("Running", "Dịch vụ in: đang chạy")]
        [InlineData("Stopped", "Dịch vụ in: đã dừng")]
        [InlineData("Error: Cannot open Spooler service", "Dịch vụ in: không đọc được")]
        public void Service_IsNamedInVietnamese(string status, string expected)
        {
            Assert.Equal(expected, StatusBarText.Service(new ServiceStatusModel { Status = status }));
        }

        [Theory]
        [InlineData(null, "Mặc định: chưa đặt")]
        [InlineData("Canon LBP2900", "Mặc định: Canon LBP2900")]
        [InlineData(@"\\KETOAN-PC\HP Ke Toan", "Mặc định: HP Ke Toan (KETOAN-PC)")]
        public void DefaultPrinter_StartsWithItsOwnName(string name, string expected)
        {
            Assert.Equal(expected, StatusBarText.DefaultPrinter(name));
        }
    }
}
