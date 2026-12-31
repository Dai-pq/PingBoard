# PingBoard

[![CI](https://github.com/Dai-pq/PingBoard/actions/workflows/ci.yml/badge.svg)](https://github.com/Dai-pq/PingBoard/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=flat-square)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET%2010-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Blazor](https://img.shields.io/badge/Blazor-512BD4?style=flat-square&logo=blazor&logoColor=white)
![PostgreSQL 17](https://img.shields.io/badge/PostgreSQL%2017-4169E1?style=flat-square&logo=postgresql&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-2496ED?style=flat-square&logo=docker&logoColor=white)

> **Overview:** Self-hosted uptime & API performance monitoring system engineered for 1 vCPU / 1 GB RAM VPS deployments (< 300 MB app RAM), with socket-level SSRF protection, AES-256-GCM encrypted headers, SSL certificate tracking, transactional Telegram/Discord alerting, and Prometheus metrics.

Hệ thống giám sát **Uptime & Hiệu năng API** tự vận hành (self-hosted), tối ưu cho VPS **1 vCPU / 1 GB RAM** (< 300 MB App RAM), xây dựng với **.NET 10**, **Blazor**, **PostgreSQL 17**, **Caddy** và **Docker Compose**.

## Tính năng Chính (Release v1.0)
- **F01 — Bảo mật & Đăng nhập Quản trị:** Cookie Auth (`HttpOnly`, `SameSite=Strict`, `SameAsRequest` + `ForwardedHeaders`), PBKDF2-SHA512 (210k iterations), lockout 5 lần / 15 phút, rate limit login 10 req/phút/IP, bắt buộc đổi mật khẩu lần đầu, Serilog redaction chống lộ bí mật.
- **F02 — Quản lý `MonitorEndpoint`:** CRUD đầy đủ, mã hóa Custom Headers bằng **AES-256-GCM** (`v1:`), Optimistic Concurrency (`xmin` → `409 Conflict`), Pause tự đóng sự cố, Soft-delete không block bảng lịch sử.
- **F03 — HTTP/HTTPS Checker & Chống SSRF tầng Socket:** `SsrfSafeConnectCallback` phân giải DNS 1 lần, chuẩn hóa `MapToIPv4()`, chặn toàn bộ dải IPv4/IPv6 private/link-local/CGNAT/NAT64 (luôn chặn `169.254.169.254` & `fd00:ec2::254` kể cả khi `PINGBOARD_ALLOW_PRIVATE_NETWORK=true`), tách 2 named `HttpClient` (`MonitorStrict` & `MonitorInsecureTls`), manual redirect tối đa 5 bước, `ResponseHeadersRead` + giới hạn đọc body 64 KB.
- **F04 & F12 — Phát hiện Sự cố, Fast-Retry, `Degraded` & Canary Outage Guard:** `PriorityQueue` + Jitter + Fast-Retry, 100 async workers + In-Flight Guard, single-threaded `IncidentEvaluator` + `BatchWriterService` (100 rows / 2s), chuyển trạng thái `Up` / `Degraded` / `Down` chuẩn xác, Canary Outage Guard chống bão cảnh báo giả khi mất mạng cục bộ.
- **F05 & F09 — Outbox Cảnh báo Tin cậy (Telegram & Discord):** Đảm bảo thứ tự gửi theo `(AlertChannelId, MonitorEndpointId)`, crash recovery tự khôi phục bản ghi kẹt `Sending > 2 phút`, retry `15s → 60s → 300s` + tôn trọng HTTP `429 Retry-After`, hỗ trợ Test Alert.
- **F06 — Realtime Admin Dashboard (`/admin/dashboard`):** Blazor Interactive Server với debounce 1,5 giây (`PeriodicTimer`), hủy đăng ký event sạch qua `IAsyncDisposable`, biểu đồ độ trễ tự downsample ≤ 300 điểm.
- **F07 — Giám sát Chứng chỉ SSL (`SslCertificateCheckService`):** Tách khỏi HTTP pool, chạy mỗi 6 giờ + ngay khi tạo/đổi URL HTTPS qua `SslStream` + SSRF filter, cảnh báo mốc `30, 14, 7, 1, 0` ngày & `SslInvalid` chống spam.
- **F08 — Thống kê Uptime 24h / 7d / 30d & Retention:** `HourlyRollupService` idempotent có watermark catch-up, tính latency sạch (`is_success = true`), 14-bucket histogram `width_bucket` nội suy `p95` đa ngày chính xác, `DataRetentionService` xóa lô 10.000 dòng (`ORDER BY checked_at, id LIMIT 10000`) & dọn endpoint soft-delete theo đúng thứ tự FK.
- **F10 & Vận hành:** Trang công khai `/status` (**Static SSR + OutputCache 30s + RateLimit 60 req/m/IP**, không lộ URL nội bộ), `/metrics` chuẩn Prometheus (yêu cầu đăng nhập), `/health/live`, `/health/ready`, và `SchedulerWatchdogService` tự thoát sau 60s treo để Docker tự khởi động lại.

## Tài liệu Kiến trúc & Kế hoạch
- [Kế hoạch Thiết kế, Triển khai & Vận hành v2.0](docs/PingBoard_Plan_v2.0.md)
- [Kế hoạch Nâng cấp & Mở rộng Dài hạn (Release 1.0 → 3.0)](docs/PingBoard_Upgrade_Roadmap.md)

## Khởi chạy nhanh (< 5 phút)

```bash
cp .env.example .env
# Sinh khóa mã hóa AES-256-GCM 32 bytes và điền vào PINGBOARD_ENCRYPTION_KEY trong .env:
openssl rand -base64 32
# Khởi chạy trọn gói (Caddy + App + PostgreSQL 17):
docker compose up -d --build
```

- Admin Dashboard: `http://localhost/admin/dashboard`
- Quản lý Endpoints: `http://localhost/admin/monitors`
- Quản lý Kênh Cảnh Báo: `http://localhost/admin/alerts`
- Trang trạng thái công khai (Static SSR): `http://localhost/status` & `/api/public/status`
- Health & Metrics: `/health/live`, `/health/ready`, `/metrics` (Auth)

## Sao lưu & Phục hồi (Backup / Restore)
> **Quan trọng:** Luôn sao lưu riêng `.env` (chứa `PINGBOARD_ENCRYPTION_KEY`) và volume `app_keys`.

```bash
# Sao lưu DB PostgreSQL 17 (có thể gắn crontab 0 2 * * *)
./scripts/backup.sh

# Phục hồi từ bản backup
./scripts/restore.sh /backup/pingboard_YYYY-MM-DD_HHMMSS.dump
```

## Kiểm thử & Build (0 Warning)

```bash
dotnet build --configuration Release -p:TreatWarningsAsErrors=true
dotnet test --configuration Release --no-build
```

## Tiến độ Triển khai (Lộ trình 8 Tuần — Hoàn tất v1.0)
- [x] **Day 0 + Tuần 1:** Khung Clean Architecture (.NET 10), PostgreSQL 17 + EF Core Schema v2.0 + Migration, Health endpoints, Caddy + Docker Compose, CI.
- [x] **Tuần 2:** F01 Auth (Lockout, Rate Limit, MustChangePassword, Serilog redaction) & F02 MonitorEndpoint CRUD (`xmin`, AES-256-GCM headers, Admin UI).
- [x] **Tuần 3:** F03 SSRF Socket Filter & HTTP Checker (`MonitorStrict`/`MonitorInsecureTls`, 5 redirects, 64 KB cap), `SchedulerService` (`PriorityQueue` + Jitter + Fast-Retry) & `WorkerPoolService` (100 workers + In-Flight Guard).
- [x] **Tuần 4:** `IncidentEvaluator` (`Up`/`Degraded`/`Down`) + `CanaryOutageGuard` + `BatchWriterService` + `NotificationDispatcherService` (strict ordering, crash recovery, 429 Retry-After) & F05 Telegram Alert.
- [x] **Tuần 5:** F06 Realtime Admin Dashboard (`/admin/dashboard` debounce 1.5s + `IAsyncDisposable`) & F07 `SslCertificateCheckService` — **Release v0.1 (100% P0)**.
- [x] **Tuần 6:** F08 `HourlyRollupService` (watermark catch-up + `width_bucket` 14-bucket histogram `p95`), `EndpointStatsService` (24h/7d/30d), `DataRetentionService` (batch 10k `ORDER BY checked_at, id`).
- [x] **Tuần 7:** F09 Discord Alert Sender, F10 Public Status Static SSR (`/status` + `/api/public/status` + OutputCache 30s + RateLimit 60/m), `/metrics` Prometheus & `SchedulerWatchdogService`.
- [x] **Tuần 8:** Load Test 500 concurrent endpoints end-to-end (PostgreSQL 17 + 100 workers + RAM budget check), Backup/Restore scripts & tài liệu — **Release v1.0**.
