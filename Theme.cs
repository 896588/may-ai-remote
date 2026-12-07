using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Light/dark palette that follows Windows (or the user's choice) and styles WinForms controls.
internal static class Theme {
    internal static bool Dark { get; private set; }
    internal static Color Window, Surface, Raised, Text, Muted, Border, Accent, AccentText, Danger, Good, Warn;
    internal static string Choice = "system"; // system | light | dark

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    static Theme() { Refresh(); }

    internal static bool SystemDark() {
        try {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) {
                object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                return value is int && (int)value == 0;
            }
        } catch (System.Security.SecurityException) { return false; }
    }

    internal static void Refresh() {
        Dark = Choice == "dark" || (Choice == "system" && SystemDark());
        if (Dark) {
            Window = Color.FromArgb(24, 27, 31); Surface = Color.FromArgb(32, 36, 41); Raised = Color.FromArgb(44, 49, 56);
            Text = Color.FromArgb(234, 238, 242); Muted = Color.FromArgb(150, 160, 170); Border = Color.FromArgb(62, 69, 78);
            Accent = Color.FromArgb(54, 182, 172); AccentText = Color.FromArgb(10, 24, 26);
            Danger = Color.FromArgb(255, 128, 128); Good = Color.FromArgb(86, 214, 140); Warn = Color.FromArgb(240, 190, 90);
        } else {
            Window = Color.FromArgb(242, 245, 247); Surface = Color.White; Raised = Color.FromArgb(236, 241, 244);
            Text = Color.FromArgb(19, 34, 47); Muted = Color.FromArgb(88, 102, 115); Border = Color.FromArgb(206, 215, 222);
            Accent = Color.FromArgb(8, 104, 110); AccentText = Color.White;
            Danger = Color.FromArgb(190, 40, 40); Good = Color.FromArgb(24, 140, 80); Warn = Color.FromArgb(176, 110, 0);
        }
    }

    internal static void TitleBar(Form form) {
        if (!form.IsHandleCreated) return;
        int value = Dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, 20, ref value, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 2004+)
    }

    // Display scale of this per-monitor-aware process. Control.DeviceDpi stays 96 on .NET Framework unless
    // app.config opts in, so it cannot be used: at 175 % it would leave every pixel size at 100 %.
    private static float scale;
    internal static float Scale {
        get {
            if (scale <= 0) {
                try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f; } catch (Exception) { scale = 1f; }
                if (scale < 1f) scale = 1f;
            }
            return scale;
        }
    }

    internal static int Px(int value) { return (int)Math.Round(value * Scale); }
    internal static Padding Pad(int left, int top, int right, int bottom) { return new Padding(Px(left), Px(top), Px(right), Px(bottom)); }

    internal static void Prepare(Form form) {
        form.Font = new Font("Segoe UI", 10f);
        form.AutoScaleDimensions = new SizeF(96f, 96f);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        try { form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
        form.HandleCreated += delegate { TitleBar(form); };
        Apply(form);
    }

    // Recolors a control tree. Controls can opt out with Tag = "keep".
    internal static void Apply(Control root) {
        Style(root);
        foreach (Control child in root.Controls) Apply(child);
    }

    private static void Style(Control c) {
        string tag = c.Tag as string;
        if (tag == "keep") return;
        if (c is Form) { c.BackColor = Window; c.ForeColor = Text; TitleBar((Form)c); return; }
        if (tag == "card") { c.BackColor = Surface; c.ForeColor = Text; return; }
        if (tag == "nav") { c.BackColor = Surface; c.ForeColor = Text; return; }
        if (c is Button) { StyleButton((Button)c); return; }
        if (c is TextBox) { c.BackColor = Raised; c.ForeColor = Text; ((TextBox)c).BorderStyle = BorderStyle.FixedSingle; return; }
        if (c is ComboBox) {
            var box = (ComboBox)c;
            box.FlatStyle = FlatStyle.Flat; box.BackColor = Raised; box.ForeColor = Text;
            if (box.DropDownStyle == ComboBoxStyle.DropDownList) {
                box.DrawMode = DrawMode.OwnerDrawFixed;
                box.DrawItem -= DrawCombo;
                box.DrawItem += DrawCombo;
            }
            return;
        }
        if (c is CheckBox || c is RadioButton) { c.BackColor = Color.Transparent; c.ForeColor = Text; return; }
        if (c is Label) {
            c.BackColor = Color.Transparent;
            c.ForeColor = tag == "muted" ? Muted : tag == "danger" ? Danger : tag == "good" ? Good : tag == "accent" ? Accent : Text;
            return;
        }
        if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel) { c.BackColor = c.Parent == null ? Window : Color.Transparent; c.ForeColor = Text; return; }
        c.BackColor = Surface; c.ForeColor = Text;
    }

    private static void DrawCombo(object sender, DrawItemEventArgs e) {
        var box = (ComboBox)sender;
        bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var back = new SolidBrush(selected ? Accent : Raised)) e.Graphics.FillRectangle(back, e.Bounds);
        if (e.Index >= 0)
            TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, e.Bounds, selected ? AccentText : Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    internal static void StyleButton(Button b) {
        string tag = b.Tag as string;
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.FlatAppearance.BorderSize = tag == "primary" || tag == "navitem" || tag == "navactive" ? 0 : 1;
        b.FlatAppearance.BorderColor = Border;
        if (tag == "primary") {
            b.BackColor = Accent; b.ForeColor = AccentText;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Accent, 0.15f);
        } else if (tag == "navactive") {
            b.BackColor = Raised; b.ForeColor = Accent;
            b.FlatAppearance.MouseOverBackColor = Raised;
        } else if (tag == "navitem") {
            b.BackColor = Surface; b.ForeColor = Text;
            b.FlatAppearance.MouseOverBackColor = Raised;
        } else {
            b.BackColor = Surface; b.ForeColor = tag == "danger" ? Danger : Text;
            b.FlatAppearance.MouseOverBackColor = Raised;
        }
        b.FlatAppearance.MouseDownBackColor = Raised;
    }

    internal static Button MakeButton(string text, string kind = null) {
        var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Tag = kind, Padding = Theme.Pad(8, 2, 8, 2), Margin = Theme.Pad(0, 0, 8, 6) };
        StyleButton(button);
        return button;
    }

    internal static Label MakeLabel(string text, string kind = null, float size = 0, bool bold = false) {
        var label = new Label { Text = text, AutoSize = true, Tag = kind, MaximumSize = new Size(Theme.Px(600), 0), Margin = Theme.Pad(0, 2, 0, 4) };
        if (size > 0 || bold) label.Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size > 0 ? size : 10f);
        Style(label);
        return label;
    }
}
