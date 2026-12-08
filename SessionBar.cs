using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class SessionBar : Form {
    private readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 125 };
    private readonly Process stream;
    private readonly FlowLayoutPanel actions;
    private readonly FlowLayoutPanel row;
    private readonly bool showControls;
    private readonly Button toggle;
    private readonly ToolTip hint = new ToolTip();
    private IntPtr streamWindow;
    private readonly SessionKeys keys;
    private bool expanded;
    private DateTime pointerLeftAt;

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

    internal SessionBar(Process stream, Action goLocal, Action endSession, bool showControls = true, Func<Task<string>> openTasks = null, Action sendFiles = null,
        Action toggleKey = null, Action quitKey = null) {
        this.stream = stream;
        if (toggleKey != null && quitKey != null) keys = new SessionKeys(this, toggleKey, quitKey);
        this.showControls = showControls;
        Text = L.T("bar.title");
        Font = new Font("Segoe UI Semibold", 9);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(21, 31, 48);
        row = new FlowLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, WrapContents = false,
            BackColor = BackColor, Margin = Padding.Empty
        };
        toggle = MakeButton("");
        toggle.AutoSize = false;
        toggle.Width = Theme.Px(38);
        toggle.Paint += delegate(object sender, PaintEventArgs args) {
            float x = toggle.ClientSize.Width / 2f;
            float y = toggle.ClientSize.Height / 2f;
            float rise = expanded ? -2f : 2f;
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(toggle.ForeColor, 1.5f)) {
                args.Graphics.DrawLines(pen, new[] { new PointF(x - 4, y - rise), new PointF(x, y + rise), new PointF(x + 4, y - rise) });
            }
        };
        toggle.AccessibleName = L.T("bar.open");
        hint.SetToolTip(toggle, L.T("bar.title"));
        var local = MakeButton(L.T("bar.local"));
        var end = MakeButton(L.T("connect.end"));
        end.ForeColor = Color.FromArgb(254, 202, 202);
        actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        actions.Controls.Add(local);
        if (openTasks != null) {
            var tasks = MakeButton(L.T("bar.tasks"));
            tasks.AccessibleName = L.T("remote.taskmgr");
            hint.SetToolTip(tasks, tasks.AccessibleName);
            tasks.Click += async delegate {
                tasks.Enabled = false;
                string result = await openTasks();
                if (IsDisposed) return;
                tasks.Enabled = true;
                hint.Show(result, tasks, 0, tasks.Height, 3200);
            };
            actions.Controls.Add(tasks);
        }
        if (sendFiles != null) {
            var send = MakeButton(L.T("bar.send"));
            send.Click += delegate { sendFiles(); };
            actions.Controls.Add(send);
        }
        actions.Controls.Add(end);
        toggle.Click += delegate { SetExpanded(!expanded); };
        local.Click += delegate { goLocal(); };
        end.Click += delegate { endSession(); };
        row.Controls.Add(toggle);
        row.Controls.Add(actions);
        Controls.Add(row);
        SetExpanded(false);
        watch.Tick += delegate { TrackStream(); };
        if (stream != null) watch.Start();
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams {
        get {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return parameters;
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) { watch.Dispose(); hint.Dispose(); if (keys != null) keys.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnSizeChanged(EventArgs e) {
        base.OnSizeChanged(e);
        if (Width <= 0 || Height <= 0) return;
        int diameter = Math.Min(Height, Math.Min(Width, 12));
        using (var outline = new GraphicsPath()) {
            outline.AddLine(0, 0, Width, 0);
            outline.AddArc(Width - diameter, Height - diameter, diameter, diameter, 0, 90);
            outline.AddArc(0, Height - diameter, diameter, diameter, 90, 90);
            outline.CloseFigure();
            Region = new Region(outline);
        }
    }

    private static Button MakeButton(string label) {
        var button = new Button {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Text = label,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(21, 31, 48), ForeColor = Color.FromArgb(226, 232, 240),
            Margin = Padding.Empty, Padding = new Padding(5, 0, 5, 0), TabStop = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(42, 58, 79);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(55, 74, 98);
        return button;
    }

    private void TrackStream() {
        if (stream.HasExited) { Hide(); watch.Stop(); if (keys != null) keys.Remove(); return; }
        IntPtr foreground = GetForegroundWindow();
        uint pid;
        GetWindowThreadProcessId(foreground, out pid);
        if (pid != stream.Id || IsIconic(foreground)) {
            if (keys != null) keys.Remove();
            if (Visible) { Hide(); SetExpanded(false); }
            return;
        }
        streamWindow = foreground;
        // Stay ahead of Moonlight's keyboard hook: install on focus, refresh every few seconds.
        if (keys != null && (!keys.Installed || keys.Age > TimeSpan.FromSeconds(3))) keys.Install(!keys.Installed);
        if (!showControls) return;
        if (!Visible) Show();
        SnapToStream();
        if (!expanded || Bounds.Contains(Cursor.Position)) { pointerLeftAt = DateTime.MinValue; return; }
        if (pointerLeftAt == DateTime.MinValue) pointerLeftAt = DateTime.UtcNow;
        else if (DateTime.UtcNow - pointerLeftAt >= TimeSpan.FromMilliseconds(450)) SetExpanded(false);
    }

    internal void SetExpanded(bool value) {
        expanded = value;
        actions.Visible = value;
        toggle.Height = Theme.Px(value ? 28 : 19);
        toggle.Invalidate();
        row.Padding = value ? new Padding(3) : Padding.Empty;
        toggle.AccessibleName = value ? L.T("bar.close") : L.T("bar.open");
        pointerLeftAt = DateTime.MinValue;
        PerformLayout();
        SnapToStream();
    }

    private void SnapToStream() {
        if (streamWindow == IntPtr.Zero) return;
        Rectangle region = Screen.FromHandle(streamWindow).Bounds;
        Point target = new Point(region.Left + Math.Max(0, (region.Width - Width) / 2), region.Top);
        if (target != Location) Location = target;
    }

    internal bool GoLocal() {
        if (!OwnsStreamWindow() && !FindStreamWindow()) return false;
        Hide();
        return ShowWindowAsync(streamWindow, 6); // SW_MINIMIZE
    }

    internal bool ReturnToStream() {
        if (!OwnsStreamWindow() && !FindStreamWindow()) return false;
        if (IsIconic(streamWindow)) ShowWindowAsync(streamWindow, 9); // SW_RESTORE
        SetForegroundWindow(streamWindow);
        return true;
    }

    // True while a window of the stream process is the foreground window.
    internal bool StreamInFront() {
        try {
            if (stream == null || stream.HasExited) return false;
            IntPtr foreground = GetForegroundWindow();
            uint pid;
            GetWindowThreadProcessId(foreground, out pid);
            if (pid != stream.Id || IsIconic(foreground)) return false;
            streamWindow = foreground;
            return true;
        } catch (InvalidOperationException) { return false; }
    }

    // The bar learns the stream window only while it is in front; after Ctrl+Alt+Shift+D it may never have.
    private bool FindStreamWindow() {
        try {
            if (stream == null || stream.HasExited) return false;
            var windows = StreamStop.Windows(stream.Id);
            if (windows.Count == 0) return false;
            streamWindow = windows[0];
            return true;
        } catch (InvalidOperationException) { return false; }
    }

    private bool OwnsStreamWindow() {
        uint process;
        return stream != null && !stream.HasExited && IsWindow(streamWindow) &&
            GetWindowThreadProcessId(streamWindow, out process) != 0 && process == stream.Id;
    }
}

// Ends a stream process for real. Process.CloseMainWindow only reaches the one window .NET cached as
// "main" (often stale or zero once Moonlight recreates or minimizes its SDL window), and nothing killed a
// stream that ignored the close, so "Ngắt phiên" could leave the session running. This asks every
// top-level window of the process to close, waits, then kills the process if it is still alive.
internal static class StreamStop {
    private delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    // Top-level windows of a process; visible ones first.
    internal static List<IntPtr> Windows(int processId) {
        var visible = new List<IntPtr>();
        var hidden = new List<IntPtr>();
        EnumWindows((window, data) => {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner == processId) (IsWindowVisible(window) ? visible : hidden).Add(window);
            return true;
        }, IntPtr.Zero);
        visible.AddRange(hidden);
        return visible;
    }

    // Returns "closed" (exited after WM_CLOSE), "killed" or "gone" (already exited).
    internal static string Stop(Process process, int graceMs) {
        try {
            if (process.HasExited) return "gone";
            foreach (IntPtr window in Windows(process.Id)) PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
            if (process.WaitForExit(graceMs)) return "closed";
            process.Kill();
            process.WaitForExit(5000);
            return "killed";
        } catch (InvalidOperationException) { return "gone"; }
        catch (System.ComponentModel.Win32Exception) {
            // Kill raced with a normal exit, or access was denied; report what actually happened.
            try { return process.HasExited ? "closed" : "failed"; } catch (InvalidOperationException) { return "gone"; }
        }
    }
}

// Tracks modifiers from raw low-level key events and recognises the app's own session keys:
// Ctrl+Alt+1 (hide/show the session) and Ctrl+Alt+Shift+Q (disconnect). Kept separate so it can be tested.
internal sealed class ComboTracker {
    internal const int None = 0, Toggle = 1, Quit = 2, Swallow = 3;
    private bool ctrlL, ctrlR, altL, altR, shiftL, shiftR;
    private readonly HashSet<int> held = new HashSet<int>();

    internal void Reset() { ctrlL = ctrlR = altL = altR = shiftL = shiftR = false; held.Clear(); }

    internal int Feed(int vk, bool up) {
        switch (vk) {
            case 0x11: case 0xA2: ctrlL = !up; return None;
            case 0xA3: ctrlR = !up; return None;
            case 0x12: case 0xA4: altL = !up; return None;
            case 0xA5: altR = !up; return None;
            case 0x10: case 0xA0: shiftL = !up; return None;
            case 0xA1: shiftR = !up; return None;
        }
        if (up) return held.Remove(vk) ? Swallow : None;
        if (held.Contains(vk)) return Swallow; // key repeat of a combination already handled
        bool ctrl = ctrlL || ctrlR, alt = altL || altR, shift = shiftL || shiftR;
        if (ctrl && alt && !shift && vk == 0x31) { held.Add(vk); return Toggle; } // '1'
        if (ctrl && alt && shift && vk == 0x51) { held.Add(vk); return Quit; }   // 'Q'
        return None;
    }
}

// While the stream window is in front, Moonlight (SDL keyboard grab) swallows Alt in its own low-level hook,
// so Windows never sees Ctrl+Alt held: RegisterHotKey does not fire on this computer and the keys are sent to
// the remote computer instead. Low-level hooks run newest first, so this hook is (re)installed after Moonlight's
// whenever the stream window comes to the front and catches the app's keys before Moonlight does.
internal sealed class SessionKeys : IDisposable {
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr information);
    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLowLevel { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr information);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string module);

    private readonly HookProc callback;
    private readonly ComboTracker tracker = new ComboTracker();
    private readonly Control owner;
    private readonly Action toggle, quit;
    private IntPtr hook;
    private DateTime installedAt;

    internal SessionKeys(Control owner, Action toggle, Action quit) {
        this.owner = owner; this.toggle = toggle; this.quit = quit;
        callback = Hook;
    }

    internal bool Installed { get { return hook != IntPtr.Zero; } }
    internal TimeSpan Age { get { return DateTime.UtcNow - installedAt; } }

    // fresh: the stream window just came to the front, so stale modifier state is dropped.
    internal void Install(bool fresh) {
        Remove();
        if (fresh) tracker.Reset();
        hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0); // WH_KEYBOARD_LL
        installedAt = DateTime.UtcNow;
    }

    internal void Remove() {
        if (hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    public void Dispose() { Remove(); }

    private IntPtr Hook(int code, IntPtr message, IntPtr information) {
        if (code >= 0) {
            var raw = (KbdLowLevel)Marshal.PtrToStructure(information, typeof(KbdLowLevel));
            int msg = message.ToInt32();
            if ((raw.Flags & 0x10) == 0) { // ignore injected input
                int result = tracker.Feed((int)raw.Vk, msg == 0x0101 || msg == 0x0105);
                if (result == ComboTracker.Toggle) { Post(toggle); return (IntPtr)1; }
                if (result == ComboTracker.Quit) { Post(quit); return (IntPtr)1; }
                if (result == ComboTracker.Swallow) return (IntPtr)1;
            }
        }
        return CallNextHookEx(hook, code, message, information);
    }

    private void Post(Action action) {
        try { if (!owner.IsDisposed) owner.BeginInvoke(action); } catch (InvalidOperationException) { }
    }
}
