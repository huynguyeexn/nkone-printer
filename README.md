# NKOne Printer Doctor

Công cụ **True Single-File (1 file `.exe` duy nhất, ~1,7 MB, không cần DLL đi kèm)** giúp chẩn đoán, trace luồng giao tiếp Client ↔ Host và tự động sửa lỗi máy in share trong mạng LAN Windows (**Windows 7 SP1 / 8.1 / 10 / 11**), xây dựng bằng **C# / WPF (.NET Framework 4.8)**.

## Tính năng chính
Menu có 6 mục, xếp theo việc cần làm:

| Mục | Dùng để |
|---|---|
| **Trang chủ** | Chọn việc cần làm, xem nhanh dịch vụ in và máy in đang share |
| **Sửa lỗi in** | Tìm nguyên nhân theo triệu chứng, kiểm tra 7 tầng, tra mã lỗi, hướng dẫn tự làm có hình |
| **Máy này share máy in** | Điều kiện của máy Host, share máy in và cho phép in, tài khoản share, gửi file kết nối, tự canh dịch vụ in |
| **Máy này cần in** | Thêm máy in, điều kiện của máy trạm, tài khoản đã lưu, Host đổi địa chỉ |
| **Hàng đợi và driver** | Lệnh in, dịch vụ in, Canon CAPT, cài và gỡ driver |
| **Nâng cao** | Registry và backup, so sánh hai máy, hồ sơ công ty, mạng, công cụ Windows |

- **Sửa theo triệu chứng**: chọn *Không thấy máy in*, *Bị hỏi mật khẩu*, *In không ra giấy*, *In ra sai* hoặc *In chậm hoặc treo*. App tự nhận biết máy in ở máy này hay máy khác để kiểm tra đúng phía. App kiểm tra từng bước, dừng ở nguyên nhân đầu tiên, cho biết phải sửa ở máy này hay máy Host và có nút sửa.
- **Hướng dẫn tự làm**: 16 hướng dẫn từng bước cho phần app không sửa được, gồm 7 lỗi tại máy in (kẹt giấy, không kéo giấy, vệt đen, bản in mờ, giấy trắng, lem mực, nháy đèn) và 9 việc trong Windows (bật share, tài khoản Host, driver của hãng, trùng SID...). Hình động và ảnh chụp nằm sẵn trong app nên xem được khi không có mạng; video và trang của hãng mở bằng trình duyệt. Dòng báo lỗi nào có hướng dẫn thì có nút "Xem hướng dẫn".
- **Kiểm tra trên từng máy**: ổ đĩa chứa lệnh in bị đầy, in nhầm máy mặc định, hết giấy, hết mực, nắp máy mở, driver có sẵn của Windows thay cho driver của hãng, in nâng cao làm chậm, driver làm sập dịch vụ in, dịch vụ phụ thuộc bị hỏng. Lệnh in đang chờ máy in không bao giờ bị khuyên xóa.
- **Điều kiện share máy in**: liệt kê mọi thứ máy Host và máy trạm cần có (dịch vụ, Firewall, loại mạng, quyền in, tài khoản, policy, nguồn USB, chế độ ngủ...), mục nào thiếu, cần bật hay tắt gì, và sửa một lượt các mục an toàn. Mục làm máy kém an toàn hơn (như `0x0000011b`) luôn tách riêng, chỉ bật khi cần.
- **File kết nối (`.nkprinter`)**: máy Host xuất file (hoặc cả thư mục kèm app và driver). Máy trạm mở file, nhập mật khẩu (nếu tài khoản có) rồi bấm một nút để thêm máy in. File không chứa mật khẩu.
- **Gửi qua mạng bằng mã PIN**: Host bấm *Gửi qua mạng* để hiện mã PIN 6 số, máy trạm bấm *Nhận qua mạng*, nhập mã là nhận file kết nối kèm driver, không cần USB. Dữ liệu được mã hóa, mã dùng một lần, hết hạn sau 10 phút và bị khóa sau 5 lần nhập sai. Cổng `TCP 19101` chỉ mở trong mạng Private/Domain cho máy cùng mạng, và tự đóng khi xong. Muốn in thì share Windows vẫn phải chạy được.
- **Share máy in và cho phép in** (tab "Máy in" trên máy Host): đặt tên share (có danh sách gợi ý), bật hoặc tắt share, xem ai in được và thêm quyền in cho mọi tài khoản hoặc cho riêng tài khoản share. Quyền đang có được giữ nguyên.
- **Host đổi IP**: phát hiện máy in đang trỏ sai địa chỉ, tìm lại đúng máy theo tên và địa chỉ MAC, rồi trỏ lại.
- **Canh Spooler trên máy Host**: chạy nền dưới khay hệ thống, tự bật lại Spooler khi bị dừng, báo khi lệnh in kẹt quá 3 phút, có nút tắt để hoàn tác.
- **Kiểm tra cập nhật Windows**: đánh dấu bản từng gây lỗi in và bản cài gần lúc bắt đầu lỗi.
- **Trace 7 tầng (Client Mode), Test Print Live Job Tracer & P2P Live Trace (Host Mode)**:
  - Kiểm tra Registry cục bộ, Spooler, DNS/NetBIOS/Ping, TCP Port 445 (SMB) & 135 (RPC), Credential & SMB Session (`IPC$` / `print$`), Win32 `OpenPrinter` & Driver Compatibility.
  - Gửi trang in thử & theo dõi vòng đời job từ Client sang Host P2P để bắt lỗi kẹt `Size = 0`. App hỏi giấy đã ra chưa, vì lệnh in rời hàng đợi chưa chắc máy in đã in.
  - Hỗ trợ bật **Host Listener (`TCP 19100` + PIN 6 số)** để so sánh cấu hình hai máy.
- **Registry Audit, Ô Tra Cứu Mã Lỗi & One-Click Fix (tự động Backup `.reg` + Rollback 1 chạm)**:
  - Sửa lỗi `0x0000070d` (khôi phục `Environments\Windows x64`, `Drivers\Version-3`, `Print Processors\winprint`, `Monitors\Local Port`).
  - Sửa lỗi `0x0000011b` (`RpcAuthnLevelPrivacyEnabled = 0`).
  - Sửa lỗi **SMB Signing Windows 11 24H2** (`RequireSecuritySignature = 0` / mã lỗi `0x00000040`, `0x00000032`).
  - Sửa lỗi `0x00000709` (Win11 22H2+ RPC over Named Pipes + nút khôi phục mặc định).
  - Hướng dẫn `0x0000007e`, `0x0000007c`, `0x000006e4`: dẫn tới đúng chỗ thêm máy in hoặc cài driver. Trên Host có nút bỏ file BIDI khi máy trạm báo `0x0000007e`.
  - Mỗi mục làm máy kém an toàn hơn đều có nút **Về mặc định** khi đang bật.
  - Backup nằm ở `Program Files\NKOnePrinterDoctor\data\backups` của từng máy và có ghi tên máy. App không khôi phục backup của máy khác. Backup cũ nằm cạnh file `.exe` vẫn hiện trong danh sách, kèm cảnh báo.
  - Sửa lỗi `0x00000bcb` (`RestrictDriverInstallationToAdministrators = 0`).
  - Sửa lỗi `Access Denied` / Guest SMB (`AllowInsecureGuestAuth = 1`).
- **Quét mạng LAN (LAN Discovery) & Hồ sơ máy in công ty (`printers.json`)**:
  - Tự nhận dải mạng `/24`, quét nhanh cổng `445` (Windows Share Host + tự liệt kê máy in đang Share) và `9100` (máy in IP).
  - Đọc `printers.json` cục bộ hoặc từ UNC share, hỗ trợ cài hàng loạt 1 chạm (tự cài `.inf` đi kèm nếu máy chưa có driver).
- **Driver Inspector, Manual Add Driver & Gỡ Driver Cứng Đầu**: Quét driver hiện có (x64/x86), tự parse file `.inf`, duyệt kho `.\drivers\` / UNC, cài bằng `pnputil` + `printui.dll`, và **Force Remove Driver** ("Driver is in use").
- **Chọn máy in share từ danh sách**: ô "Đường dẫn máy in share" gợi ý các máy trong mạng (tên/IP), chọn máy xong thì tự lấy danh sách máy in của máy đó. Vẫn nhập thủ công `\\Host\Share` được. Các ô máy Host, IP máy in, tài khoản, dải mạng, cổng và mã lỗi cũng chọn được từ danh sách.
- **Manual Add Printer (3 chế độ) & Chuyển đổi WSD Port → TCP/IP**: SMB Share, Local Port Fallback (`\\Host\Share` đặc trị Canon LBP2900), Standard TCP/IP, và chuyển máy in dùng cổng `WSD` sang TCP/IP cố định để trị lỗi *Printer Offline*.
- **Mạng LAN & tài khoản share**:
  - Cảnh báo **trùng Machine SID** (ghost Windows không Sysprep) khi đối chiếu P2P.
  - Tạo **tài khoản share** chỉ dùng qua mạng, không có quyền quản trị và không đăng nhập được tại máy. Mật khẩu là tuỳ chọn; tài khoản không mật khẩu cần bật mục cho phép vào qua mạng (`LimitBlankPasswordUse = 0`), app hỏi trước khi bật và chặn lại được.
  - Tài khoản in mặc định là **guest**, không mật khẩu. Máy Host phải tắt mục hỏi mật khẩu khi vào share; app nói rõ rủi ro và hỏi trước khi tắt.
  - Đổi mật khẩu, tạm khóa, mở lại hoặc xóa các tài khoản do app tạo. App không đụng tới tài khoản khác.
  - **Tắt khóa tài khoản khi nhập sai mật khẩu** (Account Lockout Policy) có hoàn tác, và mở khóa tài khoản đang bị khóa.
  - Sửa lỗi không thấy máy trong WORKGROUP, bật/hoàn tác NetBIOS over TCP/IP, bật/tắt Password Protected Sharing.
- **Fix dịch vụ Scan (WIA) & lối tắt Windows**: mở nhanh Devices and Printers, Print Management, Credential Manager, Services...
- **Nhật ký**: mọi lệnh và lỗi được ghi vào `Program Files\NKOnePrinterDoctor\data\logs`, mỗi ngày một file, giữ 30 ngày. Khi có lỗi ngoài dự kiến, app báo lỗi rồi chạy tiếp. Nhật ký không chứa mật khẩu.
- **Mô tả khi rê chuột** cho mọi nút và ô nhập.
- **Chế độ CLI / Silent Mode** (không mở GUI, trả exit code `0`/`1` cho GPO/PsExec/`.bat`):
  ```powershell
  NKOnePrinterDoctor.exe --fix-070d --silent
  NKOnePrinterDoctor.exe --trace "\\YN-SHICB-RUANSX\Canon LBP2900" --export report.md
  NKOnePrinterDoctor.exe --install-profile "Kế toán" --silent
  NKOnePrinterDoctor.exe --help
  ```

## Build trên Windows
Yêu cầu: [.NET 8 SDK](https://dotnet.microsoft.com/download) hoặc Visual Studio 2022 (có .NET Framework 4.8 targeting pack).

```powershell
dotnet restore NKOnePrinter.sln
dotnet build NKOnePrinter.sln -c Release
dotnet test tests/NKOnePrinter.Tests/NKOnePrinter.Tests.csproj -c Release
```

File thực thi nằm tại: `src\NKOnePrinter.App\bin\Release\net48\NKOnePrinterDoctor.exe`.

## Tự động Build qua GitHub Actions
Push lên GitHub sẽ tự động chạy workflow `.github/workflows/build-windows.yml` trên `windows-latest` và tạo artifact `NKOnePrinterDoctor-win.zip`.
