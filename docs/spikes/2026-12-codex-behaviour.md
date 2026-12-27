# Thử nghiệm hành vi Codex 0.180.0 (2026-12-27)

Thử trong `CODEX_HOME` riêng với hai tài khoản khác nhau: A (gói plus) và B (gói free).

| Câu hỏi | Kết quả | Cách thử |
|---|---|---|
| Mở lại phiên bằng tài khoản khác | **Được**, theo mã phiên, cả hai chiều | `codex exec resume <id>`; trả lời đúng từ đã nhớ. Phiên có `account_scoped: true` |
| Mở lại khi gói mới không có model của phiên | Lỗi `The '<model>' model is not supported when using Codex with a ChatGPT account.` Đổi model bằng `-m` thì được | A sang B: `gpt-6.3-astra` lỗi, `gpt-6-luna` chạy |
| Đóng cả cây tiến trình giữa lượt rồi mở lại | **Được**, lịch sử còn nguyên | `taskkill /T /F` sau khi lượt bắt đầu 4 giây |
| Tiến trình đang chạy khi `auth.json` bị thay | Vẫn dùng tài khoản cũ, không tự đọc lại | `app-server`, `account/read` và quota sau khi thay file |
| Tiến trình cũ có ghi đè đăng nhập mới không | **Không**, kể cả khi buộc làm mới token | `account/read` với `refreshToken: true`; mã nguồn Codex cũng từ chối khi mã tài khoản khác |
| Đọc quota | Được, có `ordinaryUsageAllowed`. Gói free chỉ có một khung 43200 phút, `secondary` là null | `account/rateLimits/read` |

## Theo tài liệu, chưa tự thử

- Danh sách phiên cũ chỉ hiện phiên của tài khoản đang đăng nhập. Mở thẳng bằng mã phiên không bị giới hạn này.

## Chưa quan sát

- Giao diện tương tác (TUI) khi đổi tài khoản và khi bị đóng. Các phép thử trên dùng `codex exec`. Kiểm tra ở Task 2.
- TUI có dùng dịch vụ nền chung không. Máy đang có một `app-server --listen unix://` chạy nền.

## Dấu hiệu hết quota thật (quan sát ngày 2026-12-27, gói plus)

- File phiên: `event_msg/task_complete` có `error.codex_error_info = "usage_limit_exceeded"`. Codex vẫn mở.
- `token_count.rate_limits` ngay trước đó có `primary`, `secondary` và `rate_limit_reached_type` đều **null**, nên không dùng làm dấu hiệu chính được.
- `account/rateLimits/read`: `ordinaryUsageAllowed: false`, `usedPercent: 100`, `rateLimitReachedType: "rate_limit_reached"`.
- Dữ liệu đã bỏ thông tin riêng nằm ở `tests/Cxm.Tests/Fixtures/`.

## Quyết định

1. Làm tiếp theo thiết kế: thay đăng nhập rồi `codex resume <id>`.
2. Luôn mở Codex với `--no-daemon`, vì dịch vụ nền giữ tài khoản cũ.
3. Tiến trình Codex khác không chặn việc chuyển. App chỉ báo rằng chúng vẫn dùng tài khoản cũ cho tới khi mở lại.
4. Trước khi mở lại, kiểm tra tài khoản mới có model của phiên không. Nếu không, dùng model mặc định của tài khoản đó và báo rõ.
5. Không biết mã phiên thì không tự chuyển, vì danh sách phiên sẽ không hiện phiên của tài khoản trước.

## Giao diện tương tác trong app MAUI (Task 2)

| Mục | Kết quả |
|---|---|
| Hiển thị màu, khung, chữ tiếng Việt, đường dẫn có dấu | Đạt |
| Shift+Enter, dán nhiều dòng, gửi câu hỏi, đổi kích thước | Đạt |
| Tắt app rồi mở lại phiên bằng tài khoản khác (`resume <id> --no-daemon`) | Đạt, lịch sử hiện đủ. Câu hỏi tiếp theo gặp đúng lúc tài khoản hết quota nên chưa có câu trả lời |
| Tắt app thì Codex bên trong cũng tắt | Đạt |
| Gõ bằng Unikey thật | **Chưa thử**, cần người dùng gõ tay |

**Lưu ý:** `CODEX_HOME` mới sẽ hỏi cài sandbox. Chọn cài sẽ đặt lại mật khẩu hai tài khoản Windows sandbox dùng chung, làm sandbox của `CODEX_HOME` khác hỏng. Vì vậy thư mục riêng của từng tài khoản chỉ được dùng cho `login` và `app-server`, không bao giờ mở Codex tương tác ở đó.
