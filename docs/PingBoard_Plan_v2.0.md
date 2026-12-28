# PINGBOARD — Kế hoạch Thiết kế, Triển khai & Vận hành (v2.0)

> **Phiên bản:** 2.0 (Bản Production-Ready — đã khắc phục toàn bộ lỗi kỹ thuật v1.1 & bổ sung giám sát hiệu năng API)  
> **Ngày cập nhật:** 28/12/2026  
> **Stack cốt lõi:** .NET 10, ASP.NET Core, Blazor (Interactive Server cho Admin + Static SSR cho Public Status), PostgreSQL 17, Caddy, Docker Compose

---

## 1. Mục tiêu, Phạm vi & Tiêu chí Thành công

**PingBoard** là hệ thống giám sát **Uptime & Hiệu năng API** tự vận hành (self-hosted), giúp lập trình viên và nhóm kỹ thuật nhỏ phát hiện kịp thời khi website hoặc API bị sập, phản hồi chậm (suy giảm hiệu năng), hoặc chứng chỉ SSL sắp hết hạn / không hợp lệ.

### Giả định nguồn lực & Hạ tầng đích
- **Nhân sự & Thời gian:** 01 người phát triển, quỹ thời gian 12–15 giờ/tuần trong 8 tuần (tổng ~96–120 giờ, đã bố trí buffer ở Tuần 7–8).
- **Hạ tầng VPS tối giản:**
  - **CPU & RAM:** 1 vCPU, 1 GB RAM vật lý + **bắt buộc cấu hình 1–2 GB Swap**.
  - **Ổ đĩa:** tối thiểu **20 GB SSD** (dữ liệu thô 7 ngày + index ~0,7–1 GB, cộng OS, Docker images và bản backup).
  - **Triển khai:** Trọn gói bằng `docker compose up -d` kèm reverse proxy HTTPS tự động (Caddy).

### Tiêu chí nghiệm thu bản 1.0 (đo lường được)
1. **Cài đặt siêu tốc:** Người mới dựng hệ thống (kèm HTTPS qua Caddy) và tạo được endpoint đầu tiên trong **dưới 5 phút** với `docker compose up -d`.
2. **Hiệu năng & Bộ nhớ:** Vận hành ổn định **500 endpoint** với chu kỳ 60 giây trong **24 giờ liên tục** (chạy thử tải thật):
   - Container ứng dụng .NET tiêu thụ **< 300 MB RAM** đo bằng `docker stats` (giới hạn an toàn `mem_limit: 384m` để không bị OOM-kill khi spike).
   - Toàn hệ thống (App + PostgreSQL + Caddy) nằm gọn trong ngân sách RAM của VPS 1 GB + Swap.
3. **Độ chính xác lập lịch:** Độ trễ khởi chạy thực tế `p95(StartedAt - ScheduledAt) <= 5 giây`, đo trực tiếp qua metric `pingboard_scheduler_lag_ms`.
4. **An toàn dữ liệu & Cô lập lỗi:** Không mất cảnh báo khi restart container; một nhóm endpoint bị treo tới timeout không làm trễ lịch các endpoint còn lại.

### Ngoài phạm vi bản 1.0 (chuyển sang Kế hoạch Nâng cấp)
Đa tổ chức (multi-tenancy), RBAC nhiều vai trò, giám sát phân tán nhiều vùng địa lý (edge agents), theo dõi tài nguyên CPU/RAM máy chủ đích, và ứng dụng di động.

---

## 2. Yêu cầu Chức năng (Functional Requirements)

Phân mức ưu tiên: **P0** (bắt buộc cho v0.1 / cốt lõi), **P1** (hoàn thiện Release 1.0), **P2** (giai đoạn nâng cấp Release 1.1+).

| Mã | Yêu cầu | Điều kiện nghiệm thu | Ưu tiên |
|---|---|---|---|
| **F01** | Đăng nhập quản trị & Bảo mật tài khoản | Tạo tài khoản đầu tiên tự động từ biến môi trường (băm mật khẩu bằng `PasswordHasher<T>` / Argon2id); bắt buộc đổi mật khẩu ở lần đăng nhập đầu; khóa tạm 15 phút sau 5 lần nhập sai. | P0 |
| **F02** | Quản lý Endpoint (`MonitorEndpoint`) | Thêm, sửa, xóa mềm (soft-delete), tạm dừng/tiếp tục; chu kỳ `30s – 3600s`; `TimeoutSeconds` mặc định `10s` (tối đa `30s`, bắt buộc `< IntervalSeconds`). | P0 |
| **F03** | Kiểm tra HTTP/HTTPS API nâng cao | Hỗ trợ Method (`GET/HEAD/POST`), Custom Headers (mã hóa DB), Request Body, Follow Redirects (tối đa 5 bước), Expected Status Codes (mặc định `200-399`, hỗ trợ khoảng/danh sách như `200-299,301`), tùy chọn `IgnoreTlsErrors`; ghi latency (ms), status code và phân loại `ErrorType`; giới hạn đọc body tối đa 64 KB. | P0 |
| **F04** | Phát hiện sự cố & Fast-Retry | Lỗi N lần liên tiếp (mặc định 3) mở sự cố `Down`; thành công M lần liên tiếp (mặc định 2) tự động đóng. Sau lỗi đầu tiên, rút ngắn chu kỳ kiểm tra lại (`RetryIntervalSeconds`, mặc định 15s) để rút ngắn thời gian phát hiện xuống ~45s. | P0 |
| **F05** | Cảnh báo Telegram (Outbox) | Gửi 1 lần khi mở sự cố và 1 lần khi phục hồi; đảm bảo thứ tự gửi; 1 lần gửi đầu + tối đa 3 lần thử lại (tổng 4 lần); tôn trọng `retry_after` khi bị HTTP 429; có nút **Gửi tin nhắn thử**. | P0 |
| **F06** | Dashboard Realtime (Admin) | Giao diện quản trị Blazor Interactive Server tự động cập nhật trạng thái và biểu đồ latency trong vòng 2 giây (gộp batch update mỗi 1–2 giây/circuit để tránh quá tải). | P0 |
| **F07** | Giám sát & Cảnh báo SSL | Tách tiến trình kiểm tra chứng chỉ chuyên biệt mỗi 6 giờ qua `SslStream` (đi qua bộ lọc SSRF); xác thực chain & hostname; báo tại các mốc **30, 14, 7, 1, 0 ngày** và khi chứng chỉ **không hợp lệ (`SslInvalid`)**; chống gửi trùng lặp. | P0 |
| **F08** | Thống kê Uptime & Độ trễ | Hiển thị tỷ lệ uptime 24h, 7d, 30d (kết hợp `HourlyStat` + dữ liệu thô giờ hiện tại), `AvgLatency` có trọng số và `p95` chính xác tính từ histogram buckets. | P1 |
| **F09** | Kênh cảnh báo Discord | Hỗ trợ gán nhiều kênh cảnh báo độc lập cho từng endpoint; có nút gửi thử. *(Email/SMTP qua MailKit chuyển sang P2 để giữ buffer Tuần 7–8; có thể đưa lên P1 nếu xong sớm.)* | P1 |
| **F10** | Trang trạng thái công khai (`/status`) | Render bằng **Static SSR + Output Cache (30–60s)** + Rate Limiting (không tạo SignalR circuit); chỉ hiển thị endpoint đánh dấu công khai, tuyệt đối không lộ URL nội bộ, headers hay thông báo lỗi nhạy cảm. | P1 |
| **F12** | **Cảnh báo suy giảm hiệu năng (`Degraded`)** | Cấu hình ngưỡng `LatencyThresholdMs` theo từng endpoint; nếu K lần liên tiếp (mặc định 3) phản hồi thành công nhưng chậm hơn ngưỡng -> chuyển trạng thái `Degraded`, mở sự cố loại `Degraded` và gửi cảnh báo riêng; tự phục hồi khi dưới ngưỡng M lần liên tiếp. | P1 |
| **F11** | Kiểm tra TCP, ICMP Ping, Từ khóa, Email SMTP | Thiết kế sẵn interface `IMonitorChecker` và `IAlertSender` để mở rộng ở Release 1.1 mà không sửa Scheduler/Outbox. | P2 |

---

## 3. Yêu cầu Phi chức năng & Bảo mật Chuyên sâu

### 3.1. Ổn định, Dữ liệu & Kiểm thử
- **Cô lập lỗi & Chống bão cảnh báo:** Một endpoint treo không làm ảnh hưởng các endpoint khác. Có cơ chế **Canary Guard** phát hiện khi chính VPS mất kết nối Internet để tạm hoãn mở hàng trăm sự cố giả.
- **Khôi phục trạng thái:** Khi restart container, toàn bộ lịch kiểm tra, trạng thái runtime (`MonitorRuntime`), sự cố đang mở và hàng đợi Outbox chưa gửi đều được khôi phục đầy đủ.
- **Chính sách lưu trữ:** Giữ `CheckResult` thô **7 ngày**, `HourlyStat` **90 ngày** (ước tính ~0,7–1 GB tổng dung lượng DB cho 500 endpoint/60s).
- **Kiểm thử & CI:** Unit Test dùng `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`) cho Scheduler, Jitter, IncidentEvaluator, Histogram p95, SSRF IP filter; Integration Test với PostgreSQL thật qua Testcontainers; CI tự động trên mỗi PR.

### 3.2. Thiết kế Bảo mật Thực chiến
1. **Chống SSRF đa lớp tại tầng Socket (chống DNS Rebinding & IPv6 bypass):**
   - Tắt proxy hệ thống trên `SocketsHttpHandler` (`UseProxy = false`) để đảm bảo mọi kết nối đều đi qua `ConnectCallback`.
   - Trong `ConnectCallback`: tự gọi `Dns.GetHostAddressesAsync(host, ct)` một lần duy nhất, chuẩn hóa mọi địa chỉ IPv4-mapped IPv6 (`if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4()`), kiểm tra **toàn bộ** danh sách IP trả về. Nếu **bất kỳ** IP nào nằm trong dải cấm thì **từ chối ngay** (`SsrfBlocked`). Sau đó **duyệt thử kết nối lần lượt** (ưu tiên IPv4 trước trên VPS không có IPv6, fallback sang các IP hợp lệ còn lại) bằng `Socket.ConnectAsync(validatedIp, port, ct)` trực tiếp tới IP đã kiểm duyệt (không để socket tự phân giải DNS lại, tránh lỗi với domain dual-stack IPv4/IPv6).
   - **Danh sách dải IP bị chặn mặc định:**
     - **IPv4:** `0.0.0.0/8`, `10.0.0.0/8`, `100.64.0.0/10` (CGNAT), `127.0.0.0/8`, `169.254.0.0/16` (Link-local & Cloud Metadata), `172.16.0.0/12`, `192.0.0.0/24`, `192.168.0.0/16`, `198.18.0.0/15`, `224.0.0.0/4`, `240.0.0.0/4`, `255.255.255.255/32`.
     - **IPv6:** `::/128`, `::1/128`, `fc00::/7`, `fe80::/10`, `ff00::/8`, `64:ff9b::/96` (NAT64).
   - **Quy tắc bất biến:** Kể cả khi bật `PINGBOARD_ALLOW_PRIVATE_NETWORK=true` (dùng cho mạng LAN nội bộ hoặc lúc chạy load test), địa chỉ Cloud Metadata **`169.254.169.254`** và **`fd00:ec2::254`** vẫn **luôn bị chặn**.
   - Chỉ cho phép scheme `http` và `https`; khi theo dõi redirect (tối đa 5 bước), mỗi hop chuyển hướng đều phải đi qua lại `ConnectCallback`.
2. **Mã hóa bí mật thống nhất (AES-256-GCM):**
   - Chốt **duy nhất 1 cơ chế** mã hóa cho dữ liệu nhạy cảm lưu DB (`AlertChannel.EncryptedConfig` và `MonitorEndpoint.EncryptedHeaders`): **AES-256-GCM** dùng khóa 32-byte base64 từ `PINGBOARD_ENCRYPTION_KEY` (sinh bằng `openssl rand -base64 32`).
   - Lưu ciphertext kèm tiền tố phiên bản: `v1:<base64_nonce_12B>:<base64_tag_16B>:<base64_ciphertext>` để hỗ trợ xoay khóa (key rotation) ở bản nâng cấp sau mà không downtime.
3. **ASP.NET Core Data Protection Keys (bắt buộc persist & cấp quyền):**
   - Dùng cho Cookie xác thực và Antiforgery token của Blazor. Bắt buộc mount Docker volume cố định tại `/app/keys`. Trong `Dockerfile`, trước khi chuyển sang non-root `USER $APP_UID`, phải tạo sẵn và cấp quyền `RUN mkdir -p /app/keys && chown $APP_UID:$APP_UID /app/keys` để không gặp `UnauthorizedAccessException` khi container khởi động lần đầu.
4. **Bảo vệ Đăng nhập & Mạng:**
   - Reverse proxy **Caddy** tự động cấp HTTPS (Let's Encrypt) và chuyển tiếp WebSocket cho Blazor Admin; cấu hình `UseForwardedHeaders()` trong ASP.NET Core (chỉ tin tưởng dải mạng bridge nội bộ Docker).
   - Cookie auth cấu hình `HttpOnly = true`, `SecurePolicy = CookieSecurePolicy.SameAsRequest` (tự động gắn cờ `Secure` khi chạy sau HTTPS Caddy qua `X-Forwarded-Proto`, đồng thời vẫn đăng nhập được khi test local HTTP `:80`), `SameSite = Strict`, `SlidingExpiration = true`.
   - Rate limit endpoint đăng nhập (tối đa 10 req/phút/IP) + Lockout tài khoản 15 phút sau 5 lần sai liên tiếp.
   - Bắt buộc đổi mật khẩu ngay sau lần đăng nhập đầu (`MustChangePassword = true`); hướng dẫn người vận hành **xóa `PINGBOARD_ADMIN_PASSWORD` khỏi `.env`** sau khi khởi tạo xong.
   - **Không publish cổng `5432`** của PostgreSQL ra host.
5. **Chống lộ thông tin nhạy cảm trong Log:**
   - Xây dựng `Serilog DestructuringPolicy` lọc/che giấu các trường `Password`, `PasswordHash`, `EncryptedConfig`, `EncryptedHeaders`, `Authorization`, `Token`, `WebhookUrl`, `ConnectionString`.

---

## 4. Kiến trúc Hệ thống, Công nghệ & Cơ chế Vận hành

Áp dụng **Modular Monolith** theo **Clean Architecture** (1 ứng dụng .NET kết nối 1 PostgreSQL, đứng sau Caddy) để tối ưu tài nguyên trên VPS 1 GB RAM nhưng vẫn sạch ranh giới để tách worker/agent sau này.

> **Lưu ý đặt tên quan trọng:** Entity chính được đặt tên là **`MonitorEndpoint`** (không dùng `Monitor`) để tránh xung đột tên với `System.Threading.Monitor` khi bật `ImplicitUsings`.

### 4.1. Luồng Xử lý Cốt lõi (Pipeline)

```mermaid
flowchart LR
    S["SchedulerService\n(PriorityQueue + Jitter\n+ Fast-Retry)"] -->|BoundedChannel 1000| W["WorkerPoolService\n(100 Async Workers\n+ SsrfSafeHttpHandler)"]
    W -->|BoundedChannel 2000| B["BatchWriter + IncidentEvaluator\n(Single-threaded Consumer\n+ Canary Guard)"]
    B -->|Batch 100 rows / 2s| DB[(PostgreSQL 17)]
    B -->|Outbox trong cùng Tx| DB
    B -->|Debounced Event 1-2s| UI["Admin Dashboard\n(Blazor Interactive Server)"]
    DB -->|Poll 5s| O["OutboxDispatcher\n(Telegram / Discord)"]
    SSL["SslCertificateCheckService\n(Mỗi 6 giờ, SslStream)"] -->|Update + Outbox| DB
    PUB["Public Status /status\n(Static SSR + OutputCache)"] -.->|Read Cached| DB
```

### 4.2. Chi tiết từng thành phần & sửa lỗi kiến trúc v1.1

#### A. Scheduler, Startup, Jitter & Fast-Retry
- **Migration & Seed:** Khi khởi động, chạy `Database.MigrateAsync()` (điều khiển qua `PINGBOARD_AUTO_MIGRATE=true`). Nếu bảng `User` trống, tạo tài khoản admin từ biến môi trường với `MustChangePassword = true`.
- **Khôi phục mạch sự cố:** Nạp danh sách `MonitorEndpoint` (`IsPaused = false && IsDeleted = false`) kèm bản ghi `MonitorRuntime` tương ứng và các `Incident` chưa đóng (`ResolvedAt IS NULL`).
- **Rải lịch bằng Jitter:** Lần chạy đầu tiên được gán `Now + Random(0, IntervalSeconds)` để tránh thundering herd tại giây 0.
- **Đánh thức tức thì:** Dùng `SemaphoreSlim` hoặc `Channel` tín hiệu nội bộ để khi UI thêm/sửa/tạm dừng/xóa endpoint, Scheduler cập nhật `PriorityQueue` ngay lập tức.
- **Fast-Retry khi phát hiện lỗi đầu tiên:** Khi `ConsecutiveFailures > 0` nhưng chưa đạt `FailureThreshold`, lượt kiểm tra kế tiếp được lên lịch sau `Math.Min(RetryIntervalSeconds, IntervalSeconds)` (mặc định 15s) thay vì chờ đủ 60s.
- **Deterministic Time:** Toàn bộ Scheduler, Jitter, Rollup và Retry inject **`TimeProvider`** (từ .NET 8/10) thay vì gọi trực tiếp `DateTimeOffset.UtcNow`, giúp Unit Test chạy tức thì với `FakeTimeProvider`.

#### B. Worker Pool, In-Flight Guard & HTTP Checking
- **Quy mô Worker:** Mặc định **`PINGBOARD_WORKER_COUNT=100`** (thay vì 50). Lý do: với 500 endpoint/60s (~8,3 req/s) và timeout 10s, nếu mạng chậm đồng loạt, 50 worker chỉ đạt 5 req/s gây nghẽn hàng đợi và trễ lịch toàn hệ thống. 100–150 worker là các vòng lặp async thuần I/O nên chi phí RAM gần như không đáng kể.
- **In-Flight Guard:** `ConcurrentDictionary<Guid, DateTimeOffset>` ghi nhận endpoint đang được kiểm tra. Nếu quá hạn mà lượt cũ chưa xong -> bỏ qua lượt mới, ghi log Warning và tăng counter metric `pingboard_skipped_inflight_total`.
- **Cấu hình 2 Named `HttpClient` dùng chung (`SocketsHttpHandler`):**
  - Tách 2 named client: **`"MonitorStrict"`** (mặc định, xác thực TLS chặt) và **`"MonitorInsecureTls"`** (chỉ dùng cho endpoint bật `IgnoreTlsErrors = true`, không làm yếu bảo mật của các endpoint khác). Cả hai đều dùng chung `SsrfSafeConnectCallback` và `UseProxy = false`.
  - `PooledConnectionLifetime = TimeSpan.FromMinutes(5)` (nhận thay đổi DNS mới).
  - `AllowAutoRedirect = false` (tự xử lý redirect tối đa 5 bước để kiểm tra SSRF ở mỗi hop và tùy biến `FollowRedirects` theo từng endpoint).
  - `HttpClient.Timeout = Timeout.InfiniteTimeSpan`; áp timeout riêng cho từng endpoint bằng `CancellationTokenSource.CreateLinkedTokenSource(ct)` với `CancelAfter(TimeSpan.FromSeconds(endpoint.TimeoutSeconds))`.
  - Gọi `SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token)` và giới hạn đọc body tối đa **64 KB** (chỉ đọc khi cần kiểm tra nội dung ở P2; ở P0/P1 chỉ đọc status + headers rồi dispose response ngay để tránh OOM khi endpoint trả payload lớn).
  - Đặt `User-Agent: PingBoard/1.0 (+https://github.com/<owner>/pingboard)` (đọc động từ assembly version).
- **Đo độ trễ lập lịch:** Mỗi `CheckJob` mang theo `ScheduledAtUtc`; khi Worker bắt đầu chạy, tính `LagMs = (StartedAtUtc - ScheduledAtUtc).TotalMilliseconds` và đẩy vào histogram metric `pingboard_scheduler_lag_ms`.

#### C. Batch Writer, IncidentEvaluator & Canary Outage Guard
- **Single-threaded Evaluator / Partitioned Consumer:** `CheckResultChannel` (`BoundedChannelOptions(2000)`) được xử lý tuần tự theo lô (gom tối đa 100 bản ghi hoặc mỗi 2 giây) bởi **1 consumer duy nhất** (đủ sức xử lý hàng nghìn kết quả/giây trong RAM mà hoàn toàn loại bỏ race condition giữa 2 kết quả của cùng 1 endpoint).
- **Canary Outage Guard (Chống bão cảnh báo giả khi chính VPS mất mạng):**
  - Cấu hình qua `PINGBOARD_CANARY_ENABLED=true` (tắt được nếu chạy trong mạng nội bộ air-gapped hoặc load test offline) và `PINGBOARD_CANARY_TARGETS=1.1.1.1:443,8.8.8.8:53`.
  - Duy trì cửa sổ trượt 60 giây đếm tỷ lệ endpoint lỗi mạng (`Dns | Timeout | ConnectionRefused`).
  - Nếu tỷ lệ lỗi vượt **50%** tổng endpoint đang chạy (với tối thiểu 10 endpoint) -> chạy nhanh 2 kết nối TCP probe tới danh sách canary (timeout 3s).
  - Nếu **cả 2 canary đều thất bại** -> đánh dấu trạng thái `LocalNetworkOutage = true`, ghi log Warning, **vẫn ghi `CheckResult` nhưng tạm hoãn mở Incident mới** cho tới khi canary kết nối lại thành công.
- **Quy tắc xử lý tình huống biên (Edge Cases):**
  - **Pause endpoint khi đang có Incident mở:** Giữ nguyên Incident đang mở hay tự đóng với lý do `"Endpoint paused by admin"`? **Quy ước v2.0:** Tự đóng Incident với `Cause = "Paused by operator"` (không gửi cảnh báo phục hồi giả) và reset bộ đếm khi resume.
  - **Sửa URL / ExpectedStatusCodes / LatencyThresholdMs:** Tự động reset `ConsecutiveFailures`, `ConsecutiveSuccesses`, `ConsecutiveSlowChecks` về 0.
  - **Xóa endpoint:** Thực hiện **Soft-delete** (`IsDeleted = true`, `DeletedAt = UtcNow`, dừng lập lịch ngay) thay vì `DELETE CASCADE` trực tiếp lên hàng triệu dòng `CheckResult`. Job `DataRetentionService` sẽ dọn dần dữ liệu của endpoint đã xóa mềm theo lô.
  - **Trạng thái `Degraded` (F12):** Nếu kết quả thành công nhưng `LatencyMs > LatencyThresholdMs` trong K lần liên tiếp -> mở Incident loại `Degraded` và chuyển `MonitorRuntime.State = Degraded`. Nếu sau đó chuyển sang `Down`, tự động đóng Incident `Degraded` và mở Incident `Down`.

#### D. Outbox Dispatcher & Đảm bảo thứ tự Cảnh báo
- `NotificationDispatcherService` quét bảng `Notification` mỗi 5 giây với `Status = Pending && NextRetryAt <= UtcNow`.
- **Trạng thái `Sending` & Crash Recovery:** Khi nhận việc, cập nhật `Status = Sending`, `UpdatedAt = UtcNow`. Khi ứng dụng khởi động lại (hoặc mỗi 1 phút), mọi bản ghi kẹt ở `Sending` quá **2 phút** được reset về `Pending` (at-least-once delivery).
- **Đảm bảo thứ tự gửi:** Sắp xếp theo `CreatedAt ASC, Id ASC`; với các bản ghi có `MonitorEndpointId != null` (không áp dụng cho `Type = Test`), nếu có bản ghi cũ hơn cùng cặp `(AlertChannelId, MonitorEndpointId)` đang ở trạng thái `Pending` hoặc `Sending` (ví dụ tin `Down` đang chờ retry) thì bản ghi mới hơn (`Up`) sẽ **chờ gửi sau**. Nếu bản ghi cũ đã chuyển sang `Sent` hoặc `Failed` vĩnh viễn thì không chặn bản ghi mới.
- **Chiến lược thử lại:** 1 lần gửi đầu + tối đa 3 lần retry (`15s -> 60s -> 300s`, tổng cộng **4 lần thử**). Nếu gặp HTTP `429 Too Many Requests` (Telegram/Discord), ưu tiên đọc `Retry-After` / `parameters.retry_after` để tính `NextRetryAt`. Quá giới hạn chuyển sang `Failed` và lưu `LastError`.

#### E. SslCertificateCheckService (Tách khỏi HttpClient Pool)
- Chạy định kỳ mỗi **6 giờ** (và chạy ngay một lần khi tạo mới / sửa URL một endpoint `https://`), xử lý tối đa 10 kết nối TLS đồng thời.
- Mở kết nối TCP qua **chính `ConnectCallback` chống SSRF**, sau đó bọc bằng `SslStream` với `SslClientAuthenticationOptions { TargetHost = host }`.
- Đọc chứng chỉ server (`RemoteCertificate`), lưu `SslExpiresAt = cert.NotAfter.ToUniversalTime()`, và xác thực nghiêm ngặt `sslPolicyErrors == SslPolicyErrors.None` (trừ khi endpoint bật `IgnoreTlsErrors`, lúc đó chỉ theo dõi ngày hết hạn).
- **Mốc cảnh báo chống spam:** `30, 14, 7, 1, 0` ngày (0 = đã hết hạn) + cảnh báo `SslInvalid` khi lỗi chain/hostname. Reset `LastSslAlertDays = null` khi chứng chỉ được gia hạn còn `> 30` ngày.

#### F. HourlyRollupService (Idempotent + Chính xác p95) & DataRetentionService
- **Định nghĩa Uptime (F08):**
  - Uptime % hiển thị chính thức tính theo **Check-based**: `(TotalCount - FailedCount) * 100.0 / TotalCount` (bỏ qua khoảng thời gian endpoint bị Pause).
  - Uptime 24 giờ = tổng hợp từ các bản ghi `HourlyStat` hoàn chỉnh + **phần giờ hiện tại** truy vấn trực tiếp từ `CheckResult`.
- **Idempotent + Watermark Catch-up:** Lưu `LastRolledUpHourUtc` trong bảng `SystemState`. Chạy vào phút thứ 2 mỗi giờ; nếu app từng tắt nhiều giờ, service tự động gộp bù toàn bộ các giờ từ `LastRolledUpHourUtc + 1h` tới `CurrentHourUtc - 1h` bằng `INSERT ... ON CONFLICT (monitor_endpoint_id, hour_utc) DO UPDATE`.
- **Tính chính xác `AvgLatency` và `p95` nhiều ngày (7d / 30d):**
  - **Quy tắc đo hiệu năng sạch:** `SumLatencyMs`, `AvgLatencyMs`, `P95LatencyMs` và `LatencyBuckets` **chỉ tính trên các lượt kiểm tra thành công (`is_success = true`)**, tránh việc các lượt timeout (10.000ms) hoặc lỗi DNS (1ms) làm méo số liệu hiệu năng API.
  - Không bao giờ lấy trung bình của các `p95` theo giờ!
  - Lưu `SumLatencyMs` (`bigint`) để tính `AvgLatency` có trọng số chính xác: `SUM(sum_latency_ms) / NULLIF(SUM(total_count - failed_count), 0)`.
  - Lưu mảng **14 bucket histogram độ trễ cố định (`integer[14]`)** trong mỗi `HourlyStat` tính trực tiếp trong PostgreSQL qua hàm `width_bucket(latency_ms, ARRAY[25, 50, 100, 150, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000])` (trả về 14 khoảng từ `<=25ms` đến `>5000ms`). Khi tính p95 cho 7 ngày hoặc 30 ngày, chỉ cần cộng dồn 14 phần tử mảng và nội suy tuyến tính trong bucket chứa phân vị thứ 95 — cực nhanh, tốn < 60 byte/row và sai số rất nhỏ.
- **DataRetentionService (Chuẩn PostgreSQL & Tận dụng Index):**
  - Chạy lúc `03:00` theo múi giờ cấu hình (`TZ`), xóa `CheckResult` quá 7 ngày theo từng lô **10.000 dòng**, nghỉ **200ms** giữa các lô.
  - Câu lệnh SQL chuẩn PostgreSQL (vì PostgreSQL **không có** `DELETE ... LIMIT`, và `ORDER BY checked_at, id` khớp chính xác với index `(checked_at, id)` để chạy Index-Only Scan không cần sort):
    ```sql
    DELETE FROM check_results
    WHERE id IN (
        SELECT id FROM check_results
        WHERE checked_at < @cutoff
        ORDER BY checked_at, id
        LIMIT 10000
    );
    ```
  - **Dọn endpoint đã xóa mềm (`is_deleted = true` quá 24h):** Xóa dữ liệu con theo lô theo đúng thứ tự FK (`notifications` -> `check_results` -> `hourly_stats` -> `incidents` -> `monitor_endpoint_channels` -> `monitor_runtimes`), sau khi sạch bảng con mới xóa hẳn dòng `monitor_endpoints`.
  - Xóa `HourlyStat` quá 90 ngày và `Notification` đã `Sent`/`Failed` quá 30 ngày.

#### G. Giao diện Realtime (Admin) & Trang Công khai (`/status`)
- **Admin (`/admin/*`):** Blazor Web App (**Interactive Server**). Đăng ký nhận sự kiện từ `DashboardBroadcaster` (singleton); mỗi circuit dùng `PeriodicTimer(TimeSpan.FromSeconds(1.5))` để gộp cập nhật và gọi `InvokeAsync(StateHasChanged)` tối đa 1 lần mỗi 1,5 giây. Component bắt buộc implement **`IDisposable`** để hủy đăng ký event bus khi ngắt kết nối (chống memory leak).
- **Thư viện biểu đồ:** Dùng **uPlot** (~40 KB gzip, vẽ canvas cực nhanh, không nặng DOM) hoặc **Chart.js** tích hợp qua JS Interop; tự động downsample nếu số điểm > 300.
- **Trang trạng thái công khai (`/status`):** **Static SSR** (không `@rendermode InteractiveServer`) + **`OutputCache` 30 giây** + Rate Limiting (60 req/phút/IP). Tự động làm mới bằng `<meta http-equiv="refresh" content="60">` hoặc `fetch('/api/public/status')` có cache. Đảm bảo hàng nghìn người truy cập đồng thời vẫn không làm tăng RAM server.

---

## 5. Mô hình Dữ liệu (Database Schema v2.0)

Mọi cột thời gian đều dùng kiểu **`timestamptz` (UTC)**. Quy ước đặt tên PostgreSQL `snake_case` qua `EFCore.NamingConventions` (hoặc cấu hình tường minh trong `IEntityTypeConfiguration`).

| Bảng | Các cột chính | Khóa chính, Concurrency & Chỉ mục (Index) |
|---|---|---|
| `users` | `id (uuid)`, `email`, `password_hash`, `must_change_password`, `failed_login_count`, `lockout_end_at`, `created_at`, `updated_at` | PK `id`; Unique Index `(email)`. |
| `monitor_endpoints` | `id (uuid)`, `name`, `url`, `type`, `method`, `encrypted_headers`, `request_body`, `follow_redirects`, `ignore_tls_errors`, `interval_seconds`, `retry_interval_seconds`, `timeout_seconds`, `expected_status_codes`, `latency_threshold_ms`, `failure_threshold (3)`, `success_threshold (2)`, `degraded_threshold (3)`, `is_paused`, `is_public`, `is_deleted`, `deleted_at`, `created_at`, `updated_at` | PK `id`; Concurrency token `xmin`; Index `(is_deleted, is_paused)`; Index `(is_public) WHERE is_public = true AND is_deleted = false`. |
| `monitor_runtimes` | `monitor_endpoint_id (uuid)`, `state (Unknown\|Up\|Degraded\|Down\|Paused)`, `consecutive_failures`, `consecutive_successes`, `consecutive_slow_checks`, `last_checked_at`, `last_latency_ms`, `last_status_code`, `last_error_type`, `ssl_expires_at`, `ssl_is_valid`, `last_ssl_alert_days`, `updated_at` | PK & FK `monitor_endpoint_id -> monitor_endpoints(id)` (tách riêng khỏi bảng cấu hình để tránh bloat & lost update). |
| `check_results` | `id (bigint generated always as identity)`, `monitor_endpoint_id (uuid)`, `checked_at (timestamptz)`, `is_success`, `status_code`, `latency_ms`, `error_type`, `error_message (varchar 500)` | PK `id` (tránh phân mảnh index của random UUID); Index `(monitor_endpoint_id, checked_at DESC)`; Index `(checked_at, id)` phục vụ xóa theo lô. Giữ 7 ngày. |
| `hourly_stats` | `id (bigint identity)`, `monitor_endpoint_id (uuid)`, `hour_utc (timestamptz)`, `total_count`, `failed_count`, `degraded_count`, `sum_latency_ms (bigint)`, `avg_latency_ms`, `p95_latency_ms`, `latency_buckets (integer[14])` | PK `id`; Unique Index `(monitor_endpoint_id, hour_utc)`. Giữ 90 ngày. |
| `incidents` | `id (uuid v7)`, `monitor_endpoint_id (uuid)`, `type (Down\|Degraded)`, `started_at`, `resolved_at`, `error_type`, `cause` | PK `id`; **Partial Unique Index** `(monitor_endpoint_id) WHERE resolved_at IS NULL` (đảm bảo tối đa 1 sự cố đang mở trên mỗi endpoint — không thể vừa `Down` vừa `Degraded`). |
| `alert_channels` | `id (uuid)`, `name`, `type (Telegram\|Discord\|Email)`, `encrypted_config`, `is_enabled`, `created_at`, `updated_at` | PK `id`. |
| `monitor_endpoint_channels` | `monitor_endpoint_id (uuid)`, `alert_channel_id (uuid)` | Composite PK `(monitor_endpoint_id, alert_channel_id)` + FK. |
| `notifications` | `id (bigint identity)`, `monitor_endpoint_id (uuid, nullable)`, `incident_id (uuid, nullable)`, `alert_channel_id (uuid)`, `type (Down\|Up\|Degraded\|Recovered\|SslExpiring\|SslInvalid\|Test)`, `status (Pending\|Sending\|Sent\|Failed)`, `attempts`, `next_retry_at`, `payload_json (jsonb)`, `last_error`, `created_at`, `updated_at`, `sent_at` | PK `id`; `monitor_endpoint_id` nullable để hỗ trợ `Test` alert từ màn hình cấu hình kênh; Index `(status, next_retry_at)`; Index `(alert_channel_id, monitor_endpoint_id, created_at)` để đảm bảo thứ tự gửi. |
| `system_states` | `key (varchar 64)`, `value (text)`, `updated_at` | PK `key` (lưu `last_rollup_hour_utc` và metadata hệ thống). |

---

## 6. Cấu hình Vận hành Thực tế trên VPS 1 vCPU / 1 GB RAM

### 6.1. Chuẩn bị Swap trên VPS (Bắt buộc)
Ngân sách RAM: App (~220–280 MB) + PostgreSQL (~250–320 MB) + Caddy (~25–30 MB) + OS/Docker (~180 MB) ≈ 750–850 MB. Tạo sẵn 2 GB Swap giúp VPS không bao giờ bị OOM-kill đột ngột:
```bash
sudo fallocate -l 2G /swapfile
sudo chmod 600 /swapfile
sudo mkswap /swapfile
sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
sudo sysctl vm.swappiness=10
```

### 6.2. Biến môi trường chuẩn (`.env.example`)
Không lặp lại mật khẩu PostgreSQL ở nhiều dòng để tránh lệch khi thay đổi:
```env
# Domain public (Caddy tự cấp HTTPS Let's Encrypt; để ":80" nếu chạy local/IP)
PINGBOARD_DOMAIN=status.example.com

# Tài khoản quản trị khởi tạo lần đầu (XÓA PASSWORD SAU KHI ĐỔI MẬT KHẨU LẦN ĐẦU)
PINGBOARD_ADMIN_EMAIL=admin@example.com
PINGBOARD_ADMIN_PASSWORD=ChangeMeStrongPassword123!

# PostgreSQL (ConnectionString được ghép tự động trong docker-compose.yml)
POSTGRES_DB=pingboard
POSTGRES_USER=pingboard
POSTGRES_PASSWORD=StrongDbPassword123!

# Khóa mã hóa AES-256-GCM (BẮT BUỘC sinh bằng: openssl rand -base64 32 và SAO LƯU)
PINGBOARD_ENCRYPTION_KEY=REPLACE_WITH_32_BYTE_BASE64_KEY

# Hiệu năng, Bảo mật & Canary
PINGBOARD_ALLOW_PRIVATE_NETWORK=false
PINGBOARD_CANARY_ENABLED=true
PINGBOARD_CANARY_TARGETS=1.1.1.1:443,8.8.8.8:53
PINGBOARD_WORKER_COUNT=100
PINGBOARD_AUTO_MIGRATE=true
TZ=Asia/Ho_Chi_Minh
```

### 6.3. Tinh chỉnh .NET GC, `Dockerfile`, `Caddyfile` & `docker-compose.yml` chuẩn
- **Trong `src/PingBoard.Web/PingBoard.Web.csproj` (chắc chắn hơn biến môi trường Linux phân biệt hoa/thường):**
  ```xml
  <PropertyGroup>
    <ServerGarbageCollector>false</ServerGarbageCollector>
    <ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>
  </PropertyGroup>
  ```
- **Không đặt `DOTNET_GCHeapHardLimit` thủ công** khi container đã có `mem_limit`; .NET tự giới hạn heap hợp lý theo cgroup container, cộng thêm `DOTNET_GCConserveMemory=5` để trả RAM rỗi sớm.
- **Lưu ý quan trọng cho `Dockerfile` trên `mcr.microsoft.com/dotnet/aspnet:10.0-alpine`:**
  - Base image Alpine mặc định bật `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true` và **không có sẵn `tzdata`** -> bắt buộc cài cả `icu-libs` **và `tzdata`**, đồng thời đặt `ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false` để `TZ=Asia/Ho_Chi_Minh` và định dạng tiếng Việt hoạt động.
  - Bắt buộc tạo sẵn `/app/keys` và `chown` cho `$APP_UID` trước khi chuyển sang `USER $APP_UID` để volume Data Protection có quyền ghi.
  ```dockerfile
  FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
  RUN apk add --no-cache icu-libs tzdata \
      && mkdir -p /app/keys \
      && chown -R $APP_UID:$APP_UID /app/keys
  ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
  WORKDIR /app
  COPY --from=publish /app/publish .
  USER $APP_UID
  EXPOSE 8080
  ENTRYPOINT ["dotnet", "PingBoard.Web.dll"]
  ```
- **File `Caddyfile` mẫu (tự động cấp HTTPS + hỗ trợ WebSocket Blazor + header bảo mật cơ bản):**
  ```caddyfile
  {$PINGBOARD_DOMAIN::80} {
      encode zstd gzip
      header {
          X-Content-Type-Options nosniff
          X-Frame-Options DENY
          Referrer-Policy strict-origin-when-cross-origin
          -Server
      }
      reverse_proxy app:8080
  }
  ```

```yaml
services:
  caddy:
    image: caddy:2-alpine
    container_name: pingboard-caddy
    restart: unless-stopped
    mem_limit: 48m
    ports:
      - "80:80"
      - "443:443"
    environment:
      - PINGBOARD_DOMAIN=${PINGBOARD_DOMAIN:-:80}
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy_data:/data
      - caddy_config:/config
    depends_on:
      - app
    logging:
      driver: json-file
      options: { max-size: "10m", max-file: "3" }

  app:
    build: .
    container_name: pingboard-app
    restart: unless-stopped
    mem_limit: 384m
    expose:
      - "8080"
    environment:
      - ASPNETCORE_URLS=http://+:8080
      - DOTNET_GCConserveMemory=5
      - ConnectionStrings__Default=Host=db;Port=5432;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD};Maximum Pool Size=20;Timeout=15
      - PINGBOARD_ADMIN_EMAIL=${PINGBOARD_ADMIN_EMAIL}
      - PINGBOARD_ADMIN_PASSWORD=${PINGBOARD_ADMIN_PASSWORD:-}
      - PINGBOARD_ENCRYPTION_KEY=${PINGBOARD_ENCRYPTION_KEY}
      - PINGBOARD_ALLOW_PRIVATE_NETWORK=${PINGBOARD_ALLOW_PRIVATE_NETWORK:-false}
      - PINGBOARD_CANARY_ENABLED=${PINGBOARD_CANARY_ENABLED:-true}
      - PINGBOARD_CANARY_TARGETS=${PINGBOARD_CANARY_TARGETS:-1.1.1.1:443,8.8.8.8:53}
      - PINGBOARD_WORKER_COUNT=${PINGBOARD_WORKER_COUNT:-100}
      - PINGBOARD_AUTO_MIGRATE=${PINGBOARD_AUTO_MIGRATE:-true}
      - TZ=${TZ:-Asia/Ho_Chi_Minh}
    volumes:
      - app_keys:/app/keys
    depends_on:
      db:
        condition: service_healthy
    healthcheck:
      test: ["CMD-SHELL", "wget -qO- http://127.0.0.1:8080/health/ready || exit 1"]
      interval: 15s
      timeout: 5s
      retries: 3
      start_period: 20s
    logging:
      driver: json-file
      options: { max-size: "10m", max-file: "3" }

  db:
    image: postgres:17-alpine
    container_name: pingboard-db
    restart: unless-stopped
    mem_limit: 350m
    # KHÔNG publish ports 5432 ra ngoài
    environment:
      - POSTGRES_DB=${POSTGRES_DB}
      - POSTGRES_USER=${POSTGRES_USER}
      - POSTGRES_PASSWORD=${POSTGRES_PASSWORD}
      - TZ=${TZ:-Asia/Ho_Chi_Minh}
    command:
      - postgres
      - -c
      - shared_buffers=128MB
      - -c
      - work_mem=4MB
      - -c
      - maintenance_work_mem=32MB
      - -c
      - effective_cache_size=256MB
      - -c
      - max_parallel_workers_per_gather=0
      - -c
      - max_connections=30
    volumes:
      - pg_data:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U ${POSTGRES_USER} -d ${POSTGRES_DB}"]
      interval: 10s
      timeout: 5s
      retries: 5
    logging:
      driver: json-file
      options: { max-size: "10m", max-file: "3" }

volumes:
  pg_data:
  app_keys:
  caddy_data:
  caddy_config:
```

### 6.4. Health Checks, Self-Healing & Observability
- **Tách 2 endpoint:**
  - `/health/live`: chỉ kiểm tra Scheduler Heartbeat (`LastTickUtc`). **Không** kiểm tra DB để tránh restart loop khi DB đang bảo trì.
  - `/health/ready`: kiểm tra cả PostgreSQL và Scheduler Heartbeat (dùng cho dịch vụ giám sát ngược bên ngoài như Healthchecks.io).
- **Tự phục hồi thật sự (sửa lỗi hiểu nhầm về Docker Healthcheck):** Docker Compose **không** tự restart container chỉ vì trạng thái `unhealthy`. Do đó, một `SchedulerWatchdogService` nhẹ kiểm tra mỗi 15 giây: nếu Scheduler Heartbeat đứng im quá **60 giây**, ứng dụng ghi log `Critical`, đặt `Environment.ExitCode = 1`, gọi `IHostApplicationLifetime.StopApplication()` để flush lô ghi DB/Outbox còn dở, và có fallback `Environment.Exit(1)` sau 10 giây nếu tiến trình treo cứng — khi đó `restart: unless-stopped` của Docker sẽ tự khởi động lại container.
- **Metrics nội bộ (`/metrics` — chỉ truy cập nội bộ hoặc sau Auth Admin):** Xuất các chỉ số cốt lõi qua `System.Diagnostics.Metrics` (tương thích OpenTelemetry/Prometheus): `pingboard_scheduler_lag_ms`, `pingboard_inflight_checks`, `pingboard_job_channel_depth`, `pingboard_result_channel_depth`, `pingboard_outbox_pending`, `pingboard_local_outage_active`.

### 6.5. Sao lưu (Backup) & Phục hồi (Restore)
- **Cron sao lưu DB hàng ngày lúc 02:00** (đã escape `\%F` để không lỗi trong crontab, tự dọn bản cũ quá 14 ngày):
  ```cron
  0 2 * * * docker exec pingboard-db pg_dump -U pingboard -Fc pingboard > /backup/pingboard_$(date +\%F).dump && find /backup -name 'pingboard_*.dump' -mtime +14 -delete
  ```
- **BẮT BUỘC sao lưu khóa mã hóa:** Sao lưu an toàn `.env` (chứa `PINGBOARD_ENCRYPTION_KEY`) và bản nén volume `app_keys` ra ngoài VPS (ví dụ Password Manager / S3 riêng). **Mất `PINGBOARD_ENCRYPTION_KEY` = mất toàn bộ token cảnh báo và API headers đã lưu.**
- **Quy trình Restore (kiểm thử tối thiểu 1 lần ở Tuần 8):**
  ```bash
  docker compose stop app
  docker exec -i pingboard-db pg_restore -U pingboard -d pingboard --clean --if-exists < /backup/pingboard_YYYY-MM-DD.dump
  docker compose start app
  ```

---

## 7. Bộ Công cụ, Extensions, Skills & Tối ưu Môi trường Triển khai

Để triển khai PingBoard nhanh, ít lỗi và đúng chuẩn từ ngày đầu tiên, cần cấu hình môi trường theo 4 tầng sau:

### 7.1. Kiểm tra & Chuẩn bị Runtime máy cá nhân (Quan trọng!)
- Hiện tại máy đã có **Docker 29.8.2** nhưng mới có **.NET SDK 9.0.312** (chưa có .NET 10 SDK).
- **Hành động trước Tuần 1:** Cài đặt **.NET 10 SDK** từ trang chủ Microsoft và tạo file `global.json` tại root repo để khóa phiên bản SDK thống nhất với CI và Dockerfile (nếu chưa muốn cài .NET 10 ngay trên máy host, có thể chọn `.NET 9` nhất quán cho toàn bộ Dockerfile/CI, hoặc dùng DevContainer `.NET 10`).

### 7.2. Antigravity Plugins & Skills khuyến nghị
- **Đã cài sẵn — Postman Plugin (`api-engineer`, `api-mocking`, `api-simulation`, `performance-testing`):**
  - Rất hữu ích khi phát triển PingBoard: dùng để giả lập (mock/simulate) các endpoint trả về mã lỗi `500`, `429`, chậm `3000ms` hoặc timeout để test F03, F04, F12 và Outbox retry mà không cần dựng tay nhiều server.
- **Nên cài thêm từ Agent Marketplace (cài 1 click qua card):**
  1. **Context7 (`antigravity-plugins-partners/plugin/context7`):** Tra cứu tài liệu chính xác theo phiên bản cho .NET 10, EF Core 10, Npgsql, Blazor và Testcontainers — tránh lỗi API cũ/deprecated.
  2. **GitHub (`antigravity-plugins-official/plugin/github`):** Quản lý PR, theo dõi GitHub Actions CI/GHCR và review code tự động.
  3. **Chrome DevTools (`antigravity-plugins-official/plugin/chrome-devtools-plugin`):** Kiểm tra trực tiếp WebSocket SignalR của Blazor Admin, xác minh Public Status `/status` không mở WebSocket và đo memory/DOM leak trên trình duyệt.
- **Custom Workspace Rules & Skills nên tạo ngay trong repo (`.agent/rules/` & `.agent/skills/`):**
  - Rule `architecture-guard.md`: Bắt buộc tuân thủ ranh giới Clean Architecture (`Domain` không tham chiếu NuGet ngoài; mọi thời gian dùng `TimeProvider` & UTC; không log secret; tên entity `MonitorEndpoint`).
  - Rule `security-ssrf.md`: Mọi kết nối ra ngoài (HTTP check & SSL check) bắt buộc đi qua `SsrfSafeConnectCallback`.
  - Skill `add-checker.md`: Quy trình chuẩn thêm loại kiểm tra mới (TCP/Ping/Keyword) kèm Unit Test và Integration Test.

### 7.3. Extensions IDE & Static Analysis (.NET Build Quality)
- **VS Code / Cursor / IDE Extensions:**
  - `ms-dotnettools.csdevkit` (C# Dev Kit — IntelliSense, Solution Explorer, Test Explorer)
  - `josefpihrt-vscode.roslynator` (Roslynator — refactor & phát hiện bug async/LINQ)
  - `ms-azuretools.vscode-docker` (quản lý container, xem log & `docker stats`)
  - `cweijan.vscode-postgresql-client2` hoặc `mtxr.sqltools` (xem schema, chạy `EXPLAIN ANALYZE` trên PostgreSQL)
  - `editorconfig.editorconfig` (đồng bộ format code)
- **File `Directory.Build.props` tại thư mục gốc (ép chất lượng code tự động khi build):**
  ```xml
  <Project>
    <PropertyGroup>
      <Nullable>enable</Nullable>
      <ImplicitUsings>enable</ImplicitUsings>
      <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
      <AnalysisLevel>latest-recommended</AnalysisLevel>
      <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    </PropertyGroup>
    <ItemGroup>
      <PackageReference Include="Meziantou.Analyzer" Version="2.*" PrivateAssets="all" />
    </ItemGroup>
  </Project>
  ```
- **Lưu ý `.editorconfig` cho EF Core Migrations:** Bắt buộc thêm đoạn sau vào `.editorconfig` để `TreatWarningsAsErrors` + `Meziantou.Analyzer` không báo lỗi trên code Migration sinh tự động:
  ```ini
  [**/Migrations/*.cs]
  generated_code = true
  ```

---

## 8. Lộ trình Triển khai 8 Tuần (Đã tái cân bằng có Buffer) & Quản trị Rủi ro

Thời điểm khởi chạy dự kiến: **Thứ Hai, 04/01/2027**.

| Tuần | Công việc trọng tâm | Tiêu chí hoàn thành (Milestone) |
|---|---|---|
| **Tuần 1** | Khung Solution (.NET 10), `Directory.Build.props`, PostgreSQL 17, EF Core Schema v2.0, Caddy + Docker Compose, GitHub Actions CI | Clone về chạy được 1 lệnh `docker compose up -d`; CI build & test xanh không warning. |
| **Tuần 2** | F01 (Auth, Lockout, đổi mật khẩu lần đầu, Data Protection volume) + F02 (CRUD `MonitorEndpoint`, Soft-delete, mã hóa headers AES-GCM) | F01, F02 đạt nghiệm thu; test khóa tài khoản & restart không mất phiên đăng nhập. |
| **Tuần 3** | Scheduler (`PriorityQueue` + Jitter + `TimeProvider` + Fast-Retry), Channels, Worker Pool (100 workers), F03 HTTP checker + SSRF Socket Filter + **`tools/MockTargetServer`** | F03 đạt; Unit Test `FakeTimeProvider` & SSRF (IPv4/IPv6/mapped/redirect) xanh; chạy thử 100 endpoint giả lập. |
| **Tuần 4** | `IncidentEvaluator` (single-threaded + Canary Guard), `MonitorRuntime`, Outbox Worker (thứ tự gửi + crash recovery + 429 backoff), F05 Telegram + Test Alert | F04, F05 đạt; Integration Test xác minh không mất cảnh báo & đúng thứ tự sau khi kill container. |
| **Tuần 5** | F06 Dashboard Realtime (Admin Blazor Interactive Server, batch 1.5s, uPlot chart, chống leak) + F07 `SslCertificateCheckService` chuyên biệt | F06, F07 đạt — **Phát hành bản v0.1 (Hoàn tất 100% P0)**. |
| **Tuần 6** | F08 Thống kê Uptime (24h/7d/30d, Weighted Avg, Histogram p95), `HourlyRollupService` (idempotent + watermark), `DataRetentionService` (batch SQL chuẩn), F12 Cảnh báo `Degraded` | F08, F12 đạt; kiểm chứng gộp bù khi downtime và xóa 100k dòng không khóa DB. |
| **Tuần 7** | F09 Discord, F10 Trang công khai `/status` (Static SSR + OutputCache + Rate Limit), `/metrics` + Watchdog tự thoát. **Nửa cuối tuần làm Buffer** xử lý nợ kỹ thuật P0/P1. | F09, F10 đạt; kiểm tra Chrome DevTools xác nhận `/status` không mở WebSocket & không lộ URL nội bộ. |
| **Tuần 8** | Chạy Load Test **500 endpoint / 24h** bằng `MockTargetServer` (bật `ALLOW_PRIVATE_NETWORK=true`) trên giới hạn VPS 1 vCPU / 1 GB RAM + Swap; kiểm thử Backup & Restore; rà soát bảo mật; viết README & Demo. | Đạt đủ 4 tiêu chí Mục 1 — **Phát hành chính thức v1.0 (tag semver GHCR)**. |

### Quản trị Rủi ro
| Rủi ro | Biện pháp giảm thiểu |
|---|---|
| Ôm quá nhiều tính năng, trễ tiến độ | Chốt cứng phạm vi P0 hết Tuần 5; chuyển Email/SMTP sang P2; giữ nửa cuối Tuần 7 làm buffer. |
| Bão cảnh báo giả khi chính VPS mất mạng | Canary Guard (`1.1.1.1:443` & `8.8.8.8:53`) tạm hoãn mở sự cố khi > 50% endpoint cùng lỗi mạng. |
| Container bị OOM-kill trên VPS 1 GB RAM | Tạo Swap 2 GB; tắt Server GC trong `.csproj`; bỏ `GCHeapHardLimit` thủ công; `mem_limit: 384m` cho app; `/status` dùng Static SSR; giới hạn đọc body 64 KB. |
| Bảng `check_results` phình to & phân mảnh | Khóa chính `bigint identity`, index `(checked_at, id)`, cắt `error_message` 500 ký tự, xóa lô 10.000 dòng/lần; lộ trình chuyển Partitioning ở Release 2.0. |
| Mất khóa mã hóa khi di chuyển VPS | Hướng dẫn sao lưu bắt buộc `PINGBOARD_ENCRYPTION_KEY` + tiền tố `v1:` cho ciphertext để dễ xoay khóa. |
| Docker không tự restart khi Scheduler bị treo | Tách `/health/live` vs `/health/ready`; Watchdog tự gọi `Environment.Exit(1)` khi heartbeat treo > 60s để Docker restart. |

---

## 9. Hướng dẫn Khởi tạo Dự án & Quy chuẩn Làm việc

### 9.1. Cấu trúc Thư mục Solution
```text
PingBoard/
├── .github/workflows/ci.yml              # Build, Unit + Integration Test (Testcontainers), Docker build
├── .agent/                               # Workspace rules & skills tối ưu cho Antigravity
├── docs/                                 # PingBoard_Plan_v2.0.md, PingBoard_Upgrade_Roadmap.md
├── Caddyfile                             # Reverse proxy HTTPS tự động + WebSocket + Security headers
├── Directory.Build.props                 # Nullable, TreatWarningsAsErrors, Analyzers
├── global.json                           # Khóa phiên bản .NET SDK
├── docker-compose.yml                    # Caddy (48m) + App (384m) + PostgreSQL (350m) + Log rotation
├── Dockerfile                            # Multi-stage (.NET 10 SDK -> aspnet:10.0-alpine + icu-libs)
├── .env.example                          # Mẫu biến môi trường không trùng lặp mật khẩu
├── src/
│   ├── PingBoard.Domain/
│   │   ├── Entities/                     # User, MonitorEndpoint, MonitorRuntime, CheckResult, HourlyStat,
│   │   │                                 # Incident, AlertChannel, Notification, SystemState
│   │   ├── Enums/                        # MonitorState, MonitorType, ErrorType, IncidentType, NotificationType...
│   │   └── Services/                     # IncidentEvaluator, LatencyHistogramCalculator (thuần logic, 0 dependency)
│   ├── PingBoard.Application/
│   │   ├── Interfaces/                   # IMonitorChecker, IAlertSender, ISecretProtector, ICanaryProbe...
│   │   ├── Features/                     # Auth/, Endpoints/, Incidents/, Channels/, Dashboard/, PublicStatus/
│   │   └── Scheduling/                   # SchedulerOptions, CheckJob, CheckOutcome
│   ├── PingBoard.Infrastructure/
│   │   ├── Persistence/                  # PingBoardDbContext, Configurations/, Migrations/
│   │   ├── Monitoring/                   # SchedulerService, WorkerPoolService, SsrfSafeConnectCallback,
│   │   │                                 # HttpMonitorChecker, SslCertificateCheckService, CanaryOutageGuard
│   │   ├── Notifications/                # TelegramSender, DiscordSender, OutboxDispatcherService
│   │   ├── Maintenance/                  # HourlyRollupService, DataRetentionService, SchedulerWatchdogService
│   │   └── Security/                     # AesGcmSecretProtector, PasswordHasherService
│   └── PingBoard.Web/
│       ├── Components/                   # Layout/, Pages/Admin/ (InteractiveServer), Pages/PublicStatus.razor (Static SSR)
│       ├── Endpoints/                    # /health/live, /health/ready, /metrics, Auth endpoints, /api/public/status
│       └── Program.cs                    # DI, Serilog, ForwardedHeaders, RateLimiter, OutputCache, public partial class Program
├── tools/
│   └── PingBoard.MockTargetServer/       # Giả lập 500 endpoint (latency/error/timeout ngẫu nhiên) để Load Test
└── tests/
    ├── PingBoard.UnitTests/              # IncidentEvaluator, Jitter, FakeTimeProvider, Histogram p95, SSRF IP filter
    └── PingBoard.IntegrationTests/       # Testcontainers PostgreSQL + WebApplicationFactory<Program>
```

### 9.2. Bộ lệnh CLI Khởi tạo Ngày đầu tiên (Tương thích Windows PowerShell 5.1)
> **Lưu ý:** Trên Windows PowerShell 5.1 không hỗ trợ toán tử `&&`; mỗi lệnh được viết trên một dòng riêng (chạy được trên cả PowerShell lẫn Bash). Trên .NET 10, `dotnet new sln` mặc định tạo file `.slnx` mới gọn nhẹ hơn.

```powershell
dotnet new sln -n PingBoard
dotnet new gitignore

# Tạo các project theo Clean Architecture
dotnet new classlib -n PingBoard.Domain -o src/PingBoard.Domain
dotnet new classlib -n PingBoard.Application -o src/PingBoard.Application
dotnet new classlib -n PingBoard.Infrastructure -o src/PingBoard.Infrastructure
dotnet new blazor -n PingBoard.Web -o src/PingBoard.Web --interactivity Server
dotnet new web -n PingBoard.MockTargetServer -o tools/PingBoard.MockTargetServer
dotnet new xunit -n PingBoard.UnitTests -o tests/PingBoard.UnitTests
dotnet new xunit -n PingBoard.IntegrationTests -o tests/PingBoard.IntegrationTests

# Thêm project vào Solution
dotnet sln add src/PingBoard.Domain src/PingBoard.Application src/PingBoard.Infrastructure src/PingBoard.Web tools/PingBoard.MockTargetServer tests/PingBoard.UnitTests tests/PingBoard.IntegrationTests

# Nối tham chiếu phụ thuộc (Dependency Graph)
dotnet add src/PingBoard.Application reference src/PingBoard.Domain
dotnet add src/PingBoard.Infrastructure reference src/PingBoard.Application
dotnet add src/PingBoard.Web reference src/PingBoard.Infrastructure
dotnet add tests/PingBoard.UnitTests reference src/PingBoard.Domain src/PingBoard.Application
dotnet add tests/PingBoard.IntegrationTests reference src/PingBoard.Web
```
> **Lưu ý Blazor Render Mode:** Lệnh `dotnet new blazor --interactivity Server` mặc định dùng chế độ **per-page/component** (KHÔNG thêm `--all-interactive`). Giữ `<Routes />` trong `App.razor` không gắn rendermode toàn cục để các trang `/admin/*` khai báo `@rendermode InteractiveServer`, còn `/status` là **Static SSR thuần túy** (không mở WebSocket).
>
> *(Bổ sung dòng `public partial class Program;` ở cuối `src/PingBoard.Web/Program.cs` để `WebApplicationFactory<Program>` trong `IntegrationTests` hoạt động.)*

### 9.3. Các gói NuGet cốt lõi (Đúng project & Giấy phép mở)
- **`PingBoard.Infrastructure`:**
  - `Npgsql.EntityFrameworkCore.PostgreSQL`
  - `EFCore.NamingConventions`
  - `AspNetCore.HealthChecks.NpgSql`
- **`PingBoard.Web` (Startup project — đặt đúng vị trí thiết kế/logging):**
  - `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets="all"`)
  - `Serilog.AspNetCore`
  - `OpenTelemetry.Exporter.Prometheus.AspNetCore` *(hoặc endpoint metrics nhẹ)*
- **`PingBoard.UnitTests`:**
  - **`AwesomeAssertions`** (hoặc **`Shouldly`**) — *thay thế FluentAssertions vì FluentAssertions v8 đã chuyển sang giấy phép thương mại Xceed*.
  - `NSubstitute`
  - `Microsoft.Extensions.TimeProvider.Testing`
- **`PingBoard.IntegrationTests`:**
  - `Testcontainers.PostgreSql`
  - `Microsoft.AspNetCore.Mvc.Testing`
  - `AwesomeAssertions`

### 9.4. Quy chuẩn Git & Definition of Done (DoD)
- **Branching:** `main` luôn xanh; mỗi tính năng tạo nhánh ngắn `feat/f01-auth`, `feat/f03-ssrf-checker`, `fix/outbox-ordering`.
- **Commits:** Conventional Commits (`feat:`, `fix:`, `chore:`, `test:`, `docs:`, `perf:`).
- **Image Tagging:** Phát hành GHCR theo SemVer (`ghcr.io/<user>/pingboard:1.0.0`, `1.0`, `1`), không dùng `:latest` trong production compose.
- **DoD cuối mỗi tuần:** Biên dịch 0 warning (`TreatWarningsAsErrors=true`) -> Unit & Integration Test xanh trên GitHub Actions -> Chạy thử thành công bằng `docker compose up --build -d` -> Cập nhật tiến độ trong `README.md`.

### 9.5. Checklist Hành động Ngay (Day 0)
- [ ] Cài **.NET 10 SDK** trên máy phát triển (hiện đang là .NET 9.0.312) và tạo `global.json`.
- [ ] Cài các plugin hỗ trợ (Context7, GitHub, Chrome DevTools) & bật IDE extensions (C# Dev Kit, Roslynator).
- [ ] Tạo file `Directory.Build.props`, `.editorconfig`, `.agent/rules/` và chạy bộ lệnh CLI mục 9.2.
- [ ] Viết `Dockerfile` (Alpine + `icu-libs`), `Caddyfile`, `docker-compose.yml` và `.env.example`.
- [ ] Tạo workflow `.github/workflows/ci.yml` chạy build + Unit/Integration Test trên mọi PR.
