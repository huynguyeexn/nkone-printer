using System.Collections.Generic;

namespace NKOnePrinter.Core.Models
{
    /// <summary>How a registry repair is named and explained to the person before it runs.</summary>
    public class FixPresetInfo
    {
        public string ButtonText { get; set; }
        /// <summary>What changes, in one sentence.</summary>
        public string Effect { get; set; }
        /// <summary>What becomes less safe, or null when nothing does.</summary>
        public string Risk { get; set; }
        public bool WeakensSecurity { get { return Risk != null; } }
    }

    public static class FixPresetCatalog
    {
        private static readonly FixPresetInfo Unknown = new FixPresetInfo { ButtonText = string.Empty, Effect = string.Empty };

        private static readonly Dictionary<FixPresetId, FixPresetInfo> Map = new Dictionary<FixPresetId, FixPresetInfo>
        {
            { FixPresetId.Fix0x0000070d, Info("Khôi phục", "Khôi phục các khóa Local Port và môi trường in Windows x64 bị thiếu (lỗi 0x0000070d).") },
            { FixPresetId.Fix0x0000011b, Info("Cho phép máy cũ", "Cho máy trạm cũ kết nối mà không cần mã hóa RPC (lỗi 0x0000011b). Chỉ có tác dụng trên máy Host.",
                "Giảm mức bảo vệ RPC của dịch vụ in, chỉ dùng trong mạng nội bộ.") },
            { FixPresetId.Fix0x00000709EnableNamedPipe, Info("Bật Named Pipes", "Cho máy in share kết nối qua Named Pipes như Windows cũ (lỗi 0x00000709).") },
            { FixPresetId.Fix0x00000709RestoreDefault, Info("Về mặc định", "Xóa cấu hình Named Pipes đã đặt, đưa kết nối máy in về mặc định của Windows.") },
            { FixPresetId.Fix0x00000bcb, Info("Cho phép", "Cho người dùng thường cài driver từ máy Host (lỗi 0x00000bcb).",
                "Ai dùng máy này cũng cài được driver máy in, chỉ dùng khi tin cậy máy Host.") },
            { FixPresetId.FixAllowInsecureGuestAuth, Info("Cho phép Guest", "Cho máy này vào máy Host không đặt mật khẩu.",
                "Kết nối Guest không xác minh được máy Host. An toàn hơn là dùng tài khoản share.") },
            { FixPresetId.FixSmbSigningWin11, Info("Bỏ bắt buộc ký", "Bỏ bắt buộc ký SMB trên máy này để vào được máy Host đời cũ.",
                "Dữ liệu trên kết nối share có thể bị sửa mà không phát hiện được.") },
            { FixPresetId.AllowSpoolerClients, Info("Cho phép", "Cho dịch vụ in nhận kết nối từ máy khác.") },
            { FixPresetId.ListenRpcNamedPipes, Info("Bật Named Pipes", "Cho dịch vụ in nhận lệnh in qua cả TCP và Named Pipes.") }
        };

        public static FixPresetInfo Get(FixPresetId preset)
        {
            FixPresetInfo info;
            return Map.TryGetValue(preset, out info) ? info : Unknown;
        }

        private static FixPresetInfo Info(string button, string effect, string risk = null)
        {
            return new FixPresetInfo { ButtonText = button, Effect = effect, Risk = risk };
        }
    }
}
