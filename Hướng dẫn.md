# Mây Link cho Windows x64

Mây Link (trước đây là May AI Remote) điều khiển máy Windows ở xa qua mạng riêng Tailscale. Bản 0.6.1 dùng cùng một bộ cài trên mọi máy: máy nào cũng có thể điều khiển máy khác hoặc nhận kết nối. Tên sản phẩm nằm ở một chỗ, `Brand.cs`; đổi tên chỉ cần sửa tệp đó.

## Cài đặt và chuyển từ May AI Remote 0.4.x

1. Thoát May AI Remote bản cũ (đóng cửa sổ, ngắt phiên đang mở).
2. Chạy `MayLink-Setup.exe` và bấm **Cài đặt**. Máy đã cài bản cũ chỉ cập nhật phần app (tường lửa cho clipboard, khởi động cùng Windows, lối tắt, mục gỡ cài đặt); Sunshine, driver màn hình ảo và cấu hình phát hình không bị đụng.
3. Bộ cài chép cặp ghép, mã clipboard, quyền thiết bị, mật khẩu máy phát nội bộ, Moonlight và cấu hình hình ảnh từ `%LOCALAPPDATA%\MayAiRemote` sang `%LOCALAPPDATA%\MayLink`. Thư mục cũ được giữ nguyên để có thể quay lại; xóa tay khi đã dùng ổn.
4. Máy cài mới hoàn toàn: chạy bộ cài, rồi trên máy muốn điều khiển mở **Thiết bị → Bật nhận kết nối**.

Gỡ cài đặt: **Trợ giúp → Gỡ cài đặt** hoặc Windows Settings → Apps. Tệp trong `Received`, Sunshine, Tailscale và driver màn hình được giữ lại.

## Ghép hai máy

1. Nối hai máy vào cùng mạng Tailscale.
2. Trên máy muốn điều khiển: **Thiết bị → Bật nhận kết nối**, chọn màn hình hiện tại hoặc màn hình ảo, rồi **Máy được phép** → chọn máy sẽ điều khiển → **Cho phép**.
3. Đặt cùng một **mật khẩu ghép máy** trên hai máy: bộ cài hỏi khi cài, hoặc vào **Cài đặt → Mật khẩu ghép máy**. Mật khẩu dài ít nhất 8 ký tự, gõ hai lần.
4. Trên máy điều khiển: **Kết nối → Tìm máy**, chọn máy đích, bấm **Ghép máy**. Xong. Sau đó bấm **Kết nối**.

Mật khẩu ghép từ bản 0.6.1:

- Máy điều khiển gửi mã PIN của Moonlight sang máy kia qua kênh có xác thực bằng mật khẩu (cổng TCP 21422, chỉ trong mạng Tailscale, chỉ app Mây Link trên máy nhận kết nối nghe cổng này). Máy kia kiểm tra mật khẩu, kiểm tra địa chỉ gửi là máy Windows cùng tài khoản Tailscale và đúng là địa chỉ đang chờ ghép trong Sunshine, rồi tự duyệt.
- Không lưu mật khẩu gốc. App chỉ giữ một khóa suy ra từ mật khẩu, mã hóa theo tài khoản Windows (`App\pairing-password.dpapi`). Khóa không vào nhật ký, `settings.txt` hay gói xuất nhật ký.
- Sai mật khẩu: máy điều khiển báo "Sai mật khẩu ghép". Sai 5 lần trong 10 phút thì máy kia tạm khóa ghép từ địa chỉ đó 10 phút.
- Chưa đặt mật khẩu, hoặc máy kia chưa cập nhật: vẫn dùng mã PIN như cũ (máy kia mở **Thiết bị → Máy được phép**, chọn máy, nhập PIN, **Duyệt PIN**).
- Lượt ghép bị kẹt (Moonlight báo lỗi 409 "pairing session with this uniqueid already exists"): trước mỗi lần ghép, máy điều khiển nhờ máy kia bỏ lượt chờ cũ của chính nó; nếu không thấy yêu cầu thì tự thử lại một lần. Máy nhận kết nối cũng tự bỏ lượt chờ quá 2 phút hoặc lượt cũ khi cùng máy ghép lại. Cặp đã ghép xong không bị xóa.

## Dùng hằng ngày

- **Kết nối**: trạng thái máy đích (trực tuyến, đang trong phiên), nút Kết nối/Về phiên/Ngắt phiên, chất lượng phiên gần nhất (FPS hiển thị, thời gian xử lý ở máy đích, độ trễ mạng) và các thao tác trên máy đích: Trình quản lý tác vụ, Khóa máy đích, Khởi động lại máy đích (hỏi lại, chờ 15 giây), Đánh thức (Wake-on-LAN, chỉ có tác dụng khi hai máy cùng LAN).
- **Truyền tệp**: kéo thả tệp hoặc thư mục vào cửa sổ, hoặc chọn tệp/thư mục; có thanh tiến trình. Bên nhận đặt sẵn tệp vào clipboard và báo trên khay; dán bằng Ctrl+V trong Explorer. Trong phiên, nút **Gửi tệp** trên thanh điều khiển làm việc tương tự.
- **Clipboard chung**: mọi lần copy (phím tắt, chuột phải, menu, Explorer) đều được gửi sang máy kia: chữ Unicode, ảnh, tệp, thư mục. Dữ liệu trình quản lý mật khẩu và clipboard tạm của EVKey/UniKey không được gửi. Một lần tối đa 16 GiB, 50.000 mục; trên 2 GB app hỏi trước. Tốc độ gửi tệp giới hạn khoảng 12 MiB/s để video không giật.
- **Gõ tiếng Việt**: ở chế độ Làm việc, khi EVKey/UniKey/OpenKey chạy trên máy điều khiển, chữ có dấu được gửi thẳng sang máy đích theo đúng thứ tự. Tổ hợp Ctrl/Alt/Win vẫn đi đường thường. Không bật bộ gõ ở cả hai máy cùng lúc. Cửa sổ chạy quyền Administrator trên máy đích không nhận chữ qua đường này; khi đó dùng bộ gõ trên máy đích.
- **Cài đặt**: ngôn ngữ (Tiếng Việt/English), giao diện (theo Windows/sáng/tối), khởi động cùng Windows, độ phân giải (theo màn hình đã chọn hoặc cố định), màn hình hiển thị phiên (khi máy có nhiều màn), kiểu cửa sổ (toàn màn hình không viền, toàn màn hình độc quyền, cửa sổ), FPS, chế độ Làm việc/Chơi game, codec, bitrate, chữ sắc nét 4:4:4, tự chỉnh màn hình ảo máy đích theo độ phân giải và FPS, hiện FPS/độ trễ trong phiên, âm thanh phát ở máy này hoặc máy đích, tắt tiếng khi rời cửa sổ phiên.
- **Khay hệ thống**: đóng cửa sổ chỉ ẩn app; menu khay có Mở, Kết nối/về phiên, Ngắt phiên, Gửi tệp, Gửi tệp lớn đang chờ, Trạng thái, Cài đặt, Thoát. Thông báo khi kết nối, ngắt, mất đường truyền và khi chép tệp xong.
- **Trợ giúp**: Xuất nhật ký (tệp zip trên Desktop, không chứa mã ghép hay mật khẩu), Sao chép chẩn đoán, Mở thư mục nhật ký, Gỡ cài đặt.
- **Giới thiệu**: phiên bản, thành phần và giấy phép, Kiểm tra cập nhật (đọc bản phát hành mới nhất của kho GitHub; kho đang để riêng tư thì báo không kiểm tra được; app chỉ mở trang phát hành, không tự tải hay chạy gì).

Phím tắt trong phiên: Ctrl+Alt+Shift+D về máy này, Q ngắt phiên, Z nhả chuột và bàn phím, X đổi toàn màn hình/cửa sổ, S bật/tắt số đo. **Ctrl+Alt+1** chuyển qua lại giữa máy đang ngồi và phiên (chưa có phiên thì kết nối máy chính, đặt bằng nút **Đặt làm máy chính** ở trang Kết nối). Ctrl+Alt+1 và Ctrl+Alt+Shift+Q do app nhận, không gửi sang máy đích. Win và Alt+Tab được gửi sang máy đích khi phiên toàn màn hình. Windows giữ Ctrl+Alt+Delete cho màn hình bảo mật nên không gửi được.

Giới hạn đã biết: Sunshine phát một màn hình của máy đích mỗi phiên (chọn màn hình ở máy điều khiển thì được, chọn màn hình ở máy đích thì chưa). Nhiều máy đích cùng lúc: mỗi lúc một máy.

## Điện thoại

1. Kết nối Android hoặc iOS vào cùng mạng riêng Tailscale và cài Moonlight trên điện thoại.
2. Trên máy nhận kết nối, mở **Điện thoại**, chọn điện thoại trong danh sách rồi bấm **Cho phép**. Quyền tường lửa chỉ áp dụng cho địa chỉ Tailscale của thiết bị được chọn.
3. Trong Moonlight trên điện thoại, thêm địa chỉ hiển thị trong cửa sổ **Điện thoại**. Nhập mã PIN hiện trên điện thoại vào cửa sổ đó rồi chọn **Desktop** trên điện thoại.

Đồng bộ clipboard chữ và file của Mây Link hiện dành cho hai máy Windows. Trên điện thoại, Moonlight dùng đường truyền do Tailscale chọn trong phiên.

## Lịch sử kiểm thử và số đo (0.3.x - 0.5.0)

Các mục dưới đây ghi lại kết quả của các bản trước, khi sản phẩm còn tên May AI Remote.

### Kiểm thử các bản trước

1. Mở một phiên 120 FPS và một phiên 165 FPS, cùng độ phân giải và hoạt động. Mỗi phiên thử cuộn code, kéo cửa sổ và một đoạn game có chuyển động liên tục.
2. Bật **Hiện FPS và độ trễ** để xem FPS nhận và FPS hiển thị trên cửa sổ phiên. Phím **Ctrl+Alt+Shift+S** bật hoặc tắt lớp số đo. Kết thúc hai phiên rồi mở **Thống kê** để so sánh FPS, khung bị mất, độ trễ mạng và thời gian giải mã. Các số này chưa bao gồm toàn bộ thời gian từ thao tác đến hình.
3. Trong mỗi phiên, đổi cửa sổ bằng Alt+Tab, kiểm tra hình vừa màn laptop, rồi giữ phiên AI chạy trên cùng màn hình khi ngắt. Thử Ctrl+C/Ctrl+V chữ tiếng Việt và một file nhỏ ở cả hai chiều.
4. Thử lại ngoài LAN khi laptop dùng mạng khác. Xác nhận app chọn route trực tiếp, hoặc từ chối phiên nếu route trực tiếp không có.
5. Bản 0.5.0: làm theo danh sách thử tay trong PLAN-0.5.md mục 6 (gõ tiếng Việt khi bật và tắt EVKey, copy bằng chuột phải, thư mục, tệp khoảng 1 GB, ảnh, khởi động lại máy đích).

### Phần đã xác nhận và còn chờ

- PC cài bộ stream có chữ ký thành công. Driver ảo hiện có vẫn hoạt động, và Windows chấp nhận 120, 165 Hz ở 2560×1600 và 1920×1200. Intel Quick Sync được engine phát hiện với H.264 và HEVC. API ghép PIN nội bộ xác thực bằng chứng chỉ được ghim.
- Test tự động của 0.5.0 (loopback, không gõ phím thật): chữ Unicode có emoji, ảnh, thư mục lồng nhau có tên tiếng Việt và thư mục rỗng, tiến trình gửi/nhận, chữ nhỏ không phải chờ tệp 24 MiB đang gửi, kênh chỉ nhận chữ từ chối tệp, kênh gõ phím đúng thứ tự và từ chối mã sai, bộ định tuyến phím với bộ gõ Telex giả lập (ra "tiêng viêt đâ"), Ctrl+C và Alt+Tab không bị chặn, cấu trúc SendInput Unicode và cặp surrogate, chặn tên tệp nguy hiểm. Chưa thử trên hai máy thật.
- Test tự động đi qua TCP loopback xác nhận chữ Unicode, tên và nội dung file, mã ghép không đúng bị từ chối, cấu hình stream 120/165 và cách phân tích số liệu phiên. Bài kiểm tra ghép clipboard riêng còn xác nhận PIN sai và gói file trong lượt ghép bị từ chối, rồi dùng chính mã được cấp để thử chữ và file theo cả hai hướng.
- Moonlight chính thức ghép PIN với Sunshine và mở Desktop sống ở 2560×1600 trong môi trường kiểm thử riêng trên PC. Ở yêu cầu 120 FPS, Moonlight ghi nhận và render 76,84 FPS, thời gian decode trung bình 0,38 ms. Ở yêu cầu 165 FPS, kết quả là 66,85 FPS và 0,40 ms. Hai lượt mất 0,00% khung do mạng, với RTT loopback 1 ms. Màn hình ảo lúc đó chạy 120 Hz và PC vừa mã hóa vừa giải mã. Kết quả chưa đo trải nghiệm trên laptop hay trong game.
- Bản 0.3.6 đã được thử đầu cuối trên laptop với hai mức FPS và copy/paste hai chiều, xem các lượt đo bên dưới. Alt+Tab, chơi game và kiểm thử ngoài LAN còn chờ. RustDesk vẫn có thể dùng để vào PC.
- Giao diện PC và laptop được kiểm tra riêng ở mức DPI của PC. Bộ lọc thiết bị điện thoại đã qua kiểm thử tự động. Chưa ghép với điện thoại thật.
- File setup tự viết chưa ký mã. Các driver và gói cài thành phần của bên thứ ba được kiểm tra riêng trước khi chạy.

### Đo bổ sung trên PC

Mỗi lượt mở stream 10 giây ở bitrate 60 Mbps, chạy trong cửa sổ với V-Sync và frame pacing tắt. Màn ảo vẫn ở 2560×1600, 120 Hz. PC tiếp tục đảm nhiệm cả hai phía. Codec HEVC chạy qua Quick Sync. Nội dung là desktop đang dùng, nên số đo có thể thay đổi theo hoạt động trên PC.

| Luồng video | FPS yêu cầu | FPS render | Xử lý trung bình ở PC | Giải mã trung bình | Khung mất do jitter |
| --- | ---: | ---: | ---: | ---: | ---: |
| 2560×1600 HEVC | 120 | 80,65 | 15,8 ms | 0,38 ms | 0,12% |
| 2560×1600 HEVC | 165 | 80,93 | 15,8 ms | 0,38 ms | 0,12% |
| 2560×1600 H.264 | 165 | 66,70 | 19,0 ms | 0,37 ms | 0,15% |
| 1920×1200 HEVC | 165 | 95,24 | 10,9 ms | 0,30 ms | 0,10% |

RTT loopback là 1 ms và số khung mất do kết nối mạng là 0,00% ở cả bốn lượt. Số đo xử lý tại PC và thời gian giải mã do Moonlight báo, chưa bao gồm toàn bộ độ trễ từ thao tác đến hình.

Lượt kiểm tra riêng sau đó chỉnh màn ảo đúng bằng FPS yêu cầu cho từng lần đo, với 2560×1600, HEVC, 60 Mbps và 10 giây mỗi lần. Ở màn 120 Hz, kết quả render là **48,73 FPS**, xử lý trung bình phía phát **25,4 ms**. Ở màn 165 Hz là **41,47 FPS**, xử lý **27,8 ms**. Hai lượt mất **0,00%** khung do kết nối, RTT loopback **1 ms**. Đây là bài đo PC kiêm cả phát và nhận khi RustDesk cũng đang được dùng, nên vẫn cần lần đo trên laptop với cùng cảnh. Màn ảo đã được trả về 120 Hz sau test.

### Kết quả giữa hai máy với bản 0.3.6

Đã xác nhận 0.3.6 trên PC và laptop. Hai lượt kết nối trực tiếp trong LAN ở 2560×1600, HEVC, chế độ Làm việc và bitrate tự động. Màn ảo trên PC được kiểm tra ở đúng 120 Hz và 165 Hz tương ứng trước khi mở phiên. RustDesk vẫn chạy để điều khiển laptop trong lúc thử, nên các số dưới đây mô tả cấu hình kiểm thử này và chưa xác định trần FPS khi chỉ chạy May AI Remote.

| FPS yêu cầu | FPS đến laptop | FPS render | Xử lý trung bình ở PC | RTT trung bình | Mất khung do kết nối | Mất khung do jitter |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 120 | 51,63 | 51,20 | 21,8 ms | 9 ms | 0,00% | 0,80% |
| 165 | 53,37 | 53,34 | 19,9 ms | 4 ms | 0,00% | 0,06% |

Đã copy và dán được chữ tiếng Việt theo cả hai chiều. Đã dán file mẫu từ PC vào Explorer trên laptop. File mẫu từ laptop xuất hiện trong thư mục nhận của May AI Remote trên PC và bản dán có SHA-256 khớp nguồn. Khi EVKey và đồng bộ clipboard hoạt động, thử ba phím Telex trên PC cho ra **ấ**. Chưa xác nhận gõ Telex đầu cuối qua phiên stream. Màn ảo PC đã được trả về 120 Hz.

### Đo lại khi chỉ truyền hình bằng May AI Remote

Đã đóng phiên xem RustDesk trước khi đo và giữ dịch vụ dự phòng. Cùng hai máy qua LAN trực tiếp, HEVC 60 Mbps, cùng cảnh chuyển động, khoảng 20 giây mỗi lượt. Độ phân giải màn ảo PC giữ 2560×1600. Windows xác nhận màn ảo ở đúng 120 hoặc 165 Hz cho từng lượt. Ở hai lượt tối ưu, đổi preset Quick Sync từ mặc định sang `faster` và dùng cấu hình giảm đệm của chế độ Chơi game.

| Độ phân giải luồng | FPS yêu cầu | Chế độ | FPS render trên laptop | Xử lý trung bình ở PC |
| --- | ---: | --- | ---: | ---: |
| 2560×1600 | 120 | Làm việc, preset mặc định | 62,41 | 17,6 ms |
| 2560×1600 | 165 | Làm việc, preset mặc định | 71,26 | 18,7 ms |
| 2560×1600 | 120 | Chơi game, preset nhanh | 68,74 | 14,2 ms |
| 2560×1600 | 165 | Chơi game, preset nhanh | 74,29 | 15,8 ms |
| 1920×1200 | 165 | Chơi game, preset nhanh | 77,03 | 13,7 ms |

Cả năm lượt mất 0,00% khung do kết nối. Không thay mức khung lặp tối thiểu. Đây là FPS render ở laptop, với cảnh thử tổng hợp, chưa đo FPS của game. Sau các lượt thử, Sunshine được trả về preset mặc định và màn ảo về 120 Hz.

## Mã nguồn và biên dịch

Chạy Build.ps1 qua Windows PowerShell trong bộ nguồn. Script đọc tên sản phẩm từ Brand.cs, kiểm mọi khóa ngôn ngữ dùng trong mã có trong lang\vi.txt, dùng trình biên dịch .NET Framework của Windows để build, chạy self-test (vi/en khớp nhau, chuyển dữ liệu từ bản cũ, clipboard, cầu gõ, cập nhật, Wake-on-LAN, xuất nhật ký), kiểm cú pháp các script PowerShell rồi tạo MayLink.exe và MayLink-Setup.exe. Chữ hiển thị nằm trong lang\vi.txt và lang\en.txt. Máy khách tải bản Moonlight portable chính thức ở lần chuẩn bị đầu, không kèm binary của Moonlight hay Sunshine trong bộ nguồn này.

Nguồn backend: https://github.com/moonlight-stream/moonlight-qt/tree/v6.2.0 và https://github.com/SunshineStream/Sunshine/tree/v2026.914.233613, đều theo GPL-3.0.
