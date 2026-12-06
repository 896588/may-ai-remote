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
    internal string[] Files;
    internal bool OpenTaskManager;
}

internal sealed class ClipboardLink : IDisposable {
    internal const int Port = 21421;
    internal const long MaxTotal = 128L * 1024 * 1024;
    private const int MaxText = 1024 * 1024;
    private const int MaxFiles = 16;
    private const int MaxNameBytes = 1024;
    private const long FileBytesPerSecond = 8L * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly byte[] Protocol = Encoding.ASCII.GetBytes("MAI-CLIP-2");
    private readonly IPAddress local, peer;
    private readonly int port;
    private readonly byte[] token;
    private readonly string receiveRoot;
    private readonly Action<ClipItem> receive;
    private readonly Func<bool> directPath;
    private readonly bool receiveFiles;
    private readonly TcpListener listener;
    private volatile bool stopped;

    internal ClipboardLink(IPAddress local, IPAddress peer, int port, byte[] token, string receiveRoot, Action<ClipItem> receive, Func<bool> directPath = null, bool receiveFiles = true) {
        if (token == null || token.Length != 32) throw new ArgumentException("Mã ghép phải có 64 ký tự hex.");
        this.local = local; this.peer = peer; this.port = port;
        this.token = (byte[])token.Clone();
        this.receiveRoot = receiveRoot; this.receive = receive;
        this.directPath = directPath;
        this.receiveFiles = receiveFiles;
        listener = new TcpListener(local, port);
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
        if (s.Length != 64 || !s.All(Uri.IsHexDigit)) throw new ArgumentException("Mã ghép phải có 64 ký tự hex.");
        var bytes = new byte[32];
        for (int n = 0; n < bytes.Length; n++) bytes[n] = Convert.ToByte(s.Substring(n * 2, 2), 16);
        return bytes;
    }

    internal void Start() {
        listener.Start(2);
        Task.Run((Action)Listen);
    }
    public void Dispose() {
        stopped = true;
        listener.Stop();
    }
    private void Listen() {
        while (!stopped) {
            try {
                using (TcpClient client = listener.AcceptTcpClient()) {
                    var remote = (IPEndPoint)client.Client.RemoteEndPoint;
                    if (!peer.Equals(remote.Address)) continue;
                    if (directPath != null && !directPath()) continue;
                    Configure(client);
                    using (NetworkStream stream = client.GetStream())
                    using (var reader = new BinaryReader(stream, Utf8, true))
                    using (var writer = new BinaryWriter(stream, Utf8, true)) {
                        ReceiveHello(reader, writer);
                        ClipItem item = ReadItem(reader, receiveRoot, receiveFiles);
                        if (stopped) continue;
                        receive(item);
                        writer.Write((byte)1);
                        writer.Flush();
                    }
                }
            } catch (IOException) { }
              catch (SocketException) { }
              catch (ObjectDisposedException) { if (stopped) return; }
              catch (ArgumentException) { }
              catch (UnauthorizedAccessException) { }
        }
    }
    internal void Send(ClipItem item) {
        if (stopped) throw new IOException("Kênh clipboard đã đóng.");
        if (directPath != null && !directPath()) throw new IOException("Clipboard đang chờ đường truyền trực tiếp.");
        using (var client = new TcpClient(new IPEndPoint(local, 0))) {
            Configure(client);
            if (!client.ConnectAsync(peer, port).Wait(5000)) throw new IOException("Không nối được tới app ở máy kia.");
            using (NetworkStream stream = client.GetStream())
            using (var reader = new BinaryReader(stream, Utf8, true))
            using (var writer = new BinaryWriter(stream, Utf8, true)) {
                SendHello(reader, writer);
                WriteItem(writer, item);
                writer.Flush();
                if (reader.ReadByte() != 1) throw new IOException("Máy nhận chưa xác nhận dữ liệu.");
            }
        }
    }
    private static void Configure(TcpClient client) {
        client.NoDelay = true;
        client.ReceiveTimeout = 8000;
        client.SendTimeout = 15000;
    }
    private void ReceiveHello(BinaryReader r, BinaryWriter w) {
        if (!Equal(ReadBytes(r, Protocol.Length), Protocol)) throw new IOException("Giao thức không khớp.");
        byte[] sender = ReadBytes(r, 32), receiver = Nonce();
        w.Write(receiver); w.Write(Mac(0x52, sender, receiver)); w.Flush();
        if (!Equal(ReadBytes(r, 32), Mac(0x53, sender, receiver))) throw new IOException("Mã ghép không đúng.");
    }
    private void SendHello(BinaryReader r, BinaryWriter w) {
        byte[] sender = Nonce();
        w.Write(Protocol); w.Write(sender); w.Flush();
        byte[] receiver = ReadBytes(r, 32);
        if (!Equal(ReadBytes(r, 32), Mac(0x52, sender, receiver))) throw new IOException("Mã ghép không đúng.");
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
        if (length < 0 || length > max) throw new IOException("Dữ liệu vượt giới hạn.");
        return Utf8.GetString(ReadBytes(r, length));
    }
    private static void WriteString(BinaryWriter w, string value, int max) {
        byte[] data = Utf8.GetBytes(value);
        if (data.Length > max) throw new IOException("Dữ liệu vượt giới hạn.");
        w.Write(data.Length); w.Write(data);
    }
    private static void WriteItem(BinaryWriter w, ClipItem item) {
        if (item.OpenTaskManager) {
            w.Write((byte)3);
            return;
        }
        if (item.Files == null) {
            w.Write((byte)1);
            WriteString(w, item.Text ?? "", MaxText);
            return;
        }
        if (item.Files.Length == 0 || item.Files.Length > MaxFiles) throw new IOException("Mỗi lần chỉ gửi tối đa 16 file.");
        var files = item.Files.Select(p => new FileInfo(p)).ToArray();
        if (files.Any(f => !f.Exists || (f.Attributes & FileAttributes.ReparsePoint) != 0) || files.Sum(f => f.Length) > MaxTotal)
            throw new IOException("Chỉ gửi file có sẵn, mỗi lượt tối đa 128 MiB.");
        w.Write((byte)2); w.Write(files.Length);
        var pace = Stopwatch.StartNew();
        long sent = 0;
        foreach (FileInfo file in files) {
            using (var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (input.Length != file.Length) throw new IOException("File đã thay đổi khi đang gửi.");
                WriteString(w, file.Name, MaxNameBytes);
                w.Write(input.Length);
                CopyExactly(input, w.BaseStream, input.Length, bytes => {
                    sent += bytes;
                    long ahead = (sent * 1000 / FileBytesPerSecond) - pace.ElapsedMilliseconds;
                    if (ahead > 3) Thread.Sleep((int)Math.Min(ahead, 100));
                });
            }
        }
    }
    private static ClipItem ReadItem(BinaryReader r, string receiveRoot, bool receiveFiles) {
        byte kind = r.ReadByte();
        if (kind == 1) return new ClipItem { Text = ReadString(r, MaxText) };
        if (kind == 3 && receiveFiles) return new ClipItem { OpenTaskManager = true };
        if (kind != 2 || !receiveFiles) throw new IOException("Gói dữ liệu không hợp lệ.");
        int count = r.ReadInt32();
        if (count < 1 || count > MaxFiles) throw new IOException("Gói dữ liệu không hợp lệ.");
        string receipt = Path.Combine(receiveRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(receipt);
        var paths = new List<string>();
        long total = 0;
        try {
            for (int i = 0; i < count; i++) {
                string name = ReadString(r, MaxNameBytes);
                string stem = name.Split('.')[0].ToUpperInvariant();
                bool reserved = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                    (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && (char.IsDigit(stem[3]) || "¹²³".Contains(stem[3])));
                if (name.Length == 0 || name.Length > 240 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    name == "." || name == ".." || name.EndsWith(".") || name.EndsWith(" ") || reserved)
                    throw new IOException("Tên file không hợp lệ.");
                long length = r.ReadInt64();
                if (length < 0 || length > MaxTotal - total) throw new IOException("File vượt giới hạn 128 MiB.");
                total += length;
                string destination = Path.Combine(receipt, name);
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    CopyExactly(r.BaseStream, output, length);
                paths.Add(destination);
            }
            return new ClipItem { Files = paths.ToArray() };
        } catch {
            try { Directory.Delete(receipt, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
    private static void CopyExactly(Stream input, Stream output, long remaining, Action<int> pace = null) {
        byte[] buffer = new byte[65536];
        while (remaining > 0) {
            int count = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (count == 0) throw new EndOfStreamException();
            output.Write(buffer, 0, count);
            if (pace != null) pace(count);
            remaining -= count;
        }
    }
}
