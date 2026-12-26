# Điều khiển từ xa qua Cloudflare

Dùng khi máy chính và máy phụ ở hai mạng khác nhau. Cùng một Wi-Fi thì không cần trang này: chỉ cần bật **Cho phép điều khiển từ xa** trên máy phụ.

Cloudflare là cách nên dùng: miễn phí, không cần tài khoản. Muốn link cố định thì xem [ngrok](ngrok.md).

## Trước khi bắt đầu

- Hai máy đã ghép đôi trong Deskmate, khi còn ở cùng một mạng. Chưa ghép thì link không dùng được.
- Hai máy dùng cùng một phiên bản Deskmate.
- Máy phụ chạy Windows, đang bật, đã đăng nhập và đang mở Deskmate. Khi bật **Qua Internet**, Deskmate giữ cho máy không ngủ, nhưng máy vẫn có thể tự khóa: nếu bạn đã đặt Windows tự khóa sau một lúc không dùng thì hãy tắt trước khi đi.

## Bật trên máy phụ

1. Mở Deskmate, tới mục **Điều khiển từ xa**.
2. Bật **Cho phép điều khiển từ xa**, rồi bật **Qua Internet**.
3. Để nguyên **Cloudflare (nên dùng)**.
4. Nếu máy chưa có `cloudflared`, Deskmate hỏi để cài. Bấm **Cài**; Windows sẽ hỏi quyền admin.
5. Đợi vài giây, link hiện ra, dạng `https://ten-nao-do.trycloudflare.com/…`

## Mở trên máy chính

1. Nếu hai máy đang kết nối với nhau thì máy chính đã tự nhận link, bạn không phải làm gì. Nếu không, bấm **Sao chép** trên máy phụ, gửi link cho mình qua Zalo, email…, rồi dán vào ô **Link khi khác mạng** trên máy chính.
2. Bấm **Điều khiển từ xa**. Một cửa sổ mở ra với màn hình của máy phụ.

Khi cửa sổ đó đang được chọn, mọi phím đều sang máy phụ. Bấm chuột ra ngoài cửa sổ thì phím về lại máy chính.

## Link đổi khi nào?

Mỗi lần `cloudflared` khởi động lại thì có link mới: khởi động lại máy phụ, tắt rồi bật lại mục này, hoặc đôi khi sau khi mất mạng lâu. Link cũ không dùng được nữa.

Vì vậy, trước khi mang máy chính đi xa, hãy để hai máy kết nối với nhau một lần sau khi link hiện ra. Nếu link đổi lúc bạn đang ở xa thì cần có người ở máy phụ gửi link mới. Muốn tránh chuyện này thì dùng [ngrok](ngrok.md), link của nó không đổi.

## Tự cài cloudflared

Mở **Terminal** của Windows rồi chạy:

```
winget install --id Cloudflare.cloudflared
```

Hoặc tải file `.msi` ở [trang tải của Cloudflare](https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/downloads/). Cài xong, tắt rồi bật lại **Qua Internet** trong Deskmate.

Gỡ trong **Cài đặt → Ứng dụng** của Windows. Gỡ Deskmate không gỡ `cloudflared`.

## Khi gặp trục trặc

| Thấy gì | Làm gì |
|---|---|
| "cloudflared chưa bật được" | Kiểm tra máy phụ có Internet không. Deskmate tự thử lại. Nếu vẫn vậy, có thể mạng của công ty hay trường chặn Cloudflare: thử mạng khác, hoặc dùng ngrok. |
| Máy chính báo "Không tìm thấy" | Link đã đổi, hoặc máy phụ đang tắt, đang ngủ, hay chưa mở Deskmate. Link mới bật có thể cần thêm khoảng một phút. |
| "Link này không đúng" | Sao chép lại cả link, kể cả phần chữ và số sau dấu `/`. |
| Hình mờ hoặc giật | Mạng của máy phụ gửi lên chậm. Hình tự nét lại khi màn hình đứng yên. |
| "Chưa cho xem được màn hình" | Máy phụ đang khóa hoặc đang hỏi quyền admin: Windows không cho chương trình nào xem hay bấm ở hai màn hình này, phải có người ở máy phụ. Màn hình để dọc cũng chưa xem được. |
| Bấm và gõ không có tác dụng ở một cửa sổ | Cửa sổ đó chạy quyền admin, ví dụ Task Manager. Trước khi đi, bật **Chạy với quyền admin** trong Deskmate trên máy phụ. |

## Ai xem được máy của tôi?

- Chỉ máy chính đã ghép đôi. Người khác có link cũng không vào được; mở link bằng trình duyệt chỉ thấy một dòng chữ.
- Hình và phím được mã hóa từ máy này tới máy kia. Cloudflare chuyển dữ liệu nhưng không đọc được.
- Khi có người đang điều khiển, máy phụ hiện một thanh nhỏ ở góc màn hình. Bấm **Dừng** là ngắt và tắt luôn quyền này.
- Tắt mục này hoặc thoát Deskmate thì link ngừng hoạt động ngay.

## Giới hạn của Cloudflare

Deskmate dùng [Quick Tunnel](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/). Cloudflare ghi rõ loại này dành cho thử nghiệm và phát triển, và không cam kết lúc nào cũng chạy. Dùng cho mình thì hợp; đừng dựa vào nó cho việc quan trọng.
