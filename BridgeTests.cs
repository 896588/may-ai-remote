using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Automated checks for clipboard transport, typing bridge routing and host injection.
// Loopback only; nothing is typed into the real desktop.
internal static class BridgeTests {
    internal static void Run(string root) {
        try { RunAll(root); }
        catch { if (Directory.Exists(AppLog.Folder)) foreach (string f in Directory.GetFiles(AppLog.Folder)) Console.Error.WriteLine(File.ReadAllText(f)); throw; }
    }

    private static void RunAll(string root) {
        Clipboard(root);
        PasswordPairing(root);
        StalePairing();
        Input();
        Routing();
        Injection();
        Names();
    }

    private static int FreePort() {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    // Pairing password: key derivation and storage, host approval over loopback, wrong password,
    // wrong peer, missing Moonlight request, attempt limit and the "clear" request.
    private static void PasswordPairing(string root) {
        byte[] key = PairingPassword.Derive("mật khẩu ghép 1");
        Check(key.Length == 32 && key.SequenceEqual(PairingPassword.Derive("mật khẩu ghép 1")), "Pairing key is not stable.");
        Check(!key.SequenceEqual(PairingPassword.Derive("mật khẩu ghép 2")), "Different passwords gave the same key.");
        Check(key.SequenceEqual(PairingPassword.Derive("mật khẩu ghép 1".Normalize(NormalizationForm.FormD))), "Composed and decomposed Vietnamese differ.");
        bool shortRejected = false;
        try { PairingPassword.Derive("1234567"); } catch (ArgumentException) { shortRejected = true; }
        Check(shortRejected && !PairingPassword.Acceptable("       x") && PairingPassword.Acceptable("12345678"), "Short password accepted.");
        string folder = Path.Combine(root, "pairing-key");
        Check(PairingPassword.Load(folder) == null && !PairingPassword.IsSet(folder), "Missing password reads as set.");
        PairingPassword.Save("mật khẩu ghép 1", folder);
        PairingPassword.Save("mật khẩu ghép 1", folder); // replace keeps one file
        Check(PairingPassword.Load(folder).SequenceEqual(key), "Saved pairing key did not round-trip.");
        byte[] stored = File.ReadAllBytes(Path.Combine(folder, PairingPassword.FileName));
        Check(Directory.GetFiles(folder).Length == 1 && !Contains(stored, key) && !Contains(stored, Encoding.UTF8.GetBytes("mật khẩu")), "Pairing key stored in clear.");

        DateTime now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var limiter = new PairingLimiter(() => now);
        bool own = true, pending = true;
        var approved = new List<string>();
        var cleared = new List<string>();
        var paired = new List<string>();
        int port = FreePort();
        using (var host = new PairingHost(IPAddress.Loopback, port, key, limiter, _ => true, _ => own,
            address => { lock (cleared) cleared.Add(address); },
            (pin, address) => { if (!pending) throw new TimeoutException(); lock (approved) approved.Add(pin + "@" + address); },
            (address, pin) => { lock (paired) paired.Add(address); })) {
            host.Start();
            Func<byte[], string, Exception> send = (secret, request) => {
                try { PairingClient.Send(IPAddress.Loopback, IPAddress.Loopback, port, secret, request); return null; }
                catch (Exception error) { return error; }
            };
            Check(send(key, "clear") == null && cleared.SequenceEqual(new[] { "127.0.0.1" }), "Clear request not applied.");
            Check(send(key, "pin 4821") == null && approved.SequenceEqual(new[] { "4821@127.0.0.1" }) && paired.Count == 1, "Correct password did not approve the PIN.");

            Exception wrong = send(PairingPassword.Derive("mật khẩu sai 1"), "pin 1111");
            Check(wrong is LinkAuthException && PairingClient.Explain(wrong) == L.T("pair.password.wrong") && approved.Count == 1, "Wrong password not refused clearly.");

            own = false;
            Exception peer = send(key, "pin 2222");
            Check(peer is LinkRefusedException && ((LinkRefusedException)peer).Code == PairingHost.WrongPeer &&
                PairingClient.Explain(peer) == L.T("pair.password.peer") && approved.Count == 1, "Wrong peer not refused.");
            own = true;

            pending = false;
            Exception none = send(key, "pin 3333");
            Check(none is LinkRefusedException && ((LinkRefusedException)none).Code == PairingHost.NoRequest && approved.Count == 1, "Missing Moonlight request not reported.");
            pending = true;
            Exception bad = send(key, "pin 12");
            Check(bad is LinkRefusedException && ((LinkRefusedException)bad).Code == PairingHost.Invalid, "Malformed request accepted.");

            // Correct password resets the counter, so five wrong attempts in a row lock this address.
            for (int n = 0; n < PairingLimiter.PerAddress; n++) Check(send(PairingPassword.Derive("đoán thử " + n + "xx"), "pin 1111") is LinkAuthException, "Guess " + n + " not refused.");
            Exception locked = send(key, "pin 5555");
            Check(locked != null && PairingClient.Explain(locked) == L.T("pair.password.locked") && approved.Count == 1, "Attempt limit did not lock pairing: " + locked);
            now = now.AddMinutes(11);
            Check(send(key, "pin 6666") == null && approved.Count == 2, "Pairing stayed locked after the window.");
        }
        Check(PairingClient.Explain(new IOException("x")) == L.T("pair.password.unreachable"), "Unreachable host message wrong.");
    }

    private static bool Contains(byte[] data, byte[] part) {
        for (int i = 0; i + part.Length <= data.Length; i++) {
            int n = 0;
            while (n < part.Length && data[i + n] == part[n]) n++;
            if (n == part.Length) return true;
        }
        return false;
    }

    // An unfinished request left by a cancelled pairing (Moonlight error 409) is dropped when
    // the same address asks again or after 2 minutes; finished pairings are never listed here.
    private static void StalePairing() {
        string a = new string('a', 32), b = new string('b', 32), c = new string('c', 32);
        var rows = LocalEngine.Rows(new object[] {
            new Dictionary<string, object> { { "id", a }, { "address", "::ffff:100.77.136.63" } },
            new Dictionary<string, object> { { "id", "../bad" }, { "address", "100.77.136.63" } },
            new Dictionary<string, object> { { "address", "100.77.136.64" } }
        });
        Check(rows.Length == 1 && rows[0][0] == a && LocalEngine.SameAddress(rows[0][1], "100.77.136.63") && !LocalEngine.SameAddress(rows[0][1], "100.77.136.6"), "Pending rows parsed wrongly.");
        var sweep = new PendingSweep();
        DateTime t = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Check(sweep.Choose(rows, t).Count == 0, "Fresh request dropped.");
        var again = new[] { rows[0], new[] { b, "100.77.136.63" } };
        var dropped = sweep.Choose(again, t.AddSeconds(30));
        Check(dropped.SequenceEqual(new[] { a }), "Older request from the same address (409) not dropped: " + String.Join(",", dropped));
        var left = new[] { new[] { b, "100.77.136.63" }, new[] { c, "100.70.1.2" } };
        Check(sweep.Choose(left, t.AddSeconds(100)).Count == 0, "Request dropped before 2 minutes.");
        dropped = sweep.Choose(left, t.AddSeconds(30 + 121));
        Check(dropped.SequenceEqual(new[] { b }), "Stale request not dropped after 2 minutes: " + String.Join(",", dropped));
        Check(sweep.Choose(new[] { new[] { c, "100.70.1.2" } }, t.AddSeconds(30 + 122)).Count == 0, "Request c dropped too early.");
        Check(sweep.Choose(new string[0][], t.AddMinutes(10)).Count == 0, "Empty list dropped something.");
    }

    private static void Clipboard(string root) {
        string source = Path.Combine(root, "nguồn");
        string tree = Path.Combine(source, "Thư mục dự án");
        Directory.CreateDirectory(Path.Combine(tree, "thư mục con", "cháu"));
        Directory.CreateDirectory(Path.Combine(tree, "rỗng"));
        File.WriteAllText(Path.Combine(tree, "ghi chú.txt"), "Đường ưu tiên", new UTF8Encoding(false));
        var blob = new byte[3 * 1024 * 1024 + 17];
        new Random(5).NextBytes(blob);
        File.WriteAllBytes(Path.Combine(tree, "thư mục con", "cháu", "dữ liệu.bin"), blob);
        string single = Path.Combine(source, "một tệp.txt");
        File.WriteAllText(single, "xin chào");
        string big = Path.Combine(source, "lớn.bin");
        using (var f = new FileStream(big, FileMode.CreateNew)) f.SetLength(24L * 1024 * 1024);

        var token = ClipboardLink.ParseCode(ClipboardLink.NewCode());
        var received = new ConcurrentQueue<ClipItem>();
        int port = FreePort();
        long receiveDone = 0, receiveTotal = 0;
        using (var host = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.Combine(root, "nhận"), received.Enqueue))
        using (var client = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, root, _ => { })) {
            host.ReceiveProgress = (done, total) => { receiveDone = done; receiveTotal = total; };
            host.Start();
            const string text = "Tiếng Việt có dấu: Đường ưu tiên, ệ ỹ ỗ 😀\r\nDòng hai";
            client.Send(new ClipItem { Text = text });
            ClipItem item;
            Check(received.TryDequeue(out item) && item.Text == text, "Unicode clipboard text changed.");

            var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
            client.Send(new ClipItem { Image = png });
            Check(received.TryDequeue(out item) && item.Image != null && item.Image.SequenceEqual(png), "Clipboard image changed.");

            long lastSent = -1, sentTotal = 0;
            client.Send(new ClipItem { Files = new[] { tree, single } }, (done, total) => { lastSent = done; sentTotal = total; });
            Check(received.TryDequeue(out item) && item.Files.Length == 2, "Folder + file clipboard did not arrive.");
            string folder = item.Files.Single(p => Path.GetFileName(p) == "Thư mục dự án");
            Check(Directory.Exists(Path.Combine(folder, "rỗng")), "Empty folder was lost.");
            Check(File.ReadAllBytes(Path.Combine(folder, "thư mục con", "cháu", "dữ liệu.bin")).SequenceEqual(blob), "Nested file content changed.");
            Check(File.ReadAllText(Path.Combine(folder, "ghi chú.txt")) == "Đường ưu tiên", "Vietnamese file content changed.");
            Check(File.ReadAllText(item.Files.Single(p => p.EndsWith("một tệp.txt"))) == "xin chào", "Single file changed.");
            Check(lastSent == sentTotal && sentTotal == blob.Length + new FileInfo(Path.Combine(tree, "ghi chú.txt")).Length + new FileInfo(single).Length, "Send progress did not reach the total.");
            Check(receiveDone == receiveTotal && receiveTotal == sentTotal, "Receive progress did not reach the total.");
            Check(!Directory.GetDirectories(Path.Combine(root, "nhận")).Any(d => d.EndsWith(".partial")), "Partial receive folder left behind.");

            // A large transfer must not block small clipboard items.
            client.FileBytesPerSecond = 8L * 1024 * 1024;
            var watch = Stopwatch.StartNew();
            var slow = Task.Run(() => client.Send(new ClipItem { Files = new[] { big } }));
            Thread.Sleep(300);
            client.Send(new ClipItem { Text = "nhanh" });
            long textAt = watch.ElapsedMilliseconds;
            slow.Wait(60000);
            long bigAt = watch.ElapsedMilliseconds;
            Check(slow.Status == TaskStatus.RanToCompletion, "Large transfer failed.");
            Check(textAt < bigAt - 500, "Text waited behind a large file (" + textAt + " ms vs " + bigAt + " ms).");
            var order = new List<ClipItem>();
            while (received.TryDequeue(out item)) order.Add(item);
            Check(order.Count == 2 && order[0].Text == "nhanh" && new FileInfo(order[1].Files[0]).Length == 24L * 1024 * 1024, "Concurrent items arrived wrong.");
            Console.WriteLine("Clipboard 24 MiB at 8 MiB/s cap: " + bigAt + " ms; small text during transfer: " + textAt + " ms.");
            client.FileBytesPerSecond = 0;
            watch.Restart();
            client.Send(new ClipItem { Files = new[] { big } });
            Console.WriteLine("Clipboard 24 MiB uncapped on loopback: " + watch.ElapsedMilliseconds + " ms.");
            received.TryDequeue(out item);

            // Directories are rejected by a receiver that only accepts text (enrollment channel).
        }
        using (var textOnly = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.Combine(root, "x"), _ => { }, null, false))
        using (var client = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, root, _ => { })) {
            textOnly.Start();
            bool rejected = false;
            try { client.Send(new ClipItem { Files = new[] { tree } }); } catch (IOException) { rejected = true; }
            Check(rejected && !Directory.Exists(Path.Combine(root, "x")), "Text-only channel accepted files.");
        }
    }

    private static void Input() {
        var token = ClipboardLink.ParseCode(ClipboardLink.NewCode());
        int port = FreePort();
        var frames = new BlockingCollection<InputFrame>();
        using (var host = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.GetTempPath(), _ => { }))
        using (var client = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.GetTempPath(), _ => { })) {
            host.InputReceived = frames.Add;
            host.Start();
            var watch = Stopwatch.StartNew();
            using (var input = client.OpenInput()) {
                long open = watch.ElapsedMilliseconds;
                input.Send(InputFrame.Key(0x41, 0x1E, false, false, false));
                input.Send(InputFrame.Key(0x41, 0x1E, true, false, false));
                input.Send(InputFrame.Key(0x08, 0x0E, false, false, false));
                input.Send(InputFrame.Chars("â"));
                input.Send(InputFrame.Chars("😀"));
                var got = new List<InputFrame>();
                var latency = Stopwatch.StartNew();
                InputFrame f;
                while (got.Count < 5 && frames.TryTake(out f, 3000)) got.Add(f);
                Check(got.Count == 5 && got[0].Vk == 0x41 && !got[0].Up && got[1].Up && got[2].Vk == 0x08 && got[3].Text == "â" && got[4].Text == "😀", "Typing bridge frames arrived out of order or changed.");
                Console.WriteLine("Typing bridge loopback: open " + open + " ms, 5 frames in " + latency.Elapsed.TotalMilliseconds.ToString("0.0") + " ms.");
            }
        }
        // A machine that does not accept typing (no sink) must not deliver frames; a wrong code must fail.
        port = FreePort();
        using (var host = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.GetTempPath(), _ => { }))
        using (var wrong = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, new byte[32], Path.GetTempPath(), _ => { })) {
            host.InputReceived = frames.Add;
            host.Start();
            bool rejected = false;
            try { using (wrong.OpenInput()) { } } catch (IOException) { rejected = true; }
            Check(rejected, "Typing bridge accepted a wrong pairing code.");
        }
        port = FreePort();
        using (var host = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.GetTempPath(), _ => { }))
        using (var client = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.GetTempPath(), _ => { })) {
            host.Start(); // no InputReceived: this machine has not allowed the peer to control it
            bool refused = false;
            try { using (client.OpenInput()) { } } catch (IOException) { refused = true; }
            Check(refused, "Typing bridge opened on a machine that does not accept typing.");
        }
    }

    // Fake Telex input method downstream of our hook: swallows the second key of aa/dd/ee and
    // injects Backspace + Unicode, like EVKey/UniKey.
    private sealed class FakeTelex {
        private char last;
        internal readonly List<KeyEvent> Injected = new List<KeyEvent>();
        internal bool Process(KeyEvent e) {
            if (e.Up) return false;
            char c = (char)e.Vk;
            string output = null;
            if (last == 'A' && c == 'A') output = "â";
            if (last == 'D' && c == 'D') output = "đ";
            if (last == 'E' && c == 'E') output = "ê";
            last = output == null ? c : '\0';
            if (output == null) return false;
            Injected.Add(new KeyEvent { Vk = KeyRouter.VkBack, Scan = 0x0E, Injected = true });
            Injected.Add(new KeyEvent { Vk = KeyRouter.VkBack, Scan = 0x0E, Injected = true, Up = true });
            foreach (char u in output) {
                Injected.Add(new KeyEvent { Vk = KeyRouter.VkPacket, Scan = u, Injected = true });
                Injected.Add(new KeyEvent { Vk = KeyRouter.VkPacket, Scan = u, Injected = true, Up = true });
            }
            return true;
        }
    }

    // Plays frames into a text buffer the way the host would see them.
    private static string Host(IEnumerable<InputFrame> frames) {
        var text = new StringBuilder();
        foreach (var f in frames) {
            if (f.Kind == InputFrame.TextKind) text.Append(f.Text);
            else if (!f.Up && f.Vk == KeyRouter.VkBack) { if (text.Length > 0) text.Length--; }
            else if (!f.Up && f.Vk == 0x20) text.Append(' ');
            else if (!f.Up && f.Vk >= 0x41 && f.Vk <= 0x5A) text.Append(f.Shift ? (char)f.Vk : char.ToLowerInvariant((char)f.Vk));
        }
        return text.ToString();
    }

    private static List<InputFrame> Type(KeyRouter router, FakeTelex ime, string keys, bool active, List<bool> passed) {
        var frames = new List<InputFrame>();
        foreach (char k in keys) {
            foreach (bool up in new[] { false, true }) {
                var e = new KeyEvent { Vk = (ushort)k, Scan = 1, Up = up, Shift = false };
                bool swallowed = router.Route(e, active, () => ime.Process(e), frames.Add);
                if (!up) passed.Add(!swallowed && !ime.Injected.Any());
                var pending = ime.Injected.ToList();
                ime.Injected.Clear();
                foreach (var injected in pending) router.Route(injected, active, () => false, frames.Add);
            }
        }
        return frames;
    }

    private static void Routing() {
        var router = new KeyRouter();
        var passed = new List<bool>();
        var frames = Type(router, new FakeTelex(), "TIEENG VIEET DDAA", true, passed);
        Check(Host(frames) == "tiêng viêt đâ", "Bridge produced \"" + Host(frames) + "\" for Telex input.");
        Check(passed.All(p => !p), "A typing key leaked to the stream window while the bridge was active.");

        // Bridge inactive: everything goes to the stream window untouched.
        passed.Clear();
        frames = Type(new KeyRouter(), new FakeTelex(), "AB", false, passed);
        Check(frames.Count == 0 && passed.All(p => p), "Inactive bridge intercepted keys.");

        // Shortcuts and modifiers stay on the stream path.
        router = new KeyRouter();
        frames = new List<InputFrame>();
        Check(!router.Route(new KeyEvent { Vk = 0xA2, Scan = 0x1D }, true, () => false, frames.Add), "Ctrl was intercepted.");
        Check(!router.Route(new KeyEvent { Vk = 0x43, Scan = 0x2E, Shortcut = true }, true, () => false, frames.Add), "Ctrl+C was intercepted.");
        Check(!router.Route(new KeyEvent { Vk = 0x09, Scan = 0x0F, Shortcut = true }, true, () => false, frames.Add), "Alt+Tab was intercepted.");
        Check(frames.Count == 0, "Shortcut produced bridge frames.");

        // A key pressed through the bridge is released through the bridge even if the window lost focus.
        Check(router.Route(new KeyEvent { Vk = 0x41, Scan = 0x1E }, true, () => false, frames.Add), "Plain key not bridged.");
        Check(router.Route(new KeyEvent { Vk = 0x41, Scan = 0x1E, Up = true }, false, () => false, frames.Add), "Bridged key-up leaked.");
        Check(frames.Count == 2 && frames[1].Up, "Bridged key-up missing.");

        // Physical Backspace and Enter after text stay in order on the bridge.
        frames.Clear();
        router.Route(new KeyEvent { Vk = 0x08, Scan = 0x0E }, true, () => false, frames.Add);
        router.Route(new KeyEvent { Vk = 0x0D, Scan = 0x1C }, true, () => false, frames.Add);
        Check(frames.Count == 2 && frames[0].Vk == 0x08 && frames[1].Vk == 0x0D, "Backspace/Enter not ordered on the bridge.");
    }

    private static void Injection() {
        int size = Marshal.SizeOf(typeof(HostInjector.Input));
        Check(size == (IntPtr.Size == 8 ? 40 : 28), "INPUT structure has the wrong size: " + size);
        var text = HostInjector.Build(InputFrame.Chars("ệ😀"), false);
        Check(text.Length == 6 && text[0].Data.Keyboard.Scan == 'ệ' && text[0].Data.Keyboard.Flags == 4 && text[1].Data.Keyboard.Flags == 6, "Unicode injection is wrong.");
        Check(text[2].Data.Keyboard.Scan == "😀"[0] && text[4].Data.Keyboard.Scan == "😀"[1], "Surrogate pair injection is wrong.");
        var plain = HostInjector.Build(InputFrame.Key(0x41, 0x1E, false, false, false), false);
        Check(plain.Length == 1 && plain[0].Data.Keyboard.Vk == 0x41 && plain[0].Data.Keyboard.Extra == HostInjector.Tag, "Key injection is wrong.");
        var shifted = HostInjector.Build(InputFrame.Key(0x41, 0x1E, false, false, true), false);
        Check(shifted.Length == 3 && shifted[0].Data.Keyboard.Vk == 0xA0 && shifted[2].Data.Keyboard.Flags == 2, "Shift was not restored around a late Shift.");
        var extended = HostInjector.Build(InputFrame.Key(0x25, 0x4B, true, true, false), false);
        Check(extended.Length == 1 && extended[0].Data.Keyboard.Flags == 3, "Extended key-up flags are wrong.");
    }

    private static void Names() {
        foreach (string bad in new[] { "..", ".", "CON", "con.txt", "LPT1", "a.", "a ", "x\\y", "x:y", "" })
            Check(!ClipboardLink.ValidName(bad), "Accepted unsafe file name: " + bad);
        foreach (string good in new[] { "ghi chú.txt", "Thư mục", "a.b.c", "CONSOLE.txt" })
            Check(ClipboardLink.ValidName(good), "Rejected valid file name: " + good);
    }
}
