# PingBoard — Architecture & Code Quality Rules

Mọi mã nguồn trong dự án PingBoard **bắt buộc** tuân thủ các quy tắc bất di bất dịch trích từ `docs/PingBoard_Plan_v2.0.md`:

1. **Ranh giới Clean Architecture:**
   - `PingBoard.Domain`: Thuần C#, **0 phụ thuộc** vào NuGet bên ngoài, EF Core, ASP.NET Core hay I/O.
   - `PingBoard.Application`: Chỉ tham chiếu `PingBoard.Domain`; định nghĩa Interfaces (`IMonitorChecker`, `IAlertSender`, `ISecretProtector`, `ICanaryProbe`), DTOs, và Features.
   - `PingBoard.Infrastructure`: Tham chiếu `PingBoard.Application`; triển khai EF Core, BackgroundServices, HTTP/SSL Checkers, Outbox, Security.
   - `PingBoard.Web`: Tham chiếu `PingBoard.Infrastructure`; cấu hình DI, Endpoints, Blazor UI.

2. **Quy ước Đặt tên & Dữ liệu:**
   - **Tuyệt đối không** đặt tên entity là `Monitor` (trùng `System.Threading.Monitor`). Luôn dùng **`MonitorEndpoint`**.
   - Tách cấu hình (`MonitorEndpoint`, concurrency token `xmin`, soft-delete `IsDeleted`) khỏi trạng thái runtime (`MonitorRuntime`) để tránh table bloat và lost update.
   - `CheckResult.Id`, `HourlyStat.Id`, `Notification.Id` dùng `bigint identity` (`long`); `Incident.Id` dùng UUIDv7 (`Guid.CreateVersion7()`).
   - `Notification.MonitorEndpointId` và `Notification.IncidentId` đều **nullable** (hỗ trợ cảnh báo SSL và Test Alert).
   - Mọi cột thời gian lưu **UTC (`timestamptz`)**; mọi logic thời gian (Scheduler, Jitter, Retry, Rollup, Retention) bắt buộc inject **`TimeProvider`** (không gọi trực tiếp `DateTime.Now`/`DateTimeOffset.UtcNow`).

3. **Kiểm thử & Chất lượng Build:**
   - Biên dịch **0 warning** (`TreatWarningsAsErrors=true`, `Nullable=enable`).
   - Sử dụng **`AwesomeAssertions`** (hoặc `Shouldly`) + `NSubstitute` + `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`). **Không dùng FluentAssertions v8+** (giấy phép thương mại).
   - Integration Tests dùng **`new PostgreSqlBuilder("postgres:17-alpine")`** (không dùng constructor không tham số đã obsolete) + `WebApplicationFactory<Program>`.
   - `SumLatencyMs`, `AvgLatencyMs`, `P95LatencyMs`, `LatencyBuckets` chỉ tính trên lượt kiểm tra thành công (`IsSuccess == true`). Không bao giờ lấy trung bình các giá trị `p95`.
