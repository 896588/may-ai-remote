# Mây Link

Điều khiển máy Windows ở xa qua Tailscale, có màn hình ảo, clipboard chung và gõ tiếng Việt. Trước đây là May AI Remote.

Bản 0.6.1: đặt cùng một mật khẩu ghép trên hai máy (lúc cài hoặc trong Cài đặt), rồi chỉ cần bấm **Ghép máy**, không phải gõ mã PIN ở máy kia. Lượt ghép bị kẹt (lỗi 409) được tự dọn.

Phím tắt trên máy điều khiển: **Ctrl+Alt+1** (bấm bằng một tay trái) ẩn phiên về màn hình máy đang ngồi, phiên vẫn chạy; bấm lại để vào lại phiên. **Ctrl+Alt+Shift+Q** ngắt phiên. App bắt hai tổ hợp này trước Moonlight nên chạy cả khi phiên toàn màn hình, và không gửi sang máy đích; máy đích không đăng ký các phím này.

Máy đích chạy Mây Link với quyền quản trị (administrator) để gõ tiếng Việt được vào cả cửa sổ chạy quyền admin và mở Trình quản lý tác vụ đầy đủ quyền. Bộ cài đăng ký hai tác vụ Task Scheduler chạy quyền cao nhất: `MayLink` (khởi động cùng Windows, nằm ở khay) và `MayLink Open` (mở cửa sổ). Mở app theo cách khác trên máy đích sẽ tự chuyển sang hai tác vụ này nên không hiện hộp thoại UAC. Máy điều khiển vẫn chạy quyền thường để kéo thả tệp từ Explorer vào app vẫn được.

Nút **Ngắt phiên** (trang Kết nối, thanh phiên, menu khay) đóng mọi cửa sổ của phiên, buộc dừng bộ nhận hình nếu sau 4 giây vẫn chạy, rồi đưa app về trạng thái chờ ngay.

[Hướng dẫn cài đặt, sử dụng và kết quả kiểm thử](H%C6%B0%E1%BB%9Bng%20d%E1%BA%ABn.md) · [Kế hoạch và ghi chép phát hành](PLAN-0.5.md)
