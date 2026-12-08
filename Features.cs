using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

// Copies pairing, engine credentials and settings from the 0.4.x "May AI Remote" folder.
// The old folder is left untouched so the old version can be restored.
internal static class Migration {
    private static readonly string[] Folders = { "Peers", "Sessions", "Video" };
    private static readonly string[] Files = { "clipboard-profile.dpapi", "video-profile.txt" };
    private static readonly string[] AppFiles = { "role.txt", "display-source.txt", "engine-password.dpapi", "engine-certificate.pem" };

    internal static int Run(string legacy, string root) {
        string marker = Path.Combine(root, "migrated-from-" + Brand.LegacyId + ".txt");
        if (!Directory.Exists(legacy) || File.Exists(marker)) return 0;
        int copied = 0;
        Directory.CreateDirectory(root);
        foreach (string folder in Folders) copied += CopyTree(Path.Combine(legacy, folder), Path.Combine(root, folder));
        foreach (string file in Files) copied += CopyFile(Path.Combine(legacy, file), Path.Combine(root, file));
        string oldApp = Path.Combine(legacy, "App"), newApp = Path.Combine(root, "App");
        foreach (string file in AppFiles) copied += CopyFile(Path.Combine(oldApp, file), Path.Combine(newApp, file));
        if (Directory.Exists(oldApp))
            foreach (string allowed in Directory.GetFiles(oldApp, "peer-*.allowed")) copied += CopyFile(allowed, Path.Combine(newApp, Path.GetFileName(allowed)));
        File.WriteAllText(marker, "Copied " + copied + " files from " + legacy + " on " + DateTime.Now.ToString("s") + Environment.NewLine);
        AppLog.Write("Migrated " + copied + " files from " + legacy);
        return copied;
    }

    private static int CopyFile(string source, string destination) {
        if (!File.Exists(source) || File.Exists(destination)) return 0;
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) return 0;
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        File.Copy(source, destination);
        return 1;
    }

    private static int CopyTree(string source, string destination) {
        if (!Directory.Exists(source) || (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) return 0;
        int copied = 0;
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source)) copied += CopyFile(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(source)) copied += CopyTree(folder, Path.Combine(destination, Path.GetFileName(folder)));
        return copied;
    }
}

// key=value settings in %LOCALAPPDATA%\MayLink\settings.txt.
internal sealed class Settings {
    private readonly string path;
    private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal Settings(string path) {
        this.path = path;
        if (File.Exists(path)) {
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8)) {
                int split = line.IndexOf('=');
                if (split > 0 && !line.StartsWith("#")) values[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
            }
        } else ImportLegacyProfile(Path.Combine(Path.GetDirectoryName(path), "video-profile.txt"));
    }

    internal static Settings Load() { return new Settings(Path.Combine(AppPaths.Root, "settings.txt")); }

    internal string Get(string key, string fallback = "") { string v; return values.TryGetValue(key, out v) ? v : fallback; }
    internal bool Flag(string key, bool fallback) { string v; return values.TryGetValue(key, out v) ? v == "1" : fallback; }
    internal void Set(string key, string value) { values[key] = (value ?? "").Replace("\r", " ").Replace("\n", " "); }
    internal void Set(string key, bool value) { values[key] = value ? "1" : "0"; }

    internal void Save() {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + ".new";
        File.WriteAllLines(temporary, values.OrderBy(v => v.Key).Select(v => v.Key + "=" + v.Value), new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }

    // 0.4.x/0.5.0 video-profile.txt: target, resolution, fps, mode, bitrate, stats, toolbar, codec, typing.
    private void ImportLegacyProfile(string profile) {
        if (!File.Exists(profile)) return;
        try {
            string[] a = File.ReadAllLines(profile);
            if (a.Length < 6) return;
            Set("target", a[0]);
            Set("resolution", a[1] == "Theo màn laptop" || a[1] == "Theo màn máy này" ? "auto" : a[1]);
            Set("fps", a[2]);
            Set("mode", a[3] == "1" ? "game" : "work");
            Set("bitrate", a[4] == "Tự động" ? "auto" : a[4]);
            Set("stats", a[5] == "True");
            if (a.Length >= 7) Set("toolbar", a[6] == "True");
            if (a.Length >= 8) Set("codec", a[7] == "HEVC" || a[7] == "H.264" ? a[7] : "auto");
            if (a.Length >= 9) Set("typingBridge", a[8] != "False");
        } catch (IOException) { }
    }
}

internal static class StartWithWindows {
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // The sign-in scheduled task (runs with administrator rights) when installed; otherwise the Run key.
    internal static bool Enabled {
        get {
            string state = Elevation.TaskState(Elevation.LogonTask);
            if (state != null) return state.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) < 0;
            using (var run = Registry.CurrentUser.OpenSubKey(Key)) return run != null && run.GetValue(Brand.Id) != null;
        }
    }

    internal static void Set(bool enable) {
        if (Elevation.TaskState(Elevation.LogonTask) != null) {
            if (Elevation.Schtasks("/Change /TN \"" + Elevation.LogonTask + "\" " + (enable ? "/ENABLE" : "/DISABLE")) != 0)
                throw new InvalidOperationException(L.T("err.admin.task"));
            return;
        }
        using (var run = Registry.CurrentUser.CreateSubKey(Key)) {
            if (enable) run.SetValue(Brand.Id, "\"" + Path.Combine(AppPaths.Install, Brand.Exe) + "\" --background");
            else if (run.GetValue(Brand.Id) != null) run.DeleteValue(Brand.Id);
        }
    }
}

// Both computers run the app with administrator rights: on the controlled one the Vietnamese typing bridge can type
// into elevated windows and remote actions such as Task Manager start elevated; on the controlling one the session
// keys and the stream window are never blocked by an elevated app in front. Install.ps1 registers two scheduled
// tasks with highest privileges: one at sign-in (--background) and one to open the window on demand. Starting the
// app any other way (Start menu, Run key of older versions) hands over to those tasks, so no UAC prompt.
internal static class Elevation {
    internal const string LogonTask = Brand.Id, OpenTask = Brand.Id + " Open";

    internal static bool IsElevated {
        get {
            using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
    }

    // Every installed role: the controlling computer too, so keys and windows it drives are never blocked by UIPI.
    internal static bool Wanted { get { return AppPaths.Role != ""; } }

    // Starts the matching task; false when the task is missing or did not start.
    internal static bool Relaunch(bool background) {
        return Schtasks("/Run /TN \"" + (background ? LogonTask : OpenTask) + "\"") == 0;
    }

    // Status column of the task ("Ready", "Running", "Disabled"), or null when it does not exist.
    internal static string TaskState(string name) {
        string output;
        if (Schtasks("/Query /TN \"" + name + "\" /FO CSV /NH", out output) != 0) return null;
        return output;
    }

    internal static int Schtasks(string arguments) { string ignored; return Schtasks(arguments, out ignored); }

    private static int Schtasks(string arguments, out string output) {
        output = "";
        try {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var p = Process.Start(info)) {
                output = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                if (!p.WaitForExit(15000)) { p.Kill(); return -1; }
                return p.ExitCode;
            }
        } catch (Exception) { return -1; }
    }
}

// Windows blocks OLE drag-and-drop from Explorer (not elevated) into an elevated window. The old WM_DROPFILES
// route still works once the message filter lets it through, so elevated windows take drops that way instead.
internal sealed class FileDropTarget : NativeWindow {
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr info);
    [DllImport("shell32.dll")] private static extern void DragAcceptFiles(IntPtr window, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder file, uint size);
    [DllImport("shell32.dll")] private static extern void DragFinish(IntPtr drop);
    private const int WM_DROPFILES = 0x0233;
    private readonly Action<string[]> onDrop;

    private FileDropTarget(Action<string[]> onDrop) { this.onDrop = onDrop; }

    // Normal OLE drop when not elevated; WM_DROPFILES when elevated.
    internal static void Attach(Control control, Action<string[]> onDrop) {
        if (!Elevation.IsElevated) {
            control.AllowDrop = true;
            control.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            control.DragDrop += (s, e) => onDrop(e.Data.GetData(DataFormats.FileDrop) as string[]);
            return;
        }
        control.AllowDrop = false;
        var target = new FileDropTarget(onDrop);
        EventHandler hook = delegate {
            foreach (uint message in new uint[] { WM_DROPFILES, 0x004A, 0x0049 }) // WM_DROPFILES, WM_COPYDATA, WM_COPYGLOBALDATA
                ChangeWindowMessageFilterEx(control.Handle, message, 1, IntPtr.Zero); // MSGFLT_ALLOW
            DragAcceptFiles(control.Handle, true);
            target.AssignHandle(control.Handle);
        };
        control.HandleCreated += hook;
        control.HandleDestroyed += delegate { target.ReleaseHandle(); };
        if (control.IsHandleCreated) hook(control, EventArgs.Empty);
    }

    protected override void WndProc(ref Message m) {
        if (m.Msg != WM_DROPFILES) { base.WndProc(ref m); return; }
        var files = new List<string>();
        try {
            uint count = DragQueryFile(m.WParam, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < count; i++) {
                var name = new StringBuilder((int)DragQueryFile(m.WParam, i, null, 0) + 1);
                DragQueryFile(m.WParam, i, name, (uint)name.Capacity);
                files.Add(name.ToString());
            }
        } finally { DragFinish(m.WParam); }
        m.Result = IntPtr.Zero;
        if (files.Count > 0) onDrop(files.ToArray());
    }
}

internal sealed class ReleaseInfo {
    internal string Tag, Url, Name;
    internal Version Version;
}

// Reads the latest GitHub release of this repository. Only reports; never downloads or runs anything.
internal static class UpdateCheck {
    internal static Version ParseVersion(string tag) {
        var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return null;
        return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
    }

    internal static ReleaseInfo Parse(string json) {
        var tree = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
        if (tree == null) return null;
        object tag, url, name;
        tree.TryGetValue("tag_name", out tag);
        tree.TryGetValue("html_url", out url);
        tree.TryGetValue("name", out name);
        var version = ParseVersion(tag as string);
        if (version == null) return null;
        string link = url as string;
        if (link == null || !link.StartsWith("https://github.com/" + Brand.Repository + "/", StringComparison.OrdinalIgnoreCase)) link = Brand.Releases;
        return new ReleaseInfo { Tag = (string)tag, Url = link, Name = name as string, Version = version };
    }

    internal static bool IsNewer(ReleaseInfo release, string current) {
        var mine = ParseVersion(current);
        return release != null && mine != null && release.Version > mine;
    }

    // Returns null when there is no published release or the repository is private.
    internal static ReleaseInfo Latest() {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Brand.Repository + "/releases/latest");
        request.UserAgent = Brand.Id + "-update-check";
        request.Accept = "application/vnd.github+json";
        request.Timeout = 8000;
        request.ReadWriteTimeout = 8000;
        try {
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return Parse(reader.ReadToEnd());
        } catch (WebException error) {
            var http = error.Response as HttpWebResponse;
            if (http != null && http.StatusCode == HttpStatusCode.NotFound) return null;
            throw;
        }
    }
}

// Host network identity for Wake-on-LAN, sent to the paired machine.
internal static class HostInfo {
    internal static string Describe() {
        var parts = new List<string> { "name=" + Environment.MachineName };
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()) {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType != NetworkInterfaceType.Ethernet && nic.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
            if (nic.Description.IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) >= 0 || nic.Description.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            var props = nic.GetIPProperties();
            if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)) continue;
            var v4 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask != null);
            if (v4 == null) continue;
            parts.Add("mac=" + Mac(nic.GetPhysicalAddress().GetAddressBytes()));
            parts.Add("broadcast=" + Broadcast(v4.Address, v4.IPv4Mask));
            break;
        }
        return String.Join(";", parts);
    }

    internal static Dictionary<string, string> Read(string info) {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in (info ?? "").Split(';')) {
            int split = part.IndexOf('=');
            if (split > 0) map[part.Substring(0, split)] = part.Substring(split + 1);
        }
        return map;
    }

    internal static string Mac(byte[] bytes) { return BitConverter.ToString(bytes); }

    internal static IPAddress Broadcast(IPAddress address, IPAddress mask) {
        byte[] a = address.GetAddressBytes(), m = mask.GetAddressBytes(), b = new byte[4];
        for (int i = 0; i < 4; i++) b[i] = (byte)(a[i] | ~m[i]);
        return new IPAddress(b);
    }
}

internal static class WakeOnLan {
    internal static byte[] Packet(string mac) {
        string hex = Regex.Replace(mac ?? "", "[^0-9A-Fa-f]", "");
        if (hex.Length != 12) throw new ArgumentException("MAC");
        var target = new byte[6];
        for (int i = 0; i < 6; i++) target[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        var packet = new byte[102];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int r = 0; r < 16; r++) Buffer.BlockCopy(target, 0, packet, 6 + r * 6, 6);
        return packet;
    }

    internal static void Send(string mac, string broadcast) {
        byte[] packet = Packet(mac);
        var targets = new List<IPAddress> { IPAddress.Broadcast };
        IPAddress directed;
        if (IPAddress.TryParse(broadcast ?? "", out directed)) targets.Add(directed);
        using (var udp = new UdpClient()) {
            udp.EnableBroadcast = true;
            foreach (var target in targets)
                foreach (int port in new[] { 9, 7 }) udp.Send(packet, packet.Length, new IPEndPoint(target, port));
        }
    }
}

// Zips logs and session reports (never pairing codes or credentials) for support.
internal static class LogExport {
    internal static string Export(string root, string folder, string diagnostics) {
        Directory.CreateDirectory(folder);
        string zip = Path.Combine(folder, Brand.Id + "-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) {
            Add(archive, Path.Combine(root, "Logs"), "*.log", "Logs", 30);
            Add(archive, Path.Combine(root, "Sessions"), "*.log", "Sessions", 20);
            foreach (string name in new[] { "install-status.txt", "mobile-status.txt" }) {
                string file = Path.Combine(root, "App", name);
                if (File.Exists(file)) archive.CreateEntryFromFile(file, "App/" + name);
            }
            var entry = archive.CreateEntry("diagnostics.txt");
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false))) writer.Write(diagnostics ?? "");
        }
        return zip;
    }

    private static void Add(ZipArchive archive, string folder, string pattern, string prefix, int newest) {
        if (!Directory.Exists(folder)) return;
        foreach (string file in Directory.GetFiles(folder, pattern).OrderByDescending(File.GetLastWriteTimeUtc).Take(newest)) {
            var entry = archive.CreateEntry(prefix + "/" + Path.GetFileName(file));
            using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var output = entry.Open()) input.CopyTo(output);
        }
    }
}

// Remote actions the controlling machine may request on the controlled machine.
internal static class HostActions {
    [DllImport("user32.dll")] private static extern bool LockWorkStation();

    internal static bool Valid(string action) {
        return action == "taskmgr" || action == "lock" || action == "restart" || action == "cancel-restart" ||
            Regex.IsMatch(action ?? "", @"^display [0-9]{3,4}x[0-9]{3,4}@[0-9]{2,3}$") || (action ?? "").StartsWith("hostinfo ", StringComparison.Ordinal);
    }

    // Runs on a worker thread of the controlled machine. Throws to refuse.
    internal static void Run(string action) {
        if (action == "taskmgr") Start(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"), "");
        else if (action == "lock") { if (!LockWorkStation()) throw new IOException(L.T("err.lock")); }
        else if (action == "restart") Start(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 15 /c \"" + L.F("host.restart.notice", Brand.Name) + "\"");
        else if (action == "cancel-restart") Start(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/a");
        else if (action.StartsWith("display ", StringComparison.Ordinal)) ApplyDisplay(action.Substring(8));
        else throw new IOException(L.T("err.action"));
    }

    private static void Start(string file, string args) {
        using (var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true })) {
            if (p == null) throw new IOException(L.T("err.action"));
        }
    }

    internal static string ApplyDisplay(string mode) {
        var value = Regex.Match(mode, @"^([0-9]{3,4})x([0-9]{3,4})@([0-9]{2,3})$");
        if (!value.Success) throw new ArgumentException(L.T("err.display.format"));
        string script = Path.Combine(AppPaths.Install, "DisplayMode.ps1");
        string arguments = "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + script + "\" -Apply -Width " + value.Groups[1].Value +
            " -Height " + value.Groups[2].Value + " -Refresh " + value.Groups[3].Value;
        using (Process process = Process.Start(new ProcessStartInfo("powershell.exe", arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })) {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15000)) { process.Kill(); throw new IOException(L.T("err.display.timeout")); }
            if (process.ExitCode != 0) throw new IOException(L.T("err.display.rejected") + " " + error.Result.Split('\n')[0]);
            return mode;
        }
    }
}
