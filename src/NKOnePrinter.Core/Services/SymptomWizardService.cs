using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;
using NKOnePrinter.Core.Native;

namespace NKOnePrinter.Core.Services
{
    /// <summary>What the symptom checks read from this PC and the host. Every call is read-only.</summary>
    public interface ISymptomProbe
    {
        bool IsSpoolerRunning();
        List<string> Resolve(string host);
        bool IsPortOpen(string host, int port);
        bool HasSavedCredential(string host);
        /// <summary>Win32 code of one logon attempt with the saved account. 0 means success.</summary>
        int TryLogin(string host);
        List<string> ListShares(string host, out int error);
        /// <summary>Win32 code of opening a printer by name or path. 0 means success.</summary>
        int OpenPrinter(string name);
        List<PrinterInfoModel> ListPrinters();
        List<PrintJobInfoModel> ListJobs(string printerName);
        bool HasDriver(string driverName, out int error);
        PrinterAddress GetAddress(PrinterInfoModel printer);
        int CountDuplicateSidEvents();
        string GetDefaultPrinter();
        /// <summary>True when a host name or address is this PC.</summary>
        bool IsThisComputer(string host);
        List<string> ListDrivers();
        /// <summary>Null when the drive cannot be read.</summary>
        SpoolDisk GetSpoolDisk();
        List<SpoolerCrash> ListSpoolerCrashes();
        /// <summary>Services the Spooler waits for that cannot start.</summary>
        List<string> ListBrokenSpoolerDependencies();
    }

    public class SystemSymptomProbe : ISymptomProbe
    {
        private readonly IHostProbe _hosts;
        private readonly CredentialService _credentials;
        private readonly SpoolerService _spooler;
        private readonly DriverService _drivers;
        private readonly DesktopUserService _desktopUser;

        public SystemSymptomProbe(IHostProbe hosts, CredentialService credentials, SpoolerService spooler, DriverService drivers, DesktopUserService desktopUser)
        {
            _hosts = hosts;
            _credentials = credentials;
            _spooler = spooler;
            _drivers = drivers;
            _desktopUser = desktopUser;
        }

        public string GetDefaultPrinter() { return _desktopUser.GetDefaultPrinter(); }
        public bool IsThisComputer(string host) { return PrinterLocator.IsThisComputer(host); }
        public SpoolDisk GetSpoolDisk() { return SpoolFolderService.ReadDisk(); }
        public List<SpoolerCrash> ListSpoolerCrashes() { return SpoolerCrashService.ReadRecent(); }
        public List<string> ListBrokenSpoolerDependencies() { return SpoolerCrashService.ListBrokenDependencies(); }

        public List<string> ListDrivers()
        {
            int error;
            return _drivers.ListInstalledDrivers(out error).Select(d => d.Name).ToList();
        }

        public bool IsSpoolerRunning()
        {
            using (var sc = new ServiceController("Spooler")) return sc.Status == ServiceControllerStatus.Running;
        }

        public List<string> Resolve(string host) { return _hosts.Resolve(host); }
        public bool IsPortOpen(string host, int port) { return _hosts.IsPortOpen(host, port); }
        public bool HasSavedCredential(string host) { return _credentials.ListCredentials(host).Count > 0; }
        public int CountDuplicateSidEvents() { return MachineSidService.CountMachineIdMismatchEvents(); }
        public List<PrinterInfoModel> ListPrinters() { return _spooler.ListLocalAndConnectedPrinters(); }

        public int TryLogin(string host)
        {
            var res = _credentials.TestSmbLogin(host);
            return res.Success ? 0 : res.Win32ErrorCode;
        }

        public List<string> ListShares(string host, out int error)
        {
            return WinSpoolNative.EnumeratePrinters(WinSpoolNative.PRINTER_ENUM_NAME, @"\\" + host, out error)
                .Select(p => p.ShareName).Where(s => !string.IsNullOrEmpty(s)).ToList();
        }

        public int OpenPrinter(string name)
        {
            IntPtr handle;
            if (!WinSpoolNative.OpenPrinter(name, out handle, IntPtr.Zero)) return Marshal.GetLastWin32Error();
            WinSpoolNative.ClosePrinter(handle);
            return 0;
        }

        public List<PrintJobInfoModel> ListJobs(string printerName)
        {
            int err;
            return WinSpoolNative.EnumerateJobs(printerName, out err);
        }

        public bool HasDriver(string driverName, out int error)
        {
            return _drivers.ListInstalledDrivers(out error).Any(d => d.Name.Equals(driverName, StringComparison.OrdinalIgnoreCase));
        }

        public PrinterAddress GetAddress(PrinterInfoModel printer)
        {
            return HostRelocationService.Classify(printer.Name, printer.PortName, PrinterPortService.ListTcpPorts());
        }
    }

    /// <summary>
    /// Runs the checks that matter for one symptom, in order, and stops at the first cause with a way to fix it.
    /// </summary>
    public class SymptomWizardService
    {
        private const long DiskFull = 200L * 1024 * 1024;
        private const long DiskLow = 1024L * 1024 * 1024;

        private readonly ISymptomProbe _probe;
        private readonly ShareConditionService _conditions;

        public SymptomWizardService(ISymptomProbe probe, ShareConditionService conditions)
        {
            _probe = probe;
            _conditions = conditions;
        }

        public Task<List<SymptomStep>> RunAsync(SymptomId symptom, string target, Action<SymptomStep> onStep = null)
        {
            return Task.Run(() => Run(symptom, target, onStep));
        }

        public List<SymptomStep> Run(SymptomId symptom, string target, Action<SymptomStep> onStep = null)
        {
            var steps = new List<SymptomStep>();
            foreach (var step in Checks(symptom, (target ?? string.Empty).Trim()))
            {
                step.StepNumber = steps.Count + 1;
                steps.Add(step);
                if (onStep != null) onStep(step);
                if (step.Status == CheckStatus.Error) break;
            }
            return steps;
        }

        private IEnumerable<SymptomStep> Checks(SymptomId symptom, string target)
        {
            var crashes = CheckSpoolerCrashes();
            if (crashes != null) yield return crashes;
            yield return CheckSpooler();

            // Only now, because a stopped spooler lists no printers.
            var printers = _probe.ListPrinters();
            var location = PrinterLocator.Locate(target, printers, _probe.IsThisComputer);
            foreach (var step in PrinterChecks(symptom, target, location, printers))
            {
                step.HostPath = location.HostPath;
                yield return step;
            }
        }

        private IEnumerable<SymptomStep> PrinterChecks(SymptomId symptom, string target, PrinterLocation location, List<PrinterInfoModel> printers)
        {
            if (symptom == SymptomId.NotPrinting || symptom == SymptomId.WrongOutput || symptom == SymptomId.SlowPrinting)
            {
                foreach (var step in InstalledPrinter(symptom, target, location, printers)) yield return step;
                yield break;
            }

            if (location.Place == PrinterPlace.Unknown)
            {
                yield return Error("Máy in cần kiểm tra", target.Length == 0 ? "Chưa chọn máy in." : "Máy này không có máy in tên \"" + target + "\".",
                    @"Chọn máy in trong danh sách ở ô phía trên. Nếu máy in ở máy khác và chưa thêm vào máy này, nhập \\TenMayHost\TenMayIn.");
                yield break;
            }
            if (location.Place == PrinterPlace.ThisComputer)
            {
                foreach (var step in SharedFromHere(symptom, location, printers)) yield return step;
                yield break;
            }
            yield return CheckName(location.Host);
            yield return CheckPorts(location.Host);
            var rest = symptom == SymptomId.PasswordLoop ? PasswordLoop(location.Host, location.Share) : PrinterNotFound(location);
            foreach (var step in rest) yield return step;
        }

        /// <summary>This PC is the host, so another computer has the symptom. Checks what this PC has to offer it.</summary>
        private IEnumerable<SymptomStep> SharedFromHere(SymptomId symptom, PrinterLocation location, List<PrinterInfoModel> printers)
        {
            const string title = "Máy in của máy này";
            const string howTo = "Mở phần Share, đặt tên ngắn, không dấu rồi bấm \"Share\".";
            var printer = location.Printer;
            var shared = printers.Where(p => p.IsShared && !p.Name.StartsWith(@"\\")).ToList();
            if (printer == null && !string.IsNullOrEmpty(location.Share))
            {
                yield return Error(title, location.Text, shared.Count > 0 ? "Máy này đang share: " + string.Join(", ", shared.Select(p => p.ShareName)) + ". Chọn lại ở ô phía trên." : howTo,
                    shared.Count > 0 ? SymptomFix.None : SymptomFix.OpenPrinterShares);
                yield break;
            }
            if (printer != null && !printer.IsShared)
            {
                yield return PrinterSharingService.IsVirtual(printer.PortName, printer.DriverName)
                    ? Error(title, "\"" + printer.Name + "\" chỉ tạo file hoặc fax nên không share cho máy khác được.", "Chọn máy in khác ở ô phía trên.")
                    : WithGuide(GuideId.SharePrinter, Error(title, "\"" + printer.Name + "\" gắn vào máy này nhưng chưa share, nên máy khác không thấy và không vào được.", howTo, SymptomFix.OpenPrinterShares));
                yield break;
            }
            if (shared.Count == 0)
            {
                yield return WithGuide(GuideId.SharePrinter, Error(title, "Máy này chưa share máy in nào.", howTo, SymptomFix.OpenPrinterShares));
                yield break;
            }
            yield return Ok(title, printer != null ? location.Text : "Đang share: " + string.Join(", ", shared.Select(p => p.ShareName)) + ".");

            string name = printer == null ? null : printer.Name;
            var conditions = symptom == SymptomId.PasswordLoop ? _conditions.CheckSignInFromOthers(name) : _conditions.CheckVisibleToOthers(name);
            foreach (var condition in conditions.Where(c => c.Status != CheckStatus.Skipped))
            {
                yield return new SymptomStep
                {
                    Title = condition.Title,
                    Status = condition.Status,
                    Finding = condition.Finding,
                    Advice = condition.Advice,
                    Guide = condition.Guide,
                    Condition = condition,
                    Fix = condition.CanFix && condition.Status != CheckStatus.Ok ? SymptomFix.FixShareCondition : SymptomFix.None
                };
            }

            string path = @"\\" + Environment.MachineName + @"\" + (printer ?? shared[0]).ShareName;
            yield return Warning("Máy đang bị lỗi", "Từ máy này không xem được cài đặt của máy đang bị lỗi.",
                "Mở app trên máy đó, vào \"Sửa lỗi in\", nhập " + path + " rồi chọn lại triệu chứng này.");
        }

        private SymptomStep CheckSpooler()
        {
            const string title = "Dịch vụ in trên máy này";
            if (_probe.IsSpoolerRunning()) return Ok(title, "Print Spooler đang chạy.");
            var broken = _probe.ListBrokenSpoolerDependencies();
            return broken.Count > 0
                ? Error(title, "Print Spooler không bật được vì phải chờ dịch vụ " + string.Join(", ", broken) + ", mà dịch vụ này đã bị gỡ hoặc bị tắt.",
                    "Bỏ dịch vụ đó khỏi danh sách phụ thuộc rồi bật lại Print Spooler.", SymptomFix.RepairSpoolerDependencies)
                : Error(title, "Print Spooler đang dừng nên không thấy và không in được máy nào.", "Bật lại Print Spooler.", SymptomFix.StartSpooler);
        }

        /// <summary>One crash can be chance, so only a repeated one is reported. Null when there is nothing to say.</summary>
        private SymptomStep CheckSpoolerCrashes()
        {
            var crashes = _probe.ListSpoolerCrashes();
            if (crashes.Count < 2) return null;
            string title = "Dịch vụ in hay bị sập";
            string found = "Bị sập " + crashes.Count + " lần trong " + SpoolerCrashService.Days + " ngày qua";
            var worst = crashes.Where(c => c.DriverName != null).GroupBy(c => c.DriverName).OrderByDescending(g => g.Count()).FirstOrDefault();
            return worst != null
                ? WithGuide(GuideId.MakerDriver, Warning(title, found + ", " + worst.Count() + " lần do driver \"" + worst.Key + "\" (" + worst.First().Module + ").",
                    "Gỡ driver này rồi cài bản mới từ trang của hãng máy in.", SymptomFix.OpenDriverPage))
                : Warning(title, found + ", gần nhất ở file " + crashes[0].Module + ".",
                    "Chưa rõ driver nào gây lỗi. Vào \"Hàng đợi và driver\", xóa toàn bộ hàng đợi. Nếu vẫn sập, gỡ driver mới cài gần đây.", SymptomFix.OpenDriverPage);
        }

        private SymptomStep CheckName(string host)
        {
            const string title = "Tìm máy Host trong mạng";
            var ips = _probe.Resolve(host);
            return ips.Count > 0
                ? Ok(title, host + " có địa chỉ " + ips[0] + ".")
                : Error(title, "Không tìm được máy tên " + host + ".",
                    "Bật các dịch vụ tìm máy trong mạng. Nếu vẫn không thấy, kiểm tra tên máy, dây mạng và Wi-Fi, hoặc thử nhập IP của Host.", SymptomFix.FixWorkgroup);
        }

        private SymptomStep CheckPorts(string host)
        {
            const string title = "Kết nối tới Host";
            if (!_probe.IsPortOpen(host, 445))
            {
                bool isIp = HostRelocationService.IsIpv4(host);
                var step = Error(title, "Host không trả lời ở cổng 445 (chia sẻ máy in).",
                    "Kiểm tra Host đang bật. Nếu Host đang bật, mở app trên máy đó, vào \"Máy này share máy in\", tab \"Điều kiện\" và mở Firewall."
                    + (isIp ? " Nếu Host đã đổi IP, dùng \"Tìm lại Host\"." : string.Empty),
                    isIp ? SymptomFix.FindMovedHost : SymptomFix.None);
                step.FixOnHost = !isIp;
                return step;
            }
            if (!_probe.IsPortOpen(host, 135))
                return OnHost(Warning(title, "Vào được cổng 445 nhưng cổng 135 (RPC) bị chặn.", "Nếu các bước sau báo lỗi, mở app trên Host, vào \"Máy này share máy in\", tab \"Điều kiện\" và mở Firewall."));
            return Ok(title, "Host đang bật và mở các cổng cần thiết.");
        }

        private IEnumerable<SymptomStep> PrinterNotFound(PrinterLocation location)
        {
            string host = location.Host, share = location.Share, target = location.HostPath;
            const string title = "Danh sách máy in share trên Host";
            int error;
            var shares = _probe.ListShares(host, out error);
            if (error != 0)
            {
                yield return DescribeAccessError(title, error);
                yield break;
            }
            if (shares.Count == 0)
            {
                yield return WithGuide(GuideId.SharePrinter, OnHost(Error(title, "Host chưa share máy in nào.", "Mở app trên máy Host, vào \"Máy này share máy in\", tab \"Máy in\" và bấm \"Share\".")));
                yield break;
            }
            if (share.Length > 0 && !shares.Contains(share, StringComparer.OrdinalIgnoreCase))
            {
                yield return Error(title, "Host không có máy in share tên \"" + share + "\". Đang share: " + string.Join(", ", shares) + ".",
                    location.IsThroughPort ? "Cổng của máy in này trỏ tới tên cũ. Thêm lại máy in với tên trong danh sách này." : "Sửa lại tên máy in ở ô phía trên theo danh sách này rồi kiểm tra lại.");
                yield break;
            }
            yield return Ok(title, "Host đang share: " + string.Join(", ", shares) + ".");
            if (share.Length == 0)
            {
                yield return Warning("Máy in trên máy này", "Chưa chọn máy in cụ thể.", @"Nhập thêm tên máy in, ví dụ \\" + host + @"\" + shares[0] + ".");
                yield break;
            }

            yield return CheckOpen(target);

            bool installed = _probe.ListPrinters().Any(p => target.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || target.Equals(p.PortName, StringComparison.OrdinalIgnoreCase));
            yield return installed
                ? Ok("Máy in trên máy này", "Máy in đã được thêm và mở được. Nếu vẫn không in ra, chọn \"In không ra giấy\".")
                : Error("Máy in trên máy này", "Mọi thứ ổn nhưng máy in chưa được thêm vào máy này.", "Thêm máy in vào máy này.", SymptomFix.ConnectPrinter);
        }

        private IEnumerable<SymptomStep> PasswordLoop(string host, string share)
        {
            bool saved = _probe.HasSavedCredential(host);
            yield return saved
                ? Ok("Tài khoản đã lưu", "Đã có tài khoản lưu cho " + host + ".")
                : Warning("Tài khoản đã lưu", "Chưa lưu tài khoản nào cho " + host + ".", "Lưu tài khoản của Host để Windows không hỏi lại.", SymptomFix.EnterCredential);

            const string title = "Đăng nhập thử một lần";
            int code = _probe.TryLogin(host);
            if (code != 0)
            {
                if ((code == 1326 || code == 86) && saved && _probe.CountDuplicateSidEvents() > 0)
                    yield return WithGuide(GuideId.DuplicateSid, OnHost(Warning("Trùng SID", "Nhật ký Windows có dấu hiệu hai máy trùng SID, thường do ghost Windows.",
                        "Nếu mật khẩu chắc chắn đúng, mở \"Nâng cao\", tab \"So sánh hai máy\" để so SID của hai máy.")));
                yield return DescribeAccessError(title, code);
                yield break;
            }
            yield return Ok(title, "Vào được Host bằng tài khoản hiện tại.");
            if (share.Length == 0) yield break;
            yield return CheckOpen(@"\\" + host + @"\" + share);
        }

        private IEnumerable<SymptomStep> InstalledPrinter(SymptomId symptom, string target, PrinterLocation location, List<PrinterInfoModel> printers)
        {
            const string title = "Máy in trên máy này";
            var printer = printers.FirstOrDefault(p =>
                target.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || target.Equals(p.PortName, StringComparison.OrdinalIgnoreCase)) ?? location.Printer;
            if (printer == null && location.Place == PrinterPlace.ThisComputer)
            {
                yield return Error(title, string.IsNullOrEmpty(location.Share) ? "Chưa chọn máy in cụ thể." : location.Text, "Chọn máy in khác trong danh sách ở ô phía trên.");
                yield break;
            }
            if (printer == null)
            {
                yield return Error(title, "Máy in này chưa có trên máy.", target.StartsWith(@"\\")
                    ? "Thêm máy in vào máy này." : "Chọn máy in khác trong danh sách ở ô phía trên.",
                    target.StartsWith(@"\\") ? SymptomFix.ConnectPrinter : SymptomFix.None);
                yield break;
            }
            var steps = symptom == SymptomId.WrongOutput ? WrongOutput(printer) : symptom == SymptomId.SlowPrinting ? SlowPrinting(printer) : NotPrinting(printer);
            foreach (var step in steps) yield return For(printer, step);
        }

        private IEnumerable<SymptomStep> NotPrinting(PrinterInfoModel printer)
        {
            if (printer.IsWorkOffline)
                yield return Error("Máy in trên máy này", "Máy in đang để chế độ Use Printer Offline.", "Tắt chế độ này để in lại.", SymptomFix.SetPrinterOnline);
            if ((printer.StatusCode & 0x1) != 0)
                yield return Error("Máy in trên máy này", "Máy in đang bị tạm dừng (Paused).", "Cho máy in chạy tiếp.", SymptomFix.ResumePrinter);
            yield return CheckStatusAtPrinter(printer);

            string chosen = _probe.GetDefaultPrinter();
            yield return chosen == null || printer.Name.Equals(chosen, StringComparison.OrdinalIgnoreCase)
                ? Ok("Máy in mặc định", chosen == null ? "Windows chưa chọn máy in mặc định." : "Máy in này đang là mặc định.")
                : Warning("Máy in mặc định", "Windows đang in mặc định ra \"" + chosen + "\", không phải máy in này.",
                    "Nếu hay bị in nhầm máy, đặt máy in này làm mặc định. App cũng tắt phần để Windows tự đổi.", SymptomFix.SetDefaultPrinter);

            foreach (var step in CheckConnection(printer)) yield return step;

            int driverError;
            bool hasDriver = _probe.HasDriver(printer.DriverName, out driverError);
            if (driverError != 0)
            {
                yield return DescribeAccessError("Driver", driverError);
                yield break;
            }
            // Class drivers of connected printers are not always listed locally, so a gap is only a hint there.
            yield return hasDriver || printer.IsNetwork
                ? Ok("Driver", "Driver \"" + printer.DriverName + "\" đã cài.")
                : WithGuide(GuideId.MakerDriver, Error("Driver", "Không tìm thấy driver \"" + printer.DriverName + "\".", "Cài lại driver ở \"Hàng đợi và driver\", tab \"Driver\".", SymptomFix.OpenDriverPage));

            yield return CheckDisk();
            yield return CheckJobs(printer);
            yield return Warning("In thử", "Không thấy lỗi nào từ phía Windows.", "In một trang thử. Nếu vẫn không ra giấy, kiểm tra máy in và Host.", SymptomFix.PrintTestPage);
        }

        /// <summary>Strange characters, missing content, or lost trays and two-sided printing.</summary>
        private IEnumerable<SymptomStep> WrongOutput(PrinterInfoModel printer)
        {
            yield return CheckDriverKind(printer);
            yield return WithGuide(GuideId.WrongCharacters, Warning("In thử", "In một trang thử để biết lỗi nằm ở đâu.",
                "Trang thử in đúng thì lỗi ở file hoặc phần mềm đang in, hãy thử xuất ra PDF rồi in. Trang thử cũng sai thì cài lại đúng driver của máy in.", SymptomFix.PrintTestPage));
            yield return Warning("Mực in trên giấy", "Vệt đen, chữ mờ, giấy trắng hoặc mực lem là lỗi ở máy in, không phải ở Windows.",
                "Chọn đúng kiểu lỗi trong phần hướng dẫn rồi làm theo hình.", SymptomFix.OpenGuides);
        }

        private IEnumerable<SymptomStep> SlowPrinting(PrinterInfoModel printer)
        {
            yield return CheckStatusAtPrinter(printer);
            foreach (var step in CheckConnection(printer)) yield return step;
            yield return CheckDisk();
            yield return CheckJobs(printer);

            const string title = "In nâng cao";
            if (!printer.UsesAdvancedPrinting) yield return Ok(title, "Đã tắt nên không làm chậm.");
            else if (printer.IsNetwork)
                yield return OnHost(Warning(title, "Đang bật (mặc định của Windows). Với một số driver, phần này làm in chậm hoặc treo.",
                    "Trên Host, mở Printer properties, tab Advanced và bỏ chọn Enable advanced printing features."));
            else
                yield return Warning(title, "Đang bật (mặc định của Windows). Với một số driver, phần này làm in chậm hoặc treo.",
                    "Tắt thử rồi in lại. Khi tắt, một số tùy chọn như in kiểu sách có thể không dùng được.", SymptomFix.DisableAdvancedPrinting);

            yield return Warning("In thử", "In một trang thử để biết lỗi nằm ở đâu.",
                "Trang thử ra nhanh thì lỗi ở file hoặc phần mềm đang in. Trang thử cũng chậm thì cài driver mới từ trang của hãng.", SymptomFix.PrintTestPage);
        }

        private static SymptomStep CheckStatusAtPrinter(PrinterInfoModel printer)
        {
            const string title = "Trạng thái máy in";
            // Paper jam, paper out, tray problem, output bin full, no toner, somebody needed, door open.
            if ((printer.StatusCode & (0x8 | 0x10 | 0x40 | 0x800 | 0x40000 | 0x100000 | 0x400000)) != 0)
                return WithGuide((printer.StatusCode & 0x8) != 0 ? GuideId.PaperJam : GuideId.PrinterError, Error(title, "Máy in báo: " + printer.StatusText + ".", "Xử lý tại máy in. Lệnh đang chờ sẽ tự in tiếp, không cần xóa hàng đợi."));
            // Offline and a general error can also come from the network, which the next steps check. Low toner still prints.
            return (printer.StatusCode & (0x2 | 0x80 | 0x20000)) != 0
                ? WithGuide(GuideId.PrinterError, Warning(title, "Máy in báo: " + printer.StatusText + ".", "Kiểm tra nguồn, dây cáp và mực ở máy in."))
                : Ok(title, "Máy in \"" + printer.Name + "\" không báo lỗi.");
        }

        private IEnumerable<SymptomStep> CheckConnection(PrinterInfoModel printer)
        {
            var address = _probe.GetAddress(printer);
            if (address == null) yield break;
            yield return _probe.IsPortOpen(address.Address, address.TcpPort)
                ? Ok("Kết nối tới máy in", address.Address + " đang trả lời.")
                : Error("Kết nối tới máy in", address.Address + " không trả lời ở cổng " + address.TcpPort + ".",
                    "Kiểm tra máy đó đang bật. Nếu máy đã đổi IP, bấm để app tìm lại.", SymptomFix.FindMovedHost);
            if (address.Kind != PrinterAddressKind.TcpIp) yield return CheckOpen(@"\\" + address.Address + @"\" + address.ShareName);
        }

        private SymptomStep CheckDisk()
        {
            const string title = "Ổ đĩa chứa lệnh in";
            var disk = _probe.GetSpoolDisk();
            if (disk == null) return Ok(title, "Không đọc được dung lượng.");
            string left = "Ổ " + disk.Drive + " còn trống " + disk.FreeBytes / (1024 * 1024) + " MB";
            if (disk.FreeBytes < DiskFull) return WithGuide(GuideId.DiskFull, Error(title, left + " nên Windows không ghi được lệnh in.", "Dọn bớt file trên ổ này rồi in lại.", SymptomFix.CleanDisk));
            return disk.FreeBytes < DiskLow
                ? WithGuide(GuideId.DiskFull, Warning(title, left + ", file in lớn có thể không in được.", "Nên dọn bớt file trên ổ này.", SymptomFix.CleanDisk))
                : Ok(title, left + ".");
        }

        private SymptomStep CheckJobs(PrinterInfoModel printer)
        {
            const string title = "Hàng đợi in";
            var jobs = _probe.ListJobs(printer.Name);
            var waiting = jobs.Where(j => j.IsWaitingForPrinter).ToList();
            if (waiting.Count > 0)
                return WithGuide(GuideId.PrinterError, Error(title, waiting.Count + " lệnh in đang chờ máy in, đầu tiên là \"" + waiting[0].DocumentName + "\" (" + waiting[0].StatusText + ").",
                    "Kiểm tra máy in đã bật, có giấy và không báo lỗi. Lệnh sẽ tự in tiếp, không cần xóa hàng đợi."));
            var stuck = jobs.Where(j => j.IsSuspectedStuck).ToList();
            return stuck.Count > 0
                ? Error(title, stuck.Count + " lệnh in đang bị kẹt, đầu tiên là \"" + stuck[0].DocumentName + "\" (" + stuck[0].StatusText + ").",
                    "Xóa hàng đợi của máy in này rồi in lại.", SymptomFix.ClearPrinterJobs)
                : Ok(title, "Không có lệnh in nào bị kẹt.");
        }

        private SymptomStep CheckDriverKind(PrinterInfoModel printer)
        {
            const string title = "Loại driver";
            bool textOnly = PrinterDriverAdvisor.IsTextOnly(printer.DriverName);
            if (!textOnly && !PrinterDriverAdvisor.IsIppClass(printer.DriverName))
                return Ok(title, "Đang dùng driver \"" + printer.DriverName + "\".");

            string finding = textOnly
                ? "Đang dùng driver \"" + printer.DriverName + "\", chỉ in được chữ không dấu."
                : "Đang dùng driver có sẵn của Windows (" + printer.DriverName + "), không phải driver của hãng. Có thể thiếu khay giấy, in 2 mặt hoặc in sai.";
            if (printer.IsNetwork)
                return WithGuide(GuideId.MakerDriver, OnHost(Warning(title, finding, "Máy này lấy driver từ Host. Trên Host, cài driver của hãng cho máy in rồi thêm lại máy in ở máy này.")));

            string maker = PrinterDriverAdvisor.AcceptsAnyDriver(printer.PortName) ? PrinterDriverAdvisor.FindMakerDriver(printer.Name, _probe.ListDrivers()) : null;
            if (maker == null)
                return WithGuide(GuideId.MakerDriver, Warning(title, finding, "Tải driver từ trang của hãng, cài ở \"Hàng đợi và driver\", tab \"Driver\", rồi thêm lại máy in với driver đó.", SymptomFix.OpenDriverPage));
            var step = Warning(title, finding, "Máy này đã có driver \"" + maker + "\". Bấm để máy in dùng driver đó.", SymptomFix.SwitchDriver);
            step.DriverName = maker;
            return step;
        }

        private SymptomStep CheckOpen(string path)
        {
            const string title = "Mở máy in qua mạng";
            int code = _probe.OpenPrinter(path);
            if (code == 0) return Ok(title, "Mở được " + path + ".");
            if (code == 5)
                return WithGuide(GuideId.SharePrinter, OnHost(Error(title, "Host từ chối tài khoản này dùng máy in.", "Mở app trên máy Host, vào \"Máy này share máy in\", tab \"Máy in\" và bấm \"Cho phép in\".")));
            return DescribeAccessError(title, code);
        }

        private static SymptomStep DescribeAccessError(string title, int code)
        {
            var info = ErrorCodeCatalog.Lookup(code);
            var step = WithGuide(info.ManualGuide, Error(title, info.SummaryVi + " (" + info.HexCode + ").", info.RootCauseVi));
            switch (code)
            {
                case 5:
                case 86:
                case 1326:
                    step.Advice = "Nhập lại tài khoản và mật khẩu của máy Host.";
                    step.Fix = SymptomFix.EnterCredential;
                    break;
                case 1219:
                    step.Advice = "Ngắt phiên đăng nhập cũ tới Host rồi thử lại.";
                    step.Fix = SymptomFix.DisconnectSession;
                    break;
                case 1272:
                    step.Fix = SymptomFix.EnterCredential;
                    break;
                case 1327:
                case 1330:
                case 1331:
                case 1385:
                case 1909:
                    step.FixOnHost = true;
                    break;
                default:
                    if (info.RecommendedPreset != FixPresetId.None)
                    {
                        step.Fix = SymptomFix.ApplyPreset;
                        step.Preset = info.RecommendedPreset;
                        // The setting behind 0x0000011b is read by the machine that shares the printer.
                        if (step.Preset == FixPresetId.Fix0x0000011b)
                        {
                            step.Fix = SymptomFix.None;
                            step.FixOnHost = true;
                            step.Advice = "Trên Host, mở \"Máy này share máy in\", tab \"Điều kiện\" và bật \"Cho phép máy trạm cũ (0x0000011b)\".";
                        }
                    }
                    break;
            }
            return step;
        }

        private static SymptomStep Ok(string title, string finding)
        {
            return new SymptomStep { Title = title, Status = CheckStatus.Ok, Finding = finding };
        }

        private static SymptomStep Warning(string title, string finding, string advice, SymptomFix fix = SymptomFix.None)
        {
            return new SymptomStep { Title = title, Status = CheckStatus.Warning, Finding = finding, Advice = advice, Fix = fix };
        }

        private static SymptomStep Error(string title, string finding, string advice, SymptomFix fix = SymptomFix.None)
        {
            return new SymptomStep { Title = title, Status = CheckStatus.Error, Finding = finding, Advice = advice, Fix = fix };
        }

        private static SymptomStep OnHost(SymptomStep step)
        {
            step.FixOnHost = true;
            return step;
        }

        private static SymptomStep WithGuide(GuideId guide, SymptomStep step)
        {
            step.Guide = guide;
            return step;
        }

        private static SymptomStep For(PrinterInfoModel printer, SymptomStep step)
        {
            step.PrinterName = printer.Name;
            return step;
        }
    }
}
