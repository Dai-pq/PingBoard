# PingBoard — Security, Performance & Operations Rules

1. **Chống SSRF đa lớp (Bắt buộc cho cả HTTP Checker và SSL Checker):**
   - Mọi kết nối mạng ra ngoài phải đi qua `SsrfSafeConnectCallback` với `UseProxy = false`.
   - Giải phân giải DNS 1 lần qua `Dns.GetHostAddressesAsync`, chuẩn hóa IPv4-mapped IPv6 (`MapToIPv4()`), kiểm tra **toàn bộ** IP trả về. Nếu **bất kỳ** IP nào nằm trong dải cấm thì từ chối ngay (`ErrorType.SsrfBlocked`).
   - Thử kết nối lần lượt qua danh sách IP hợp lệ (ưu tiên IPv4 trước trên VPS không có IPv6) — không để socket tự phân giải DNS lại.
   - Kể cả khi `PINGBOARD_ALLOW_PRIVATE_NETWORK=true`, luôn chặn cứng **`169.254.169.254`** và **`fd00:ec2::254`** (Cloud Metadata).
   - Tắt `AllowAutoRedirect`; tự xử lý redirect tối đa 5 bước qua lại bộ lọc SSRF.
   - Tách 2 Named `HttpClient`: `"MonitorStrict"` (xác thực TLS chặt) và `"MonitorInsecureTls"` (chỉ cho endpoint bật `IgnoreTlsErrors`).

2. **Mã hóa & Bí mật:**
   - Mã hóa `AlertChannel.EncryptedConfig` và `MonitorEndpoint.EncryptedHeaders` thống nhất bằng **AES-256-GCM** với `PINGBOARD_ENCRYPTION_KEY`, tiền tố phiên bản `v1:<nonce>:<tag>:<cipher>`.
   - Persist ASP.NET Core Data Protection keys tại `/app/keys` (cấp quyền ghi cho `$APP_UID` trong `Dockerfile`).
   - **Tuyệt đối không log** password, `PasswordHash`, `EncryptedConfig`, `EncryptedHeaders`, token, webhook URL hay connection string.

3. **Tối ưu RAM trên VPS 1 vCPU / 1 GB RAM (< 300 MB App RAM):**
   - Tắt Server GC trong `PingBoard.Web.csproj` (`<ServerGarbageCollector>false</ServerGarbageCollector>`, `<ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>`), **không đặt `DOTNET_GCHeapHardLimit` thủ công**.
   - Dùng `HttpCompletionOption.ResponseHeadersRead` và giới hạn đọc response body tối đa **64 KB**.
   - **Blazor Render Mode:** Chỉ dùng `@rendermode InteractiveServer` cho khu vực Admin (`/admin/*`), gộp cập nhật 1–2 giây/circuit và luôn implement `IDisposable` hủy đăng ký event bus. Trang công khai `/status` bắt buộc là **Static SSR + OutputCache (30–60s) + Rate Limiting** (tuyệt đối không mở SignalR circuit).
   - PostgreSQL không publish cổng 5432; Docker logs bật xoay vòng (`10m x 3`); tách `/health/live` và `/health/ready`; Watchdog gọi `StopApplication()` (exit code 1) khi Scheduler Heartbeat treo > 60s.
