using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class SupportWindow : Form {
    private readonly Label feedback = new Label { AutoSize = true, ForeColor = Color.FromArgb(71, 85, 105) };
    private readonly Func<string> device;
    internal bool RemovalStarted { get; private set; }

    internal SupportWindow(Func<string> selectedDevice, Func<string> videoPath = null) {
        device = selectedDevice;
        Text = "Trợ giúp · May AI Remote";
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(668, 536);
        MinimumSize = new Size(660, 540);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.White;

        var layout = new FlowLayoutPanel {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(24), AutoScroll = true
        };
        layout.Controls.Add(new Label {
            Text = "Trợ giúp", AutoSize = true, Font = new Font("Segoe UI Semibold", 20), ForeColor = Color.FromArgb(17, 24, 39)
        });
        var tabs = new TabControl { Size = new Size(605, 334), Margin = new Padding(3, 10, 3, 12) };
        AddPage(tabs, "Kết nối", "1. Kết nối hai máy vào cùng mạng riêng Tailscale.\r\n\r\n" +
            "2. Trên máy muốn điều khiển, mở Máy được phép và chọn máy sẽ điều khiển.\r\n\r\n" +
            "3. Bấm Ghép máy trên máy điều khiển, rồi duyệt mã PIN ở đầu kia. Sau khi ghép, bấm Kết nối.\r\n\r\n" +
            "Để dùng điện thoại, mở mục Điện thoại trên máy muốn điều khiển và làm theo hướng dẫn ghép Moonlight.");
        AddPage(tabs, "Bàn phím", "Gõ tiếng Việt với EVKey trên cả hai máy\r\n\r\n" +
            "Cài một lần trên laptop điều khiển. Bấm Sao chép đường dẫn Moonlight. Trong EVKey, bật Loại trừ ứng dụng, bấm dấu ba chấm, dán đường dẫn vào ô tên tệp rồi bấm Thêm. Khi gõ trong phiên, bộ gõ trên PC sẽ đặt dấu. EVKey trên laptop vẫn hoạt động trong các ứng dụng khác.\r\n\r\n" +
            "Mục Tác vụ trên thanh điều khiển mở Trình quản lý tác vụ của máy nhận. Ctrl+Alt+Shift+Z nhả chuột và bàn phím, D thu nhỏ phiên, Q ngắt phiên. Windows dành Ctrl+Alt+Delete cho màn hình bảo mật.\r\n\r\n" +
            "Clipboard gửi nội dung sau Ctrl+C hoặc Ctrl+X. Nếu bộ gõ không có danh sách loại trừ, chuyển sang chế độ E trên máy điều khiển trong lúc gõ qua phiên.");
        AddPage(tabs, "Thành phần", "May AI Remote kết hợp điều khiển máy và đồng bộ clipboard trong một cửa sổ.\r\n\r\n" +
            "Moonlight phát hình ở máy điều khiển. Sunshine gửi hình từ máy nhận. Hai thành phần này chạy theo yêu cầu của app.\r\n\r\n" +
            "Tailscale tạo mạng riêng. Driver MTT giữ màn hình ảo khi bật chế độ không màn hình. Điện thoại dùng Moonlight và Tailscale.");
        AddPage(tabs, "Gỡ cài đặt", "Mở Windows Settings > Apps > Installed apps > May AI Remote hoặc bấm Gỡ cài đặt bên dưới.\r\n\r\n" +
            "Quá trình gỡ xóa app, Moonlight portable của app, cấu hình ghép và lịch sử số đo. File đã nhận trong Received được giữ lại.\r\n\r\n" +
            "Sunshine, Tailscale và driver màn hình là thành phần hệ thống cài riêng. Có thể quản lý chúng trong Windows.");
        layout.Controls.Add(tabs);

        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var copy = new Button { Text = "Sao chép chẩn đoán", AutoSize = true };
        copy.Click += async delegate { await CopyDiagnostics(copy); };
        var copyPath = new Button { Text = "Sao chép đường dẫn Moonlight", AutoSize = true, Visible = false };
        copyPath.Click += delegate {
            try {
                string path = videoPath == null ? null : videoPath();
                if (String.IsNullOrEmpty(path)) path = VideoClient.PreparedPath();
                if (String.IsNullOrEmpty(path)) { feedback.Text = "Mở một phiên kết nối để tải Moonlight, sau đó quay lại mục này."; return; }
                Clipboard.SetText(path);
                feedback.Text = "Đã sao chép đường dẫn. Dán vào danh sách loại trừ của EVKey.";
            } catch (Exception) { feedback.Text = "Chưa sao chép được đường dẫn. Hãy thử lại."; }
        };
        tabs.SelectedIndexChanged += delegate {
            copyPath.Visible = tabs.SelectedTab.Text == "Bàn phím";
            copy.Visible = !copyPath.Visible;
            feedback.Text = "";
        };
        var remove = new Button { Text = "Gỡ cài đặt", AutoSize = true };
        remove.Click += delegate {
            if (ConfirmRemoval(this)) { RemovalStarted = true; Close(); }
        };
        var close = new Button { Text = "Đóng", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.Add(copy);
        actions.Controls.Add(copyPath);
        actions.Controls.Add(remove);
        actions.Controls.Add(close);
        layout.Controls.Add(actions);
        layout.Controls.Add(feedback);
        CancelButton = close;
        Controls.Add(layout);
    }

    private static void AddPage(TabControl tabs, string name, string content) {
        var page = new TabPage(name) { BackColor = Color.White, Padding = new Padding(10) };
        var details = new TextBox {
            Dock = DockStyle.Fill, BackColor = Color.White, ForeColor = Color.FromArgb(30, 41, 59), Text = content,
            Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical
        };
        page.Controls.Add(details);
        tabs.TabPages.Add(page);
    }

    private async Task CopyDiagnostics(Button button) {
        button.Enabled = false;
        try {
            string selected = device();
            string result = await Task.Run(() => {
                string network = ClipboardLink.FindLocal() == null ? "Chưa kết nối" : "Đã kết nối";
                string route = "Chưa chọn thiết bị";
                if (!String.IsNullOrWhiteSpace(selected)) {
                    try { PrivateRoute.RequireDirect(PrivateRoute.ResolvePeer(selected)); route = "Đường trực tiếp phản hồi"; }
                    catch (Exception) { route = "Chưa xác nhận đường trực tiếp"; }
                }
                return "May AI Remote " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + Environment.NewLine +
                    "Mạng riêng · " + network + Environment.NewLine + "Đường truyền · " + route + Environment.NewLine +
                    "Nhận kết nối · " + (AppPaths.Role == "host" ? "Đã bật" : "Chưa bật");
            });
            Clipboard.SetText(result);
            feedback.Text = "Đã sao chép chẩn đoán.";
        } catch (Exception) { feedback.Text = "Chưa sao chép được. Hãy thử lại."; }
        finally { if (!IsDisposed) button.Enabled = true; }
    }

    internal static bool ConfirmRemoval(IWin32Window owner) {
        string title = "Gỡ May AI Remote";
        if (MessageBox.Show(owner, "Gỡ app và cấu hình ghép của máy này? File đã nhận được giữ trong Received.", title,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return false;
        try {
            string running = Application.ExecutablePath;
            string installed = Path.Combine(AppPaths.Install, "MayAiRemote.exe");
            if (!String.Equals(running, installed, StringComparison.OrdinalIgnoreCase)) throw new IOException("Mở bản đã cài trên máy để gỡ.");
            string script = Path.Combine(Path.GetTempPath(), "MayAiRemote-Uninstall-" + Guid.NewGuid().ToString("N") + ".ps1");
            try {
                using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("MayAiRemote.Uninstall.ps1")) {
                    if (source == null) throw new IOException("Thiếu thành phần gỡ cài đặt.");
                    using (var destination = new FileStream(script, FileMode.CreateNew)) source.CopyTo(destination);
                }
                using (var process = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + script +
                    "\" -Launcher " + Process.GetCurrentProcess().Id) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) {
                    if (process == null) throw new IOException("Không mở được trình gỡ cài đặt.");
                }
            } catch { if (File.Exists(script)) File.Delete(script); throw; }
            return true;
        } catch (System.ComponentModel.Win32Exception ex) {
            if (ex.NativeErrorCode != 1223) MessageBox.Show(owner, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        } catch (Exception ex) {
            MessageBox.Show(owner, ex.GetBaseException().Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
}
