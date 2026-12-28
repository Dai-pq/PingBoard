# PingBoard — Live State

- **Latest Commit:** `9f8764b8ceee84b6a3e945727ae29cefdf68e246` (`main`)
- **SDK:** `.NET 10.0.405` (`C:\Users\Dai\.dotnet\dotnet.exe`)

## [Đã xong]
- Day 0 + Tuần 1: Solution Clean Architecture (.NET 10), EF Core Schema v2.0 + `InitialSchema` migration, `/health/live`, `/health/ready`, `/status` Static SSR, Dockerfile Alpine (`icu-libs` + `tzdata`), Caddy + docker-compose (132 MiB tổng RAM đo thực tế), CI GitHub Actions, 3 Unit + 5 Integration tests xanh.

## [Đang làm]
- Bước 1: Thiết lập hạ tầng tối ưu token (`.agent/RULES.md`, `TOKEN_POLICY.md`, `STATE.md`, `HANDOFF.md`, `.agentignore`).

## [Tiếp theo]
- Tuần 2.1: Security Core (`AesGcmSecretProtector`, `PasswordHasherService`, Serilog `SensitiveDataDestructuringPolicy`) + Unit Tests.
- Tuần 2.2: F01 Auth (`AdminSeederService`, Cookie Auth, Login Rate Limit + Lockout 5/15m, bắt buộc đổi mật khẩu lần đầu) + Integration Tests.
- Tuần 2.3: F02 `MonitorEndpoint` CRUD (validate, mã hóa headers, `MonitorRuntime`, soft-delete, pause/resume, `xmin` concurrency, Admin UI `/admin/monitors`) + Unit/Integration Tests.
- Tuần 3.1: F03 SSRF Socket Filter + 2 Named HttpClients + `HttpMonitorChecker` + Unit Tests.
- Tuần 3.2: Scheduler (`PriorityQueue` + Jitter + Fast-Retry + `TimeProvider`), Channels, In-Flight Guard, Worker Pool (100 workers) + Unit Tests.
- Tuần 4–8: `IncidentEvaluator` + Canary Guard, Outbox + Telegram, Dashboard Realtime + SSL Checker, Rollup/Retention + F12 Degraded, Discord + Public Status + Watchdog/Metrics, Load Test 500 endpoints.
