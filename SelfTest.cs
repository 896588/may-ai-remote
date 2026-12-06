using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal static class SelfTest
{
    internal static int Run()
    {
        string text = Path.Combine(Path.GetTempPath(), Brand.Id + "-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(text);
        AppLog.Folder = Path.Combine(text, "logs");
        try
        {
            string text2 = Path.Combine(text, "mẫu thử.txt");
            File.WriteAllText(text2, "Dữ liệu có dấu và hai dòng.\r\nXin chào.", new UTF8Encoding(false));
            TcpListener tcpListener = new TcpListener(IPAddress.Loopback, 0);
            tcpListener.Start();
            int port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            tcpListener.Stop();
            byte[] token = ClipboardLink.ParseCode(ClipboardLink.NewCode());
            Queue<ClipItem> queue = new Queue<ClipItem>();
            using (ClipboardLink clipboardLink = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, Path.Combine(text, "received"), queue.Enqueue))
            {
                using (ClipboardLink clipboardLink2 = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, token, text, delegate
                {
                }))
                {
                    clipboardLink.Start();
                    clipboardLink2.Send(new ClipItem
                    {
                        Text = "Chữ có dấu, xuống dòng.\nMột dòng nữa."
                    });
                    clipboardLink2.Send(new ClipItem
                    {
                        Files = new string[1] { text2 }
                    });
                    if (queue.Count != 2 || queue.Dequeue().Text != "Chữ có dấu, xuống dòng.\nMột dòng nữa.")
                    {
                        throw new Exception("Unicode text round trip failed.");
                    }
                    string[] files = queue.Dequeue().Files;
                    if (files.Length != 1 || Path.GetFileName(files[0]) != Path.GetFileName(text2) || !File.ReadAllBytes(files[0]).SequenceEqual(File.ReadAllBytes(text2)))
                    {
                        throw new Exception("File contents or name changed.");
                    }
                    using (ClipboardLink clipboardLink3 = new ClipboardLink(IPAddress.Loopback, IPAddress.Loopback, port, new byte[32], text, delegate
                    {
                    }))
                    {
                        bool flag = false;
                        try
                        {
                            clipboardLink3.Send(new ClipItem
                            {
                                Text = "must not arrive"
                            });
                        }
                        catch (IOException)
                        {
                            flag = true;
                        }
                        if (!flag || queue.Count != 0)
                        {
                            throw new Exception("Incorrect pairing code was accepted.");
                        }
                    }
                }
            }
            string text3 = RemoteWindow.StreamArguments("100.90.20.101", "1920x1200", 120, false, true, "40");
            string text4 = RemoteWindow.StreamArguments("100.90.20.101", "2560x1600", 165, true, true, "80");
            if (!text3.Contains("--resolution 1920x1200 --fps 120") || !text3.Contains("--absolute-mouse --frame-pacing") || !text4.Contains("--resolution 2560x1600 --fps 165") || !text4.Contains("--no-absolute-mouse --no-frame-pacing") || !text4.Contains("--display-mode borderless --capture-system-keys always") || !text4.Contains("--bitrate 80000") || !RemoteWindow.StreamArguments("100.90.20.101", "2560x1600", 165, true, true, "80", "fullscreen").Contains("--display-mode fullscreen"))
            {
                throw new Exception("Work/game arguments do not match the selected settings.");
            }
            if (!RemoteWindow.StreamArguments("100.90.20.101", "2560x1600", 165, true, true, "120", "borderless", "HEVC").Contains("--video-codec HEVC --bitrate 120000"))
            {
                throw new Exception("Explicit video quality settings were lost.");
            }
            string text5 = SessionMetrics.Format("Global video stats\nIncoming frame rate from network: 164.23 FPS\nRendering frame rate: 162.44 FPS\nHost processing latency min/max/average: 10.3/50.1/16.8 ms\nAverage decoding time: 1.01 ms\n");
            if (!text5.Contains("164.23 FPS") || !text5.Contains("162.44 FPS") || !text5.Contains("1.01 ms") || !text5.Contains("10.3/50.1/16.8 ms"))
            {
                throw new Exception("Could not parse measured stats.");
            }
            string text6 = "Requested FPS: 120\nStream resolution: 2560x1600\nControl mode: Chơi game\nRequested bitrate: 80\nRoute kind: Direct 192.168.0.1:41641\nGlobal video stats\nIncoming frame rate from network: 119.81 FPS\nRendering frame rate: 118.22 FPS\n";
            string text7 = "Requested FPS: 165\nStream resolution: 2560x1600\nControl mode: Chơi game\nRequested bitrate: 80\nRoute kind: Direct 192.168.0.1:41641\nGlobal video stats\nIncoming frame rate from network: 164.23 FPS\nRendering frame rate: 162.44 FPS\n";
            string text8 = SessionMetrics.Compare(text6, text7);
            if (!text8.Contains("Cùng độ phân giải") || !text8.Contains("118.22 FPS | 162.44 FPS") || !SessionMetrics.Compare(text6, text7.Replace("2560x1600", "1920x1200")).Contains("chưa phải phép so sánh cùng điều kiện") || SessionMetrics.Comparable(text6, text7.Replace("192.168.0.1", "192.168.0.2")) || SessionMetrics.Comparable(text6, text7 + "Route interruption: direct path lost\n") || !SessionMetrics.Compare(text6, "Requested FPS: 165").Contains("Chưa có số đo") || !SessionMetrics.Compare(text7, text7).Contains("đúng một phiên 120") || PrivateRoute.EndpointOf("pong via 192.0.2.12:41641 in 5ms") != "192.0.2.12:41641")
            {
                throw new Exception("120/165 FPS comparison or connection metadata failed.");
            }
            byte[] first = ClipboardEnrollment.Key("3092", IPAddress.Parse("100.90.20.101"), IPAddress.Parse("100.90.20.102"));
            if (!first.SequenceEqual(ClipboardEnrollment.Key("3092", IPAddress.Parse("100.90.20.101"), IPAddress.Parse("100.90.20.102"))) || first.SequenceEqual(ClipboardEnrollment.Key("3093", IPAddress.Parse("100.90.20.101"), IPAddress.Parse("100.90.20.102"))) || first.SequenceEqual(ClipboardEnrollment.Key("3092", IPAddress.Parse("100.90.20.102"), IPAddress.Parse("100.90.20.101"))))
            {
                throw new Exception("Enrollment key is not bound to the PIN and both devices.");
            }
            List<RemoteDevice> list = RemoteDevice.ReadOnline("{\"Self\":{\"UserID\":42},\"Peer\":{\"one\":{\"UserID\":42,\"OS\":\"android\",\"Online\":true,\"HostName\":\"Pixel\",\"TailscaleIPs\":[\"100.70.2.4\"]},\"two\":{\"UserID\":43,\"OS\":\"android\",\"Online\":true,\"HostName\":\"Guest\",\"TailscaleIPs\":[\"100.70.2.5\"]},\"three\":{\"UserID\":42,\"OS\":\"windows\",\"Online\":true,\"HostName\":\"Laptop\",\"TailscaleIPs\":[\"100.70.2.6\"]},\"four\":{\"UserID\":42,\"OS\":\"ios\",\"Online\":false,\"HostName\":\"Offline\",\"TailscaleIPs\":[\"100.70.2.7\"]}}}");
            if (list.Count != 3 || !list.Any((RemoteDevice device) => device.Name == "Guest" && device.Address == "100.70.2.5") || !list.Any((RemoteDevice device) => device.Platform == "Windows" && device.Address == "100.70.2.6") || !RemoteDevice.ReadOnline("{\"Self\":{\"UserID\":42},\"Peer\":{\"one\":{\"UserID\":42,\"OS\":\"android\",\"Online\":true,\"HostName\":\"Pixel\",\"TailscaleIPs\":[\"100.70.2.4\"]},\"two\":{\"UserID\":43,\"OS\":\"android\",\"Online\":true,\"HostName\":\"Guest\",\"TailscaleIPs\":[\"100.70.2.5\"]},\"three\":{\"UserID\":42,\"OS\":\"windows\",\"Online\":true,\"HostName\":\"Laptop\",\"TailscaleIPs\":[\"100.70.2.6\"]},\"four\":{\"UserID\":42,\"OS\":\"ios\",\"Online\":false,\"HostName\":\"Offline\",\"TailscaleIPs\":[\"100.70.2.7\"]}}}", true).Any((RemoteDevice device) => device.Name == "Offline" && !device.Online))
            {
                throw new Exception("Discovery did not return online Windows and mobile devices across user accounts.");
            }
            BridgeTests.Run(text);
            FeatureTests.Run(text);
            Console.WriteLine("PASS: authenticated clipboard (text, image, files, folders, progress, concurrency), typing bridge routing and injection, invalid code rejection, 120/165 FPS profile arguments, language files, migration, settings, update check, Wake-on-LAN and log export.");
            return 0;
        }
        catch (Exception ex2)
        {
            Console.Error.WriteLine(ex2.ToString());
            return 1;
        }
        finally
        {
            Directory.Delete(text, true);
        }
    }
}
