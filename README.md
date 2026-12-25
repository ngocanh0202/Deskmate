<p align="center"><img src="docs/images/icon.png" width="128" alt="Biểu tượng Deskmate: laptop đứng cạnh màn hình PC"></p>

# Deskmate

Dùng chung chuột và bàn phím của PC cho chiếc laptop đặt bên cạnh. Rê chuột qua mép màn hình là sang laptop, rê ngược lại là về PC. Con trỏ ở máy không dùng tới tự nép vào mép phải màn hình. Hai máy vẫn là hai máy riêng, chỉ cần cùng một mạng Wi-Fi hoặc mạng dây.

> Đang phát triển.

## Cài đặt

Cần Windows 11 (64-bit) trên cả hai máy.

1. Tải `Deskmate-Setup.exe` ở mục **Releases**. Muốn thử bản đang phát triển thì mở tab **Actions** của repo này, chọn lần **Build** mới nhất có dấu xanh, rồi tải **Deskmate-Setup** ở mục Artifacts. Bạn cần đăng nhập GitHub.
2. Chạy bộ cài trên **cả PC và laptop**. App chưa có chữ ký số nên Windows có thể cảnh báo: chọn **More info**, rồi **Run anyway**.

## Ghép đôi

1. Trên laptop, mở Deskmate và chọn **Laptop**.
2. Trên PC, mở Deskmate, chọn **PC chính**, rồi chọn tên laptop trong danh sách.
3. Hai máy hiện một mã 6 số. Nếu giống nhau, bấm **Khớp** trên cả hai máy.

Chỉ cần làm một lần. Những lần sau hai máy tự kết nối khi cùng mở Deskmate.

## Nhờ máy kia phát tiếng

Hai máy như nhau: ở mục **Âm thanh** trên máy đang phát nhạc, chọn **Máy kia** hoặc **Cả hai**. Máy kia chỉ cần có loa. Khi chọn **Máy kia**, loa máy này im. Trên PC, phím âm lượng chỉnh luôn tiếng ở máy kia. Mất kết nối hoặc thoát Deskmate thì tiếng tự về lại máy này. Mỗi lúc chỉ một máy gửi tiếng.

Tiếng tới trễ một chút, nên nghe nhạc thì hợp hơn xem phim hay chơi game. Muốn bớt trễ:

- Cắm dây mạng. Có thể cắm cả hai máy vào router, hoặc nối thẳng hai máy bằng một sợi dây. Khi thấy máy đặt là Laptop có dây mạng, PC tự chuyển kết nối sang dây sau vài giây; tiếng ngắt một chút lúc chuyển. Không có dây thì nên dùng Wi-Fi 5 GHz.
- Trên máy phát giùm, chọn **Ưu tiên ít trễ** ở mục **Âm thanh**. Nếu nghe bị rè thì chọn lại **Ưu tiên mượt**.

### Máy không có loa

Windows không phát gì khi máy không có loa nào, nên cũng không có tiếng để gửi. Deskmate sẽ gợi ý cài một loa ảo: bấm **Cài loa ảo**, bấm **Install Driver** trong cửa sổ hiện ra, rồi khởi động lại máy. Muốn gỡ thì bấm **Gỡ loa ảo**, rồi **Remove Driver**. Gỡ Deskmate không gỡ loa ảo.

Loa ảo là [VB-CABLE](https://www.vb-cable.com) của VB-Audio, không phải của Deskmate. Đây là donationware: miễn phí cho cá nhân, và hãng mời bạn ủng hộ nếu thấy hữu ích. Deskmate tải nó từ trang của hãng, không kèm nó trong bộ cài.

## Cập nhật

Deskmate tự xem trên GitHub mỗi ngày có bản mới không, và chỉ cài khi bạn bấm **Cập nhật ngay**. Hãy cập nhật cả hai máy. Có thể tắt việc tự kiểm tra trong mục **Cập nhật**.

## Phím tắt

| Phím | Tác dụng |
|---|---|
| `Ctrl+Alt+F12` | Đưa chuột về PC ngay, dùng khi chuột bị kẹt ở laptop |
| `Ctrl+Alt+F11` | Khóa hoặc mở việc chuyển máy, tiện khi chơi game |

`Ctrl+Alt+Del` và `Win+L` luôn tác động lên PC.

## Cửa sổ quyền admin

Windows không cho app thường điều khiển cửa sổ chạy quyền admin, ví dụ Task Manager. Khi gặp, Deskmate sẽ hỏi bạn có cho nó chạy quyền admin không. Từ chối thì chỉ việc dùng chung chuột, phím tạm dừng khi cửa sổ đó đang mở. Màn hình khóa và hộp thoại xin quyền của Windows trên laptop thì phải dùng bàn phím của laptop.

## Không tìm thấy laptop?

- Hai máy có cùng một mạng Wi-Fi không? Mạng dành cho khách thường không cho các máy thấy nhau.
- Laptop có đang mở Deskmate không?
- Trên PC, thử nhập địa chỉ IP mà Deskmate hiện trên laptop.
- Hai máy phải dùng cùng một phiên bản Deskmate.

## Bảo mật

Mọi thứ gửi giữa hai máy đều được mã hóa, và mỗi máy chỉ nhận kết nối từ máy đã ghép đôi. Deskmate không ghi lại phím bạn gõ. Nó chỉ dùng Internet để hỏi GitHub xem có bản mới không, và để tải bản mới hoặc loa ảo khi bạn bấm.

## Dành cho người phát triển

Cần .NET 10 SDK.

```
dotnet test --project tests/Connector.Tests
dotnet run --project src/Connector.App
```

Trong bản Debug, thêm `--profile <thư mục>` để chạy hai bản trên cùng một máy. GitHub Actions tự chạy test và tạo bộ cài mỗi lần push. Đẩy một tag như `v1.0.0` sẽ tạo một bản phát hành.
