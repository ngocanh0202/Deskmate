# Connector: thiết kế

Trạng thái: người dùng đã duyệt ngày 2026-12-25.
Ký hiệu: **[Bạn]** là điều người dùng đã nói hoặc chọn. **[Đề xuất]** là lựa chọn của người thiết kế, có thể sửa.

**Tên app:** Deskmate ("bạn cùng bàn"), hiện ở mọi nơi người dùng nhìn thấy. Tên trong code vẫn là `Connector`. Chỗ nào trong tài liệu này ghi chữ "Connector" trên giao diện thì hiểu là "Deskmate".

## 1. Mục đích

**[Bạn]** Có một laptop đặt bên trái và một PC bên phải. Muốn dùng chuột, bàn phím của PC cho cả hai máy (rê chuột qua mép trái màn hình PC thì sang laptop), và có thể cho tiếng của PC phát ra loa laptop. Tất cả trong một ứng dụng.

Hai máy vẫn là hai máy riêng. Laptop không phải màn hình mở rộng của PC.

## 2. Phạm vi

**Mục tiêu**
- **[Bạn]** Chuột và bàn phím của PC điều khiển được laptop, chuyển máy bằng cách rê chuột qua mép màn hình.
- **[Bạn]** Có cài đặt chọn nơi phát tiếng của PC, gồm cả loa laptop.
- **[Bạn]** Tự nhận ra thiết bị (chuột, bàn phím, loa) có trên mỗi máy và cho thấy thiết bị nào đang được dùng.
- **[Bạn]** Ứng dụng desktop, giao diện WinUI 3, cài trên cả hai máy.
- **[Đề xuất]** Ghép đôi một lần, sau đó tự kết nối lại.

**Không làm trong bản đầu [Đề xuất]**
- Kéo cửa sổ giữa hai máy, truyền hình ảnh màn hình.
- Copy/paste chung, gửi file.
- Dùng chuột, bàn phím của laptop điều khiển PC; phát tiếng laptop ra loa PC; micro.
- Nhiều hơn hai máy, hệ điều hành ngoài Windows, kết nối qua Internet.
- Điều khiển màn hình khóa và hộp thoại xin quyền UAC trên laptop. Cửa sổ chạy quyền admin thì có hỗ trợ, xem mục 6.

**Coi là thất bại nếu**
- Chuột hoặc phím bị kẹt: mất kết nối mà PC không dùng được chuột, hoặc một phím bị giữ mãi.
- PC bị tắt tiếng sau khi app đóng, lỗi hoặc mất kết nối.
- Người khác trong mạng đọc được phím gõ hoặc điều khiển được laptop.

## 3. Ràng buộc

- **[Bạn]** PC chạy Windows 11. Laptop đã kiểm tra: Lenovo, Windows 11 x64, Wi-Fi 6E, có loa. Giả định PC cũng là x64.
- **[Bạn]** Hai máy dùng chung một mạng Wi-Fi. Đây là trường hợp chính phải chạy tốt; dây mạng cũng dùng được. Khuyên dùng băng tần 5 GHz trở lên.
- Chưa biết PC có thiết bị phát tiếng hay không, xem rủi ro ở mục 7.
- C#/.NET 10, WinUI 3 (Windows App SDK), mặc định chạy với quyền người dùng thường, chỉ nâng quyền khi người dùng đồng ý.

## 4. Các cách đã cân nhắc

| Cách | Được | Mất |
|---|---|---|
| **1. Một app gộp chuột, phím, loa (đã chọn)** | Một nơi cài đặt, dễ mở rộng | Phải làm lại phần chuột, phím |
| 2. Mouse Without Borders và tool loa riêng | Ít việc, phần chuột phím đã ổn định | Hai phần mềm phải cài và chỉnh |

**[Bạn]** chọn cách 1.

## 5. Trải nghiệm

### Lần đầu
1. Mở app trên mỗi máy. App gợi ý sẵn vai trò "PC chính" hoặc "Laptop" (máy có pin được gợi ý là Laptop), người dùng xác nhận hoặc đổi.
2. PC liệt kê laptop tìm thấy trong mạng. Không thấy thì nhập địa chỉ IP (màn hình laptop có hiện).
3. Hai máy cùng hiện một mã 6 số. Người dùng so thấy giống nhau và bấm xác nhận **trên cả hai máy**.

### Cửa sổ trên PC
```
┌─ Connector ─────────────────────────────┐
│ Laptop:  ● Đã kết nối          [Ngắt]   │
│                                         │
│ Chuột và bàn phím             [ Bật ]   │
│ Vị trí laptop: (•) Trái  ( ) Phải       │
│                                         │
│ Tiếng của PC phát ra:                   │
│   (•) Loa PC  ( ) Loa laptop  ( ) Cả hai│
│ Âm lượng trên laptop: ─────●───         │
│                                         │
│ Khởi động cùng Windows        [ Bật ]   │
│ Quên laptop này                         │
└─────────────────────────────────────────┘
```

### Cửa sổ trên laptop
Trạng thái kết nối, tên PC, địa chỉ IP, công tắc "Cho phép điều khiển", "Khởi động cùng Windows", "Quên PC này".

### Nhận diện thiết bị
```
 PC                          Laptop
 ● Chuột      đang dùng      ○ Chuột / touchpad
 ● Bàn phím   đang dùng      ○ Bàn phím
 ○ Loa                       ● Loa        đang dùng
```
- Hiện trong cửa sổ PC, cập nhật khi cắm hoặc rút thiết bị. "Đang dùng" là thiết bị mà Connector đang dùng chung cho cả hai máy.
- **[Đề xuất]** App chỉ nhận diện và gợi ý, không tự đổi nơi phát tiếng khi cắm hay rút thiết bị.
- Máy không có thiết bị phát thì lựa chọn loa tương ứng bị mờ, kèm lý do.
- Giới hạn: màn hình HDMI/DisplayPort có thể được Windows báo là có loa dù không phát ra tiếng, nên app hiện đúng tên thiết bị để người dùng tự nhận ra.

### Hành vi
- Mặc định: laptop bên trái, tiếng ra loa PC, khởi động cùng Windows tắt.
- Đóng cửa sổ thì app thu xuống khay hệ thống. Thoát hẳn từ menu khay.
- Giao diện tiếng Việt, theo chế độ sáng/tối của Windows.
- Dùng control chuẩn và phong cách mặc định của WinUI 3.

## 6. Chuột và bàn phím

- Chuyển sang laptop khi chuột chạm mép ngoài cùng phía laptop của toàn bộ vùng màn hình PC. Vị trí theo chiều dọc được giữ theo tỷ lệ. Quay lại ở mép đối diện của laptop.
- Không chuyển khi đang giữ nút chuột, để không làm hỏng thao tác kéo thả.
- Khi đang ở laptop, chuột và phím chỉ tác động lên laptop, không tác động lên PC.
- `Ctrl+Alt+F12` luôn đưa chuột về PC. `Ctrl+Alt+F11` khóa hoặc mở việc chuyển máy, dùng khi chơi game.
- `Ctrl+Alt+Del` và `Win+L` luôn tác động lên PC vì Windows không cho app chặn. Khi PC khóa, app đưa điều khiển về PC.
- Gửi mã phím vật lý (scan code), nên bộ gõ tiếng Việt và bố cục phím của laptop xử lý chữ. Phải thử với Unikey chạy trên cả hai máy.
- Khi chuyển máy hoặc mất kết nối, mọi phím và nút đang giữ được nhả ở máy vừa rời.
- Laptop không phản hồi trong 2 giây thì PC lấy lại điều khiển.

### Cửa sổ chạy quyền admin
- **[Bạn]** Khi cần quyền admin thì hỏi người dùng có cho phép không.
- Khi app chạy quyền thường mà cửa sổ quyền admin đang được chọn, Windows không cho app nhận hoặc gửi chuột, phím vào cửa sổ đó. App nhận ra tình huống này, đưa điều khiển về PC nếu cần và hiện thông báo: "Cửa sổ này chạy quyền admin. Cho phép Connector chạy quyền admin?" với các nút **Cho phép**, **Để sau**, **Không hỏi lại**.
- Chọn "Cho phép" thì Windows hiện hộp thoại UAC, rồi app khởi động lại với quyền admin và tự kết nối lại. Từ chối thì app chạy tiếp như thường.
- Mỗi máy hỏi và lưu lựa chọn riêng. Đổi lại được trong cài đặt.
- **[Đề xuất]** Nếu đã cho phép và có bật khởi động cùng Windows, app dùng Task Scheduler với quyền cao nhất để không hỏi lại mỗi lần mở máy. App phải nằm trong thư mục chỉ admin ghi được (Program Files), để phần mềm khác không thay file của app nhằm chiếm quyền.

**Kỹ thuật:** PC dùng hook chuột và bàn phím mức thấp trên một luồng riêng, không làm I/O trong hook, và bỏ qua sự kiện do phần mềm tạo ra. Laptop dùng `SendInput`; chuột đặt theo tọa độ tuyệt đối để không bị tăng tốc hai lần. App nhận biết DPI theo từng màn hình.

## 7. Âm thanh

- PC thu toàn bộ tiếng đang phát ở thiết bị mặc định bằng WASAPI loopback, laptop phát ra thiết bị mặc định của nó.
- "Loa laptop": PC im, laptop phát. "Cả hai": cả hai cùng phát, chấp nhận lệch nhau một chút.
- PCM 48 kHz, stereo, 16 bit, gói 5 ms (khoảng 1,5 Mbps). Không nén, vì Wi-Fi trong nhà đủ băng thông.
- Laptop có bộ đệm để chống giật và tự chỉnh sai lệch đồng hồ giữa hai máy. Bộ đệm tự tăng giảm theo độ ổn định của mạng. Mục tiêu trễ dưới 150 ms qua Wi-Fi 5 GHz và dưới 100 ms qua dây mạng. Gói bị mất được che bằng cách nội suy ngắn thay vì để tiếng lách tách.
- Tự theo khi thiết bị mặc định trên một trong hai máy thay đổi.
- Mất kết nối, thoát app hoặc đổi cài đặt: trả trạng thái tắt tiếng của PC về như trước. Một tiến trình phụ nhỏ theo dõi app và bật lại tiếng ngay nếu app bị tắt đột ngột. Trạng thái cũ cũng được lưu ra đĩa để khôi phục ở lần mở sau, phòng khi cả hai tiến trình cùng tắt.
- **[Đề xuất]** Ở chế độ "Loa laptop", phím tăng, giảm và tắt tiếng của PC chỉnh tiếng của Connector trên laptop, và loa PC vẫn im. Thanh "Âm lượng trên laptop" chỉnh cùng giá trị đó, không đổi âm lượng hệ thống của laptop.

**Rủi ro phải thử đầu tiên:** tắt tiếng thiết bị phát của PC có làm loopback mất tiếng theo không; điều này có thể tùy driver. Nếu có, hoặc nếu PC không có thiết bị phát nào, cần driver âm thanh ảo. Khi đó dừng lại và hỏi người dùng trước khi thêm driver.

## 8. Mạng và bảo mật

- Tìm máy bằng UDP broadcast, có nhập IP dự phòng.
- Điều khiển và phím đi qua một kết nối TCP có TLS, tắt Nagle. Mỗi máy có chứng chỉ tự ký, khóa riêng được bảo vệ bằng DPAPI.
- Mã 6 số được tính từ chứng chỉ của cả hai máy và số ngẫu nhiên đã cam kết trước, để kẻ đứng giữa không dò được mã trùng. Sau khi xác nhận, mỗi máy chỉ chấp nhận đúng chứng chỉ đã ghép.
- Âm thanh đi qua UDP, mã hóa AES-GCM bằng khóa mới cho mỗi phiên, trao qua kết nối TLS.
- Không ghi phím gõ vào log.
- Lần đầu Windows sẽ hỏi quyền tường lửa. Nếu bị chặn, app hiện hướng dẫn.
- Hai máy khác phiên bản giao thức thì báo cần cập nhật, không kết nối.

## 9. Cấu trúc

- `Connector.Core`: giao thức, trạng thái chuyển máy, tính tọa độ, bộ đệm âm thanh, cài đặt. Không phụ thuộc giao diện, có unit test.
- `Connector.Platform`: hook, `SendInput`, WASAPI, mạng, tắt tiếng.
- `Connector.App`: giao diện WinUI 3, khay hệ thống.
- `Connector.Tests`.

## 10. Thứ tự làm

1. Thử nhanh rủi ro âm thanh ở mục 7.
2. Kết nối, ghép đôi, giao diện khung.
3. Chuột và bàn phím.
4. Âm thanh.
5. Khay hệ thống, tự khởi động, đóng gói một bản dùng chung cho hai máy.

## 11. Kiểm tra trên hai máy thật

- Chuyển qua lại 50 lần, không kẹt phím hay chuột.
- Rút mạng khi đang điều khiển laptop: PC dùng lại được trong khoảng 2 giây.
- Gõ tiếng Việt trên laptop bằng bàn phím PC, đúng dấu.
- Phát nhạc 30 phút ra loa laptop, cả hai máy dùng cùng Wi-Fi 5 GHz, không giật và độ trễ không tăng dần.
- Tắt app bằng Task Manager khi đang phát ra laptop: PC có tiếng lại trong vài giây, không cần mở lại app.
- Bấm phím âm lượng của PC ở chế độ "Loa laptop": tiếng trên laptop thay đổi, loa PC vẫn im.
- Mở Task Manager trên từng máy: app hỏi quyền; đồng ý thì điều khiển được, từ chối thì PC vẫn dùng bình thường.
- Hai máy khác độ phân giải và tỷ lệ phóng: chuột tới được mọi góc.

## 12. Để người làm quyết định

Định dạng gói tin, thư viện âm thanh và khay hệ thống, cổng mạng, kích thước bộ đệm, cách đóng gói (ưu tiên không bắt cài thêm runtime), chi tiết bố cục giao diện.

## Bổ sung: tiếng hai chiều và loa ảo (sau v0.2.2)

Phần này thay các chỗ nói về tiếng ở trên khi hai bên khác nhau.

- **[Bạn]** Phần tiếng không phân biệt laptop hay PC. Máy nào cũng nhờ được máy kia phát, miễn là máy kia có loa.
- **[Bạn]** PC đang dùng không có loa. App gợi ý cài loa ảo VB-CABLE, và cho cài, gỡ tùy ý.
- **[Đề xuất]** Mỗi lúc một máy gửi, để tiếng không lặp vòng. Lựa chọn sau thắng; nếu cả hai cùng chọn lúc chưa kết nối thì PC gửi.
- **[Đề xuất]** Loa ảo không tính là loa: máy chỉ có loa ảo thì máy kia không gửi tiếng sang được.
- **[Đề xuất]** Không kèm VB-CABLE và không cài ngầm, vì giấy phép trong gói không cho tích hợp vào bộ cài khác. App tải từ trang của hãng, so SHA-256 với gói đã kiểm tra, rồi mở cửa sổ cài của hãng.
- Phiên bản giao thức tăng lên 2, nên hai máy phải cùng cập nhật.
- Giới hạn: khi laptop gửi tiếng sang PC, phím âm lượng của laptop không chỉnh tiếng ở PC; dùng thanh trượt trong app.

## Bổ sung: dây mạng, ít trễ, một con trỏ (sau v0.3.1)

- **[Bạn]** Tự chuyển sang dây mạng khi có, và có lựa chọn ưu tiên ít trễ.
- **[Bạn]** Chỉ nên thấy con trỏ ở một máy.
- **[Đề xuất]** PC hỏi laptop các địa chỉ đang cắm dây (gói `DESKMATE?2`, bản cũ bỏ qua), rồi kết nối tới đó với cùng chứng chỉ đã ghép đôi. Không đổi phiên bản giao thức.
- **[Đề xuất]** Lựa chọn ít trễ nằm ở máy phát. Bộ đệm bắt đầu ở 30 ms thay vì 60 ms, tối đa 60 ms thay vì 120 ms.
- **[Đề xuất]** Không ẩn con trỏ của Windows, mà đưa nó vào mép phải màn hình. App có bị tắt đột ngột thì chuột vẫn bình thường. Lúc mới kết nối, laptop chỉ làm vậy nếu 10 giây qua không ai dùng.

## Bổ sung: máy chính và máy phụ (sau v0.3.1)

- **[Bạn]** App chỉ để hai máy dùng phụ kiện của nhau, nên không gọi là "PC chính" và "Laptop" nữa mà là "máy chính" và "máy phụ". Loại máy không ảnh hưởng gì; app cũng không gợi ý vai trò theo pin nữa. Trong code vẫn giữ tên `Pc` và `Laptop`.

## Bổ sung: máy phụ thứ hai (sau v0.4.0)

- **[Bạn]** Có thể thêm một máy phụ nữa; mặc định vẫn là hai máy.
- **[Đề xuất]** Máy thứ hai luôn ở phía đối diện máy thứ nhất. Hai máy phụ không nối trực tiếp với nhau.
- **[Đề xuất]** Tiếng của máy chính chỉ gửi tới một máy phụ do người dùng chọn. Trong cả ba máy, mỗi lúc một máy gửi; máy chính bảo các máy khác dừng.
- **[Đề xuất]** Quên máy thứ nhất thì máy thứ hai thế chỗ, nhưng vẫn ở đúng bên cũ.
- Không đổi giao thức: chỉ máy chính cần bản mới.

## Bổ sung: clipboard, tab trình duyệt, micro (v0.5.1)

Giao thức lên phiên bản 3, nên mọi máy phải cập nhật cùng nhau. Micro dùng thêm cổng UDP 47803 ở máy nhận.

**Clipboard.** Chữ và ảnh. Gửi thành nhiều phần nhỏ xen giữa các tin khác, để chuột không bị khựng. Tối đa 128 MB trước khi nén. Máy chính chuyển tiếp giữa hai máy phụ.

**Tab trình duyệt.** Tìm tab và địa chỉ trang qua UI Automation, nên không cần cài tiện ích vào trình duyệt. Khi tab bị kéo quá mép 200 px mà chỉ có nút chuột trái đang giữ, Deskmate gửi Esc rồi nhả nút: trình duyệt trả tab về cửa sổ cũ. Máy kia mở trang và báo lại, lúc đó tab mới bị đóng. Không chắc là tab nào thì không đóng. Bên nhận chỉ mở địa chỉ http và https. Khi Deskmate có quyền admin, trình duyệt vẫn được mở với quyền thường.

**Micro.** Máy có micro gửi, máy kia phát vào một cáp ảo để phần mềm khác thu lại. Micro chỉ mở sau khi máy kia trả lời là nhận được. Cáp đang là loa mặc định thì không dùng được, vì tiếng của máy đó sẽ lẫn vào micro.

**Tự cài đặt micro (v0.5.3).** Khi micro của máy kia đang vào, cáp ảo là micro mặc định của Windows; dừng thì trả lại như cũ. Micro cũ được ghi xuống đĩa trước khi đổi, để tiến trình canh hoặc lần mở sau trả lại nếu app bị tắt đột ngột. Người dùng tự chọn micro khác trong lúc đó thì giữ lựa chọn của họ. Sau khi cài cáp, loa mặc định cũng được trả về như trước khi cài. Hai cáp cùng bận chỉ vì một cáp dùng cho cuộc gọi thì cuộc gọi chuyển sang chung loa chính. Windows không có cách chính thức để đổi thiết bị mặc định, nên khi không đổi được thì app chỉ tên micro cần chọn.

Cáp thứ hai đã xem xét:

- Hi-Fi Cable: driver cũ, chữ ký không phải của Microsoft; bộ cài bị kẹt khi thử.
- Virtual-Audio-Driver (mã nguồn mở): driver không có chữ ký của Microsoft, phải hạ bảo mật của Windows.
- VAC Lite: driver có chữ ký của Microsoft, không phải khởi động lại khi thử, chỉ được dùng ở nhà. Đã chọn.
