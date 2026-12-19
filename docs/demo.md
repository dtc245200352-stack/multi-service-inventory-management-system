# Kịch bản demo Đề tài 13

1. Build solution, chạy `python3 scripts/run.py`; mở http://localhost:5180. Đăng nhập `admin` bằng mật khẩu khóa `Admin` trong `data/demo-accounts.json` trên máy. Không đưa file mật khẩu vào bài nộp công khai.
2. Giới thiệu hai service, hai database riêng và file protobuf. Order Service không tham chiếu project Inventory.Service.
3. Tạo một sản phẩm mới, tồn 5, giá 10.000 VNĐ. Điều chỉnh nhập thêm 2, quan sát tồn thành 7.
4. Thêm 2 sản phẩm vào phiếu, nhập tên khách, tải lại trang để thấy giỏ nháp còn nguyên; bấm Kiểm tra đơn hàng rồi Xác nhận tạo đơn. Xem trạng thái Accepted và tổng tiền 20.000 VNĐ. Quay lại sản phẩm: tồn còn 5.
5. Đặt 6 sản phẩm khi tồn chỉ còn 5. Xem Rejected, lý do không đủ hàng; tồn vẫn là 5.
6. Tạo đơn nhiều dòng có một sản phẩm hết hàng. Xác nhận không sản phẩm nào bị trừ.
7. Mở chi tiết đơn, giải thích trạng thái và giá được chốt tại thời điểm xử lý. Trong danh sách đơn, tìm tên khách/mã đơn, lọc Accepted/Rejected rồi xóa lọc.
8. Tại sản phẩm, bấm Lịch sử: đối chiếu tồn ban đầu, nhập thêm và trừ theo đơn. Bấm mã đơn trên dòng trừ kho để mở chi tiết.
9. Sửa tên/giá sản phẩm rồi mở lại đơn cũ: tên/giá trên đơn vẫn giữ nguyên. Ngừng bán sản phẩm: không thêm vào giỏ mới; mở bán lại để tiếp tục demo.
10. Đăng xuất rồi vào `sales`: được tạo đơn nhưng không có nút sửa danh mục/điều chỉnh kho. Vào `warehouse` để quản lý sản phẩm và kho, không tạo đơn. API cũng kiểm tra các quyền này.
11. Chạy `python3 scripts/test_integration.py` để trình bày kiểm chứng đồng thời, retry và khởi động lại. Script dùng dữ liệu tạm độc lập, không thay đổi kho demo.

## Các điểm cần hiểu khi bảo vệ

- REST phục vụ trình duyệt; gRPC phục vụ giao tiếp Order → Inventory bằng protobuf qua HTTP/2.
- CheckStock chỉ là ảnh chụp tại thời điểm kiểm tra. Transaction DeductStock mới quyết định có đủ hàng và trừ hay không, tránh hai đơn cùng mua lượng tồn cuối.
- Order được lưu Pending trước khi gọi Inventory. Nếu mạng lỗi, hệ thống chưa thể kết luận kho đã trừ hay chưa, nên giữ Pending rồi thử lại.
- Inventory lưu kết quả theo OrderId cùng transaction trừ kho. Khi retry, trả lại kết quả cũ thay vì trừ lần nữa.
- Không có transaction xuyên hai database. Hai service hội tụ kết quả qua retry và biên nhận; lỗi nghiệp vụ thiếu hàng khác lỗi kết nối.
- Không dùng RabbitMQ/SignalR cho đề này. Giao diện đọc lại dữ liệu định kỳ 5 giây.
- Đây là lựa chọn trừ kho ngay khi chấp nhận. Nếu chuyển sang giữ hàng có thời hạn, cần thêm vòng đời giữ/xác nhận/giải phóng tồn và kiểm thử riêng.

Các ca kiểm tra trong script phải được chạy sau build; kết quả thực tế gần nhất ở [verification.md](verification.md). Mật khẩu được tạo riêng trên mỗi máy; không có mật khẩu chung cố định trong repository.

## Demo lịch sử, thống kê và phục hồi

1. Mở Tổng quan để đối chiếu tổng sản phẩm/tồn, hàng sắp hết và số đơn từng trạng thái. Giải thích số liệu toàn hệ thống, không theo bộ lọc đang chọn ở danh sách.
2. Tạo SKU mới, tồn 5. Nhập thêm 2 với lý do cụ thể; mở Lịch sử để thấy +5, +2 và tài khoản thực hiện.
3. Sửa giá; trong Lịch sử chọn “Tạo / sửa sản phẩm” để xem giá trước/sau, thời gian và người sửa. Dòng cũ trước khi bổ sung nhật ký hiện “Không ghi nhận”, không gán nhầm tài khoản.
4. Tạo đơn ×1; mở chi tiết để thấy người tạo và hai mốc Pending → Accepted. Lịch sử trừ kho liên kết tới đơn này và ghi đúng người tạo đơn.
5. Mô phỏng Inventory không kết nối bằng bộ test tích hợp: đơn vẫn lưu Pending, thống kê còn số liệu đơn và báo kho không sẵn sàng. Khôi phục Inventory: đơn tự hoàn tất, không trừ thêm khi gửi lại cùng key.
6. Chạy sao lưu/khôi phục theo README sang thư mục mới. Không thao tác trên dữ liệu gốc khi luyện phục hồi. Các kiểm thử tự động xác nhận bản phục hồi giữ lịch sử, không hồi sinh phiên đăng nhập cũ và tiếp tục xử lý Pending đúng một lần.

Dữ liệu demo nền gồm 6 sản phẩm ở các mức tồn 0, 8, 12, 20, 35, 50 để trình bày hàng hết/sắp hết/còn hàng. Muốn luyện lại từ đầu, dùng `--data-dir data/demo-moi` với thư mục chưa sử dụng thay vì xóa DB cũ.

## Diễn tập có thể lặp lại

Chạy `python3 scripts/rehearse.py --output data/dien-tap-moi` sau build. Mỗi lần chọn thư mục mới. Đọc result.json để biết từng bước đạt/chưa đạt; không dùng thời gian chạy tự động làm thời lượng thuyết trình. Công cụ không thực hiện bấm giao diện, không tạo video và không thay dữ liệu demo mặc định.

Mở bộ dữ liệu restored theo README để xem SKU **DEMO-BAO-VE**, tồn 5; một đơn Accepted 20.000 đồng và một đơn Rejected vì cần 6 khi chỉ có 5. Lịch sử có +5, +2, -2. Các tài khoản có mật khẩu riêng trong file bootstrap của bộ diễn tập.

## Khung thao tác trực tiếp khoảng 7 phút

Đây là phân bổ thời gian dự kiến để người thực hiện luyện, chưa phải kết quả đã bấm giờ.

| Thời gian dự kiến | Thao tác | Điều cần chứng minh |
| --- | --- | --- |
| 0:00–0:45 | Giới thiệu Order/Inventory và hai file DB | API phục vụ client, gRPC nối hai dịch vụ; dữ liệu có chủ sở hữu riêng |
| 0:45–1:45 | Đăng nhập admin, tạo SKU mới tồn 5; nhập thêm 2 | Danh mục và kho có lịch sử, tồn lên 7 |
| 1:45–3:00 | Đặt 2 sản phẩm; mở đơn Accepted | Tồn còn 5, tổng 20.000 đồng nếu đặt giá 10.000 |
| 3:00–3:45 | Đặt 6 khi chỉ còn 5 | Rejected, tồn không đổi |
| 3:45–4:45 | Mở lịch sử kho và lịch sử đơn | Nhập/trừ có tác nhân, đơn có Pending → Accepted |
| 4:45–5:45 | Đăng nhập Sales/Warehouse và xem quyền | Sales tạo đơn; Warehouse điều chỉnh kho; API cũng chặn thao tác sai quyền |
| 5:45–7:00 | Trình bày kết quả diễn tập và bản dữ liệu khôi phục | Giữ đơn/tồn, thu hồi phiên và gửi lặp không trừ thêm |

Không mở file mật khẩu khi chia sẻ hoặc ghi màn hình. Chỉ chuẩn bị thông tin đăng nhập trước buổi demo.

## Tự kiểm tra phần giải thích

| Câu hỏi | Ý chính cần tự trình bày |
| --- | --- |
| Kiểm tra còn hàng rồi mới trừ đã đủ chưa? | Chưa: các đơn có thể cùng đọc một lượng tồn. DeductStock kiểm tra và trừ trong transaction mới quyết định kết quả. |
| Mất phản hồi sau khi kho đã trừ thì sao? | Giữ Pending; thử lại cùng OrderId. Biên nhận trong Inventory trả kết quả cũ nên không trừ lần hai. |
| Vì sao không báo Rejected khi Inventory ngắt? | Chưa biết giao dịch kho đã hoàn tất hay chưa; lỗi kết nối khác việc xác định không đủ hàng. |
| Có transaction xuyên hai database không? | Không. Lưu Pending, biên nhận và retry để hai dịch vụ hội tụ; có khoảng thời gian trạng thái chưa đồng bộ. |
| Sửa giá sản phẩm có đổi đơn cũ không? | Không: đơn Accepted giữ snapshot tên/giá tại thời điểm xử lý. |
| Giấu nút có phải phân quyền không? | Chưa đủ. API kiểm tra vai trò; gọi HTTP trực tiếp sai quyền trả 403. |
| Sao lưu bằng copy một file DB được không? | Không dùng cách đó khi đang chạy. Công cụ khóa hai writer và dùng SQLite Backup API; restore sang thư mục mới. |
| Có thể đưa bản local lên Internet ngay không? | Chưa: cần HTTPS/TLS, quản lý secret/tài khoản, vận hành và kiểm tra tải/bảo mật phù hợp. |

Phần luyện nói, bấm giờ trực tiếp, ghi video và tiếp nhận góp ý của giảng viên vẫn cần người thực hiện tham gia. Chưa tạo báo cáo hoặc slide.
