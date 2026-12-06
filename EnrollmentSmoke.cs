using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal static class EnrollmentSmoke {
    private static int Main() {
        var loopback = IPAddress.Loopback;
        var pc = IPAddress.Parse("100.90.20.101");
        var laptop = IPAddress.Parse("100.90.20.102");
        var root = Path.Combine(Path.GetTempPath(), "MayAi-Enrollment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        AppLog.Folder = Path.Combine(root, "logs");
        try {
            string pin = ClipboardEnrollment.CreatePin();
            string incorrect = pin == "9999" ? "9998" : "9999";
            string sessionCode = ClipboardLink.NewCode();
            int port = FreePort();
            string copied = null;
            using (var listener = new ClipboardLink(loopback, loopback, port, ClipboardEnrollment.Key(pin, pc, laptop),
                Path.Combine(root, "pairing"), item => { copied = item.Text; }, null, false)) {
                listener.Start();
                using (var legacy = new TcpClient()) {
                    legacy.Connect(loopback, port);
                    legacy.ReceiveTimeout = 3000;
                    byte[] hello = Encoding.ASCII.GetBytes("MAI-CLIP-1");
                    legacy.GetStream().Write(hello, 0, hello.Length);
                    if (legacy.GetStream().ReadByte() != -1) throw new Exception("The legacy automatic clipboard writer was accepted.");
                }
                using (var wrong = new ClipboardLink(loopback, loopback, port, ClipboardEnrollment.Key(incorrect, pc, laptop), root, _ => {})) {
                    AssertRejected(() => wrong.Send(new ClipItem { Text = sessionCode }), "incorrect PIN");
                }
                string local = Path.Combine(root, "tệp.txt");
                File.WriteAllBytes(local, new byte[] { 0, 32, 127, 255 });
                using (var sender = new ClipboardLink(loopback, loopback, port, ClipboardEnrollment.Key(pin, pc, laptop), root, _ => {})) {
                    AssertRejected(() => sender.Send(new ClipItem { Files = new[] { local } }), "file in the enrollment channel");
                    AssertRejected(() => sender.Send(new ClipItem { Action = "taskmgr" }), "session action in the enrollment channel");
                    sender.Send(new ClipItem { Text = sessionCode });
                }
            }
            if (copied != sessionCode || Directory.Exists(Path.Combine(root, "pairing")))
                throw new Exception("The enrollment channel did not deliver only its new private profile.");

            byte[] token = ClipboardLink.ParseCode(copied);
            string secondCode = ClipboardLink.NewCode();
            ClipboardEnrollment.Remember(pc.ToString(), sessionCode, root);
            ClipboardEnrollment.Remember(laptop.ToString(), secondCode, root);
            if (ClipboardEnrollment.ReadProfile(pc.ToString(), root)[1] != sessionCode ||
                ClipboardEnrollment.ReadProfile(laptop.ToString(), root)[1] != secondCode ||
                ClipboardEnrollment.ReadProfile("100.90.20.103", root) != null)
                throw new Exception("Clipboard profile was reused for the wrong device.");
            ClipboardEnrollment.Forget(laptop.ToString(), root);
            if (ClipboardEnrollment.ReadProfile(null, root) != null ||
                ClipboardEnrollment.ReadProfile(laptop.ToString(), root) != null ||
                ClipboardEnrollment.ReadProfile(pc.ToString(), root)[1] != sessionCode)
                throw new Exception("A revoked clipboard profile was restored or removed another device.");
            VerifyClipboardDirection(loopback, root, token, "pc-to-laptop");
            VerifyClipboardDirection(loopback, root, token, "laptop-to-pc");
            Console.WriteLine("PASS: live enrollment on loopback; incorrect PIN and enrollment file rejected; actual issued code accepts text and file in both transport directions.");
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error.Message);
            return 1;
        } finally { Directory.Delete(root, true); }
    }

    private static void VerifyClipboardDirection(IPAddress address, string root, byte[] key, string label) {
        int port = FreePort();
        string labelRoot = Path.Combine(root, label);
        Directory.CreateDirectory(labelRoot);
        string input = Path.Combine(labelRoot, "tệp có dấu.txt");
        byte[] content = { 0, 8, 16, 24, 64, 128, 255 };
        File.WriteAllBytes(input, content);
        var received = new Queue<ClipItem>();
        using (var receiver = new ClipboardLink(address, address, port, key, Path.Combine(labelRoot, "receive"), received.Enqueue))
        using (var sender = new ClipboardLink(address, address, port, key, labelRoot, _ => {})) {
            receiver.Start();
            sender.Send(new ClipItem { Text = "Chữ tiếng Việt, Ctrl+C và Ctrl+V" });
            sender.Send(new ClipItem { Files = new[] { input } });
            sender.Send(new ClipItem { Action = "taskmgr" });
        }
        if (received.Count != 3 || received.Dequeue().Text != "Chữ tiếng Việt, Ctrl+C và Ctrl+V" ||
            !File.ReadAllBytes(received.Dequeue().Files.Single()).SequenceEqual(content) || received.Dequeue().Action != "taskmgr")
            throw new Exception("Clipboard validation failed in " + label);
    }

    private static int FreePort() {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int number = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return number;
    }

    private static void AssertRejected(Action action, string label) {
        try { action(); }
        catch (IOException) { return; }
        catch (SocketException) { return; }
        throw new Exception("Expected rejection: " + label);
    }
}
