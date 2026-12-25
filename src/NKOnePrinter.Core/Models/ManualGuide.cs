using System.Collections.Generic;
using System.Linq;

namespace NKOnePrinter.Core.Models
{
    /// <summary>What a person has to repair by hand, because no program can do it.</summary>
    public enum GuideId
    {
        None,
        PrinterError,
        PaperJam,
        PaperFeed,
        Streaks,
        FaintPrint,
        BlankPage,
        Smear,
        SharePrinter,
        HostAccount,
        ProtectedPrint,
        MakerDriver,
        WrongCharacters,
        WindowsUpdate,
        DiskFull,
        CanonCapt,
        DuplicateSid
    }

    public class ManualGuide
    {
        public GuideId Id { get; set; }
        public string Title { get; set; }
        /// <summary>How to recognize the problem.</summary>
        public string Symptom { get; set; }
        /// <summary>Where the work is done.</summary>
        public string Place { get; set; }
        /// <summary>True for a problem inside the printer, false for a setting in Windows.</summary>
        public bool IsAtPrinter { get; set; }
        /// <summary>What can hurt the person, the printer or the data. Null when nothing can.</summary>
        public string Caution { get; set; }
        /// <summary>Small picture that shows the problem.</summary>
        public string Sample { get; set; }
        /// <summary>Moving pictures that show the whole repair, best first.</summary>
        public string[] Animations { get; set; } = new string[0];
        public GuideStep[] Steps { get; set; }
        /// <summary>What to do when the steps did not help.</summary>
        public string IfNotFixed { get; set; }
        public GuideLink[] Links { get; set; } = new GuideLink[0];

        public string SamplePath { get { return ManualGuideCatalog.PathOf(Sample); } }
        public IEnumerable<string> AnimationPaths { get { return Animations.Select(ManualGuideCatalog.PathOf); } }
    }

    public class GuideStep
    {
        public int Number { get; set; }
        public string Text { get; set; }
        public string Image { get; set; }
        /// <summary>A Windows screen that belongs to this step.</summary>
        public GuideTool Tool { get; set; }

        public string NumberText { get { return Number + "."; } }
        public string ImagePath { get { return ManualGuideCatalog.PathOf(Image); } }
        public bool HasTool { get { return Tool != null; } }
        public string ToolText { get { return Tool == null ? string.Empty : Tool.Text; } }
    }

    public class GuideTool
    {
        public string Text { get; set; }
        public string FileName { get; set; }
        public string Arguments { get; set; }
    }

    public class GuideLink
    {
        public string Title { get; set; }
        public string Url { get; set; }
        public bool IsVideo { get; set; }

        public string KindText { get { return IsVideo ? "Video" : "Trang web"; } }
        public string ButtonText { get { return IsVideo ? "Xem video" : "Mở trang"; } }
    }

    /// <summary>
    /// The guides shown in the app. Steps follow the pages of the printer makers and Microsoft in <see cref="ManualGuide.Links"/>.
    /// Pictures are in Assets/Guides of the app. Windows pictures are real screens of build 26100.
    /// </summary>
    public static class ManualGuideCatalog
    {
        private const string AtPrinter = "Làm tại máy in";
        private const string OnHost = "Làm trên máy Host";

        private static readonly GuideTool Printers = new GuideTool { Text = "Mở danh sách máy in", FileName = "control.exe", Arguments = "printers" };
        private static readonly GuideTool PrinterSettings = Settings("Mở cài đặt máy in", "printers");

        private static readonly GuideLink BrotherQuality = Page("Brother: bảng lỗi bản in và cách xử lý (tiếng Anh)", "https://support.brother.com/g/s/id/htmldoc/mfc/cv_mfcl2750dw/asoce/html/GUID-EEC1EE16-C8ED-4BC3-B3C4-27B0AACF0D44_349.html");
        private static readonly GuideLink HpQuality = Page("HP LaserJet Pro: xử lý bản in xấu (tiếng Anh)", "https://support.hp.com/us-en/document/ish_6747730-6747774-16");
        private static readonly GuideLink CanonDriver = Page("Canon: driver LBP2900/2900B 64-bit", "https://vn.canon/vi/support/0100278201");

        public static readonly IReadOnlyList<ManualGuide> All = new[]
        {
            Printer(new ManualGuide
            {
                Id = GuideId.PrinterError,
                Title = "Máy in báo lỗi hoặc nháy đèn",
                Symptom = "Đèn đỏ hoặc cam, báo hết giấy, hết mực, mở nắp",
                Sample = "mau-loi.png",
                Steps = Steps(
                    "Đọc chữ trên màn hình máy in. Máy không có màn hình thì xem đèn nào đang sáng: thường là đèn giấy, đèn mực hoặc đèn báo lỗi.",
                    "Báo hết giấy: nạp thêm giấy, chỉnh thanh chặn sát mép giấy.",
                    "Báo mở nắp: mở hết các nắp rồi đóng lại đến khi nghe tiếng khớp. Hộp mực lắp chưa hết cũng làm nắp không đóng kín.",
                    "Báo hết mực hoặc không nhận hộp mực: lấy hộp mực ra, kiểm tra còn sót băng dán không, rồi lắp lại cho khớp. Hết mực thật thì thay hộp mực.",
                    "Vẫn báo lỗi: tắt máy in, rút dây nguồn, chờ 30 giây rồi bật lại.",
                    "Không cần xóa hàng đợi. Lệnh đang chờ tự in tiếp khi máy in hết lỗi."),
                IfNotFixed = "Nếu máy báo kẹt giấy, xem hướng dẫn \"Kẹt giấy\". Nếu đèn vẫn nháy, tra kiểu nháy đèn trong sách hướng dẫn của đúng model."
            }),
            Printer(new ManualGuide
            {
                Id = GuideId.PaperJam,
                Title = "Kẹt giấy",
                Symptom = "Giấy dừng giữa chừng, máy báo Paper jam",
                Sample = "mau-jam.png",
                Animations = new[] { "jam.gif" },
                Caution = "Cụm sấy bên trong rất nóng khi máy vừa in. Tắt máy, rút dây nguồn và chờ nguội rồi mới đưa tay vào.",
                Steps = Steps(
                    "Tắt máy in, rút dây nguồn, chờ nguội.",
                    "Mở nắp máy trước. Đừng giật tờ giấy đang thò ra ở khe ra giấy khi nắp còn đóng.",
                    Step("Lấy hộp mực ra, đặt chỗ phẳng và che khỏi ánh sáng. Không chạm vào trống và các chân kim loại.", "parts.png"),
                    "Nắm mép giấy đang lộ ra bằng hai tay, kéo thẳng và chậm. Kéo lệch hoặc giật mạnh sẽ làm rách giấy.",
                    "Tìm mảnh giấy còn sót ở đường giấy đi, nắp sau và khay in hai mặt (nếu có). Một mảnh nhỏ cũng đủ làm máy báo kẹt.",
                    "Lắp hộp mực đến khi khớp, đóng nắp, xếp lại giấy rồi bật máy."),
                IfNotFixed = "Không còn giấy mà vẫn báo kẹt thì có thể lỗi cảm biến giấy hoặc cụm sấy, cần thợ sửa. Hay kẹt lại thì xem hướng dẫn \"Không kéo giấy hoặc kéo nhiều tờ\".",
                Links = new[]
                {
                    Video("Brother: lấy giấy kẹt bên trong máy", "BwuXqBG_xnM"),
                    Video("Brother: lấy giấy kẹt phía sau máy", "ndE3geCWLqU"),
                    Page("Canon: lấy giấy kẹt, máy in laser (tiếng Anh)", "https://in.canon/en/support/8201472000")
                }
            }),
            Printer(new ManualGuide
            {
                Id = GuideId.PaperFeed,
                Title = "Không kéo giấy hoặc kéo nhiều tờ",
                Symptom = "Máy kêu mà giấy không vào, hoặc vào 2, 3 tờ một lúc",
                Sample = "mau-feed.png",
                Animations = new[] { "load.gif", "feed.gif" },
                Caution = "Tắt máy và rút dây nguồn trước khi lau. Không để nước nhỏ vào trong máy.",
                Steps = Steps(
                    "Lấy giấy ra, bỏ tờ ẩm, cong hoặc nhăn. Xòe giấy cho tơi rồi gõ mép cho bằng.",
                    "Nạp lại, không vượt vạch tối đa của khay. Chỉnh hai thanh chặn sát mép giấy, không ép cong giấy.",
                    "In thử. Vẫn lỗi thì tắt máy, rút điện và tìm trục kéo giấy (quả đào) ở phía trên khay giấy.",
                    "Lau hết mặt cao su bằng khăn không xơ thấm chút nước, vừa lau vừa xoay trục.",
                    "Lau miếng tách giấy nằm đối diện trục. Miếng này bẩn hoặc mòn thì máy kéo nhiều tờ.",
                    "Để khô hẳn rồi nạp giấy in thử."),
                IfNotFixed = "Mặt cao su đã nhẵn bóng hoặc nứt thì lau không hết lỗi. Hãy thay trục kéo giấy và miếng tách giấy đúng model.",
                Links = new[]
                {
                    Video("Brother: lau trục kéo giấy", "cFheMEVLSRM"),
                    Page("HP LaserJet Pro M26: máy không kéo giấy (tiếng Anh)", "https://support.hp.com/us-en/product/hp-laserjet-pro-mfp-m25-m27-series/9365411/document/c05305871")
                }
            }),
            Printer(new ManualGuide
            {
                Id = GuideId.Streaks,
                Title = "Vệt đen hoặc chấm đen",
                Symptom = "Vệt dọc trang, hoặc chấm lặp lại cách đều nhau",
                Sample = "mau-streak.png",
                Animations = new[] { "corona.gif" },
                Caution = "Không chạm tay vào mặt trống và không để trống ngoài ánh sáng lâu.",
                Steps = Steps(
                    "In một trang thử. Chấm lặp lại cách đều nhau thường do trống bị bẩn hoặc xước. Vệt dọc liền thường do dây corona, trống hoặc hộp mực bẩn.",
                    "Tắt máy, chờ nguội, mở nắp và lấy hộp mực ra.",
                    "Máy Brother và máy có cụm trống rời: trượt lẫy xanh trên cụm trống qua lại vài lần để lau dây corona, rồi đưa lẫy về đúng vị trí gốc.",
                    Step("Canon LBP2900 và nhiều máy HP: trống nằm ngay trong hộp mực. Nhìn mặt trống xem có vết xước hoặc mực dính không.", "parts.png"),
                    "Lau mực vương trong khoang máy bằng khăn khô, không xơ.",
                    "Lắp lại và in vài trang trắng, sau đó in thử."),
                IfNotFixed = "Còn vệt thì thay hộp mực. Máy có trống rời thì thay cụm trống nếu đã thay hộp mực mà vẫn còn.",
                Links = new[] { Video("Brother: lau dây corona trong cụm trống", "C5UqeMEUaKc"), BrotherQuality, HpQuality }
            }),
            Printer(new ManualGuide
            {
                Id = GuideId.FaintPrint,
                Title = "Bản in mờ",
                Symptom = "Chữ nhạt cả trang hoặc nhạt một bên",
                Sample = "mau-faint.png",
                Animations = new[] { "shake.gif" },
                Steps = Steps(
                    Step("Trong Printing preferences của máy in, tắt chế độ tiết kiệm mực. Tùy hãng, mục này tên là Toner Save, EconoMode hoặc Draft.", null, Printers),
                    "Tắt máy in, mở nắp, lấy hộp mực ra.",
                    "Cầm hai đầu hộp mực, nghiêng qua lại nhẹ tay 5 đến 6 lần để mực dàn đều. Không chạm vào trống.",
                    "Lắp lại cho khớp rồi in thử."),
                IfNotFixed = "Đậm lên được một lúc rồi mờ lại là sắp hết mực, cần thay hộp mực. Hộp mực mới mà vẫn mờ thì thử giấy khác, khô và phẳng.",
                Links = new[] { Page("Canon: bản in mờ hoặc có vệt trắng (tiếng Anh)", "https://hk.canon/en/support/8201475600"), BrotherQuality, HpQuality }
            }),
            Printer(new ManualGuide
            {
                Id = GuideId.BlankPage,
                Title = "In ra giấy trắng",
                Symptom = "Giấy ra bình thường nhưng không có chữ",
                Sample = "mau-blank.png",
                Animations = new[] { "tape.gif" },
                Steps = Steps(
                    "In một trang thử. Trang thử có chữ thì máy in bình thường, lỗi nằm ở file hoặc phần mềm đang in.",
                    "Trang thử cũng trắng: tắt máy, lấy hộp mực ra.",
                    "Hộp mực mới: tìm đầu băng niêm phong ở cạnh hộp, giữ hộp mực và kéo băng thẳng ra cho hết. Kéo chéo dễ làm đứt băng.",
                    "Tháo mọi miếng nhựa hoặc giấy bảo vệ còn dính trên hộp mực.",
                    "Lắp lại đến khi khớp, đóng nắp rồi in thử."),
                IfNotFixed = "Vẫn trắng thì thử một hộp mực khác. Hộp mực tốt mà vẫn trắng là lỗi bên trong máy in, cần thợ sửa.",
                Links = new[] { Page("Canon: thay hộp mực và rút băng niêm phong (tiếng Anh)", "https://my.canon/en/support/8200136700"), HpQuality }
            }),
            Printer(new ManualGuide
            {
                Id = GuideId.Smear,
                Title = "Mực lem, chà tay là bong",
                Symptom = "Chữ dính ra tay hoặc nhòe thành vệt",
                Sample = "mau-smear.png",
                Caution = "Không tự tháo cụm sấy. Bộ phận này rất nóng và có điện áp cao.",
                Steps = Steps(
                    "Đổi sang giấy in thường, khô và phẳng. Giấy ẩm, giấy quá dày hoặc giấy trơn làm mực không bám.",
                    Step("Trong Printing preferences, chọn đúng loại giấy đang dùng ở mục Media type hoặc Paper type. Giấy dày thì chọn Thick để máy sấy kỹ hơn.", null, Printers),
                    "Một số máy Brother có hai cần gạt xanh bên trong nắp sau. Khi in giấy thường, hai cần này phải ở vị trí gạt lên.",
                    Step("Lau mực vương trong khoang máy bằng khăn khô khi máy đã nguội, rồi in vài trang trắng.", "parts.png")),
                IfNotFixed = "Đúng loại giấy mà mực vẫn bong là cụm sấy yếu hoặc hỏng, cần thợ thay.",
                Links = new[] { BrotherQuality, HpQuality }
            }),

            new ManualGuide
            {
                Id = GuideId.SharePrinter,
                Title = "Bật share và cho phép in",
                Symptom = "Host chưa share máy in, hoặc máy trạm bị từ chối in",
                Place = OnHost,
                Steps = Steps(
                    "Cách nhanh nhất: vào \"Máy này share máy in\", tab \"Máy in\" trong app, bấm \"Share\" rồi \"Cho phép in\" nếu có. Các bước dưới đây là làm tay trong Windows.",
                    Step("Mở danh sách máy in, bấm chuột phải vào máy in rồi chọn Printer properties. Đừng nhầm với Properties ở cuối menu.", "devices.png", Printers),
                    Step("Mở tab Sharing, tick Share this printer. Đặt Share name ngắn, không dấu, không khoảng trắng.", "sharing.png"),
                    Step("Mở tab Security, chọn Everyone rồi tick Allow ở dòng Print. Muốn giới hạn người in thì bấm Add và chỉ thêm tài khoản share.", "security.png"),
                    "Bấm OK, rồi vào \"Máy này share máy in\", tab \"Điều kiện\" trong app để kiểm tra lại."),
                IfNotFixed = "Không bấm được các ô thì Windows đang cần quyền quản trị. Bấm nút Change Sharing Options trong tab Sharing trước.",
                Links = new[] { Page("Microsoft: chia sẻ máy in trong mạng (tiếng Anh)", "https://support.microsoft.com/en-us/windows/hardware/printer/share-a-printer-as-a-network-printer") }
            },
            new ManualGuide
            {
                Id = GuideId.HostAccount,
                Title = "Tài khoản Host bị tắt, hết hạn, trống mật khẩu",
                Symptom = "Đăng nhập báo tài khoản bị hạn chế, hoặc hai máy lệch giờ",
                Place = OnHost,
                Caution = "Đặt lại mật khẩu của tài khoản đang có người dùng có thể làm mất file đã mã hóa và mật khẩu lưu trong Windows của người đó. An toàn hơn là tạo tài khoản share riêng trong app.",
                Steps = Steps(
                    "Cách nhanh nhất: vào \"Máy này share máy in\", tab \"Tài khoản share\" và tạo một tài khoản riêng để in. Cách này dùng được cả trên Windows Home.",
                    Step("Muốn sửa tài khoản cũ: mở Local Users and Groups, chọn Users rồi bấm đúp vào tài khoản. Windows Home không có công cụ này.", null, new GuideTool { Text = "Mở Users and Groups", FileName = "mmc.exe", Arguments = "lusrmgr.msc" }),
                    Step("Bỏ tick Account is disabled nếu tài khoản đang bị tắt. Tick Password never expires để mật khẩu không hết hạn.", "user.png"),
                    "Tài khoản chưa có mật khẩu: bấm chuột phải vào tài khoản, chọn Set Password. Muốn giữ tài khoản không mật khẩu thì vào \"Máy này share máy in\", tab \"Tài khoản share\" và bấm \"Cho phép\" ở mục \"Tài khoản không mật khẩu\".",
                    Step("Lệch giờ: trên cả hai máy, mở Date & time, chọn đúng múi giờ, bật Set time automatically rồi kéo xuống bấm Sync now.", "clock.png", Settings("Mở Date & time", "dateandtime")),
                    "Trên máy trạm, vào \"Máy này cần in\", tab \"Tài khoản đã lưu\" và lưu lại tài khoản vừa sửa.")
            },
            new ManualGuide
            {
                Id = GuideId.ProtectedPrint,
                Title = "Tắt Windows protected print mode",
                Symptom = "Windows 11 không cho cài driver của hãng",
                Place = "Làm trên máy bị chặn driver",
                Steps = Steps(
                    Step("Mở Settings > Bluetooth & devices > Printers & scanners, kéo xuống Printer preferences.", null, PrinterSettings),
                    Step("Ở dòng Windows protected print mode, bấm Turn off rồi chọn Yes. Nút ghi Set Up như trong hình nghĩa là chế độ này đã tắt.", "wpp.png"),
                    "Xóa máy in rồi thêm lại với driver của hãng. Máy in thêm khi chế độ này còn bật sẽ vẫn dùng driver của Windows."),
                IfNotFixed = "Không bấm được nút này nghĩa là policy của công ty đang bật nó. Hãy nhờ người quản trị tắt.",
                Links = new[] { Page("Microsoft: Windows protected print mode (tiếng Anh)", "https://learn.microsoft.com/en-us/windows/modern-print/windows-protected-print-mode/windows-protected-print-mode") }
            },
            new ManualGuide
            {
                Id = GuideId.MakerDriver,
                Title = "Tải đúng driver của hãng",
                Symptom = "Chưa có driver, hoặc đang dùng driver có sẵn của Windows",
                Place = "Làm trên máy cắm máy in",
                Caution = "Chỉ tải từ trang của hãng. Các trang gom driver hay kèm phần mềm quảng cáo hoặc mã độc.",
                Steps = Steps(
                    "Xem đúng tên model in trên thân máy, ví dụ LBP2900 hoặc HL-L2321D.",
                    Step("Xem System type để biết Windows là 64-bit, 32-bit hay ARM.", "about.png", Settings("Mở About", "about")),
                    "Mở trang của hãng ở cuối hướng dẫn, tìm model và chọn đúng phiên bản Windows.",
                    "Rút cáp USB của máy in, trừ khi hãng hướng dẫn khác.",
                    "File tải về là bộ cài: chạy file và cắm USB khi được yêu cầu. File là gói nén có .inf: giải nén rồi cài trong app ở \"Hàng đợi và driver\", tab \"Driver\".",
                    "In một trang thử."),
                IfNotFixed = "Hãng không có driver cho Windows mới thì thử bản mới nhất của Windows cũ hơn. Trang của Canon chưa ghi hỗ trợ Windows 11 cho LBP2900, nên hãy in thử trước khi dùng cho cả công ty.",
                Links = new[]
                {
                    CanonDriver,
                    Page("Canon Việt Nam: tìm driver theo model", "https://vn.canon/vi/support"),
                    Page("HP: tìm driver theo model", "https://support.hp.com/us-en/drivers"),
                    Page("Brother: tìm driver theo model", "https://support.brother.com")
                }
            },
            new ManualGuide
            {
                Id = GuideId.WrongCharacters,
                Title = "In ra ký tự lạ hoặc thiếu nội dung",
                Symptom = "Chữ thành ký hiệu, mất hình, mất một phần trang",
                Place = "Làm trên máy đang in",
                Steps = Steps(
                    "Trong app, vào \"Sửa lỗi in\", chọn \"In ra sai\" rồi in một trang thử.",
                    "Trang thử đúng: lỗi ở file. Xuất file ra PDF rồi in từ PDF. Nếu in PDF vẫn sai trong Adobe Reader, bấm Advanced trong cửa sổ in và chọn Print As Image.",
                    "Trang thử cũng sai: tắt máy in, xóa hàng đợi trong \"Hàng đợi và driver\", rồi bật lại máy in. Một lệnh in hỏng giữa chừng có thể làm các trang sau in ra ký hiệu.",
                    Step("Vẫn sai: mở Printer properties, tab Advanced, xem ô Driver có đúng model không.", "advanced.png", Printers),
                    "Sai model thì tải và cài đúng driver, xem hướng dẫn \"Tải đúng driver của hãng\"."),
                IfNotFixed = "Mọi file từ mọi máy đều in sai thì thử cáp USB khác, sau đó mang máy in đi kiểm tra."
            },
            new ManualGuide
            {
                Id = GuideId.WindowsUpdate,
                Title = "Lỗi in sau khi cập nhật Windows",
                Symptom = "0x0000007c, 0x000006e4, hoặc một số file Word không in được",
                Place = "Làm trên cả hai máy",
                Caution = "Không nên gỡ bản cập nhật bảo mật để sửa lỗi in. Hãy cài bản sửa mới hơn.",
                Steps = Steps(
                    Step("Mở Windows Update, bấm Check for updates và cài hết. Làm trên cả Host và máy trạm để hai máy có cùng mức bản vá.", "update.png", Settings("Mở Windows Update", "windowsupdate")),
                    "Khởi động lại cả hai máy, kể cả khi Windows không yêu cầu.",
                    "Trong app, vào \"Nâng cao\", tab \"Windows\" để xem bản cập nhật nào từng gây lỗi in và số KB của bản sửa.",
                    "Lỗi 0x0000007c hoặc 0x000006e4 vẫn còn: cài driver trên máy trạm trước, cùng phiên bản với Host, rồi thêm lại máy in.",
                    "Một file Word không in được trong khi file khác in được: đây là lỗi của bản cập nhật tháng 11/2026 với hình có chiều rộng hoặc cao bằng 0. Trong lúc chờ cài bản sửa, lưu file ra PDF rồi in PDF."),
                IfNotFixed = "Dịch vụ in không chạy trên máy có Forcepoint DLP thì cần người quản trị xử lý. Đừng tự gỡ Forcepoint.",
                Links = new[] { Page("Bản sửa lỗi in tháng 12/2026 (The Back Room Tech, tiếng Anh)", "https://thebackroomtech.com/microsoft-fixes-printing-failures-november-windows-security-updates/") }
            },
            new ManualGuide
            {
                Id = GuideId.DiskFull,
                Title = "Ổ đĩa đầy nên không in được",
                Symptom = "Bấm in mà lệnh không vào hàng đợi",
                Place = "Làm trên máy bị đầy ổ đĩa",
                Caution = "Xem kỹ trước khi xóa. Mục Downloads trong Temporary files là file bạn đã tải về, không phải file rác.",
                Steps = Steps(
                    Step("Mở Settings > System > Storage và bấm Temporary files.", "storage.png", Settings("Mở Storage", "storagesense")),
                    "Bỏ tick Downloads nếu còn cần file trong đó. Tick các mục còn lại muốn xóa rồi bấm Remove files.",
                    "Dọn Recycle Bin và chuyển file lớn như video sang ổ khác.",
                    "Còn trống ít nhất 1 GB thì in lại. Nếu vẫn không in, khởi động lại dịch vụ in ở \"Hàng đợi và driver\"."),
                Links = new[] { Page("Microsoft: dọn ổ đĩa bằng Storage Sense (tiếng Anh)", "https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/manage-drive-space-with-storage-sense") }
            },
            new ManualGuide
            {
                Id = GuideId.CanonCapt,
                Title = "Canon LBP2900 treo \"Please wait a moment\"",
                Symptom = "Cửa sổ trạng thái Canon đứng yên, lệnh in không chạy",
                Place = "Làm trên máy đang in và máy cắm máy in",
                Steps = Steps(
                    "Trong app, vào \"Hàng đợi và driver\", ở dòng Canon CAPT bấm \"Khởi động lại\" để đóng cửa sổ đang treo.",
                    "Cũng ở trang này, hủy lệnh in bị kẹt rồi khởi động lại dịch vụ in.",
                    "Tắt máy in, rút cáp USB, chờ 10 giây rồi cắm lại và bật máy. Cắm thẳng vào máy tính, không qua bộ chia USB.",
                    "In thử trên máy Host trước. Host in được mà máy trạm không in được thì lỗi nằm ở máy trạm.",
                    "Trên máy trạm: cài driver Canon, rồi vào \"Máy này cần in\", thêm máy in bằng cách Local Port.",
                    "Host cũng không in được: gỡ driver Canon, rút cáp USB, cài lại driver rồi mới cắm cáp."),
                Links = new[] { CanonDriver }
            },
            new ManualGuide
            {
                Id = GuideId.DuplicateSid,
                Title = "Hai máy trùng SID do ghost Windows",
                Symptom = "Mật khẩu đúng nhưng Windows vẫn hỏi mãi",
                Place = "Làm trên một trong hai máy",
                Caution = "Cách sửa này xóa Windows đang có trên máy. Sao lưu dữ liệu trước. Không dùng phần mềm đổi SID và không chạy Sysprep trên máy đang làm việc, vì có thể làm hỏng Windows và phần mềm đã cài.",
                Steps = Steps(
                    "Kiểm tra cho chắc: trong app, vào \"Nâng cao\", tab \"So sánh hai máy\". Chỉ làm tiếp khi app báo hai máy trùng SID.",
                    "Chọn máy dễ cài lại hơn, thường là máy trạm. Chỉ cần sửa một máy trong mỗi cặp trùng nhau.",
                    "Sao lưu dữ liệu, ghi lại phần mềm và bản quyền đang dùng.",
                    "Cài lại Windows từ bộ cài của Microsoft, không dùng lại bản ghost cũ.",
                    "Lần sau muốn ghost nhiều máy: chạy Sysprep với tùy chọn Generalize trên máy mẫu trước khi tạo bản ghost. Mỗi máy sẽ tự có SID riêng."),
                IfNotFixed = "Chưa cài lại được ngay thì tạm cắm máy in vào một máy không trùng SID, hoặc dùng máy in có cổng mạng.",
                Links = new[] { Page("Microsoft: lỗi đăng nhập do trùng SID (tiếng Anh)", "https://support.microsoft.com/topic/kerberos-and-ntlm-authentication-failures-due-to-duplicate-sids-76f7394d-c460-4882-9ed1-d27e0960f949") }
            }
        };

        public static ManualGuide Get(GuideId id)
        {
            return All.FirstOrDefault(g => g.Id == id);
        }

        internal static string PathOf(string file)
        {
            return file == null ? null : "pack://application:,,,/Assets/Guides/" + file;
        }

        private static ManualGuide Printer(ManualGuide guide)
        {
            guide.IsAtPrinter = true;
            guide.Place = AtPrinter;
            return guide;
        }

        /// <summary>Takes plain texts and steps with a picture or a tool, and numbers them.</summary>
        private static GuideStep[] Steps(params object[] steps)
        {
            var all = steps.Select(s => s as GuideStep ?? new GuideStep { Text = (string)s }).ToArray();
            for (int i = 0; i < all.Length; i++) all[i].Number = i + 1;
            return all;
        }

        private static GuideStep Step(string text, string image, GuideTool tool = null)
        {
            return new GuideStep { Text = text, Image = image, Tool = tool };
        }

        private static GuideTool Settings(string text, string page)
        {
            return new GuideTool { Text = text, FileName = "ms-settings:" + page, Arguments = string.Empty };
        }

        private static GuideLink Video(string title, string youTubeId)
        {
            return new GuideLink { Title = title, Url = "https://www.youtube.com/watch?v=" + youTubeId, IsVideo = true };
        }

        private static GuideLink Page(string title, string url)
        {
            return new GuideLink { Title = title, Url = url };
        }
    }
}
