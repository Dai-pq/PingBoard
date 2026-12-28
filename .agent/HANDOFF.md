# PingBoard — Fast Handoff

- **Branch:** `main` (`https://github.com/Dai-pq/PingBoard.git`)
- **Latest Code Commit:** `c652161` (Build Release 0 warning; **127 Unit + 17 Integration = 144/144 tests pass**).
- **Trạng thái:** Đã hoàn tất 100% **Tuần 1 → Tuần 8 (Release v1.0)** theo `docs/PingBoard_Plan_v2.0.md`. Working tree sạch, mọi atomic task đã commit & push lên `origin main`.
- **Các bước tùy chọn kế tiếp:**
  1. Kiểm thử Docker Compose full stack (`docker compose up -d --build`) và chạy drill `./scripts/backup.sh` / `./scripts/restore.sh` trên môi trường Docker thực tế.
  2. Tạo release tag `v1.0.0` (khi user yêu cầu).
  3. Triển khai Release 1.1 (P2): TCP/ICMP/Keyword checkers (`IMonitorChecker`), Email SMTP (`IAlertSender`), hoặc UI nâng cao.
- **Lưu ý vận hành:**
  - `Program.cs` dùng `Log.Logger = ...CreateLogger()`.
  - Các Integration Test class mới bắt buộc gắn `[Collection("Integration")]` để dùng chung 1 container PostgreSQL 17.
  - Khi test liên quan tới `NotificationDispatcherService` trên shared factory, dùng virtual clock tương lai (ví dụ `+30 ngày`) để tránh race với background hosted dispatcher.
- **Lệnh build & test gọn (PowerShell):**
  ```powershell
  $env:DOTNET_ROOT="$env:USERPROFILE\.dotnet"; $env:PATH="$env:USERPROFILE\.dotnet;$env:PATH"
  $b = dotnet build --configuration Release -p:TreatWarningsAsErrors=true --nologo -v q 2>&1; if ($LASTEXITCODE -ne 0) { $b | Select-Object -Last 30; exit 1 }
  $t = dotnet test --configuration Release --no-build --nologo --verbosity minimal 2>&1; if ($LASTEXITCODE -ne 0) { $t | Select-Object -Last 30; exit 1 }; $t | Select-String -Pattern "Passed!|Failed!|Total tests:"
  ```
