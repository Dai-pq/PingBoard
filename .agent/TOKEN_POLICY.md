# Token Optimization Policy

1. **Không đọc / grep thư mục nặng:** Tuyệt đối bỏ qua `bin/`, `obj/`, `.git/`, `node_modules/`, `wwwroot/lib/`, `TestResults/`, file Migration dài (`**/Migrations/*.cs`), và log dài.
2. **Đọc tối thiểu:** Chỉ đọc đúng line range cần sửa; không đọc lại `docs/PingBoard_Plan_v2.0.md` trừ khi tra cứu 1 chi tiết cụ thể.
3. **Nén output build/test:**
   - Khi chạy `dotnet build` / `dotnet test`, gom lệnh kiểm tra exit code; nếu pass chỉ in dòng tóm tắt ngắn; nếu fail chỉ lấy tối đa 30 dòng lỗi cuối (`Select-Object -Last 30`).
4. **Sửa file theo diff:** Luôn ưu tiên `edit_file` (patch đúng đoạn) thay vì ghi đè toàn bộ file lớn.
5. **Báo cáo siêu gọn:** Không giải thích dài dòng ra chat; cập nhật trạng thái vào `.agent/STATE.md` và `.agent/HANDOFF.md`.
6. **Token Budget Guard:** Đánh giá XANH / VÀNG / ĐỎ trước mỗi atomic task. Chỉ chuyển sang Mức VÀNG/ĐỎ khi context thực sự gần đầy hoặc sau **50+ lượt gọi tool**; tiếp tục chạy liên tục qua các tuần kế tiếp cho đến khi chạm giới hạn hệ thống. Lặp cùng 1 lỗi > 3 lần -> ghi `HANDOFF.md` và dừng an toàn hoặc chuyển task độc lập.
