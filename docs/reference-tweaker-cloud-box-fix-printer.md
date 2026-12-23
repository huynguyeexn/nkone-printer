# Phân Tích Tham Khảo: Tweaker Cloud Box v8 (Tab FIX PRINTER)

Tài liệu phân tích các nhóm chức năng của công cụ **Tweaker Cloud Box v8 (2026) — Tab `FIX PRINTER`** để làm tài liệu tham khảo và đối chiếu tính năng cho **NKOne Printer Doctor**.

---

## 1. Tạo Tài Khoản & Xác Thực 2 Đầu (PC Server ↔ PC Client)

### Phía PC Server (Máy chủ Share)
- **Tạo User Share máy in (`Create User Sharing Printer`)**: Nhập `User Name` (ví dụ `MayIn1`) và `Password` (`12345678`) để tạo nhanh tài khoản Windows local chuyên dùng cho chia sẻ máy in và thêm vào nhóm `Administrators`. Đây là phương án ổn định nhất cho mạng LAN Workgroup thay vì mở Guest.
- **Lối tắt quản trị User**:
  - `Open Local User and Group` (`lusrmgr.msc`)
  - `Open User Account` (`netplwiz`)

### Phía PC Client (Máy trạm)
- **Tạo Credential (`Create New Windows Credentials`)**: Nhập `Network Address` (ví dụ `COMPUTER1`), `User Name` và `Password` để lưu trực tiếp vào Windows Credential Manager (`cmdkey`).
- **Lối tắt**: `Open Windows Credentials` (`control /name Microsoft.CredentialManager`).

---

## 2. Chống Lỗi Trùng SID (Ghost Windows) & Cấu Hình Chia Sẻ Mạng LAN

- **Hiển thị `ComputerName - SID` ở Footer + nút `Change Computer SID`**: Phát hiện và xử lý lỗi **trùng Machine SID** trên các máy tính văn phòng cài chung bản ghost Windows — nguyên nhân phổ biến gây lỗi xác thực NTLM / `Access Denied` khi chia sẻ máy in trong LAN.
- **Bật / Tắt Password Protected Sharing**:
  - `Network and Sharing - Enable On Password` (bật yêu cầu mật khẩu khi truy cập share).
  - `Network and Sharing - Enable Off Password` (tắt yêu cầu mật khẩu / cho phép Guest).
- **`SMB 1.0/CIFS File Sharing Support - Enable`**: Bật Windows Feature SMB 1.0 cho máy chủ/máy in Windows XP/7 đời cũ.
- **`Fix - Show WORKGROUP`**: Sửa lỗi không hiển thị máy tính trong Network / Workgroup (bật các dịch vụ `FDResPub`, `FDPHost`, `SSDPSRV`, `upnphost` và Network Discovery).
- **`NetBIOS over TCP/IP - On`**: Bật NetBIOS trên card mạng để phân giải tên máy tính trong mạng LAN Workgroup khi không có DNS server.
- **`Guest Account - Enable`** & **`Group Policy - On`**: Kích hoạt tài khoản `Guest` local và áp các chính sách Group Policy cho chia sẻ máy in/file.

---

## 3. Sửa Lỗi Đặc Thù & Tự Động 1 Chạm

- **`AUTO FIX - ALL PRINTER ERRORS`**: Chạy chuỗi sửa lỗi tổng hợp 1 chạm.
- **`Fix - 0x0000011b RPC`**: Đặt `RpcAuthnLevelPrivacyEnabled = 0` (sửa lỗi PrintNightmare).
- **`Unlock - Share Printer`**: Mở khóa chính sách/quyền chia sẻ máy in.
- **`Fix Services SCAN`**: Khôi phục/bật dịch vụ Scan (`stisvc` — Windows Image Acquisition / WIA) cho máy in đa chức năng (in + scan).
- **`Fix HP Printer Icon`**: Sửa lỗi hiển thị icon máy in HP.
- **`Restart All Services Spooler`**: Khởi động lại dịch vụ Print Spooler và các service liên quan.
- **Nhóm `Fix - Spooler` theo từng bản build Windows**:
  - Windows 7 / 10: `Win7 SP1`, `10_21H1`, `10_21H2`, `10_22H2`, `10_LTSC`
  - Windows 11: `11_21H2`, `11_23H2`, `11_24H2`, `11_25H2`
  - *(Thường áp chính sách Spooler hoặc thay file DLL hệ thống như `win32spl.dll` theo đúng build Windows để vượt qua các bản vá PrintNightmare & RPC).*

---

## 4. Dọn Dẹp Triệt Để (Cleanup / Reset)

- `Del - All Drivers Registry`: Xóa sạch khóa driver máy in trong Registry.
- `Del - All Printer Devices`: Gỡ toàn bộ máy in đã cài trên máy.
- `Del - All Port Printer`: Xóa các cổng máy in cũ/rác.
- `Del - All Cache Printer`: Xóa cache thư mục `spool\PRINTERS` và `spool\drivers`.
- `Del - Windows Credentials`: Xóa toàn bộ Windows Credentials đã lưu.
- `Remover Driver Printer`: Gỡ driver máy in.
- `Clear - All Print Queue`: Xóa sạch toàn bộ lệnh in đang kẹt trong hàng đợi.

---

## 5. Lối Tắt Mở Nhanh Công Cụ Windows

- `Open System Properties` (`sysdm.cpl`)
- `Open WorkGroup` (mở cấu hình Computer Name / Workgroup)
- `Open Print Management` (`printmanagement.msc`)
- `Devices and Printer` (`control printers`)
- `Network - Sharing Center` (`control /name Microsoft.NetworkAndSharingCenter`)
- `Open About Windows` (`winver`)

---

## 6. Đối Chiếu & Đề Xuất Bổ Sung Cho NKOne Printer Doctor

| Hạng mục | Trạng thái trong NKOne Printer Doctor | Ghi chú đề xuất |
| :--- | :--- | :--- |
| Trace 7 tầng Client ↔ Host & P2P Live Trace | **Đã có (vượt trội)** | Tự động bắt mã lỗi Win32, không phụ thuộc ngôn ngữ Windows. |
| Fix `0x0000070d`, `0x0000011b`, `0x00000709`, `0x00000bcb`, SMB Signing Win11 24H2 | **Đã có + Backup/Rollback `.reg`** | An toàn hơn việc thay file DLL `win32spl.dll` thủ công. |
| Quản lý Credential, `.inf` Parser, Local Port Fallback, LAN Discovery, `printers.json` | **Đã có** | Đáp ứng đầy đủ từ cài thủ công đến cài hàng loạt. |
| **Hiển thị Machine SID & cảnh báo trùng SID khi P2P Trace** | *Đề xuất thêm* | Rất hữu ích cho văn phòng dùng chung bản ghost Windows. |
| **Tạo nhanh User Share trên Host (`Create User Sharing Printer`)** | *Đề xuất thêm* | Tạo tài khoản local `PasswordNeverExpires` + thêm quyền Share. |
| **Fix Show WORKGROUP + NetBIOS over TCP/IP + On/Off Password Sharing** | *Đề xuất thêm* | Xử lý nhanh lỗi không thấy máy chủ trong mạng Workgroup. |
| **Fix Services SCAN (`stisvc`)** | *Đề xuất thêm* | Hỗ trợ máy in đa chức năng (in + scan). |
| **Thanh lối tắt công cụ Windows** (`control printers`, `printmanagement.msc`, `lusrmgr.msc`, `winver`) | *Đề xuất thêm* | Tiện lợi cho IT Support khi cần kiểm tra sâu. |
