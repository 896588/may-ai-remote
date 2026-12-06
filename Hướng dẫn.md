# May AI Remote cho Windows x64

Bản thử nghiệm 0.5.0 dùng cùng một bộ cài trên các máy Windows x64. Sau khi cài, mở May AI Remote từ Start. Mỗi máy có thể điều khiển máy khác hoặc nhận kết nối.

## Ghép hai máy Windows

1. Cài cùng bản May AI Remote trên cả hai máy. Kết nối Tailscale vào cùng mạng riêng, dùng tài khoản của mình hoặc tài khoản thành viên đã được cấp quyền kết nối. Một nhóm khác dùng được cùng bộ cài trên mạng riêng của họ.
2. Trên máy muốn điều khiển, chọn **Bật nhận kết nối**, rồi chọn màn hình hiện tại hoặc màn hình ảo. Trong **Máy được phép**, chọn đúng máy sẽ điều khiển rồi bấm **Cho phép**.
3. Trên máy điều khiển, bấm **Tìm máy**, chọn máy đích rồi bấm **Ghép máy**. Duyệt mã PIN trong **Máy được phép** trên máy kia. Sau khi ghép, bấm **Kết nối**.
4. Muốn chặn kết nối mới từ một thiết bị, chọn thiết bị đó trong **Máy được phép** rồi bấm **Thu hồi**. Thiết bị đã được cấp quyền vẫn hiện khi ngoại tuyến nếu Tailscale còn liệt kê nó. Khi nâng cấp máy nhận từ 0.2.x, cấp lại quyền cho thiết bị muốn dùng.

## Cấu hình và sử dụng

- Nếu chọn màn ảo, app dùng Windows MTT làm màn hình chính. App nhận màn ảo đã có hoặc xác minh và cài driver có chữ ký. Với màn hiện tại, app dùng màn Windows đang chọn làm chính.
- Độ phân giải và Hz của màn ảo là cấu hình của máy nhận kết nối, có thể đổi trong **Màn ảo (rộng×cao@Hz)** sau khi mở lại app. Máy điều khiển chọn độ phân giải, FPS và bitrate stream. Cấu hình thử nghiệm trước đây là 2560×1600.
- Phần phát và nhận video dựa trên Sunshine v2026.914.233613 và Moonlight Qt v6.2.0, được app chuẩn bị sau khi kiểm tra bản phát hành. Không phải mở các app đó để dùng hàng ngày. Trên máy chưa có mạng riêng, Tailscale có thể cần đăng nhập một lần. Không cần mở cổng trên router. Sunshine và Tailscale chạy nền ở PC.
- Khi app chưa thấy đường Tailscale trực tiếp tới máy đích, app sẽ không mở video. Trong phiên, app tiếp tục kiểm tra đường và đóng phim stream nếu hai lần kiểm tra liên tục mất tuyến trực tiếp. Có thể có một khoảng chuyển tuyến ngắn trước khi phát hiện. Nếu mạng bên ngoài chặn đường trực tiếp, app ưu tiên báo lỗi thay vì mở qua relay.
- Mỗi lần ghép chỉ duyệt yêu cầu PIN đang chờ từ đúng thiết bị được chọn. App lưu riêng mã clipboard cho từng máy đã ghép. Mỗi app có một đối tác clipboard hoạt động tại một thời điểm. Hai đầu cần được chính sách mạng riêng cho phép kết nối hai chiều. Chia sẻ một máy sang mạng Tailscale khác theo chế độ mặc định có thể chặn chiều ngược cần cho clipboard và ghép.
- **Làm việc** dùng chuột tuyệt đối, điều tiết khung hình và V-Sync. **Chơi game** dùng chuột tương đối, giảm đệm và tắt V-Sync. Trong **Hình ảnh**, chọn độ phân giải, FPS, HEVC hoặc H.264, và bitrate. Hai đầu cần hỗ trợ codec đã chọn. Khi so FPS giữa hai phiên, giữ nguyên độ phân giải, codec, bitrate và chế độ. Lựa chọn bitrate **Tự động** có thể dùng mức thực tế khác nhau.
- Trong phiên đang focus, Alt+Tab được cấu hình gửi vào máy nhận. Dùng **Ctrl+Alt+Shift+D** để thu nhỏ phiên và làm việc trên máy điều khiển. Bấm biểu tượng stream trên thanh tác vụ để quay lại. **Ctrl+Alt+Shift+Q** ngắt phiên, **Ctrl+Alt+Shift+Z** nhả điều khiển, và **Ctrl+Alt+Shift+X** chuyển giữa toàn màn hình và cửa sổ.
- Từ bản 0.3.3, **Về máy này** trên thanh **Điều khiển** thu nhỏ stream. Nút **Về phiên** trong app mở lại stream đang chạy. **Ngắt phiên** kết thúc kết nối. Thanh này dùng chế độ toàn màn hình không viền để Windows vẽ được trên hình stream. Khi chơi game đang khóa chuột, dùng **Ctrl+Alt+Shift+Z** trước khi bấm nút trên thanh hoặc **Ctrl+Alt+Shift+D** để thu nhỏ thẳng. Tắt **Hiện thanh điều khiển trong phiên** trong Tùy chọn để dùng toàn màn hình độc quyền.
- Bản 0.3.4 chỉ hiện một nút mũi tên khi thanh điều khiển thu gọn. Bấm mũi tên để mở các nút trong phiên. Thanh tự thu khi chuột rời khỏi nó.
- Thanh điều khiển bám sát mép trên màn hình. Tay nắm khi thu gọn cao 19 điểm ảnh ở mức scale 100%. Nút **Tác vụ** mở Trình quản lý tác vụ trên máy đang điều khiển nếu cả hai dùng 0.4.1 và đã bật clipboard. Nút này gửi yêu cầu cố định và không mô phỏng Ctrl+Alt+Delete. Windows yêu cầu chính sách và quyền riêng cho chuỗi phím bảo mật đó.
- **Gõ tiếng Việt (0.5.0).** Moonlight chỉ gửi phím thô nên chữ có dấu do EVKey/UniKey tạo ra trên máy điều khiển bị mất. Từ 0.5.0, khi cửa sổ phiên ở trước, chế độ **Làm việc** và bộ gõ kiểu EVKey/UniKey/OpenKey đang chạy, app gửi phím gõ chữ cùng chữ có dấu của bộ gõ sang máy đích qua kênh riêng đã ghép, đúng thứ tự, rồi máy đích gõ lại bằng Unicode. Tổ hợp có Ctrl, Alt hoặc Win (Ctrl+C, Alt+Tab, Ctrl+Alt+Shift+Q…) vẫn đi đường Moonlight. Tắt tùy chọn **Gõ tiếng Việt bằng bộ gõ máy này** trong **Hình ảnh** nếu muốn dùng bộ gõ trên máy đích; khi đó nên tắt bộ gõ máy điều khiển trong phiên (danh sách loại trừ của EVKey hoặc chế độ E). Chế độ **Chơi game** luôn gửi phím thô.
- Không nên bật bộ gõ ở cả hai máy cùng lúc. App máy đích chạy quyền người dùng nên không gõ được chữ vào cửa sổ chạy quyền Administrator; với cửa sổ đó, dùng bộ gõ trên máy đích.
- **Clipboard (0.5.0).** App theo dõi mọi thay đổi clipboard của Windows, không chỉ Ctrl+C: copy bằng chuột phải, menu, nút Copy, Explorer đều được gửi. Gửi được chữ Unicode, ảnh (Print Screen, ảnh trong trình duyệt), tệp và thư mục có thư mục con. Dữ liệu từ trình quản lý mật khẩu (đánh dấu không đưa vào lịch sử clipboard) và clipboard do EVKey/UniKey dùng tạm không được gửi.
- Tệp nhận về nằm trong Local AppData\MayAiRemote\Received và được đặt sẵn vào clipboard khi nhận xong; dán bằng Ctrl+V trong Explorer. Tiến trình hiện ở biểu tượng khay và mục Clipboard. Một lần chép tối đa 16 GiB và 50.000 mục; trên 2 GB app hỏi trước (bấm thông báo hoặc mục **Gửi tệp lớn đang chờ** trên khay). Tốc độ gửi tệp giới hạn khoảng 12 MiB/s để video không giật. Liên kết tượng trưng (symlink, junction) được bỏ qua. Tên tệp Windows không cho phép bị từ chối ngay ở máy gửi.
- Clipboard và kênh gõ chạy cả khi Tailscale đi qua relay: Tailscale đã mã hóa đầu cuối và mỗi kết nối đều xác thực bằng mã ghép. Chữ nhỏ vẫn đi ngay trong lúc đang chép tệp lớn.
- Cả hai máy phải cùng lên 0.5.0 (giao thức MAI-CLIP-3). Mã ghép cũ dùng lại được, không cần ghép lại.
- **Khay hệ thống (0.5.0).** Đóng cửa sổ chỉ ẩn app xuống khay; clipboard và kết nối vẫn chạy. Thoát hẳn bằng menu **Thoát** trên khay. Khi khởi động cùng Windows, app vào thẳng khay. Nhật ký ở Local AppData\MayAiRemote\Logs (mục **Nhật ký** trên khay), giữ 14 ngày.

## Điện thoại

1. Kết nối Android hoặc iOS vào cùng mạng riêng Tailscale và cài Moonlight trên điện thoại.
2. Trên máy nhận kết nối, mở **Điện thoại**, chọn điện thoại trong danh sách rồi bấm **Cho phép**. Quyền tường lửa chỉ áp dụng cho địa chỉ Tailscale của thiết bị được chọn.
3. Trong Moonlight trên điện thoại, thêm địa chỉ hiển thị trong cửa sổ **Điện thoại**. Nhập mã PIN hiện trên điện thoại vào cửa sổ đó rồi chọn **Desktop** trên điện thoại.

Đồng bộ clipboard chữ và file của May AI Remote hiện dành cho hai máy Windows. Trên điện thoại, Moonlight dùng đường truyền do Tailscale chọn trong phiên.

## Trợ giúp và gỡ cài đặt từ bản 0.3.1

- Mở **Trợ giúp** để xem cách kết nối, vai trò các thành phần và cách gỡ app. Nút **Sao chép chẩn đoán** đưa phiên bản, trạng thái mạng riêng, đường trực tiếp và trạng thái nhận kết nối vào clipboard.
- Gỡ trong mục **Trợ giúp** hoặc từ **Settings → Apps → Installed apps → May AI Remote**. Gỡ sẽ xóa app, shortcut, quy tắc tường lửa của app, Moonlight portable được app tải, cấu hình ghép và số đo. File trong `MayAiRemote\Received` vẫn nằm trong `Local AppData` của người dùng.
- Sunshine, Tailscale và driver màn hình là các thành phần hệ thống quản lý riêng. Khi gỡ May AI Remote, các thành phần đó vẫn được cài trên máy. Sunshine có thể giữ cấu hình do May AI Remote thiết lập.

## Kiểm thử

1. Mở một phiên 120 FPS và một phiên 165 FPS, cùng độ phân giải và hoạt động. Mỗi phiên thử cuộn code, kéo cửa sổ và một đoạn game có chuyển động liên tục.
2. Bật **Hiện FPS và độ trễ** để xem FPS nhận và FPS hiển thị trên cửa sổ phiên. Phím **Ctrl+Alt+Shift+S** bật hoặc tắt lớp số đo. Kết thúc hai phiên rồi mở **Thống kê** để so sánh FPS, khung bị mất, độ trễ mạng và thời gian giải mã. Các số này chưa bao gồm toàn bộ thời gian từ thao tác đến hình.
3. Trong mỗi phiên, đổi cửa sổ bằng Alt+Tab, kiểm tra hình vừa màn laptop, rồi giữ phiên AI chạy trên cùng màn hình khi ngắt. Thử Ctrl+C/Ctrl+V chữ tiếng Việt và một file nhỏ ở cả hai chiều.
4. Thử lại ngoài LAN khi laptop dùng mạng khác. Xác nhận app chọn route trực tiếp, hoặc từ chối phiên nếu route trực tiếp không có.
5. Bản 0.5.0: làm theo danh sách thử tay trong PLAN-0.5.md mục 6 (gõ tiếng Việt khi bật và tắt EVKey, copy bằng chuột phải, thư mục, tệp khoảng 1 GB, ảnh, khởi động lại máy đích).

## Phần đã xác nhận và còn chờ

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

Chạy Build.ps1 qua Windows PowerShell trong bộ nguồn. Script dùng trình biên dịch .NET Framework của Windows để build, chạy self-test rồi tạo file EXE. Máy khách tải bản Moonlight portable chính thức ở lần chuẩn bị đầu, không kèm binary của Moonlight hay Sunshine trong bộ nguồn này.

Nguồn backend: https://github.com/moonlight-stream/moonlight-qt/tree/v6.2.0 và https://github.com/SunshineStream/Sunshine/tree/v2026.914.233613, đều theo GPL-3.0.
