using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Watches the Windows clipboard (any copy: keys, menus, Explorer) and sends new content to the
// paired machine; applies content that arrives. Runs on the UI thread.
internal sealed class ClipboardSync : NativeWindow, IDisposable {
    internal const long AutoFileLimit = 2L * 1024 * 1024 * 1024;
    private const int ClipboardUpdate = 0x031D;
    private static readonly string[] PrivateFormats = { "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore" };
    private readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer { Interval = 150 };
    private readonly Func<ClipboardLink> link;
    private readonly Control owner;
    private uint appliedSequence;
    private ClipItem queued;
    private ClipItem pendingLarge;
    private bool sending;
    private bool disposed;
    private int busyRetries;
    internal event Action<string> Status;            // short status line
    internal event Action<string, string> Notify;    // title, text (tray balloon)
    internal event Action<int> Progress;             // 0-100, -1 when done

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    internal ClipboardSync(Control owner, Func<ClipboardLink> link) {
        this.owner = owner;
        this.link = link;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // message-only window
        if (!AddClipboardFormatListener(Handle)) throw new Win32Exception(Marshal.GetLastWin32Error(), L.T("err.clipboard.watch"));
        settle.Tick += delegate { settle.Stop(); Capture(); };
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg == ClipboardUpdate && !disposed) {
            settle.Stop();
            settle.Start(); // apps publish several formats in a row; read once it settles
        }
        base.WndProc(ref m);
    }

    private void Capture() {
        if (link() == null) return;
        uint sequence = GetClipboardSequenceNumber();
        if (sequence == appliedSequence || OwnerIsComposer()) return;
        ClipItem item;
        try { item = Read(); }
        catch (ExternalException) {
            if (++busyRetries <= 10) settle.Start(); // clipboard busy, try again shortly
            else AppLog.Write("Clipboard stayed busy; change not sent.");
            return;
        }
        busyRetries = 0;
        if (item == null || GetClipboardSequenceNumber() != sequence) return;
        if (item.Files != null) {
            long total; int skipped;
            try { ClipboardLink.Expand(item.Files, out total, out skipped); }
            catch (Exception error) { Raise(error.Message); return; }
            if (total > AutoFileLimit) {
                pendingLarge = item;
                RaiseNotify(L.F("clip.large.title", Size(total)), L.T("clip.large.body"));
                return;
            }
        }
        Enqueue(item);
    }

    internal bool HasPendingLarge { get { return pendingLarge != null; } }

    // Explicit send (drag and drop, file picker): no size prompt.
    internal void SendFiles(string[] files) { Enqueue(new ClipItem { Files = files }); }

    internal void SendPendingLarge() {
        var item = pendingLarge;
        pendingLarge = null;
        if (item != null) Enqueue(item);
    }

    internal static ClipItem Read() {
        IDataObject data = Clipboard.GetDataObject();
        if (data == null) return null;
        string[] formats = data.GetFormats(false);
        if (formats.Any(f => PrivateFormats.Contains(f))) return null;
        if (formats.Contains("CanIncludeInClipboardHistory")) {
            var flag = data.GetData("CanIncludeInClipboardHistory") as MemoryStream;
            if (flag != null && flag.Length >= 4 && BitConverter.ToInt32(flag.ToArray(), 0) == 0) return null;
        }
        if (Clipboard.ContainsFileDropList()) {
            var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
            return files.Length == 0 ? null : new ClipItem { Files = files };
        }
        if (Clipboard.ContainsText(TextDataFormat.UnicodeText)) return new ClipItem { Text = Clipboard.GetText(TextDataFormat.UnicodeText) };
        if (Clipboard.ContainsImage()) {
            using (Image image = Clipboard.GetImage()) {
                if (image == null) return null;
                using (var png = new MemoryStream()) {
                    image.Save(png, ImageFormat.Png);
                    if (png.Length > ClipboardLink.MaxImage) return null;
                    return new ClipItem { Image = png.ToArray() };
                }
            }
        }
        return null;
    }

    private void Enqueue(ClipItem item) {
        queued = item;
        if (!sending) Pump();
    }

    private async void Pump() {
        sending = true;
        try {
            while (queued != null && !disposed) {
                var session = link();
                if (session == null) { queued = null; break; }
                var payload = queued;
                queued = null;
                string what = Describe(payload);
                try {
                    long started = Stopwatch.GetTimestamp();
                    int last = -1;
                    Action<long, long> progress = (done, total) => {
                        int percent = total == 0 ? 100 : (int)(done * 100 / total);
                        if (percent == last) return;
                        last = percent;
                        Post(() => { RaiseProgress(percent); Raise(L.F("clip.sending", what, percent)); });
                    };
                    await Task.Run(() => session.Send(payload, payload.Files != null ? progress : null));
                    double seconds = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
                    AppLog.Write("Clipboard sent: " + what + " in " + seconds.ToString("0.00") + " s");
                    Raise(L.F("clip.sent", what));
                    if (payload.Files != null) { RaiseProgress(-1); RaiseNotify(L.T("clip.sent.title"), L.F("clip.sent.body", what)); }
                } catch (Exception error) {
                    AppLog.Write("Clipboard send failed (" + what + "): " + error.GetBaseException().Message);
                    Raise(L.F("clip.send.failed", what, error.GetBaseException().Message));
                    if (payload.Files != null) { RaiseProgress(-1); RaiseNotify(L.T("clip.send.failed.title"), error.GetBaseException().Message); }
                }
            }
        } finally { sending = false; }
    }

    // Called on the UI thread when the paired machine sends clipboard content.
    internal void Apply(ClipItem item) {
        for (int attempt = 0; ; attempt++) {
            try {
                if (item.Files != null) {
                    var list = new StringCollection();
                    list.AddRange(item.Files);
                    Clipboard.SetFileDropList(list);
                } else if (item.Image != null) {
                    using (var stream = new MemoryStream(item.Image))
                    using (var image = Image.FromStream(stream))
                    using (var bitmap = new Bitmap(image)) {
                        var data = new DataObject();
                        data.SetImage(bitmap);
                        data.SetData("PNG", false, new MemoryStream(item.Image));
                        Clipboard.SetDataObject(data, true);
                    }
                } else if (String.IsNullOrEmpty(item.Text)) {
                    Clipboard.Clear();
                } else {
                    Clipboard.SetText(item.Text, TextDataFormat.UnicodeText);
                }
                appliedSequence = GetClipboardSequenceNumber();
                break;
            } catch (ExternalException) {
                if (attempt >= 9) throw new IOException(L.T("err.clipboard.busy"));
                Thread.Sleep(50);
            }
        }
        string what = Describe(item);
        AppLog.Write("Clipboard received: " + what);
        Raise(L.F(item.Files == null ? "clip.received" : "clip.received.files", what));
        if (item.Files != null) RaiseNotify(L.T("clip.received.title"), L.F("clip.received.files", what));
    }

    internal static string Describe(ClipItem item) {
        if (item.Image != null) return L.T("clip.what.image");
        if (item.Files == null) return L.T("clip.what.text");
        return item.Files.Length == 1 ? "\"" + Path.GetFileName(item.Files[0].TrimEnd('\\')) + "\"" : L.F("clip.what.items", item.Files.Length);
    }

    internal static string Size(long bytes) {
        if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0") + " GB";
        if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.0") + " MB";
        return (bytes / 1024.0).ToString("0") + " KB";
    }

    private static bool OwnerIsComposer() {
        IntPtr window = GetClipboardOwner();
        if (window == IntPtr.Zero) return false;
        uint process;
        GetWindowThreadProcessId(window, out process);
        if (process == 0) return false;
        try { using (var p = Process.GetProcessById((int)process)) return VietComposer.IsComposer(p.ProcessName); }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (Win32Exception) { return false; }
    }

    private void Post(Action action) {
        try { if (!owner.IsDisposed) owner.BeginInvoke(action); } catch (InvalidOperationException) { }
    }
    private void Raise(string text) { var h = Status; if (h != null) h(text); }
    private void RaiseNotify(string title, string text) { var h = Notify; if (h != null) h(title, text); }
    private void RaiseProgress(int percent) { var h = Progress; if (h != null) h(percent); }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        settle.Dispose();
        if (Handle != IntPtr.Zero) {
            RemoveClipboardFormatListener(Handle);
            DestroyHandle();
        }
    }
}
