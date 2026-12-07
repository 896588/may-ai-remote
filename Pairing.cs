using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Pairing password chosen at setup and typed the same on both machines. Only a key derived
// from it is kept, encrypted for this Windows account (DPAPI). Never logged or exported.
internal static class PairingPassword {
    internal const int MinLength = 8;
    internal const string FileName = "pairing-password.dpapi";
    private static readonly byte[] Salt = Encoding.ASCII.GetBytes("MayLink/pairing-password/v1");

    internal static bool Acceptable(string password) {
        return password != null && password.Trim().Length >= MinLength;
    }

    internal static byte[] Derive(string password) {
        if (!Acceptable(password)) throw new ArgumentException(L.F("password.short", MinLength));
        using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)), Salt, 200000, HashAlgorithmName.SHA256))
            return kdf.GetBytes(32);
    }

    internal static void Save(string password, string folder = null) {
        string path = Path.Combine(folder ?? AppPaths.Install, FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        byte[] key = Derive(password);
        try {
            File.WriteAllBytes(path + ".new", ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser));
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
        } finally { Array.Clear(key, 0, key.Length); }
    }

    // Null when no password was set (or it cannot be read by this account).
    internal static byte[] Load(string folder = null) {
        string path = Path.Combine(folder ?? AppPaths.Install, FileName);
        if (!File.Exists(path)) return null;
        try {
            byte[] key = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            return key.Length == 32 ? key : null;
        } catch (CryptographicException) { return null; }
    }

    internal static bool IsSet(string folder = null) { return Load(folder) != null; }
}

// Wrong-password brake: 5 failures per address or 20 in total within 10 minutes lock pairing.
internal sealed class PairingLimiter {
    internal const int PerAddress = 5, Total = 20;
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly List<KeyValuePair<string, DateTime>> failures = new List<KeyValuePair<string, DateTime>>();
    private readonly Func<DateTime> clock;

    internal PairingLimiter(Func<DateTime> clock = null) { this.clock = clock ?? (() => DateTime.UtcNow); }

    internal bool Allow(IPAddress address) {
        lock (failures) {
            DateTime now = clock();
            failures.RemoveAll(f => now - f.Value > Window);
            return failures.Count < Total && failures.Count(f => f.Key == address.ToString()) < PerAddress;
        }
    }
    internal void Fail(IPAddress address) { lock (failures) failures.Add(new KeyValuePair<string, DateTime>(address.ToString(), clock())); }
    internal void Reset(IPAddress address) { lock (failures) failures.RemoveAll(f => f.Key == address.ToString()); }
}

// Host side: picks unfinished Moonlight requests to drop so a stale one never blocks a new
// pairing ("pairing session with this uniqueid already exists", HTTP 409).
internal sealed class PendingSweep {
    internal static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);
    private readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>();

    // rows: { id, address }. Returns the ids to cancel: older than MaxAge, or an older
    // request from an address that has also sent a newer one.
    internal List<string> Choose(string[][] rows, DateTime now) {
        foreach (var id in seen.Keys.Where(id => !rows.Any(r => r[0] == id)).ToList()) seen.Remove(id);
        foreach (var row in rows) if (!seen.ContainsKey(row[0])) seen[row[0]] = now;
        var drop = new List<string>();
        foreach (var group in rows.GroupBy(r => r[1].Replace("::ffff:", ""))) {
            var ordered = group.OrderByDescending(r => seen[r[0]]).ToList();
            for (int n = 0; n < ordered.Count; n++)
                if (n > 0 || now - seen[ordered[n][0]] > MaxAge) drop.Add(ordered[n][0]);
        }
        foreach (var id in drop) seen.Remove(id);
        return drop;
    }
}

// Host side of password pairing: TCP 21422 on the Tailscale address. Requests (text):
//   "clear"     drop unfinished pairing requests from the caller's address
//   "pin NNNN"  approve the caller's pending Moonlight request with that PIN
internal sealed class PairingHost : IDisposable {
    internal const int Port = 21422;
    internal const byte WrongPeer = 2, NoRequest = 3, Failed = 4, Invalid = 5;
    private readonly ClipboardLink link;
    private readonly PairingLimiter limiter;

    // network: address is inside the private network. ownDevice: one of this account's Windows PCs.
    // clear(address), approve(pin, address) talk to the local streaming engine.
    internal PairingHost(IPAddress local, int port, byte[] key, PairingLimiter limiter, Func<IPAddress, bool> network,
        Func<IPAddress, bool> ownDevice, Action<string> clear, Action<string, string> approve, Action<string, string> paired) {
        this.limiter = limiter;
        link = ClipboardLink.ForPairing(local, IPAddress.Any, port, key, item => {
            IPAddress from = item.From;
            if (from == null || !network(from) || !ownDevice(from)) throw new LinkRefusedException(WrongPeer, "not one of this account's devices");
            limiter.Reset(from);
            string text = (item.Text ?? "").Trim();
            if (text == "clear") { clear(from.ToString()); return; }
            var match = Regex.Match(text, "^pin ([0-9]{4})$");
            if (!match.Success) throw new LinkRefusedException(Invalid, "invalid request");
            try { approve(match.Groups[1].Value, from.ToString()); }
            catch (TimeoutException) { throw new LinkRefusedException(NoRequest, "no pending request from " + from); }
            catch (LinkRefusedException) { throw; }
            catch (Exception error) { throw new LinkRefusedException(Failed, error.GetBaseException().Message); }
            AppLog.Write("Paired " + from + " with the pairing password.");
            if (paired != null) paired(from.ToString(), match.Groups[1].Value);
        });
        link.AcceptPeer = address => network(address) && limiter.Allow(address);
        link.HelloFailed = address => { limiter.Fail(address); AppLog.Write("Pairing attempt with a wrong password from " + address); };
    }

    internal void Start() { link.Start(); }
    public void Dispose() { link.Dispose(); }
}

// Client side: sends one request to the host and turns refusals into short messages.
internal static class PairingClient {
    internal static void Send(IPAddress local, IPAddress host, int port, byte[] key, string request) {
        using (var link = ClipboardLink.ForPairing(local, host, port, key, _ => { }))
            link.Send(new ClipItem { Text = request });
    }

    internal static string Explain(Exception error) {
        var refused = error as LinkRefusedException;
        if (refused != null) {
            if (refused.Code == PairingHost.WrongPeer) return L.T("pair.password.peer");
            if (refused.Code == PairingHost.NoRequest) return L.T("pair.password.norequest");
            return L.T("pair.password.failed");
        }
        if (error is LinkAuthException) return L.T("pair.password.wrong");
        if (error is EndOfStreamException) return L.T("pair.password.locked");
        return L.T("pair.password.unreachable");
    }
}
