using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class RemoteWindow : Form {
    private static readonly string[] Pages = { "connect", "transfer", "settings", "devices", "help", "about" };
    private readonly Settings settings = Settings.Load();
    private readonly EventWaitHandle wake;
    private readonly bool startHidden;
    private readonly string layoutRole;
    private readonly System.Windows.Forms.Timer routeWatch = new System.Windows.Forms.Timer { Interval = 2000 };
    private readonly System.Windows.Forms.Timer enrollmentTimeout = new System.Windows.Forms.Timer { Interval = 120000 };
    private readonly System.Windows.Forms.Timer wakeWatch = new System.Windows.Forms.Timer { Interval = 250 };
    private readonly System.Windows.Forms.Timer clipboardWatch = new System.Windows.Forms.Timer { Interval = 3000 };
    private readonly System.Windows.Forms.Timer presence = new System.Windows.Forms.Timer { Interval = 15000 };
    private readonly System.Windows.Forms.Timer placement = new System.Windows.Forms.Timer { Interval = 700 };

    // UI (rebuilt when language or theme changes)
    private Panel content;
    private Label pageTitle, status, pill, pillDetail, quality, clipboardStatus, transferStatus;
    private ComboBox server;
    private Button connectButton, endButton;
    private ProgressBar transferProgress;
    private readonly Dictionary<string, Button> nav = new Dictionary<string, Button>();
    private readonly Dictionary<string, Control> pages = new Dictionary<string, Control>();
    private string currentPage = "connect";

    // State
    private string clipboardTarget, clipboardPeer, lastVideoTarget, moonlightPath, videoPeer;
    private ClipboardLink link, enrollmentListener;
    private ClipboardSync clipboardSync;
    private KeyboardBridge typingBridge;
    private Process videoProcess;
    private SessionBar sessionBar;
    private Action<string> sessionNote;
    private NotifyIcon tray;
    private ToolStripMenuItem trayLarge;
    private bool exiting, watching, balloonShown, targetOnline;
    private int routeMisses, placementTries;
    private DateTime lastTaskManagerRequest;
    private string lastClipError;
    private PairingHost pairingHost;
    private readonly PairingLimiter pairingLimiter = new PairingLimiter();
    private readonly PendingSweep pendingSweep = new PendingSweep();
    private Process pairProcess;
    private bool passwordAsked, sweeping, ending, switching;
    private bool mainHotkey, quitHotkey;

    internal RemoteWindow(bool background, EventWaitHandle wakeSignal, string layoutRole = null) {
        startHidden = background;
        wake = wakeSignal;
        this.layoutRole = layoutRole;
        L.Use(settings.Get("language", "vi"));
        if (layoutRole == null) Theme.Choice = settings.Get("theme", "system");
        Theme.Refresh();
        Text = Brand.Name;
        Theme.Prepare(this);
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(Theme.Px(1000), area.Width * 9 / 10), Math.Min(Theme.Px(680), area.Height * 9 / 10));
        MinimumSize = new Size(Math.Min(Theme.Px(860), area.Width), Math.Min(Theme.Px(560), area.Height));
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
        DragDrop += (s, e) => SendFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);
        BuildUi();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;

        routeWatch.Tick += GuardRoute;
        enrollmentTimeout.Tick += delegate {
            DropPendingOnHost(clipboardTarget ?? lastVideoTarget);
            StopEnrollment();
            StartClipboard();
            SetStatus(L.T("pair.timeout"));
        };
        clipboardWatch.Tick += delegate { if (link == null && enrollmentListener == null) StartClipboard(); StartPairingHost(); };
        wakeWatch.Tick += delegate { if (wake.WaitOne(0)) ShowFromTray(); };
        presence.Tick += async delegate { await CheckPresence(); };
        presence.Tick += delegate { SweepPending(); };
        placement.Tick += delegate { PlaceStream(); };
        Shown += delegate {
            if (layoutRole != null) { ShowPage(Array.IndexOf(Pages, layoutRole) >= 0 ? layoutRole : "connect"); return; }
            wakeWatch.Start();
            CreateTray();
            try {
                clipboardSync = new ClipboardSync(this, () => link);
                clipboardSync.Status += line => { if (clipboardStatus != null) clipboardStatus.Text = line; };
                clipboardSync.Notify += (title, body) => Balloon(title, body);
                clipboardSync.Progress += ShowTransferProgress;
            } catch (Exception ex) {
                AppLog.Write("Clipboard watcher: " + ex);
                SetStatus(ex.GetBaseException().Message);
            }
            StartClipboard();
            StartPairingHost();
            clipboardWatch.Start();
            presence.Start();
            Task.Run(() => CheckPresence());
            if (startHidden) {
                BeginInvoke((Action)Hide);
                if (!PairingPassword.IsSet()) Balloon(L.T("password.title"), L.T("password.missing"));
            } else BeginInvoke((Action)AskPasswordOnce);
        };
        FormClosing += (sender, e) => {
            if (!exiting && tray != null && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                Hide();
                Balloon(L.F("tray.still.title", Brand.Name), L.T("tray.still.body"), true);
            }
        };
        FormClosed += delegate {
            AppLog.Write("Main window closed.");
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            StopEnrollment();
            StopPairingHost();
            StopSharing();
            StopTypingBridge();
            if (clipboardSync != null) clipboardSync.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (sessionBar != null) sessionBar.Dispose();
            foreach (var t in new[] { clipboardWatch, routeWatch, enrollmentTimeout, wakeWatch, presence, placement }) t.Dispose();
        };
    }

    private bool IsHost { get { string role = layoutRole ?? AppPaths.Role; return role == "host" || role == "host-video"; } }

    // ---------------- layout ----------------

    private void OnPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) {
        if (Theme.Choice != "system") return;
        bool before = Theme.Dark;
        Theme.Refresh();
        if (before != Theme.Dark) BeginInvoke((Action)RebuildUi);
    }

    private void RebuildUi() {
        string keep = currentPage;
        string target = server == null ? "" : server.Text;
        SuspendLayout();
        foreach (Control c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); c.Dispose(); }
        nav.Clear(); pages.Clear();
        BuildUi();
        server.Text = target;
        ShowPage(keep);
        ResumeLayout(true);
        if (tray != null) RebuildTrayMenu();
    }

    private void BuildUi() {
        Theme.Apply(this);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.Px(212)));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(grid);

        var side = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = Theme.Pad(14, 18, 10, 10), Margin = Padding.Empty, Tag = "nav" };
        var brand = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Theme.Pad(4, 0, 0, 22) };
        var mark = new PictureBox { Size = new Size(Theme.Px(32), Theme.Px(32)), SizeMode = PictureBoxSizeMode.Zoom, Margin = Theme.Pad(0, 2, 8, 0), Tag = "keep", BackColor = Color.Transparent };
        try { using (var icon = new Icon(Icon, 48, 48)) mark.Image = icon.ToBitmap(); } catch (Exception) { }
        brand.Controls.Add(mark);
        brand.Controls.Add(Theme.MakeLabel(Brand.Name, null, 15f, true));
        side.Controls.Add(brand);
        foreach (string page in Pages) {
            var item = Theme.MakeButton(L.T("nav." + page), "navitem");
            item.AutoSize = false;
            item.Size = new Size(Theme.Px(184), Theme.Px(40));
            item.TextAlign = ContentAlignment.MiddleLeft;
            item.Padding = Theme.Pad(12, 0, 0, 0);
            item.Margin = Theme.Pad(0, 0, 0, 4);
            string name = page;
            item.Click += delegate { ShowPage(name); };
            nav[page] = item;
            side.Controls.Add(item);
        }
        side.Controls.Add(Theme.MakeLabel(L.F("about.version", Brand.Version), "muted"));
        grid.Controls.Add(side, 0, 0);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = Theme.Pad(26, 18, 26, 12), Margin = Padding.Empty };
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pageTitle = Theme.MakeLabel("", null, 19f, true);
        pageTitle.Margin = Theme.Pad(0, 0, 0, 10);
        right.Controls.Add(pageTitle, 0, 0);
        content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        right.Controls.Add(content, 0, 1);
        status = Theme.MakeLabel(L.T("status.idle"), "muted");
        status.Margin = Theme.Pad(0, 8, 0, 0);
        right.Controls.Add(status, 0, 2);
        grid.Controls.Add(right, 1, 0);

        AddPage("connect", BuildConnect());
        AddPage("transfer", BuildTransfer());
        AddPage("settings", BuildSettings());
        AddPage("devices", BuildDevices());
        AddPage("help", BuildHelp());
        AddPage("about", BuildAbout());
        Theme.Apply(content);
        ShowPage(currentPage);
        UpdateSessionUi();
    }

    private void AddPage(string name, Control page) {
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        pages[name] = page;
        content.Controls.Add(page);
    }

    private void ShowPage(string name) {
        currentPage = name;
        foreach (var pair in pages) pair.Value.Visible = pair.Key == name;
        foreach (var pair in nav) { pair.Value.Tag = pair.Key == name ? "navactive" : "navitem"; Theme.StyleButton(pair.Value); }
        pageTitle.Text = L.T("nav." + name);
        if (name == "connect") RefreshQuality();
    }

    private static FlowLayoutPanel Page() {
        var page = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = Theme.Pad(0, 0, 12, 0) };
        // Every card as wide as the page, so the right edges line up and text uses the room it has.
        page.ClientSizeChanged += delegate { FitCards(page); };
        page.VisibleChanged += delegate { if (page.Visible) FitCards(page); };
        return page;
    }

    private static void FitCards(FlowLayoutPanel page) {
        int width = page.ClientSize.Width - page.Padding.Horizontal;
        if (width <= 0) return;
        page.SuspendLayout();
        foreach (Control card in page.Controls) {
            int w = Math.Max(width - card.Margin.Horizontal, 200);
            if (!card.AutoSize) { card.Width = w; continue; } // the fixed-height drop zone
            card.MinimumSize = new Size(w, 0);
            card.MaximumSize = new Size(w, 0);
            int inner = w - card.Padding.Horizontal;
            foreach (Control child in card.Controls) {
                if (child is Label) child.MaximumSize = new Size(inner, 0);
                else if (child is FlowLayoutPanel && ((FlowLayoutPanel)child).WrapContents) child.MaximumSize = new Size(inner, 0);
            }
        }
        page.ResumeLayout(true);
    }

    private static Panel Card(params Control[] children) {
        var card = new FlowLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = Theme.Pad(16, 12, 16, 10), Margin = Theme.Pad(0, 0, 0, 12), Tag = "card", MinimumSize = new Size(Theme.Px(620), 0)
        };
        foreach (var child in children) card.Controls.Add(child);
        return card;
    }

    private static FlowLayoutPanel Row(params Control[] controls) {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Theme.Pad(0, 2, 0, 2), MaximumSize = new Size(Theme.Px(720), 0) };
        foreach (var c in controls) row.Controls.Add(c);
        return row;
    }

    private static Control Field(string label, params Control[] controls) {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Theme.Pad(0, 1, 0, 1) };
        var text = Theme.MakeLabel(label);
        text.AutoSize = false; text.Width = Theme.Px(175); text.Height = Theme.Px(30); text.TextAlign = ContentAlignment.MiddleLeft;
        row.Controls.Add(text);
        foreach (var c in controls) { c.Margin = Theme.Pad(0, 3, 8, 3); row.Controls.Add(c); }
        return row;
    }

    private ComboBox Choice(string key, string fallback, params string[] values) {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.Px(330) };
        foreach (string v in values) {
            string labelKey = "opt." + key + "." + v.Replace('.', '_');
            string label = L.T(labelKey);
            box.Items.Add(new Option(v, label == labelKey ? v : label));
        }
        string current = settings.Get(key, fallback);
        box.SelectedItem = box.Items.Cast<Option>().FirstOrDefault(o => o.Value == current) ?? box.Items[0];
        box.SelectedIndexChanged += delegate { settings.Set(key, ((Option)box.SelectedItem).Value); SaveSettings(); };
        return box;
    }

    private CheckBox Toggle(string key, bool fallback, string text) {
        var box = new CheckBox { Text = text, AutoSize = true, Checked = settings.Flag(key, fallback), Margin = Theme.Pad(0, 4, 0, 4) };
        box.CheckedChanged += delegate { settings.Set(key, box.Checked); SaveSettings(); };
        return box;
    }

    private sealed class Option {
        internal readonly string Value, Label;
        internal Option(string value, string label) { Value = value; Label = label; }
        public override string ToString() { return Label; }
    }

    private void SaveSettings() {
        try { settings.Save(); } catch (IOException ex) { AppLog.Write("Settings save failed: " + ex.Message); }
    }

    // ---------------- pages ----------------

    private Control BuildConnect() {
        var page = Page();
        pill = Theme.MakeLabel("", null, 13f, true);
        pillDetail = Theme.MakeLabel("", "muted");
        page.Controls.Add(Card(pill, pillDetail));

        server = new ComboBox { Width = Theme.Px(300), AccessibleName = L.T("connect.target") };
        server.Text = settings.Get("target", "");
        lastVideoTarget = settings.Get("target", "");
        var find = Theme.MakeButton(L.T("connect.find"));
        find.Click += async delegate { await FindDevices(find); };
        connectButton = Theme.MakeButton(L.T("connect.connect"), "primary");
        connectButton.Padding = Theme.Pad(18, 6, 18, 6);
        connectButton.Click += delegate {
            Process process = videoProcess;
            if (process == null || process.HasExited) OpenDesktop();
            else if (sessionBar == null || !sessionBar.ReturnToStream()) SetStatus(L.T("connect.return.hint"));
        };
        endButton = Theme.MakeButton(L.T("connect.end"), "danger");
        endButton.Click += delegate { EndStream(); };
        var pair = Theme.MakeButton(L.T("connect.pair"));
        pair.Click += async delegate { await PairVideo(pair); };
        var setMain = Theme.MakeButton(L.T("connect.main.set"));
        setMain.Click += async delegate { await SetMainTarget(setMain); };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("connect.target"), null, 0, true), Row(server, find), Row(connectButton, endButton, pair, setMain)));

        quality = Theme.MakeLabel("", "muted");
        var report = Theme.MakeButton(L.T("connect.report"));
        report.Click += delegate { ShowReport(); };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("connect.quality"), null, 0, true), quality, Row(report)));

        var tasks = Theme.MakeButton(L.T("remote.taskmgr"));
        tasks.Click += async delegate { SetStatus(await RemoteAction("taskmgr")); };
        var lockButton = Theme.MakeButton(L.T("remote.lock"));
        lockButton.Click += async delegate { SetStatus(await RemoteAction("lock")); };
        var restart = Theme.MakeButton(L.T("remote.restart"), "danger");
        restart.Click += async delegate {
            if (MessageBox.Show(this, L.T("remote.restart.confirm"), Brand.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            SetStatus(await RemoteAction("restart"));
        };
        var wakeButton = Theme.MakeButton(L.T("remote.wake"));
        wakeButton.Click += delegate { WakeTarget(); };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("remote.title"), null, 0, true), Theme.MakeLabel(L.T("remote.hint"), "muted"), Row(tasks, lockButton, restart, wakeButton)));
        return page;
    }

    private Control BuildTransfer() {
        var page = Page();
        var drop = new Label {
            Text = L.T("transfer.drop"), AutoSize = false, Size = new Size(Theme.Px(620), Theme.Px(130)), TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle, AllowDrop = true, Margin = Theme.Pad(0, 0, 0, 10), Tag = "card"
        };
        drop.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
        drop.DragDrop += (s, e) => SendFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);
        page.Controls.Add(drop);
        var pickFiles = Theme.MakeButton(L.T("transfer.files"), "primary");
        pickFiles.Click += delegate { PickAndSend(false); };
        var pickFolder = Theme.MakeButton(L.T("transfer.folder"));
        pickFolder.Click += delegate { PickAndSend(true); };
        var received = Theme.MakeButton(L.T("transfer.received"));
        received.Click += delegate { OpenFolder(Path.Combine(AppPaths.Root, "Received")); };
        transferProgress = new ProgressBar { Width = Theme.Px(580), Height = Theme.Px(14), Visible = false, Margin = Theme.Pad(0, 8, 0, 4) };
        transferStatus = Theme.MakeLabel("", "muted");
        page.Controls.Add(Card(Row(pickFiles, pickFolder, received), transferProgress, transferStatus));
        clipboardStatus = Theme.MakeLabel(L.T("clip.waiting"), "muted");
        IPAddress local = ClipboardLink.FindLocal();
        page.Controls.Add(Card(Theme.MakeLabel(L.T("clip.title"), null, 0, true), Theme.MakeLabel(L.T("clip.hint"), "muted"),
            Theme.MakeLabel(local == null ? L.T("net.none") : L.F("net.address", local), "muted"), clipboardStatus));
        return page;
    }

    private Control BuildSettings() {
        var page = Page();
        var language = Choice("language", "vi", "vi", "en");
        language.SelectedIndexChanged += delegate { L.Use(settings.Get("language", "vi")); RebuildUi(); };
        var theme = Choice("theme", "system", "system", "light", "dark");
        theme.SelectedIndexChanged += delegate { Theme.Choice = settings.Get("theme", "system"); Theme.Refresh(); RebuildUi(); };
        var startup = new CheckBox { Text = L.T("settings.startup"), AutoSize = true, Margin = Theme.Pad(0, 4, 0, 4) };
        try { startup.Checked = StartWithWindows.Enabled; } catch (Exception) { }
        startup.CheckedChanged += delegate {
            try { StartWithWindows.Set(startup.Checked); } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
        };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("settings.app"), null, 0, true), Field(L.T("settings.language"), language), Field(L.T("settings.theme"), theme), startup));
        var passwordState = Theme.MakeLabel(PairingPassword.IsSet() ? L.T("password.set") : L.T("password.none"), "muted");
        var changePassword = Theme.MakeButton(PairingPassword.IsSet() ? L.T("password.change") : L.T("password.create"));
        changePassword.Click += delegate { if (AskPassword()) { passwordState.Text = L.T("password.set"); changePassword.Text = L.T("password.change"); } };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("password.title"), null, 0, true), passwordState, Row(changePassword)));

        var resolution = new ComboBox { Width = Theme.Px(330) };
        resolution.Items.Add(new Option("auto", L.T("opt.resolution.auto")));
        foreach (string size in new[] { "1920x1080", "1920x1200", "2560x1440", "2560x1600", "3840x2160" }) resolution.Items.Add(new Option(size, size));
        string chosen = settings.Get("resolution", "auto");
        resolution.SelectedItem = resolution.Items.Cast<Option>().FirstOrDefault(o => o.Value == chosen);
        if (resolution.SelectedItem == null) resolution.Text = chosen;
        resolution.SelectedIndexChanged += delegate { if (resolution.SelectedItem != null) { settings.Set("resolution", ((Option)resolution.SelectedItem).Value); SaveSettings(); } };
        resolution.Leave += delegate { if (resolution.SelectedItem == null && resolution.Text.Trim().Length > 0) { settings.Set("resolution", resolution.Text.Trim()); SaveSettings(); } };
        var monitors = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.Px(330) };
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
            monitors.Items.Add(new Option(screens[i].DeviceName, L.F("opt.monitor", i + 1, screens[i].Bounds.Width + "×" + screens[i].Bounds.Height) + (screens[i].Primary ? " · " + L.T("opt.monitor.primary") : "")));
        string monitor = settings.Get("monitor", "");
        monitors.SelectedItem = monitors.Items.Cast<Option>().FirstOrDefault(o => o.Value == monitor) ?? monitors.Items.Cast<Option>().First(o => o.Label.Contains(L.T("opt.monitor.primary")));
        monitors.SelectedIndexChanged += delegate { settings.Set("monitor", ((Option)monitors.SelectedItem).Value); SaveSettings(); };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("settings.video"), null, 0, true),
            Field(L.T("settings.resolution"), resolution),
            Field(L.T("settings.monitor"), monitors),
            Field(L.T("settings.display"), Choice("display", "borderless", "borderless", "fullscreen", "windowed")),
            Field(L.T("settings.fps"), Choice("fps", "120", "60", "90", "120", "144", "165")),
            Field(L.T("settings.mode"), Choice("mode", "work", "work", "game")),
            Field(L.T("settings.codec"), Choice("codec", "auto", "auto", "HEVC", "H.264")),
            Field(L.T("settings.bitrate"), Choice("bitrate", "auto", "auto", "25", "40", "60", "80", "100", "120", "150")),
            Toggle("yuv444", false, L.T("settings.yuv444")),
            Toggle("matchDisplay", true, L.T("settings.matchDisplay")),
            Toggle("stats", true, L.T("settings.stats")),
            Toggle("toolbar", true, L.T("settings.toolbar"))));
        page.Controls.Add(Card(Theme.MakeLabel(L.T("settings.input"), null, 0, true),
            Field(L.T("settings.audio"), Choice("audio", "local", "local", "host")),
            Toggle("muteOnFocusLoss", false, L.T("settings.mute")),
            Toggle("typingBridge", true, L.T("settings.typing")),
            Theme.MakeLabel(L.T("settings.typing.hint"), "muted")));
        if (IsHost && !AppPaths.UseCurrentDisplay) {
            var hostMode = new TextBox { Width = Theme.Px(160), AccessibleName = L.T("settings.virtual") };
            var apply = Theme.MakeButton(L.T("settings.apply"));
            apply.Click += async delegate { await SetHostMode(apply, hostMode.Text); };
            page.Controls.Add(Card(Theme.MakeLabel(L.T("settings.host"), null, 0, true), Field(L.T("settings.virtual"), hostMode, apply), Theme.MakeLabel(L.T("settings.virtual.hint"), "muted")));
        }
        return page;
    }

    private Control BuildDevices() {
        var page = Page();
        IPAddress local = ClipboardLink.FindLocal();
        var incoming = Theme.MakeButton(IsHost ? L.T("devices.allowed") : L.T("devices.enable"), "primary");
        incoming.Click += async delegate {
            if (AppPaths.Role == "host") { ShowDeviceAccess(false); return; }
            using (var display = new DisplayChoiceWindow()) {
                if (display.ShowDialog(this) == DialogResult.OK && await EnableIncoming(display.UseCurrent, incoming)) {
                    incoming.Text = L.T("devices.allowed");
                    ShowDeviceAccess(false);
                }
            }
        };
        var phone = Theme.MakeButton(L.T("devices.phone"));
        phone.Click += delegate {
            if (AppPaths.Role == "host") ShowDeviceAccess(true);
            else MessageBox.Show(this, L.T("devices.phone.hint"), L.T("devices.phone"));
        };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("devices.incoming"), null, 0, true), Theme.MakeLabel(IsHost ? (AppPaths.UseCurrentDisplay ? L.T("devices.shared.current") : WindowsDisplay.Describe()) : L.T("devices.incoming.off"), "muted"),
            Row(incoming, phone)));
        page.Controls.Add(Card(Theme.MakeLabel(L.T("devices.network"), null, 0, true),
            Theme.MakeLabel(local == null ? L.T("net.none") : L.F("net.address", local), "muted"),
            Theme.MakeLabel(WakeInfoText(), "muted")));
        return page;
    }

    private Control BuildHelp() {
        var page = Page();
        page.Controls.Add(Card(Theme.MakeLabel(L.T("help.connect.title"), null, 0, true), Theme.MakeLabel(L.T("help.connect"), null)));
        page.Controls.Add(Card(Theme.MakeLabel(L.T("help.keys.title"), null, 0, true), Theme.MakeLabel(L.T("help.keys"), null)));
        var diagnostics = Theme.MakeButton(L.T("help.diagnostics"));
        diagnostics.Click += async delegate { await CopyDiagnostics(diagnostics); };
        var export = Theme.MakeButton(L.T("help.export"), "primary");
        export.Click += async delegate { await ExportLogs(export); };
        var logs = Theme.MakeButton(L.T("help.logs"));
        logs.Click += delegate { OpenFolder(AppLog.Folder); };
        var remove = Theme.MakeButton(L.T("help.uninstall"), "danger");
        remove.Click += delegate { if (Removal.Confirm(this)) ExitApp(); };
        page.Controls.Add(Card(Theme.MakeLabel(L.T("help.support.title"), null, 0, true), Row(export, diagnostics, logs, remove)));
        return page;
    }

    private Control BuildAbout() {
        var page = Page();
        var check = Theme.MakeButton(L.T("about.check"), "primary");
        var result = Theme.MakeLabel("", "muted");
        check.Click += async delegate { await CheckUpdate(check, result); };
        var releases = Theme.MakeButton(L.T("about.releases"));
        releases.Click += delegate { OpenUrl(Brand.Releases); };
        page.Controls.Add(Card(Theme.MakeLabel(Brand.Name, null, 15f, true), Theme.MakeLabel(L.F("about.version", Brand.Version), "muted"),
            Theme.MakeLabel(L.T("about.description")), Row(check, releases), result));
        page.Controls.Add(Card(Theme.MakeLabel(L.T("about.components"), null, 0, true), Theme.MakeLabel(L.T("about.components.list"), "muted")));
        return page;
    }

    private string WakeInfoText() {
        string target = SelectedTarget();
        var info = HostInfo.Read(settings.Get("hostinfo." + target, ""));
        string mac;
        return info.TryGetValue("mac", out mac) ? L.F("devices.wake.known", target, mac) : L.T("devices.wake.unknown");
    }

    // ---------------- tray ----------------

    private void CreateTray() {
        tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = Brand.Name, Visible = true };
        tray.DoubleClick += delegate { ShowFromTray(); };
        tray.BalloonTipClicked += delegate {
            if (clipboardSync != null && clipboardSync.HasPendingLarge) { clipboardSync.SendPendingLarge(); trayLarge.Visible = false; }
        };
        RebuildTrayMenu();
    }

    private void RebuildTrayMenu() {
        var menu = new ContextMenuStrip();
        menu.Items.Add(L.F("tray.open", Brand.Name), null, delegate { ShowFromTray(); });
        menu.Items.Add(L.T("tray.connect"), null, delegate { ShowFromTray(); ShowPage("connect"); connectButton.PerformClick(); });
        menu.Items.Add(L.T("connect.end"), null, delegate { EndStream(); });
        menu.Items.Add(new ToolStripMenuItem(L.T("tray.main"), null, delegate { SwitchToMain(); }) { ShortcutKeyDisplayString = MainHotkeyText });
        menu.Items.Add(L.T("tray.send"), null, delegate { ShowFromTray(); ShowPage("transfer"); PickAndSend(false); });
        trayLarge = new ToolStripMenuItem(L.T("tray.large"), null, delegate { if (clipboardSync != null) clipboardSync.SendPendingLarge(); trayLarge.Visible = false; }) { Visible = clipboardSync != null && clipboardSync.HasPendingLarge };
        menu.Items.Add(trayLarge);
        menu.Items.Add(L.T("tray.status"), null, delegate { ShowFromTray(); ShowPage("connect"); });
        menu.Items.Add(L.T("nav.settings"), null, delegate { ShowFromTray(); ShowPage("settings"); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("tray.exit"), null, delegate { ExitApp(); });
        var old = tray.ContextMenuStrip;
        tray.ContextMenuStrip = menu;
        if (old != null) old.Dispose();
    }

    private void Balloon(string title, string text, bool once = false) {
        if (tray == null || (once && balloonShown)) return;
        if (once) balloonShown = true;
        if (clipboardSync != null && trayLarge != null) trayLarge.Visible = clipboardSync.HasPendingLarge;
        tray.ShowBalloonTip(4000, title, text, ToolTipIcon.None);
    }

    private void ShowFromTray() {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BeginInvoke((Action)AskPasswordOnce);
    }

    private void ExitApp() { exiting = true; Close(); }

    private void SetStatus(string text) { if (status != null && !IsDisposed) status.Text = text; }

    private void OpenFolder(string folder) {
        try {
            Directory.CreateDirectory(folder);
            using (Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })) { }
        } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
    }

    private void OpenUrl(string url) {
        try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } }
        catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
    }

    // ---------------- session ----------------

    private void UpdateSessionUi() {
        if (connectButton == null) return;
        Process process = videoProcess;
        bool live = process != null && !process.HasExited;
        connectButton.Text = live ? L.T("connect.return") : L.T("connect.connect");
        endButton.Visible = live;
        string target = SelectedTarget();
        if (live) { pill.Text = "● " + L.T("state.session"); pill.Tag = "good"; }
        else if (String.IsNullOrEmpty(target)) { pill.Text = "● " + L.T("state.notarget"); pill.Tag = "muted"; }
        else if (targetOnline) { pill.Text = "● " + L.T("state.ready"); pill.Tag = "accent"; }
        else { pill.Text = "● " + L.T("state.offline"); pill.Tag = "danger"; }
        Theme.Apply(pill);
        string clip = link != null ? L.F("state.clip.on", clipboardPeer) : L.T("state.clip.off");
        pillDetail.Text = (String.IsNullOrEmpty(target) ? "" : target + " · ") + clip;
        if (tray != null) tray.Text = Brand.Name + " · " + pill.Text.TrimStart('●', ' ');
    }

    private async Task CheckPresence() {
        string target = null;
        try { Invoke((Action)delegate { target = SelectedTarget(); }); } catch (InvalidOperationException) { return; }
        if (String.IsNullOrEmpty(target)) return;
        bool online = false;
        try {
            online = await Task.Run(() => {
                IPAddress address;
                string resolved = IPAddress.TryParse(target, out address) ? target : PrivateRoute.ResolvePeer(target);
                return PrivateRoute.Devices().Any(d => d.Address == resolved && d.Online);
            });
        } catch (Exception) { online = false; }
        try {
            BeginInvoke((Action)delegate {
                if (online != targetOnline) AppLog.Write("Target " + target + (online ? " online" : " offline"));
                targetOnline = online;
                UpdateSessionUi();
            });
        } catch (InvalidOperationException) { }
    }

    private void RefreshQuality() {
        if (quality == null) return;
        try {
            string path = Path.Combine(AppPaths.Root, "Sessions");
            string newest = Directory.Exists(path) ? Directory.GetFiles(path, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(10)
                .Select(f => { using (var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) return r.ReadToEnd(); })
                .FirstOrDefault(raw => SessionMetrics.Format(raw).Length > 0) : null;
            quality.Text = newest == null ? L.T("connect.quality.none") : SessionMetrics.Summary(newest);
        } catch (IOException) { quality.Text = L.T("connect.quality.none"); }
    }

    private void ShowReport() {
        try {
            string text = SessionMetrics.Latest();
            if (text.Length == 0) { SetStatus(L.T("connect.report.none")); return; }
            using (var window = new ReportWindow(text)) window.ShowDialog(this);
        } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
    }

    private async Task FindDevices(Button find) {
        find.Enabled = false;
        try {
            string previous = server.Text;
            List<RemoteDevice> found = await Task.Run((Func<List<RemoteDevice>>)PrivateRoute.Devices);
            server.Items.Clear();
            server.Items.AddRange(found.Where(d => d.Platform == "Windows").Cast<object>().ToArray());
            server.Text = previous;
            if (server.Items.Count == 0) SetStatus(L.T("connect.find.none"));
            else { server.Focus(); server.DroppedDown = true; }
        } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
        finally { find.Enabled = true; }
    }

    private string SelectedTarget() {
        if (server == null) return settings.Get("target", "");
        var device = server.SelectedItem as RemoteDevice;
        return device != null ? device.Address : server.Text.Trim();
    }

    private Screen ChosenScreen() {
        string name = settings.Get("monitor", "");
        return Screen.AllScreens.FirstOrDefault(s => s.DeviceName == name) ?? Screen.FromControl(this);
    }

    private string StreamResolution() {
        string value = settings.Get("resolution", "auto");
        if (value == "auto") {
            Rectangle bounds = ChosenScreen().Bounds;
            return (bounds.Width & -2) + "x" + (bounds.Height & -2);
        }
        string[] parts = value.Trim().ToLowerInvariant().Replace("×", "x").Split('x');
        int w, h;
        if (parts.Length != 2 || !int.TryParse(parts[0], out w) || !int.TryParse(parts[1], out h) || w < 640 || w > 7680 || h < 360 || h > 4320 || w % 2 != 0 || h % 2 != 0)
            throw new ArgumentException(L.T("err.resolution"));
        return w + "x" + h;
    }

    internal static string StreamArguments(string target, string size, int frames, bool game, bool overlay, string quality,
        string display = "borderless", string format = null, bool audioOnHost = false, bool muteOnFocusLoss = false, bool yuv444 = false) {
        IPAddress address;
        if (!IPAddress.TryParse(target, out address) || !ClipboardLink.IsTailnet(address)) throw new ArgumentException(L.T("err.target"));
        if (!Regex.IsMatch(size, "^[0-9]{3,4}x[0-9]{3,4}$") || frames < 30 || frames > 240) throw new ArgumentException(L.T("err.video"));
        if (display != "borderless" && display != "fullscreen" && display != "windowed") display = "borderless";
        string text = "stream --resolution " + size + " --fps " + frames + " --display-mode " + display +
            " --capture-system-keys " + (display == "windowed" ? "fullscreen" : "always") + " --video-decoder auto " +
            (game ? "--no-absolute-mouse --no-frame-pacing --no-vsync" : "--absolute-mouse --frame-pacing --vsync") +
            (audioOnHost ? " --audio-on-host" : " --no-audio-on-host") + (muteOnFocusLoss ? " --mute-on-focus-loss" : " --no-mute-on-focus-loss") +
            (yuv444 ? " --yuv444" : " --no-yuv444");
        if (overlay) text += " --performance-overlay";
        if (format == "HEVC" || format == "H.264") text += " --video-codec " + format;
        int result;
        if (int.TryParse(quality, out result) && result >= 10 && result <= 150) text += " --bitrate " + result * 1000;
        return text + " " + address + " Desktop";
    }

    private async void OpenDesktop() {
        connectButton.Enabled = false;
        try {
            string host = SelectedTarget();
            string chosen = StreamResolution();
            int frameRate = int.Parse(settings.Get("fps", "120"));
            bool game = settings.Get("mode", "work") == "game";
            SetStatus(L.T("connect.checking"));
            string target = await Task.Run(() => PrivateRoute.ResolvePeer(host));
            string route = await Task.Run(() => PrivateRoute.EndpointOf(PrivateRoute.RequireDirect(target)));
            settings.Set("target", target);
            lastVideoTarget = target;
            SaveSettings();
            await PrepareVideo();
            if (Process.GetProcessesByName("Moonlight").Length != 0) throw new IOException(L.T("connect.busy"));
            UseClipboardPeer(target);
            if (settings.Flag("matchDisplay", true) && link != null && clipboardPeer == target) {
                SetStatus(L.F("connect.display", chosen + "@" + frameRate));
                string result = await RemoteAction("display " + chosen + "@" + frameRate);
                AppLog.Write("Display match: " + result);
            }
            string display = settings.Get("display", "borderless");
            if (!settings.Flag("toolbar", true) && display == "borderless") display = "fullscreen";
            string args = StreamArguments(target, chosen, frameRate, game, settings.Flag("stats", true), settings.Get("bitrate", "auto"), display,
                settings.Get("codec", "auto"), settings.Get("audio", "local") == "host", settings.Flag("muteOnFocusLoss", false), settings.Flag("yuv444", false));
            videoProcess = LaunchVideo(args, frameRate, chosen, game, settings.Get("bitrate", "auto"), route, settings.Get("codec", "auto"), display);
            if (sessionBar != null) sessionBar.Dispose();
            sessionBar = new SessionBar(videoProcess, GoLocal, EndStream, settings.Flag("toolbar", true), () => RemoteAction("taskmgr"), () => BeginInvoke((Action)delegate { PickAndSend(false); }));
            videoPeer = target;
            routeMisses = 0;
            routeWatch.Start();
            placementTries = 0;
            placement.Start();
            StartTypingBridge(game);
            AppLog.Write("Session started: " + chosen + "@" + frameRate + ", " + (game ? "game" : "work") + ", " + display + ", route " + route);
            SetStatus(L.T("connect.keys"));
            Balloon(L.T("toast.connected"), target);
        } catch (Exception ex) {
            AppLog.Write("Connect failed: " + ex.GetBaseException().Message);
            SetStatus(ex.GetBaseException().Message);
        } finally {
            connectButton.Enabled = true;
            UpdateSessionUi();
        }
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);

    // Moves the stream window to the monitor chosen in Settings (borderless and windowed modes).
    private void PlaceStream() {
        Process process = videoProcess;
        if (process == null || process.HasExited || ++placementTries > 30) { placement.Stop(); return; }
        try {
            process.Refresh();
            IntPtr window = process.MainWindowHandle;
            if (window == IntPtr.Zero || IsIconic(window)) return;
            Screen target = ChosenScreen();
            placement.Stop();
            if (Screen.FromHandle(window).DeviceName == target.DeviceName || settings.Get("display", "borderless") == "fullscreen") return;
            Rectangle area = settings.Get("display", "borderless") == "windowed" ? target.WorkingArea : target.Bounds;
            SetWindowPos(window, IntPtr.Zero, area.Left, area.Top, area.Width, area.Height, 0x0014); // NOZORDER | NOACTIVATE
            AppLog.Write("Stream window moved to " + target.DeviceName);
        } catch (InvalidOperationException) { placement.Stop(); }
    }

    private void GoLocal() {
        if (sessionBar == null || !sessionBar.GoLocal()) { SetStatus(L.T("connect.golocal.hint")); return; }
        ShowFromTray();
        SetStatus(L.T("connect.golocal"));
    }

    private async void EndStream() { await StopStream(); }

    // Disconnect: close every Moonlight window, kill it if it does not exit, then reset the session state
    // right away instead of waiting for the next route check.
    private async Task StopStream() {
        Process process = videoProcess;
        if (process == null) { UpdateSessionUi(); return; }
        if (ending) return;
        ending = true;
        if (endButton != null) endButton.Enabled = false;
        try {
            SetStatus(L.T("connect.ending"));
            string how = await Task.Run(() => StreamStop.Stop(process, 4000));
            AppLog.Write("Disconnect requested: " + how);
            if (sessionNote != null) sessionNote("Disconnect requested by user: " + how);
            if (how == "failed") { SetStatus(L.T("connect.end.hint")); return; }
            FinishSession(process);
        } finally {
            ending = false;
            if (endButton != null) endButton.Enabled = true;
        }
    }

    // Returns the app to the idle state once the stream process is gone. Safe to call more than once.
    private void FinishSession(Process process) {
        routeWatch.Stop();
        placement.Stop();
        StopTypingBridge();
        if (link == null) clipboardTarget = null;
        if (sessionBar != null) { sessionBar.Dispose(); sessionBar = null; }
        if (status != null && status.Text == L.T("connect.ending")) SetStatus(L.T("connect.ended"));
        if (process != null && videoProcess == process) { videoProcess = null; Balloon(L.T("toast.ended"), L.T("connect.ended")); AppLog.Write("Session ended."); }
        UpdateSessionUi();
        RefreshQuality();
    }

    // ---------------- main computer ----------------

    private const int MainHotkeyId = 0x4D4C, QuitHotkeyId = 0x4D4D;
    internal const string MainHotkeyText = "Ctrl+Alt+1", QuitHotkeyText = "Ctrl+Alt+Shift+Q";
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);

    // Ctrl+Alt+1 is pressed with the left hand alone and works system-wide, also while the stream window has focus:
    // Moonlight's own shortcuts are Ctrl+Alt+Shift + letters, and Windows consumes a registered hotkey, so it never reaches the remote.
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        if (layoutRole != null) return;
        mainHotkey = RegisterHotKey(Handle, MainHotkeyId, 0x0001 | 0x0002 | 0x4000, 0x31); // Alt|Ctrl|NoRepeat, '1'
        if (!mainHotkey) AppLog.Write("Main computer hotkey " + MainHotkeyText + " is taken by another app.");
        // Moonlight's own Ctrl+Alt+Shift+Q did not reach it on the controlling laptop, so the app takes the combination
        // and runs the same disconnect as the Ngắt phiên button.
        quitHotkey = RegisterHotKey(Handle, QuitHotkeyId, 0x0001 | 0x0002 | 0x0004 | 0x4000, 0x51); // Alt|Ctrl|Shift|NoRepeat, 'Q'
        if (!quitHotkey) AppLog.Write("Disconnect hotkey " + QuitHotkeyText + " is taken by another app.");
    }

    protected override void OnHandleDestroyed(EventArgs e) {
        if (mainHotkey) { UnregisterHotKey(Handle, MainHotkeyId); mainHotkey = false; }
        if (quitHotkey) { UnregisterHotKey(Handle, QuitHotkeyId); quitHotkey = false; }
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == MainHotkeyId) { SwitchToMain(); return; } // WM_HOTKEY
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == QuitHotkeyId) { QuitFromKey(); return; }
        base.WndProc(ref m);
    }

    private async Task SetMainTarget(Button button) {
        button.Enabled = false;
        try {
            string selected = SelectedTarget();
            if (String.IsNullOrEmpty(selected)) { SetStatus(L.T("connect.main.none")); return; }
            string target = await Task.Run(() => PrivateRoute.ResolvePeer(selected));
            settings.Set("mainTarget", target);
            SaveSettings();
            SetStatus(L.F("connect.main.saved", target, MainHotkeyText));
        } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
        finally { button.Enabled = true; }
    }

    // Ctrl+Alt+1 toggles between this computer and the session:
    // session window in front -> minimise it and show this computer's desktop;
    // session open but behind -> bring it back; no session -> connect to the main computer
    // (or the last target when no main computer is set). Another session open -> disconnect it first.
    private async void SwitchToMain() {
        if (switching) return;
        switching = true;
        try {
            Process process = videoProcess;
            bool live = process != null && !process.HasExited;
            string main = settings.Get("mainTarget", "");
            if (live && sessionBar != null && sessionBar.StreamInFront()) {
                if (!sessionBar.GoLocal()) SetStatus(L.T("connect.golocal.hint"));
                else SetStatus(L.T("connect.golocal"));
                return;
            }
            if (live && (main.Length == 0 || videoPeer == main)) {
                if (sessionBar == null || !sessionBar.ReturnToStream()) { ShowFromTray(); SetStatus(L.T("connect.return.hint")); }
                return;
            }
            string target = main.Length != 0 ? main : settings.Get("target", "");
            if (target.Length == 0) { ShowFromTray(); ShowPage("connect"); SetStatus(L.F("connect.main.none.key", MainHotkeyText)); return; }
            SetStatus(L.F("connect.main.switching", target));
            if (live) await StopStream();
            if (videoProcess != null) return; // still running: StopStream already said why
            server.SelectedIndex = -1;
            server.Text = target;
            OpenDesktop();
        } catch (InvalidOperationException) {
        } finally { switching = false; }
    }

    private async void QuitFromKey() {
        Process process = videoProcess;
        if (process == null || process.HasExited) return;
        await StopStream();
    }

    private async Task<string> RemoteAction(string action) {
        ClipboardLink session = link;
        if (session == null) return L.T("remote.nolink");
        try {
            await Task.Run(() => session.Send(new ClipItem { Action = action }));
            return L.T("remote.done." + action.Split(' ')[0]);
        } catch (Exception ex) {
            AppLog.Write("Remote action " + action + " failed: " + ex.GetBaseException().Message);
            return L.F("remote.failed", ex.GetBaseException().Message);
        }
    }

    private void WakeTarget() {
        string target = SelectedTarget();
        var info = HostInfo.Read(settings.Get("hostinfo." + target, ""));
        string mac, broadcast;
        if (!info.TryGetValue("mac", out mac)) { SetStatus(L.T("devices.wake.unknown")); return; }
        info.TryGetValue("broadcast", out broadcast);
        try { WakeOnLan.Send(mac, broadcast); SetStatus(L.F("remote.wake.sent", mac)); }
        catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
    }

    private async Task PrepareVideo() {
        if (moonlightPath == null) {
            SetStatus(L.T("connect.preparing"));
            moonlightPath = await Task.Run((Func<string>)VideoClient.Prepare);
        }
    }

    private async Task PairVideo(Button button) {
        button.Enabled = false;
        try {
            string selected = SelectedTarget();
            string target = await Task.Run(() => {
                string result = PrivateRoute.ResolvePeer(selected);
                PrivateRoute.RequireDirect(result);
                return result;
            });
            await PrepareVideo();
            if (Process.GetProcessesByName("Moonlight").Length != 0) throw new IOException(L.T("pair.close"));
            string pin = ClipboardEnrollment.CreatePin();
            BeginEnrollment(target, pin);
            settings.Set("target", target);
            SaveSettings();
            lastVideoTarget = target;
            byte[] key = PairingPassword.Load();
            if (key == null) { StartPairProcess(target, pin); SetStatus(L.F("pair.pin", pin)); return; }
            SetStatus(L.T("pair.password.working"));
            await PairWithPassword(target, pin, key);
        } catch (Exception ex) {
            StopEnrollment();
            SetStatus(ex.GetBaseException().Message);
        } finally { button.Enabled = true; }
    }

    // Client: the host checks the password and approves our Moonlight request itself.
    // A stale unfinished request (Moonlight error 409) is dropped first; one retry if none arrives.
    private async Task PairWithPassword(string target, string pin, byte[] key) {
        IPAddress self = ClipboardLink.FindLocal(), host = IPAddress.Parse(target);
        if (self == null) throw new IOException(L.T("net.none"));
        Exception failure = null;
        for (int attempt = 0; attempt < 2; attempt++) {
            try {
                await Task.Run(() => PairingClient.Send(self, host, PairingHost.Port, key, "clear"));
                StartPairProcess(target, pin);
                await Task.Run(() => PairingClient.Send(self, host, PairingHost.Port, key, "pin " + pin));
                SetStatus(L.T("pair.password.ok"));
                return;
            } catch (Exception ex) {
                failure = ex;
                AppLog.Write("Password pairing attempt failed: " + ex.GetBaseException().Message);
                var refused = ex as LinkRefusedException;
                if (refused == null || refused.Code != PairingHost.NoRequest) break;
                ClosePairProcess();
            }
        }
        string reason = PairingClient.Explain(failure);
        if (failure is LinkRefusedException) {
            ClosePairProcess();
            DropPendingOnHost(target);
            StopEnrollment();
            StartClipboard();
            SetStatus(reason);
            return;
        }
        // Wrong password, locked or old host app: fall back to typing the PIN on the host.
        if (pairProcess == null || pairProcess.HasExited) StartPairProcess(target, pin);
        SetStatus(reason + " " + L.F("pair.pin", pin));
    }

    private void StartPairProcess(string target, string pin) {
        pairProcess = Process.Start(new ProcessStartInfo(moonlightPath, "pair --pin " + pin + " " + target) { WorkingDirectory = Path.GetDirectoryName(moonlightPath) });
    }

    // Closes the Moonlight pairing window this app opened.
    private void ClosePairProcess() {
        Process process = pairProcess;
        pairProcess = null;
        if (process == null) return;
        try {
            if (!process.HasExited && (!process.CloseMainWindow() || !process.WaitForExit(3000))) process.Kill();
        } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }

    // Client: asks the host to drop our unfinished pairing request (needs the password).
    private static void DropPendingOnHost(string target) {
        byte[] key = PairingPassword.Load();
        IPAddress self = ClipboardLink.FindLocal(), host;
        if (key == null || self == null || !IPAddress.TryParse(target ?? "", out host) || !ClipboardLink.IsTailnet(host)) return;
        Task.Run(() => {
            try { PairingClient.Send(self, host, PairingHost.Port, key, "clear"); }
            catch (Exception ex) { AppLog.Write("Could not drop the pairing request on the host: " + ex.GetBaseException().Message); }
        });
    }

    // Host: the pairing password listener (TCP 21422 on the Tailscale address).
    private void StartPairingHost() {
        if (pairingHost != null || layoutRole != null || AppPaths.Role != "host") return;
        byte[] key = PairingPassword.Load();
        IPAddress local = ClipboardLink.FindLocal();
        if (key == null || local == null) return;
        var host = new PairingHost(local, PairingHost.Port, key, pairingLimiter, ClipboardLink.IsTailnet,
            address => PrivateRoute.Devices().Any(device => device.Platform == "Windows" && device.Address == address.ToString()),
            address => LocalEngine.Cancel(address),
            (pin, address) => {
                LocalEngine.ApproveWhenPending(pin, address, TimeSpan.FromSeconds(25));
                string marker = LocalEngine.ApprovedMarker(address);
                if (!File.Exists(marker)) File.WriteAllText(marker, address, System.Text.Encoding.ASCII);
            },
            (address, pin) => {
                if (!IsDisposed) BeginInvoke(new Action(async () => SetStatus(await FinishPair(address, pin))));
            });
        Array.Clear(key, 0, key.Length);
        try {
            host.Start();
            pairingHost = host;
            AppLog.Write("Password pairing listening on " + local + ":" + PairingHost.Port);
        } catch (Exception ex) {
            host.Dispose();
            AppLog.Write("Password pairing could not start: " + ex.GetBaseException().Message);
        }
    }

    private void StopPairingHost() {
        PairingHost old = pairingHost;
        pairingHost = null;
        if (old != null) old.Dispose();
    }

    // Host: drops unfinished Moonlight requests older than 2 minutes or replaced by a newer one.
    private async void SweepPending() {
        if (sweeping || layoutRole != null || AppPaths.Role != "host") return;
        sweeping = true;
        try {
            await Task.Run(() => {
                foreach (string id in pendingSweep.Choose(LocalEngine.Pending(), DateTime.UtcNow)) {
                    LocalEngine.CancelId(id);
                    AppLog.Write("Dropped an unfinished pairing request (stale or replaced).");
                }
            });
        } catch (Exception) {
        } finally { sweeping = false; }
    }

    private void AskPasswordOnce() {
        if (passwordAsked || layoutRole != null || AppPaths.Role == "") return;
        passwordAsked = true;
        if (!PairingPassword.IsSet()) AskPassword();
    }

    private bool AskPassword() {
        using (var window = new PairingPasswordWindow()) {
            if (window.ShowDialog(this) != DialogResult.OK) return false;
        }
        StopPairingHost();
        StartPairingHost();
        SetStatus(L.T("password.saved"));
        return true;
    }

    private async Task<string> ApprovePair(string pinValue, string device) {
        string partner = await Task.Run(() => LocalEngine.Approve(pinValue, device));
        return await FinishPair(partner, pinValue);
    }

    // Sends the clipboard code to the newly paired machine (both PIN and password paths).
    private async Task<string> FinishPair(string partner, string pinValue) {
        string secret;
        try { secret = await Task.Run(() => ClipboardEnrollment.Deliver(pinValue, partner)); }
        catch (Exception) { return L.T("pair.video.only"); }
        ClipboardEnrollment.Remember(partner, secret);
        UseClipboardPeer(partner);
        return link != null ? L.T("pair.done") : L.T("pair.video.only");
    }

    private static bool IsApprovedPeer(string value) {
        IPAddress address;
        return IPAddress.TryParse(value, out address) && ClipboardLink.IsTailnet(address) && File.Exists(LocalEngine.ApprovedMarker(address.ToString()));
    }

    private void ShowDeviceAccess(bool mobileOnly) {
        using (var window = new DeviceAccessWindow(ApprovePair, mobileOnly)) {
            window.DeviceRevoked += delegate(string address) {
                if (clipboardPeer == address || clipboardTarget == address) { StopSharing(); clipboardTarget = address; }
                ClipboardEnrollment.Forget(address);
                if (clipboardTarget == address) clipboardTarget = null;
            };
            window.ShowDialog(this);
        }
    }

    private void BeginEnrollment(string target, string pin) {
        StopEnrollment();
        StopSharing();
        IPAddress self = ClipboardLink.FindLocal();
        IPAddress host = IPAddress.Parse(target);
        if (self == null) throw new IOException(L.T("net.none"));
        ClipboardLink listener = null;
        listener = new ClipboardLink(self, host, ClipboardLink.Port, ClipboardEnrollment.Key(pin, host, self), Path.Combine(AppPaths.Root, "Enrollment"), delegate(ClipItem item) {
            if (item.Files != null || item.Text == null) throw new IOException(L.T("pair.invalid"));
            try { ClipboardLink.ParseCode(item.Text); } catch (ArgumentException) { throw new IOException(L.T("pair.invalid")); }
            try {
                Invoke((Action)delegate {
                    if (enrollmentListener != listener) throw new InvalidOperationException();
                    ClipboardEnrollment.Remember(target, item.Text);
                    StopEnrollment();
                    UseClipboardPeer(target);
                    SetStatus(L.T("pair.clip.done"));
                });
            } catch (Exception inner) { throw new IOException(L.T("pair.save.failed"), inner); }
        }, () => PrivateRoute.DirectNow(target), false);
        listener.Start();
        enrollmentListener = listener;
        enrollmentTimeout.Start();
    }

    private void StopEnrollment() {
        enrollmentTimeout.Stop();
        ClipboardLink old = enrollmentListener;
        enrollmentListener = null;
        if (old != null) old.Dispose();
    }

    private Process LaunchVideo(string arguments, int frames, string size, bool game, string quality, string route, string codecName, string display) {
        string folder = Path.Combine(AppPaths.Root, "Sessions");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + frames + "fps.log");
        File.WriteAllLines(path, new[] {
            "Requested FPS: " + frames, "Stream resolution: " + size, "Control mode: " + (game ? "Chơi game" : "Làm việc"),
            "Requested bitrate: " + quality, "Route kind: Direct " + route, "Video codec preference: " + codecName, "Display mode: " + display
        });
        var proc = new Process {
            StartInfo = new ProcessStartInfo(moonlightPath, arguments) {
                WorkingDirectory = Path.GetDirectoryName(moonlightPath), UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            }
        };
        object gate = new object();
        Action<string> append = line => {
            try { lock (gate) File.AppendAllText(path, line + Environment.NewLine); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        };
        sessionNote = append;
        DataReceivedEventHandler handler = (s, e) => { if (e.Data != null) append(e.Data); };
        proc.OutputDataReceived += handler;
        proc.ErrorDataReceived += handler;
        proc.Exited += delegate {
            try { proc.WaitForExit(); append("Session exit code: " + proc.ExitCode); } catch (InvalidOperationException) { }
        };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        proc.EnableRaisingEvents = true;
        return proc;
    }

    private async void GuardRoute(object sender, EventArgs args) {
        Process process = videoProcess;
        if (process == null || process.HasExited) {
            FinishSession(process);
            return;
        }
        if (watching) return;
        watching = true;
        try {
            string destination = videoPeer;
            bool direct;
            try { direct = await Task.Run(() => PrivateRoute.DirectNow(destination)); } catch (Exception) { direct = false; }
            if (direct) routeMisses = 0;
            else if (++routeMisses >= 2 && videoProcess == process && !process.HasExited) {
                if (sessionNote != null) sessionNote("Route interruption: direct path lost");
                await Task.Run(() => StreamStop.Stop(process, 3000));
                SetStatus(L.T("connect.route.lost"));
                Balloon(L.T("toast.lost"), L.T("connect.route.lost"));
                AppLog.Write("Session stopped: direct route lost.");
            }
        } catch (InvalidOperationException) {
        } finally { watching = false; }
    }

    private async Task<bool> EnableIncoming(bool useCurrentDisplay, Button button) {
        button.Enabled = false;
        try {
            SetStatus(L.T("devices.installing"));
            int code = await Task.Run(() => Installer.Run("host", null, useCurrentDisplay));
            if (code == 12) { SetStatus(L.T("devices.tailscale.login")); return false; }
            if (code != 0) {
                string path = Path.Combine(AppPaths.Install, "install-status.txt");
                SetStatus(File.Exists(path) ? File.ReadLines(path).LastOrDefault() : L.T("setup.incomplete"));
                return false;
            }
            SetStatus(L.T("devices.enabled"));
            return true;
        } catch (Exception ex) {
            SetStatus(ex.GetBaseException().Message);
            return false;
        } finally { button.Enabled = true; }
    }

    private async Task SetHostMode(Button button, string text) {
        Match value = Regex.Match(text.Trim().Replace("×", "x"), "^(\\d{3,4})x(\\d{3,4})@(\\d{2,3})$");
        if (!value.Success) { SetStatus(L.T("err.display.format")); return; }
        button.Enabled = false;
        try {
            await Task.Run(() => HostActions.ApplyDisplay(value.Value));
            SetStatus(L.F("settings.virtual.applied", value.Value));
        } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
        finally { button.Enabled = true; }
    }

    // ---------------- clipboard, files, typing ----------------

    private void UseClipboardPeer(string target) {
        clipboardTarget = target;
        if (link != null && clipboardPeer != target) StopSharing();
        StartClipboard();
    }

    private void StartClipboard() {
        if (link != null || enrollmentListener != null || layoutRole != null) return;
        try {
            string[] profile = ClipboardEnrollment.ReadProfile(clipboardTarget);
            if (profile == null) { SetClipText(L.T("clip.waiting")); return; }
            if (AppPaths.Role == "host" && clipboardTarget == null && profile[0] != lastVideoTarget && !IsApprovedPeer(profile[0])) { SetClipText(L.T("clip.waiting")); return; }
            IPAddress local = ClipboardLink.FindLocal();
            if (local == null) { SetClipText(L.T("clip.wait.network")); return; }
            IPAddress other;
            if (!IPAddress.TryParse(profile[0], out other) || !ClipboardLink.IsTailnet(other) || local.Equals(other)) throw new IOException(L.T("clip.bad.peer"));
            string peerAddress = other.ToString();
            bool controlled = AppPaths.Role == "host" && IsApprovedPeer(peerAddress);
            ClipboardLink next = null;
            next = new ClipboardLink(local, other, ClipboardLink.Port, ClipboardLink.ParseCode(profile[1]), Path.Combine(AppPaths.Root, "Received"), delegate(ClipItem item) {
                if (item.Action != null) { HandleAction(item.Action, peerAddress, controlled); return; }
                if (IsDisposed) throw new IOException(L.T("err.closing"));
                try { Invoke((Action)delegate { ApplyClipboard(next, item); }); }
                catch (InvalidOperationException) { throw new IOException(L.T("err.clipboard.write")); }
                catch (TargetInvocationException) { throw new IOException(L.T("err.clipboard.write")); }
            });
            if (controlled) next.InputReceived = HostInjector.Apply;
            int lastPercent = -1;
            next.ReceiveProgress = (done, total) => {
                int percent = total == 0 ? 100 : (int)(done * 100 / total);
                if (percent == lastPercent || IsDisposed) return;
                lastPercent = percent;
                BeginInvoke((Action)delegate {
                    ShowTransferProgress(percent >= 100 ? -1 : percent);
                    if (transferStatus != null) transferStatus.Text = L.F("transfer.receiving", percent, ClipboardSync.Size(done), ClipboardSync.Size(total));
                });
            };
            next.Start();
            link = next;
            clipboardPeer = peerAddress;
            if (clipboardTarget != null) ClipboardEnrollment.Remember(clipboardPeer, profile[1]);
            lastClipError = null;
            AppLog.Write("Clipboard link up with " + clipboardPeer + (controlled ? " (accepts typing and actions)" : ""));
            SetClipText(L.F("clip.on", clipboardPeer));
            UpdateSessionUi();
            if (AppPaths.Role == "host") Task.Run(() => {
                try { next.Send(new ClipItem { Action = "hostinfo " + HostInfo.Describe() }); } catch (Exception) { }
            });
        } catch (CryptographicException) {
            StopSharing();
            SetClipText(L.T("clip.bad.profile"));
        } catch (Exception ex) {
            StopSharing();
            string reason = ex.GetBaseException().Message;
            if (reason != lastClipError) AppLog.Write("Clipboard start failed: " + reason);
            lastClipError = reason;
            SetClipText(ex.GetBaseException().Message);
        }
    }

    private void SetClipText(string text) { if (clipboardStatus != null) clipboardStatus.Text = text; }

    // Worker thread. Paired machines may share host info; everything else needs "allowed to control".
    private void HandleAction(string action, string peer, bool controlled) {
        if (!HostActions.Valid(action)) throw new IOException(L.T("err.action"));
        if (action.StartsWith("hostinfo ", StringComparison.Ordinal)) {
            BeginInvoke((Action)delegate { settings.Set("hostinfo." + peer, action.Substring(9)); SaveSettings(); });
            return;
        }
        if (!controlled) throw new IOException(L.T("err.not.allowed"));
        if (action == "taskmgr") {
            if (DateTime.UtcNow - lastTaskManagerRequest < TimeSpan.FromSeconds(2)) return;
            lastTaskManagerRequest = DateTime.UtcNow;
        }
        if (action.StartsWith("display ", StringComparison.Ordinal) && AppPaths.UseCurrentDisplay) return;
        AppLog.Write("Remote action from " + peer + ": " + action);
        HostActions.Run(action);
    }

    private void StopSharing() {
        ClipboardLink old = link;
        link = null;
        clipboardPeer = null;
        if (old != null) { old.Dispose(); AppLog.Write("Clipboard link stopped."); }
        SetClipText(L.T("clip.waiting"));
        UpdateSessionUi();
    }

    private void ApplyClipboard(ClipboardLink session, ClipItem item) {
        if (session != link) throw new InvalidOperationException();
        if (clipboardSync == null) throw new IOException(L.T("err.clipboard.write"));
        clipboardSync.Apply(item);
        SetStatus(clipboardStatus.Text);
    }

    private void ShowTransferProgress(int percent) {
        if (transferProgress != null) {
            transferProgress.Visible = percent >= 0;
            if (percent >= 0) transferProgress.Value = Math.Min(100, percent);
        }
        if (tray != null) tray.Text = percent < 0 ? Brand.Name : Brand.Name + " · " + percent + "%";
        if (trayLarge != null && clipboardSync != null) trayLarge.Visible = clipboardSync.HasPendingLarge;
    }

    private void PickAndSend(bool folder) {
        if (link == null) { SetStatus(L.T("remote.nolink")); return; }
        if (folder) {
            using (var dialog = new FolderBrowserDialog { Description = L.T("transfer.folder") })
                if (dialog.ShowDialog(this) == DialogResult.OK) SendFiles(new[] { dialog.SelectedPath });
        } else {
            using (var dialog = new OpenFileDialog { Multiselect = true, Title = L.T("transfer.files") })
                if (dialog.ShowDialog(this) == DialogResult.OK) SendFiles(dialog.FileNames);
        }
    }

    private void SendFiles(string[] files) {
        if (files == null || files.Length == 0) return;
        if (link == null || clipboardSync == null) { SetStatus(L.T("remote.nolink")); return; }
        ShowPage("transfer");
        clipboardSync.SendFiles(files);
    }

    private void StartTypingBridge(bool game) {
        StopTypingBridge();
        if (game || !settings.Flag("typingBridge", true)) return;
        int pid;
        try { pid = videoProcess.Id; } catch (InvalidOperationException) { return; }
        try {
            typingBridge = new KeyboardBridge(() => clipboardPeer == videoPeer ? link : null, () => pid, () => settings.Flag("typingBridge", true));
            typingBridge.Notice += text => { try { BeginInvoke((Action)delegate { SetStatus(text); }); } catch (InvalidOperationException) { } };
        } catch (Exception ex) {
            AppLog.Write("Typing bridge start failed: " + ex.Message);
            SetStatus(ex.GetBaseException().Message);
        }
    }

    private void StopTypingBridge() {
        KeyboardBridge bridge = typingBridge;
        typingBridge = null;
        if (bridge != null) bridge.Dispose();
    }

    // ---------------- help, about ----------------

    private string Diagnostics() {
        string selected = SelectedTarget();
        string network = ClipboardLink.FindLocal() == null ? L.T("diag.offline") : L.T("diag.online");
        string route = L.T("diag.noroute");
        if (!String.IsNullOrWhiteSpace(selected)) {
            try { PrivateRoute.RequireDirect(PrivateRoute.ResolvePeer(selected)); route = L.T("diag.direct"); }
            catch (Exception) { route = L.T("diag.nodirect"); }
        }
        return Brand.Name + " " + Brand.Version + Environment.NewLine + "Windows " + Environment.OSVersion.Version + Environment.NewLine +
            L.T("diag.network") + " · " + network + Environment.NewLine + L.T("diag.route") + " · " + route + Environment.NewLine +
            L.T("diag.role") + " · " + (AppPaths.Role == "" ? "-" : AppPaths.Role) + Environment.NewLine +
            L.T("diag.clip") + " · " + (clipboardPeer ?? "-") + Environment.NewLine;
    }

    private async Task CopyDiagnostics(Button button) {
        button.Enabled = false;
        try {
            string text = await Task.Run((Func<string>)Diagnostics);
            Clipboard.SetText(text);
            SetStatus(L.T("help.diagnostics.done"));
        } catch (Exception) { SetStatus(L.T("err.retry")); }
        finally { button.Enabled = true; }
    }

    private async Task ExportLogs(Button button) {
        button.Enabled = false;
        try {
            string text = await Task.Run((Func<string>)Diagnostics);
            string zip = await Task.Run(() => LogExport.Export(AppPaths.Root, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), text));
            SetStatus(L.F("help.export.done", zip));
            using (Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + zip + "\""))) { }
        } catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
        finally { button.Enabled = true; }
    }

    private async Task CheckUpdate(Button button, Label result) {
        button.Enabled = false;
        result.Text = L.T("about.checking");
        try {
            ReleaseInfo release = await Task.Run((Func<ReleaseInfo>)UpdateCheck.Latest);
            if (release == null) result.Text = L.T("about.none");
            else if (UpdateCheck.IsNewer(release, Brand.Version)) {
                result.Text = L.F("about.newer", release.Tag);
                if (MessageBox.Show(this, L.F("about.newer.open", release.Tag), Brand.Name, MessageBoxButtons.OKCancel) == DialogResult.OK) OpenUrl(release.Url);
            } else result.Text = L.F("about.latest", Brand.Version);
        } catch (Exception ex) { result.Text = L.F("about.failed", ex.GetBaseException().Message); }
        finally { button.Enabled = true; }
    }
}
