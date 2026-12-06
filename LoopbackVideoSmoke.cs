using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal static class LoopbackVideoSmoke {
    private const string Api = "https://127.0.0.1:58990";
    private const string Host = "127.0.0.1:58989";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static byte[] certificate;
    private static string authorization;

    private static int Main(string[] args) {
        Process pairing = null;
        IntPtr desktop = IntPtr.Zero;
        try {
            if (args.Length == 3 && args[0] == "--layout") {
                string name = "MayAiLayout_" + Guid.NewGuid().ToString("N");
                desktop = CreateDesktop(name, null, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
                if (desktop == IntPtr.Zero) throw new IOException("Could not create isolated layout desktop.");
                foreach (string role in new[] { "setup", "connect", "transfer", "settings", "devices", "help", "about", "access", "mobile", "display", "report", "session", "session-expanded", "connect-dark", "settings-dark", "transfer-dark" }) {
                    string output = Path.Combine(Path.GetFullPath(args[2]), "preview-" + role + ".png");
                    File.Delete(output);
                    using (var preview = StartInDesktop(Path.GetFullPath(args[1]), "--layout-preview " + role + " \"" + output + "\"", name)) {
                        if (!preview.WaitForExit(15000)) { Stop(preview); throw new IOException("Layout preview timed out."); }
                        if (!File.Exists(output)) throw new IOException("Layout preview failed for " + role + ".");
                    }
                }
                return 0;
            }
            if (args.Length == 3 && args[0] == "--app-smoke") {
                // Starts the real app in the tray on a hidden desktop, checks it stays up, then stops it.
                string name = "MayLinkApp_" + Guid.NewGuid().ToString("N");
                desktop = CreateDesktop(name, null, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
                if (desktop == IntPtr.Zero) throw new IOException("Could not create isolated app desktop.");
                using (var app = StartInDesktop(Path.GetFullPath(args[1]), "--background", name)) {
                    Thread.Sleep(Int32.Parse(args[2]) * 1000);
                    bool alive = !app.HasExited;
                    Stop(app);
                    if (!alive) throw new IOException("The app exited on its own, code " + app.ExitCode + ".");
                }
                Console.WriteLine("PASS: app stayed up in the tray on an isolated desktop.");
                return 0;
            }
            if (args.Length != 1 && args.Length != 2 && args.Length != 5)
                throw new ArgumentException("Provide an isolated test directory, optionally followed by 120/165 FPS, resolution, codec and seconds.");
            var root = Path.GetFullPath(args[0]);
            var client = Path.Combine(root, @"client\Moonlight.exe");
            ReadIdentity(root);
            if (args.Length >= 2) {
                int fps;
                if (!Int32.TryParse(args[1], out fps) || (fps != 120 && fps != 165)) throw new ArgumentException("Test FPS must be 120 or 165.");
                string size = args.Length == 5 ? args[2] : "2560x1600";
                string codec = args.Length == 5 ? args[3] : "auto";
                int seconds = 6;
                if ((size != "2560x1600" && size != "1920x1200") || !new[] { "auto", "HEVC", "H.264" }.Contains(codec) ||
                    (args.Length == 5 && (!Int32.TryParse(args[4], out seconds) || seconds < 6 || seconds > 45)))
                    throw new ArgumentException("Unsupported loopback test parameters.");
                return MeasureStream(root, client, fps, size, codec, seconds);
            }
            object pending;
            if (!Request("/api/pin", null, null).TryGetValue("pairings", out pending) || ((object[])pending).Length != 0)
                throw new IOException("Expected a fresh test host with no pending pairing.");
            var random = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(random);
            string pin = (BitConverter.ToUInt32(random, 0) % 10000).ToString("D4");
            string isolated = "MayAiSmoke_" + Guid.NewGuid().ToString("N");
            desktop = CreateDesktop(isolated, null, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
            if (desktop == IntPtr.Zero) throw new IOException("Could not create isolated desktop: " + Marshal.GetLastWin32Error());
            pairing = StartInDesktop(client, "pair --pin " + pin + " " + Host, isolated);
            string pairId = WaitForPending(pairing);
            string csrf = Convert.ToString(Request("/api/csrf-token", null, null)["csrf_token"]);
            var body = Json.Serialize(new { pairing_id = pairId, pin = pin, name = "MayAi isolated smoke" });
            var approval = Request("/api/pin", body, csrf);
            if (!Object.Equals(approval["status"], true)) throw new IOException("Sunshine did not approve the test pairing.");
            WaitForCertificate(pairing);
            Thread.Sleep(2200);
            Stop(pairing);
            pairing = null;
            string apps = ListApps(client);
            if (!Regex.IsMatch(apps, @"(?im)^\s*(?:\d+\.\s*)?(?:""[^""]*""\s*,\s*)?""?Desktop""?(?:\s*,\s*.*)?\s*$") &&
                !Regex.IsMatch(apps, @"(?im)\bDesktop\b")) throw new IOException("The paired Moonlight client did not list Desktop.");
            Console.WriteLine("PASS: official Moonlight paired by PIN to isolated Sunshine; authenticated app list contains Desktop; no production settings changed.");
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 1;
        } finally {
            Stop(pairing);
            if (desktop != IntPtr.Zero) CloseDesktop(desktop);
        }
    }

    private static void ReadIdentity(string root) {
        string secret = File.ReadAllText(Path.Combine(root, "password.dpapi")).Trim();
        byte[] encrypted = new byte[secret.Length / 2];
        for (int i=0; i<encrypted.Length; i++) encrypted[i] = Convert.ToByte(secret.Substring(2*i,2),16);
        byte[] clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
        try {
            authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("mayai-smoke:" + Encoding.Unicode.GetString(clear)));
        } finally { Array.Clear(clear,0,clear.Length); }
        string pem = File.ReadAllText(Path.Combine(root, @"host\config\credentials\cacert.pem"));
        Match m = Regex.Match(pem, @"-----BEGIN CERTIFICATE-----\s*(.*?)\s*-----END CERTIFICATE-----", RegexOptions.Singleline);
        certificate = Convert.FromBase64String(m.Groups[1].Value);
    }

    private static Dictionary<string,object> Request(string uri, string body, string csrf) {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var web = (HttpWebRequest)WebRequest.Create(Api + uri);
        web.Proxy = null;
        web.AllowAutoRedirect = false;
        web.Timeout = web.ReadWriteTimeout = 3000;
        web.Headers[HttpRequestHeader.Authorization] = authorization;
        web.ServerCertificateValidationCallback = (sender, cert, chain, errors) =>
            cert != null && cert.GetRawCertData().SequenceEqual(certificate);
        if (body != null) {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            web.Method = "POST";
            web.ContentType = "application/json";
            web.Headers["X-CSRF-Token"] = csrf;
            web.ContentLength = bytes.Length;
            using (var stream = web.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
        }
        using (var response = web.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream()))
            return (Dictionary<string,object>)Json.DeserializeObject(reader.ReadToEnd());
    }

    private static string WaitForPending(Process p) {
        for (int n = 0; n < 50; n++) {
            if (p.HasExited) throw new IOException("The isolated Moonlight pairing client exited.");
            var list = Request("/api/pin",null,null)["pairings"] as object[];
            if (list != null && list.Length > 1) throw new IOException("Multiple clients appeared in the isolated test.");
            if (list != null && list.Length == 1) {
                var row = (Dictionary<string,object>)list[0];
                if (!Object.Equals(row["address"],"127.0.0.1") && !Object.Equals(row["address"],"::ffff:127.0.0.1"))
                    throw new IOException("Unexpected non-loopback pairing request.");
                string id=Convert.ToString(row["id"]);
                if (!Regex.IsMatch(id, @"^[a-fA-F0-9]{32}$")) throw new IOException("Invalid pairing request ID.");
                return id;
            }
            Thread.Sleep(250);
        }
        throw new IOException("Moonlight sent no pending pairing request to the loopback host.");
    }

    private static void WaitForCertificate(Process p) {
        for (int n = 0; n < 35; n++) {
            var list = Request("/api/clients/list",null,null)["named_certs"] as object[];
            if (list != null && list.OfType<Dictionary<string,object>>().Any(row => row.ContainsKey("name") && Object.Equals(row["name"], "MayAi isolated smoke"))) return;
            if (p.HasExited) throw new IOException("Pairing exited before Sunshine persisted the isolated client.");
            Thread.Sleep(300);
        }
        throw new IOException("The paired client certificate was not persisted.");
    }

    private static string ListApps(string executable) {
        using (var p = Process.Start(new ProcessStartInfo(executable, "list --csv " + Host) {
            WorkingDirectory = Path.GetDirectoryName(executable), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        })) {
            var match = new ManualResetEventSlim();
            string row = null;
            p.OutputDataReceived += (sender,e) => {
                if (e.Data == null || !Regex.IsMatch(e.Data, @"^""Desktop"",\d+,")) return;
                row = e.Data; match.Set();
            };
            p.ErrorDataReceived += (sender,e) => {};
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            bool observed = match.Wait(14000);
            if (!p.HasExited) { p.Kill(); p.WaitForExit(5000); }
            match.Dispose();
            if (!observed) throw new IOException("The paired client did not return a Desktop app.");
            return row;
        }
    }

    private static int MeasureStream(string root, string executable, int fps, string size, string codec, int seconds) {
        string isolated = "MayAiVideo_" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktop(isolated, null, IntPtr.Zero, 0, 0x01FF, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new IOException("Could not create isolated rendering desktop.");
        Process stream = null;
        string log = Path.Combine(root, @"host\config\sunshine.log");
        int baseline = File.Exists(log) ? ReadLiveLog(log).Length : 0;
        DateTime started = DateTime.UtcNow;
        try {
            stream = StartInDesktop(executable, "stream --resolution " + size + " --fps " + fps +
                " --display-mode windowed --no-frame-pacing --no-vsync --video-decoder auto --bitrate 60000 --video-codec " + codec + " " + Host + " Desktop", isolated);
            string portion = "";
            for (int n = 0; n < 80; n++) {
                string text = ReadLiveLog(log);
                portion = text.Substring(Math.Min(text.Length,baseline));
                if (portion.IndexOf("CLIENT CONNECTED",StringComparison.OrdinalIgnoreCase) >= 0) break;
                if (stream.HasExited) throw new IOException("Loopback renderer exited before a video session started.");
                Thread.Sleep(250);
            }
            if (portion.IndexOf("CLIENT CONNECTED",StringComparison.OrdinalIgnoreCase) < 0)
                throw new IOException("The loopback renderer never joined a streaming session.");
            Console.WriteLine("Loopback: " + size + " | " + fps + " FPS | " + codec + " | 60 Mbps | " + seconds + " seconds.");
            Thread.Sleep(seconds * 1000);
            string csrf = Convert.ToString(Request("/api/csrf-token",null,null)["csrf_token"]);
            Request("/api/apps/close","{}",csrf);
            for (int n=0;n<30;n++) {
                string clientLog = Directory.EnumerateFiles(Path.Combine(root,"client"),"Moonlight-*.log",SearchOption.AllDirectories)
                    .Where(p => File.GetLastWriteTimeUtc(p) >= started.AddSeconds(-1))
                    .OrderByDescending(File.GetLastWriteTimeUtc).Select(ReadLiveLog).FirstOrDefault();
                if (clientLog != null && clientLog.Contains("Global video stats")) {
                    string stats = clientLog.Substring(clientLog.LastIndexOf("Global video stats", StringComparison.Ordinal));
                    foreach(string line in stats.Split('\n'))
                        if (Regex.IsMatch(line, "Incoming frame rate|Decoding frame rate|Rendering frame rate|Frames dropped|Host processing latency|Average network latency|Average decoding time"))
                            Console.WriteLine(line.Trim());
                    return 0;
                }
                Thread.Sleep(200);
            }
            throw new IOException("The isolated renderer did not emit final frame rates.");
        } finally {
            Stop(stream);
            CloseDesktop(desktop);
        }
    }

    private static string ReadLiveLog(string path) {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
    }

    private static void Stop(Process process) {
        if (process == null) return;
        using (process) {
            try { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } }
            catch (InvalidOperationException) { }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo {
        internal int size;
        internal string reserved, desktop, title;
        internal int x, y, width, height, columns, rows, fill, flags;
        internal short show, byteCount;
        internal IntPtr ignored, stdin, stdout, stderr;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo {
        internal IntPtr process, thread;
        internal int pid, tid;
    }
    [DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
    private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, uint flags, uint access, IntPtr attrs);
    [DllImport("user32.dll", SetLastError=true)]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
    private static extern bool CreateProcess(string exe, StringBuilder command, IntPtr p, IntPtr t, bool inherit, uint flags,
        IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    private static Process StartInDesktop(string executable, string args, string desktop) {
        var startup = new StartupInfo { size = Marshal.SizeOf(typeof(StartupInfo)), desktop = @"WinSta0\" + desktop };
        ProcessInfo child;
        if (!CreateProcess(executable, new StringBuilder("\"" + executable + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0,
            IntPtr.Zero, Path.GetDirectoryName(executable), ref startup, out child))
            throw new IOException("Could not start Moonlight on isolated desktop: " + Marshal.GetLastWin32Error());
        try { return Process.GetProcessById(child.pid); }
        finally { CloseHandle(child.process); CloseHandle(child.thread); }
    }
}
