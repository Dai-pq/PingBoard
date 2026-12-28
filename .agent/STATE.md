# PingBoard — Live State

- **Latest Code Commit:** `393e3ee` (`main`) — Build Release 0 warning, Tests **41/41 pass** (32 Unit + 9 Integration PostgreSQL 17).
- **SDK:** `.NET 10.0.405` (`C:\Users\Dai\.dotnet\dotnet.exe`)

## [Đã xong]
- **Day 0 + Tuần 1** (`9f8764b`): Solution Clean Architecture (.NET 10), EF Core Schema v2.0 + `InitialSchema`, `/health/live`, `/health/ready`, `/status` Static SSR, Dockerfile Alpine + Caddy + docker-compose (132 MiB tổng RAM), CI xanh 100%.
- **Agent Infra** (`bf5cca4`): `.agent/RULES.md`, `TOKEN_POLICY.md`, `STATE.md`, `HANDOFF.md`, `.agentignore`.
- **Tuần 2.1 — Security Core** (`3644cf8`): `AesGcmSecretProtector` (`v1:`), `PasswordHasherService` (PBKDF2-SHA512 210k), Serilog `SensitiveDataDestructuringPolicy` + Unit Tests.
- **Tuần 2.2 — F01 Auth** (`303538d`): `AuthService` (seed admin, lockout 5/15m, `MustChangePassword`), Cookie Auth (`HttpOnly`, `SameSite=Strict`, `SameAsRequest`), Rate Limit login 10 req/m/IP, `/api/auth/*`, `/admin/login`, `/admin/change-password` + Integration Tests.
- **Tuần 2.3 — F02 MonitorEndpoint CRUD** (`393e3ee`): `ExpectedStatusCodeParser`, `MonitorEndpointValidator`, `MonitorEndpointService` (`.AsNoTracking()`, mã hóa headers AES-GCM, `xmin` concurrency `409`, pause đóng incident, soft-delete), `/api/endpoints/*`, `/admin/monitors` + Unit/Integration Tests.

## [Đang làm]
- Đã hoàn tất 100% Tuần 2 và hạ cánh an toàn theo Token Budget Guard (Mức VÀNG).

## [Tiếp theo]
- **Tuần 3.1 (Atomic Task kế tiếp):** F03 SSRF Socket Filter (`SsrfIpValidator`, `SsrfSafeConnectCallback` hỗ trợ dual-stack IPv4-first + luôn chặn `169.254.169.254` & `fd00:ec2::254`) + 2 Named HttpClient (`MonitorStrict` / `MonitorInsecureTls`) + `HttpMonitorChecker` (manual redirect max 5, `ResponseHeadersRead` + 64KB cap, `ErrorType`) + Unit Tests.
- **Tuần 3.2:** `SchedulerService` (`PriorityQueue` + `TimeProvider` + Jitter + Fast-Retry + wake-up signal thay `BootstrapHeartbeatService`) + `WorkerPoolService` (`BoundedChannel(1000)` + `InFlightGuard` + 100 workers + `BoundedChannel(2000)` + lag metric) + Unit Tests (`FakeTimeProvider`) + Integration Test với `MockTargetServer`.
- **Tuần 4:** `IncidentEvaluator` (single-threaded + Canary Guard) + `MonitorRuntime` + Batch Writer + Outbox Dispatcher + F05 Telegram.
- **Tuần 5:** F06 Dashboard Realtime (`/admin/dashboard` debounce 1.5s + `IDisposable` + uPlot) + F07 `SslCertificateCheckService` (Release v0.1).
- **Tuần 6–8:** F08 Rollup/Retention (SQL `ORDER BY checked_at, id LIMIT 10000`, `width_bucket` p95), F12 `Degraded`, F09 Discord, F10 `/status` thật, `/metrics` + `SchedulerWatchdogService`, Load Test 500 endpoints.
