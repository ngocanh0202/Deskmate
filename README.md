<p align="center"><img src="docs/images/icon.png" width="128" alt="Biểu tượng Deskmate: laptop đứng cạnh màn hình PC"></p>

# Deskmate

Cho hai máy Windows đặt cạnh nhau dùng chung chuột, bàn phím và loa. Rê chuột qua mép màn hình là sang máy bên cạnh, rê ngược lại là về. Con trỏ ở máy không dùng tới tự nép vào mép phải màn hình. Hai máy vẫn là hai máy riêng, chỉ cần cùng một mạng Wi-Fi hoặc mạng dây.

> Đang phát triển.

## Cài đặt

Cần Windows 11 (64-bit) trên cả hai máy.

1. Tải `Deskmate-Setup.exe` ở mục **Releases**. Muốn thử bản đang phát triển thì mở tab **Actions** của repo này, chọn lần **Build** mới nhất có dấu xanh, rồi tải **Deskmate-Setup** ở mục Artifacts. Bạn cần đăng nhập GitHub.
2. Chạy bộ cài trên **cả hai máy**. App chưa có chữ ký số nên Windows có thể cảnh báo: chọn **More info**, rồi **Run anyway**.

## Ghép đôi

Máy cắm chuột và bàn phím bạn muốn dùng chung là **máy chính**, máy kia là **máy phụ**. PC hay laptop làm vai nào cũng được.

1. Trên máy phụ, mở Deskmate và chọn **Máy phụ**.
2. Trên máy chính, mở Deskmate, chọn **Máy chính**, rồi chọn tên máy phụ trong danh sách.
3. Hai máy hiện một mã 6 số. Nếu giống nhau, bấm **Khớp** trên cả hai máy.

Chỉ cần làm một lần. Những lần sau hai máy tự kết nối khi cùng mở Deskmate.

### Thêm máy phụ thứ hai

Mặc định là hai máy. Muốn dùng ba máy thì trên máy chính bấm **Thêm máy phụ** rồi ghép đôi như trên. Một máy phụ ở bên trái, một máy ở bên phải: rê chuột qua mép nào thì sang máy bên đó. Ở mục **Âm thanh**, bạn chọn máy phụ nào phát giùm. Hai máy phụ không điều khiển hay phát tiếng cho nhau.

## Nhờ máy kia phát tiếng

Hai máy như nhau: ở mục **Âm thanh** trên máy đang phát nhạc, chọn **Máy kia** hoặc **Cả hai**. Máy kia chỉ cần có loa. Khi chọn **Máy kia**, loa máy này im. Trên máy chính, phím âm lượng chỉnh luôn tiếng ở máy kia. Mất kết nối hoặc thoát Deskmate thì tiếng tự về lại máy này. Mỗi lúc chỉ một máy gửi tiếng.

Tiếng tới trễ một chút, nên nghe nhạc thì hợp hơn xem phim hay chơi game. Muốn bớt trễ:

- Cắm dây mạng. Có thể cắm cả hai máy vào router, hoặc nối thẳng hai máy bằng một sợi dây. Khi thấy máy phụ có dây mạng, máy chính tự chuyển kết nối sang dây sau vài giây; tiếng ngắt một chút lúc chuyển. Không có dây thì nên dùng Wi-Fi 5 GHz.
- Trên máy phát giùm, chọn **Ưu tiên ít trễ** ở mục **Âm thanh**. Nếu nghe bị rè thì chọn lại **Ưu tiên mượt**.

### Máy không có loa

Windows không phát gì khi máy không có loa nào, nên cũng không có tiếng để gửi. Deskmate sẽ gợi ý cài một loa ảo: bấm **Cài loa ảo**, bấm **Install Driver** trong cửa sổ hiện ra, rồi khởi động lại máy. Muốn gỡ thì bấm **Gỡ loa ảo**, rồi **Remove Driver**. Gỡ Deskmate không gỡ loa ảo.

Loa ảo là [VB-CABLE](https://www.vb-cable.com) của VB-Audio, không phải của Deskmate. Đây là donationware: miễn phí cho cá nhân, và hãng mời bạn ủng hộ nếu thấy hữu ích. Deskmate tải nó từ trang của hãng, không kèm nó trong bộ cài.

## Cập nhật

Deskmate tự xem trên GitHub mỗi ngày có bản mới không, và chỉ cài khi bạn bấm **Cập nhật ngay**. Hãy cập nhật cả hai máy. Có thể tắt việc tự kiểm tra trong mục **Cập nhật**.

## Phím tắt

| Phím | Tác dụng |
|---|---|
| `Ctrl+Alt+F12` | Đưa chuột về máy chính ngay, dùng khi chuột bị kẹt ở máy phụ |
| `Ctrl+Alt+F11` | Khóa hoặc mở việc chuyển máy, tiện khi chơi game |

`Ctrl+Alt+Del` và `Win+L` luôn tác động lên máy chính.

## Cửa sổ quyền admin

Windows không cho app thường điều khiển cửa sổ chạy quyền admin, ví dụ Task Manager. Khi gặp, Deskmate sẽ hỏi bạn có cho nó chạy quyền admin không. Từ chối thì chỉ việc dùng chung chuột, phím tạm dừng khi cửa sổ đó đang mở. Màn hình khóa và hộp thoại xin quyền của Windows trên máy phụ thì phải dùng bàn phím của máy phụ.

## Không tìm thấy máy phụ?

- Hai máy có cùng một mạng Wi-Fi không? Mạng dành cho khách thường không cho các máy thấy nhau.
- Máy phụ có đang mở Deskmate không?
- Trên máy chính, thử nhập địa chỉ IP mà Deskmate hiện trên máy phụ.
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
