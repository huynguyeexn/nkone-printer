using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class ReportExportService
    {
        public string BuildMarkdownReport(
            string targetUnc,
            IEnumerable<TraceStepResult> traceSteps,
            IEnumerable<RegistryCheckItem> registryChecks,
            IEnumerable<P2PComparisonItem> p2pComparisons = null,
            IEnumerable<string> actionLog = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Báo Cáo Chẩn Đoán Máy In LAN — NKOne Printer Doctor");
            sb.AppendLine();
            sb.AppendLine("## 1. Thông tin môi trường");
            sb.AppendLine("- **Thời gian xuất:** " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("- **Máy chạy công cụ:** `" + Environment.MachineName + "` (" + (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + ")");
            sb.AppendLine("- **Hệ điều hành:** " + Environment.OSVersion.VersionString);
            sb.AppendLine("- **Đường dẫn mục tiêu:** `" + (string.IsNullOrWhiteSpace(targetUnc) ? "(Chưa nhập)" : targetUnc) + "`");
            sb.AppendLine();

            sb.AppendLine("## 2. Kết quả Trace luồng giao tiếp");
            sb.AppendLine("| Bước | Tầng | Trạng thái | Tóm tắt | Mã lỗi |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
            if (traceSteps != null)
            {
                foreach (var s in traceSteps)
                {
                    sb.AppendFormat("| {0} | {1} | **{2}** | {3} | `{4}` |",
                        s.StepNumber,
                        EscapeMd(s.LayerName),
                        s.Status,
                        EscapeMd(s.Summary),
                        string.IsNullOrEmpty(s.ErrorCodeHex) ? "-" : s.ErrorCodeHex);
                    sb.AppendLine();
                }
            }
            sb.AppendLine();

            sb.AppendLine("## 3. Kiểm tra Registry & Chính sách In");
            sb.AppendLine("| Nhóm | Khóa / Giá trị | Kỳ vọng | Thực tế | Trạng thái |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
            if (registryChecks != null)
            {
                foreach (var r in registryChecks)
                {
                    sb.AppendFormat("| {0} | `{1}` (`{2}`) | {3} | {4} | **{5}** |",
                        EscapeMd(r.Category),
                        EscapeMd(r.KeyPath),
                        EscapeMd(r.ValueName),
                        EscapeMd(r.ExpectedValue),
                        EscapeMd(r.ActualValue),
                        r.Status);
                    sb.AppendLine();
                }
            }
            sb.AppendLine();

            if (p2pComparisons != null)
            {
                bool hasAny = false;
                var p2pSb = new StringBuilder();
                p2pSb.AppendLine("## 4. Đối chiếu P2P (Client ↔ Host)");
                p2pSb.AppendLine("| Hạng mục | Client | Host | Trạng thái | Phân tích |");
                p2pSb.AppendLine("| :--- | :--- | :--- | :--- | :--- |");
                foreach (var c in p2pComparisons)
                {
                    hasAny = true;
                    p2pSb.AppendFormat("| {0} | {1} | {2} | **{3}** | {4} |",
                        EscapeMd(c.Category),
                        EscapeMd(c.ClientValue),
                        EscapeMd(c.HostValue),
                        c.Status,
                        EscapeMd(c.Analysis));
                    p2pSb.AppendLine();
                }
                if (hasAny)
                {
                    sb.Append(p2pSb.ToString());
                    sb.AppendLine();
                }
            }

            if (actionLog != null)
            {
                sb.AppendLine("## 5. Nhật ký thao tác & Sửa lỗi");
                foreach (string line in actionLog)
                {
                    sb.AppendLine("- " + line);
                }
            }

            return sb.ToString();
        }

        public void SaveReport(string filePath, string content)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(filePath, content, Encoding.UTF8);
        }

        private static string EscapeMd(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
