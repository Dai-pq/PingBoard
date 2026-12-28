# PingBoard — Fast Handoff

- **Branch:** `main` (`https://github.com/Dai-pq/PingBoard.git`)
- **Latest Commit:** `9f8764b8ceee84b6a3e945727ae29cefdf68e246`
- **Task đang dở:** Không có (đang bắt đầu Tuần 2.1 — Security Core).
- **Files trọng tâm tiếp theo:**
  - `src/PingBoard.Infrastructure/Security/AesGcmSecretProtector.cs`
  - `src/PingBoard.Infrastructure/Security/PasswordHasherService.cs`
  - `src/PingBoard.Infrastructure/Security/SensitiveDataDestructuringPolicy.cs`
  - `tests/PingBoard.UnitTests/Security/`
- **Lệnh build & test chuẩn (PowerShell):**
  ```powershell
  $env:DOTNET_ROOT="$env:USERPROFILE\.dotnet"; $env:PATH="$env:USERPROFILE\.dotnet;$env:PATH"
  dotnet build --configuration Release -p:TreatWarningsAsErrors=true --nologo -v q
  dotnet test --configuration Release --no-build --nologo --verbosity minimal
  ```
