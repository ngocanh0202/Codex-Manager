# Biên bản nghiệm thu

Ngày 27/12/2026, Windows 11 Pro, Codex CLI 0.180.0, bản 0.1.0. Hai tài khoản thật (một Plus, một Free) dùng `CXM_HOME` và `CODEX_HOME` riêng để không đụng đăng nhập Codex hằng ngày.

| Điều kiện | Kết quả | Bằng chứng |
| --- | --- | --- |
| Cài và dùng trên Windows 11 chưa có .NET | **Đạt một phần** | Bộ cài kèm sẵn .NET; cài, mở, đóng, gỡ đều đạt (`installer/test.ps1`). Máy thử đã có .NET, chưa thử trên máy trắng |
| Chưa có Codex thì hướng dẫn cài | Đạt | App hiện "Chưa tìm thấy Codex" kèm lệnh cài; `cxm` báo và thoát mã 1 |
| Thêm 2 tài khoản, hiện đúng quota | Đạt | Plus: 5 giờ còn 0%, tuần còn 76%. Free: 30 ngày còn 100% |
| Chuyển nhiều lần không đăng nhập lại | Đạt | 10 lần `cxm use` liên tiếp đều thành công, đọc lại quota cả hai sau đó vẫn được |
| Hết quota thì chuyển và mở lại đúng phiên | Đạt | Tài khoản Plus báo `usage_limit_exceeded`, app chuyển sang Free, mở lại cùng phiên; Codex nhớ nội dung trước đó |
| Mọi tài khoản đều hết quota | Đạt với Codex giả | Test tự động; chưa gặp với tài khoản thật |
| Không đóng tiến trình Codex mà tool không mở | Đạt | Mỗi phiên có nhóm tiến trình riêng; test tự động |
| Desktop, web và `cxm list` cùng dữ liệu | Đạt với Codex giả | Chuyển tài khoản trên web, `cxm list` và app hiện đúng thay đổi |
| Web từ chối kết nối không có mã | Đạt | Test tự động: 401 khi không có phiên, 403 khi sai Host hoặc Origin, chỉ nghe ở 127.0.0.1, mã dùng một lần |
| Không lộ token | Đạt | So 6 token thật với mã nguồn, lịch sử git, `artifacts`, log và thư mục tạm: 0 lần khớp. Test tự động quét dữ liệu gửi xuống trình duyệt |

## Chưa kiểm tra

- Gõ tiếng Việt bằng Unikey trong khung Codex.
- Cuộn lại nội dung cũ trong khung Codex, hộp chọn thư mục của Windows, giao diện sáng.
- Máy Windows chưa cài .NET, máy Windows 10.
- GitHub Actions, vì mã nguồn chưa được đẩy lên.
