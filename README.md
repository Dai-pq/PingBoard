# PingBoard

Hệ thống giám sát **Uptime & Hiệu năng API** tự vận hành (self-hosted), siêu nhẹ (< 300 MB RAM ứng dụng .NET trên VPS 1 vCPU / 1 GB RAM), xây dựng với **.NET 10**, **Blazor**, **PostgreSQL 17**, **Caddy** và **Docker Compose**.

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

- Trang chủ: `http://localhost`
- Trang trạng thái công khai (Static SSR): `http://localhost/status`
- Health checks: `http://localhost/health/live` & `http://localhost/health/ready`

## Tiến độ Triển khai (Lộ trình 8 Tuần)
- [x] **Day 0 + Tuần 1:** Khung Clean Architecture (.NET 10), `.agent/rules/`, `Directory.Build.props`, PostgreSQL 17 + EF Core Schema v2.0 + Migration đầu tiên, Health endpoints (`/health/live`, `/health/ready`), Caddy + Docker Compose, GitHub Actions CI, Unit & Integration Tests (Testcontainers).
- [x] **Tuần 2:** F01 (Đăng nhập quản trị, Lockout 5/15m, Rate Limit, bắt buộc đổi mật khẩu lần đầu, Serilog redaction) & F02 (CRUD `MonitorEndpoint`, mã hóa headers AES-256-GCM, `xmin` concurrency, Admin UI `/admin/monitors`).
- [ ] **Tuần 3:** Scheduler (`PriorityQueue` + Jitter + Fast-Retry), Worker Pool (100 workers), F03 HTTP Checker + chống SSRF tầng Socket.
- [ ] **Tuần 4:** `IncidentEvaluator` + Canary Guard, `MonitorRuntime`, Outbox Worker & F05 Telegram Alert.
- [ ] **Tuần 5:** F06 Dashboard Realtime (Admin Interactive Server) & F07 `SslCertificateCheckService` — Release v0.1 (100% P0).
- [ ] **Tuần 6:** F08 Uptime/Weighted Avg/Histogram p95, `HourlyRollupService`, `DataRetentionService`, F12 Cảnh báo `Degraded`.
- [ ] **Tuần 7:** F09 Discord, F10 Public Status Page hoàn chỉnh, `/metrics` & `SchedulerWatchdogService`.
- [ ] **Tuần 8:** Load Test 500 endpoint / 24h trên 1 vCPU / 1 GB RAM, Backup/Restore drill, Security Audit — Release 1.0.
