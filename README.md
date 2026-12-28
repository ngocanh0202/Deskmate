<p align="center"><img src="docs/images/icon.png" width="128" alt="Biểu tượng Deskmate: laptop đứng cạnh màn hình PC"></p>

# Deskmate

Cho hai máy Windows đặt cạnh nhau dùng chung chuột, bàn phím và loa, hoặc dùng máy bên cạnh làm màn hình thứ hai. Rê chuột qua mép màn hình là sang máy bên cạnh, rê ngược lại là về. Cũng có thể điều khiển máy phụ từ xa, kể cả khi khác mạng. Con trỏ ở máy không dùng tới tự nép vào mép phải màn hình. Bình thường hai máy vẫn là hai máy riêng, chỉ cần cùng một mạng Wi-Fi hoặc mạng dây.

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

Đóng cửa sổ bằng nút **X** thì Deskmate vẫn chạy ở khay, cạnh đồng hồ, và vẫn giữ kết nối. Muốn tắt hẳn, bấm chuột phải vào biểu tượng ở khay rồi chọn **Thoát**: hai máy ngắt kết nối cho tới khi mở lại. Bật **Khởi động cùng Windows** trên cả hai máy thì không phải tự mở nữa.

### Chọn chỗ của từng máy

Trên máy chính, mục **Chuột và bàn phím** có một sơ đồ các máy. Kéo ô của máy phụ tới đúng phía nó đứng trên bàn: trái, phải, trên hoặc dưới. Cũng có thể chọn ô rồi bấm phím mũi tên. Rê chuột qua mép nào thì sang máy ở phía đó.

- Ở mép trên và mép dưới, đẩy giữ thêm một chút mới sang, để không sang nhầm khi bấm tab hay thanh tác vụ.
- Mỗi phía một máy. Kéo vào chỗ đã có máy thì hai máy đổi chỗ.
- Từ máy phụ này sang máy phụ kia thì đi qua máy chính.

### Thêm máy phụ thứ hai

Mặc định là hai máy. Muốn dùng ba máy thì trên máy chính bấm **Thêm máy phụ** rồi ghép đôi như trên. Ở mục **Âm thanh**, bạn chọn máy phụ nào phát giùm. Hai máy phụ không điều khiển hay phát tiếng cho nhau.

## Nhờ máy kia phát tiếng

Hai máy như nhau: ở mục **Âm thanh** trên máy đang phát nhạc, chọn **tên máy kia** hoặc **Cả hai máy**. Máy kia cần có loa hoặc tai nghe đang kết nối. Khi chọn tên máy kia, loa máy này im. Trên máy chính, phím âm lượng chỉnh luôn tiếng ở máy kia. Mất kết nối hoặc thoát Deskmate thì tiếng tự về lại máy này. Máy chính và máy phụ không gửi tiếng cho nhau cùng lúc: máy nào chọn sau thì máy đó gửi. Nếu có hai máy phụ thì cả hai cùng gửi về máy chính được.

### Nghe mọi máy bằng một tai nghe

1. Kết nối tai nghe (Bluetooth hay có dây) với máy chính, và chọn nó làm thiết bị phát trong Windows.
2. Trên từng máy phụ, ở mục **Âm thanh**, chọn **tên máy chính**. Deskmate nhớ lựa chọn này.

Tai nghe phát tiếng của máy chính cùng tiếng các máy phụ, còn loa máy phụ im. Khi ngắt tai nghe, tiếng chuyển sang thiết bị phát tiếp theo mà Windows chọn trên máy chính. Tai nghe Bluetooth làm tiếng trễ hơn. Điện thoại Android chỉ làm loa, không gửi tiếng.

### Bớt trễ

Tiếng tới trễ một chút, nên nghe nhạc thì hợp hơn xem phim hay chơi game. Muốn bớt trễ:

- Cắm dây mạng. Có thể cắm cả hai máy vào router, hoặc nối thẳng hai máy bằng một sợi dây. Khi thấy máy phụ có dây mạng, máy chính tự chuyển kết nối sang dây sau vài giây; tiếng ngắt một chút lúc chuyển. Không có dây thì nên dùng Wi-Fi 5 GHz.
- Trên máy phát giùm, chọn **Ưu tiên ít trễ** ở mục **Âm thanh**. Nếu nghe bị rè thì chọn lại **Ưu tiên mượt**.

### Máy không có loa

Windows không phát gì khi máy không có loa nào, nên cũng không có tiếng để gửi. Deskmate sẽ gợi ý cài một loa ảo: bấm **Cài loa ảo**, bấm **Install Driver** trong cửa sổ hiện ra, rồi khởi động lại máy. Muốn gỡ thì bấm **Gỡ loa ảo**, rồi **Remove Driver**. Gỡ Deskmate không gỡ loa ảo.

Loa ảo là [VB-CABLE](https://www.vb-cable.com) của VB-Audio, không phải của Deskmate. Đây là donationware: miễn phí cho cá nhân, và hãng mời bạn ủng hộ nếu thấy hữu ích. Deskmate tải nó từ trang của hãng, không kèm nó trong bộ cài.

### Phát tiếng PC ra điện thoại Android

Cần Android 10 trở lên, và điện thoại dùng chung mạng với PC.

1. Trên điện thoại, tải `Deskmate.apk` ở mục **Releases** rồi mở nó. Android sẽ hỏi có cho cài ứng dụng từ nguồn này không, vì app không ở trên Google Play.
2. Mở Deskmate trên điện thoại. Trên PC, chọn **Máy chính**, hoặc bấm **Thêm máy phụ** nếu đã ghép với laptop, rồi chọn tên điện thoại.
3. So mã 6 số rồi bấm **Khớp** trên cả hai.
4. Trên PC, ở mục **Âm thanh**, chọn **tên điện thoại**. Nếu có hai máy phụ thì chọn điện thoại ở dòng **Gửi sang máy phụ nào?**

Tắt màn hình điện thoại vẫn nghe được. Khi có cuộc gọi hoặc bạn mở nhạc trên điện thoại, tiếng PC tự nhường. Muốn dừng thì bấm **Dừng** trong thông báo của Deskmate.

- Điện thoại chỉ làm loa. Chuột, bàn phím, sao chép và màn hình thứ hai không dùng được với nó.
- Điện thoại chiếm một trong hai chỗ máy phụ của PC.
- Sau khi khởi động lại điện thoại, hãy mở lại Deskmate.
- Nếu tiếng ngắt khi tắt màn hình, mở **Cài đặt** trong Deskmate (bánh răng) và chọn **Chạy khi tắt màn hình** để bỏ giới hạn pin. Một số hãng tự tắt ứng dụng chạy nền.
- Dùng thêm tai nghe hay loa Bluetooth với điện thoại thì tiếng trễ hơn.

## Dùng micro của máy kia

Ví dụ: PC không có micro, bạn muốn nói vào laptop khi gọi Discord trên PC.

1. Trên laptop, ở mục **Micro**, bật **Cho … dùng micro của máy này** (chỗ … là tên PC).
2. Nếu PC cần cáp ảo thì Deskmate trên PC sẽ hỏi để cài. Chỉ phải cài một lần.
3. Trong Discord trên PC, để thiết bị đầu vào là **Default**. Deskmate tự đặt micro của laptop làm micro mặc định của Windows, và trả lại như cũ khi bạn tắt hoặc mất kết nối.

Khi nói vào laptop, vạch âm lượng ở mục **Micro** phải nhảy ở cả hai máy. Nếu có gì cần xử lý, góc trên của mục ghi **Cần xử lý**, kèm một nút mở đúng chỗ để sửa.

Deskmate tự chọn micro: nó dùng micro bạn đã chọn trong Windows, bỏ qua micro ảo, và chuyển sang micro khác nếu micro đó không mở được. Muốn tự chọn thì mở **Nâng cao**. Micro để âm lượng dưới 50 được tăng lên 80 trong lúc chia sẻ, rồi trả lại như cũ khi tắt. Nếu bạn tự chỉnh âm lượng trong lúc đó, Deskmate giữ mức của bạn và không chỉnh micro đó nữa. Máy không có micro thì không bật chia sẻ được.

Nút **Thử micro** thu 5 giây rồi phát lại, và cho biết tiếng bị kẹt ở đâu. Bấm ở PC thì thử cả đường đi từ laptop sang, đúng như Discord nhận được. Bấm ở laptop thì thử riêng micro của laptop.

Micro chỉ mở khi bạn bật mục này và máy kia đã sẵn sàng nhận. Mặc định là tắt.

PC có loa thật thì chỉ cần VB-CABLE. PC đang dùng VB-CABLE làm loa ảo thì cần thêm một cáp nữa: Deskmate gợi ý [Virtual Audio Cable Lite](https://vac.muzychenko.net/en/) của Eugene Muzychenko, miễn phí nhưng chỉ được dùng ở nhà, không dùng cho công việc kiếm tiền. Trong cửa sổ cài, bấm **Yes**, **I accept**, **Install**; khi nó hỏi về thiết bị mặc định thì bấm **No**.

## Dùng máy phụ làm màn hình thứ hai

Kéo cửa sổ của máy chính sang máy phụ như sang một màn hình gắn thêm.

1. Trên máy chính, ở mục **Màn hình thứ hai**, chọn **Màn hình thứ hai**.
2. Lần đầu, Deskmate hỏi để cài trình điều khiển màn hình ảo, rồi Windows hỏi quyền admin. Chỉ phải cài một lần, không cần khởi động lại.
3. Máy phụ hiện màn hình mới, toàn màn hình. Nó nằm ở phía bạn đã đặt máy phụ trong sơ đồ.

Muốn dùng lại máy phụ như một máy riêng, bấm `Esc` trên bàn phím của nó, hoặc chọn **Máy riêng** trên máy chính. Các cửa sổ đang ở đó tự về máy chính. Mất kết nối vài giây cũng vậy.

- Hình tới trễ một chút, nên hợp để đọc, chat, xem tài liệu hơn là chơi game. Nên cắm dây mạng hoặc dùng Wi-Fi 5 GHz.
- Khi có hai máy phụ, máy phụ thứ nhất làm màn hình, máy còn lại vẫn là máy riêng.
- Loa và micro vẫn dùng chung như trước.

Trình điều khiển là [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver), mã nguồn mở, giấy phép MIT, không phải của Deskmate. Deskmate tải nó từ trang của dự án và chỉ cài đúng bản đã kiểm tra. Gỡ bằng nút **Gỡ trình điều khiển màn hình ảo**; gỡ Deskmate cũng gỡ nó.

## Điều khiển máy phụ từ xa

Xem màn hình máy phụ trong một cửa sổ trên máy chính, và dùng chuột, bàn phím với nó. Chỉ đi từ máy chính sang máy phụ, và máy phụ phải là máy Windows.

1. Trên máy phụ, ở mục **Điều khiển từ xa**, bật **Cho phép điều khiển từ xa**. Mặc định là tắt.
2. Trên máy chính, ở mục cùng tên, bấm **Điều khiển từ xa**.

Khi cửa sổ đó đang được chọn, mọi phím sang máy phụ, kể cả `Alt+Tab` và phím Windows. Bấm chuột ra ngoài cửa sổ thì phím về lại máy chính. Trên máy phụ, một thanh nhỏ báo đang bị điều khiển; bấm **Dừng** ở đó là ngắt ngay.

### Khi hai máy khác mạng

Trên máy phụ, bật thêm **Qua Internet**. Deskmate kiểm tra máy đã có chương trình tạo link chưa, chưa có thì hỏi để cài, rồi bật nó và hiện link. Máy chính tự nhận link nếu hai máy đang kết nối; nếu không thì bạn gửi link rồi dán vào máy chính. Chọn một trong hai:

| | [Cloudflare](docs/cloudflare.md) | [ngrok](docs/ngrok.md) |
|---|---|---|
| Tài khoản | Không cần | Cần, có bản miễn phí |
| Link | Đổi mỗi lần bật lại | Cố định |
| Dung lượng miễn phí | Không ghi giới hạn | 1 GB mỗi tháng |

Bấm vào tên để xem hướng dẫn từng bước. Link chỉ mở được bằng Deskmate trên máy chính đã ghép đôi, không mở được bằng trình duyệt.

- Hai máy phải ghép đôi một lần khi còn cùng mạng.
- Không thấy được màn hình khóa và hộp thoại xin quyền admin của máy phụ, và chưa xem được màn hình để dọc.
- Chỉ thấy màn hình chính của máy phụ. Chưa có tiếng, và chưa chuyển được clipboard khi khác mạng.
- Qua Internet thì trễ hơn cùng Wi-Fi.

## Sao chép ở máy này, dán ở máy kia

Chữ, ảnh và file bạn sao chép ở một máy dán được ở máy kia. Nội dung mà trình quản lý mật khẩu đánh dấu riêng tư thì không được gửi. Tắt được ở mục **Sao chép và dán**.

Để chuyển file hoặc thư mục từ laptop sang PC (chiều ngược lại cũng vậy):

1. Trên laptop, chọn file trong File Explorer rồi bấm `Ctrl+C`.
2. Trên PC, mở thư mục muốn chép vào rồi bấm `Ctrl+V`. Windows hiện tiến độ, và hỏi nếu đã có file trùng tên.

- File chỉ được gửi khi bạn dán, nên hãy giữ hai máy kết nối cho tới khi chép xong. Mất kết nối giữa chừng thì phải dán lại từ đầu.
- File gốc luôn còn nguyên, kể cả khi bạn bấm `Ctrl+X`.
- Dán được vào File Explorer. Một số phần mềm khác chỉ nhận file có sẵn trên máy: hãy dán vào một thư mục trước.
- Mỗi lần tối đa 100.000 file và thư mục. Thư mục quá sâu, có đường dẫn dài hơn 259 ký tự, thì hãy nén lại trước.
- Chưa gửi được khi hai máy khác mạng, giữa hai máy phụ, hoặc với điện thoại.

## Kéo tab trình duyệt sang máy kia

Dùng chuột của máy chính kéo một tab tới mép màn hình rồi đẩy thêm một chút. Trang mở ở máy kia, rồi tab ở máy này đóng lại. Kéo ngược về cũng được.

- Dùng được với Edge, Chrome, Firefox, Brave, Opera và Vivaldi. Máy kia không có trình duyệt cùng loại thì trang mở bằng trình duyệt mặc định.
- Trang được tải lại: chữ đang gõ dở sẽ mất, và có thể phải đăng nhập ở máy kia.
- Không áp dụng cho cửa sổ ẩn danh và những trang không phải trang web, như trang cài đặt của trình duyệt.
- Nếu trang không mở được ở máy kia, tab ở máy này vẫn còn.

## Cập nhật

Deskmate tự xem trên GitHub mỗi ngày có bản mới không, và chỉ cài khi bạn bấm **Cập nhật ngay**. Hãy cập nhật mọi máy, kể cả điện thoại: các bản khác nhau có thể không kết nối được với nhau. Có thể tắt việc tự kiểm tra trong mục **Cập nhật**. Trên Android, bấm **Cập nhật** trong app; Android sẽ hỏi bạn trước khi cài. Riêng bản 0.7.0 chưa có nút này, phải tải `Deskmate.apk` mới rồi cài đè.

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

Mọi thứ gửi giữa hai máy đều được mã hóa, và mỗi máy chỉ nhận kết nối từ máy đã ghép đôi. Deskmate không ghi lại phím bạn gõ. Nó chỉ dùng Internet để hỏi GitHub xem có bản mới không, và để tải bản mới, cáp ảo hoặc trình điều khiển màn hình khi bạn bấm. Khi bạn bật điều khiển từ xa qua Internet, dữ liệu đi qua Cloudflare hoặc ngrok, nhưng họ không đọc được nội dung. Nếu Windows không tìm ra địa chỉ của link, Deskmate hỏi thêm máy chủ 1.1.1.1 của Cloudflare.

## Dành cho người phát triển

Cần .NET 10 SDK.

```
dotnet test --project tests/Connector.Tests
dotnet run --project src/Connector.App
```

Trong bản Debug, thêm `--profile <thư mục>` để chạy hai bản trên cùng một máy. App Android nằm ở `src/Connector.Android`, cần `dotnet workload install android`. GitHub Actions tự chạy test, thử trên Android ảo, rồi tạo bộ cài và APK mỗi lần push. Đẩy một tag như `v1.0.0` sẽ tạo một bản phát hành.
