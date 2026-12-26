# Điều khiển từ xa: thiết kế và kế hoạch

Người dùng đã duyệt ngày 2026-12-26. Chỉ từ máy chính sang máy phụ.

## Mục đích

Ngồi ở máy chính, thấy màn hình máy phụ trong một cửa sổ và dùng chuột, bàn phím với nó. Cùng Wi-Fi thì nối thẳng. Khác mạng thì đi qua Cloudflare Tunnel hoặc ngrok.

Không làm ở bản đầu: tiếng, file, clipboard qua mạng khác, màn hình khóa và hộp thoại UAC, màn hình phụ của máy phụ (chỉ màn hình chính), điện thoại, điều khiển ngược lại, ghép đôi qua Internet.

## Cách đã chọn

1. **Một kết nối TLS riêng cho điều khiển từ xa** (chọn). Dùng chung cổng 47800 và chứng chỉ đã ghép đôi, ALPN `deskmate-remote`. Hình, chuột và phím đi chung một luồng, nên chạy y hệt nhau trên TCP và trên WebSocket.
2. Kéo cả kết nối điều khiển hiện có qua tunnel rồi mở thêm cổng hình 47804. Phải có hai đường qua tunnel, và loa, micro (UDP) vẫn không qua được.
3. Dùng RDP hoặc VNC qua tunnel. Windows Home không nhận RDP, và phải cài thêm.

Thử thật qua Cloudflare: đi về khoảng 125 ms, 30 hình/giây ổn định ở 2 đến 8 Mbit/s.

## Các phần

**Dây (`RemoteWire`, Core).** Mỗi khối: `u32 LE` độ dài, `u8` loại (0 lời nhắn, 1 hình), nội dung. Lời nhắn dùng `MessageCodec`. Máy phụ gửi `RemoteScreen(W, H)` trước hình đầu tiên và mỗi khi cỡ đổi, rồi các hình. Máy chính trả `ScreenReady(ok)` cho mỗi hình (`false`: cần hình đủ) và gửi chuột, phím. Hai bên gửi `Ping`; im 5 giây là mất. Tọa độ chuột theo cỡ hình; máy phụ đổi ra cỡ thật.

**Link.** `LaptopListener` nhận thêm ALPN này, chỉ khi đúng chứng chỉ máy chính. Sau Hello, nếu công tắc tắt thì đóng ngay: máy chính hiểu là "đang tắt". `AcceptRemote(Stream)` cho luồng đến từ tunnel: chỉ nhận ALPN này, không nhận ghép đôi hay kết nối thường.

**Link Internet.** `https://<tên>/<32 chữ số hex>`. Phần hex sinh một lần, lưu trong cài đặt, đổi khi quên máy chính. Nó chỉ để người lạ không chạm được tới TLS; quyền vào là do chứng chỉ. `WebGateway` nghe trên 127.0.0.1, cổng bất kỳ: sai đường dẫn thì 404; đúng mà không phải WebSocket thì một trang ngắn "mở trong Deskmate".

**Tunnel.** Tìm `cloudflared`/`ngrok` trong PATH và các chỗ cài quen thuộc. Cài bằng winget sau khi hỏi: `Cloudflare.cloudflared` (nguồn winget), `9MVS1J51GMK6` (nguồn msstore, do ngrok đăng; gói `Ngrok.Ngrok` trên winget đã cũ và thiếu bản x64). Chương trình chạy trong một job của Windows để tắt theo Deskmate kể cả khi Deskmate chết. Tự chạy lại khi nó dừng. Token ngrok đưa thẳng cho `ngrok config add-authtoken`, Deskmate không lưu, không ghi log.

**Máy phụ (`RemoteHost`).** Một người điều khiển mỗi lúc; kết nối mới thay kết nối cũ. Quay màn hình chính, nén H.264, gửi. Qua Internet: tối đa 1920x1080, 30 hình/giây, 1 đến 8 Mbit/s (ngrok 3), bắt đầu 3. Cùng mạng: như màn hình thứ hai. Khi đang bị điều khiển, một thanh nhỏ nằm trên cùng, có nút Dừng; bấm là tắt luôn công tắc. Khi bật "Qua Internet", máy không tự ngủ.

**Máy chính (`RemoteViewer`).** Thử địa chỉ trong mạng trước (2 giây), rồi link. Mất thì tự nối lại. Cửa sổ có con trỏ của chính máy này, nên không thấy trễ ở con trỏ. Khi cửa sổ đang được chọn, mọi phím (kể cả Alt+Tab, phím Windows) sang máy phụ; bấm ra ngoài cửa sổ là phím về. Khi đó không rê qua mép được.

**Lời nhắn mới giữa hai máy đã nối:** `RemoteInfo(Allowed, Link)`. Máy chính nhớ link vào máy phụ đó. `ProtocolVersion` thành 5: mọi máy và điện thoại phải cập nhật.

## Việc cần làm

1. Core: lời nhắn, `RemoteWire`, cài đặt, `RemoteKeys`, `RemoteAddress`, `BitrateControl` có giới hạn.
2. Link: nhận và mở kết nối, `WebGateway`, `WebLink`.
3. Tách vòng gửi hình ra khỏi `ScreenStreamer`; `RemoteHost`, `RemoteViewer`.
4. Tunnel: tìm, cài, chạy, đọc link.
5. Giao diện hai bên, cửa sổ, thanh báo.
6. CI: đi qua Cloudflare thật, thử ngrok không token. Hướng dẫn, README, việc thử trên hai máy.

## Chỗ người xem lại cần soi

- Người lạ có link: không tới được ghép đôi, không treo được listener, không làm máy chính thật bị chặn.
- Phím hoặc nút chuột kẹt ở một trong hai máy khi mất mạng, đổi cửa sổ, đóng cửa sổ.
- Tắt công tắc hoặc quên máy chính thì ngắt ngay, và tunnel tắt theo.
- `cloudflared` còn chạy sau khi Deskmate thoát hoặc chết.
- Token ngrok lọt vào log, crash.txt hay thông báo lỗi.
