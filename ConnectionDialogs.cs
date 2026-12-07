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
        ClientSize = new Size(Theme.Px(575), Theme.Px(222));
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = Theme.Pad(22, 22, 22, 22) };
        layout.Controls.Add(Theme.MakeLabel(L.T("display.heading"), null, 16f, true));
        var current = new RadioButton { Text = L.T("display.current"), AutoSize = true, Checked = true };
        var virtualDisplay = new RadioButton { Text = L.T("display.virtual"), AutoSize = true };
        layout.Controls.Add(current);
        layout.Controls.Add(virtualDisplay);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = Theme.Pad(0, 8, 0, 0) };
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
        ClientSize = new Size(Theme.Px(775), Theme.Px(460));
        MinimumSize = new Size(Theme.Px(530), Theme.Px(360));
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = Theme.Pad(20, 20, 20, 20) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var text = new TextBox {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = SessionMetrics.ForDisplay(report)
        };
        layout.Controls.Add(text);
        var actions = new FlowLayoutPanel { AutoSize = true, Margin = Theme.Pad(0, 10, 0, 0) };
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

// Two password boxes (typed twice) used by setup and by the pairing password window.
internal sealed class PasswordInputs : FlowLayoutPanel {
    internal readonly TextBox First = new TextBox { UseSystemPasswordChar = true, Width = Theme.Px(260) };
    internal readonly TextBox Second = new TextBox { UseSystemPasswordChar = true, Width = Theme.Px(260) };

    internal PasswordInputs() {
        FlowDirection = FlowDirection.TopDown; WrapContents = false; AutoSize = true; Margin = Theme.Pad(0, 6, 0, 0);
        Controls.Add(Line(L.T("password.new"), First));
        Controls.Add(Line(L.T("password.again"), Second));
        var show = new CheckBox { Text = L.T("password.show"), AutoSize = true, Margin = Theme.Pad(0, 2, 0, 0) };
        show.CheckedChanged += delegate { First.UseSystemPasswordChar = Second.UseSystemPasswordChar = !show.Checked; };
        Controls.Add(show);
    }

    private static Control Line(string label, TextBox box) {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(new Label { Text = label, AutoSize = false, Width = Theme.Px(150), Height = Theme.Px(28), TextAlign = ContentAlignment.MiddleLeft });
        box.Margin = Theme.Pad(0, 3, 0, 3);
        row.Controls.Add(box);
        return row;
    }

    internal bool Empty { get { return First.Text.Length == 0 && Second.Text.Length == 0; } }

    // Null when the two entries are usable, otherwise a short reason.
    internal string Problem() {
        if (!PairingPassword.Acceptable(First.Text)) return L.F("password.short", PairingPassword.MinLength);
        if (First.Text != Second.Text) return L.T("password.mismatch");
        return null;
    }

    internal void Wipe() { First.Clear(); Second.Clear(); }
}

// Sets or changes the pairing password of this machine.
internal sealed class PairingPasswordWindow : Form {
    internal PairingPasswordWindow() {
        Text = L.T("password.title");
        Theme.Prepare(this);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(Theme.Px(560), Theme.Px(440));
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = Theme.Pad(22, 22, 22, 22), AutoScroll = true };
        layout.Controls.Add(Theme.MakeLabel(L.T("password.title"), null, 16f, true));
        var hint = Theme.MakeLabel(L.T("password.hint"), "muted");
        hint.MaximumSize = new Size(Theme.Px(500), 0);
        layout.Controls.Add(hint);
        var inputs = new PasswordInputs();
        layout.Controls.Add(inputs);
        var problem = Theme.MakeLabel("", "muted");
        layout.Controls.Add(problem);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = Theme.Pad(0, 8, 0, 0) };
        var save = Theme.MakeButton(L.T("password.save"), "primary");
        var later = Theme.MakeButton(L.T("password.later"));
        later.DialogResult = DialogResult.Cancel;
        save.Click += delegate {
            string reason = inputs.Problem();
            if (reason != null) { problem.Text = reason; return; }
            try { PairingPassword.Save(inputs.First.Text); }
            catch (Exception ex) { problem.Text = ex.GetBaseException().Message; return; }
            inputs.Wipe();
            DialogResult = DialogResult.OK;
        };
        buttons.Controls.Add(save);
        buttons.Controls.Add(later);
        layout.Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = later;
        Controls.Add(layout);
        Theme.Apply(this);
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
