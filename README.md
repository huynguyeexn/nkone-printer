# NKOne Printer Doctor

Công cụ chẩn đoán, trace luồng giao tiếp Client ↔ Host và tự động sửa lỗi máy in share trong mạng LAN Windows (**Windows 7 SP1 / 8.1 / 10 / 11**), xây dựng bằng **C# / WPF (.NET Framework 4.8)**.

## Tính năng chính
- **Trace 7 tầng (Client Mode) & P2P Live Trace (Host Mode)**:
  - Kiểm tra Registry cục bộ, Spooler, DNS/NetBIOS/Ping, TCP Port 445 (SMB) & 135 (RPC), Credential & SMB Session (`IPC$` / `print$`), Win32 `OpenPrinter` & Driver Compatibility.
  - Hỗ trợ bật **Host Listener (`TCP 19100` + PIN 6 số)** trên máy chủ Share để đối chiếu chính sách RPC, kiến trúc driver và hàng đợi job theo thời gian thực giữa hai máy.
- **Registry Audit & One-Click Fix (tự động Backup `.reg` + Rollback 1 chạm)**:
  - Sửa lỗi `0x0000070d` (khôi phục `Environments\Windows x64`, `Drivers\Version-3`, `Print Processors\winprint`, `Monitors\Local Port`).
  - Sửa lỗi `0x0000011b` (`RpcAuthnLevelPrivacyEnabled = 0`).
  - Sửa lỗi `0x00000709` (Win11 22H2+ RPC over Named Pipes + nút khôi phục mặc định).
  - Sửa lỗi `0x00000bcb` (`RestrictDriverInstallationToAdministrators = 0`).
  - Sửa lỗi `Access Denied` / Guest SMB (`AllowInsecureGuestAuth = 1`).
- **Credential Manager & SMB Session**: Xem/thêm/xóa Windows Credentials (`CredEnumerate`/`CredWrite`/`CredDelete`) và test login `\\Host\IPC$`.
- **Driver Inspector & Manual Add Driver**: Quét driver hiện có (x64/x86), tự parse file `.inf` (lấy danh sách Model), duyệt kho driver nội bộ (`.\drivers\` hoặc UNC share), cài bằng `pnputil` + `printui.dll`.
- **Manual Add Printer (3 chế độ)**: SMB Share (`\\Host\Share`), Local Port Fallback (`\\Host\Share` — đặc trị Canon LBP2900 khi Point & Print lỗi), và Standard TCP/IP Port.
- **Spooler, System Health & Canon CAPT Helper**: Phát hiện job kẹt `Size = 0`, dọn sạch `spool\PRINTERS` và cache driver, kiểm tra `localspl.dll`/`winprint.dll`, Services, Firewall, Event Log `PrintService/Operational`, chạy `sfc /scannow`, và hỗ trợ Canon CAPT Status Monitor.
- **Xuất báo cáo sự cố**: Xuất `.md` hoặc `.txt` đầy đủ cho hồ sơ IT Support.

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
