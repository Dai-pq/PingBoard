# PingBoard — Fast Handoff

- **Branch:** `main` (`https://github.com/Dai-pq/PingBoard.git`)
- **Latest Code Commit:** `393e3ee` (Build Release 0 warning; 32 Unit + 9 Integration tests pass).
- **Điểm dừng sạch:** Vừa hoàn tất 100% **Tuần 2** (Security Core + F01 Auth + F02 MonitorEndpoint CRUD & UI). Không có file sửa dở.
- **Task kế tiếp (Tuần 3.1 — F03 SSRF Socket Filter & HTTP Checker):**
  - Tạo `src/PingBoard.Infrastructure/Monitoring/SsrfOptions.cs` (`PINGBOARD_ALLOW_PRIVATE_NETWORK`)
  - Tạo `src/PingBoard.Infrastructure/Monitoring/SsrfIpValidator.cs` (full IPv4/IPv6 CIDR blocklist, `MapToIPv4()`, luôn chặn `169.254.169.254` & `fd00:ec2::254`)
  - Tạo `src/PingBoard.Infrastructure/Monitoring/SsrfSafeConnectCallback.cs` (DNS 1 lần, reject nếu bất kỳ IP nào cấm, thử nối tuần tự IPv4 trước)
  - Tạo `src/PingBoard.Infrastructure/Monitoring/HttpMonitorChecker.cs` (2 named client `MonitorStrict` & `MonitorInsecureTls`, `UseProxy=false`, `AllowAutoRedirect=false` max 5 hops, `ResponseHeadersRead` + cap 64 KB, giải mã `EncryptedHeaders`, dùng `ExpectedStatusCodeParser`, phân loại `ErrorType`)
  - Đăng ký DI trong `src/PingBoard.Infrastructure/InfrastructureServiceCollectionExtensions.cs`
  - Viết Unit Tests trong `tests/PingBoard.UnitTests/Monitoring/SsrfIpValidatorTests.cs` & `HttpMonitorCheckerTests.cs`
- **Lưu ý quan trọng:**
  - `Program.cs` dùng `Log.Logger = ...CreateLogger()` (không dùng `CreateBootstrapLogger()` để tránh lỗi frozen logger trong `WebApplicationFactory`).
  - Các Integration Test class mới bắt buộc gắn `[Collection("Integration")]` để dùng chung 1 container PostgreSQL 17.
- **Lệnh build & test gọn (PowerShell):**
  ```powershell
  $env:DOTNET_ROOT="$env:USERPROFILE\.dotnet"; $env:PATH="$env:USERPROFILE\.dotnet;$env:PATH"
  $b = dotnet build --configuration Release -p:TreatWarningsAsErrors=true --nologo -v q 2>&1; if ($LASTEXITCODE -ne 0) { $b | Select-Object -Last 30; exit 1 }
  $t = dotnet test --configuration Release --no-build --nologo --verbosity minimal 2>&1; if ($LASTEXITCODE -ne 0) { $t | Select-Object -Last 30; exit 1 }; $t | Select-String -Pattern "Passed!|Failed!|Total tests:"
  ```
