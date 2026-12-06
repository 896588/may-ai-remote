using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class DisplayChoiceWindow : Form {
    internal bool UseCurrent { get; private set; }

    internal DisplayChoiceWindow() {
        Text = "Màn hình chia sẻ";
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(575, 222);
        BackColor = Color.White;
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(22) };
        layout.Controls.Add(new Label { Text = "Chọn màn hình chia sẻ", Font = new Font("Segoe UI Semibold", 16), AutoSize = true });
        var current = new RadioButton { Text = "Màn hình hiện tại", AutoSize = true, Checked = true };
        var virtualDisplay = new RadioButton { Text = "Màn hình ảo để dùng khi không cắm màn hình", AutoSize = true };
        layout.Controls.Add(current);
        layout.Controls.Add(virtualDisplay);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        var accept = new Button { Text = "Tiếp tục", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Hủy", AutoSize = true, DialogResult = DialogResult.Cancel };
        accept.Click += delegate { UseCurrent = current.Checked; };
        buttons.Controls.Add(accept);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons);
        AcceptButton = accept;
        CancelButton = cancel;
        Controls.Add(layout);
    }
}

internal sealed class ReportWindow : Form {
    internal ReportWindow(string report) {
        Text = "Thống kê phiên";
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(775, 460);
        MinimumSize = new Size(530, 360);
        BackColor = Color.White;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(20) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var text = new TextBox {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BackColor = Color.FromArgb(244, 247, 249),
            ForeColor = Color.FromArgb(19, 34, 47), ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            Text = SessionMetrics.ForDisplay(report)
        };
        layout.Controls.Add(text);
        var actions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var copy = new Button { Text = "Sao chép", AutoSize = true };
        copy.Click += delegate {
            try { Clipboard.SetText(text.Text); copy.Text = "Đã sao chép"; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "Thử lại"; }
        };
        var close = new Button { Text = "Đóng", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.Add(copy);
        actions.Controls.Add(close);
        layout.Controls.Add(actions);
        CancelButton = close;
        Controls.Add(layout);
        Shown += delegate { close.Focus(); };
    }
}
