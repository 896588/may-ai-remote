using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class AppPaths {
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MayAiRemote");
    internal static readonly string Install = Path.Combine(Root, "App");
    internal static string Role {
        get {
            string path = Path.Combine(Install, "role.txt");
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
        }
    }
    internal static bool UseCurrentDisplay {
        get {
            string path = Path.Combine(Install, "display-source.txt");
            return File.Exists(path) && File.ReadAllText(path).Trim() == "current";
        }
    }
}

internal static class Installer {
    private static readonly string[] Files = {
        "Install.ps1", "DisplayMode.ps1", "DisplayPrimary.ps1", "VirtualMonitorDevice.cs.txt", "MobileAccess.ps1", "Uninstall.ps1"
    };

    internal static int Run(string role, string cache, bool useCurrentDisplay = false) {
        if (role != "host" && role != "client") throw new ArgumentException("Invalid installation role.");
        Directory.CreateDirectory(AppPaths.Install);
        string destination = Path.Combine(AppPaths.Install, "MayAiRemote.exe");
        string current = Assembly.GetExecutingAssembly().Location;
        if (!String.Equals(current, destination, StringComparison.OrdinalIgnoreCase)) File.Copy(current, destination, true);
        foreach (string name in Files) {
            using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream("MayAiRemote." + name)) {
                if (source == null) throw new IOException("Installer resource missing: " + name);
                using (Stream target = File.Create(Path.Combine(AppPaths.Install, name))) source.CopyTo(target);
            }
        }
        string script = Path.Combine(AppPaths.Install, "Install.ps1");
        string args = "-NoProfile -ExecutionPolicy RemoteSigned -File " + Quote(script) +
            " -Role " + role + " -AppDir " + Quote(AppPaths.Install);
        if (!String.IsNullOrEmpty(cache)) args += " -CacheDir " + Quote(Path.GetFullPath(cache));
        if (useCurrentDisplay) args += " -UseCurrentDisplay";
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        using (Process p = Process.Start(new ProcessStartInfo(exe, args) {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
        })) {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    private static string Quote(string path) {
        if (path.IndexOf('"') >= 0) throw new IOException("Invalid installation path.");
        return "\"" + path + "\"";
    }
}

internal static class PrivateRoute {
    private static readonly string Executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");
    private static readonly Regex DirectEndpoint = new Regex(@"\bvia\s+(?<address>(?:\[[0-9a-fA-F:%]+\]|(?:\d{1,3}\.){3}\d{1,3}):[0-9]+)\s+in\b");
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    internal static string ResolvePeer(string host) {
        if (String.IsNullOrWhiteSpace(host)) throw new ArgumentException("Chọn thiết bị hoặc nhập địa chỉ máy đích.");
        var tree = Json.DeserializeObject(Run("status --json", 5000)) as Dictionary<string, object>;
        if (tree == null || !(tree.ContainsKey("BackendState") && object.Equals(tree["BackendState"], "Running")))
            throw new IOException("Mạng riêng chưa kết nối.");
        object peers;
        var map = tree.TryGetValue("Peer", out peers) ? peers as Dictionary<string, object> : null;
        if (map != null) foreach (var row in map.Values.OfType<Dictionary<string, object>>()) {
            var addresses = row.ContainsKey("TailscaleIPs") ? row["TailscaleIPs"] as object[] : null;
            if (addresses == null) continue;
            var name = row.ContainsKey("DNSName") ? Convert.ToString(row["DNSName"]).TrimEnd('.') : "";
            var shortName = name.Split('.')[0];
            if (!addresses.Any(a => object.Equals(a, host)) &&
                !name.Equals(host.TrimEnd('.'), StringComparison.OrdinalIgnoreCase) &&
                !shortName.Equals(host, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string text in addresses.OfType<string>()) {
                IPAddress address;
                if (IPAddress.TryParse(text, out address) && ClipboardLink.IsTailnet(address)) return address.ToString();
            }
        }
        throw new IOException("Không tìm thấy máy đích trong mạng riêng.");
    }

    internal static string RequireDirect(string peer) {
        IPAddress address;
        if (!IPAddress.TryParse(peer, out address) || !ClipboardLink.IsTailnet(address))
            throw new IOException("Địa chỉ máy đích không thuộc mạng riêng.");
        string response = Run("ping --c 4 --timeout 2s " + address, 14000);
        string direct = response.Split('\n').LastOrDefault(line => DirectEndpoint.IsMatch(line));
        if (direct == null) throw new IOException("Chưa có đường truyền trực tiếp. App chưa mở phiên qua relay.");
        return direct.Trim();
    }

    internal static string EndpointOf(string result) {
        var match = DirectEndpoint.Match(result);
        if (!match.Success) throw new IOException("Không đọc được điểm cuối của đường truyền trực tiếp.");
        return match.Groups["address"].Value;
    }

    internal static List<RemoteDevice> Devices() {
        return RemoteDevice.ReadOnline(Run("status --json", 5000));
    }

    internal static List<RemoteDevice> DevicesForAccess() {
        return RemoteDevice.ReadOnline(Run("status --json", 5000), true);
    }

    internal static bool DirectNow(string target) {
        var tree = Json.DeserializeObject(Run("status --json", 4000)) as Dictionary<string, object>;
        object peers;
        var map = tree != null && tree.TryGetValue("Peer", out peers) ? peers as Dictionary<string, object> : null;
        if (map == null) return false;
        foreach (var row in map.Values.OfType<Dictionary<string, object>>()) {
            var addresses = row.ContainsKey("TailscaleIPs") ? row["TailscaleIPs"] as object[] : null;
            if (addresses != null && addresses.Any(a => object.Equals(a, target))) {
                object endpoint;
                return row.TryGetValue("CurAddr", out endpoint) && !String.IsNullOrEmpty(endpoint as string);
            }
        }
        return false;
    }

    internal static bool ConfirmClipboardDirect(IPAddress peer) {
        if (!ClipboardLink.IsTailnet(peer)) return false;
        try {
            if (DirectNow(peer.ToString())) return true;
            // An idle peer can have an empty CurAddr until Tailscale probes it.
            string result = Run("ping --c 2 --timeout 1s --until-direct=true " + peer, 3500);
            return result.Split('\n').Any(line => DirectEndpoint.IsMatch(line));
        } catch (IOException) {
            return false;
        } catch (System.ComponentModel.Win32Exception) {
            return false;
        }
    }

    private static string Run(string args, int timeout) {
        if (!File.Exists(Executable)) throw new IOException("Thành phần mạng riêng chưa được cài.");
        using (Process p = Process.Start(new ProcessStartInfo(Executable, args) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })) {
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { p.Kill(); throw new IOException("Mạng riêng không phản hồi."); }
            if (p.ExitCode != 0 && args.StartsWith("status", StringComparison.Ordinal))
                throw new IOException("Không đọc được trạng thái mạng riêng.");
            return output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        }
    }
}

internal sealed class RemoteDevice {
    internal string Name;
    internal string Address;
    internal string Platform;
    internal bool Online;
    public override string ToString() { return Name + " · " + Platform + (Online ? "" : " · Ngoại tuyến"); }

    internal static List<RemoteDevice> ReadOnline(string json, bool includeOffline = false) {
        var tree = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
        var result = new List<RemoteDevice>();
        object self, peers;
        if (tree == null || !tree.TryGetValue("Self", out self) || !tree.TryGetValue("Peer", out peers)) return result;
        var identity = self as Dictionary<string, object>;
        var map = peers as Dictionary<string, object>;
        object owner;
        if (identity == null || map == null || !identity.TryGetValue("UserID", out owner) || Convert.ToString(owner) == "0") return result;
        foreach (var peer in map.Values.OfType<Dictionary<string, object>>()) {
            object platform, online, addresses, host;
            if (!peer.TryGetValue("OS", out platform) || !peer.TryGetValue("Online", out online) || (!includeOffline && !Object.Equals(online, true)) ||
                !peer.TryGetValue("TailscaleIPs", out addresses)) continue;
            string os = Convert.ToString(platform).ToLowerInvariant();
            bool mobile = os == "android" || os == "ios";
            if (!mobile && os != "windows") continue;
            var values = addresses as object[];
            if (values == null) continue;
            foreach (string text in values.OfType<string>()) {
                IPAddress ip;
                if (!IPAddress.TryParse(text, out ip) || !ClipboardLink.IsTailnet(ip)) continue;
                string label = peer.TryGetValue("HostName", out host) ? Convert.ToString(host) : "";
                result.Add(new RemoteDevice { Name = String.IsNullOrWhiteSpace(label) ? ip.ToString() : label, Address = ip.ToString(),
                    Platform = os == "android" ? "Android" : os == "ios" ? "iOS" : "Windows", Online = Object.Equals(online, true) });
                break;
            }
        }
        return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

internal static class LocalEngine {
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private const string Base = "https://127.0.0.1:47990";
    private const string EngineUser = "mayai-local";

    internal static string ApprovedMarker(string peer) {
        IPAddress address;
        if (!IPAddress.TryParse(peer, out address) || !ClipboardLink.IsTailnet(address))
            throw new ArgumentException("Địa chỉ thiết bị không hợp lệ.");
        return Path.Combine(AppPaths.Install, "peer-" + address + ".allowed");
    }

    internal static string Approve(string pin, string peer) {
        if (!File.Exists(ApprovedMarker(peer)) || !PrivateRoute.Devices().Any(device => device.Address == peer))
            throw new IOException("Hãy cho phép đúng thiết bị trước khi duyệt PIN.");
        return ApproveExpected(pin, peer);
    }

    private static string ApproveExpected(string pin, string expected) {
        if (!Regex.IsMatch(pin, @"^[0-9]{4}$")) throw new ArgumentException("PIN gồm 4 chữ số.");
        var auth = ReadAuthorization();
        byte[] pinned = ReadCertificate();
        object entries;
        var reply = Request("/api/pin", auth, pinned, null, null);
        if (!reply.TryGetValue("pairings", out entries)) throw new IOException("Chưa có yêu cầu ghép video.");
        var list = entries as object[];
        var matches = (list ?? new object[0]).OfType<Dictionary<string, object>>().Where(row => {
            object addressValue;
            return row.TryGetValue("address", out addressValue) && (Object.Equals(addressValue, expected) || Object.Equals(addressValue, "::ffff:" + expected));
        }).ToArray();
        if (matches.Length != 1) throw new IOException("Cần đúng một yêu cầu ghép đang chờ từ thiết bị đã chọn.");
        var item = matches[0];
        object value;
        if (item == null || !item.TryGetValue("id", out value) || !Regex.IsMatch(Convert.ToString(value), @"^[a-fA-F0-9]{32}$"))
            throw new IOException("Yêu cầu ghép video không hợp lệ.");
        object address;
        if (!item.TryGetValue("address", out address)) throw new IOException("Thiếu địa chỉ máy đang ghép.");
        string ip = Convert.ToString(address);
        if (ip != expected && ip != "::ffff:" + expected)
            throw new IOException("PIN không đến từ thiết bị đã được chọn.");
        var response = Request("/api/csrf-token", auth, pinned, null, null);
        object csrf;
        if (!response.TryGetValue("csrf_token", out csrf) || String.IsNullOrEmpty(csrf as string))
            throw new IOException("Máy chủ chưa cấp quyền duyệt PIN.");
        var payload = new Dictionary<string, object> { { "pairing_id", value }, { "pin", pin }, { "name", "May AI Remote" } };
        object status;
        if (!Request("/api/pin", auth, pinned, Json.Serialize(payload), (string)csrf).TryGetValue("status", out status) ||
            !object.Equals(status, true)) throw new IOException("Máy chủ không chấp nhận PIN.");
        return ip.StartsWith("::ffff:", StringComparison.Ordinal) ? ip.Substring(7) : ip;
    }

    internal static void Probe() {
        Request("/api/pin", ReadAuthorization(), ReadCertificate(), null, null);
    }

    internal static int PendingCount() {
        object pairs;
        var data = Request("/api/pin", ReadAuthorization(), ReadCertificate(), null, null);
        return data.TryGetValue("pairings", out pairs) && pairs is object[] ? ((object[])pairs).Length : 0;
    }

    private static string ReadAuthorization() {
        string path = Path.Combine(AppPaths.Install, "engine-password.dpapi");
        string encoded = File.ReadAllText(path).Trim();
        if (encoded.Length == 0 || encoded.Length % 2 != 0 || !encoded.All(Uri.IsHexDigit))
            throw new IOException("Thiếu cấu hình máy chủ.");
        var encrypted = new byte[encoded.Length / 2];
        for (int i = 0; i < encrypted.Length; i++) encrypted[i] = Convert.ToByte(encoded.Substring(i * 2, 2), 16);
        byte[] clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
        try {
            return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(EngineUser + ":" + Encoding.Unicode.GetString(clear)));
        } finally { Array.Clear(clear, 0, clear.Length); }
    }

    private static byte[] ReadCertificate() {
        string path = Path.Combine(AppPaths.Install, "engine-certificate.pem");
        string pem = File.ReadAllText(path);
        Match match = Regex.Match(pem, @"-----BEGIN CERTIFICATE-----\s*(.*?)\s*-----END CERTIFICATE-----", RegexOptions.Singleline);
        if (!match.Success) throw new IOException("Không đọc được chứng chỉ của máy chủ nội bộ.");
        return Convert.FromBase64String(match.Groups[1].Value);
    }

    private static Dictionary<string, object> Request(string path, string auth, byte[] pinned, string payload, string csrf) {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(Base + path);
        request.AllowAutoRedirect = false;
        request.Proxy = null;
        request.Timeout = 5000;
        request.ReadWriteTimeout = 5000;
        request.Headers[HttpRequestHeader.Authorization] = auth;
        request.ServerCertificateValidationCallback = (sender, certificate, chain, errors) =>
            certificate != null && certificate.GetRawCertData().SequenceEqual(pinned);
        if (payload != null) {
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Headers["X-CSRF-Token"] = csrf;
            byte[] data = Encoding.UTF8.GetBytes(payload);
            request.ContentLength = data.Length;
            using (Stream body = request.GetRequestStream()) body.Write(data, 0, data.Length);
        }
        using (var response = request.GetResponse())
        using (var body = new StreamReader(response.GetResponseStream())) {
            return Json.DeserializeObject(body.ReadToEnd()) as Dictionary<string, object>;
        }
    }
}

internal static class ClipboardEnrollment {
    internal static string CreatePin() {
        var sample = new byte[2];
        using (var random = RandomNumberGenerator.Create()) {
            while (true) {
                random.GetBytes(sample);
                int number = sample[0] * 256 + sample[1];
                if (number < 60000) return (number % 10000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            }
        }
    }

    internal static byte[] Key(string pin, IPAddress host, IPAddress controller) {
        if (!Regex.IsMatch(pin, @"^[0-9]{4}$")) throw new ArgumentException("PIN ghép không hợp lệ.");
        using (var hash = SHA256.Create())
            return hash.ComputeHash(Encoding.ASCII.GetBytes("MayAiRemote/clipboard-enrollment/v1|" + host + "|" + controller + "|" + pin));
    }

    internal static string Deliver(string pin, string peer) {
        var self = ClipboardLink.FindLocal();
        var controller = IPAddress.Parse(peer);
        if (self == null || !ClipboardLink.IsTailnet(controller)) throw new IOException("Mạng riêng chưa sẵn sàng.");
        PrivateRoute.RequireDirect(peer);
        string code = ClipboardLink.NewCode();
        using (var enrollment = new ClipboardLink(self, controller, ClipboardLink.Port,
            Key(pin, self, controller), AppPaths.Root, _ => { }, () => PrivateRoute.DirectNow(peer))) {
            enrollment.Send(new ClipItem { Text = code });
        }
        return code;
    }

    internal static void Remember(string peer, string code, string root = null) {
        root = root ?? AppPaths.Root;
        string profile = ProfilePath(root, peer);
        Directory.CreateDirectory(Path.GetDirectoryName(profile));
        byte[] clear = Encoding.UTF8.GetBytes(peer + "\n" + code);
        try {
            byte[] encrypted = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
            WriteProfile(profile, encrypted);
            WriteProfile(Path.Combine(root, "clipboard-profile.dpapi"), encrypted);
        } finally { Array.Clear(clear, 0, clear.Length); }
    }

    internal static string[] ReadProfile(string peer = null, string root = null) {
        root = root ?? AppPaths.Root;
        string path = peer == null ? null : ProfilePath(root, peer);
        if (path == null || !File.Exists(path)) path = Path.Combine(root, "clipboard-profile.dpapi");
        if (!File.Exists(path)) return null;
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try {
            string[] values = Encoding.UTF8.GetString(clear).Split('\n');
            if (values.Length != 2 || (peer != null && peer != values[0])) return null;
            return values;
        } finally { Array.Clear(clear, 0, clear.Length); }
    }

    internal static void Forget(string peer, string root = null) {
        root = root ?? AppPaths.Root;
        File.Delete(ProfilePath(root, peer));
        var current = ReadProfile(null, root);
        if (current != null && current[0] == peer)
            File.Delete(Path.Combine(root, "clipboard-profile.dpapi"));
    }

    private static string ProfilePath(string root, string peer) {
        IPAddress ip;
        if (!IPAddress.TryParse(peer, out ip) || !ClipboardLink.IsTailnet(ip)) throw new ArgumentException("Địa chỉ thiết bị không hợp lệ.");
        return Path.Combine(root, "Peers", ip + ".dpapi");
    }

    private static void WriteProfile(string path, byte[] encrypted) {
        string temporary = path + ".new";
        File.WriteAllBytes(temporary, encrypted);
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }
}

internal static class SessionMetrics {
    private static readonly string[] ComparisonFields = { "Stream resolution", "Control mode", "Requested bitrate", "Route kind" };
    private static readonly string[] Labels = {
            "Incoming frame rate from network", "Decoding frame rate", "Rendering frame rate",
            "Frames dropped by your network connection", "Frames dropped due to network jitter",
            "Host processing latency min/max/average", "Average network latency", "Average decoding time", "Average frame queue delay",
            "Average rendering time (including monitor V-sync latency)"
    };

    internal static string Format(string log) {
        var stats = Parse(log);
        return stats == null ? "" : WriteMetrics(stats);
    }

    private static Dictionary<string, string> Parse(string log) {
        int last = log.LastIndexOf("Global video stats", StringComparison.OrdinalIgnoreCase);
        if (last < 0) return null;
        string tail = log.Substring(last);
        var stats = new Dictionary<string, string>();
        foreach (var name in Labels) {
            MatchCollection entries = Regex.Matches(tail, Regex.Escape(name) + @":[ \t]*([^\r\n]+)", RegexOptions.IgnoreCase);
            if (entries.Count != 0) stats.Add(name, entries[entries.Count - 1].Groups[1].Value.Trim());
        }
        return stats.ContainsKey(Labels[0]) && stats.ContainsKey(Labels[2]) ? stats : null;
    }

    private static string WriteMetrics(Dictionary<string, string> stats) {
        return String.Join(Environment.NewLine, Labels.Where(stats.ContainsKey).Select(x => x + ": " + stats[x]));
    }

    private static string Header(string log, string name) {
        var m = Regex.Match(log, "^" + Regex.Escape(name) + @":[ \t]*([^\r\n]+)", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    internal static string Compare(string log120, string log165) {
        var a = Parse(log120); var b = Parse(log165);
        if (a == null || b == null) return "Chưa có số đo hoàn tất cho cả 120 và 165 FPS.";
        if (Header(log120, "Requested FPS") != "120" || Header(log165, "Requested FPS") != "165")
            return "Báo cáo cần đúng một phiên 120 và một phiên 165 FPS.";
        bool same = Comparable(log120, log165);
        string verdict = same ?
            "Cùng độ phân giải, chế độ và lựa chọn tốc độ bit. Khi để tự động, tốc độ bit thực tế có thể khác. Dùng cùng cảnh để so." :
            "Cài đặt khác nhau hoặc thiếu thông tin. Các số đo dưới đây chưa phải phép so sánh cùng điều kiện.";
        var lines = new List<string> { verdict, "", "Chỉ số | Yêu cầu 120 FPS | Yêu cầu 165 FPS" };
        foreach (var name in Labels) {
            string left, right;
            if (!a.TryGetValue(name, out left)) left = "Không có số đo";
            if (!b.TryGetValue(name, out right)) right = "Không có số đo";
            lines.Add(name + " | " + left + " | " + right);
        }
        if (Header(log120, "Route interruption").Length != 0 || Header(log165, "Route interruption").Length != 0)
            lines.Add("Có phiên đã mất đường trực tiếp trong lúc đo.");
        return String.Join(Environment.NewLine, lines);
    }

    internal static bool Comparable(string first, string second) {
        return ComparisonFields.All(key => Header(first, key).Length != 0 && Header(first, key) == Header(second, key)) &&
            Header(first, "Video codec preference") == Header(second, "Video codec preference") &&
            Header(first, "Display mode") == Header(second, "Display mode") &&
            Header(first, "Route interruption").Length == 0 && Header(second, "Route interruption").Length == 0;
    }

    internal static string ForDisplay(string report) {
        var text = new[] {
            "FPS nhận từ mạng", "FPS giải mã", "FPS hiển thị",
            "Khung hình mất do kết nối", "Khung hình mất do dao động mạng",
            "Thời gian xử lý ở máy chủ (thấp nhất/cao nhất/trung bình)", "Độ trễ mạng trung bình",
            "Thời gian giải mã trung bình", "Thời gian chờ khung hình", "Thời gian hiển thị, gồm chờ V-Sync"
        };
        for (int n = 0; n < Labels.Length; n++) report = report.Replace(Labels[n], text[n]);
        return report.Replace("variance:", "dao động:");
    }

    internal static string Latest() {
        string path = Path.Combine(AppPaths.Root, "Sessions");
        if (!Directory.Exists(path)) return "";
        var at120 = new List<string>();
        var at165 = new List<string>();
        string latest = null;
        foreach (string file in Directory.GetFiles(path, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(24)) {
            string raw;
            using (var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) raw = reader.ReadToEnd();
            string result = Format(raw);
            string exit = Header(raw, "Session exit code");
            if (result.Length == 0 || exit != "0") continue;
            if (latest == null) latest = Path.GetFileNameWithoutExtension(file) + Environment.NewLine + result;
            string fps = Header(raw, "Requested FPS");
            if (fps == "120") {
                var match = at165.FirstOrDefault(other => Comparable(raw, other));
                if (match != null) return Compare(raw, match);
                at120.Add(raw);
            }
            if (fps == "165") {
                var match = at120.FirstOrDefault(other => Comparable(other, raw));
                if (match != null) return Compare(match, raw);
                at165.Add(raw);
            }
        }
        if (at120.Count > 0 && at165.Count > 0) return Compare(at120[0], at165[0]);
        return latest ?? "";
    }
}
