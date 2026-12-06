# Kế hoạch 0.5.0

Viết ngày 06/12/2026, trước khi sửa mã. Mục 8 và 9 ở cuối ghi phần đã làm, cách cài và quay lại.

## 1. Kiến trúc hiện tại (0.4.3)

App là lớp vỏ quanh ba thành phần nguồn mở, cài từ bản phát hành chính thức và kiểm SHA-256:

| Thành phần | Vai trò | Bản đang ghim | SHA-256 | Giấy phép |
|---|---|---|---|---|
| Sunshine | Máy đích: chụp màn hình (`capture = ddx`, tức DXGI Desktop Duplication), mã hóa phần cứng, nhận chuột/phím | v2026.914.233613, `Sunshine-Windows-AMD64-installer.msi` | `1d7fed8beecd5889dc7ff14cf9f42d6d38f37c3066c13c6c2a5f4e91847e0ccf` | GPL-3.0 |
| Moonlight-qt | Máy điều khiển: giải mã (D3D11VA), hiển thị, gửi chuột/phím | 6.2.0, `MoonlightPortable-x64-6.2.0.zip` | `6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF` | GPL-3.0 |
| Virtual Display Driver (MTT) | Màn hình ảo cho máy không gắn màn | 26.12.3, `VirtualDisplayDriver-x64.Driver.Only.zip` | `9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066` | MIT |
| Tailscale | Mạng riêng, mã hóa đầu cuối | 1.106.4 MSI | `9686848637e3f499532ef714bfe30709b15515f2b9a7173da95cc0ca549ac3ad` | BSD-3 (client) |

App tự viết thêm: cài đặt và cấu hình Sunshine, duyệt PIN qua API nội bộ (chứng chỉ ghim, mật khẩu DPAPI), quản lý màn hình ảo (`DisplayMode.ps1`, `DisplayPrimary.ps1`), kênh clipboard riêng (`ClipboardLink`, TCP 21421 trên địa chỉ Tailscale, bắt tay HMAC-SHA256 bằng mã 256 bit), thanh phiên, thống kê phiên.

Giấy phép: app chỉ tải và chạy Sunshine/Moonlight như chương trình riêng, không liên kết mã. Repo private dùng cá nhân thì không có nghĩa vụ gì thêm. Nếu sau này phát hành bộ cài có đóng gói sẵn binary Sunshine/Moonlight cho người khác, phải kèm văn bản GPL-3.0 và chỉ đường tới mã nguồn đúng phiên bản; mã của app không bị buộc theo GPL vì chỉ gọi tiến trình riêng.

## 2. Đánh giá hướng lõi: Sunshine hay Apollo

Giữ Sunshine + Moonlight-qt làm lõi. Lý do:

- Đã chạy ổn trên hai máy, có QuickSync (Intel UHD của i7-14700T), độ trễ mạng đo được 1-9 ms.
- Apollo (fork của Sunshine) có màn hình ảo tự khớp độ phân giải client và đồng bộ clipboard, nhưng clipboard của Apollo chỉ chạy với client Artemis (Android); Moonlight-qt trên Windows không dùng được. Màn hình ảo tự khớp thì app làm được bằng `DisplayMode.ps1` trước khi mở phiên.
- Đổi lõi là đổi cả cách ghép cặp, API, cấu hình: rủi ro cao, lợi ích nhỏ với nhu cầu hiện tại.

Ghi lại để xét lại khi Moonlight-qt có kênh clipboard/văn bản chính thức.

## 3. Nguyên nhân gốc

### 3.1. Copy/paste không chạy

Kiểm trên máy thật (đọc, không sửa):

1. **App phía may-ai không chạy.** Sunshine vẫn chạy, nhưng `MayAiRemote.exe` không có trong danh sách tiến trình. Nhật ký Shell-Core cho thấy Windows có khởi động nó lúc đăng nhập (16:16:56), sau đó tiến trình biến mất mà không để lại lỗi .NET. App không ghi nhật ký riêng, đóng cửa sổ là thoát hẳn, không có khay hệ thống. Không có app thì không có cổng 21421, nên clipboard chết cả hai chiều.
2. **Chỉ gửi khi bấm đúng Ctrl+C/Ctrl+X.** `ClipboardCopyIntent` dùng hook bàn phím; copy bằng chuột phải, menu Edit, nút Copy trong app, Explorer đều bị bỏ qua.
3. **Thư mục bị từ chối**, tối đa 16 tệp và 128 MiB, tốc độ bị kìm ở 8 MiB/s, không có tiến trình. Vượt giới hạn thì chỉ báo một dòng chữ trong cửa sổ đang thu nhỏ.
4. **Bắt buộc đường trực tiếp.** Mỗi lần gửi và nhận đều gọi `tailscale status` (tới 4 s) và từ chối khi Tailscale đi qua relay. Tailscale đã mã hóa đầu cuối, kênh lại có HMAC, nên điều kiện này chỉ làm clipboard hỏng khi mạng đổi đường.
5. **Một kết nối một lúc.** Vòng `Listen` xử lý tuần tự; một tệp lớn chặn mọi thứ khác.
6. Ghi clipboard không thử lại khi app khác đang giữ clipboard (Moonlight cũng đọc clipboard: log có "Retrying to obtain clipboard").

### 3.2. Gõ tiếng Việt hỏng

Đã đọc mã Moonlight-qt 6.2.0 (`app/streaming/input/keyboard.cpp`, `session.cpp`):

- Moonlight tắt nhập văn bản của SDL (`SDL_StopTextInput`) và chỉ gửi mã phím ảo suy từ scancode. Phím không có scancode bị bỏ ("Unhandled button event").
- EVKey/UniKey (laptop đang chạy EVKey64) gõ bằng cách nuốt phím vật lý rồi tự bắn Backspace + ký tự Unicode (`VK_PACKET`). Moonlight nhận được Backspace nhưng bỏ ký tự Unicode. Ví dụ gõ `aa`: máy đích nhận `a`, Backspace, rồi không gì cả, chữ bị xóa.
- may-ai cũng chạy EVKey64, nên nếu cả hai máy cùng bật thì máy đích còn có thể ghép dấu lần hai.

Hướng sửa (cầu Unicode), chạy trong app phía laptop:

- Hook bàn phím cấp thấp, chỉ hoạt động khi cửa sổ Moonlight của phiên đang ở trước và có bộ gõ tiếng Việt kiểu hook (EVKey, UniKey) đang chạy.
- Hook của app được cài sau bộ gõ nên được gọi trước. Với mỗi phím vật lý, app gọi tiếp chuỗi hook (bộ gõ chạy đồng bộ trong đó) và đọc kết quả: nếu bộ gõ đã nuốt phím, app để yên; nếu phím đi tiếp và là phím ra chữ, app giữ phím lại và gửi chữ qua kênh riêng.
- Backspace và ký tự Unicode do bộ gõ bắn ra cũng đi kênh riêng. Mọi thứ "chữ" đi chung một luồng TCP nên đúng thứ tự.
- Phím điều khiển và tổ hợp có Ctrl/Alt/Win (Ctrl+C, Alt+Tab, Ctrl+Alt+Shift+Q của Moonlight…), phím mũi tên, F1-F12, Enter, Tab, Esc… vẫn đi đường Moonlight như cũ.
- Máy đích bắn chữ bằng `SendInput` với `KEYEVENTF_UNICODE`, Backspace bằng phím thật.
- Khi tắt bộ gõ (hoặc bộ gõ ở chế độ tiếng Anh), mọi phím đi đường Moonlight như 0.4.3.

Giới hạn đã biết: app phía máy đích chạy quyền người dùng nên không bắn được chữ vào cửa sổ chạy quyền Administrator (UIPI). Khi đó nên tắt bộ gõ trên laptop và bật EVKey trên may-ai.

### 3.3. Hình ảnh và độ trễ

Số liệu nền lấy từ 7 phiên thật trên laptop (2560x1600, yêu cầu 165 FPS, HEVC, giải mã D3D11VA):

| Chỉ số | Khoảng đo được |
|---|---|
| FPS nhận/hiển thị | 37-84 FPS (desktop đứng yên thì Sunshine gửi ít khung, nên con số này không phải trần) |
| Thời gian xử lý ở máy đích (trung bình) | 13,3-15,8 ms |
| Thời gian xử lý ở máy đích (tối đa) | 232-246 ms |
| Độ trễ mạng trung bình | 1-9 ms |
| Giải mã trung bình | 0,45-2,52 ms |
| Mất khung do dao động mạng | 0-0,59% |

Phiên đang chạy còn có "Video decode unit queue overflow".

Nhận định: nút thắt ở máy đích (chụp + mã hóa), không ở mạng hay giải mã. "Hướng dẫn.md" đã có lượt đo của bản 0.3.6 giữa hai máy: đổi `qsv_preset` từ mặc định (`medium`) sang `faster` giảm thời gian xử lý ở máy đích 17,6 → 14,2 ms (120 FPS) và 18,7 → 15,8 ms (165 FPS), FPS render tăng 62 → 69 và 71 → 74. Sau lượt đo đó Sunshine bị trả về mặc định, nên cấu hình hiện tại vẫn là `medium`. Ngay cả ở 1920x1200, FPS render chỉ khoảng 77, nên trần nằm ở khâu chụp màn ảo qua DXGI Desktop Duplication chứ không riêng encoder.

Việc làm trong 0.5.0:

1. Cấu hình Sunshine khi cài: `encoder = quicksync` và `qsv_preset = faster` nếu máy đích chỉ có GPU Intel (Sunshine ghi `veryfast` là chất lượng thấp nhất nên không chọn). Chỉ có hiệu lực khi chạy lại bước cài trên may-ai, tức lúc Tony đồng ý chuyển.
2. Mặc định 120 FPS cho chế độ Làm việc (165 vẫn chọn được, nhưng số đo cho thấy máy đích chưa đạt quá 80 FPS).
3. Bước sau, cần đo: thử `capture = wgc` (Windows.Graphics.Capture) thay `ddx`. Sunshine chỉ dùng WGC khi chạy trong phiên người dùng, không chạy dưới dạng dịch vụ, nên đây là thay đổi cách chạy Sunshine và phải thử bằng instance riêng.
4. Số đo "sau" phải đo bằng phiên thật trên hai máy, cùng cảnh và cùng độ phân giải (xem mục 6). Không đo trong vòng này vì mọi phép đo hình đều đụng phiên Tony đang dùng.

### 3.4. Độ bền và bảo mật

- Không có nhật ký app, không bắt lỗi chưa xử lý: thêm `Logs\app-YYYYMMDD.log`, bắt `ThreadException` và `UnhandledException`.
- Đóng cửa sổ là thoát: chuyển sang khay hệ thống, chỉ thoát bằng menu Thoát.
- Bảo mật giữ nguyên: chỉ nghe trên địa chỉ Tailscale, tường lửa chỉ mở cho 100.64.0.0/10, chỉ nhận đúng IP máy đã ghép, bắt tay HMAC, mã ghép lưu bằng DPAPI. Repo không có bí mật (đã quét bằng git grep).
- Kênh chữ chỉ chấp nhận từ máy đã ghép, chỉ trên app vai trò máy đích, giới hạn kích thước gói.

## 4. Tên sản phẩm (để hỏi Tony)

Đã tìm nhanh trên web và App Store, chưa thấy sản phẩm remote desktop lớn nào trùng; chưa tra cơ sở dữ liệu nhãn hiệu (NOIP/USPTO).

1. **Mây Link** (exe `MayLink.exe`): nối tiếp tên "may-ai", gợi đám mây và kết nối, dễ đọc với cả người nước ngoài. Đề xuất làm tên làm việc.
2. **Kề**: "ngay bên cạnh", ngắn, rất Việt; khó gõ dấu trong tên tệp.
3. **Vươn**: "vươn tới máy ở xa"; dễ nhớ nhưng ít gợi kết nối.

Đổi tên chưa làm trong vòng này (xem mục 7).

## 5. Thứ tự ưu tiên

1. Ổn định, copy/paste, gõ tiếng Việt.
2. Chất lượng hình, độ trễ.
3. Khay hệ thống, icon, giao diện, tên.
4. Tính năng thêm.

## 6. Kiểm thử

Tự động (chạy trong `Build.ps1`, loopback, không đụng bản đang chạy):

- Clipboard: chữ Unicode tiếng Việt, ảnh PNG, nhiều tệp, thư mục lồng nhau, tên có dấu, tệp lớn có tiến trình, mã sai bị từ chối, hai kết nối song song, tên tệp độc hại (`..`, `CON`) bị chặn.
- Cầu Unicode: bộ quyết định phím với chuỗi sự kiện giả lập EVKey (`aa`, `dd`, `tieengs`), Ctrl+C, Alt+Tab, Backspace vật lý, bộ gõ tắt; kênh chữ qua loopback với mã đúng và mã sai; bộ bắn phím chạy ở chế độ thử (không gửi phím thật).

Thử tay trên hai máy (Tony):

1. Laptop bật EVKey: gõ "Tiếng Việt có dấu, đường ưu tiên" vào Notepad trên may-ai. Thử nhanh, thử Backspace, Ctrl+Z, Ctrl+A, Alt+Tab, Shift+mũi tên.
2. Tắt EVKey trên laptop: gõ như trên, rồi bật EVKey trên may-ai và gõ lại.
3. Copy chữ có dấu bằng chuột phải ở mỗi máy, dán sang máy kia.
4. Copy 1 tệp, 1 thư mục có thư mục con, 1 tệp khoảng 1 GB trong Explorer, dán sang máy kia, xem tiến trình.
5. Copy ảnh (Print Screen) và dán vào Paint ở máy kia.
6. Khởi động lại may-ai, chờ đăng nhập, kiểm app có ở khay và clipboard chạy lại.
7. Đo hình: cùng một cảnh (ví dụ cuộn trang web 30 s) ở 120 FPS và 165 FPS, trước và sau khi đổi cấu hình Sunshine; so bằng nút Thống kê.

## 7. Chưa làm trong vòng này

Đổi tên kèm di chuyển thư mục cài, giao diện mới theo dark/light, file ngôn ngữ Anh-Việt, trình cài/gỡ mới, kéo-thả tệp vào cửa sổ phiên, âm thanh bật/tắt, đa màn hình, khóa/khởi động lại máy đích, đánh thức qua mạng, kiểm tra cập nhật, tự khớp độ phân giải màn ảo theo cửa sổ client, nút xuất nhật ký thành tệp nén (hiện chỉ có mục mở thư mục nhật ký), tùy chọn bật/tắt khởi động cùng Windows trong giao diện, trang Giới thiệu. Các mục này làm ở vòng sau theo thứ tự ở mục 5.

## 8. Đã làm trong 0.5.0

- Clipboard: giao thức MAI-CLIP-3, theo dõi mọi thay đổi clipboard, chữ/ảnh/tệp/thư mục, tiến trình, nhiều kết nối song song, không cần đường trực tiếp.
- Cầu gõ tiếng Việt (`TypingBridge.cs`) và bộ gõ lại phía máy đích (`HostInjector`).
- Khay hệ thống, đóng là ẩn, thông báo, nhật ký, bắt lỗi chưa xử lý.
- Cấu hình QuickSync `faster` trong `Install.ps1` (chỉ áp dụng khi chạy lại bước cài).
- Icon riêng (`assets/`), phiên bản 0.5.0.

Đã kiểm trên laptop: toàn bộ test tự động trong `Build.ps1` qua loopback; vẽ mọi cửa sổ trên desktop cô lập; thử thật trên Windows 11 rằng hook cài sau được gọi trước và `CallNextHookEx` trả về đúng kết quả nuốt phím của hook cài trước (dùng phím F23/F24 không ảnh hưởng gì). Chưa thử trên hai máy, chưa thử với EVKey thật (EVKey chạy quyền Administrator, khác mức quyền với app).

## 9. Cài đặt và quay lại (0.5.0, không phát hành; xem mục 10 cho 0.6.0)

Hai máy phải lên 0.5.0 cùng lúc vì giao thức clipboard đổi. Không cần ghép lại.

Cài (mỗi máy, trong phiên người dùng tony):

1. Kết thúc phiên Moonlight đang mở (trên laptop) và đóng cửa sổ May AI Remote cũ. Kiểm tra không còn tiến trình `MayAiRemote`.
2. Sao lưu: chép `%LOCALAPPDATA%\MayAiRemote\App\MayAiRemote.exe` thành `MayAiRemote-0.4.3.exe.bak` cùng thư mục, và chép `%LOCALAPPDATA%\MayAiRemote\video-profile.txt` thành `video-profile-0.4.3.txt`.
3. Chép `MayAiRemote.exe` mới (build từ commit này, kiểm SHA-256 với số trong báo cáo) đè lên `%LOCALAPPDATA%\MayAiRemote\App\MayAiRemote.exe`.
4. may-ai: chạy `"%LOCALAPPDATA%\MayAiRemote\App\MayAiRemote.exe" --host-background` trong phiên của tony (hoặc đăng xuất rồi đăng nhập). App nằm ở khay.
5. Laptop: mở May AI Remote, Kết nối như cũ.
6. Tùy chọn, có ngắt phiên vài giây: trên may-ai, mở PowerShell quyền Administrator, sao lưu `C:\Program Files\Sunshine\config\sunshine.conf`, thêm hai dòng `encoder = quicksync` và `qsv_preset = faster`, rồi `Restart-Service SunshineService`.

Quay lại 0.4.3:

1. Đóng app 0.5.0 bằng menu Thoát trên khay ở cả hai máy.
2. Chép `MayAiRemote-0.4.3.exe.bak` đè lại `MayAiRemote.exe`; chép `video-profile-0.4.3.txt` đè lại `video-profile.txt` (bản 0.4.3 bỏ qua tệp có 9 dòng mà 0.5.0 ghi).
3. Nếu đã làm bước 6: chép lại `sunshine.conf` đã sao lưu và `Restart-Service SunshineService`.
4. Thư mục `Logs` và các tệp trong `Received` để lại không ảnh hưởng.

## 10. Bản 0.6.0 "Mây Link"

0.5.0 không được cài lên máy nào; 0.6.0 gộp toàn bộ 0.5.0 và phần còn lại.

### Đã làm

- Đổi tên: tên hiển thị, exe (`MayLink.exe`, bộ cài `MayLink-Setup.exe`), thư mục `%LOCALAPPDATA%\MayLink`, mutex, khóa Run, mục gỡ cài đặt, lối tắt, quy tắc tường lửa. Tên và mã nằm ở `Brand.cs` (Build.ps1, bộ cài, bộ gỡ đọc từ đó). Nếu Tony chọn tên khác (Kề, Vươn) chỉ sửa `Brand.Name`; đổi cả `Brand.Id` thì cần thêm một bước chuyển dữ liệu như bước từ MayAiRemote.
- Chuyển từ 0.4.x: tự chép cặp ghép, mã clipboard, quyền thiết bị, mật khẩu máy phát nội bộ, Moonlight, lịch sử phiên và cấu hình hình ảnh; thư mục cũ giữ nguyên. Bộ cài trên máy đã có bản cũ chỉ cập nhật phần app (`-AppOnly`), không đụng Sunshine, driver, sunshine.conf.
- Giao diện mới: thanh điều hướng (Kết nối, Truyền tệp, Cài đặt, Thiết bị, Trợ giúp, Giới thiệu), sáng/tối theo Windows hoặc tự chọn, thanh tiêu đề tối, DPI cao. Chữ nằm trong `lang\vi.txt` và `lang\en.txt` (324 khóa), đổi ngôn ngữ ngay trong Cài đặt. Cửa sổ Trợ giúp cũ gộp vào trang Trợ giúp/Giới thiệu.
- Tính năng: âm thanh máy đích phát ở máy này hoặc máy đích, tắt tiếng khi rời cửa sổ; chọn màn hình hiển thị phiên và độ phân giải theo màn đó; kiểu cửa sổ (không viền, độc quyền, cửa sổ); tự chỉnh màn hình ảo máy đích theo độ phân giải/FPS khi kết nối; chữ sắc nét 4:4:4; kéo thả tệp, chọn tệp/thư mục, nút Gửi tệp trên thanh phiên; kiểm tra cập nhật từ GitHub release (chỉ mở trang, không tự tải); khóa và khởi động lại máy đích; Wake-on-LAN (máy đích tự báo MAC sau khi nối); kiểm tra máy đích trực tuyến mỗi 15 giây; xuất nhật ký thành zip không chứa bí mật; chất lượng phiên gần nhất trên trang Kết nối; thông báo khi kết nối, ngắt, mất đường; bật/tắt khởi động cùng Windows.
- Thao tác từ xa chỉ chạy khi máy đích đã cho phép máy điều khiển; danh sách thao tác cố định, có kiểm tra định dạng.

### Đã kiểm (laptop, không đụng bản đang chạy)

- `Build.ps1`: test tự động cũ và mới (hai tệp ngôn ngữ khớp khóa và số chỗ điền, mọi khóa dùng trong mã có trong tệp, chuyển dữ liệu không ghi đè và giữ thư mục cũ, nhập cấu hình cũ, đọc bản phát hành và so phiên bản, từ chối đường dẫn phát hành lạ, gói Wake-on-LAN, địa chỉ broadcast, zip nhật ký không có tệp .dpapi, danh sách thao tác từ xa từ chối lệnh lạ, tham số Moonlight mới), kiểm cú pháp 5 script PowerShell.
- Vẽ mọi cửa sổ ở chế độ sáng và tối trên desktop cô lập.
- Chạy thật `MayLink.exe --background` trên desktop cô lập 12 giây: tự chuyển 328 tệp từ thư mục MayAiRemote của laptop, giải mã được mã ghép DPAPI, thấy may-ai trực tuyến, ở yên trong khay. Clipboard không mở được cổng vì bản 0.4.3 đang chạy giữ cổng 21421 (đúng như dự kiến). Đã xóa thư mục thử `%LOCALAPPDATA%\MayLink` sau đó; bản đang chạy không bị đụng.

### Chưa làm được hoặc giới hạn

- Chọn màn hình của máy đích khi máy đích có nhiều màn: Sunshine phát một màn mỗi phiên, đổi màn phải sửa sunshine.conf và khởi động lại Sunshine; chưa làm.
- Wake-on-LAN chỉ có tác dụng khi hai máy cùng LAN (gói broadcast không qua Internet hay Tailscale).
- Kiểm tra cập nhật: kho `896588/may-ai-remote` đang riêng tư nên GitHub API trả 404; app báo "chưa có bản phát hành công khai". Cần kho công khai hoặc một kho phát hành công khai riêng.
- Ctrl+Alt+Delete không gửi được (Windows giữ cho màn hình bảo mật); có nút Trình quản lý tác vụ và Khóa máy đích thay thế.
- Bộ cài chưa ký mã (SmartScreen sẽ cảnh báo).
- Số đo hình "sau" vẫn chưa có (cần phiên thật).

### Cài (làm theo thứ tự)

Hai máy phải cùng lên 0.6.0 (giao thức clipboard đổi). Tệp: `D:\Tools\may-ai-remote\MayLink-Setup.exe` (SHA-256 trong báo cáo). Không cần ghép lại.

1. may-ai (qua phiên đang dùng): kiểm tra không có tiến trình `MayAiRemote` (lúc kiểm thì đang không chạy). Chép `MayLink-Setup.exe` sang, chạy, bấm **Cài đặt**, đồng ý UAC. Phiên không bị ngắt vì bộ cài chỉ cập nhật phần app. Mây Link mở và nằm ở khay.
2. Laptop: ngắt phiên Moonlight, đóng cửa sổ May AI Remote (bản 0.4.3 thoát hẳn khi đóng). Chạy `MayLink-Setup.exe`, **Cài đặt**, đồng ý UAC. Mây Link mở; bấm **Kết nối**.
3. Kiểm trên cả hai máy: trang Kết nối báo "Clipboard đã nối với …"; `%LOCALAPPDATA%\MayLink\Logs` có dòng "Clipboard link up".
4. Tùy chọn (ngắt phiên vài giây): áp cấu hình QuickSync `faster` trên may-ai bằng **Thiết bị → Bật nhận kết nối** (chạy lại bước cài đầy đủ, tự sao lưu sunshine.conf thành `%LOCALAPPDATA%\MayLink\App\sunshine.conf.before-<thời gian>`, khởi động lại Sunshine).

### Quay lại 0.4.3 (mỗi máy)

1. Trong Mây Link: Cài đặt → bỏ chọn **Khởi động cùng Windows**, rồi khay → **Thoát**.
2. Chạy `%LOCALAPPDATA%\MayAiRemote\App\MayAiRemote.exe` (dữ liệu cũ còn nguyên, quy tắc tường lửa cũ vẫn còn). Trên may-ai đặt lại tự chạy: `reg add HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v MayAiRemote /d "\"%LOCALAPPDATA%\MayAiRemote\App\MayAiRemote.exe\" --host-background" /f`.
3. Nếu đã làm bước 4 ở trên: chép `sunshine.conf.before-*` đè `C:\Program Files\Sunshine\config\sunshine.conf`, rồi `Restart-Service SunshineService` (PowerShell quyền Administrator).
4. Lối tắt Start và mục gỡ cài đặt của bản cũ đã bị bộ cài mới gỡ; mở exe trực tiếp. Cặp ghép tạo mới sau khi lên 0.6.0 không có trong thư mục cũ.
5. Khi đã ổn với 0.6.0 lâu dài: xóa `%LOCALAPPDATA%\MayAiRemote` bằng tay.

### Danh sách Tony thử tay

1. Cài theo thứ tự trên; mở Mây Link trên hai máy, thấy trạng thái trực tuyến và clipboard đã nối.
2. Gõ tiếng Việt (EVKey bật trên laptop, chế độ Làm việc): "Tiếng Việt có dấu, đường ưu tiên", gõ nhanh, Backspace, Ctrl+Z, Ctrl+A, Shift+mũi tên, Alt+Tab. Tắt EVKey laptop, bật EVKey may-ai, gõ lại.
3. Copy chữ bằng chuột phải ở mỗi máy, dán sang máy kia; Print Screen rồi dán vào Paint ở máy kia.
4. Copy trong Explorer: 1 tệp, 1 thư mục có thư mục con, 1 tệp khoảng 1 GB (xem tiến trình), 1 tệp trên 2 GB (phải hỏi trước).
5. Kéo thả tệp vào cửa sổ Mây Link; nút Gửi tệp trên thanh phiên.
6. Khóa máy đích, Trình quản lý tác vụ; Khởi động lại máy đích (sau đó app tự lên ở khay, clipboard nối lại).
7. Cài đặt: âm thanh phát ở máy đích/máy này; kiểu Cửa sổ; chọn màn hình khác nếu laptop gắn thêm màn; chữ sắc nét 4:4:4 (nếu hình đen hoặc lỗi thì tắt); tự chỉnh màn ảo (độ phân giải máy đích đổi theo).
8. Đổi ngôn ngữ sang English rồi về Tiếng Việt; đổi giao diện Tối/Sáng.
9. Trợ giúp → Xuất nhật ký (zip ra Desktop); Giới thiệu → Kiểm tra cập nhật (đang báo chưa có bản công khai).
10. Đánh thức: chỉ thử nếu hai máy cùng LAN và may-ai bật Wake-on-LAN trong BIOS.
11. Đo hình: cùng cảnh cuộn trang 30 s ở 120 FPS trước và sau bước 4 của phần Cài, so bằng Thống kê chi tiết.
