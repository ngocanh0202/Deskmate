# Sao chép file ở máy này, dán ở máy kia

Đã duyệt ngày 2026-12-27. Chỗ ghi **[Đề xuất]** là lựa chọn của người viết, chưa hỏi riêng.

## Mục đích

Chuyển file từ laptop sang PC mà không cần USB, Zalo hay Drive. Chép ở laptop, dán ở PC, giống cách đang làm với chữ. Chiều ngược lại cũng được.

## Phải có

- Chép file, nhiều file hoặc thư mục bằng Ctrl+C, rồi dán vào File Explorer ở máy kia bằng Ctrl+V.
- Chỉ gửi nội dung khi dán.
- Windows hiện tiến độ, cho hủy, và hỏi khi trùng tên.
- Deskmate không đặt giới hạn dung lượng.
- Chuột, bàn phím và tiếng không bị khựng trong lúc gửi.
- Mất kết nối giữa chừng thì báo lỗi, không để lại file dở trông như đã xong.
- File gốc luôn còn nguyên, kể cả khi người dùng bấm Ctrl+X.
- Theo công tắc **Dùng chung clipboard**. Tắt ở một máy là tắt cả hai chiều.
- Máy kia chỉ đọc được những file vừa chép.

## Không làm

Gửi khi khác mạng, gửi cho điện thoại, gửi giữa hai máy phụ, chép tiếp phần dở, kéo thả file qua mép màn hình.

## Các cách đã xem xét

1. **Gửi khi dán (đã chọn).** Máy nhận đặt vào clipboard một "file ảo"; File Explorer hỏi tới đâu thì lấy tới đó. Không tốn mạng khi không dán. Một số phần mềm chỉ nhận file có thật trên đĩa nên không dán vào được.
2. **Gửi ngay khi chép.** Dán được ở mọi phần mềm, nhưng phải chờ trước khi dán, và lỡ chép 20 GB thì chiếm mạng và ổ đĩa.
3. **Kéo qua mép màn hình.** Khó làm ổn định, dễ thả nhầm.

## Cách làm

- **Chép.** Máy có file gửi một tin nhỏ qua kết nối đang có: "tôi có file, mã số này". Chưa gửi tên file. Nếu clipboard có cả chữ hoặc ảnh thì vẫn gửi chữ hoặc ảnh như trước **[Đề xuất]**.
- **Dán.** Hai máy mở một kết nối riêng, mã hóa và xác thực như các kết nối khác, rồi máy nhận hỏi danh sách và từng khối 256 KB. Mỗi lúc chỉ một khối trên đường, nên chuột và tiếng chen vào được.
- **Mở kết nối.** Luôn là máy chính gọi sang cổng 47800 của máy phụ, nên không cần thêm luật tường lửa. Khi máy phụ là bên dán, nó nhờ máy chính gọi.
- **Đường dẫn** máy kia gửi tới được kiểm tra: chỉ nhận đường dẫn tương đối, không có `..`, ổ đĩa hay ký tự cấm.
- **File đổi trong lúc chép** (khác dung lượng hoặc giờ sửa so với danh sách), file không đọc được: báo lỗi cho file đó.
- **[Đề xuất]** Windows chỉ nhận đường dẫn tương đối tối đa 259 ký tự, và Deskmate nhận tối đa 100.000 mục mỗi lần. Vượt quá thì không dán gì và hiện thông báo, thay vì âm thầm thiếu file.
- **[Đề xuất]** Thư mục liên kết được chép nội dung như thư mục thường. Liên kết vòng sẽ gặp giới hạn trên và báo lỗi.
- Giao thức lên phiên bản 6, nên mọi máy, kể cả điện thoại, phải cập nhật cùng nhau.

## Giao cho người làm

Tên lớp, cách ghép vào clipboard của Windows, câu chữ thông báo.
