using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class DeviceAccessWindow : Form {
    private readonly ComboBox phones = new ComboBox();
    private readonly TextBox pin = new TextBox();
    private readonly Label hint = new Label();
    private readonly Button allow = new Button { Text = "Cho phép", AutoSize = true };
    private readonly Button approve = new Button { Text = "Duyệt PIN", AutoSize = true };
    private readonly Button refresh = new Button { Text = "Tìm lại", AutoSize = true };
    private readonly Func<string, string, Task<string>> approveDevice;
    private readonly bool mobileOnly;

    internal DeviceAccessWindow(Func<string, string, Task<string>> approveDevice, bool mobileOnly = false) {
        this.approveDevice = approveDevice;
        this.mobileOnly = mobileOnly;
        Text = mobileOnly ? "Kết nối từ điện thoại" : "Máy được phép kết nối";
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(615, mobileOnly ? 475 : 320);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.White;
        var layout = new FlowLayoutPanel {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(22), AutoScroll = true
        };
        layout.Controls.Add(new Label {
            Text = Text, Font = new Font("Segoe UI Semibold", 18), AutoSize = true, ForeColor = Color.FromArgb(15, 23, 42)
        });
        IPAddress local = ClipboardLink.FindLocal();
        layout.Controls.Add(new Label {
            Text = local == null ? "Bật mạng riêng để ghép thiết bị." : "Địa chỉ máy này · " + local,
            AutoSize = true, Margin = new Padding(3, 7, 3, 12), ForeColor = Color.FromArgb(71, 85, 105)
        });
        if (mobileOnly) {
            layout.Controls.Add(new Label {
                Text = "Mở Tailscale trên điện thoại và kết nối cùng mạng riêng. Chọn điện thoại bên dưới, sau đó thêm địa chỉ máy này trong Moonlight.",
                AutoSize = true, MaximumSize = new Size(525, 0), Margin = new Padding(3, 0, 3, 9)
            });
            var links = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
            var download = new Button { Text = "Tải Moonlight", AutoSize = true };
            download.Click += delegate {
                try { Process.Start(new ProcessStartInfo("https://moonlight-stream.org/") { UseShellExecute = true }); }
                catch { hint.Text = "Mở moonlight-stream.org để tải ứng dụng cho điện thoại."; }
            };
            var copy = new Button { Text = "Sao chép địa chỉ", AutoSize = true, Enabled = local != null };
            copy.Click += delegate {
                try { Clipboard.SetText(local.ToString()); hint.Text = "Đã sao chép địa chỉ để nhập vào Moonlight."; }
                catch (System.Runtime.InteropServices.ExternalException) { hint.Text = "Chưa sao chép được. Hãy thử lại."; }
            };
            links.Controls.Add(download);
            links.Controls.Add(copy);
            layout.Controls.Add(links);
        }
        phones.DropDownStyle = ComboBoxStyle.DropDownList;
        phones.Width = 265;
        pin.Width = 90;
        pin.MaxLength = 4;
        var devices = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        devices.Controls.Add(phones); devices.Controls.Add(allow); devices.Controls.Add(refresh);
        layout.Controls.Add(devices);
        var confirms = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        confirms.Controls.Add(new Label { Text = "Mã PIN", Height = 29, AutoSize = false, Width = 117, TextAlign = ContentAlignment.MiddleLeft });
        confirms.Controls.Add(pin); confirms.Controls.Add(approve);
        layout.Controls.Add(confirms);
        hint.AutoSize = true;
        hint.MaximumSize = new Size(535, 0);
        hint.Margin = new Padding(3, 10, 3, 3);
        layout.Controls.Add(hint);
        Controls.Add(layout);
        phones.SelectedIndexChanged += delegate { RefreshControls(); };
        refresh.Click += async delegate { await Discover(); };
        allow.Click += async delegate { await Allow(); };
        approve.Click += async delegate { await Approve(); };
        Shown += async delegate { await Discover(); };
        RefreshControls();
    }

    private async Task Discover() {
        refresh.Enabled = false;
        try {
            var found = await Task.Run((Func<System.Collections.Generic.List<RemoteDevice>>)PrivateRoute.DevicesForAccess);
            if (IsDisposed) return;
            found = found.Where(device => (mobileOnly ? device.Platform != "Windows" : device.Platform == "Windows") &&
                (device.Online || File.Exists(LocalEngine.ApprovedMarker(device.Address)))).ToList();
            string old = phones.SelectedItem is RemoteDevice ? ((RemoteDevice)phones.SelectedItem).Address : "";
            phones.Items.Clear();
            phones.Items.AddRange(found.Cast<object>().ToArray());
            int match = found.FindIndex(p => p.Address == old);
            if (found.Count != 0) phones.SelectedIndex = match < 0 ? 0 : match;
            hint.Text = found.Count == 0
                ? "Kết nối thiết bị kia vào cùng mạng Tailscale rồi bấm Tìm lại."
                : "Chọn thiết bị, cho phép rồi nhập mã PIN hiện trên thiết bị kia.";
        } catch (Exception e) { hint.Text = e.GetBaseException().Message; }
        finally { if (!IsDisposed) { refresh.Enabled = true; RefreshControls(); } }
    }

    private void RefreshControls() {
        var chosen = phones.SelectedItem as RemoteDevice;
        bool isAllowed = chosen != null && File.Exists(LocalEngine.ApprovedMarker(chosen.Address));
        allow.Text = isAllowed ? "Thu hồi" : "Cho phép";
        allow.Enabled = chosen != null && (chosen.Online || isAllowed);
        pin.Enabled = approve.Enabled = isAllowed && chosen.Online;
    }

    private async Task Allow() {
        var chosen = phones.SelectedItem as RemoteDevice;
        if (chosen == null) return;
        bool revoke = File.Exists(LocalEngine.ApprovedMarker(chosen.Address));
        allow.Enabled = false;
        phones.Enabled = false;
        pin.Enabled = approve.Enabled = refresh.Enabled = false;
        try {
            hint.Text = revoke ? "Đang thu hồi quyền…" : "Đang xác minh đường truyền trực tiếp…";
            int code = await Task.Run(() => {
                if (!revoke) PrivateRoute.RequireDirect(chosen.Address);
                string path = Path.Combine(AppPaths.Install, "MobileAccess.ps1");
                var start = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + path + "\" -Peer " + chosen.Address + (revoke ? " -Revoke" : "")) {
                    UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var job = Process.Start(start)) { job.WaitForExit(); return job.ExitCode; }
            });
            if (code != 0) {
                string log = Path.Combine(AppPaths.Install, "mobile-status.txt");
                throw new IOException(File.Exists(log) ? File.ReadAllText(log).Trim() : "Không cập nhật được quyền kết nối.");
            }
            if (revoke) {
                if (DeviceRevoked != null) DeviceRevoked(chosen.Address);
                hint.Text = "Đã thu hồi quyền kết nối của thiết bị.";
            } else hint.Text = chosen.Platform == "Windows" ? "Trên máy kia, bấm Ghép máy để lấy mã PIN." : "Thêm địa chỉ này trong Moonlight, rồi nhập mã PIN hiện trên điện thoại.";
        } catch (Exception e) { hint.Text = e.GetBaseException().Message; }
        finally { phones.Enabled = refresh.Enabled = true; RefreshControls(); }
    }

    private async Task Approve() {
        var chosen = phones.SelectedItem as RemoteDevice;
        if (chosen == null) return;
        approve.Enabled = false;
        phones.Enabled = false;
        try {
            string value = pin.Text.Trim();
            string result;
            if (chosen.Platform == "Windows") result = await approveDevice(value, chosen.Address);
            else {
                await Task.Run(() => LocalEngine.Approve(value, chosen.Address));
                result = "Đã ghép. Mở Desktop trên điện thoại.";
            }
            pin.Clear();
            hint.Text = result;
        } catch (Exception e) { hint.Text = e.GetBaseException().Message; }
        finally { phones.Enabled = true; RefreshControls(); }
    }

    internal event Action<string> DeviceRevoked;
}
