# Memory: Khắc phục lỗi mất kết nối & 0x0000070d trên Canon LBP2900 (Share)

## 1. Bối cảnh & Môi trường
- **Ngày ghi nhận:** 2026-12-23
- **Máy chủ share (Host):** `YN-SHICB-RUANSX` (cổng `USB002`, Print Processor: `winprint`)
- **Máy trạm (Client):** `DELL` (Windows 11, giao diện tiếng Trung, user: `C:\Users\DELL`)
- **Thiết bị:** Máy in `Canon LBP2900` (driver CAPT đặc thù, không phải PCL/PS chuẩn)
- **Đường dẫn share:** `\\YN-SHICB-RUANSX\Canon LBP2900`

## 2. Triệu chứng lỗi theo trình tự
1. Mạng và SMB tới `YN-SHICB-RUANSX` (cổng 445/135) thông bình thường, nhưng bấm in bị kẹt popup **"Please wait a moment"**.
2. Kiểm tra `Get-PrintJob` thấy lệnh in **ID 7** treo ở trạng thái `Spooling` với `Size = 0` (`spoolsv.exe` bình thường, PID `4044`, ~35 MB RAM).
3. Gỡ máy in và kết nối lại thì gặp lỗi **`0x0000070d`** (*操作失败，错误为 0x0000070d*) ngay sau bước chấp nhận cài driver (`CNAB4RDD.DLL` + UAC).
4. Trong wizard thêm máy in thủ công, mục **端口类型 (Type of port)** bị mất **`Local Port`**, chỉ còn `Virtual Port Monitor` và `vprtmon`.
5. Chạy `Get-PrinterDriver` báo lỗi **`HRESULT 0x8007070d`**.
6. Chạy `rundll32 printui.dll,PrintUIEntry /ia ...` chỉ ra thông báo gốc: **`指定的环境无效` (*The specified environment is invalid* — `0x0000070d`)**.

## 3. Các bước đã thử & kết quả thực tế
| Bước | Thao tác đã thực hiện | Kết quả |
| :--- | :--- | :--- |
| 1 | Kiểm tra kết nối mạng / cổng SMB `445`, `135` và dịch vụ `Spooler` | Kết nối mạng ổn, `Spooler` đang `Running` / `Automatic`. |
| 2 | Xóa job `ID 7` (`Remove-PrintJob`) và kiểm tra thông tin máy in `$p` | Xác nhận máy in là `\\YN-SHICB-RUANSX\Canon LBP2900` (cổng `USB002`, `winprint`). |
| 3 | Chỉnh chính sách RPC (`RpcUseNamedPipeProtocol = 1`, `RpcAuthentication = 0`, `RpcAuthnLevelPrivacyEnabled = 0`) | Máy in báo lỗi → gỡ máy in, connect lại báo lỗi **`0x0000070d`**. |
| 4 | Hoàn tác khóa `RpcUseNamedPipeProtocol` và `RpcAuthentication` về mặc định | Vẫn báo lỗi **`0x0000070d`** khi add lại máy in. |
| 5 | Thử tạo `Local Port` thủ công qua giao diện `添加打印机` (Settings / Control Panel) | Danh sách **端口类型** mất `Local Port` (chỉ còn `Virtual Port Monitor`, `vprtmon`). |
| 6 | Chạy `Add-PrinterPort` và `Get-PrinterDriver` bằng PowerShell (Admin) | `Add-PrinterPort` báo lỗi `0x80070709`; `Get-PrinterDriver` báo lỗi **`HRESULT 0x8007070d`**. |
| 7 | Kiểm tra `localspl.dll` (`Test-Path`) và chạy `sfc /scannow` | `localspl.dll` tồn tại (`True`); `sfc /scannow` tìm thấy và sửa thành công file hệ thống bị hỏng → đã khởi động lại máy. |
| 8 | Tạo lại khóa `Monitors\Local Port` (`Driver = localspl.dll`) và thử add `Local Port` `\\YN-SHICB-RUANSX\Canon LBP2900` | `Local Port` (`本地端口`) hiện lại, nhưng báo **`拒绝访问` (Access Denied)**. |
| 9 | Chạy `cmdkey /add:YN-SHICB-RUANSX` và bật `AllowInsecureGuestAuth = 1` | Tạo `Local Port` vẫn báo **`拒绝访问`**. |
| 10 | Bấm đúp trực tiếp `\\YN-SHICB-RUANSX\Canon LBP2900` trong File Explorer | Tải được `CNAB4RDD.DLL`, hiện hộp thoại UAC cài driver, bấm **是 (Yes)** xong vẫn báo **`0x0000070d`**. |
| 11 | Xóa cache thư mục `C:\Windows\System32\spool\drivers\x64\3\*` và restart `Spooler` | Bấm vào máy in share vẫn báo **`0x0000070d`**. |
| 12 | Chạy `rundll32 printui.dll,PrintUIEntry /ia /m "Canon LBP2900" /f "...\CNAB4STD.INF"` | Hiện popup lỗi **`0x0000070d` — `指定的环境无效` (The specified environment is invalid)**. |
| 13 | Kiểm tra khóa `Environments\Windows x64` | **Trả về trống** (xác nhận khóa Registry môi trường in 64-bit bị mất). |
| 14 | Tạo lại đầy đủ nhánh `Environments\Windows x64` (`Directory = x64`, `Drivers\Directory = 3`, `Print Processors\winprint\Driver = winprint.dll`) & restart `Spooler` | **Khắc phục thành công.** `Get-PrinterDriver` chạy sạch, hết lỗi `0x8007070d`, kết nối và sử dụng lại được máy in. |

## 4. Nguyên nhân gốc (Root Cause)
- Khóa Registry định nghĩa môi trường in 64-bit **`HKLM:\SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64`** trên máy client (`DELL`) bị thiếu/hỏng (đi kèm mất khóa `Monitors\Local Port` và một số file hệ thống lỗi được `sfc /scannow` sửa).

## 5. Lệnh khôi phục chuẩn đã áp dụng thành công
Chạy trên **PowerShell (Administrator)** trên máy client (`DELL`):

```powershell
# 1. Khôi phục khóa Local Port (nếu bị mất)
New-Item -Path "HKLM:\SYSTEM\CurrentControlSet\Control\Print\Monitors\Local Port" -Force | Out-Null
Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Control\Print\Monitors\Local Port" -Name "Driver" -Value "localspl.dll"

# 2. Khôi phục đầy đủ nhánh Environments\Windows x64
$base = "HKLM:\SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64"
New-Item -Path "$base\Drivers\Version-3" -Force | Out-Null
New-Item -Path "$base\Print Processors\winprint" -Force | Out-Null
Set-ItemProperty -Path $base -Name "Directory" -Value "x64"
Set-ItemProperty -Path "$base\Drivers" -Name "Directory" -Value "3"
Set-ItemProperty -Path "$base\Print Processors\winprint" -Name "Driver" -Value "winprint.dll"

# 3. Khởi động lại Spooler
Restart-Service Spooler -Force
```
