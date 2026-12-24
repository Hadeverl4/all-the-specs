# All The Specs

Ứng dụng Windows gom thông số phần cứng, cảm biến, SMART và các công cụ kiểm tra máy vào một chỗ. Giao diện tiếng Việt.

*An all-in-one hardware info, monitoring and testing tool for Windows, with a Vietnamese interface.*

## Tính năng

- **Phần cứng:** CPU, RAM, mainboard, BIOS, GPU, màn hình
- **Cảm biến:** nhiệt độ, xung nhịp, điện áp, công suất, kèm thấp nhất/cao nhất
- **Biểu đồ:** nhiệt độ, tải và công suất trong tối đa 60 phút gần nhất
- **Ổ cứng:** SMART của ổ NVMe, SATA và một số box USB
- **Pin:** độ chai, dung lượng, công suất sạc/xả
- **Sức khỏe máy:** kết luận dễ hiểu, xuất báo cáo HTML không kèm số serial
- **Cảnh báo nhiệt độ** và icon ở khay hệ thống
- **Công cụ:** đo tốc độ ổ, phân tích dung lượng, quản lý app khởi động, test bàn phím và màn hình

## Tải về

Tải bản mới nhất ở mục [Releases](https://github.com/Hadeverl4/all-the-specs/releases/latest), giải nén rồi mở `AllTheSpecs.exe`.

## Yêu cầu

- Windows 10/11 64-bit
- Quyền admin và driver [PawnIO](https://pawnio.eu) để đọc nhiệt độ, xung nhịp CPU
- Quyền admin để đọc SMART của ổ SATA và USB

Không có quyền admin thì app vẫn chạy, chỉ thiếu các số liệu trên.

## Build

Cần [.NET 10 SDK](https://dotnet.microsoft.com/download). Chạy `build.cmd`, kết quả nằm ở `dist\AllTheSpecs.exe`.

Đẩy một tag dạng `v1.2.3` lên GitHub thì bản phát hành được build và đăng tự động.

Xuất báo cáo từ dòng lệnh:

```
AllTheSpecs.exe --report bao-cao.html
AllTheSpecs.exe --report bao-cao.txt
```

## Hạn chế

- Tốc độ quạt và một số cảm biến không đọc được trên nhiều laptop.
- Phần đọc SMART của ổ SATA chưa được thử trên ổ thật.

## Thư viện

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0)
- [DiskInfoToolkit](https://github.com/Blacktempel/DiskInfoToolkit), [RAMSPDToolkit](https://github.com/Blacktempel/RAMSPDToolkit), [BlackSharp](https://github.com/Blacktempel/BlackSharp) (MPL-2.0)
- [HidSharp](https://software.seekye.com/hidsharp)
- [.NET](https://dot.net) và System.Management (MIT)

## Giấy phép

[MIT](LICENSE). Các thư viện ở trên giữ giấy phép riêng của chúng.
