using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;

// Automated checks for the 0.6 features: languages, migration, settings, update check,
// Wake-on-LAN, log export, remote actions and stream arguments. No network, no real desktop.
internal static class FeatureTests {
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    internal static void Run(string root) {
        Languages();
        Migrate(root);
        SettingsFile(root);
        Updates();
        Wake();
        Export(root);
        Actions();
        Stream();
        Disconnect();
        SessionCombos();
    }

    // Ctrl+Alt+1 and Ctrl+Alt+Shift+Q are recognised from raw key events; repeats and key-ups are swallowed.
    private static void SessionCombos() {
        var t = new ComboTracker();
        Check(t.Feed(0x31, false) == ComboTracker.None, "Plain 1 must pass.");
        t.Feed(0x31, true);
        t.Feed(0xA2, false); t.Feed(0xA4, false);
        Check(t.Feed(0x31, false) == ComboTracker.Toggle, "Ctrl+Alt+1 not recognised.");
        Check(t.Feed(0x31, false) == ComboTracker.Swallow, "Key repeat of Ctrl+Alt+1 must be swallowed.");
        Check(t.Feed(0x31, true) == ComboTracker.Swallow, "Key-up of Ctrl+Alt+1 must be swallowed.");
        Check(t.Feed(0x51, false) == ComboTracker.None, "Ctrl+Alt+Q must pass.");
        t.Feed(0x51, true);
        t.Feed(0xA1, false);
        Check(t.Feed(0x51, false) == ComboTracker.Quit, "Ctrl+Alt+Shift+Q not recognised.");
        Check(t.Feed(0x31, false) == ComboTracker.None, "Ctrl+Alt+Shift+1 must pass.");
        Check(t.Feed(0x51, true) == ComboTracker.Swallow, "Key-up of Ctrl+Alt+Shift+Q must be swallowed.");
        t.Feed(0xA2, true); t.Feed(0xA4, true); t.Feed(0xA1, true);
        Check(t.Feed(0x51, false) == ComboTracker.None, "Released modifiers still counted.");
    }

    // "Ngắt phiên" must end the stream process: a window that honours WM_CLOSE exits by itself,
    // a process that ignores it (or has no window) is killed.
    private static void Disconnect() {
        var quiet = new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (var p = System.Diagnostics.Process.Start(quiet)) {
            string how = StreamStop.Stop(p, 500);
            Check(how == "killed" && p.HasExited, "Disconnect did not kill a stream without windows: " + how);
            Check(StreamStop.Stop(p, 500) == "gone", "Disconnect of an ended stream must be a no-op.");
        }
        string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.ShowInTaskbar = $false; $f.Opacity = 0.01; [Windows.Forms.Application]::Run($f)";
        var windowed = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"" + script + "\"") { UseShellExecute = false, CreateNoWindow = true };
        using (var p = System.Diagnostics.Process.Start(windowed)) {
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < until && !p.HasExited && !HasVisibleWindow(p.Id)) System.Threading.Thread.Sleep(100);
            Check(HasVisibleWindow(p.Id), "Test window did not appear.");
            string how = StreamStop.Stop(p, 8000);
            Check(how == "closed" && p.HasExited, "Disconnect did not close a stream window politely: " + how);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    private static bool HasVisibleWindow(int id) { return StreamStop.Windows(id).Any(IsWindowVisible); }

    private static void Languages() {
        var vi = L.Load("vi");
        var en = L.Load("en");
        Check(vi.Count > 150, "Vietnamese language file missing or short (" + vi.Count + ").");
        var missing = vi.Keys.Except(en.Keys).Concat(en.Keys.Except(vi.Keys)).ToList();
        Check(missing.Count == 0, "Language files differ: " + String.Join(", ", missing.Take(10)));
        foreach (var key in vi.Keys) {
            int a = vi[key].Count(c => c == '{'), b = en[key].Count(c => c == '{');
            Check(a == b, "Placeholder count differs for " + key);
        }
        Check(vi["nav.connect"] != en["nav.connect"], "English file is a copy of Vietnamese.");
        L.Use("en");
        Check(L.T("nav.settings") == en["nav.settings"] && L.F("about.version", "1.2.3").Contains("1.2.3"), "English lookup failed.");
        L.Use("vi");
        Check(L.T("no.such.key") == "no.such.key", "Missing key must show the key.");
        Check(L.Parse("a = x\\ny\n# c = d\nb = {app}")["a"] == "x\ny" && L.Parse("b = {app}")["b"] == Brand.Name, "Language parser broke escapes.");
    }

    private static void Migrate(string root) {
        string legacy = Path.Combine(root, "legacy"), target = Path.Combine(root, "new");
        Directory.CreateDirectory(Path.Combine(legacy, "Peers"));
        Directory.CreateDirectory(Path.Combine(legacy, "App"));
        Directory.CreateDirectory(Path.Combine(legacy, "Video", "Moonlight-6.2.0"));
        File.WriteAllText(Path.Combine(legacy, "Peers", "100.70.1.2.dpapi"), "p");
        File.WriteAllText(Path.Combine(legacy, "clipboard-profile.dpapi"), "c");
        File.WriteAllText(Path.Combine(legacy, "video-profile.txt"), "100.70.1.2\nTheo màn máy này\n165\n0\nTự động\nTrue\nTrue\nHEVC\nTrue");
        File.WriteAllText(Path.Combine(legacy, "App", "role.txt"), "host");
        File.WriteAllText(Path.Combine(legacy, "App", "engine-password.dpapi"), "e");
        File.WriteAllText(Path.Combine(legacy, "App", "peer-100.70.1.2.allowed"), "100.70.1.2");
        File.WriteAllText(Path.Combine(legacy, "App", "MayAiRemote.exe"), "old exe");
        File.WriteAllText(Path.Combine(legacy, "Video", "Moonlight-6.2.0", "Moonlight.exe"), "m");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "clipboard-profile.dpapi"), "newer");
        int copied = Migration.Run(legacy, target);
        Check(copied == 6, "Migration copied " + copied + " files, expected 6.");
        Check(File.ReadAllText(Path.Combine(target, "clipboard-profile.dpapi")) == "newer", "Migration overwrote a newer file.");
        Check(File.Exists(Path.Combine(target, "Peers", "100.70.1.2.dpapi")) && File.Exists(Path.Combine(target, "App", "peer-100.70.1.2.allowed")) &&
            File.Exists(Path.Combine(target, "App", "engine-password.dpapi")) && File.Exists(Path.Combine(target, "Video", "Moonlight-6.2.0", "Moonlight.exe")),
            "Pairing, engine credential or video client was not migrated.");
        Check(!File.Exists(Path.Combine(target, "App", "MayAiRemote.exe")), "Old executable must not be copied.");
        Check(File.Exists(Path.Combine(legacy, "App", "MayAiRemote.exe")) && File.Exists(Path.Combine(legacy, "clipboard-profile.dpapi")), "Legacy folder must stay for rollback.");
        Check(Migration.Run(legacy, target) == 0, "Migration ran twice.");
        var settings = new Settings(Path.Combine(target, "settings.txt"));
        Check(settings.Get("target") == "100.70.1.2" && settings.Get("resolution") == "auto" && settings.Get("fps") == "165" &&
            settings.Get("bitrate") == "auto" && settings.Get("codec") == "HEVC" && settings.Flag("typingBridge", false) && settings.Get("mode") == "work",
            "Old video profile was not imported.");
    }

    private static void SettingsFile(string root) {
        string path = Path.Combine(root, "s", "settings.txt");
        var s = new Settings(path);
        s.Set("language", "en"); s.Set("yuv444", true); s.Set("target", "a\nb");
        s.Save();
        var again = new Settings(path);
        Check(again.Get("language") == "en" && again.Flag("yuv444", false) && again.Get("target") == "a b", "Settings did not round-trip.");
        s.Set("language", "vi"); s.Save();
        Check(new Settings(path).Get("language") == "vi" && !File.Exists(path + ".new"), "Settings replace failed.");
    }

    private static void Updates() {
        string json = "{\"tag_name\":\"v0.7.1\",\"name\":\"Mây Link 0.7.1\",\"html_url\":\"https://github.com/" + Brand.Repository + "/releases/tag/v0.7.1\"}";
        var release = UpdateCheck.Parse(json);
        Check(release != null && release.Version == new Version(0, 7, 1) && release.Url.EndsWith("v0.7.1"), "Release JSON not parsed.");
        Check(UpdateCheck.IsNewer(release, "0.6.0") && !UpdateCheck.IsNewer(release, "0.7.1") && !UpdateCheck.IsNewer(release, "1.0.0"), "Version comparison wrong.");
        var foreign = UpdateCheck.Parse("{\"tag_name\":\"0.9\",\"html_url\":\"https://evil.example/x\"}");
        Check(foreign.Url == Brand.Releases && foreign.Version == new Version(0, 9, 0), "Release link outside the repository was accepted.");
        Check(UpdateCheck.Parse("{\"tag_name\":\"latest\"}") == null, "Tag without version accepted.");
    }

    private static void Wake() {
        byte[] packet = WakeOnLan.Packet("AA-BB-CC-DD-EE-0F");
        Check(packet.Length == 102 && packet.Take(6).All(b => b == 0xFF) && packet[6] == 0xAA && packet[101] == 0x0F && packet[96] == 0xAA, "Magic packet wrong.");
        bool rejected = false;
        try { WakeOnLan.Packet("AA-BB"); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "Short MAC accepted.");
        Check(HostInfo.Broadcast(IPAddress.Parse("192.168.1.37"), IPAddress.Parse("255.255.255.0")).ToString() == "192.168.1.255", "Broadcast address wrong.");
        var info = HostInfo.Read("name=PC;mac=AA-BB-CC-DD-EE-FF;broadcast=192.168.1.255");
        Check(info["mac"] == "AA-BB-CC-DD-EE-FF" && info["broadcast"] == "192.168.1.255", "Host info not parsed.");
        Check(HostInfo.Describe().StartsWith("name="), "Host info missing machine name.");
    }

    private static void Export(string root) {
        string data = Path.Combine(root, "export-data");
        Directory.CreateDirectory(Path.Combine(data, "Logs"));
        Directory.CreateDirectory(Path.Combine(data, "Sessions"));
        Directory.CreateDirectory(Path.Combine(data, "App"));
        File.WriteAllText(Path.Combine(data, "Logs", "app-20261206.log"), "log line");
        File.WriteAllText(Path.Combine(data, "Sessions", "s.log"), "session");
        File.WriteAllText(Path.Combine(data, "App", "install-status.txt"), "ok");
        File.WriteAllText(Path.Combine(data, "App", "engine-password.dpapi"), "secret");
        File.WriteAllText(Path.Combine(data, "clipboard-profile.dpapi"), "secret");
        string zip = LogExport.Export(data, Path.Combine(root, "export"), "diag");
        using (var archive = ZipFile.OpenRead(zip)) {
            var names = archive.Entries.Select(e => e.FullName).OrderBy(n => n).ToList();
            Check(names.SequenceEqual(new[] { "App/install-status.txt", "diagnostics.txt", "Logs/app-20261206.log", "Sessions/s.log" }.OrderBy(n => n)), "Log export content: " + String.Join(",", names));
            Check(!names.Any(n => n.EndsWith(".dpapi")), "Log export included secrets.");
        }
    }

    private static void Actions() {
        foreach (string ok in new[] { "taskmgr", "lock", "restart", "cancel-restart", "display 2560x1600@120", "hostinfo name=x;mac=AA-BB-CC-DD-EE-FF" })
            Check(HostActions.Valid(ok), "Valid action rejected: " + ok);
        foreach (string bad in new[] { "cmd /c calc", "display 2560x1600@120; calc", "display -1x1@1", "", "shutdown" })
            Check(!HostActions.Valid(bad), "Unsafe action accepted: " + bad);
    }

    private static void Stream() {
        string a = RemoteWindow.StreamArguments("100.90.20.101", "2560x1600", 120, false, false, "auto", "windowed", "auto", true, true, true);
        Check(a.Contains("--display-mode windowed") && a.Contains("--capture-system-keys fullscreen") && a.Contains("--audio-on-host") &&
            a.Contains("--mute-on-focus-loss") && a.Contains("--yuv444") && !a.Contains("--bitrate"), "Window/audio/4:4:4 arguments wrong: " + a);
        string b = RemoteWindow.StreamArguments("100.90.20.101", "1920x1080", 60, true, false, "40", "bogus");
        Check(b.Contains("--display-mode borderless") && b.Contains("--no-audio-on-host") && b.Contains("--no-yuv444") && b.Contains("--bitrate 40000"), "Default arguments wrong: " + b);
        string log = "Requested FPS: 120\nStream resolution: 2560x1600\nGlobal video stats\nIncoming frame rate from network: 74.2 FPS\nRendering frame rate: 73.9 FPS\nHost processing latency min/max/average: 8.1/40.2/14.2 ms\nAverage network latency: 3 ms (variance: 1 ms)\n";
        string summary = SessionMetrics.Summary(log);
        Check(summary.Contains("73.9 FPS") && summary.Contains("14.2 ms") && summary.Contains("3 ms") && summary.Contains("2560x1600"), "Session summary wrong: " + summary);
    }
}
