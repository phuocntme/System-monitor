# TaskbarMonitor

Ứng dụng desktop siêu nhẹ cho **Windows 11**, chạy ngầm và hiển thị trực tiếp thông số phần cứng theo thời gian thực ngay trên thanh **Taskbar** cạnh System Tray (tương tự TrafficMonitor), cập nhật định kỳ mỗi **1 giây**.

---

## 1. Tính năng nổi bật

### Hiển thị trực tiếp trên thanh Taskbar (bố cục 2 dòng gọn)
- **Cột 1 — Mạng (`↑` / `↓`)**: Tốc độ Upload / Download theo thời gian thực, tự động đổi đơn vị `KB/s` ↔ `MB/s` ở ngưỡng `1024 KB/s`. Mặc định tổng hợp toàn bộ card mạng vật lý đang kết nối (Wi-Fi / Ethernet, tự lọc bỏ card ảo, WSL, Hyper-V, Loopback, Tunnel/VPN), hoặc chọn riêng 1 card mạng trong menu.
- **Cột 2 — CPU & GPU**: Hiển thị `%` sử dụng và nhiệt độ (`°C`). Mặc định tự ưu tiên GPU rời (NVIDIA / AMD / Intel Arc) và cho phép chuyển đổi thủ công giữa các GPU.
- **Cột 3 — Tùy chọn thêm (`RAM` & `PWR`)**: Có thể bật/tắt nhanh cột `% RAM` (`Show RAM (%)`) và tổng công suất `PWR` (`Show Power (W)`) ngay trong menu chuột phải.
- **Độ sắc nét & giao diện Windows 11**:
  - Vẽ chữ bằng Win32 GDI `Segoe UI Semibold` có TrueType hinting + bù tương phản Gamma sRGB trên nền trong suốt (`UpdateLayeredWindow`), giữ độ sắc nét ngang đồng hồ hệ thống và không bị nháy giật khi đổi số.
  - Tự động đổi màu theo **Light / Dark mode** của Windows 11 (`SystemUsesLightTheme`), hỗ trợ màn hình **Per-Monitor V2 High-DPI**, và tự động ẩn khi mở ứng dụng/game **Fullscreen** hoặc khi bật **Auto-hide Taskbar**.
- **Đổi màu cảnh báo theo ngưỡng**:
  - Nhiệt độ CPU / GPU: Vàng cam khi `>= 75°C`, Đỏ khi `>= 85°C`.
  - Nhiệt độ SSD / NVMe: Vàng cam khi `>= 65°C`, Đỏ khi `>= 75°C`.
  - Tải CPU / GPU / RAM: Vàng cam khi `>= 85%`, Đỏ khi `>= 95%`.
  - Pin khi đang xả: Vàng cam khi `<= 20%`, Đỏ khi `<= 10%`.

### Bảng thông tin mở rộng khi rê chuột (Hover Popup)
Ứng dụng sử dụng cơ chế **lấy mẫu 2 tầng** (chạy nền nhẹ tối đa; tự động tăng tốc cập nhật toàn bộ cảm biến phụ lên **1 giây/lần** ngay khi bạn rê chuột vào widget):
1. **CPU**: Tên chip, `%` tải, nhiệt độ `°C`, công suất tiêu thụ `Power (W)`.
2. **GPU**: Tên card, `%` tải, nhiệt độ `°C`, công suất `Power (W)`, bộ nhớ `VRAM (GB)` (tích hợp đọc giới hạn NVML và bộ lọc xung nhiễu driver NVIDIA).
3. **System Power**: Tổng công suất toàn hệ thống theo nguồn thực tế — đo **toàn bộ laptop** qua mạch quản lý Pin khi chạy Pin (`Whole System (Battery)` kèm phần tách `Other`), hoặc tổng hợp `CPU + GPU rời + DRAM + Sạc Pin` khi cắm nguồn AC.
4. **Memory**: `%` đang dùng và dung lượng `Used / Total (GB)`.
5. **Storage (SSD / NVMe)**: Tốc độ Đọc/Ghi (`R` / `W`), nhiệt độ ổ cứng (`°C`), `% Health` SMART (nếu ổ hỗ trợ), kèm dung lượng trống các phân vùng (`C:`, `D:`, ...).
6. **Battery**: `%` pin, công suất sạc/xả (`+W` / `-W` / `0.0 W (AC Direct)`), thời gian còn lại khi xả, điện áp (`V`), `% Health` và số chu kỳ sạc (`Cycles`).
7. **Cooling Fans**: Tốc độ quạt (`RPM`) từ bo mạch chủ / GPU, hỗ trợ WMI riêng cho laptop Lenovo LOQ / Legion.
8. **Network**: Card mạng đang theo dõi, tốc độ hiện tại và tổng dung lượng phiên làm việc.

---

## 2. Yêu cầu hệ thống & Cài đặt lần đầu

1. **Hệ điều hành**: Windows 11 (hoặc Windows 10) 64-bit.
2. **.NET Runtime**: Đã cài **.NET 8 Desktop Runtime (`x64`)** (ứng dụng đóng gói dạng Framework-dependent nên chỉ nặng ~5.4 MB).
3. **Quyền Administrator**: Ứng dụng yêu cầu quyền Admin (`requireAdministrator`) để truy cập cảm biến phần cứng.
4. **Driver PawnIO (bắt buộc trên Windows 11 mới để đọc nhiệt độ & công suất CPU)**:
   - Do Windows 11 chặn driver `WinRing0` cũ, `LibreHardwareMonitorLib 0.9.6` sử dụng driver ký số **PawnIO**.
   - Nếu nhiệt độ CPU hiện `--°C`, hãy chuột phải vào widget → chọn **`Install PawnIO Driver (for CPU Temp)...`** → chọn **Yes** để cài tự động qua `winget`, hoặc mở PowerShell (Admin) chạy:
     ```powershell
     winget install --id namazso.PawnIO --accept-source-agreements --accept-package-agreements
     ```
   - Cài xong, chuột phải vào widget → chọn **`Refresh Sensors & Position`**.

---

## 3. Hướng dẫn sử dụng

### Chạy ngay bản dựng sẵn
1. (Khuyên dùng) Copy toàn bộ thư mục `publish\win-x64` vào vị trí cố định như `C:\Program Files\TaskbarMonitor` trước khi bật tự khởi động.
2. Chạy tệp `TaskbarMonitor.exe` và bấm **Yes** ở hộp thoại UAC.

### Thao tác chuột & Menu cấu hình (Tiếng Anh)
| Thao tác | Tác dụng |
|---|---|
| **Rê chuột lên widget** | Mở bảng Popup chi tiết toàn bộ phần cứng (cập nhật 1 giây/lần) |
| **Nháy đúp chuột trái** | Mở nhanh **Windows Task Manager** |
| **Chuột phải lên widget hoặc Tray icon** | Mở menu cấu hình: |
| ├─ `Show RAM (%)` / `Show Power (W)` | Bật/tắt nhanh cột `% RAM` và tổng công suất `W` trên Taskbar |
| ├─ `Metrics` | Chọn các chỉ số hiển thị trên Taskbar (`CPU`, `GPU`, `Network`, `RAM (%)`, `Power (W)`) |
| ├─ `Text Size` | Đổi 4 cỡ chữ trên Taskbar: `Small`, `Normal (Default)`, `Large`, `Extra Large` |
| ├─ `GPU` | Chọn `Auto (Prefer Discrete)` hoặc chọn thủ công GPU cần theo dõi |
| ├─ `Network Adapter` | Chọn `Auto (All Physical)` hoặc chọn riêng 1 card mạng |
| ├─ `Start with Windows` | Tự chạy cùng Windows qua Task Scheduler (`HighestAvailable`, **không hiện UAC** mỗi lần mở máy) |
| ├─ `Hide in Fullscreen` | Tự ẩn khi chơi game hoặc xem video toàn màn hình |
| ├─ `Open Task Manager` | Mở Task Manager |
| ├─ `Refresh Sensors & Position` | Quét lại cảm biến phần cứng, theme và căn lại vị trí Taskbar |
| └─ `Exit` | Thoát ứng dụng |

### Lưu trữ cấu hình
Mọi tùy chọn được tự động lưu tại:
```text
%AppData%\TaskbarMonitor\settings.json
```
Để khôi phục cấu hình mặc định, hãy thoát ứng dụng (`Exit`) rồi xóa tệp `settings.json`.

### Lưu ý kỹ thuật khi đọc thông số
- **`% CPU` so với Task Manager**: `TaskbarMonitor` đọc `% Processor Time` (tỷ lệ thời gian xử lý thực, giống HWiNFO64 / TrafficMonitor), còn Task Manager của Windows 11 hiển thị `% Processor Utility` (có nhân thêm hệ số xung nhịp Turbo Boost so với xung gốc). Vì vậy hai số có thể lệch nhau khi CPU đang boost xung cao — đây là cơ chế bình thường của Windows.
- **Đo tổng công suất `System Power`**: Khi dùng **Pin**, số `Total` phản ánh **100% điện năng tiêu thụ toàn máy** (tính cả màn hình, bo mạch, SSD, quạt) đi qua mạch Pin. Khi **cắm sạc AC**, hầu hết laptop (như Lenovo LOQ/Legion) không xuất cảm biến tổng đầu vào củ sạc AC cho Windows, nên số `Total` là tổng công suất thực đo từ `CPU Package + GPU rời + DRAM` (+ công suất nạp Pin nếu đang sạc), chưa bao gồm khoảng `~10–25 W` phụ tải màn hình/bo mạch/SSD.

---

## 4. Cấu trúc dự án & Lệnh Build

```text
Monitor/
├── TaskbarMonitor.sln                 # Solution chính (.NET 8)
├── README.md                          # Tài liệu hướng dẫn sử dụng & build
├── publish/
│   └── win-x64/                       # Bản chạy phát hành gọn nhẹ (Framework-dependent)
├── src/
│   ├── TaskbarMonitor.Core/           # Thư viện logic thuần: models, formatters, selectors, storage
│   └── TaskbarMonitor/                # Ứng dụng WinForms + Win32 P/Invoke + LibreHardwareMonitorLib
└── tests/
    └── TaskbarMonitor.Tests/          # Bộ kiểm thử đơn vị xUnit
```

Mở PowerShell / Terminal tại thư mục gốc dự án để kiểm thử hoặc build lại từ mã nguồn:

```powershell
# Chạy toàn bộ unit tests (xUnit)
dotnet test TaskbarMonitor.sln --configuration Release

# Build ứng dụng Windows
dotnet build src/TaskbarMonitor/TaskbarMonitor.csproj --configuration Release

# Xuất bản chạy gọn nhẹ (yêu cầu máy đích có .NET 8 Desktop Runtime)
dotnet publish src/TaskbarMonitor/TaskbarMonitor.csproj --configuration Release -r win-x64 --no-self-contained -o publish/win-x64

# (Tùy chọn) Xuất bản độc lập chạy ngay không cần cài sẵn .NET 8
dotnet publish src/TaskbarMonitor/TaskbarMonitor.csproj --configuration Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64-standalone
```
