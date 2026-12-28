# PINGBOARD — Kế hoạch Nâng cấp & Mở rộng Dài hạn (Release 1.0 → 3.0)

Tài liệu này định nghĩa lộ trình tiến hóa sản phẩm sau khi phát hành **PingBoard Release 1.0** (xây dựng theo tài liệu thiết kế v2.0), giúp hệ thống mở rộng từ quy mô cá nhân (500 endpoint trên 1 VPS 1 GB RAM) lên quy mô nhóm kỹ thuật và sản xuất lớn (5.000+ endpoint, đa vùng địa lý) mà **không phải viết lại lõi kiến trúc**.

---

## Tổng quan Lộ trình Tiến hóa

```mermaid
flowchart LR
    R10["Release 1.0 (Kế hoạch v2.0)\n500 endpoints\n1 VPS (1 vCPU / 1 GB)\nHTTP/SSL/Degraded + Telegram/Discord"] --> R11["Release 1.1 (Tháng 3–4)\nĐa giao thức & Tiện ích\nTCP/Ping/Keyword/Heartbeat\nEmail SMTP + Maintenance"]
    R11 --> R20["Release 2.0 (Tháng 5–7)\nTối ưu Quy mô lớn (1–5k)\nPG Daily Partitioning + COPY\nKey Rotation + OTel/Grafana"]
    R20 --> R30["Release 3.0 (Tháng 8+)\nPhân tán & Đa tổ chức\nMulti-Region Agents\nRBAC/OIDC + High Availability"]
```

---

## Giai đoạn 1 — Release 1.1: Hoàn thiện Tính năng P2 & Trải nghiệm Vận hành
**Mục tiêu:** Đáp ứng 90% nhu cầu thực tế của lập trình viên/DevOps mà vẫn giữ RAM < 350 MB trên cùng VPS 1 GB.

### 1.1. Mở rộng loại kiểm tra (`IMonitorChecker`)
Nhờ `IMonitorChecker` và `MonitorEndpoint.Type` đã tách sẵn từ v2.0, không cần sửa Scheduler hay IncidentEvaluator:
- **TCP Port Checker:** Kiểm tra mở cổng TCP (Redis, PostgreSQL nội bộ, SMTP, SSH) qua cùng `SsrfSafeConnectCallback`.
- **ICMP Ping Checker:** Kiểm tra độ trễ mạng tầng IP (lưu ý cấp quyền `CAP_NET_RAW` tối thiểu trong Docker hoặc dùng TCP SYN fallback).
- **Keyword / JSONPath Assertion:** Đọc tối đa 64 KB response body, kiểm tra chứa chuỗi mong đợi hoặc biểu thức JSONPath (ví dụ `$.status == "ok"`).
- **Heartbeat / Push Monitor (Cron Job Monitoring):** PingBoard cấp 1 URL duy nhất (`/api/heartbeat/{token}`); nếu cron job của người dùng không gọi về trong khoảng `Interval + GracePeriod` thì mở sự cố `Down`.

### 1.2. Kênh cảnh báo & Kiểm soát ồn (Alert Hygiene)
- **Email SMTP (`MailKit`):** Không dùng `System.Net.Mail.SmtpClient` đã lỗi thời; hỗ trợ STARTTLS/SSL và cấu hình mã hóa AES-GCM.
- **Generic Webhook / Slack / Microsoft Teams:** Payload JSON tùy biến (template) + chữ ký HMAC-SHA256 trong header `X-PingBoard-Signature`.
- **Cửa sổ bảo trì (Maintenance Windows):** Bảng `maintenance_windows` (một lần hoặc lặp theo cron) gắn với từng endpoint hoặc toàn hệ thống — trong cửa sổ bảo trì vẫn ghi log nhưng không mở sự cố và không tính giảm SLA.
- **Thống kê gộp (Digest / Grouping):** Nếu > 5 endpoint thuộc cùng một nhóm/tag cùng sập trong 30 giây, gom vào 1 tin nhắn Telegram/Discord tóm tắt.

### 1.3. Tiện ích Cộng đồng & Quản trị
- **SVG Status & Uptime Badges:** Endpoint `/api/public/badge/{slug}/status.svg` và `uptime.svg` (có Output Cache 60s) để nhúng vào `README.md`.
- **Import / Export cấu hình (JSON/YAML):** Hỗ trợ sao lưu/đồng bộ danh sách endpoint theo kiểu Infrastructure-as-Code (mặc định loại trừ secret hoặc xuất dạng placeholder).
- **Quản lý Tag / Nhóm dịch vụ:** Gắn tag (`prod`, `payment`, `auth`) để lọc Dashboard và phân nhóm trên trang trạng thái công khai.

---

## Giai đoạn 2 — Release 2.0: Nâng cấp Hiệu năng & Vận hành Chuyên sâu (1.000 – 5.000 Endpoint)
**Mục tiêu:** Giải quyết triệt để điểm nghẽn database (~7,2 triệu dòng `CheckResult`/ngày ở mức 5.000 endpoint) và chuẩn hóa vận hành doanh nghiệp nhỏ.  
**Hạ tầng khuyến nghị:** 2 vCPU / 2–4 GB RAM.

### 2.1. PostgreSQL Native Daily Partitioning cho `check_results`
- **Vấn đề ở quy mô lớn:** Batch `DELETE` 720k–7M dòng/ngày gây nhiều Dead Tuples, tăng tải `autovacuum` và phình ổ đĩa (table bloat).
- **Giải pháp nâng cấp:**
  - Chuyển `check_results` sang **Declarative Range Partitioning theo ngày (`PARTITION BY RANGE (checked_at)`)** — khóa chính composite `(checked_at, id)`.
  - Service bảo trì tự tạo trước phân vùng cho 3 ngày tới (`check_results_2027_05_01`, ...).
  - Xóa dữ liệu quá 7 ngày chỉ bằng 1 lệnh **`DROP TABLE check_results_YYYY_MM_DD`** — hoàn thành trong vài mili-giây, **0 bloat, 0 vacuum overhead**.
- **Lộ trình chuyển đổi an toàn (Zero-Data-Loss):** Tạo bảng mới `check_results_v2` đã partition -> bật ghi song song (dual-write) hoặc chuyển đổi trong cửa sổ bảo trì 1 phút -> giữ bảng cũ đọc lịch sử 7 ngày rồi drop.

### 2.2. Xoay khóa Mã hóa Không gián đoạn (Key Rotation)
Tận dụng tiền tố phiên bản `v1:` đã thiết kế sẵn từ v2.0:
- Hỗ trợ biến môi trường `PINGBOARD_ENCRYPTION_KEYS_JSON` (hoặc `PINGBOARD_ENCRYPTION_KEY_V2` song song `V1`).
- Khi giải mã: đọc tiền tố `v1:`/`v2:` để chọn khóa tương ứng.
- Cung cấp lệnh CLI `dotnet PingBoard.Web.dll --rotate-keys` tự động đọc, giải mã bằng `v1`, mã hóa lại bằng `v2` theo lô trong transaction, sau đó cho phép xóa khóa `v1`.

### 2.3. Chuẩn hóa Observability & Alerting Nội bộ
- Tích hợp **OpenTelemetry SDK** đầy đủ (Metrics + Structured Traces cho luồng Scheduler -> Worker -> Evaluator -> Outbox).
- Đóng gói sẵn mẫu **Grafana Dashboard JSON** và bộ **Prometheus Alert Rules** (cảnh báo khi `pingboard_scheduler_lag_ms p95 > 3000`, `pingboard_outbox_pending > 100`, hoặc DB pool saturation > 80%).

### 2.4. Tối ưu Ghi DB bằng PostgreSQL Binary `COPY`
- Khi tải vượt 1.500 endpoint (> 25 dòng/giây), thay `EF Core AddRangeAsync` cho bảng `check_results` bằng **`NpgsqlConnection.BeginBinaryImportAsync`** (`COPY FROM STDIN BINARY`) — tăng tốc độ ghi 5–10 lần và giảm 70% cấp phát bộ nhớ trên GC.

---

## Giai đoạn 3 — Release 3.0: Kiến trúc Phân tán Đa vùng & Đa tổ chức (> 5.000 Endpoint)
**Mục tiêu:** Khắc phục giới hạn cốt lõi của mô hình single-node (một VPS sập = mất giám sát, kết quả chỉ phản ánh mạng từ 1 vùng).

### 3.1. Giám sát Đa vùng (Hub & Edge Probe Agents)
- **Kiến trúc:**
  - **PingBoard Hub (Control Plane):** Quản lý cấu hình, UI, đánh giá sự cố toàn cục (Quorum), Outbox và lưu trữ.
  - **PingBoard Agent (Lightweight Worker binary/container, ~30 MB RAM):** Triển khai tại nhiều khu vực (`ap-southeast-1`, `eu-central-1`, `us-east-1`).
- **Cơ chế đồng bộ & Quorum:**
  - Agent kết nối về Hub qua **gRPC / HTTPS + mTLS hoặc API Token**, nhận danh sách endpoint được phân bổ và đẩy lô `CheckResult` về Hub (có buffer đĩa cục bộ SQLite nếu mất mạng tạm thời).
  - **Quorum Incident Evaluation:** Chỉ mở sự cố toàn cục khi tối thiểu `K trên N` vùng (ví dụ 2/3 vùng) cùng báo lỗi — loại bỏ hoàn toàn cảnh báo giả do sự cố mạng cục bộ của một nhà cung cấp VPS.

### 3.2. Đa tổ chức (Multi-tenancy), RBAC & SSO
- Thêm tầng `Organization` / `Workspace` với cột `tenant_id` và **PostgreSQL Row-Level Security (RLS)** để cô lập dữ liệu cứng ở tầng database.
- Phân quyền RBAC: `Owner`, `Editor`, `Viewer` + API Keys có phạm vi quyền (Scoped PAT) cho CI/CD.
- Tích hợp **OIDC / OAuth2 SSO** (Google Workspace, GitHub, Keycloak, Authentik) và Audit Log cho mọi thao tác quản trị.

### 3.3. High Availability & Lưu trữ Dài hạn (Time-Series)
- **Active-Active / Leader Election:** Cho phép chạy 2+ bản sao PingBoard Hub dùng **PostgreSQL Advisory Lock / Lease table** cho Scheduler & Outbox Dispatcher để không chạy trùng lặp.
- **Lưu trữ dài hạn (> 1 năm):** Tùy chọn plugin chuyển dữ liệu lịch sử sang **TimescaleDB** (mở rộng trực tiếp từ PostgreSQL hiện có với compression 90%) hoặc xuất nén Parquet lên S3/R2.

---

## Quy chuẩn Nâng cấp Phiên bản An toàn (Upgrade Playbook)

Mọi bản nâng cấp từ `1.0.x -> 1.1.0 -> 2.x -> 3.0` đều phải tuân theo 5 nguyên tắc sau:

1. **Expand-and-Contract DB Migrations:** Không bao giờ xóa hoặc đổi tên cột đang dùng trong cùng 1 phiên bản. Tách thành 2 bước: (1) thêm cột/bảng mới + backfill -> phát hành; (2) ngừng đọc cột cũ và xóa ở bản tiếp theo.
2. **Không bao giờ dùng tag `:latest`:** Luôn ghim phiên bản cụ thể trong `docker-compose.yml` (ví dụ `ghcr.io/<user>/pingboard:1.1.0`).
3. **Quy trình nâng cấp chuẩn 4 bước:**
   ```bash
   # 1. Sao lưu DB trước khi nâng cấp
   docker exec pingboard-db pg_dump -U pingboard -Fc pingboard > /backup/pre_upgrade_$(date +%F_%H%M).dump
   # 2. Cập nhật tag phiên bản mới trong docker-compose.yml và tải image
   docker compose pull
   # 3. Khởi chạy lại (EF Core tự chạy migration khi PINGBOARD_AUTO_MIGRATE=true)
   docker compose up -d
   # 4. Xác minh sức khỏe & log trong 2 phút
   docker compose logs -f --tail=100 app
   ```
4. **Quy trình Rollback:** Migration DB là **tiến một chiều** (forward-only). Nếu bản mới có lỗi nghiêm trọng: dừng `app` -> restore file `.dump` ở Bước 1 -> hạ tag image về phiên bản cũ -> `docker compose up -d`.
5. **Kiểm định Hồi quy Hiệu năng (Performance Regression Gate):** Trước mỗi bản phát hành minor/major, chạy lại bài test 500 endpoint bằng `MockTargetServer` và so sánh RAM trung bình, `p95 scheduler lag` và dung lượng DB với baseline v1.0.
