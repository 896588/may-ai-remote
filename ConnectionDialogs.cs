using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal sealed class DisplayChoiceWindow : Form {
    internal bool UseCurrent { get; private set; }

    internal DisplayChoiceWindow() {
        Text = L.T("display.title");
        Theme.Prepare(this);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(575, 222);
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(22) };
        layout.Controls.Add(Theme.MakeLabel(L.T("display.heading"), null, 16f, true));
        var current = new RadioButton { Text = L.T("display.current"), AutoSize = true, Checked = true };
        var virtualDisplay = new RadioButton { Text = L.T("display.virtual"), AutoSize = true };
        layout.Controls.Add(current);
        layout.Controls.Add(virtualDisplay);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        var accept = Theme.MakeButton(L.T("common.continue"), "primary");
        accept.DialogResult = DialogResult.OK;
        var cancel = Theme.MakeButton(L.T("common.cancel"));
        cancel.DialogResult = DialogResult.Cancel;
        accept.Click += delegate { UseCurrent = current.Checked; };
        buttons.Controls.Add(accept);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons);
        AcceptButton = accept;
        CancelButton = cancel;
        Controls.Add(layout);
        Theme.Apply(this);
    }
}

internal sealed class ReportWindow : Form {
    internal ReportWindow(string report) {
        Text = L.T("report.title");
        Theme.Prepare(this);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(775, 460);
        MinimumSize = new Size(530, 360);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(20) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var text = new TextBox {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = SessionMetrics.ForDisplay(report)
        };
        layout.Controls.Add(text);
        var actions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var copy = Theme.MakeButton(L.T("common.copy"));
        copy.Click += delegate {
            try { Clipboard.SetText(text.Text); copy.Text = L.T("common.copied"); }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Text = L.T("common.retry"); }
        };
        var close = Theme.MakeButton(L.T("common.close"));
        close.DialogResult = DialogResult.Cancel;
        actions.Controls.Add(copy);
        actions.Controls.Add(close);
        layout.Controls.Add(actions);
        CancelButton = close;
        Controls.Add(layout);
        Theme.Apply(this);
        text.BorderStyle = BorderStyle.None;
        Shown += delegate { close.Focus(); };
    }
}

// Starts the uninstaller (elevated) for this Windows account.
internal static class Removal {
    internal static bool Confirm(IWin32Window owner) {
        string title = L.F("uninstall.title", Brand.Name);
        if (MessageBox.Show(owner, L.T("uninstall.confirm"), title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return false;
        try {
            string running = Application.ExecutablePath;
            string installed = Path.Combine(AppPaths.Install, Brand.Exe);
            if (!String.Equals(running, installed, StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("uninstall.installed.only"));
            string script = Path.Combine(Path.GetTempPath(), Brand.Id + "-Uninstall-" + Guid.NewGuid().ToString("N") + ".ps1");
            try {
                using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Brand.Resource("Uninstall.ps1"))) {
                    if (source == null) throw new IOException(L.T("uninstall.missing"));
                    using (var destination = new FileStream(script, FileMode.CreateNew)) source.CopyTo(destination);
                }
                string args = "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + script + "\" -Launcher " + Process.GetCurrentProcess().Id +
                    " -Id " + Brand.Id + " -Name \"" + Brand.Name + "\" -LegacyId " + Brand.LegacyId + " -Done \"" + L.F("uninstall.done", Brand.Name) + "\"";
                using (var process = Process.Start(new ProcessStartInfo("powershell.exe", args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) {
                    if (process == null) throw new IOException(L.T("uninstall.start.failed"));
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
