# Điều khiển từ xa qua ngrok

Dùng khi máy chính và máy phụ ở hai mạng khác nhau, và bạn muốn **link không đổi**. Nếu không cần link cố định thì [Cloudflare](cloudflare.md) dễ hơn: không cần tài khoản và không giới hạn dung lượng như ngrok.

## Trước khi bắt đầu

- Hai máy đã ghép đôi trong Deskmate, khi còn ở cùng một mạng. Chưa ghép thì link không dùng được.
- Hai máy dùng cùng một phiên bản Deskmate.
- Máy phụ chạy Windows, đang bật, đã đăng nhập và đang mở Deskmate. Khi bật **Qua Internet**, Deskmate giữ cho máy không ngủ, nhưng máy vẫn có thể tự khóa: nếu bạn đã đặt Windows tự khóa sau một lúc không dùng thì hãy tắt trước khi đi.
- Một tài khoản ngrok miễn phí: đăng ký ở [dashboard.ngrok.com/signup](https://dashboard.ngrok.com/signup).

## Bật trên máy phụ

1. Mở Deskmate, tới mục **Điều khiển từ xa**.
2. Bật **Cho phép điều khiển từ xa**, rồi bật **Qua Internet**, rồi chọn **ngrok**.
3. Nếu máy chưa có `ngrok`, Deskmate hỏi để cài từ Microsoft Store. Bấm **Cài**.
4. Lần đầu, Deskmate cần authtoken của bạn. Mở [dashboard.ngrok.com/get-started/your-authtoken](https://dashboard.ngrok.com/get-started/your-authtoken), sao chép token, dán vào ô trong Deskmate rồi bấm **Lưu**. Chỉ phải làm một lần.
5. Đợi vài giây, link hiện ra, dạng `https://ten-cua-ban.ngrok-free.app/…`

Authtoken giống như mật khẩu, đừng gửi cho ai. ngrok lưu nó trong cài đặt của ngrok trên máy phụ; Deskmate không giữ lại.

## Mở trên máy chính

1. Nếu hai máy đang kết nối với nhau thì máy chính đã tự nhận link, bạn không phải làm gì. Nếu không, bấm **Sao chép** trên máy phụ, gửi link cho mình, rồi dán vào ô **Link khi khác mạng** trên máy chính.
2. Bấm **Điều khiển từ xa**. Một cửa sổ mở ra với màn hình của máy phụ.

Khi cửa sổ đó đang được chọn, mọi phím đều sang máy phụ. Bấm chuột ra ngoài cửa sổ thì phím về lại máy chính.

Mỗi tài khoản miễn phí có một tên miền cố định, nên link giữ nguyên sau khi khởi động lại máy phụ. Link chỉ đổi khi bạn quên máy chính trong Deskmate hoặc đổi tài khoản ngrok.

## Giới hạn của bản miễn phí

- Mỗi tháng máy phụ được gửi ra **1 GB**. Khi hình động liên tục thì hết trong khoảng một giờ; màn hình đứng yên hầu như không tốn gì, nên đọc và gõ thì dùng được lâu hơn nhiều. Hết dung lượng thì phải đợi sang tháng sau.
- Deskmate giới hạn hình qua ngrok ở mức thấp hơn Cloudflare để đỡ tốn dung lượng.
- Một tên miền chỉ dùng được cho một máy mỗi lúc. Có hai máy phụ thì cho một máy dùng Cloudflare.

Xem [giới hạn của gói miễn phí](https://ngrok.com/docs/pricing-limits/free-plan-limits) để biết con số mới nhất.

## Tự cài ngrok

Mở **Terminal** của Windows rồi chạy hai lệnh, thay phần trong ngoặc kép bằng token của bạn:

```
winget install ngrok -s msstore
ngrok config add-authtoken "TOKEN_CỦA_BẠN"
```

Hoặc tải ở [ngrok.com/download/windows](https://ngrok.com/download/windows). Cài xong, tắt rồi bật lại **Qua Internet** trong Deskmate.

Gỡ trong **Cài đặt → Ứng dụng** của Windows. Gỡ Deskmate không gỡ ngrok.

## Khi gặp trục trặc

| Thấy gì | Làm gì |
|---|---|
| Deskmate hỏi lại token | Token sai hoặc đã bị xóa trên trang ngrok. Sao chép lại token rồi dán. |
| `ERR_NGROK_334` | Tên miền của bạn đang được dùng ở nơi khác. Tắt ngrok ở máy đó, hoặc cho một máy dùng Cloudflare. |
| `ERR_NGROK_108` | Tài khoản đang chạy ngrok ở quá nhiều chỗ (bản miễn phí được 3). Tắt bớt. |
| Đang dùng được thì máy chính báo "Không tìm thấy" | Có thể đã hết 1 GB của tháng. Xem ở [dashboard.ngrok.com](https://dashboard.ngrok.com). Trong lúc chờ, chuyển sang Cloudflare. |
| Máy chính báo "Không tìm thấy" ngay từ đầu | Máy phụ đang tắt, đang ngủ, hay chưa mở Deskmate. |
| "Chưa cho xem được màn hình" | Máy phụ đang khóa hoặc đang hỏi quyền admin: Windows không cho chương trình nào xem hay bấm ở hai màn hình này, phải có người ở máy phụ. Màn hình để dọc cũng chưa xem được. |
| Bấm và gõ không có tác dụng ở một cửa sổ | Cửa sổ đó chạy quyền admin, ví dụ Task Manager. Trước khi đi, bật **Chạy với quyền admin** trong Deskmate trên máy phụ. |

## Ai xem được máy của tôi?

- Chỉ máy chính đã ghép đôi. Người khác có link cũng không vào được; mở link bằng trình duyệt chỉ thấy một dòng chữ.
- Hình và phím được mã hóa từ máy này tới máy kia. ngrok chuyển dữ liệu nhưng không đọc được.
- Khi có người đang điều khiển, máy phụ hiện một thanh nhỏ ở góc màn hình. Bấm **Dừng** là ngắt và tắt luôn quyền này.
- Tắt mục này hoặc thoát Deskmate thì link ngừng hoạt động ngay.
