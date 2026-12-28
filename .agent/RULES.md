# PingBoard — Core Rules (from Plan v2.0)

## Architecture
- Clean Architecture: `Domain` (0 external NuGet) -> `Application` -> `Infrastructure` -> `Web`.
- Entity chính tên `MonitorEndpoint` (KHÔNG dùng `Monitor`). Tách cấu hình (`MonitorEndpoint`, `xmin`, soft-delete `IsDeleted`) khỏi `MonitorRuntime`.
- `CheckResult.Id`, `HourlyStat.Id`, `Notification.Id`: `bigint identity` (`long`). `Incident.Id`: `Guid.CreateVersion7()`.
- `Notification.MonitorEndpointId` & `IncidentId` đều **nullable** (hỗ trợ SSL + Test alert).
- Query chỉ đọc bắt buộc dùng `.AsNoTracking()`. Mọi mốc thời gian dùng UTC (`timestamptz`) và inject `TimeProvider`.
- Latency metrics (`SumLatencyMs`, `AvgLatencyMs`, `P95LatencyMs`, `LatencyBuckets`) chỉ tính trên `IsSuccess == true`. Không lấy trung bình `p95`.

## Security
- SSRF tầng Socket (`ConnectCallback`, `UseProxy = false`, `AllowAutoRedirect = false` max 5 hops): phân giải DNS 1 lần, chuẩn hóa `MapToIPv4()`, chặn toàn bộ IPv4/IPv6 private/link-local/CGNAT/NAT64; từ chối nếu bất kỳ IP nào bị cấm; kết nối tuần tự IPv4 trước. Luôn chặn `169.254.169.254` & `fd00:ec2::254` kể cả khi `ALLOW_PRIVATE_NETWORK=true`.
- 2 Named `HttpClient`: `MonitorStrict` (mặc định) & `MonitorInsecureTls` (chỉ khi `IgnoreTlsErrors=true`).
- Mã hóa bí mật (`AlertChannel.EncryptedConfig`, `MonitorEndpoint.EncryptedHeaders`): duy nhất **AES-256-GCM** prefix `v1:<nonce>:<tag>:<cipher>` từ `PINGBOARD_ENCRYPTION_KEY`.
- Cookie Auth: `HttpOnly`, `SameSite=Strict`, `SameAsRequest` (+ `ForwardedHeaders`), lockout 5 lần/15m, rate limit login 10 req/m/IP, bắt buộc đổi mật khẩu lần đầu.
- Serilog `DestructuringPolicy`: cấm log password, token, headers giải mã, webhook, connection string.

## Performance & RAM (< 300 MB App RAM on 1 vCPU / 1 GB VPS)
- Workstation GC trong `.csproj` (`ServerGarbageCollector=false`, `ConcurrentGarbageCollection=false`); KHÔNG đặt `DOTNET_GCHeapHardLimit`.
- HTTP check dùng `HttpCompletionOption.ResponseHeadersRead`, đọc tối đa 64 KB, per-check `CancellationTokenSource` timeout (`< IntervalSeconds`, max 30s).
- Worker mặc định 100; `CheckJobChannel(1000, Wait)`, `CheckResultChannel(2000)`, batch write 100 rows / 2s, single-threaded `IncidentEvaluator` + Canary Guard (`PINGBOARD_CANARY_ENABLED`).
- Blazor: `@rendermode InteractiveServer` chỉ ở `/admin/*` (debounce 1.5s, `IDisposable` hủy event); `/status` bắt buộc **Static SSR + OutputCache(30s) + RateLimit**.
- Retention: batch SQL `ORDER BY checked_at, id LIMIT 10000` (200ms sleep), không dùng `DELETE ... LIMIT`.

## Quality & Git
- Build Release **0 warning** (`TreatWarningsAsErrors=true`); Test 100% pass (`AwesomeAssertions`, `NSubstitute`, `FakeTimeProvider`, `new PostgreSqlBuilder("postgres:17-alpine")`).
- Conventional Commits (`chore:`, `feat:`, `fix:`, `test:`, `docs:`, `perf:`), đẩy lên `origin main` sau mỗi atomic task.
