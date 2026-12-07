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
10. Đăng xuất rồi vào `sales`: được tạo đơn nhưng không có nút sửa danh mục/điều chỉnh kho. Vào `warehouse`: được điều chỉnh kho, không tạo đơn. API cũng kiểm tra các quyền này.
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

1. Mở Thống kê: đối chiếu tổng sản phẩm/tồn, hàng sắp hết và số đơn từng trạng thái. Giải thích số liệu toàn hệ thống, không theo bộ lọc đang chọn ở danh sách.
2. Tạo SKU mới, tồn 5. Nhập thêm 2 với lý do cụ thể; mở Lịch sử để thấy +5, +2 và tài khoản thực hiện.
3. Sửa giá; trong Lịch sử chọn “Tạo / sửa sản phẩm” để xem giá trước/sau, thời gian và người sửa. Dòng cũ trước khi bổ sung nhật ký hiện “Không ghi nhận”, không gán nhầm tài khoản.
4. Tạo đơn ×1; mở chi tiết để thấy người tạo và hai mốc Pending → Accepted. Lịch sử trừ kho liên kết tới đơn này và ghi đúng người tạo đơn.
5. Mô phỏng Inventory không kết nối bằng bộ test tích hợp: đơn vẫn lưu Pending, thống kê còn số liệu đơn và báo kho không sẵn sàng. Khôi phục Inventory: đơn tự hoàn tất, không trừ thêm khi gửi lại cùng key.
6. Chạy sao lưu/khôi phục theo README sang thư mục mới. Không thao tác trên dữ liệu gốc khi luyện phục hồi. Các kiểm thử tự động xác nhận bản phục hồi giữ lịch sử, không hồi sinh phiên đăng nhập cũ và tiếp tục xử lý Pending đúng một lần.

Dữ liệu demo nền gồm 6 sản phẩm ở các mức tồn 0, 8, 12, 20, 35, 50 để trình bày hàng hết/sắp hết/còn hàng. Muốn luyện lại từ đầu, dùng `--data-dir data/demo-moi` với thư mục chưa sử dụng thay vì xóa DB cũ.
