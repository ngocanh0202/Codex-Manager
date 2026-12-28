# Codex Manager

Dùng nhiều tài khoản Codex trên một máy Windows. Khi tài khoản đang dùng hết quota, app chuyển sang tài khoản còn quota và mở lại đúng cuộc trò chuyện đang dở.

Codex chạy ngay trong app nên bạn không cần gõ lệnh.

> **Rủi ro:** điều khoản của OpenAI cấm lách giới hạn sử dụng. Luân phiên nhiều tài khoản để có thêm quota có thể khiến các tài khoản này bị khóa. Bạn tự chịu trách nhiệm khi dùng tính năng này.

## Cài đặt

Cần Windows 10 (1809) trở lên, bản 64-bit, và [Codex CLI](https://developers.openai.com/codex/cli).

1. Tải `CodexManager-Setup-…-x64.exe` ở trang [Releases](https://github.com/ngocanh0202/Codex-Manager/releases).
2. Mở file vừa tải. Bộ cài không cần quyền quản trị.
3. Mở **Codex Manager**, thêm tài khoản, chọn thư mục dự án rồi bấm **Phiên mới**.

Bộ cài chưa có chữ ký số nên Windows SmartScreen có thể cảnh báo. Trước khi chọn **More info → Run anyway**, hãy so mã của file với `SHA256SUMS.txt` ở cùng trang tải:

```powershell
Get-FileHash .\CodexManager-Setup-0.1.0-x64.exe
```

## Cách hoạt động

- App đọc quota từ chính Codex trên máy, và chỉ chuyển khi Codex báo đã hết quota.
- Sau khi chuyển, cuộc trò chuyện được mở lại. App **không tự gửi lại** câu lệnh bị dừng; bạn gửi lại khi muốn.
- Mỗi tài khoản có thể có model riêng: bấm **Đổi model** ở tài khoản đó. App dùng model này mỗi khi mở phiên hoặc chuyển sang tài khoản đó.
- Nếu tài khoản mới không có model đang dùng, app mở bằng model mặc định của tài khoản đó và báo cho bạn. Khi quay lại tài khoản cũ, phiên dùng lại model trước đó.
- App mở lại đúng cuộc trò chuyện bạn đang dùng, kể cả sau `/new` hoặc khi có Codex khác mở ở cùng thư mục. Nếu không chắc là cuộc trò chuyện nào, app chỉ báo hết quota để bạn tự chuyển.
- **Mở phiên cũ** liệt kê phiên của mọi tài khoản trong thư mục dự án đang chọn, kể cả tài khoản đã hết quota. Chọn một phiên để làm tiếp bằng tài khoản còn quota, lịch sử còn nguyên.
- Kéo biểu tượng ⠿ để đổi chỗ tài khoản. Khi hết quota, app tìm tài khoản kế tiếp theo thứ tự này. Lọc và sắp xếp chỉ đổi cách hiển thị; chọn **Thứ tự gốc** để về lại như cũ.
- Khi mọi tài khoản đều hết quota, app cho biết tài khoản nào hồi sớm nhất.
- Các cửa sổ Codex mở ngoài app vẫn dùng tài khoản cũ cho đến khi bạn mở lại chúng.

## Cập nhật

App hỏi GitHub xem có bản mới không khi khởi động và mỗi 6 giờ, và không gửi thông tin nào về bạn hay tài khoản Codex. Khi có bản mới, bấm **Cập nhật**: app tải bộ cài, so mã SHA256, cài rồi tự mở lại. Tài khoản đã lưu được giữ nguyên.

## Bản web và lệnh `cxm`

Nút **Mở bản web** trong app mở trang quản lý tài khoản trên trình duyệt. Trang chỉ truy cập được từ máy này và tắt khi đóng app.

Nếu lúc cài bạn chọn **Dùng được lệnh cxm trong terminal**:

```text
cxm add <tên>             Thêm tài khoản, đăng nhập trên trình duyệt
cxm add <tên> --current   Lưu tài khoản Codex đang đăng nhập
cxm list                  Xem tài khoản và quota
cxm use <tên>             Chuyển tài khoản
cxm model <tên>           Xem các model của tài khoản
cxm model <tên> <model>   Luôn dùng model này cho tài khoản (--default để bỏ chọn)
cxm remove <tên>          Xóa tài khoản khỏi Codex Manager
cxm web                   Mở trang quản lý trên trình duyệt
cxm [tham số của codex]   Mở Codex, tự chuyển tài khoản khi hết quota
```

## Dữ liệu trên máy

Thông tin đăng nhập nằm trong `%USERPROFILE%\.cxm`, chỉ người dùng Windows hiện tại và hệ thống mở được. Các file này chưa mã hóa, giống `auth.json` của Codex, nên đừng chia sẻ hay đồng bộ thư mục này. App không gửi chúng đi đâu ngoài Codex.

Khi gỡ app, bộ gỡ hỏi có xóa thư mục này không. Thư mục `.codex` luôn được giữ nguyên.

## Phát triển

Cần .NET SDK theo [global.json](global.json), workload `maui-windows`, và Inno Setup 6 nếu muốn tạo bộ cài.

```powershell
dotnet workload install maui-windows
dotnet test tests/Cxm.Tests
dotnet build src/Cxm.Desktop
./installer/build.ps1 -Version 0.1.0
```

Test dùng một Codex giả và thư mục tạm, không đụng đến tài khoản thật.

Để phát hành, đẩy một tag dạng `v1.2.3`. GitHub Actions chạy test, tạo bộ cài, cài và gỡ thử, rồi đăng lên Releases kèm `SHA256SUMS.txt`. Tag có hậu tố như `v1.2.3-beta.1` được đánh dấu là bản thử.
