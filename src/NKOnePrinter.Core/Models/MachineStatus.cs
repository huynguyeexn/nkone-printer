using System;
using System.Collections.Generic;
using System.Linq;

namespace NKOnePrinter.Core.Models
{
    public class MachineStatus
    {
        public List<string> Addresses { get; set; }
        public List<string> PublicNetworks { get; set; }
        /// <summary>Null when there is none.</summary>
        public string DefaultPrinter { get; set; }

        public string MainAddress { get { return Addresses.FirstOrDefault(); } }
    }

    /// <summary>The words in the header and footer.</summary>
    public static class StatusBarText
    {
        public const string Ready = "Sẵn sàng";

        public static string Service(ServiceStatusModel metrics)
        {
            switch (metrics.Status)
            {
                case "Running": return "Dịch vụ in: đang chạy";
                case "Stopped": return "Dịch vụ in: đã dừng";
                case "StartPending": return "Dịch vụ in: đang khởi động";
                case "StopPending": return "Dịch vụ in: đang dừng";
                default: return "Dịch vụ in: không đọc được";
            }
        }

        public static string Jobs(int? count)
        {
            if (count == null) return "Không đọc được lệnh in";
            return count == 0 ? "Không có lệnh in chờ" : count + " lệnh in đang chờ";
        }

        /// <summary>A printer of another PC is a path. Its own name goes first, because the end is cut off when there is no room.</summary>
        public static string DefaultPrinter(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Mặc định: chưa đặt";
            string[] parts = name.StartsWith(@"\\") ? name.Substring(2).Split(new[] { '\\' }, 2) : new string[0];
            return "Mặc định: " + (parts.Length == 2 ? parts[1] + " (" + parts[0] + ")" : name);
        }

        /// <summary>When a message appeared. Work that still runs and the idle text get no time.</summary>
        public static string TimeOf(string message, DateTime now)
        {
            return string.IsNullOrEmpty(message) || message.StartsWith(Ready) || message.StartsWith("Đang ")
                ? string.Empty
                : " · " + now.ToString("HH:mm");
        }
    }
}
