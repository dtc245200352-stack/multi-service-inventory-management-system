# Đề tài 13 – Hệ thống quản lý tồn kho đa dịch vụ

| Sinh viên thực hiện | Mã sinh viên |
| --- | --- |
| Diệp Hải Nam | `dtc245200352` |

Dự án độc lập cho đề tài **Order Service gọi Inventory Service qua gRPC**, mỗi service sở hữu database riêng. Ứng dụng Stockflow có giao diện tiếng Việt, đăng nhập và phân quyền nhân viên; quản lý sản phẩm, điều chỉnh tồn và đặt/tra cứu đơn hàng.

[Mã nguồn trên GitHub](https://github.com/dtc245200352-stack/multi-service-inventory-management-system)

## Các màn hình theo nghiệp vụ

| Nhóm | Trang |
| --- | --- |
| Điều hành | Tổng quan, Cảnh báo tồn kho |
| Quản lý hàng hóa | Sản phẩm, Danh mục sản phẩm, Nhà cung cấp |
| Quản lý kho | Tồn kho, Nhập kho, Xuất kho, Kiểm kê kho, Lịch sử biến động |
| Quản lý bán hàng | Tạo đơn hàng, Danh sách đơn hàng, Khách hàng |
| Thống kê | Nhập – xuất – tồn, Thống kê đơn hàng. Cả hai có lọc theo ngày và xuất Excel |
| Hệ thống | Quản lý nhân viên, Nhật ký hoạt động, Trạng thái dịch vụ, Cài đặt |

Chọn tên nhóm để đóng hoặc mở nhóm. Nút bên trái thanh trên cùng thu gọn menu thành các biểu tượng trên máy tính và mở ngăn điều hướng trên điện thoại. Các mục hiển thị theo quyền tài khoản.

- **Tổng quan** hiển thị tối đa 8 mã đang bán theo thứ tự đã chọn. Nhấn cột để xem lịch sử tồn, nhấn trạng thái cạnh biểu đồ tròn để lọc đơn hàng.
- **Sản phẩm** hỗ trợ tìm không dấu theo tên, SKU và danh mục. Có thể kết hợp mức tồn với thứ tự theo tên, lượng tồn hoặc giá.
- **Danh sách đơn hàng** hỗ trợ lọc, xếp từ cũ đến mới hoặc ngược lại trước khi phân trang. Các bảng chi tiết chuyển thành thẻ khi chiều rộng màn hình tối đa 600 px.

## Thông báo và cảnh báo tồn kho

- **Chuông** hiển thị các mã hàng cần chú ý và trạng thái hiện tại của 10 đơn cập nhật gần nhất. Mở một thông báo để xem lịch sử kho hoặc chi tiết đơn. Nút **Đánh dấu đã đọc** áp dụng cho nhóm đang xem.
- Số trên chuông đếm thông báo chưa đọc. Trạng thái đọc được lưu theo tài khoản trên trình duyệt hiện tại. Thay đổi số lượng, mức cảnh báo hoặc trạng thái đơn sẽ tạo thông báo chưa đọc cho mục đó.
- Số ở menu **Cảnh báo tồn kho** đếm các mã đang bán cần chú ý, kể cả khi đã đọc. Bấm **Hết hàng**, **Sắp hết** hoặc **Tồn cao** để lọc, bấm lại để bỏ lọc. Quản trị viên và nhân viên kho có thể mở phiếu nhập ngay từ dòng hàng thiếu.
- Khi có gián đoạn, ứng dụng hiển thị cảnh báo và cho phép **Thử lại** việc tải dữ liệu. Lúc đang xem trang, ứng dụng kiểm tra lại sau mỗi 5 giây nếu không nhập liệu hoặc mở hộp thoại. Khi kho mất kết nối, chuông vẫn hiển thị cập nhật đơn nếu dịch vụ đơn hàng hoạt động.
- Nếu quản trị viên đổi quyền, phiên cũ bị thu hồi. Nếu đổi tài khoản ở thẻ khác, hãy tải lại trang để dùng đúng tài khoản.

## Theo dõi giao dịch và xử lý gián đoạn

Đăng nhập bằng tài khoản quản trị, mở nhóm **Hệ thống** rồi chọn một trong ba trang sau. Bấm **Làm mới** để lấy số liệu mới nhất.

- **Truy vết giao dịch** cho phép tìm theo mã đơn, mã truy vết hoặc thao tác. Chọn mã truy vết trên dòng `POST /orders` để xem thời gian xử lý của Orders và Inventory trong các bước `CheckStock` và `DeductStock`. P95 là mức thời gian mà 95% lượt gọi trong mẫu không vượt quá.
- **Đơn cần xử lý** liệt kê đơn đang xác nhận và đơn đang hoàn kho. Kiểm tra nguyên nhân của các đơn tạm dừng hoặc chờ từ một phút. Sau khi xử lý nguyên nhân, chọn **Thử lại** để lên lịch xử lý bằng mã đơn gốc. Hành động này được ghi vào nhật ký.
- **Đối soát giao dịch** kiểm tra biên nhận, giá, số lượng trừ và hoàn kho qua gRPC. Đơn đang xử lý được đếm riêng. Trang chỉ đọc dữ liệu. Nếu có chênh lệch, kiểm tra lại sau khi các giao dịch đang chạy kết thúc.

### Xác nhận giá và khôi phục phiếu

Khi xác nhận đơn trên web, mỗi dòng gửi kèm giá đã hiển thị trong `expectedPriceVnd`. Nếu kho đã đổi giá, đơn bị từ chối và tồn kho giữ nguyên. Kiểm tra lại giá trong giỏ rồi xác nhận một đơn mới. Với đơn được xử lý sau gián đoạn, mở chi tiết đơn bị từ chối và chọn **Xem lại giá trong giỏ** khi giỏ trống. Client API cũ có thể bỏ qua trường này để sử dụng giá hiện hành tại kho.

Nếu chưa nhận được phản hồi khi ghi phiếu, mở lại trang nhập, xuất hoặc kiểm kê trên cùng trình duyệt và tài khoản. Chọn **Xem phiếu và thử lại** để gửi lại đúng mã. Mỗi tài khoản giữ tối đa một phiếu chưa xác nhận trên trình duyệt. Không xóa bộ nhớ trang khi chưa kiểm tra sổ kho.

## Thống kê, xuất Excel và in chứng từ

- Trong **Thống kê**, chọn hôm nay, 7 ngày, 30 ngày, tháng này hoặc tháng trước. Với khoảng tùy chọn, nhập hai ngày rồi bấm **Xem thống kê**. Hệ thống tính cả ngày đầu và ngày cuối theo giờ địa phương.
- **Thống kê đơn hàng** cho phép lọc theo trạng thái và chuyển biểu đồ giữa số đơn và giá trị đơn được chấp nhận. Đơn đã hủy không được cộng vào giá trị. **Nhập – xuất – tồn** cho phép lọc danh mục, xem riêng lượng nhập hoặc xuất. Chọn cột để đọc số liệu của khoảng tương ứng.
- **Xuất Excel** lưu các dòng khớp bộ lọc và tìm kiếm trên tất cả các trang, theo thứ tự đã chọn. Hai trang thống kê có thêm dòng tổng. Các trang nhập, xuất, kiểm kê và lịch sử biến động cũng hỗ trợ xuất Excel.
- Mở mã đơn rồi chọn **In đơn hàng**. Đơn được chấp nhận dùng giá lúc đặt. Trong kho, mở mã phiếu rồi chọn **In phiếu**. Với giao dịch bán hàng hoặc hoàn hàng, chọn **In phiếu** cạnh mã đơn để lấy đủ các dòng cùng loại của đơn đó. Hộp thoại in của trình duyệt cho phép chọn máy in hoặc lưu PDF khổ A4.

## Chạy nhanh bằng Docker Compose

Cài Docker Desktop hoặc Docker Engine kèm Compose. Khởi động Docker, mở terminal tại thư mục có `compose.yaml` rồi chạy lệnh dưới đây. Lần đầu cần mạng để tải ảnh .NET và gói NuGet.

```sh
docker compose up -d --build --wait
docker compose ps
```

Mở [Stockflow trên máy](http://127.0.0.1:5180). Lệnh sau hiển thị tài khoản và mật khẩu khởi tạo riêng cho lần cài đặt này. Chỉ xem trên máy của bạn, tránh chiếu màn hình khi chạy lệnh.

```sh
docker compose exec orders cat /state/demo-accounts.txt
```

- **Dữ liệu** thuộc hai volume riêng `orders-data` và `inventory-data`. Kho mới có 6 sản phẩm khởi tạo. Docker không đọc thư mục `data/` của bản chạy trực tiếp. Nếu đã đổi mật khẩu trong ứng dụng, dùng mật khẩu mới.
- **Kết nối** chỉ công bố cổng Order API trên 127.0.0.1. Orders gọi `http://inventory:5182` qua gRPC trong mạng Compose. Volume `service-key` chứa khóa nội bộ, được gắn chỉ đọc vào Orders.
- **Kiểm tra** tại [trạng thái sẵn sàng](http://127.0.0.1:5180/health/ready). Khi hai dịch vụ đều hiện `healthy`, Order API đã gọi được Inventory. Nếu khởi động lỗi, xem `docker compose logs --tail=50`.
- **Cổng bận** trên macOS/Linux có thể chạy `STOCKFLOW_PORT=5280 docker compose up -d --build --wait`, rồi mở `http://127.0.0.1:5280`. Dùng cùng biến khi chạy lại.
- **Dừng** bằng `docker compose down`. Lần sau chạy `docker compose up -d --wait`. Giữ nguyên các volume để giữ dữ liệu, mật khẩu và khóa nội bộ. Tùy chọn `down -v` xóa các volume.
- **Kiểm thử Docker** bằng `python3 scripts/test_compose.py` nếu có Python 3.9 trở lên. Công cụ tự tạo một dự án Compose thử nghiệm có tên và cổng riêng, kiểm tra đặt và hủy đơn, mất kết nối kho, khởi tạo lại container rồi dọn tài nguyên thử nghiệm.

## Chạy trên máy

Yêu cầu: .NET SDK 10 và Python 3.9 trở lên. Node.js cần cho bộ kiểm thử; Git cần cho công cụ đóng gói. Không cần Docker hay thư viện Python bên ngoài. Trên macOS/Linux, vào thư mục dự án bằng `cd -P <duong-dan-du-an>` trước khi restore/build để dùng đường dẫn vật lý nhất quán.

```sh
dotnet restore Stockflow.slnx --disable-parallel --disable-build-servers -m:1
dotnet build Stockflow.slnx --no-restore --disable-build-servers -m:1
python3 scripts/run.py
```

Chờ dòng **Stockflow ready** rồi mở **http://localhost:5180**. Runner kiểm tra cổng, file cấu hình và kết nối REST → gRPC trước khi báo sẵn sàng. Nhấn Ctrl+C trong terminal để dừng cả hai service. Lần đầu Inventory tự tạo 6 sản phẩm demo. Các lần sau giữ nguyên dữ liệu.

Lần chạy đầu, script tạo mật khẩu ngẫu nhiên trong `data/demo-accounts.json` cho các tài khoản `admin`, `warehouse`, `sales`. Mở file này trên máy để lấy mật khẩu tương ứng với khóa `Admin`, `Warehouse`, `Sales`. File chứa cả khóa nội bộ giữa hai service, được Git bỏ qua; không đưa file này lên GitHub. Mật khẩu trong database chỉ lưu dưới dạng hash. Giữ lại file khi chạy các lần sau; thay nội dung file không tự đổi mật khẩu của tài khoản đã có. Sau khi đổi mật khẩu trong ứng dụng, mật khẩu trong file này là mật khẩu khởi tạo cũ, không còn dùng để đăng nhập tài khoản đó.

| Tài khoản | Quyền |
| --- | --- |
| admin | Toàn bộ nghiệp vụ và 7 trang quản trị hệ thống |
| warehouse | Quản lý hàng hóa và kho, xem đơn hàng và thống kê |
| sales | Tra cứu hàng hóa, tồn và cảnh báo, quản lý khách, tạo và hủy đơn, thống kê đơn hàng |

Đây là các tài khoản nhân viên của cùng một cửa hàng: cả ba vai trò đều được tra cứu đơn và lịch sử kho. Phân quyền được thực thi ở API, bên cạnh việc ẩn nút không phù hợp trên giao diện.

### Chạy và dừng từng dịch vụ độc lập

Sau khi build, mở hai terminal tại thư mục dự án. Chạy một lệnh trong mỗi terminal, theo thứ tự bất kỳ. Nếu đang chạy chung bằng `python3 scripts/run.py`, dừng lệnh đó trước để giải phóng các cổng.

```sh
# Terminal 1
python3 scripts/run.py --service orders

# Terminal 2
python3 scripts/run.py --service inventory
```

- Nhấn Ctrl+C trong terminal của dịch vụ cần dừng. Chạy lại đúng lệnh trong terminal đó để khởi động lại. Nếu dùng cổng hoặc `--data-dir` tùy chỉnh, giữ cùng cấu hình cho cả hai lệnh.
- Kiểm tra riêng [Orders](http://localhost:5180/health) và [Inventory](http://localhost:5181/health). [Kiểm tra kết nối chung](http://localhost:5180/health/ready) trả 503 nếu Orders đang chạy nhưng chưa gọi được Inventory. Khi chạy chung, sau khi cả hai sẵn sàng, một dịch vụ thoát sẽ không kéo theo dịch vụ kia. Ctrl+C vẫn dừng các tiến trình do lệnh đó quản lý.
- Với Docker Compose đã khởi động cả hai container, dùng `docker compose stop inventory` rồi `docker compose start inventory` để thử gián đoạn kho. Thay `inventory` bằng `orders` để thử theo chiều ngược lại.

### Kiểm tra Circuit Breaker

Đăng nhập bằng tài khoản quản trị, mở **Hệ thống → Trạng thái dịch vụ**. Dừng riêng Inventory, bấm **Làm mới** vài lần và quan sát mục **Circuit Breaker · Kho**. Sau 3 lỗi gRPC liên tiếp thuộc nhóm mất kết nối hoặc quá hạn, Orders ngừng gửi yêu cầu đến kho trong 5 giây. Màn hình thể hiện số lượt bị chặn tính từ khi Orders khởi động. Khởi động lại Inventory và bấm **Làm mới** sau thời gian chờ để kiểm tra kết nối.

Trong lúc kho gián đoạn, vẫn tra cứu được đơn đã lưu. Yêu cầu tạo đơn hợp lệ qua API được lưu ở trạng thái `Pending` và trả HTTP 202. Tiến trình nền tự xử lý tiếp khi kho phục hồi. Chạy `python3 scripts/test_services.py` sau khi build để kiểm tra tự động trên dữ liệu tạm.

| Thành phần | Địa chỉ | Dữ liệu do service sở hữu |
| --- | --- | --- |
| Client + Order API | http://localhost:5180 | `data/orders/orders.db` |
| Inventory gRPC (HTTP/2) | http://localhost:5182 | `data/inventory/inventory.db` |
| Inventory health | http://localhost:5181/health | Không cung cấp nghiệp vụ REST |

Nếu NuGet treo do đường truyền IPv6/HTTP2, thử thêm biến môi trường `DOTNET_SYSTEM_NET_DISABLEIPV6=1 DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP2SUPPORT=false` trước lệnh restore trên macOS/Linux. Chỉ áp dụng hai biến này cho lệnh restore, không export sang lúc chạy ứng dụng vì gRPC cần HTTP/2. Không tắt kiểm tra chứng chỉ TLS.

## Kho mẫu có ảnh và lịch sử bán hàng

Sau khi build, chạy hai lệnh sau để mở một kho mẫu riêng trên máy. Dùng thư mục mới cho lần đầu.

```sh
python3 scripts/seed_demo.py --data-dir data/cua-hang-mau
python3 scripts/run.py --data-dir data/cua-hang-mau
```

Mở http://localhost:5180 và dùng tài khoản trong `data/cua-hang-mau/demo-accounts.json`. Nếu một kho khác đang dùng cổng 5180, hãy dừng kho đó trước khi chạy lệnh thứ hai.

- [Danh mục](demo/products.csv) có **50 sản phẩm** với 50 ảnh JPEG minh họa lưu tại chỗ, 10 nhóm hàng, 10 nhà cung cấp và 10 phiếu nhập. Thử tìm `AUR-04` để xem hàng đã hết, `NET-02` để xem hàng sắp hết và `MEM-03` để xem hàng tồn cao theo ngưỡng mặc định.
- **30 khách hàng** có tổng cộng **100 đơn** trong 30 ngày gần nhất tại thời điểm tạo mẫu. Trong đó 80 đơn được chấp nhận, 12 đơn thiếu hàng và 8 đơn đã hủy, hoàn kho. Tên và thông tin liên hệ đều là dữ liệu minh họa.
- Công cụ chạy hai dịch vụ tạm để tạo phiếu nhập và đặt hàng qua REST và gRPC. Sau đó công cụ dàn thời gian giao dịch mẫu để bạn có thể lọc theo ngày. Cột `closing_stock` là tồn cuối sau các giao dịch.

**Cộng vào kho đang có** sẽ làm thay đổi số liệu thống kê. Chỉ dùng cho kho thử nghiệm. Dừng cả hai dịch vụ, sao lưu rồi nạp vào đúng thư mục dữ liệu.

```sh
python3 scripts/backup.py create --data-dir data --output backups/truoc-khi-them-mau
python3 scripts/seed_demo.py --data-dir data
python3 scripts/run.py
```

Công cụ giữ tài khoản, cấu hình và các giao dịch cũ. Chạy lại trên cùng kho sẽ bỏ qua bộ đã nạp. Nếu mã hàng hoặc danh mục bị trùng khi nhập lần đầu, cả hai cơ sở dữ liệu đều hủy lần nhập đó. Chạy `python3 scripts/test_seed_demo.py` để kiểm tra trên dữ liệu tạm.

## Đổi mật khẩu

Sau khi đăng nhập, chọn ảnh đại diện ở góc phải rồi chọn **Đổi mật khẩu**. Nhập mật khẩu hiện tại, mật khẩu mới 12–128 ký tự và xác nhận lại. Mật khẩu mới phải khác mật khẩu hiện tại và không chỉ gồm khoảng trắng. Đổi thành công sẽ đăng xuất mọi phiên của tài khoản; đăng nhập lại bằng mật khẩu mới. Giỏ nháp trên trình duyệt được giữ. Nếu nhập sai mật khẩu hiện tại, bạn có thể thử lại ngay.

Mật khẩu mới chỉ lưu dạng hash trong Order DB, không ghi trở lại file bootstrap. Khởi động lại và sao lưu/khôi phục giữ mật khẩu đã đổi. Hãy tự lưu mật khẩu mới an toàn; quản trị viên khác có thể đặt lại mật khẩu trong **Quản lý nhân viên**. Thao tác này thu hồi phiên hiện có.

## Phạm vi đã triển khai

- Thống kê toàn bộ đơn theo trạng thái, tổng tồn, hàng sắp hết/hết; lấy từ backend, hiển thị thời điểm cập nhật và trạng thái kết nối.
- Nhật ký tạo/sửa sản phẩm gồm tài khoản và giá trị trước/sau; lịch sử kho ghi người thực hiện; đơn lưu người tạo và lịch sử trạng thái.
- Công cụ sao lưu đồng bộ hai database, kiểm tra checksum và khôi phục sang thư mục mới; có hướng dẫn demo độc lập.
- Danh sách sản phẩm, tìm kiếm và phân trang trên giao diện; tạo/sửa tên và giá, ngừng bán/mở bán lại; điều chỉnh tồn có kiểm tra phiên bản.
- Đăng nhập và đăng xuất, ba vai trò nhân viên, phiên 8 giờ và CSRF cho thao tác ghi. Quản trị viên có thể khóa hoặc mở lại tài khoản nhân viên.
- Giỏ nháp riêng theo tài khoản, giữ sau khi tải lại trang; xem lại đơn trước khi xác nhận. Giữ khóa chống trùng để thử lại yêu cầu chưa rõ kết quả.
- Giao diện thích ứng màn hình nhỏ; sản phẩm ngừng bán bị chặn cả ở server.
- Client tạo đơn một hoặc nhiều sản phẩm.
- Order Service dùng gRPC `CheckStock` và `DeductStock` với deadline.
- Trừ toàn bộ đơn trong một transaction; thiếu bất kỳ sản phẩm nào thì không trừ dòng nào.
- Trạng thái `Pending`, `Accepted`, `Rejected`, `Cancelling`, `Cancelled`; tra cứu chi tiết, tìm tên khách/mã đơn, lọc trạng thái và phân trang trên server.
- Hai database riêng; Order Service không đọc/ghi bảng tồn kho.
- `Idempotency-Key` chống tạo trùng đơn; biên nhận theo OrderId chống trừ hàng lặp khi retry.
- Tự xử lý lại đơn Pending khi Inventory phục hồi; xem lịch sử nhập/trừ kho có phân trang và mở đơn liên quan, dữ liệu được lấy qua gRPC từ Inventory DB.

## Kiểm thử

Chạy toàn bộ quy trình restore, build và kiểm tra bằng một lệnh:

```sh
python3 scripts/verify.py
```

Nếu đã restore thành công, dùng `python3 scripts/verify.py --no-restore`. Quy trình dừng khi có lỗi; kiểm tra trên dữ liệu/cổng tạm. Gồm kiểm thử khởi động, đóng gói, kiểm tra gói sao lưu, giỏ nháp và tích hợp. Nếu muốn chạy từng bộ, build trước rồi chạy:

```sh
python3 scripts/test_integration.py
python3 scripts/test_bootstrap.py
python3 scripts/test_services.py
python3 scripts/test_operations.py
dotnet tests/CircuitBreaker/bin/Debug/net10.0/CircuitBreaker.dll
node scripts/test_draft.mjs
```

### Kiểm thử tải cục bộ

```sh
python3 scripts/test_load.py --orders 100 --workers 12
python3 scripts/test_load.py --orders 1000 --workers 12
```

Mỗi lần chạy tạo cửa hàng tạm và hai tiến trình riêng, khởi tạo tồn bằng một nửa số đơn. Mỗi đơn mua một sản phẩm. Công cụ kiểm tra số đơn duy nhất, số chấp nhận, số từ chối, tồn cuối và kết quả đối soát. Thời gian đo bao gồm yêu cầu HTTP tạo đơn, loại trừ khởi động, đăng nhập và đối soát. `--workers` là số luồng gửi đồng thời, `--orders` là tổng số đơn. Chỉ dùng các số đo này để so sánh trên cùng môi trường.

### Kiểm thử tích hợp

Script khởi động hai tiến trình .NET thật trên cổng tạm, dùng gRPC thật và hai database tạm. Bộ kiểm tra hiện định nghĩa 133 ca về nghiệp vụ, cạnh tranh tồn, retry, dữ liệu sau restart, tìm kiếm/lịch sử, đăng nhập/phân quyền, sản phẩm ngừng bán, khóa gRPC, nâng cấp schema, danh tính người thao tác, thống kê, đổi mật khẩu/thu hồi phiên và sao lưu/khôi phục cả hai dịch vụ. Xem các lần kiểm tra trước trong [verification.md](docs/verification.md). Kiểm tra giỏ nháp cần Node.js và không cài thêm thư viện. `test_bootstrap.py` chạy runner trên dữ liệu mới, đăng nhập cả ba vai trò, rồi kiểm tra khởi động lại không tạo trùng dữ liệu. Các kiểm thử dùng thư mục và cổng tạm; dữ liệu demo của bạn không bị thay đổi.

## API

| Method | Endpoint | Chức năng |
| --- | --- | --- |
| GET | `/auth/csrf` | Lấy CSRF token và cookie trước đăng nhập |
| POST | `/auth/login` | Đăng nhập bằng username/password |
| GET | `/auth/me` | Tài khoản và vai trò hiện tại |
| POST | `/auth/logout` | Thu hồi phiên đăng nhập |
| POST | `/auth/password` | Đổi mật khẩu tài khoản hiện tại; thu hồi mọi phiên; body currentPassword, newPassword |
| POST | `/orders` | Admin/Sales tạo đơn; bắt buộc Idempotency-Key |
| GET | `/orders/{id}` | Chi tiết, người tạo, trạng thái, số lần xử lý và lần thử kế tiếp |
| GET | `/orders/{id}/events` | Lịch sử tạo và hoàn tất đơn |
| GET | `/dashboard` | Thống kê đơn, kho và 10 cập nhật trong `orders.recent`. Vẫn trả số liệu đơn khi kho gián đoạn |
| GET | `/products` | Sản phẩm và tồn hiện tại, lấy qua gRPC |
| POST | `/orders/{id}/cancel` | Admin/Sales hủy toàn bộ đơn đã chấp nhận, cần reason |
| GET | `/orders/period` | Từ from đến trước until, mili giây Unix |
| GET, POST, PATCH | `/customers`, `/customers/{id}` | Admin/Sales quản lý hồ sơ, xem đơn bằng GET /customers/{id}/orders |
| GET, POST, PATCH | `/directory`, `/directory/{id}` | Danh mục và nhà cung cấp, Sales chỉ đọc danh mục |
| GET | `/products/{id}/image` | Ảnh JPEG nếu có |
| POST | `/warehouse/documents` | Phiếu nhập, xuất hoặc kiểm kê của Admin/Warehouse |
| GET | `/warehouse/ledger` | Sổ kho Admin/Warehouse theo from, until, page, 500 dòng/trang |
| GET, POST, PATCH | `/staff`, `/staff/{id}` | Admin quản lý nhân viên |
| GET | `/system/traces` | Admin tra cứu các bước xử lý và thống kê gRPC |
| GET | `/system/recovery` | Admin tra cứu lỗi và đơn chờ |
| POST | `/system/recovery/{id}/retry` | Admin lên lịch thử lại, HTTP 202 khi đã ghi nhận |
| GET | `/system/reconciliation` | Admin so sánh đơn với biên nhận và biến động kho |
| GET | `/services`, `/activity` | Admin theo dõi dịch vụ và hoạt động |
| PATCH | `/settings` | Admin đổi name, low, high |
| GET | `/orders` | 100 đơn gần nhất (giữ tương thích) |
| GET | `/orders/search` | q, status, sort, page, pageSize. Trả items, total, totalAll, page, pageSize |
| GET | `/products/{id}/movements` | Lịch sử nhập/trừ có tài khoản; page và pageSize |
| GET | `/products/{id}/events` | Nhật ký tạo/sửa/điều chỉnh gồm trước/sau và tài khoản; page và pageSize |
| POST | `/products` | Admin/Warehouse tạo sản phẩm qua Inventory gRPC |
| PATCH | `/products/{id}` | Admin/Warehouse sửa thông tin, danh mục, đơn vị, ảnh và trạng thái bán kèm version |
| PATCH | `/products/{id}/stock` | Admin/Warehouse điều chỉnh tồn; body gồm delta, version, reason |
| GET | `/health/ready` | Kiểm tra Order API kết nối được Inventory qua gRPC |

Các API nghiệp vụ yêu cầu đăng nhập. Client API cần giữ cookie xuyên các bước:

1. `GET /auth/csrf`, lưu cookie và trường `token`.
2. `POST /auth/login` với JSON `username`, `password` và header `X-CSRF-TOKEN` vừa lấy.
3. Lấy lại token bằng `GET /auth/csrf` sau khi đăng nhập, vì danh tính đã thay đổi.
4. Gửi cookie cho các request tiếp theo; thao tác ghi phải có `X-CSRF-TOKEN`. Khi tạo đơn, thêm `Idempotency-Key` từ 8–100 ký tự chữ/số/`-`/`_`.

Body tạo đơn (thay PRODUCT_UUID bằng ID từ GET /products):

```json
{"customerName":"Nguyễn An","items":[{"productId":"PRODUCT_UUID","quantity":2}]}
```

HTTP 401: cần đăng nhập; 403: thiếu quyền; 400 cũng có thể do CSRF không hợp lệ. Xem `scripts/test_integration.py` để biết ví dụ client Python quản lý cookie/token đầy đủ.

HTTP 201: đã tạo đơn có kết quả nghiệp vụ, **phải đọc trường status** để phân biệt Accepted/Rejected. HTTP 202: Pending, tiếp tục tra cứu theo Location. Gửi lại cùng tài khoản, key và nội dung trả cùng đơn; cùng key nhưng khác nội dung trả 409. HTTP 400: dữ liệu không hợp lệ; 404: không tìm thấy; 503: Inventory chưa sẵn sàng cho thao tác sản phẩm. Giá tiền là số nguyên VNĐ, do Inventory xác nhận; tổng tiền chỉ tính cho đơn Accepted.

Tra cứu nâng cao với `/orders/search?q=An&status=Accepted&sort=oldest&page=1&pageSize=10`. Dùng `sort=oldest` để lấy đơn cũ nhất trước hoặc `sort=newest` (mặc định) để lấy đơn mới nhất trước. Tìm kiếm chuỗi con không phân biệt hoa/thường (kể cả tiếng Việt), có phân biệt dấu; `%` và `_` được tìm như ký tự thường. Bỏ status để lấy mọi trạng thái. q tối đa 100 ký tự, page từ 1 đến 1.000.000, pageSize từ 1 đến 100; sai giới hạn trả 400. Count và items được đọc từ cùng snapshot trong một request; khi có đơn mới giữa hai lần xem trang, vị trí có thể dịch chuyển vì sử dụng offset pagination.

Hợp đồng đầy đủ: [inventory.proto](src/Inventory.Contracts/Protos/inventory.proto).

## Đóng gói mã nguồn

Sau khi kiểm tra và commit mọi thay đổi:

```sh
python3 scripts/package_release.py
```

Gói ZIP và file SHA-256 được tạo trong `artifacts/`, tên theo **dự án và commit**, không theo tuần. Công cụ chỉ xuất source tại HEAD, từ chối working tree chưa sạch, symlink và đường dẫn dữ liệu/khóa/binary sinh ra. Không lấy thư mục `data/`, backup hoặc mật khẩu demo. Đây là kiểm tra đường dẫn, không thay thế việc rà nội dung trước khi công khai.

Giải nén ZIP vào thư mục mới. Chọn “Chạy nhanh bằng Docker Compose” hoặc “Chạy trên máy” để build từ mã nguồn. Đối chiếu checksum trước khi dùng (macOS/Linux: `shasum -a 256 <ten-goi.zip>`). Công cụ không ghi đè gói có sẵn; dùng `--output artifacts/ban-khac` để chọn thư mục mới.

## Xử lý lỗi khởi động

- **Local port … is unavailable**: dừng bản đang chạy hoặc chọn ba cổng khác bằng `--port`, `--grpc-port`, `--health-port`.
- **HTTP/2 is disabled**: bỏ biến môi trường tắt HTTP/2 dùng riêng cho restore; gRPC cần HTTP/2.
- **Invalid demo-accounts.json**: khôi phục file cấu hình gốc. Không xóa file này để tạo mật khẩu mới trên DB đã có.
- **Build output is missing**: chạy restore và build trước.
- Khi gặp **Startup check failed**, xem lỗi dịch vụ phía trên. Lệnh chạy chỉ dừng các tiến trình do chính lệnh đó khởi động.

## Demo riêng và sao lưu/khôi phục

Để chuẩn bị bộ dữ liệu demo mới mà không xóa dữ liệu đang dùng, dừng runner cũ bằng Ctrl+C rồi chạy:

```sh
python3 scripts/run.py --data-dir data/demo-moi
```

Runner tự tạo 6 sản phẩm, 3 tài khoản và mật khẩu mới trong thư mục vừa chọn. Thêm `--no-seed` nếu muốn danh mục trống. Nếu chạy song song với bản mặc định, chọn ba cổng khác nhau bằng `--port 5280 --grpc-port 5282 --health-port 5281`. Không xóa file mật khẩu của một database đang có; runner sẽ từ chối tạo mật khẩu thay thế không khớp tài khoản.

Từ thư mục gốc dự án, sao lưu dữ liệu mặc định:

```sh
python3 scripts/backup.py create --data-dir data --output backups/ban-demo-01
```

Công cụ lấy khóa ghi của cả Order DB và Inventory DB rồi sao chụp bằng SQLite Backup API. Nên dừng runner trong buổi demo trước khi sao lưu để tránh gián đoạn thao tác ghi; công cụ vẫn kiểm tra và khóa dữ liệu nếu service còn chạy. Output phải là thư mục mới nằm ngoài thư mục dữ liệu nguồn. Đừng tự copy riêng một file DB khi dịch vụ đang chạy.

Có thể kiểm tra gói trước khi dùng, không khôi phục hoặc xóa phiên trong gói:

```sh
python3 scripts/backup.py verify --backup backups/ban-demo-01
```

Lệnh kiểm tra manifest, đường dẫn, SHA-256, cấu trúc/integrity hai DB và file cấu hình. File hỏng hoặc cấu hình không hợp lệ làm lệnh trả mã lỗi. Đây không phải chứng thực nguồn gốc gói; chỉ dùng bản sao lưu do bạn quản lý.

Khôi phục vào **thư mục chưa tồn tại**, giữ nguyên dữ liệu gốc:

```sh
python3 scripts/backup.py restore --backup backups/ban-demo-01 --destination data/khoi-phuc-01
python3 scripts/run.py --data-dir data/khoi-phuc-01 --port 5280 --grpc-port 5282 --health-port 5281 --no-seed
```

Mở http://localhost:5280 và đăng nhập bằng thông tin trong `data/khoi-phuc-01/demo-accounts.json`. Phiên đăng nhập cũ bị thu hồi; khóa cookie được tạo mới. Đơn Pending trong bản sao lưu tiếp tục phục hồi bằng cùng OrderId, không tạo lại đơn bằng tay.

Gói sao lưu chứa hai DB và file thông tin tài khoản, kèm SHA-256 để phát hiện hỏng file. SHA-256 không chứng minh nguồn gốc; chỉ khôi phục gói do bạn quản lý. Gói không mã hóa, cần lưu riêng tư; `backups/` và `data/` được Git bỏ qua. Không đưa gói này lên repository công khai.

## Diễn tập trước khi demo

Sau khi build, chạy với một thư mục **chưa tồn tại**:

```sh
python3 scripts/rehearse.py --output data/dien-tap-moi
```

Công cụ khởi động hai service trên cổng tạm, tạo bộ dữ liệu riêng và thực hiện 12 bước qua API thật: đăng nhập ba vai trò, tạo sản phẩm, nhập kho, chấp nhận/từ chối đơn, gửi lại không trừ lặp, quyền API, lịch sử, sao lưu và khôi phục. Kết thúc sẽ dừng các tiến trình diễn tập, giữ dữ liệu để bạn kiểm tra:

- `data/dien-tap-moi/result.json`: kết quả từng bước và thời gian chạy tự động.
- `data/dien-tap-moi/data/`: dữ liệu trước khôi phục.
- `data/dien-tap-moi/backup/`: gói sao lưu riêng tư.
- `data/dien-tap-moi/restored/`: dữ liệu đã khôi phục.
- `data/dien-tap-moi/services.log`: log để xử lý lỗi nếu có.

Có thể mở bộ đã khôi phục trên các cổng riêng:

```sh
python3 scripts/run.py --data-dir data/dien-tap-moi/restored --port 5280 --grpc-port 5282 --health-port 5281 --no-seed
```

Mở http://localhost:5280. Mật khẩu nằm trong `data/dien-tap-moi/restored/demo-accounts.json` trên máy. Đừng đưa thư mục diễn tập lên GitHub. Công cụ từ chối thư mục đầu ra đã có; mỗi lần diễn tập chọn tên mới, không xóa dữ liệu cũ. Đây là diễn tập API tự động, không phải video hoặc bằng chứng bạn đã luyện thuyết trình.

## Tài liệu và tiến độ

- [Kế hoạch thực hiện và đối chiếu đề bài](docs/plan.md).
- [Kiến trúc và tính nhất quán dữ liệu](docs/architecture.md).
- [Kịch bản demo](docs/demo.md).
- [Kết quả kiểm chứng](docs/verification.md).

Đây là bản chạy local có đăng nhập/phân quyền. Hủy đơn hoàn toàn bộ hàng. Chưa hỗ trợ trả một phần, TLS giữa các dịch vụ hoặc triển khai Internet. SQLite được chọn cho bản local; nếu môn học bắt buộc SQL Server/PostgreSQL thì cần chuyển database và kiểm thử lại. Không gọi bản này là hệ thống production hoàn thiện.
