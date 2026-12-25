using System.Collections.Generic;
using System.Linq;

namespace NKOnePrinter.Core.Models
{
    /// <summary>Where the app leads for an error that no registry change repairs.</summary>
    public enum ErrorGuide
    {
        None,
        AddViaLocalPort,
        InstallDriver
    }

    public class ErrorCodeInfo
    {
        public int Code { get; set; }
        public string HexCode { get; set; }
        public string Name { get; set; }
        public string SummaryVi { get; set; }
        public string RootCauseVi { get; set; }
        public FixPresetId RecommendedPreset { get; set; }
        public ErrorGuide Guide { get; set; }
        /// <summary>The guide for the part that a person has to do by hand.</summary>
        public GuideId ManualGuide { get; set; }
        public bool HasManualGuide { get { return ManualGuide != GuideId.None; } }

        public string FixText
        {
            get
            {
                return Guide == ErrorGuide.AddViaLocalPort ? "Thêm qua Local Port"
                    : Guide == ErrorGuide.InstallDriver ? "Cài driver"
                    : FixPresetCatalog.Get(RecommendedPreset).ButtonText;
            }
        }
    }

    public static class ErrorCodeCatalog
    {
        private static readonly Dictionary<int, ErrorCodeInfo> Map = new Dictionary<int, ErrorCodeInfo>
        {
            {
                126, new ErrorCodeInfo
                {
                    Code = 126,
                    ManualGuide = GuideId.MakerDriver,
                    HexCode = "0x0000007e",
                    Name = "ERROR_MOD_NOT_FOUND",
                    SummaryVi = "Máy trạm không tải được một file của driver máy in share (0x0000007e)",
                    RootCauseVi = "Hay gặp với driver HP, hoặc khi Host và máy trạm khác 32-bit và 64-bit. Trên máy trạm, cài driver rồi thêm máy in qua Local Port. Nếu vẫn lỗi, trên Host mở \"Máy này share máy in\", tab \"Điều kiện\" và bấm \"Bỏ file BIDI\" nếu có.",
                    Guide = ErrorGuide.AddViaLocalPort
                }
            },
            {
                124, new ErrorCodeInfo
                {
                    Code = 124,
                    ManualGuide = GuideId.WindowsUpdate,
                    HexCode = "0x0000007c",
                    Name = "ERROR_INVALID_LEVEL",
                    SummaryVi = "Host và máy trạm không khớp bản cập nhật hoặc driver (0x0000007c)",
                    RootCauseVi = "Xuất hiện sau bản cập nhật Windows tháng 10/2021. Cập nhật Windows trên cả hai máy. Nếu vẫn lỗi, cài driver trên máy trạm trước, cùng phiên bản với Host, rồi thêm lại máy in.",
                    Guide = ErrorGuide.InstallDriver
                }
            },
            {
                1764, new ErrorCodeInfo
                {
                    Code = 1764,
                    ManualGuide = GuideId.WindowsUpdate,
                    HexCode = "0x000006e4",
                    Name = "RPC_S_CANNOT_SUPPORT",
                    SummaryVi = "Host không hỗ trợ yêu cầu của máy trạm (0x000006e4)",
                    RootCauseVi = "Xuất hiện sau bản cập nhật Windows tháng 10/2021 khi hai máy lệch bản vá. Cập nhật Windows trên cả hai máy. Nếu vẫn lỗi, cài driver trên máy trạm trước rồi thêm lại máy in.",
                    Guide = ErrorGuide.InstallDriver
                }
            },
            {
                1805, new ErrorCodeInfo
                {
                    Code = 1805,
                    HexCode = "0x0000070d",
                    Name = "ERROR_INVALID_ENVIRONMENT",
                    SummaryVi = "Môi trường in không hợp lệ (The specified environment is invalid / 指定的环境无效)",
                    RootCauseVi = "Thiếu hoặc hỏng khóa Registry HKLM\\SYSTEM\\CurrentControlSet\\Control\\Print\\Environments\\Windows x64 (hoặc Print Processors\\winprint, Monitors\\Local Port).",
                    RecommendedPreset = FixPresetId.Fix0x0000070d
                }
            },
            {
                283, new ErrorCodeInfo
                {
                    Code = 283,
                    HexCode = "0x0000011b",
                    Name = "RPC_S_AUTHN_LEVEL_PRIVACY",
                    SummaryVi = "Lỗi xác thực bảo mật RPC PrintNightmare (0x0000011b)",
                    RootCauseVi = "Máy chủ Share chưa đặt RpcAuthnLevelPrivacyEnabled = 0 sau bản vá bảo mật Windows.",
                    RecommendedPreset = FixPresetId.Fix0x0000011b
                }
            },
            {
                1801, new ErrorCodeInfo
                {
                    Code = 1801,
                    HexCode = "0x00000709",
                    Name = "ERROR_INVALID_PRINTER_NAME",
                    SummaryVi = "Tên máy in không hợp lệ hoặc bị chặn RPC trên Windows 11 22H2+ (0x00000709)",
                    RootCauseVi = "Windows 11 22H2+ chuyển mặc định RPC over TCP thay vì Named Pipes, hoặc đường dẫn share/Local Port không hợp lệ.",
                    RecommendedPreset = FixPresetId.Fix0x00000709EnableNamedPipe
                }
            },
            {
                3019, new ErrorCodeInfo
                {
                    Code = 3019,
                    HexCode = "0x00000bcb",
                    Name = "ERROR_PRINT_DRIVER_RESTRICTED",
                    SummaryVi = "Chính sách Point and Print chặn cài driver (0x00000bcb)",
                    RootCauseVi = "RestrictDriverInstallationToAdministrators đang bật (1), chặn máy trạm kéo driver từ máy chủ share.",
                    RecommendedPreset = FixPresetId.Fix0x00000bcb
                }
            },
            {
                5, new ErrorCodeInfo
                {
                    Code = 5,
                    HexCode = "0x00000005",
                    Name = "ERROR_ACCESS_DENIED",
                    SummaryVi = "Từ chối truy cập (Access Denied / 拒绝访问)",
                    RootCauseVi = "Chưa lưu Credential đăng nhập tới máy chủ Share, Guest Auth SMB bị chặn, hoặc thiếu quyền Share/Print trên Host.",
                    RecommendedPreset = FixPresetId.FixAllowInsecureGuestAuth
                }
            },
            {
                53, new ErrorCodeInfo
                {
                    Code = 53,
                    HexCode = "0x00000035",
                    Name = "ERROR_BAD_NETPATH",
                    SummaryVi = "Không tìm thấy đường dẫn mạng (Network path not found)",
                    RootCauseVi = "Sai tên máy chủ/IP, máy chủ tắt, hoặc Firewall chặn cổng SMB 445.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                86, new ErrorCodeInfo
                {
                    Code = 86,
                    HexCode = "0x00000056",
                    Name = "ERROR_INVALID_PASSWORD",
                    SummaryVi = "Sai mật khẩu đăng nhập máy chủ Share",
                    RootCauseVi = "Mật khẩu lưu trong Windows Credential Manager không khớp với tài khoản trên máy chủ.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1219, new ErrorCodeInfo
                {
                    Code = 1219,
                    HexCode = "0x000004c3",
                    Name = "ERROR_SESSION_CREDENTIAL_CONFLICT",
                    SummaryVi = "Xung đột phiên đăng nhập SMB tới cùng một máy chủ (Error 1219)",
                    RootCauseVi = "Windows đã có phiên SMB tới máy chủ này bằng tài khoản khác. Cần ngắt kết nối cũ (net use /delete) trước khi đăng nhập mới.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1326, new ErrorCodeInfo
                {
                    Code = 1326,
                    HexCode = "0x0000052e",
                    Name = "ERROR_LOGON_FAILURE",
                    SummaryVi = "Sai tên đăng nhập hoặc mật khẩu (Logon Failure)",
                    RootCauseVi = "Tài khoản/mật khẩu không đúng hoặc tài khoản trên Host bị khóa.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1722, new ErrorCodeInfo
                {
                    Code = 1722,
                    HexCode = "0x000006ba",
                    Name = "RPC_S_SERVER_UNAVAILABLE",
                    SummaryVi = "RPC Server không khả dụng (0x000006ba)",
                    RootCauseVi = "Dịch vụ Print Spooler trên Client hoặc Host bị dừng, hoặc Firewall chặn cổng RPC 135 / Dynamic RPC ports.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                64, new ErrorCodeInfo
                {
                    Code = 64,
                    HexCode = "0x00000040",
                    Name = "ERROR_NETNAME_DELETED",
                    SummaryVi = "Mất kết nối SMB / Bị chặn bởi SMB Signing trên Win11 24H2 (0x00000040)",
                    RootCauseVi = "Windows 11 24H2 bật bắt buộc SMB Signing (RequireSecuritySignature = 1) khiến không kết nối được máy chủ Share cũ hoặc NAS.",
                    RecommendedPreset = FixPresetId.FixSmbSigningWin11
                }
            },
            {
                50, new ErrorCodeInfo
                {
                    Code = 50,
                    HexCode = "0x00000032",
                    Name = "ERROR_NOT_SUPPORTED",
                    SummaryVi = "Yêu cầu không được hỗ trợ (SMB Signing / Guest bị chặn - 0x00000032)",
                    RootCauseVi = "Chính sách SMB Signing hoặc Guest Auth trên Windows 11 24H2 chặn kết nối tới máy chủ Share cũ.",
                    RecommendedPreset = FixPresetId.FixSmbSigningWin11
                }
            },
            {
                1272, new ErrorCodeInfo
                {
                    Code = 1272,
                    HexCode = "0x000004f8",
                    Name = "ERROR_SMB_GUEST_LOGON_BLOCKED",
                    SummaryVi = "Windows chặn vào share bằng tài khoản Guest",
                    RootCauseVi = "Máy chủ share không yêu cầu mật khẩu, còn Windows trên máy này không cho vào kiểu đó. Cách an toàn là tạo tài khoản share trên Host rồi lưu tài khoản đó ở máy này.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1327, new ErrorCodeInfo
                {
                    Code = 1327,
                    ManualGuide = GuideId.HostAccount,
                    HexCode = "0x0000052f",
                    Name = "ERROR_ACCOUNT_RESTRICTION",
                    SummaryVi = "Tài khoản bị hạn chế, thường do mật khẩu trống",
                    RootCauseVi = "Windows trên Host đang chặn tài khoản không mật khẩu vào qua mạng. Trên Host, mở \"Máy này share máy in\", tab \"Tài khoản share\" và bấm \"Cho phép\" ở mục \"Tài khoản không mật khẩu\", hoặc đặt mật khẩu cho tài khoản.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1330, new ErrorCodeInfo
                {
                    Code = 1330,
                    ManualGuide = GuideId.HostAccount,
                    HexCode = "0x00000532",
                    Name = "ERROR_PASSWORD_EXPIRED",
                    SummaryVi = "Mật khẩu của tài khoản trên Host đã hết hạn",
                    RootCauseVi = "Hãy đổi mật khẩu trên Host, hoặc dùng tài khoản share do app tạo vì mật khẩu của tài khoản đó không hết hạn.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1331, new ErrorCodeInfo
                {
                    Code = 1331,
                    ManualGuide = GuideId.HostAccount,
                    HexCode = "0x00000533",
                    Name = "ERROR_ACCOUNT_DISABLED",
                    SummaryVi = "Tài khoản trên Host đang bị vô hiệu hóa",
                    RootCauseVi = "Hãy bật lại tài khoản trên Host, hoặc dùng tài khoản khác. Nếu đang dùng guest: trên Host, mở \"Máy này share máy in\", tab \"Tài khoản share\" và bấm \"Tắt\" ở mục \"Hỏi mật khẩu khi vào share\".",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1385, new ErrorCodeInfo
                {
                    Code = 1385,
                    HexCode = "0x00000569",
                    Name = "ERROR_LOGON_TYPE_NOT_GRANTED",
                    SummaryVi = "Tài khoản không được phép đăng nhập qua mạng",
                    RootCauseVi = "Chính sách trên Host chặn tài khoản này vào từ mạng. Trên Host, mở \"Máy này share máy in\", tab \"Tài khoản share\" và tạo một tài khoản để dùng. Nếu đang dùng guest thì bấm \"Tắt\" ở mục \"Hỏi mật khẩu khi vào share\" trong tab đó.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1398, new ErrorCodeInfo
                {
                    Code = 1398,
                    ManualGuide = GuideId.HostAccount,
                    HexCode = "0x00000576",
                    Name = "ERROR_TIME_SKEW",
                    SummaryVi = "Đồng hồ của hai máy lệch nhau quá nhiều",
                    RootCauseVi = "Hãy chỉnh ngày giờ và múi giờ trên cả hai máy.",
                    RecommendedPreset = FixPresetId.None
                }
            },
            {
                1909, new ErrorCodeInfo
                {
                    Code = 1909,
                    HexCode = "0x00000775",
                    Name = "ERROR_ACCOUNT_LOCKED_OUT",
                    SummaryVi = "Tài khoản trên Host đang bị khóa do nhập sai mật khẩu nhiều lần",
                    RootCauseVi = "Trên Host, mở \"Máy này share máy in\", tab \"Tài khoản share\" và bấm \"Mở khóa ngay\", rồi lưu lại mật khẩu đúng ở máy này.",
                    RecommendedPreset = FixPresetId.None
                }
            }
        };

        /// <summary>Every code the app can explain, in the order of the codes.</summary>
        public static IReadOnlyList<ErrorCodeInfo> All
        {
            get { return Map.Values.OrderBy(i => i.Code).ToList(); }
        }

        /// <summary>
        /// Normalizes both Win32 error codes (e.g. 0x0000070d) and HRESULTs (e.g. 0x8007070d -> 0x0000070d).
        /// </summary>
        public static int NormalizeWin32Code(int code)
        {
            uint u = (uint)code;
            if ((u & 0xFFFF0000u) == 0x80070000u)
            {
                return (int)(u & 0x0000FFFFu);
            }
            return code;
        }

        public static ErrorCodeInfo Lookup(int code)
        {
            int normalized = NormalizeWin32Code(code);
            ErrorCodeInfo info;
            if (Map.TryGetValue(normalized, out info))
            {
                return info;
            }

            return new ErrorCodeInfo
            {
                Code = normalized,
                HexCode = string.Format("0x{0:X8}", normalized),
                Name = "WIN32_ERROR",
                SummaryVi = string.Format("Mã lỗi hệ thống Windows 0x{0:X8} ({1})", normalized, normalized),
                RootCauseVi = "Kiểm tra chi tiết trong Event Log (Microsoft-Windows-PrintService/Operational) hoặc chạy \"Kiểm tra 7 tầng\".",
                RecommendedPreset = FixPresetId.None
            };
        }

        public static ErrorCodeInfo Search(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;
            string q = query.Trim();

            // 1. Try parsing hex (e.g. 0x0000070d, 0x8007070d, 70d, 11b) or decimal
            string hexCandidate = q.StartsWith("0x", System.StringComparison.OrdinalIgnoreCase)
                ? q.Substring(2)
                : q;

            int parsedDec;
            if (!q.StartsWith("0x", System.StringComparison.OrdinalIgnoreCase) && int.TryParse(q, out parsedDec))
            {
                int norm = NormalizeWin32Code(parsedDec);
                ErrorCodeInfo exact;
                if (Map.TryGetValue(norm, out exact)) return exact;
            }

            uint parsedHex;
            if (uint.TryParse(hexCandidate, System.Globalization.NumberStyles.HexNumber, null, out parsedHex))
            {
                int norm = NormalizeWin32Code(unchecked((int)parsedHex));
                ErrorCodeInfo exact;
                if (Map.TryGetValue(norm, out exact)) return exact;
                return Lookup(norm);
            }

            // 2. Fallback keyword search across Name, HexCode, SummaryVi, RootCauseVi
            foreach (var kv in Map)
            {
                var info = kv.Value;
                if ((!string.IsNullOrEmpty(info.HexCode) && info.HexCode.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(info.Name) && info.Name.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(info.SummaryVi) && info.SummaryVi.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(info.RootCauseVi) && info.RootCauseVi.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return info;
                }
            }

            return null;
        }
    }
}
