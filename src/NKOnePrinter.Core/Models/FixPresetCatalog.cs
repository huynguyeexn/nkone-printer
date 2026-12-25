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
            { FixPresetId.ListenRpcNamedPipes, Info("Bật Named Pipes", "Cho dịch vụ in nhận lệnh in qua cả TCP và Named Pipes.") },
            { FixPresetId.Fix0x0000011bRestoreDefault, Info("Về mặc định", "Yêu cầu mã hóa RPC trở lại như mặc định của Windows. Máy trạm cũ chưa cập nhật có thể báo lại lỗi 0x0000011b.") },
            { FixPresetId.Fix0x00000bcbRestoreDefault, Info("Về mặc định", "Chỉ quản trị viên được cài driver máy in, như mặc định của Windows. Máy in đã thêm vẫn dùng được.") },
            { FixPresetId.GuestAuthRestoreDefault, Info("Về mặc định", "Bỏ phần cho vào máy Host không đặt mật khẩu. Nếu máy này đang in qua Host kiểu đó, hãy lưu tài khoản share trước.") },
            { FixPresetId.SmbSigningRestoreDefault, Info("Về mặc định", "Bỏ phần tắt ký SMB, để Windows tự quyết định. Windows 11 24H2 sẽ bắt buộc ký trở lại và có thể không vào được máy Host đời cũ.") },
            { FixPresetId.ListenRpcRestoreDefault, Info("Về mặc định", "Để dịch vụ in nhận lệnh in theo mặc định của Windows. Từ Windows 11 22H2 là chỉ qua TCP, nên máy trạm cũ có thể báo lại lỗi 0x00000709.") }
        };

        private static readonly Dictionary<FixPresetId, FixPresetId> Undo = new Dictionary<FixPresetId, FixPresetId>
        {
            { FixPresetId.Fix0x0000011b, FixPresetId.Fix0x0000011bRestoreDefault },
            { FixPresetId.Fix0x00000709EnableNamedPipe, FixPresetId.Fix0x00000709RestoreDefault },
            { FixPresetId.Fix0x00000bcb, FixPresetId.Fix0x00000bcbRestoreDefault },
            { FixPresetId.FixAllowInsecureGuestAuth, FixPresetId.GuestAuthRestoreDefault },
            { FixPresetId.FixSmbSigningWin11, FixPresetId.SmbSigningRestoreDefault },
            { FixPresetId.ListenRpcNamedPipes, FixPresetId.ListenRpcRestoreDefault }
        };

        /// <summary>The repair that takes a setting back to the Windows default, or None when there is nothing to take back.</summary>
        public static FixPresetId UndoOf(FixPresetId preset)
        {
            FixPresetId undo;
            return Undo.TryGetValue(preset, out undo) ? undo : FixPresetId.None;
        }

        public static bool IsUndo(FixPresetId preset)
        {
            return Undo.ContainsValue(preset);
        }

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
