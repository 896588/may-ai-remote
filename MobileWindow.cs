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
    private readonly Button allow = Theme.MakeButton(L.T("access.allow"), "primary");
    private readonly Button approve = Theme.MakeButton(L.T("access.approve"));
    private readonly Button refresh = Theme.MakeButton(L.T("access.refresh"));
    private readonly Func<string, string, Task<string>> approveDevice;
    private readonly bool mobileOnly;

    internal DeviceAccessWindow(Func<string, string, Task<string>> approveDevice, bool mobileOnly = false) {
        this.approveDevice = approveDevice;
        this.mobileOnly = mobileOnly;
        Text = mobileOnly ? L.T("access.phone.title") : L.T("access.title");
        Theme.Prepare(this);
        ClientSize = new Size(Theme.Px(615), Theme.Px(mobileOnly ? 475 : 320));
        StartPosition = FormStartPosition.CenterParent;
        var layout = new FlowLayoutPanel {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = Theme.Pad(22, 22, 22, 22), AutoScroll = true
        };
        layout.Controls.Add(Theme.MakeLabel(Text, null, 18f, true));
        IPAddress local = ClipboardLink.FindLocal();
        var address = Theme.MakeLabel(local == null ? L.T("access.network.off") : L.F("net.address", local), "muted");
        address.Margin = Theme.Pad(3, 7, 3, 12);
        layout.Controls.Add(address);
        if (mobileOnly) {
            layout.Controls.Add(new Label {
                Text = L.T("access.phone.hint"),
                AutoSize = true, MaximumSize = new Size(Theme.Px(525), 0), Margin = Theme.Pad(3, 0, 3, 9)
            });
            var links = new FlowLayoutPanel { AutoSize = true, Margin = Theme.Pad(0, 0, 0, 12) };
            var download = Theme.MakeButton(L.T("access.phone.download"));
            download.Click += delegate {
                try { Process.Start(new ProcessStartInfo("https://moonlight-stream.org/") { UseShellExecute = true }); }
                catch { hint.Text = L.T("access.phone.download.hint"); }
            };
            var copy = Theme.MakeButton(L.T("access.copy.address"));
            copy.Enabled = local != null;
            copy.Click += delegate {
                try { Clipboard.SetText(local.ToString()); hint.Text = L.T("access.copied.address"); }
                catch (System.Runtime.InteropServices.ExternalException) { hint.Text = L.T("err.retry"); }
            };
            links.Controls.Add(download);
            links.Controls.Add(copy);
            layout.Controls.Add(links);
        }
        phones.DropDownStyle = ComboBoxStyle.DropDownList;
        phones.Width = Theme.Px(265);
        pin.Width = Theme.Px(90);
        pin.MaxLength = 4;
        var devices = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        devices.Controls.Add(phones); devices.Controls.Add(allow); devices.Controls.Add(refresh);
        layout.Controls.Add(devices);
        var confirms = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        confirms.Controls.Add(new Label { Text = L.T("access.pin"), Height = Theme.Px(29), AutoSize = false, Width = Theme.Px(117), TextAlign = ContentAlignment.MiddleLeft });
        confirms.Controls.Add(pin); confirms.Controls.Add(approve);
        layout.Controls.Add(confirms);
        hint.AutoSize = true;
        hint.MaximumSize = new Size(Theme.Px(535), 0);
        hint.Margin = Theme.Pad(3, 10, 3, 3);
        layout.Controls.Add(hint);
        Controls.Add(layout);
        Theme.Apply(this);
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
                ? L.T("access.none")
                : L.T("access.choose");
        } catch (Exception e) { hint.Text = e.GetBaseException().Message; }
        finally { if (!IsDisposed) { refresh.Enabled = true; RefreshControls(); } }
    }

    private void RefreshControls() {
        var chosen = phones.SelectedItem as RemoteDevice;
        bool isAllowed = chosen != null && File.Exists(LocalEngine.ApprovedMarker(chosen.Address));
        allow.Text = isAllowed ? L.T("access.revoke") : L.T("access.allow");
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
            hint.Text = revoke ? L.T("access.revoking") : L.T("access.verifying");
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
                throw new IOException(File.Exists(log) ? File.ReadAllText(log).Trim() : L.T("access.update.failed"));
            }
            if (revoke) {
                if (DeviceRevoked != null) DeviceRevoked(chosen.Address);
                hint.Text = L.T("access.revoked");
            } else hint.Text = chosen.Platform == "Windows" ? L.T("access.next.windows") : L.T("access.next.phone");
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
                result = L.T("access.phone.paired");
            }
            pin.Clear();
            hint.Text = result;
        } catch (Exception e) { hint.Text = e.GetBaseException().Message; }
        finally { phones.Enabled = true; RefreshControls(); }
    }

    internal event Action<string> DeviceRevoked;
}
