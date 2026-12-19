# Kế hoạch 4 tuần — Đề tài 13

Cập nhật 10/12/2026. Hạn nộp người thực hiện cho biết là khoảng 4 tuần nữa; 31/12 là mốc dự kiến, chưa phải hạn chính thức. Kế hoạch này dành riêng cho **quản lý tồn kho đa dịch vụ**.

## Tuần 1: hoàn thiện chức năng và nền tảng sử dụng (03–09/12)

**Phần hiện thực và kiểm chứng tuần 1 đã hoàn thành sớm trong ngày 03/12.** Chi tiết ở verification.md; phần tuần 2 được triển khai ngày 05/12 và chốt kiểm chứng ngày 06/12. Tuần 3 đã được đổi phạm vi sang hoàn thiện phần mềm theo yêu cầu ngày 10/12; báo cáo và slide tiếp tục để lại. Phần kỹ thuật tuần 4 đã được kiểm chứng ngày 10/12; luyện bảo vệ, video, báo cáo và slide chưa hoàn thành.

Các ngày dưới đây là mốc phân bổ công việc, không phải lịch tự chạy. Phần làm sớm được ghi đúng ngày thực tế 03/12, không tạo commit giả theo ngày.

| Mốc | Công việc | Trạng thái thực tế ngày 03/12 |
| --- | --- | --- |
| 03/12 | Đối chiếu đề bài; chốt ranh giới Order/Inventory, hai DB và API | Đã có kiến trúc, protobuf, bảng đối chiếu bên dưới |
| 04/12 | Quản lý sản phẩm: tạo, sửa tên/giá, ngừng/mở bán, tìm và phân trang | Đã triển khai; API kiểm tra phiên bản và chặn sản phẩm ngừng bán |
| 05/12 | Giỏ nháp, kiểm tra biểu mẫu, xác nhận đơn, thử lại không tạo trùng | Đã triển khai; kiểm tra module và thao tác lưu giỏ sau tải trang đạt |
| 06/12 | Giao diện màn hình nhỏ, trạng thái tải/lỗi/rỗng | Đã triển khai; đã kiểm tra hình ảnh cuối ở viewport 390px, thẻ sản phẩm/giỏ không tràn ngang |
| 07/12 | Đăng nhập/đăng xuất, hash mật khẩu, phiên và CSRF | Đã kiểm tra đăng nhập, thử lại khi sai mật khẩu, hết hạn phiên và đăng xuất |
| 08/12 | Quyền Admin/Warehouse/Sales và bảo vệ gRPC nội bộ | Đã kiểm tra API và giao diện ba vai trò; gọi gRPC thiếu/sai khóa bị từ chối |
| 09/12 | Kiểm tra tổng hợp, cập nhật tài liệu, commit/push GitHub | Code và tài liệu đã hoàn thiện; build không lỗi/cảnh báo; 59/59 ca tích hợp đạt |

**Điều kiện đóng tuần 1:** luồng nghiệp vụ đúng đề, giỏ giữ sau tải trang, API thực thi quyền, dữ liệu cũ không mất, build và toàn bộ kiểm tra cuối đạt, tài liệu khớp, commit đã có trên GitHub. Không đánh dấu hoàn tất toàn bộ khi còn ca kiểm tra hoặc push chưa xác nhận.

## Đối chiếu ảnh đề bài

| Yêu cầu | Phần hiện thực | Bằng chứng kiểm tra |
| --- | --- | --- |
| 1. Quản lý sản phẩm và số lượng | Danh mục, tạo/sửa/ngừng bán; điều chỉnh kho qua gRPC | SKU trùng, giá âm, sửa đồng thời, số lượng không âm |
| 2. Tạo đơn từ client | Giỏ hàng, xác nhận, POST /orders | Đơn nhiều dòng, đầu vào sai, request lặp |
| 3. Order gọi Inventory bằng gRPC | CheckStock và DeductStock trong protobuf | Hai tiến trình thật giao tiếp gRPC |
| 4. Giữ hoặc trừ khi chấp nhận | Chọn trừ kho ngay, transaction toàn đơn | Accepted trừ đúng; không trừ một phần |
| 5. Từ chối khi thiếu hàng | Rejected kèm lý do | Thiếu hàng, cạnh tranh 12 đơn với 5 đơn vị |
| 6. Tra cứu trạng thái | GET /orders/{id}, tìm/lọc/phân trang | Pending/Accepted/Rejected, đơn cũ ngoài 100 đơn gần nhất |
| 7. Tra cứu tồn hiện tại | GET /products chuyển qua Inventory | Đối chiếu tồn trước/sau đơn và điều chỉnh |
| 8. Tách dữ liệu từng service | orders.db và inventory.db riêng | Kiểm tra bảng sở hữu và dữ liệu sau restart |

REST tối thiểu đã có: POST /orders, GET /orders/{id}, GET /products. gRPC có kiểm tra và trừ tồn. Công nghệ hiện thực là C#/.NET, protobuf/gRPC, SQLite; ảnh không nêu bắt buộc SQL Server/PostgreSQL. Rubric hoặc mẫu báo cáo bổ sung của giảng viên chưa được cung cấp, nên bảng này chỉ đối chiếu ảnh đã nhận.

Đăng nhập/phân quyền, giỏ nháp, lịch sử, idempotency và retry là phần bổ sung để bản nộp chỉn chu. Không cần thêm RabbitMQ/SignalR của đề tài cũ.

## Tuần 2: hoàn thiện nghiệp vụ và vận hành demo (mốc dự kiến 10–16/12)

**Tuần 2 đã hoàn thiện phần hiện thực, tài liệu và kiểm chứng ngày 06/12/2026.** Phần việc được thực hiện sớm ngày **05–06/12/2026**. Ngày trong bảng là mốc kế hoạch ban đầu, không phải ngày commit được tạo giả.

| Mốc kế hoạch | Công việc | Kết quả thực tế |
| --- | --- | --- |
| 10/12 | Ghi người thực hiện điều chỉnh kho và thao tác quan trọng | Đã có Actor từ server, nhật ký sản phẩm trước/sau, người tạo đơn và lịch sử trạng thái |
| 11/12 | Thống kê tồn, hàng sắp hết và đơn theo trạng thái | Đã có trang Thống kê, số liệu backend, thời điểm cập nhật và giải thích từng chỉ số |
| 12/12 | Rà lỗi mất kết nối, Pending, thao tác đồng thời | Đã kiểm tra tự phục hồi, chống trừ lặp; UI vẫn tra cứu đơn khi kho gián đoạn |
| 13/12 | Rà biểu mẫu và quyền UI/API | Đã sửa retry điều chỉnh kho; 81/81 ca tích hợp đạt; kiểm tra UI desktop/390px |
| 14/12 | Cài từ mã nguồn sạch | Bản xuất Git sạch restore/build đạt; runner tạo 3 tài khoản, 2 DB, 6 sản phẩm và restart giữ dữ liệu |
| 15/12 | Dữ liệu demo và sao lưu/khôi phục | Runner hỗ trợ data-dir riêng; gói hai DB có checksum; restore vào thư mục mới, kiểm thử phục hồi đạt |
| 16/12 | Tổng duyệt và chốt phiên bản | Tổng duyệt đạt; tài liệu chạy/demo/kiến trúc cập nhật; phiên bản phát hành v0.2.0 |

Không cần chờ đến ngày 10/12 để làm tuần 2; tiến độ tính theo phần việc đã được kiểm chứng. Báo cáo và slide chưa thực hiện; phạm vi tuần 3 được điều chỉnh bên dưới theo yêu cầu ngày 10/12.

## Tuần 3: hoàn thiện phần mềm (điều chỉnh phạm vi ngày 10/12)

**Các phần hiện thực và kiểm chứng dưới đây hoàn tất ngày 10/12/2026.** Người thực hiện yêu cầu tiếp tục phần mềm, **chưa làm báo cáo hoặc slide**. Kế hoạch tài liệu trước đây được hoãn, không tính là đã hoàn thành. Không cần chờ đến các mốc 17–23/12 mới thực hiện.

| Phần việc | Tiêu chí hoàn tất | Trạng thái |
| --- | --- | --- |
| Đổi mật khẩu | Cả ba vai trò tự đổi; thu hồi phiên; chống ghi đè khi đổi đồng thời | Đã đạt 18 ca mới, tổng 99 ca tích hợp |
| Kiểm tra cấu hình khởi động | Báo lỗi cổng/file cấu hình/HTTP2; không thay dữ liệu cũ | Đã đạt 5 kiểm thử runner |
| Xác nhận sẵn sàng | Chỉ báo ready sau khi REST gọi gRPC được; lỗi thì dừng dịch vụ | Đã kiểm tra chạy mới và restart |
| Kiểm tra tổng hợp bằng một lệnh | Restore/build, giỏ nháp, runner, đóng gói và tích hợp | Đã đạt; xem verification.md |
| Đóng gói theo tên dự án | ZIP mã nguồn theo commit + SHA-256; không chứa dữ liệu riêng | Đã đạt; xem verification.md |
| Cài thử gói sạch | Giải nén, restore/build, tạo 2 DB và đăng nhập ba vai trò | Đã đạt restore/build, bootstrap/restart và giỏ nháp từ gói sạch |
| Commit/push theo chức năng | Tên commit mô tả công việc; mã nguồn trên GitHub khớp local | Commit theo chức năng; bàn giao trên nhánh codex/inventory-foundation |

Báo cáo, slide, video demo và luyện bảo vệ chưa hoàn thành; không gộp các phần đó vào kết quả phần mềm. Commit mới không đặt tên theo tuần. Kết quả cụ thể ghi trong verification.md.

## Tuần 4: tổng duyệt kỹ thuật và chuẩn bị bảo vệ (mốc dự kiến 24–30/12)

**Phần kỹ thuật thực hiện sớm ngày 10/12/2026.** Theo yêu cầu, chưa làm báo cáo hoặc slide. Không tính luyện nói/ghi hình là đã xong chỉ vì có công cụ diễn tập API.

| Mốc kế hoạch | Công việc | Kết quả thực tế |
| --- | --- | --- |
| 24/12 | Luyện giải thích REST, gRPC, database riêng | Đã có điểm tự kiểm tra trong demo.md; người thực hiện chưa luyện trực tiếp |
| 25/12 | Luyện giải thích transaction, idempotency, Pending | Đã có nội dung đối chiếu code; chưa đánh giá khả năng trình bày của người thực hiện |
| 26/12 | Demo có bấm giờ, ghi hình dự phòng | Đã có khung 7 phút và 12/12 bước diễn tập API đạt; chưa bấm giờ thao tác UI hoặc ghi video |
| 27/12 | Rà lỗi cần thiết và góp ý | Đã sửa kiểm tra manifest/cấu hình sao lưu, bổ sung 8 kiểm thử đạt; chưa nhận góp ý giảng viên |
| 28/12 | Kiểm tra gói mã nguồn sạch | Đã đạt restore/build, 8 ca sao lưu và 12 bước diễn tập trên bản giải nén mới |
| 29/12 | Chốt báo cáo/slide | Hoãn theo yêu cầu, không thực hiện |
| 30/12 | Sao lưu và chốt bản phần mềm trên GitHub | Đã sao lưu local và verify đạt; mã nguồn chốt v0.3.0, commit tiếng Việt theo công việc |

Bộ kỹ thuật bàn giao gồm source, công cụ kiểm thử, diễn tập, kiểm tra sao lưu và gói ZIP có SHA-256. Dữ liệu/mật khẩu/bản sao lưu không đưa lên GitHub. Chưa tuyên bố toàn bộ hồ sơ nộp hoặc việc bảo vệ đã hoàn thành.

Ngày 31/12 là mốc nộp tạm tính. Khi có ngày chính thức thì điều chỉnh các mốc cuối. Mỗi buổi làm việc sẽ cập nhật kết quả kiểm chứng và GitHub sau khi kiểm tra, không tự động chạy hoặc push hàng ngày ngoài phiên làm việc.
