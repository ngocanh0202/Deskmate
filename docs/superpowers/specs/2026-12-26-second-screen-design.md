# Màn hình thứ hai: thiết kế

Người dùng duyệt ngày 26/12/2026.

## Mục đích

Laptop đặt cạnh PC trở thành màn hình mở rộng của PC: kéo cửa sổ từ PC sang, dùng chuột và bàn phím của PC trên cả hai. Đây là chế độ thứ hai; chế độ hai máy riêng vẫn là mặc định và không đổi.

## Phạm vi

Có: một máy phụ (máy phụ thứ nhất), hình có con trỏ, bật tắt trong app, cài và gỡ trình điều khiển trong app, loa và mic dùng cùng lúc.

Không có ở bản đầu: chuột, bàn phím hay cảm ứng của laptop điều khiển PC; HDR; hai máy phụ cùng làm màn hình; xoay dọc.

Không được để xảy ra: cửa sổ kẹt trên một màn hình không ai thấy.

## Các cách đã cân nhắc

| Cách | Được | Mất |
|---|---|---|
| **Màn hình ảo + H.264** (đã chọn) | Chữ lẫn video, tốn ít mạng | Nhiều việc nhất, chữ màu nhỏ hơi nhòe khi chuyển động |
| Màn hình ảo + gửi ảnh vùng thay đổi | Dễ, chữ nét | Video và cuộn trang giật |
| `Win+K` (Miracast) của Windows | Không cần trình điều khiển | Cần Wi-Fi hỗ trợ, không chỉnh được |

Trình điều khiển: Virtual Display Driver 26.12.3 (MIT, SignPath Foundation ký, chạy ngoài nhân). Parsec bị loại vì không rõ quyền phân phối. Tự viết bị loại vì cần chữ ký.

## Trải nghiệm

- Trang máy chính có mục "Màn hình thứ hai": chọn "Máy phụ đang là" *Máy riêng* hoặc *Màn hình thứ hai*, một dòng trạng thái, nút cài hoặc gỡ trình điều khiển.
- Chọn *Màn hình thứ hai* khi chưa có trình điều khiển: hỏi, nói rõ đây là của ai, rồi Windows hỏi quyền admin. Nói không thì vẫn là *Máy riêng*.
- Máy phụ hiện toàn màn hình. Di chuột của máy phụ thì hiện nút "Thoát"; `Esc` cũng thoát. Thoát ở máy phụ thì máy chính trở về *Máy riêng*.
- Mất kết nối: máy phụ đóng hình, máy chính bỏ màn hình ảo, Windows đưa cửa sổ về. Kết nối lại thì tự hiện lại.
- Máy phụ tắt "Cho phép máy chính điều khiển" thì từ chối, máy chính nói rõ.
- Trong chế độ này chuột không nhảy sang máy phụ thứ nhất nữa; máy phụ thứ hai không đổi.

## Kỹ thuật

- **Cài:** app tải gói đã ghi sẵn mã, bản admin của chính app (`--display-setup`) kiểm tra lại, giải nén vào nơi chỉ admin ghi được rồi cài. Chứng thư của SignPath chỉ được tin trong lúc cài, trừ khi máy đã tin từ trước. Cấu hình ở `%ProgramFiles%\Deskmate display`, không ở `C:\VirtualDisplayDriver` ai cũng ghi được. Không cài đè lên bản do chương trình khác cài.
- **Không dùng kênh lệnh của trình điều khiển:** nó mở cho mọi chương trình. Độ phân giải ghi sẵn trong cấu hình; bật tắt bằng cách gắn hay bỏ màn hình khỏi desktop của Windows, không cần admin.
- **Độ phân giải:** của màn hình chính trên máy phụ nếu có trong danh sách; không thì cỡ lớn nhất vừa trong đó, hiện giữa viền đen.
- **Hình:** DXGI desktop duplication, con trỏ vẽ sẵn trong hình. H.264 qua Media Foundation: bộ nén của card trước, hỏng thì bộ nén của Windows.
- **Truyền:** một kết nối TCP riêng, cổng 47804, máy phụ nghe. TCP thay vì UDP vì mất một gói H.264 làm hỏng hình tới khung khóa kế tiếp. Mỗi bản ghi mã hóa AES-GCM, khóa mới mỗi lần, gửi qua kênh điều khiển; nonce là hướng và số thứ tự. Chỉ nhận từ địa chỉ của máy đã ghép.
- **Chống trễ dồn:** máy phụ báo lại từng khung đã hiện. Có 3 khung chưa được báo thì máy chính bỏ qua khung mới thay vì xếp hàng. Hay bị nghẽn thì giảm bitrate, thông thì tăng dần, trong khoảng 2 đến 40 Mbit/s.
- **Làm nét:** hình đứng yên thì gửi thêm vài khung cùng nội dung để bộ nén bù chi tiết, rồi dừng.
- **Máy tắt đột ngột:** tiến trình canh bỏ màn hình ảo; lần mở app sau cũng bỏ nếu còn.
- **Giao thức** lên bản 4, hai máy phải cùng cập nhật.

## Kiểm tra

Tự động: mã hóa bản ghi, chọn độ phân giải, vị trí đặt màn hình, điều chỉnh bitrate, đổi màu, nén rồi giải nén, truyền trọn đường giữa hai phiên, máy trạng thái ở cả hai phía. Trên máy của GitHub: cài, gắn, chụp, thấy con trỏ, bỏ, gỡ sạch bằng chính app. Trên hai máy thật: độ trễ, Wi-Fi, card đồ họa của PC.
