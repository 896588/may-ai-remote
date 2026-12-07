using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal sealed class ClipItem {
    internal string Text;
    internal string[] Files;      // files and/or folders
    internal byte[] Image;        // PNG
    internal string Action;       // remote action, see HostActions
    internal IPAddress From;      // set by the receiver: the sender's address
}

// The other side checked the password and refused; Code is the receiver's reason (2..255).
internal sealed class LinkRefusedException : IOException {
    internal readonly byte Code;
    internal LinkRefusedException(byte code, string message = null) : base(message ?? ("Refused (" + code + ").")) { Code = code; }
}

// The handshake MAC did not match: wrong pairing code or password.
internal sealed class LinkAuthException : IOException {
    internal LinkAuthException(string message) : base(message) { }
}

// One keyboard event for the Unicode typing bridge.
internal struct InputFrame {
    internal const byte TextKind = 1, KeyKind = 2;
    internal byte Kind;
    internal string Text;
    internal ushort Vk, Scan;
    internal bool Up, Extended, Shift;

    internal static InputFrame Chars(string text) { return new InputFrame { Kind = TextKind, Text = text }; }
    internal static InputFrame Key(ushort vk, ushort scan, bool up, bool extended, bool shift) {
        return new InputFrame { Kind = KeyKind, Vk = vk, Scan = scan, Up = up, Extended = extended, Shift = shift };
    }
}

// Authenticated channel between the two paired machines over Tailscale:
// clipboard text/image/files, session actions and the typing bridge stream.
internal sealed class ClipboardLink : IDisposable {
    internal const int Port = 21421;
    internal const long MaxTotal = 16L * 1024 * 1024 * 1024;
    internal const int MaxEntries = 50000;
    internal const int MaxText = 16 * 1024 * 1024;
    internal const int MaxImage = 64 * 1024 * 1024;
    private const int MaxNameBytes = 1024;
    private const int MaxDepth = 64;
    private const int MaxReceivedPath = 240;
    private const int MaxInputText = 256;
    private const int MaxConnections = 4;
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly byte[] ClipProtocol = Encoding.ASCII.GetBytes("MAI-CLIP-3");
    private static readonly byte[] PairProtocol = Encoding.ASCII.GetBytes("MAI-PAIR-1");
    private byte[] Protocol = ClipProtocol;
    // Pairing mode: the connecting side proves the password first, so a stranger who
    // connects learns nothing about it; the receiver may serve any address AcceptPeer admits.
    private bool callerProvesFirst;
    private const byte KindText = 1, KindFiles = 2, KindAction = 3, KindImage = 4, KindInput = 5;
    private const int MaxAction = 1024;
    private readonly IPAddress local, peer;
    private readonly int port;
    private readonly byte[] token;
    private readonly string receiveRoot;
    private readonly Action<ClipItem> receive;
    private readonly Func<bool> directPath;
    private readonly bool receiveFiles;
    private readonly TcpListener listener;
    private readonly SemaphoreSlim slots = new SemaphoreSlim(MaxConnections);
    private volatile bool stopped;

    // Bytes per second for file transfers, 0 = unlimited. Keeps room for the video stream.
    internal long FileBytesPerSecond = 12L * 1024 * 1024;
    // Called on a worker thread with (bytes done, bytes total) while files are received.
    internal Action<long, long> ReceiveProgress;
    // Set on the controlled machine to accept the typing bridge; null rejects it.
    internal Action<InputFrame> InputReceived;
    // Receiver only, pairing mode: admits a connecting address (null = only the fixed peer).
    internal Func<IPAddress, bool> AcceptPeer;
    // Receiver only: called when a connection fails the handshake (wrong password, dropped).
    internal Action<IPAddress> HelloFailed;

    internal ClipboardLink(IPAddress local, IPAddress peer, int port, byte[] token, string receiveRoot, Action<ClipItem> receive, Func<bool> directPath = null, bool receiveFiles = true) {
        if (token == null || token.Length != 32) throw new ArgumentException(L.T("err.code"));
        this.local = local; this.peer = peer; this.port = port;
        this.token = (byte[])token.Clone();
        this.receiveRoot = receiveRoot; this.receive = receive;
        this.directPath = directPath;
        this.receiveFiles = receiveFiles;
        listener = new TcpListener(local, port);
    }

    // Channel for the pairing-password request. Text only; peer may be IPAddress.Any on the receiver.
    internal static ClipboardLink ForPairing(IPAddress local, IPAddress peer, int port, byte[] key, Action<ClipItem> receive) {
        var link = new ClipboardLink(local, peer, port, key, Path.GetTempPath(), receive, null, false);
        link.Protocol = PairProtocol;
        link.callerProvesFirst = true;
        return link;
    }

    internal static bool IsTailnet(IPAddress addr) {
        byte[] b = addr.GetAddressBytes();
        return b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }
    internal static IPAddress FindLocal() {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                (n.Name.IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 n.Description.IndexOf("Tailscale", StringComparison.OrdinalIgnoreCase) >= 0))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address).FirstOrDefault(IsTailnet);
    }
    internal static string NewCode() {
        byte[] code = new byte[32];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(code);
        return BitConverter.ToString(code).Replace("-", "");
    }
    internal static byte[] ParseCode(string s) {
        s = s.Trim();
        if (s.Length != 64 || !s.All(Uri.IsHexDigit)) throw new ArgumentException(L.T("err.code"));
        var bytes = new byte[32];
        for (int n = 0; n < bytes.Length; n++) bytes[n] = Convert.ToByte(s.Substring(n * 2, 2), 16);
        return bytes;
    }

    internal void Start() {
        listener.Start(8);
        Task.Run((Action)Listen);
    }
    public void Dispose() {
        stopped = true;
        listener.Stop();
    }

    private void Listen() {
        while (!stopped) {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch (SocketException) { if (stopped) return; continue; }
            catch (ObjectDisposedException) { return; }
            catch (InvalidOperationException) { return; }
            Task.Run(() => {
                if (!slots.Wait(15000)) { client.Close(); return; }
                try { Handle(client); }
                catch (Exception error) {
                    if (error is IOException || error is SocketException || error is ObjectDisposedException)
                        AppLog.Write("Clipboard connection from " + peer + " ended: " + error.Message);
                    else AppLog.Write("Clipboard connection failed: " + error);
                } finally {
                    client.Close();
                    slots.Release();
                }
            });
        }
    }

    private void Handle(TcpClient client) {
        var remote = (IPEndPoint)client.Client.RemoteEndPoint;
        var admit = AcceptPeer;
        if (admit != null ? !admit(remote.Address) : !peer.Equals(remote.Address)) {
            if (admit != null) EndQuietly(client); // caller sees a clean close ("try later"), not a reset
            return;
        }
        if (directPath != null && !directPath()) return;
        Configure(client);
        using (NetworkStream stream = client.GetStream())
        using (var reader = new BinaryReader(stream, Utf8, true))
        using (var writer = new BinaryWriter(stream, Utf8, true)) {
            try { ReceiveHello(reader, writer); }
            catch { var failed = HelloFailed; if (failed != null) failed(remote.Address); throw; }
            byte kind = reader.ReadByte();
            if (kind == KindInput) { ReadInput(client, reader, writer); return; }
            ClipItem item = ReadItem(kind, reader);
            item.From = remote.Address;
            if (stopped) return;
            try { receive(item); }
            catch (LinkRefusedException refused) {
                AppLog.Write("Request from " + remote.Address + " refused: " + refused.Message);
                writer.Write(refused.Code < 2 ? (byte)2 : refused.Code);
                writer.Flush();
                return;
            }
            catch (Exception error) {
                if (item.Files != null) TryDeleteReceipt(item.Files);
                if (error is IOException) throw;
                throw new IOException(L.T("err.link.apply"), error);
            }
            writer.Write((byte)1);
            writer.Flush();
        }
    }

    internal void Send(ClipItem item, Action<long, long> progress = null) {
        using (var client = Connect()) {
            using (NetworkStream stream = client.GetStream())
            using (var reader = new BinaryReader(stream, Utf8, true))
            using (var writer = new BinaryWriter(stream, Utf8, true)) {
                SendHello(reader, writer);
                WriteItem(writer, item, progress);
                writer.Flush();
                byte answer = reader.ReadByte();
                if (answer >= 2) throw new LinkRefusedException(answer);
                if (answer != 1) throw new IOException(L.T("err.link.ack"));
            }
        }
    }

    // Opens the persistent typing-bridge stream. The caller owns the result.
    internal InputSender OpenInput() {
        var client = Connect();
        try {
            client.ReceiveTimeout = 0;
            var stream = client.GetStream();
            var reader = new BinaryReader(stream, Utf8, true);
            var writer = new BinaryWriter(stream, Utf8, true);
            SendHello(reader, writer);
            writer.Write(KindInput);
            writer.Flush();
            client.ReceiveTimeout = 5000;
            if (reader.ReadByte() != 1) throw new IOException(L.T("err.typing.refused"));
            client.ReceiveTimeout = 0;
            return new InputSender(client, writer);
        } catch { client.Close(); throw; }
    }

    private TcpClient Connect() {
        if (stopped) throw new IOException(L.T("err.link.closed"));
        if (directPath != null && !directPath()) throw new IOException(L.T("err.link.direct"));
        var client = new TcpClient(new IPEndPoint(local, 0));
        try {
            Configure(client);
            if (!client.ConnectAsync(peer, port).Wait(5000)) throw new IOException(L.T("err.link.connect"));
            return client;
        } catch (AggregateException error) {
            client.Close();
            throw new IOException(L.T("err.link.connect"), error.GetBaseException());
        } catch { client.Close(); throw; }
    }

    // Reads the caller's opening bytes, then closes our side so the caller reads end-of-stream.
    private void EndQuietly(TcpClient client) {
        try {
            Configure(client);
            client.ReceiveTimeout = 3000;
            var stream = client.GetStream();
            var opening = new byte[Protocol.Length + 32];
            for (int read = 0, n; read < opening.Length && (n = stream.Read(opening, read, opening.Length - read)) > 0; ) read += n;
            client.Client.Shutdown(SocketShutdown.Send);
        } catch (IOException) { } catch (SocketException) { } catch (ObjectDisposedException) { }
    }

    private static void Configure(TcpClient client) {
        client.NoDelay = true;
        client.ReceiveTimeout = 30000;
        client.SendTimeout = 30000;
    }
    private void ReceiveHello(BinaryReader r, BinaryWriter w) {
        if (!Equal(ReadBytes(r, Protocol.Length), Protocol)) throw new IOException("Protocol mismatch.");
        byte[] sender = ReadBytes(r, 32), receiver = Nonce();
        if (callerProvesFirst) {
            w.Write(receiver); w.Flush();
            if (!Equal(ReadBytes(r, 32), Mac(0x53, sender, receiver))) {
                w.Write(new byte[32]); w.Flush(); // tells the caller "wrong password" without revealing anything
                throw new LinkAuthException("Wrong pairing password.");
            }
            w.Write(Mac(0x52, sender, receiver)); w.Flush();
            return;
        }
        w.Write(receiver); w.Write(Mac(0x52, sender, receiver)); w.Flush();
        if (!Equal(ReadBytes(r, 32), Mac(0x53, sender, receiver))) throw new LinkAuthException("Wrong pairing code.");
    }
    private void SendHello(BinaryReader r, BinaryWriter w) {
        byte[] sender = Nonce();
        w.Write(Protocol); w.Write(sender); w.Flush();
        byte[] receiver = ReadBytes(r, 32);
        if (callerProvesFirst) {
            w.Write(Mac(0x53, sender, receiver)); w.Flush();
            if (!Equal(ReadBytes(r, 32), Mac(0x52, sender, receiver))) throw new LinkAuthException(L.T("pair.password.wrong"));
            return;
        }
        if (!Equal(ReadBytes(r, 32), Mac(0x52, sender, receiver))) throw new LinkAuthException(L.T("err.link.code"));
        w.Write(Mac(0x53, sender, receiver)); w.Flush();
    }
    private byte[] Mac(byte role, byte[] a, byte[] b) {
        using (var hmac = new HMACSHA256(token)) return hmac.ComputeHash(Protocol.Concat(new[] { role }).Concat(a).Concat(b).ToArray());
    }
    private static byte[] Nonce() {
        var b = new byte[32];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
        return b;
    }
    private static bool Equal(byte[] a, byte[] b) {
        if (a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }
    private static byte[] ReadBytes(BinaryReader r, int length) {
        byte[] data = r.ReadBytes(length);
        if (data.Length != length) throw new EndOfStreamException();
        return data;
    }
    private static string ReadString(BinaryReader r, int max) {
        int length = r.ReadInt32();
        if (length < 0 || length > max) throw new IOException("Data over limit.");
        return Utf8.GetString(ReadBytes(r, length));
    }
    private static void WriteString(BinaryWriter w, string value, int max) {
        byte[] data = Utf8.GetBytes(value);
        if (data.Length > max) throw new IOException("Data over limit.");
        w.Write(data.Length); w.Write(data);
    }

    // ---- typing bridge ----

    private void ReadInput(TcpClient client, BinaryReader r, BinaryWriter w) {
        var sink = InputReceived;
        w.Write((byte)(sink == null ? 0 : 1));
        w.Flush();
        if (sink == null) throw new IOException("Typing bridge not accepted on this machine.");
        client.ReceiveTimeout = 0;
        while (!stopped) {
            int op;
            try { op = r.ReadByte(); } catch (EndOfStreamException) { return; }
            if (op == 0) continue; // keep-alive
            if (op == InputFrame.TextKind) {
                int length = r.ReadUInt16();
                if (length == 0 || length > MaxInputText) throw new IOException("Invalid typing frame.");
                byte[] raw = ReadBytes(r, length * 2);
                sink(InputFrame.Chars(Encoding.Unicode.GetString(raw)));
            } else if (op == InputFrame.KeyKind) {
                ushort vk = r.ReadUInt16(), scan = r.ReadUInt16();
                byte flags = r.ReadByte();
                if (vk == 0 || vk > 0xFE || (flags & ~7) != 0) throw new IOException("Invalid typing frame.");
                sink(InputFrame.Key(vk, scan, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0));
            } else throw new IOException("Invalid typing frame.");
        }
    }

    internal static void WriteInput(BinaryWriter w, InputFrame frame) {
        if (frame.Kind == InputFrame.TextKind) {
            string text = frame.Text ?? "";
            for (int start = 0; start < text.Length; start += MaxInputText) {
                string part = text.Substring(start, Math.Min(MaxInputText, text.Length - start));
                w.Write(InputFrame.TextKind);
                w.Write((ushort)part.Length);
                w.Write(Encoding.Unicode.GetBytes(part));
            }
        } else if (frame.Kind == InputFrame.KeyKind) {
            w.Write(InputFrame.KeyKind);
            w.Write(frame.Vk); w.Write(frame.Scan);
            w.Write((byte)((frame.Up ? 1 : 0) | (frame.Extended ? 2 : 0) | (frame.Shift ? 4 : 0)));
        } else {
            w.Write((byte)0);
        }
    }

    // ---- clipboard items ----

    internal sealed class Entry { internal string Source, Relative; internal bool Directory; internal long Length; }

    // Expands the copied files/folders into an ordered list with relative names.
    internal static List<Entry> Expand(string[] paths, out long total, out int skipped) {
        var list = new List<Entry>();
        total = 0; skipped = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in paths) {
            string path = raw.TrimEnd('\\', '/');
            var attributes = File.GetAttributes(path);
            string name = Path.GetFileName(path);
            if (String.IsNullOrEmpty(name)) throw new IOException(L.T("err.files.drive"));
            if (!names.Add(name)) throw new IOException(L.F("err.files.duplicate", name));
            if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped++; continue; }
            if ((attributes & FileAttributes.Directory) != 0) AddFolder(list, path, name, 1, ref total, ref skipped);
            else AddFile(list, path, name, ref total);
        }
        if (list.Count == 0) throw new IOException(L.T("err.files.none"));
        return list;
    }
    private static void CheckName(string relative) {
        string name = relative.Substring(relative.LastIndexOf('/') + 1);
        if (!ValidName(name)) throw new IOException(L.F("err.files.name", relative.Replace('/', Path.DirectorySeparatorChar)));
    }
    private static void AddFile(List<Entry> list, string path, string relative, ref long total) {
        CheckName(relative);
        var info = new FileInfo(path);
        total += info.Length;
        list.Add(new Entry { Source = path, Relative = relative, Length = info.Length });
        Limit(list, total);
    }
    private static void AddFolder(List<Entry> list, string path, string relative, int depth, ref long total, ref int skipped) {
        if (depth > MaxDepth) throw new IOException(L.T("err.files.depth"));
        CheckName(relative);
        list.Add(new Entry { Source = path, Relative = relative, Directory = true });
        Limit(list, total);
        var folder = new DirectoryInfo(path);
        foreach (var child in folder.EnumerateFileSystemInfos().OrderBy(c => c.Name, StringComparer.Ordinal)) {
            if ((child.Attributes & FileAttributes.ReparsePoint) != 0) { skipped++; continue; }
            string childRelative = relative + "/" + child.Name;
            if ((child.Attributes & FileAttributes.Directory) != 0) AddFolder(list, child.FullName, childRelative, depth + 1, ref total, ref skipped);
            else AddFile(list, child.FullName, childRelative, ref total);
        }
    }
    private static void Limit(List<Entry> list, long total) {
        if (list.Count > MaxEntries) throw new IOException(L.F("err.files.count", MaxEntries));
        if (total > MaxTotal) throw new IOException(L.F("err.files.size", MaxTotal >> 30));
    }

    private void WriteItem(BinaryWriter w, ClipItem item, Action<long, long> progress) {
        if (item.Action != null) { w.Write(KindAction); WriteString(w, item.Action, MaxAction); return; }
        if (item.Image != null) {
            if (item.Image.Length == 0 || item.Image.Length > MaxImage) throw new IOException(L.T("err.image.size"));
            w.Write(KindImage); w.Write(item.Image.Length); w.Write(item.Image);
            return;
        }
        if (item.Files == null) {
            w.Write(KindText);
            WriteString(w, item.Text ?? "", MaxText);
            return;
        }
        long total; int skipped;
        var entries = Expand(item.Files, out total, out skipped);
        w.Write(KindFiles); w.Write(entries.Count); w.Write(total);
        var pace = Stopwatch.StartNew();
        long sent = 0, reported = -1;
        foreach (Entry entry in entries) {
            WriteString(w, entry.Relative, MaxNameBytes * 4);
            w.Write(entry.Directory);
            if (entry.Directory) continue;
            using (var input = new FileStream(entry.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan)) {
                if (input.Length != entry.Length) throw new IOException(L.F("err.files.changed", entry.Relative));
                w.Write(entry.Length);
                CopyExactly(input, w.BaseStream, entry.Length, bytes => {
                    sent += bytes;
                    long rate = FileBytesPerSecond;
                    if (rate > 0) {
                        long ahead = (sent * 1000 / rate) - pace.ElapsedMilliseconds;
                        if (ahead > 3) Thread.Sleep((int)Math.Min(ahead, 100));
                    }
                    if (progress != null && (sent - reported >= (1 << 20) || sent == total)) { reported = sent; progress(sent, total); }
                });
            }
        }
        if (progress != null) progress(total, total);
    }

    private ClipItem ReadItem(byte kind, BinaryReader r) {
        if (kind == KindText) return new ClipItem { Text = ReadString(r, MaxText) };
        if (!receiveFiles) throw new IOException("Invalid packet.");
        if (kind == KindAction) return new ClipItem { Action = ReadString(r, MaxAction) };
        if (kind == KindImage) {
            int length = r.ReadInt32();
            if (length <= 0 || length > MaxImage) throw new IOException("Image over limit.");
            return new ClipItem { Image = ReadBytes(r, length) };
        }
        if (kind != KindFiles) throw new IOException("Invalid packet.");
        int count = r.ReadInt32();
        long announced = r.ReadInt64();
        if (count < 1 || count > MaxEntries || announced < 0 || announced > MaxTotal) throw new IOException("Invalid packet.");
        Directory.CreateDirectory(receiveRoot);
        long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(receiveRoot))).AvailableFreeSpace;
        if (free - announced < 512L * 1024 * 1024) throw new IOException(L.T("err.files.space"));
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        string partial = Path.Combine(receiveRoot, stamp + ".partial");
        string receipt = Path.Combine(receiveRoot, stamp);
        Directory.CreateDirectory(partial);
        var top = new List<string>();
        long total = 0, reported = -1;
        var progress = ReceiveProgress;
        try {
            for (int i = 0; i < count; i++) {
                string relative = ReadString(r, MaxNameBytes * 4);
                string[] parts = relative.Split('/');
                if (parts.Length > MaxDepth + 1 || parts.Any(p => !ValidName(p))) throw new IOException("Invalid file name.");
                string destination = Path.Combine(partial, Path.Combine(parts));
                if (Path.Combine(receipt, Path.Combine(parts)).Length > MaxReceivedPath) throw new IOException(L.F("err.files.long", relative));
                string parent = Path.GetDirectoryName(destination);
                if (parts.Length > 1 && !Directory.Exists(parent)) throw new IOException("Invalid folder order.");
                if (parts.Length == 1) top.Add(parts[0]);
                bool folder = r.ReadBoolean();
                if (folder) {
                    if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Duplicate file name.");
                    Directory.CreateDirectory(destination);
                    continue;
                }
                long length = r.ReadInt64();
                if (length < 0 || length > announced - total) throw new IOException("File larger than announced.");
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                    CopyExactly(r.BaseStream, output, length, bytes => {
                        total += bytes;
                        if (progress != null && total - reported >= (4 << 20)) { reported = total; progress(total, announced); }
                    });
            }
            if (total != announced) throw new IOException("File data missing.");
            Directory.Move(partial, receipt);
            if (progress != null) progress(announced, announced);
            return new ClipItem { Files = top.Select(name => Path.Combine(receipt, name)).ToArray() };
        } catch {
            TryDelete(partial);
            throw;
        }
    }

    internal static bool ValidName(string name) {
        if (String.IsNullOrEmpty(name) || name.Length > 240 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name == "." || name == ".." || name.EndsWith(".") || name.EndsWith(" ")) return false;
        string stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        bool reserved = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && (char.IsDigit(stem[3]) || "¹²³".Contains(stem[3])));
        return !reserved;
    }

    private void TryDeleteReceipt(string[] files) {
        string receipt = files.Length == 0 ? null : Path.GetDirectoryName(files[0]);
        if (receipt != null && Path.GetFullPath(receipt).StartsWith(Path.GetFullPath(receiveRoot), StringComparison.OrdinalIgnoreCase)) TryDelete(receipt);
    }
    private static void TryDelete(string folder) {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void CopyExactly(Stream input, Stream output, long remaining, Action<int> pace = null) {
        byte[] buffer = new byte[1 << 16];
        while (remaining > 0) {
            int count = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (count == 0) throw new EndOfStreamException();
            output.Write(buffer, 0, count);
            if (pace != null) pace(count);
            remaining -= count;
        }
    }
}

// Persistent, ordered writer for the typing bridge. Thread-safe.
internal sealed class InputSender : IDisposable {
    private readonly TcpClient client;
    private readonly BinaryWriter writer;
    private readonly object gate = new object();
    private bool closed;

    internal InputSender(TcpClient client, BinaryWriter writer) { this.client = client; this.writer = writer; }

    internal bool Closed { get { lock (gate) return closed; } }

    internal void Send(InputFrame frame) {
        lock (gate) {
            if (closed) throw new IOException(L.T("err.typing.closed"));
            try {
                ClipboardLink.WriteInput(writer, frame);
                writer.Flush();
            } catch {
                closed = true;
                client.Close();
                throw;
            }
        }
    }

    public void Dispose() {
        lock (gate) {
            closed = true;
            client.Close();
        }
    }
}
