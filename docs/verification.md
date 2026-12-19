# Kết quả kiểm chứng — cập nhật 14/12/2026

## Kiểm tra kho, bán hàng và quản trị — 14/12/2026

- `python3 scripts/verify.py --no-restore` đạt toàn bộ các bước, bao gồm 123 ca tích hợp, kiểm tra giỏ nháp, khởi động lại, sao lưu và đóng gói.
- Trên dữ liệu tạm, ngắt Inventory khi đang hủy đơn rồi khởi động lại cả hai dịch vụ. Đơn chuyển sang Cancelled, hàng được hoàn đúng một lần kể cả khi thử lại đồng thời.
- Trình duyệt hiển thị 19 trang cho Admin, 13 cho Warehouse, 8 cho Sales. Phiếu nhập hai mặt hàng tăng tổng tồn từ 125 lên 129. Kiểm tra tạo đơn và hủy đơn trên bộ dữ liệu này.
- Kiểm thử hàm tạo tệp Excel kiểm tra CRC, XML, giá trị số và văn bản đặc biệt. Chưa xác nhận thao tác mở tệp đã tải trong ứng dụng Excel.

## Diễn tập và kiểm tra bàn giao — 10/12/2026

- `scripts/backup.py verify` kiểm tra gói mà không khôi phục hoặc xóa phiên trong gói. Manifest sai kiểu/JSON hỏng, file hỏng, symlink và cấu hình không dùng được bị từ chối. Giới hạn file thông tin tài khoản được đồng bộ với runner.
- **8/8 kiểm thử sao lưu đạt**. Trong đó đối chiếu hash mọi file trước/sau verify không đổi; khôi phục chỉ xóa phiên của bản phục hồi, không xóa phiên của DB nguồn; thư mục đích cũ không bị ghi đè.
- `python3 scripts/verify.py --no-restore`: toàn bộ bước đạt (lần này 34,6 giây trên máy hiện tại), build **0 warning, 0 error**, **99/99 ca tích hợp**, 5 ca runner, 5 ca đóng gói, 8 ca sao lưu, bootstrap/restart và giỏ nháp. Thời gian này không phải benchmark tải.
- `scripts/rehearse.py` đạt **12/12 bước** qua REST/gRPC thật: 3 tài khoản, tồn 5 → 7 → 5; Accepted 20.000 đồng; Rejected khi đặt 6; gửi lại không trừ thêm; quyền API; lịch sử; sao lưu; thu hồi phiên khi restore; giữ đơn/tồn và idempotency sau restore.
- Bộ diễn tập được giữ riêng ở `data/dien-tap-ban-giao-20261210/`; không thay dữ liệu demo mặc định. Thử chạy lại cùng thư mục bị từ chối, hash toàn bộ file cũ không đổi. Các tiến trình diễn tập đã dừng.
- Đã sao lưu dữ liệu demo hiện tại vào `backups/ban-giao-20261210`, sau đó verify đạt. Gói có dữ liệu và thông tin tài khoản nên chỉ lưu local, được Git bỏ qua.
- Gói source commit `fc85b5562821` được giải nén sang thư mục mới với đường dẫn vật lý nhất quán: checksum khớp, không có data/bin/obj; restore/build đạt 0 lỗi/cảnh báo; 8 ca sao lưu và **12/12 bước diễn tập từ chính gói giải nén đều đạt**. Thay đổi sau commit này để chốt v0.3.0 chỉ là README/kế hoạch/kết quả kiểm chứng.
- Môi trường xác minh vẫn là macOS với cache NuGet sẵn có; chưa kiểm tra máy Windows/Linux. Diễn tập API không phải kiểm tra thao tác UI, video hoặc bằng chứng người thực hiện đã luyện bảo vệ.
- Chưa tạo báo cáo học thuật hay slide theo yêu cầu người thực hiện. Phần luyện trình bày, ghi hình và góp ý giảng viên được giữ trạng thái chưa hoàn thành.

## Quy trình kiểm tra, khởi động và đóng gói — 10/12/2026

- `python3 scripts/verify.py --no-restore`: tất cả bước đạt trong lần chạy 32 giây trên máy hiện tại; đây là thời gian bộ kiểm thử, không phải benchmark hiệu năng hệ thống.
- Build 0 warning/0 error; kiểm tra cú pháp JS và bộ giỏ nháp đạt.
- **5/5 kiểm thử runner đạt**: cổng bị chiếm, cổng trùng, HTTP/2 bị tắt, cấu hình hỏng/không hợp lệ, DB cũ thiếu file bootstrap; không thay dữ liệu/file cũ khi báo lỗi.
- Bootstrap trên dữ liệu mới tạo 3 tài khoản, 6 sản phẩm và 2 DB; khởi động lại giữ nguyên; runner chờ readiness REST → gRPC.
- **5/5 kiểm thử đóng gói đạt**: loại dữ liệu bị ignore, đối chiếu checksum, chặn source chưa commit, file riêng tư bị track, symlink và không ghi đè gói cũ (một ca kiểm tra cả nội dung và checksum).
- **99/99 kiểm thử tích hợp đạt lại** qua lệnh kiểm tra chung, gồm phục hồi Pending, cạnh tranh tồn, sao lưu và đổi mật khẩu.
- Gói chỉ chứa mã nguồn commit, yêu cầu máy nhận có SDK/Python và restore/build; không kèm runtime, DB hoặc mật khẩu demo. Kiểm tra đường dẫn không phải quét bí mật toàn diện trong nội dung file.

### Cài từ gói mã nguồn sạch

- Gói kiểm chứng ở lượt trước xuất từ commit `f249adb6d690` (tương ứng `e0c24f21e861` sau khi đổi nội dung commit sang tiếng Việt, không đổi file). Gói có ZIP và SHA-256; không có `data`, `bin`, `obj` hay database. Phần chênh lệch khi chốt lượt đóng gói đó chỉ là README/kế hoạch/kết quả kiểm chứng.
- Lần đầu gọi restore/build bằng đường dẫn `/var/...` trong khi project reference được chuẩn hóa thành `/private/var/...`: build đạt nhưng deps.json thiếu Inventory.Contracts, dịch vụ không khởi động. Đây là kết quả thất bại đã phát hiện trong bước kiểm chứng, không bỏ qua.
- Xóa output build chỉ trong bản giải nén tạm, chuẩn hóa thư mục làm việc bằng Path.resolve(), restore/build từ cùng thư mục vật lý: đạt **0 warning, 0 error**; cả hai dịch vụ khởi động, tạo 3 tài khoản/6 sản phẩm/2 DB; restart và kiểm tra giỏ nháp đạt.
- scripts/verify.py vốn dùng ROOT.resolve() và chạy các lệnh trong thư mục đó. README thêm hướng dẫn `cd -P` khi thao tác tay trên macOS/Linux để tránh trộn đường dẫn symlink.
- Kiểm chứng trên máy macOS hiện tại với cache NuGet có sẵn; chưa phải kiểm chứng máy hoàn toàn mới, Windows hoặc Linux. Không tạo báo cáo học thuật, slide hoặc video demo trong phần việc này.

## Đổi mật khẩu và thu hồi phiên — 10/12/2026

- Build đạt, 0 warning và 0 error; cú pháp JavaScript/Python hợp lệ.
- Bộ tích hợp **99/99 ca đạt**, gồm 81 ca cũ và 18 ca mới: CSRF, xác thực, đầu vào, chống giả đối tượng, sai mật khẩu hiện tại, thu hồi hai phiên, giữ phiên tài khoản khác, từ chối mật khẩu cũ, đăng nhập bằng mật khẩu mới và lưu hash.
- Khởi động lại giữ mật khẩu mới. Sau 6 lần nhập sai liên tiếp, người dùng vẫn có thể đăng nhập và đổi mật khẩu ngay khi nhập đúng.
- Hai phiên đổi đồng thời: đúng một lần thành công, mật khẩu thắng dùng được; cả ba vai trò tự đổi mật khẩu theo cùng quy tắc.
- Sao lưu/khôi phục sau khi đổi mật khẩu cả ba tài khoản giữ đúng hash mới, dù file bootstrap còn chứa mật khẩu khởi tạo.
- Kiểm thử module giỏ nháp đạt. Dữ liệu kiểm thử nằm trong thư mục tạm, không thay mật khẩu dữ liệu demo.
- Trình duyệt: đăng nhập tài khoản tạm, mở/đóng biểu mẫu; kiểm tra bố cục desktop và viewport 390px, scrollWidth = clientWidth = 390. Luồng thay đổi mật khẩu được kiểm chứng qua API tích hợp; chưa thực hiện gửi biểu mẫu đổi mật khẩu qua trình duyệt.

## Tuần 2 — hiện thực 05/12, chốt kiểm chứng 06/12/2026

### Build và kiểm thử tích hợp

- Build toàn solution đạt, **0 warning, 0 error**.
- `python3 scripts/test_integration.py`: **81/81 ca đạt**. Gồm 59 ca tuần 1 và 22 ca mới về audit, thống kê, gián đoạn Inventory và phục hồi hai database.
- Actor lấy từ phiên đăng nhập: không cho client gửi actor giả; Warehouse nhập hàng hiện đúng ID/tên; đơn do Sales tạo vẫn ghi Sales khi worker tự xử lý sau mất kết nối.
- Nhật ký sản phẩm có snapshot trước/sau. Request sai version không thay đổi tồn, không tạo thêm bản ghi thành công. Kiểm tra phân trang, mã sản phẩm không tồn tại và quyền đọc.
- Thống kê đối chiếu danh mục và số lượng đơn thực tế trong database, gồm hơn 100 đơn. Kho ngừng bán vẫn nằm trong tổng tồn nhưng không làm tăng cảnh báo sắp hết/hết hàng.
- Khi Inventory dừng: GET /dashboard vẫn trả thống kê đơn, inventoryAvailable=false và inventory=null; tra cứu đơn vẫn hoạt động; tạo đơn trả Pending. Sau khi phục hồi, chỉ có một lần trừ hàng và đúng hai mốc trong lịch sử xử lý của đơn.
- Bản sao lưu tạo khi còn Pending giữ cả hai DB cùng mốc. Khôi phục vào thư mục mới giữ actor/lịch sử/key chống trùng; Pending tự hoàn tất, gửi lại cùng key không trừ thêm. Phiên đăng nhập cũ bị thu hồi. Từ chối thư mục đích đã tồn tại và gói bị sửa checksum trước khi tạo dữ liệu phục hồi.
- `node scripts/test_draft.mjs` đạt; cú pháp JS/Python và `git diff --check` đạt.

### Kiểm tra runner và cài mới

- `python3 scripts/test_bootstrap.py` trên dự án: đạt. Runner tạo file mật khẩu riêng tư, ba tài khoản đăng nhập được, 6 sản phẩm mẫu và hai DB riêng; restart giữ mật khẩu và không nhân đôi dữ liệu.
- Đã xuất snapshot source Git sang thư mục tạm mới, không chứa data/, bin/ hoặc obj/. Restore và build tại đó đạt, không lỗi/cảnh báo. Runner của bản xuất sạch đăng nhập được cả ba vai trò, có đúng 6 sản phẩm và không nhân đôi khi restart; kiểm tra giỏ nháp cũng đạt.
- Lần kiểm tra runner đầu của bản sạch bị ảnh hưởng do script kiểm tra truyền cờ tắt HTTP/2 của NuGet sang runtime. Đã chạy lại với cấu hình runtime đúng và đạt; README làm rõ cờ này chỉ dành cho restore. Không thay đổi code nghiệp vụ để vượt kiểm tra.
- Môi trường: macOS ARM64, .NET SDK 10, Python 3, Node.js. NuGet dùng cache gói đã tải trên máy; đây là kiểm tra source/build/dữ liệu sạch trên cùng máy, không phải chứng nhận chạy trên Windows/Linux hay tải dependencies trên máy hoàn toàn mới.

### Kiểm tra giao diện thực tế ngày 05/12

- Trang Thống kê hiển thị số liệu từ backend, thời điểm cập nhật riêng cho đơn và kho; danh sách cần bổ sung đúng sản phẩm đang bán.
- Tạo DEMO-W2: tồn 5, giá 120.000đ. Nhập +2 với lý do “Nhập demo tuần 2”, sửa giá 125.000đ; UI hiển thị admin, tồn 5 → 7 và giá 120.000 → 125.000.
- Tạo đơn ×1 Accepted 125.000đ: chi tiết có người tạo admin và lịch sử Pending → Accepted.
- Tạm ngưng tiến trình Inventory demo trong 35 giây, có cơ chế tự tiếp tục: UI hiện cảnh báo, số liệu kho là dấu gạch, vẫn thấy số đơn. Tạo thêm đơn Pending; sau Inventory phục hồi, hộp chi tiết tự chuyển Accepted, tồn DEMO-W2 giảm từ 6 xuống 5. Đã xác nhận Inventory tiếp tục chạy và giao diện đồng bộ lại.
- Sau kiểm tra này, thông báo tiếp nhận Pending được đổi thành “Đã lưu đơn… Mở chi tiết…” để tránh giữ một thông báo trạng thái cũ sau khi đơn hoàn tất. Thay đổi câu chữ đã qua kiểm tra cú pháp JS.
- Viewport 390×844: thống kê, thẻ cảnh báo và danh sách cần bổ sung không tràn ngang (scrollWidth=clientWidth=390). Đã kiểm tra hình ảnh; chưa thử trên điện thoại thật. Không có console error/warning trong lượt kiểm tra chức năng bình thường; lúc chủ động ngắt Inventory có lỗi kết nối dự kiến.

### Bảo toàn dữ liệu và phạm vi

- Dữ liệu demo gốc đã sao lưu trước nâng cấp vào thư mục backups/ riêng tư; migration không xóa dữ liệu cũ. Bản ghi cũ không được gán tác nhân giả.
- Mật khẩu, khóa nội bộ, dữ liệu và bản sao lưu không nằm trong file đưa lên GitHub.
- Còn ngoài phạm vi tuần 2: báo cáo/slide, quản trị tài khoản/đổi mật khẩu, hủy/hoàn đơn, TLS/triển khai Internet và kiểm tra tải lớn. Nhật ký ứng dụng không chống sửa bởi người có quyền trực tiếp với file DB. Bản sao lưu chưa mã hóa.

## Bổ sung tuần 1 — 03/12/2026

- Build cuối toàn solution (gồm project GrpcBoundary): **0 warning, 0 error**.
- **59/59 ca tích hợp đã đạt** với REST/gRPC/SQLite thật: gồm 37 ca trước, 19 ca đăng nhập/phân quyền/sửa sản phẩm và 3 ca bảo vệ gRPC/phiên/nâng cấp schema.
- Kiểm chứng người chưa đăng nhập bị 401; ghi thiếu CSRF bị 400; Sales không sửa kho; Warehouse không sửa danh mục/tạo đơn; Admin sửa danh mục; quyền được kiểm tra bằng HTTP trực tiếp.
- Sửa tên/giá không đổi tồn; version cũ bị từ chối; sản phẩm ngừng bán không trừ hàng; đơn đã tạo vẫn giữ tên/giá cũ; mở bán lại được; key tạo đơn tách theo tài khoản.
- Kiểm chứng hash mật khẩu, hết hạn phiên, đăng xuất và đăng nhập lại ngay sau nhiều lần nhập sai.
- `node scripts/test_draft.mjs` đạt: khôi phục giỏ và yêu cầu đang chờ, tách tài khoản, dữ liệu hỏng/không hợp lệ, xóa yêu cầu đã xong. Cú pháp JavaScript và hai script Python đã kiểm tra đạt.
- Trình duyệt: Admin đăng nhập, sửa DEMO-UI thành “Sản phẩm demo tuần 1” giá 15.000đ/ngừng bán; nút thêm bị vô hiệu hóa. Giỏ Cáp USB-C ×2 và tên khách giữ nguyên sau tải trang; xác nhận tạo đơn Accepted 300.000đ, tồn từ 50 xuống 48; đăng xuất trở về màn hình đăng nhập.
- Viewport 390×844: trang không tràn ngang (scrollWidth = clientWidth = 390). Đã kiểm tra lại CSS cuối: thẻ sản phẩm, nút sửa/kho/lịch sử, giỏ và form hiển thị đủ, không tràn ngang. Chưa kiểm tra thiết bị di động thật.
- Ba ca bổ sung đã đạt: cookie sao chép không dùng lại được sau logout; gRPC thiếu/sai khóa bị từ chối, đúng khóa được chấp nhận; database schema cũ tự nâng cấp mà không mất sản phẩm hoặc số lượng.
- Trình duyệt Sales: có giỏ và thêm vào đơn, không có sửa danh mục/điều chỉnh kho. Warehouse: có điều chỉnh kho/lịch sử, không có giỏ hoặc sửa danh mục. Đăng xuất từng tài khoản thành công; thông tin giỏ của Admin không hiện ở Sales.
- Kiểm tra các file có thể commit: không chứa mật khẩu hoặc khóa nội bộ của máy demo; data/demo-accounts.json và thư mục khóa Data Protection được Git bỏ qua. `git diff --check` đạt.


## Bản cập nhật 03/12

- Build .NET: **0 warning, 0 error**; JavaScript kiểm tra cú pháp thành công.
- `python3 scripts/test_integration.py`: **37/37 kiểm tra đạt**. Gồm 24 ca nền và 13 ca mới về tìm kiếm, bộ lọc, phân trang và lịch sử kho.
- Tạo thêm 105 đơn trong môi trường test tạm: tìm được đầy đủ, hai trang kế tiếp không trùng ID, trang cuối đủ 5 dòng; tìm được đơn cũ ngoài giới hạn 100 của endpoint cũ.
- Kiểm tra tiếng Việt hoa/thường, ký tự `%`, `_`, chuỗi giống SQL được xử lý literal; bộ lọc sai trả 400.
- Kiểm chứng lịch sử gồm tồn ban đầu, trừ theo đơn và điều chỉnh thủ công đúng một lần; có mã đơn/lý do; đơn Rejected không thêm dòng trừ kho. Lịch sử được phân trang và kiểm tra tham số qua gRPC.
- Trình duyệt: xem lịch sử DEMO-UI gồm +5, +2, -1, -2; mở đơn liên quan; tìm `DEMO SỐ LƯỢNG` với Accepted trả 1/2 đơn; chuyển Rejected trả 0; Xóa lọc trở lại 2 đơn. Không có console error/warning trong phiên này.
- Chưa kiểm tra trên điện thoại thật; kiểm tra tải lớn và cài mới nằm trong lịch tiếp theo.

## Bằng chứng bản nền ngày 02/12/2026

## Build

.NET SDK 10.0.403, macOS ARM64. `dotnet build Stockflow.slnx --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false` thành công: **0 warning, 0 error**.

## Kiểm thử tích hợp

`python3 scripts/test_integration.py`: **24/24 kiểm tra đạt**. Kiểm thử dùng hai tiến trình service thật, gRPC thật và hai database tạm riêng.

- Đọc sản phẩm qua gRPC, đơn Accepted trừ đúng tồn và chốt đúng giá.
- Gửi lại cùng Idempotency-Key trả cùng đơn; đổi nội dung bị từ chối.
- Thiếu hàng bị Rejected; đơn nhiều dòng không bị trừ một phần.
- Số lượng 0/âm, dòng trùng, thiếu key, SKU trùng, giá âm bị chặn; đơn không tồn tại trả 404.
- Điều chỉnh tồn hợp lệ thành công; phiên bản cũ và điều chỉnh gây âm tồn bị chặn.
- Browser write từ Origin khác bị chặn.
- **12 đơn đồng thời tranh 5 sản phẩm: đúng 5 Accepted, 7 Rejected, tồn bằng 0.**
- **6 lần gửi đồng thời cùng yêu cầu: một đơn, một lần trừ kho.**
- Mô phỏng ranh giới lỗi bằng cách đưa đơn đã có biên nhận Inventory về Pending trong database test khi Order Service đã dừng; khởi động lại phục hồi Accepted mà không trừ thêm. Đây là mô phỏng trạng thái sau crash, không phải bằng chứng fault-injection ở tầng mạng.
- Dừng Inventory: đơn trả 202/Pending. Bật lại: tự hoàn tất và chỉ có một biên nhận/một biến động trừ kho.
- Restart cả hai service: đơn và tồn được giữ nguyên; hai database không dùng chung bảng nghiệp vụ.

## Kiểm tra trình duyệt

Thao tác thật trên http://localhost:5180:

1. Tạo sản phẩm DEMO-UI giá 10.000đ, tồn 5 → thành công.
2. Nhập thêm 2 với lý do → tồn 7.
3. Phát hiện và sửa việc ô số lượng chưa cập nhật kịp vào giỏ. Sau sửa, nhập số lượng 2 hiển thị tạm tính 20.000đ.
4. Gửi đơn và mở chi tiết → Accepted, dòng hàng ×2, tổng 20.000đ; tồn giảm từ 6 xuống 4. (Một đơn trước khi sửa đã trừ 1.)
5. Không có console error/warning trong phiên kiểm tra.

## Giới hạn của kết quả

Đã kiểm chứng bản nền local; chưa benchmark tải lớn, chưa kiểm thử bảo mật toàn diện, chưa kiểm tra giao diện trên thiết bị di động thật, chưa triển khai Internet. Các kiểm tra 24/24 là kiểm tra tích hợp cụ thể ở trên, không phải cam kết hệ thống không còn lỗi.
