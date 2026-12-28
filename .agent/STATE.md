# PingBoard — Live State

- **Latest Code Commit:** `c652161` (`main`) — Build Release **0 warning**, Tests **144/144 pass** (127 Unit + 17 Integration PostgreSQL 17).
- **SDK:** `.NET 10.0.405` (`C:\Users\Dai\.dotnet\dotnet.exe`)

## [Đã xong — 100% Lộ trình 8 Tuần (Release v1.0)]
- **Day 0 + Tuần 1** (`9f8764b`): Solution Clean Architecture (.NET 10), EF Core Schema v2.0 + `InitialSchema`, `/health/live`, `/health/ready`, `/status` Static SSR, Dockerfile Alpine + Caddy + docker-compose, CI xanh 100%.
- **Agent Infra** (`bf5cca4`, `e10ee41`): `.agent/RULES.md`, `TOKEN_POLICY.md` (ngưỡng 50+ tool calls), `STATE.md`, `HANDOFF.md`, `.agentignore`.
- **Tuần 2.1 — Security Core** (`3644cf8`): `AesGcmSecretProtector` (`v1:`), `PasswordHasherService` (PBKDF2-SHA512 210k), Serilog `SensitiveDataDestructuringPolicy` + Unit Tests.
- **Tuần 2.2 — F01 Auth** (`303538d`): `AuthService` (seed admin, lockout 5/15m, `MustChangePassword`), Cookie Auth, Rate Limit login 10 req/m/IP, `/api/auth/*`, `/admin/login`, `/admin/change-password` + Integration Tests.
- **Tuần 2.3 — F02 MonitorEndpoint CRUD** (`393e3ee`): `ExpectedStatusCodeParser`, `MonitorEndpointValidator`, `MonitorEndpointService`, `/api/endpoints/*`, `/admin/monitors` + Unit/Integration Tests.
- **Tuần 3.1 — F03 SSRF Socket Filter & HTTP Checker** (`36e72b5`): `SsrfIpValidator`, `SsrfSafeConnectCallback` (DNS 1 lần, `MapToIPv4()`, IPv4-first, luôn chặn `169.254.169.254` & `fd00:ec2::254`), `MonitorStrict`/`MonitorInsecureTls`, `HttpMonitorChecker` (5 redirects, `ResponseHeadersRead`, 64 KB cap) + Unit Tests.
- **Tuần 3.2 — Scheduler & WorkerPool** (`67e3eb4`): `MonitorSchedulerEngine` (`PriorityQueue` + Jitter + Fast-Retry + wake-up), `SchedulerService` (thay `BootstrapHeartbeatService`), `WorkerPoolService` (100 workers + In-Flight Guard + lag metric), `MonitoringChannels`, `MonitoringMetrics` + Unit/Integration Tests.
- **Tuần 4.1 — IncidentEvaluator & BatchWriter** (`bafa272`): `IncidentEvaluator` (`Up`/`Degraded`/`Down`), `TcpCanaryProbe` + `CanaryOutageGuard`, `BatchWriterService` (100 rows / 2s + atomic Outbox) + Unit/Integration Tests.
- **Tuần 4.2 — Outbox Dispatcher & F05 Telegram** (`63d6ec1`): `NotificationDispatcherService` (strict per-endpoint ordering, crash recovery > 2m, 4 attempts `15s/60s/300s`, 429 `Retry-After`), `TelegramAlertSender`, `AlertChannelService`, `/api/channels/*`, `/admin/alerts` + Unit/Integration Tests.
- **Tuần 5 — Release v0.1 (F06 Dashboard & F07 SSL)** (`c0b4586`): `SslCertificateProbe` (qua `SsrfSafeConnectCallback`), `SslCertificateEvaluator` (mốc `30,14,7,1,0` ngày + `SslInvalid`), `SslCertificateCheckService` (6h + on-demand, max 10 concurrent), `DashboardQueryService`, `/api/dashboard/*`, `/admin/dashboard` (Interactive Server + debounce 1.5s + `IAsyncDisposable`) + Unit Tests.
- **Tuần 6 — F08 Rollup & Retention** (`16bc8b1`): `LatencyHistogramCalculator` (14-bucket `width_bucket` p95), `HourlyRollupService` (idempotent + watermark catch-up, latency sạch `is_success=true`), `EndpointStatsService` (24h/7d/30d), `DataRetentionService` (batch 10k `ORDER BY checked_at, id`, 200ms sleep, soft-delete FK purge) + Unit/Integration Tests.
- **Tuần 7 — F09 Discord, F10 Public Status, `/metrics` & Watchdog** (`f67c952`): `DiscordAlertSender`, `PublicStatusService` (chỉ public, không lộ URL nội bộ), `/status` Static SSR + OutputCache 30s + RateLimit 60/m + `/api/public/status`, `/metrics` (Prometheus + Auth), `SchedulerWatchdogService` (tự thoát sau 60s treo) + Unit/Integration Tests.
- **Tuần 8 — Release v1.0 Verification** (`c652161`): `LoadTest500EndpointsIntegrationTests` (500 concurrent endpoints qua 100 workers + PostgreSQL 17, RAM < 300 MB), `scripts/backup.sh`, `scripts/restore.sh`, cập nhật `Home.razor` & `README.md`.

## [Đang làm]
- Không có task dở dang. Toàn bộ lộ trình 8 tuần (Release v1.0) đã hoàn tất 100%, build 0 warning, 144/144 test pass, đã push lên `origin main`.

## [Tiếp theo (Tùy chọn sau v1.0)]
- Gắn git tag `v1.0.0` / đẩy Docker image lên GHCR hoặc chuyển sang **Release 1.1 (P2)** theo `docs/PingBoard_Upgrade_Roadmap.md` (F11: TCP/ICMP/Keyword checker, Email SMTP MailKit, Docker Compose 24h soak test trên VPS thực tế).
