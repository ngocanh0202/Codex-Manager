# Thiết kế: Codex Manager, app desktop quản lý nhiều tài khoản Codex

Ngày: 2026-12-27. Trạng thái: đã duyệt.

## Mục đích

Khi một tài khoản Codex hết quota, người dùng không phải dừng việc để đăng nhập lại bằng tay. Người dùng cài app desktop, chạy Codex ngay trong app, và app tự chuyển sang tài khoản kế tiếp rồi mở lại phiên đang dở.

**Người dùng:** người cài app về dùng, không cần biết lệnh quản lý tài khoản nào.

**Trong phạm vi:** Codex CLI, tài khoản đăng nhập bằng ChatGPT, Windows 11.
- **App desktop:** phần chính, có Codex chạy bên trong.
- **Web chạy trên máy:** phần phụ, chỉ xem quota và quản lý tài khoản.
- **Lệnh `cxm`:** phần phụ, cho người thích dùng terminal.

**Ngoài phạm vi bản đầu:** tự chuyển tài khoản bên trong extension VS Code, app desktop của Codex hoặc Codex trên web; giao diện chat riêng; nhiều phiên Codex cùng lúc trong app; `codex exec`; tài khoản dùng API key; model custom; truy cập web từ máy khác; tự cập nhật app; bản điện thoại và macOS.

**Không được xảy ra**
- Mất hoặc hỏng đăng nhập của một tài khoản.
- Lộ token ra màn hình, log hoặc dịch vụ ngoài OpenAI.
- Tự gửi lại câu lệnh, khiến file bị sửa hai lần.
- Đóng một cửa sổ Codex mà tool không mở.

## Rủi ro đã biết

Điều khoản của OpenAI cấm lách giới hạn sử dụng. Luân phiên tài khoản để có thêm quota có thể khiến tài khoản bị khóa. App nói rõ điều này ở lần mở đầu tiên và người dùng phải xác nhận mới dùng tiếp. Tool không có tính năng che giấu việc luân phiên.

## Các cách đã cân nhắc

**Nơi chạy Codex**

| Cách | Ưu điểm | Nhược điểm |
|---|---|---|
| Cửa sổ terminal riêng | Dễ làm nhất | Người dùng vẫn phải làm việc trong terminal |
| **Codex nằm trong app (đã chọn)** | Mọi thứ trong một cửa sổ, giữ đủ tính năng gốc của Codex | Khung Codex vẫn trông như terminal |
| Giao diện chat riêng | Dễ dùng nhất | Nhiều việc hơn hẳn, phải sửa theo khi Codex cập nhật |

**Cách chuyển tài khoản**

| Cách | Ưu điểm | Nhược điểm |
|---|---|---|
| **Thay đăng nhập rồi mở lại Codex (đã chọn)** | Đơn giản, ít phụ thuộc vào bên trong Codex | Khung Codex phải mở lại khi chuyển |
| Cổng trung gian trên máy | Không cần mở lại | Phức tạp, dễ hỏng, rủi ro khóa tài khoản cao hơn |

**Giao diện**

| Cách | Ưu điểm | Nhược điểm |
|---|---|---|
| **MAUI Blazor Hybrid + Blazor Web (đề xuất)** | Phần tài khoản viết một lần cho cả desktop và web | Desktop hiển thị qua WebView |
| MAUI XAML + web viết riêng | Desktop dùng control gốc của Windows | Phải viết và sửa hai giao diện |

Người dùng đã chọn MAUI. MAUI không tự xuất ra web, nên phần web dùng Blazor.

## App desktop

```
┌ Codex Manager ────────────────────────────────────────┐
│ TÀI KHOẢN            │ Dự án: D:\web-ban-hang  [Đổi]  │
│ ● acc1   plus        │                                │
│   5 giờ  còn 12%     │                                │
│   Tuần   còn 86%     │      (Codex chạy ở đây)        │
│ ○ acc2   plus        │                                │
│   5 giờ  còn 60%     │                                │
│ ○ acc3   hết quota   │                                │
│   hồi 15:40          │                                │
│ [+ Thêm]  [Làm mới]  │ > sửa lỗi trang giỏ hàng_      │
└───────────────────────────────────────────────────────┘
```

**Lần mở đầu tiên**
1. Hiện cảnh báo rủi ro và nút xác nhận.
2. Kiểm tra máy có Codex chưa. Nếu thiếu, hiện hướng dẫn cài chính thức và nút kiểm tra lại. App không tự cài Codex.
3. Nếu Codex đã đăng nhập sẵn, đề nghị lưu tài khoản đó. Nếu chưa, mời thêm tài khoản đầu tiên.

**Tài khoản**
- **Thêm:** nhập tên, rồi đăng nhập ở trang chính thức của OpenAI qua `codex login`.
- **Dùng:** chuyển tay. Nếu Codex đang chạy trong app, hỏi xác nhận rồi mở lại đúng phiên bằng tài khoản mới.
- **Xóa:** hỏi xác nhận. Không xóa được tài khoản đang dùng.
- Tên chỉ gồm chữ không dấu, số, `-` và `_`. Không lưu cùng một tài khoản OpenAI hai lần.
- Quota được làm mới khi mở app, khi bấm nút, và mỗi 5 phút khi app đang mở.
- Độ dài các mốc thời gian lấy từ dữ liệu Codex trả về, không ghi cứng.

**Khung Codex**
- Chọn thư mục dự án, rồi bấm **Phiên mới** hoặc **Mở phiên cũ**. App nhớ các thư mục gần đây.
- Khung nhận đủ bàn phím, dán, cuộn, màu sắc, đổi kích thước và gõ tiếng Việt.
- Đóng app khi Codex đang chạy thì hỏi xác nhận.
- Khi chuyển tài khoản, một dải thông báo cho biết đã chuyển từ đâu sang đâu và nhắc gửi lại câu lệnh nếu cần.

## Bản web

- Bật bằng nút **Mở bản web** trong app, hoặc `cxm web`. Tắt app hoặc lệnh thì bản web cũng tắt.
- Dùng chung phần tài khoản với desktop: xem quota, thêm, chuyển, xóa. Không có khung Codex, để trình duyệt không thể chạy lệnh trên máy.
- Chỉ nghe ở `127.0.0.1`. Mở trình duyệt kèm mã dùng một lần; không có mã thì không vào được.
- Kiểm tra `Host` và `Origin` để từ chối yêu cầu từ trang web khác.
- Token không bao giờ được gửi xuống trình duyệt.

## Lệnh `cxm`

| Lệnh | Tác dụng |
|---|---|
| `cxm add <tên> [--current]` | Thêm tài khoản, hoặc lưu tài khoản đang đăng nhập |
| `cxm list` | Hiện tài khoản, quota và giờ hồi |
| `cxm use <tên>` | Chuyển tay |
| `cxm remove <tên>` | Xóa tài khoản |
| `cxm web` | Mở bản web |
| `cxm [tham số của codex]` | Mở Codex trong terminal, có tự chuyển |

Tên tài khoản không được trùng với một lệnh.

## Lưu trữ

```
~/.cxm/
  state.json              thứ tự tài khoản, tài khoản đang dùng, thư mục gần đây
  lock                    khóa khi đang chuyển
  accounts/<tên>/
    auth.json             đăng nhập
    config.toml           buộc Codex lưu đăng nhập ra file
```

- `~/.codex` vẫn là nơi Codex làm việc, nên cấu hình, MCP và lịch sử phiên dùng chung cho mọi tài khoản. Chỉ `~/.codex/auth.json` bị thay khi chuyển.
- Mỗi thư mục tài khoản được dùng làm `CODEX_HOME` khi đăng nhập hoặc đọc quota của tài khoản không hoạt động.
- Token lưu dạng chữ thường, giống cách Codex đang lưu trên máy này. Quyền đọc `~/.cxm` chỉ cấp cho người dùng Windows hiện tại.
- Nếu Codex được cấu hình lưu đăng nhập ở nơi khác file, tool dừng và báo cách sửa.
- Gỡ app không tự xóa `~/.cxm`. Trình gỡ hỏi người dùng muốn giữ hay xóa.

## Phát hiện hết quota

1. Trong lúc Codex chạy, tool theo dõi file phiên trong `~/.codex/sessions`. Dấu hiệu chính là lượt kết thúc với lỗi `usage_limit_exceeded`; phần trăm đã dùng và `rate_limit_reached_type` chỉ là dấu hiệu phụ.
2. Khi có dấu hiệu hết quota, tool hỏi lại qua `codex app-server`, hàm `account/rateLimits/read`. Chỉ chuyển khi kết quả xác nhận tài khoản không dùng tiếp được.
3. Mức dùng 100% chưa đủ để kết luận, vì tài khoản có thể còn credit.
4. Lỗi mạng hoặc không đọc được quota được hiện là "không rõ" và không gây chuyển.

Tool không bao giờ tự tiêu credit đặt lại quota.

## Tự chuyển

1. Đợi lượt đang chạy kết thúc, rồi xác nhận hết quota.
2. Tìm tài khoản kế tiếp theo thứ tự đã thêm, quay vòng, bỏ qua tài khoản hết quota hoặc cần đăng nhập lại.
3. Tiến trình Codex khác (như VS Code) không chặn việc chuyển. Báo rằng chúng vẫn dùng tài khoản cũ cho đến khi được mở lại.
4. Đóng đúng tiến trình Codex mà tool đã mở.
5. Thay đăng nhập (xem dưới), rồi chạy `codex resume <mã phiên>` trong cùng khung với các tùy chọn ban đầu, không kèm câu lệnh ban đầu.
6. Người dùng tự gửi lại câu lệnh bị dở.

Nếu tài khoản mới không có model của phiên, tool dùng model mặc định của tài khoản đó và báo rõ.

Nếu không xác định chắc chắn được mã phiên, tool không tự chuyển và báo người dùng, vì danh sách phiên của Codex chỉ hiện phiên của tài khoản đang đăng nhập.

Nếu mọi tài khoản đều hết quota, Codex vẫn mở và tool báo tài khoản nào hồi sớm nhất, lúc mấy giờ. Tài khoản đã hồi được xét lại ở lần chuyển kế tiếp; tool không tự đổi về giữa phiên.

Trước khi mở Codex, tool giữ tài khoản đang dùng nếu còn quota. Nếu không, nó chuyển trước.

**Thay đăng nhập.** Codex có thể làm mới token khi đang chạy, nên bản trong `~/.codex` của tài khoản đang dùng luôn là bản mới nhất.

1. Lấy khóa trong `~/.cxm`. Desktop, web và `cxm` dùng chung khóa này.
2. Kiểm tra `~/.codex/auth.json` đúng là của tài khoản đang ghi trong `state.json`. Nếu khác (ví dụ đã đăng nhập tay), dừng và đề nghị lưu tài khoản đó.
3. Chép bản này về thư mục của tài khoản cũ.
4. Ghi đăng nhập của tài khoản mới vào file tạm, rồi đổi tên đè lên `~/.codex/auth.json`.
5. Cập nhật `state.json`, nhả khóa.

Nếu bị ngắt giữa chừng, lần chạy sau so mã tài khoản trong `~/.codex/auth.json` với các tài khoản đã lưu để sửa lại `state.json`.

## Bộ cài

- Một file cài cho Windows x64, cài theo người dùng, không cần quyền quản trị.
- Kèm sẵn .NET, người dùng không phải cài thêm. Codex vẫn phải cài riêng.
- Bản đầu không có chữ ký số, nên Windows có thể hiện cảnh báo khi cài. Mua chứng chỉ là quyết định sau này.

## Cách xây dựng

Trừ MAUI, các lựa chọn kỹ thuật dưới đây là đề xuất của người thiết kế:
- C# trên .NET 10 (bản hỗ trợ dài hạn).
- Khung Codex dùng ConPTY của Windows để chạy Codex và xterm.js để hiển thị. xterm.js đóng gói sẵn trong app, không tải từ mạng.
- Dự án gồm:
  - `Cxm.Core`: lưu tài khoản, đọc quota, theo dõi phiên, chọn và chuyển tài khoản.
  - `Cxm.UI`: phần giao diện tài khoản dùng chung.
  - `Cxm.Desktop`: MAUI Blazor Hybrid, khung Codex, chỉ bản Windows.
  - `Cxm.Web`: Blazor Web chạy trên máy.
  - `Cxm.Cli`: lệnh `cxm`.
  - `Cxm.Tests`: kiểm thử.
- Kiểm thử tự động dùng Codex giả và thư mục tạm, không đụng `~/.codex` thật.
- Máy phát triển chưa có .NET SDK. Cần cài .NET 10 SDK và workload `maui-windows` trước khi làm.
- Thứ tự làm: thử nghiệm, lõi, app desktop, bộ cài, web, rồi `cxm`.

## Phải thử trước

Cần 2 tài khoản thật. Sao lưu `~/.codex/auth.json` trước khi thử.

1. **Mở lại phiên bằng tài khoản khác.** Nếu không được, dừng để chốt lại thiết kế. Phương án dự kiến là mở phiên mới kèm bản tóm tắt.
2. **Codex chạy trong khung MAUI** bằng ConPTY và xterm.js: phím tắt, dán, đổi kích thước, gõ tiếng Việt bằng Unikey.
3. **Dấu hiệu thật khi hết quota.** Ghi lại nội dung file phiên và kết quả `account/rateLimits/read`, đã bỏ thông tin riêng, để làm dữ liệu kiểm thử.
4. **Đóng Codex từ app** mà phiên không hỏng.
5. **Nhận biết tiến trình Codex khác.** Extension VS Code và dịch vụ nền của Codex có thể luôn chạy. Cần biết chúng có giữ hoặc ghi đè đăng nhập không, để không chặn chuyển một cách vô ích.

Đã kiểm tra trên Codex 0.180.0: file phiên có dữ liệu quota, `app-server` có hàm đọc quota, và `codex resume` nhận mã phiên. Năm điểm ở trên chưa được thử.

## Hoàn thành khi

- Cài và dùng được trên một máy Windows 11 chưa có .NET, không cần gõ lệnh quản lý tài khoản.
- Máy chưa có Codex thì app hướng dẫn cài, không báo lỗi khó hiểu.
- Thêm 2 tài khoản và app hiện đúng quota từng tài khoản.
- Chuyển qua lại nhiều lần mà không phải đăng nhập lại.
- Khi hết quota, app chuyển và mở lại đúng phiên trong cùng khung.
- Khi mọi tài khoản đều hết, app báo đúng giờ hồi và không chuyển vòng lặp.
- Tiến trình Codex mà tool không mở không bao giờ bị đóng.
- Desktop, web và `cxm list` hiện cùng dữ liệu.
- Bản web từ chối kết nối không có mã và không truy cập được từ máy khác.
- Không có token trong màn hình, log hoặc dữ liệu gửi xuống trình duyệt.
