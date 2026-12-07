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

internal static class Installer {
    private static readonly string[] Files = {
        "Install.ps1", "DisplayMode.ps1", "DisplayPrimary.ps1", "VirtualMonitorDevice.cs.txt", "MobileAccess.ps1", "Uninstall.ps1"
    };

    internal static int Run(string role, string cache, bool useCurrentDisplay = false, bool appOnly = false) {
        if (role != "host" && role != "client") throw new ArgumentException("Invalid installation role.");
        Migration.Run(AppPaths.LegacyRoot, AppPaths.Root);
        Directory.CreateDirectory(AppPaths.Install);
        string destination = Path.Combine(AppPaths.Install, Brand.Exe);
        string current = Assembly.GetExecutingAssembly().Location;
        if (!String.Equals(current, destination, StringComparison.OrdinalIgnoreCase)) File.Copy(current, destination, true);
        foreach (string name in Files) {
            using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Brand.Resource(name))) {
                if (source == null) throw new IOException("Installer resource missing: " + name);
                using (Stream target = File.Create(Path.Combine(AppPaths.Install, name))) source.CopyTo(target);
            }
        }
        string script = Path.Combine(AppPaths.Install, "Install.ps1");
        string args = "-NoProfile -ExecutionPolicy RemoteSigned -File " + Quote(script) +
            " -Role " + role + " -AppDir " + Quote(AppPaths.Install) + " -Id " + Brand.Id + " -Name " + Quote(Brand.Name) +
            " -Version " + Brand.Version + " -LegacyId " + Brand.LegacyId + " -LegacyName " + Quote(Brand.LegacyName);
        if (!String.IsNullOrEmpty(cache)) args += " -CacheDir " + Quote(Path.GetFullPath(cache));
        if (useCurrentDisplay) args += " -UseCurrentDisplay";
        if (appOnly) args += " -AppOnly";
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
        if (String.IsNullOrWhiteSpace(host)) throw new ArgumentException(L.T("route.select"));
        var tree = Json.DeserializeObject(Run("status --json", 5000)) as Dictionary<string, object>;
        if (tree == null || !(tree.ContainsKey("BackendState") && object.Equals(tree["BackendState"], "Running")))
            throw new IOException(L.T("net.offline"));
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
        throw new IOException(L.T("route.notfound"));
    }

    internal static string RequireDirect(string peer) {
        IPAddress address;
        if (!IPAddress.TryParse(peer, out address) || !ClipboardLink.IsTailnet(address))
            throw new IOException(L.T("route.outside"));
        string response = Run("ping --c 4 --timeout 2s " + address, 14000);
        string direct = response.Split('\n').LastOrDefault(line => DirectEndpoint.IsMatch(line));
        if (direct == null) throw new IOException(L.T("route.nodirect"));
        return direct.Trim();
    }

    internal static string EndpointOf(string result) {
        var match = DirectEndpoint.Match(result);
        if (!match.Success) throw new IOException(L.T("route.endpoint"));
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
        if (!File.Exists(Executable)) throw new IOException(L.T("net.missing"));
        using (Process p = Process.Start(new ProcessStartInfo(Executable, args) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })) {
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { p.Kill(); throw new IOException(L.T("net.timeout")); }
            if (p.ExitCode != 0 && args.StartsWith("status", StringComparison.Ordinal))
                throw new IOException(L.T("net.status"));
            return output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        }
    }
}

internal sealed class RemoteDevice {
    internal string Name;
    internal string Address;
    internal string Platform;
    internal bool Online;
    public override string ToString() { return Name + " · " + Platform + (Online ? "" : L.T("device.offline")); }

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
            throw new ArgumentException(L.T("device.invalid"));
        return Path.Combine(AppPaths.Install, "peer-" + address + ".allowed");
    }

    internal static string Approve(string pin, string peer) {
        if (!File.Exists(ApprovedMarker(peer)) || !PrivateRoute.Devices().Any(device => device.Address == peer))
            throw new IOException(L.T("pin.allow.first"));
        return ApproveExpected(pin, peer);
    }

    // Pairing-password path: the caller has already checked the password and that the
    // address is one of this account's devices. Waits for Moonlight's request to arrive.
    internal static string ApproveWhenPending(string pin, string expected, TimeSpan wait) {
        var deadline = DateTime.UtcNow + wait;
        while (true) {
            string[][] pending = Pending();
            int mine = pending.Count(row => SameAddress(row[1], expected));
            if (mine == 1) return ApproveExpected(pin, expected);
            if (mine > 1) { Cancel(expected); throw new IOException(L.T("pin.one")); }
            if (DateTime.UtcNow >= deadline) throw new TimeoutException(L.T("pin.one"));
            System.Threading.Thread.Sleep(700);
        }
    }

    // Pending Moonlight requests as { id, address }.
    internal static string[][] Pending() {
        object entries;
        var reply = Request("/api/pin", ReadAuthorization(), ReadCertificate(), null, null);
        if (reply == null || !reply.TryGetValue("pairings", out entries)) return new string[0][];
        return Rows(entries as object[]);
    }

    internal static string[][] Rows(object[] list) {
        return (list ?? new object[0]).OfType<Dictionary<string, object>>().Select(row => {
            object id, address;
            row.TryGetValue("id", out id); row.TryGetValue("address", out address);
            return new[] { Convert.ToString(id), Convert.ToString(address) };
        }).Where(row => Regex.IsMatch(row[0], @"^[a-fA-F0-9]{32}$")).ToArray();
    }

    internal static bool SameAddress(string reported, string expected) {
        return reported == expected || reported == "::ffff:" + expected;
    }

    // Drops unfinished pairing requests from one address (never a finished pairing).
    internal static int Cancel(string address) {
        int dropped = 0;
        foreach (var row in Pending().Where(row => SameAddress(row[1], address))) { CancelId(row[0]); dropped++; }
        if (dropped > 0) AppLog.Write("Dropped " + dropped + " unfinished pairing request(s) from " + address);
        return dropped;
    }

    internal static void CancelId(string id) {
        if (!Regex.IsMatch(id ?? "", @"^[a-fA-F0-9]{32}$")) throw new ArgumentException(L.T("pin.invalid.request"));
        var auth = ReadAuthorization();
        byte[] pinned = ReadCertificate();
        var payload = Json.Serialize(new Dictionary<string, object> { { "pairing_id", id } });
        Request("/api/pin", auth, pinned, payload, Csrf(auth, pinned), "DELETE");
    }

    private static string Csrf(string auth, byte[] pinned) {
        var response = Request("/api/csrf-token", auth, pinned, null, null);
        object csrf;
        if (response == null || !response.TryGetValue("csrf_token", out csrf) || String.IsNullOrEmpty(csrf as string))
            throw new IOException(L.T("pin.csrf"));
        return (string)csrf;
    }

    private static string ApproveExpected(string pin, string expected) {
        if (!Regex.IsMatch(pin, @"^[0-9]{4}$")) throw new ArgumentException(L.T("pin.digits"));
        var auth = ReadAuthorization();
        byte[] pinned = ReadCertificate();
        object entries;
        var reply = Request("/api/pin", auth, pinned, null, null);
        if (!reply.TryGetValue("pairings", out entries)) throw new IOException(L.T("pin.none"));
        var list = entries as object[];
        var matches = (list ?? new object[0]).OfType<Dictionary<string, object>>().Where(row => {
            object addressValue;
            return row.TryGetValue("address", out addressValue) && SameAddress(Convert.ToString(addressValue), expected);
        }).ToArray();
        if (matches.Length != 1) throw new IOException(L.T("pin.one"));
        var item = matches[0];
        object value;
        if (item == null || !item.TryGetValue("id", out value) || !Regex.IsMatch(Convert.ToString(value), @"^[a-fA-F0-9]{32}$"))
            throw new IOException(L.T("pin.invalid.request"));
        object address;
        if (!item.TryGetValue("address", out address)) throw new IOException(L.T("pin.noaddress"));
        string ip = Convert.ToString(address);
        if (ip != expected && ip != "::ffff:" + expected)
            throw new IOException(L.T("pin.wrong.device"));
        string csrf = Csrf(auth, pinned);
        var payload = new Dictionary<string, object> { { "pairing_id", value }, { "pin", pin }, { "name", Brand.Name } };
        object status;
        if (!Request("/api/pin", auth, pinned, Json.Serialize(payload), csrf).TryGetValue("status", out status) ||
            !object.Equals(status, true)) throw new IOException(L.T("pin.rejected"));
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
            throw new IOException(L.T("engine.config"));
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
        if (!match.Success) throw new IOException(L.T("engine.cert"));
        return Convert.FromBase64String(match.Groups[1].Value);
    }

    private static Dictionary<string, object> Request(string path, string auth, byte[] pinned, string payload, string csrf, string method = "POST") {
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
            request.Method = method;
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
        if (!Regex.IsMatch(pin, @"^[0-9]{4}$")) throw new ArgumentException(L.T("pin.invalid"));
        using (var hash = SHA256.Create())
            return hash.ComputeHash(Encoding.ASCII.GetBytes("MayAiRemote/clipboard-enrollment/v1|" + host + "|" + controller + "|" + pin));
    }

    internal static string Deliver(string pin, string peer) {
        var self = ClipboardLink.FindLocal();
        var controller = IPAddress.Parse(peer);
        if (self == null || !ClipboardLink.IsTailnet(controller)) throw new IOException(L.T("net.notready"));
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
        if (!IPAddress.TryParse(peer, out ip) || !ClipboardLink.IsTailnet(ip)) throw new ArgumentException(L.T("device.invalid"));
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
        if (a == null || b == null) return L.T("metrics.incomplete");
        if (Header(log120, "Requested FPS") != "120" || Header(log165, "Requested FPS") != "165")
            return L.T("metrics.need.pair");
        bool same = Comparable(log120, log165);
        string verdict = same ?
            L.T("metrics.same") :
            L.T("metrics.different");
        var lines = new List<string> { verdict, "", L.T("metrics.header") };
        foreach (var name in Labels) {
            string left, right;
            if (!a.TryGetValue(name, out left)) left = L.T("metrics.none");
            if (!b.TryGetValue(name, out right)) right = L.T("metrics.none");
            lines.Add(name + " | " + left + " | " + right);
        }
        if (Header(log120, "Route interruption").Length != 0 || Header(log165, "Route interruption").Length != 0)
            lines.Add(L.T("metrics.route.lost"));
        return String.Join(Environment.NewLine, lines);
    }

    internal static bool Comparable(string first, string second) {
        return ComparisonFields.All(key => Header(first, key).Length != 0 && Header(first, key) == Header(second, key)) &&
            Header(first, "Video codec preference") == Header(second, "Video codec preference") &&
            Header(first, "Display mode") == Header(second, "Display mode") &&
            Header(first, "Route interruption").Length == 0 && Header(second, "Route interruption").Length == 0;
    }

    internal static string ForDisplay(string report) {
        var text = Enumerable.Range(0, Labels.Length).Select(n => L.T("metrics.l" + n)).ToArray();
        for (int n = 0; n < Labels.Length; n++) report = report.Replace(Labels[n], text[n]);
        return report.Replace("variance:", L.T("metrics.variance"));
    }

    // One line for the main window: rendered FPS, host processing and network latency of a finished session.
    internal static string Summary(string log) {
        var stats = Parse(log);
        if (stats == null) return "";
        string fps, host, network, size = Header(log, "Stream resolution"), asked = Header(log, "Requested FPS");
        stats.TryGetValue(Labels[2], out fps);
        stats.TryGetValue(Labels[5], out host);
        stats.TryGetValue(Labels[6], out network);
        if (host != null && host.Contains("/")) host = host.Substring(host.LastIndexOf('/') + 1);
        return L.F("metrics.summary", fps ?? "-", host ?? "-", network ?? "-", size, asked);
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
