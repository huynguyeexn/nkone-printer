using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Works out which host a trace goes to, and what is left to do once the host answers.</summary>
    public static class TraceTargetResolver
    {
        /// <summary>
        /// The host path behind a target. A printer installed on this PC is traced through its port.
        /// Null when that printer does not go through a host.
        /// </summary>
        public static string ToHostPath(string target, IEnumerable<PrinterInfoModel> installed)
        {
            target = (target ?? string.Empty).Trim();
            if (target.StartsWith(@"\\")) return target;
            var printer = installed.FirstOrDefault(p => target.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
            if (printer == null) return target;
            return (printer.PortName ?? string.Empty).StartsWith(@"\\") ? printer.PortName : null;
        }

        /// <summary>
        /// The installed printer that prints to this share, or null. Windows names a connection after the printer,
        /// which can differ from the share name, and the host can be written as a name or as an IP.
        /// </summary>
        public static PrinterInfoModel FindInstalled(string host, string share, IEnumerable<PrinterInfoModel> installed, Func<string, string, bool> isSameHost)
        {
            return installed.FirstOrDefault(p => new[] { p.Name, p.PortName }.Any(path =>
            {
                if (path == null || !path.StartsWith(@"\\")) return false;
                string pathHost, pathPrinter;
                NetworkTraceService.ParseUncPrinterPath(path, out pathHost, out pathPrinter);
                bool samePrinter = share.Equals(pathPrinter, StringComparison.OrdinalIgnoreCase)
                    || (path == p.Name && share.Equals(p.ShareName, StringComparison.OrdinalIgnoreCase));
                return samePrinter && isSameHost(host, pathHost);
            }));
        }

        public static bool IsSameHost(string a, string b, Func<string, List<string>> resolve)
        {
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
            return resolve(a).Intersect(resolve(b)).Any();
        }

        /// <summary>The last line of a trace: is the printer added on this PC, and if not, can it be added now.</summary>
        /// <param name="hostShares">Shares read from the host, or null when a printer was named or the list could not be read.</param>
        public static TraceStepResult Conclude(string host, string share, bool hasError, List<string> hostShares, PrinterInfoModel installed)
        {
            var step = new TraceStepResult
            {
                StepNumber = 8,
                LayerName = "Máy in trên máy này",
                Title = "Máy in đã được thêm vào máy này chưa",
                Status = CheckStatus.Warning
            };
            if (share.Length == 0 && hostShares != null && hostShares.Count == 1) share = hostShares[0];

            if (installed != null)
            {
                step.Status = CheckStatus.Ok;
                step.Summary = "Máy in đã được thêm với tên \"" + installed.Name + "\".";
            }
            else if (hasError)
            {
                step.Summary = share.Length > 0 ? "Máy in chưa được thêm vào máy này." : "Chưa chọn máy in cụ thể.";
                step.RecommendationText = "Sửa các tầng bị lỗi ở trên trước, rồi kiểm tra lại.";
            }
            else if (share.Length > 0)
            {
                step.Summary = "Kết nối tốt, chỉ còn thiếu bước thêm máy in.";
                step.PrinterToAdd = @"\\" + host + @"\" + share;
                step.Details = step.PrinterToAdd;
            }
            else
            {
                step.Summary = "Kết nối tới Host tốt. Chưa chọn máy in cụ thể.";
                step.RecommendationText = "Chọn một máy in ở ô phía trên rồi kiểm tra lại.";
            }
            return step;
        }
    }
}
