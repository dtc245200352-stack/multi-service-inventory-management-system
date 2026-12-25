# Kiến trúc và dữ liệu

```mermaid
flowchart LR
  Client[Web client] -->|REST| Order[Order API / Order Service]
  Order --> OrderDB[(Order DB)]
  Order -->|HTTP/2 gRPC| Inventory[Inventory Service]
  Inventory --> InventoryDB[(Inventory DB)]
```

Order Service không tham chiếu project dữ liệu của Inventory Service và không đọc file Inventory DB. Chỉ project protobuf dùng chung. UI gọi Order API; các thao tác sản phẩm được chuyển qua gRPC tới Inventory.

## Trạng thái đơn

- Pending: đã lưu đơn nhưng chưa xác nhận được kết quả từ Inventory.
- Accepted: Inventory đã trừ đủ hàng, có biên nhận theo OrderId.
- Rejected: thiếu hàng, sản phẩm không tồn tại hoặc đã ngừng bán, không trừ một phần.

Lỗi mạng/timeout không được coi là thiếu hàng. Order lưu Pending trước khi gọi gRPC; retry dùng cùng OrderId. Inventory trả lại biên nhận cũ khi nhận lặp. Vì vậy, nếu đã trừ hàng nhưng phản hồi bị mất, lần thử sau không trừ thêm và đơn vẫn có thể thành Accepted.

CheckStock chỉ là kết quả tại thời điểm kiểm tra. DeductStock kiểm tra lại trong transaction và là quyết định cuối cùng. Không dựa vào kiểm tra trước đó để trừ hàng mà không có điều kiện.

## Ngắt và khôi phục kết nối kho

Orders dùng chung một Circuit Breaker cho các lời gọi gRPC bất đồng bộ đến Inventory, kể cả kiểm tra kết nối và tiến trình phục hồi. Trạng thái nằm trong bộ nhớ từng tiến trình Orders. Khởi động lại Orders đặt lại bộ đếm và giữ nguyên các đơn đang chờ trong cơ sở dữ liệu.

| Trạng thái | Hành vi |
| --- | --- |
| Closed | Gửi yêu cầu bình thường. Ba lỗi liên tiếp `Unavailable` hoặc `DeadlineExceeded` chuyển sang Open. Phản hồi thành công hoặc lỗi nghiệp vụ đặt lại bộ đếm. |
| Open | Trong 5 giây, chặn ngay tại Orders và trả lỗi gRPC `Unavailable` cho bên gọi nội bộ. Các lượt bị chặn không kéo dài thời gian chờ. |
| HalfOpen | Sau thời gian chờ, chỉ một yêu cầu được đi qua. Nếu lỗi kết nối vẫn còn, chờ thêm 5 giây. Khi nhận phản hồi thành công hoặc lỗi nghiệp vụ, chuyển về Closed. |

Yêu cầu bị hủy bởi bên gọi không tính là lỗi kết nối. Nếu đó là yêu cầu thử, lượt tiếp theo được phép thử tiếp. Kết quả từ các yêu cầu bắt đầu trước khi ngắt không thể làm thay đổi trạng thái mới. Tiến trình phục hồi tạm dừng lấy thêm đơn trong lúc chặn. Việc gửi lại đơn và hoàn kho vẫn dùng biên nhận theo mã đơn.

`GET /services` dành cho Admin trả thêm `circuit` gồm `state`, `consecutiveFailures`, `failureThreshold`, `retryAfterSeconds` và `blockedCalls`. Truy vấn này cũng đo kết nối nên có thể là yêu cầu thử. Lệnh chạy độc lập dùng `/health` của từng dịch vụ để kiểm tra khởi động. Lệnh chạy chung dùng `/health/ready` để xác nhận toàn bộ đường truyền.

## Inventory DB

Products: Id, Sku(unique), Name, PriceVnd, Stock, Version, IsActive.
Nâng cấp schema tự thêm IsActive mặc định true cho sản phẩm cũ; không xóa hoặc tạo lại dữ liệu.
Deductions: OrderId(primary key), RequestHash, ResultJson, CreatedAt. ResultJson chứa Accepted, Reason và snapshot các dòng hàng.
StockMovements: Id, ProductId, Delta, OrderId?, Reason, CreatedAt, ActorId, ActorName.
ProductEvents: ProductId, Action, ActorId, ActorName, Reason, BeforeJson, AfterJson, CreatedAt.

Một transaction ghi biên nhận, thay đổi tất cả sản phẩm và lịch sử. Dùng khóa ghi SQLite ngay từ đầu transaction; câu UPDATE có điều kiện Stock >= quantity; CHECK Stock >= 0 là lớp bảo vệ cuối.

## Order DB

Orders: Id, IdempotencyKey(unique), RequestHash, CustomerName, Status, Reason, ItemsJson, ResultJson, Attempts, NextAttemptAt, CreatedAt, UpdatedAt, CreatedById, CreatedByName.
OrderEvents: OrderId, Status, ActorName, Reason, CreatedAt.

Đơn lưu danh sách mã/quantity yêu cầu và snapshot sản phẩm/giá từ Inventory sau khi có kết quả. Không giữ một bản tồn kho độc lập ở Order DB. Giá trong đơn lấy từ Inventory, không tin giá client gửi.

Không có transaction phân tán chung cho hai DB. Độ nhất quán là eventual: Pending có thể tồn tại trong lúc dịch vụ bị gián đoạn. Retry không có nghĩa là hoàn tất nếu Inventory chưa hoạt động lại.

## Ranh giới bản đầu

Hai tiến trình chạy localhost; gRPC HTTP/2 không TLS chỉ dành cho demo local. Có xác thực cookie và phân quyền nhân viên; gRPC yêu cầu khóa nội bộ. Chưa cấu hình HTTPS triển khai công khai. Không đưa database hoặc dữ liệu cá nhân lên GitHub. Nếu triển khai online cần bổ sung quy trình khôi phục tài khoản quản trị cuối cùng, TLS, quản lý secret, backup và vận hành.

## Tra cứu và lịch sử (03/12/2026)

`GET /orders/search` đọc Order DB, áp dụng từ khóa và trạng thái trước khi đếm/phân trang. Tìm kiếm literal có Unicode case-insensitive; tham số SQL không được ghép từ nội dung người dùng. Sắp xếp CreatedAt DESC, Id DESC để thứ tự xác định cả khi trùng thời gian. Total và items dùng cùng read transaction. Đây là offset pagination, không giữ snapshot xuyên nhiều request.

`GET /products/{id}/movements` gọi gRPC `ListStockMovements`. Inventory xác nhận sản phẩm tồn tại, đếm và phân trang StockMovements trong read transaction. Order Service chỉ chuyển dữ liệu trả về, không truy cập Inventory DB. Lịch sử gồm số lượng thay đổi, lý do, thời gian và OrderId nếu biến động đến từ đơn được chấp nhận. Đơn bị từ chối không tạo biến động trừ kho.

## Xác thực và phân quyền

Order DB bổ sung StaffUsers (Id, Username, PasswordHash, Role) và StaffSessions (Id, UserId, ExpiresAt). Mật khẩu dùng ASP.NET Identity PasswordHasher; cookie được ASP.NET Data Protection bảo vệ. Khóa Data Protection lưu dưới thư mục data/orders/keys, quyền thư mục 0700 trên Unix; data/ không được commit.

Phiên có thời hạn 8 giờ; mỗi request kiểm tra phiên và vai trò hiện hành trong database. Đăng xuất xóa phiên phía server nên bản sao cookie cũ cũng bị từ chối. Nhập sai mật khẩu không khóa tài khoản. Quản trị viên có thể vô hiệu hóa tài khoản qua DisabledStaff. Cookie HttpOnly, SameSite=Strict; thao tác ghi kiểm tra CSRF token. Bản demo localhost dùng HTTP nên chưa có bảo mật đường truyền như HTTPS.

- Admin quản lý toàn bộ nghiệp vụ, nhân viên và cài đặt.
- Warehouse quản lý sản phẩm, danh mục, nhà cung cấp và chứng từ kho, chỉ đọc đơn.
- Sales quản lý khách và đơn, không sửa danh mục hoặc tồn kho.
- Cả ba vai trò đọc sản phẩm, đơn và lịch sử của cửa hàng; đây không phải cổng khách hàng với dữ liệu riêng từng khách.

Inventory interceptor yêu cầu x-stockflow-key, so sánh khóa theo thời gian cố định. Khóa chỉ nằm trong cấu hình của hai service; không truyền xuống JavaScript. Đây là xác thực nội bộ cho demo local, chưa phải mTLS hay quản lý secret trong môi trường triển khai.

Idempotency-Key mới được ghép với ID nhân viên ở server. Cùng một key của hai tài khoản là hai yêu cầu độc lập. Đơn cũ trước khi có tài khoản vẫn tra cứu được, nhưng key cũ không được chuyển thành key của một tài khoản mới.

## Chỉnh sửa sản phẩm và giỏ nháp

Cập nhật tên/giá/trạng thái bán yêu cầu đúng Version và tăng Version khi thành công. SKU giữ nguyên. Ngừng bán không xóa lịch sử; đơn mới bị từ chối, còn biên nhận và snapshot tên/giá của đơn cũ được giữ nguyên. Sửa danh mục không thay đổi số lượng tồn.

Giỏ nháp và yêu cầu chưa rõ kết quả lưu trong localStorage theo ID tài khoản. Đây là cách tách trải nghiệm theo tài khoản trên cùng trình duyệt, không phải mã hóa dữ liệu cục bộ. Không lưu mật khẩu hoặc cookie phiên trong localStorage. Khi xác nhận đơn, client ghi key và body trước khi gọi API; thử lại dùng đúng nội dung/key đó. Giá trên hộp xác nhận là tạm tính, Inventory quyết định giá thực tế khi xử lý.

Tham khảo cơ chế CSRF: [Microsoft ASP.NET Core antiforgery](https://learn.microsoft.com/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0).

## Lịch sử và thống kê

Order API lấy ID/tên từ phiên đã xác thực và tự gắn Actor vào protobuf. REST DTO không nhận Actor từ client. Tạo sản phẩm, sửa thông tin và điều chỉnh tồn ghi ProductEvents trong cùng transaction với dữ liệu thay đổi; điều chỉnh thất bại hoặc dùng version cũ không tạo lịch sử thành công giả. StockMovements giữ actor và OrderId khi trừ theo đơn.

Order DB giữ CreatedById/CreatedByName ngay khi tạo Pending. Worker đọc lại danh tính này để trừ kho; lịch sử không ghi nhầm người tạo thành worker. Tạo Pending và ghi OrderEvents cùng transaction; chuyển trạng thái cuối chỉ ghi sự kiện nếu câu UPDATE từ Pending thực sự thay đổi một dòng. Retry đơn đã hoàn tất không thêm sự kiện. Attempt đếm lần xử lý, không tạo một dòng audit cho mỗi lần lỗi mạng.

Inventory schema nâng lên 3, Order schema lên 2. Các bản ghi cũ giữ actor rỗng và giao diện ghi “Không ghi nhận (dữ liệu cũ)”; không suy đoán ai đã thực hiện. Không có API sửa/xóa lịch sử. Đây là nhật ký ứng dụng, chưa phải kho audit chống sửa bởi người có quyền truy cập file DB.

GET /dashboard đọc thống kê trạng thái từ Order DB và gọi gRPC GetSummary cho Inventory. Tổng lượng tồn gồm mọi sản phẩm; lowStock chỉ tính IsActive=1 và tồn từ 1 đến ngưỡng thấp đã lưu (mặc định 10), outOfStock chỉ tính IsActive=1 và tồn 0. Danh sách cần chú ý lấy tối đa 10 dòng theo Stock, Sku. Mỗi service trả thời điểm cập nhật riêng; không tuyên bố snapshot phân tán chung. Khi gRPC lỗi, endpoint trả 200 với inventoryAvailable=false, inventory=null và số liệu đơn còn dùng được; UI hiển thị dấu gạch cho số liệu kho thay vì giả định bằng 0.

## Sao lưu và phục hồi

Công cụ CLI vận hành ngoài hai service, không thay đổi ranh giới truy cập dữ liệu của API. Nó giữ BEGIN IMMEDIATE theo thứ tự Order rồi Inventory để ngăn commit ghi vào cả hai trong lúc chụp; dùng kết nối đọc khác và SQLite Backup API cho từng DB, không copy file WAL tùy tiện. Trạng thái Pending có biên nhận kho là trạng thái hợp lệ và sẽ hội tụ khi khôi phục. Khóa được thả khi đóng kết nối, kể cả khi có lỗi. Nên dừng runner trước khi sao lưu để không làm người dùng chờ ghi dữ liệu.

Bundle có manifest, checksum và quyền thư mục riêng tư. Restore xác minh đủ file, đường dẫn, SHA-256, integrity_check và schema trước khi tạo thư mục mới; không ghi đè một thư mục có sẵn. StaffSessions được xóa trên **bản phục hồi**, không trên DB nguồn; Data Protection keys không được sao chép. Khởi động lại tạo khóa mới, giữ tài khoản/mật khẩu và phục hồi Pending.

Tài liệu gốc: [SQLite Backup API](https://www.sqlite.org/backup.html) và [SQLite transaction locking](https://www.sqlite.org/lang_transaction.html). Các bảo đảm ở trên dựa trên giao thức ghi hiện tại của Stockflow, không phải cơ chế sao lưu tùy ý cho mọi hệ thống phân tán.

## Đổi mật khẩu và cạnh tranh phiên đăng nhập

POST /auth/password yêu cầu phiên hợp lệ và CSRF; đối tượng đổi lấy từ session, không nhận userId từ client. Mật khẩu hiện tại được xác minh bằng PasswordHasher, mật khẩu mới 12–128 ký tự và khác mật khẩu cũ. Cập nhật hash và xóa mọi StaffSessions của tài khoản nằm trong cùng transaction ghi. Kiểm tra lại session bên trong transaction ngăn yêu cầu đang chờ ghi đè kết quả của một lần đổi khác. Xác minh đăng nhập và tạo session cũng dùng cùng transaction, tránh cấp phiên bằng mật khẩu cũ sau khi đổi.

Nếu mật khẩu hiện tại không đúng, người dùng có thể thử lại ngay. Không tự cập nhật file bootstrap: database là nguồn xác thực cho tài khoản đã có. Backup giữ hash hiện tại; restore giữ mật khẩu đã đổi và xóa các phiên cũ.

## Phiếu kho và đối chiếu

Inventory lưu danh mục, ảnh sản phẩm, đơn vị tính, nhà cung cấp và ngưỡng cảnh báo. Mỗi phiếu có một UUID và 1–50 sản phẩm khác nhau. PostDocument kiểm tra phiên bản, ghi tất cả dòng và biến động trong một giao dịch. Gửi lại cùng phiếu trả về biên nhận cũ. Đổi nội dung khi dùng lại UUID bị từ chối. Kiểm kê nhận số đếm thực tế, chỉ ghi tăng hoặc giảm bằng phần chênh lệch. Phiếu xuất riêng dành cho hàng xuất ngoài đơn bán.

Trình duyệt tổng hợp sổ từ đầu kỳ theo ngày địa phương. Tồn đầu bằng tồn hiện tại trừ tổng biến động từ đầu kỳ. Tồn cuối loại trừ biến động kể từ 0 giờ ngày kế tiếp ngày kết thúc. Sản phẩm đổi phiên bản trong lúc đọc sổ sẽ khiến giao diện yêu cầu tải lại. Các khoản tăng gồm cả khởi tạo, hoàn hàng và điều chỉnh tăng. Giá trị tồn ở trang Tồn kho dùng giá bán niêm yết, không dùng làm giá vốn kế toán.

## Hủy đơn và hoàn kho

Order Service lưu yêu cầu hủy và người thao tác ở trạng thái Cancelling trước khi gọi ReturnOrder qua gRPC. Inventory dùng biên nhận trừ hàng gốc để hoàn toàn bộ số lượng. Khóa duy nhất theo mã đơn và giao dịch ghi biến động cùng biên nhận hoàn ngăn việc cộng trùng. Khi xác nhận thành công, Order chuyển sang Cancelled. Nếu mất phản hồi, tiến trình nền tiếp tục từ bản ghi đang chờ. OrderViewData kết hợp đơn và trạng thái hủy để giữ lịch sử gốc. Thống kê theo ngày tạo dùng trạng thái hiện tại của đơn.

Trạng thái dịch vụ lấy mẫu mỗi 15 giây và khi quản trị viên yêu cầu. Lịch sử gồm tối đa 50 thay đổi kể từ khi tiến trình khởi động. Thời gian đo Inventory DB bao gồm lượt gọi gRPC. Khi mất kết nối, hệ thống chưa thể xác định trạng thái DB từ xa.

## Truy vết và đối soát giữa hai dịch vụ

Orders tạo các bước xử lý bằng .NET Activity và trả `X-Trace-Id` cho các yêu cầu nghiệp vụ. Ngữ cảnh W3C được truyền qua HTTP/2. Inventory trả mã truy vết, mã bước và thời lượng thực thi qua gRPC trailers. Orders chỉ ghép số đo từ xa khi mã truy vết trùng nhau. Công việc nền có lượt truy vết riêng, liên kết bằng mã đơn. Khi mạch ngắt hoặc mất phản hồi, giao diện không hiển thị số đo từ xa cho lượt gọi đó.

Orders lưu tối đa 2.000 bước gần nhất trong RAM, xóa khi tiến trình dừng. Thống kê tính trên các lượt gRPC trong mẫu, gồm các lần bị chặn và các lỗi trả về. Đơn bị từ chối vì thiếu hàng nhưng nhận phản hồi bình thường vẫn được tính là gọi gRPC thành công. Dữ liệu không lưu nội dung yêu cầu, thông tin đăng nhập hay tên khách hàng.

Bảng RecoveryFailures lưu số lỗi và mã lỗi cuối theo đơn và giai đoạn. `NextAttemptAt=-1` tạm dừng tự động với lỗi cần can thiệp. Quản trị viên có thể đưa lịch về 0 để tiến trình nền thử lại. Khi hoàn tất, đơn tự biến mất khỏi danh sách cần xử lý. Không trừ hoặc hoàn bằng một mã đơn mới.

Đối soát đọc Order DB rồi gọi `ListReceipts` theo từng lô tối đa 64 mã. Inventory kết hợp biên nhận trừ, biên nhận hoàn và biến động có mã đơn để phát hiện cả bản ghi thiếu đơn. Orders so sánh các dòng sản phẩm, số lượng, giá và từng biến động của đơn đã chốt. Đơn đang xử lý được tách riêng. Hai dịch vụ không khóa chéo nên kết quả có thể thay đổi nếu có giao dịch mới trong lúc đọc. Nếu không liên lạc được với kho, API báo lỗi và không công bố kết quả một phần.
