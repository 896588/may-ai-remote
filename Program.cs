using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("0.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.5.0.0")]

internal static class Program
{
	[DllImport("user32.dll")]
	private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

	[STAThread]
	private static int Main(string[] args)
	{
		if (args.Length == 1 && args[0] == "--self-test")
		{
			return SelfTest();
		}
		if (args.Length >= 1 && (args[0] == "--setup-host" || args[0] == "--setup-client"))
		{
			try
			{
				return Installer.Run((args[0] == "--setup-host") ? "host" : "client", (args.Length == 2) ? args[1] : null);
			}
			catch (Exception ex)
			{
				MessageBox.Show(ex.GetBaseException().Message, "May AI Remote");
				return 1;
			}
		}
		if (args.Length == 2 && args[0] == "--test-direct")
		{
			try
			{
				Console.WriteLine(PrivateRoute.RequireDirect(PrivateRoute.ResolvePeer(args[1])));
				return 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine(ex.GetBaseException().Message);
				return 1;
			}
		}
		if (args.Length == 1 && args[0] == "--probe-local-engine")
		{
			try
			{
				LocalEngine.Probe();
				Console.WriteLine("PASS: localhost API authenticated and certificate matched.");
				return 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine(ex.GetBaseException().Message);
				return 1;
			}
		}
		if (args.Length == 1 && args[0] == "--pending-video")
		{
			try
			{
				Console.WriteLine("Pending video pairing requests: " + LocalEngine.PendingCount());
				return 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine(ex.GetBaseException().Message);
				return 1;
			}
		}
		if (args.Length == 1 && args[0] == "--report-latest")
		{
			string text = SessionMetrics.Latest();
			Console.WriteLine(text);
			return (text.Length <= 0) ? 1 : 0;
		}
		if (args.Length == 2 && args[0] == "--prepare-video")
		{
			try
			{
				Console.WriteLine(VideoClient.Prepare(Path.GetFullPath(args[1])));
				return 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine(ex.GetBaseException().Message);
				return 1;
			}
		}
		if (args.Length == 1 && args[0] == "--check-display")
		{
			SetProcessDpiAwarenessContext(new IntPtr(-4));
			Console.WriteLine(WindowsDisplay.Describe());
			return (!WindowsDisplay.VirtualPrimary()) ? 1 : 0;
		}
		SetProcessDpiAwarenessContext(new IntPtr(-4));
		Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
		Application.ThreadException += (sender, e) => AppLog.Write("Unhandled UI error: " + e.Exception);
		AppDomain.CurrentDomain.UnhandledException += (sender, e) => AppLog.Write("Fatal error: " + e.ExceptionObject);
		TaskScheduler.UnobservedTaskException += (sender, e) => { AppLog.Write("Background task error: " + e.Exception.GetBaseException().Message); e.SetObserved(); };
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
#if LAYOUT_SMOKE
		if (args.Length == 3 && args[0] == "--layout-preview")
		{
			using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset))
			using (var window = CreatePreview(args[1], wake))
			{
				window.Show();
				if (args[1] == "session-expanded") ((SessionBar)window).SetExpanded(true);
				Application.DoEvents();
				using (var preview = new Bitmap(window.Width, window.Height))
				{
					window.DrawToBitmap(preview, new Rectangle(Point.Empty, preview.Size));
					preview.Save(args[2]);
				}
			}
			return 0;
		}
#endif
		if (args.Length == 1 && args[0] == "--uninstall")
		{
			return (!SupportWindow.ConfirmRemoval(null)) ? 1 : 0;
		}
		if (Path.GetFileName(Application.ExecutablePath).StartsWith("MayAiRemote-Setup", StringComparison.OrdinalIgnoreCase))
		{
			Application.Run(new SetupWindow());
			return 0;
		}
		using (EventWaitHandle eventWaitHandle = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\MayAiRemote.Wake"))
		{
			bool createdNew;
			using (new Mutex(true, "Local\\MayAiRemote.Window", out createdNew))
			{
				AppLog.Write("Start " + Application.ProductVersion + " (" + AppPaths.Role + ")" + (createdNew ? "" : ": another window already runs, handing over") + " args: " + string.Join(" ", args));
				AppLog.Prune();
				if (!createdNew)
				{
					if (!args.Contains("--host-background"))
					{
						eventWaitHandle.Set();
					}
					return 0;
				}
				using (RemoteWindow mainForm = new RemoteWindow(args.Contains("--host-background"), eventWaitHandle))
				{
					Application.Run(mainForm);
				}
				AppLog.Write("Exit.");
			}
		}
		return 0;
	}

#if LAYOUT_SMOKE
	private static Form CreatePreview(string role, EventWaitHandle wake)
	{
		switch (role)
		{
			case "setup": return new SetupWindow();
			case "support": return new SupportWindow(() => "");
			case "mobile": return new DeviceAccessWindow((_, __) => Task.FromResult(""), true);
			case "display": return new DisplayChoiceWindow();
			case "report": return new ReportWindow("Frames per second: 120");
			case "session":
			case "session-expanded": return new SessionBar(null, () => { }, () => { }, true, () => Task.FromResult(""));
			default: return new RemoteWindow(false, wake, role);
		}
	}
#endif

	private static int SelfTest()
	{
		string text = Path.Combine(Path.GetTempPath(), "MayAiRemote-test-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(text);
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
			if (!text3.Contains("--resolution 1920x1200 --fps 120") || !text3.Contains("--absolute-mouse --frame-pacing") || !text4.Contains("--resolution 2560x1600 --fps 165") || !text4.Contains("--no-absolute-mouse --no-frame-pacing") || !text4.Contains("--display-mode borderless --capture-system-keys always") || !text4.Contains("--bitrate 80000") || !RemoteWindow.StreamArguments("100.90.20.101", "2560x1600", 165, true, true, "80", false).Contains("--display-mode fullscreen"))
			{
				throw new Exception("Work/game arguments do not match the selected settings.");
			}
			if (!RemoteWindow.StreamArguments("100.90.20.101", "2560x1600", 165, true, true, "120", true, "HEVC").Contains("--video-codec HEVC --bitrate 120000"))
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
			Console.WriteLine("PASS: authenticated clipboard (text, image, files, folders, progress, concurrency), typing bridge routing and injection, invalid code rejection and 120/165 FPS profile arguments.");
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
internal sealed class SetupWindow : Form
{
	private readonly Label status = new Label();

	private readonly Button install = new Button
	{
		Text = "Cài đặt",
		AutoSize = true
	};

	internal SetupWindow()
	{
		Text = "Cài May AI Remote";
		try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
		Font = new Font("Segoe UI", 10f);
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(520, 255);
		base.StartPosition = FormStartPosition.CenterScreen;
		BackColor = Color.White;
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			FlowDirection = FlowDirection.TopDown,
			WrapContents = false,
			Padding = new Padding(24)
		};
		flowLayoutPanel.Controls.Add(new Label
		{
			Text = "May AI Remote",
			AutoSize = true,
			Font = new Font("Segoe UI Semibold", 21f),
			Margin = new Padding(3, 0, 3, 14)
		});
		FlowLayoutPanel flowLayoutPanel2 = new FlowLayoutPanel
		{
			AutoSize = true,
			Margin = Padding.Empty
		};
		flowLayoutPanel2.Controls.Add(install);
		flowLayoutPanel.Controls.Add(flowLayoutPanel2);
		status.Text = "Dùng cùng bộ cài trên các máy Windows.";
		status.AutoSize = true;
		status.MaximumSize = new Size(465, 68);
		status.Margin = new Padding(3, 12, 3, 3);
		flowLayoutPanel.Controls.Add(status);
		base.Controls.Add(flowLayoutPanel);
		Button button = install;
		EventHandler value = async delegate
		{
			await Install();
		};
		button.Click += value;
	}

	private async Task Install()
	{
		install.Enabled = false;
		try
		{
			status.Text = "Đang chuẩn bị May AI Remote…";
			string path = Path.Combine(AppPaths.Install, "MayAiRemote.exe");
			if (Process.GetProcessesByName("MayAiRemote").Length != 0 && File.Exists(path))
			{
				throw new IOException("Đóng May AI Remote đang mở trước khi cập nhật.");
			}
			if (await Task.Run(() => Installer.Run((AppPaths.Role == "host") ? "host" : "client", null, AppPaths.UseCurrentDisplay)) != 0)
			{
				string path2 = Path.Combine(AppPaths.Install, "install-status.txt");
				status.Text = (File.Exists(path2) ? File.ReadLines(path2).LastOrDefault() : "Cài đặt chưa hoàn tất.");
			}
			else
			{
				Process.Start(new ProcessStartInfo(path)
				{
					WorkingDirectory = AppPaths.Install
				});
				Close();
			}
		}
		catch (Exception ex)
		{
			status.Text = ex.GetBaseException().Message;
		}
		finally
		{
			if (!base.IsDisposed)
			{
				install.Enabled = true;
			}
		}
	}
}
internal sealed class RemoteWindow : Form
{
	private readonly Label clipboardStatus = new Label { AutoSize = true, MaximumSize = new Size(560, 0) };
	private string clipboardTarget;
	private string clipboardPeer;
	private string lastVideoTarget;

	private readonly ComboBox server = new ComboBox
	{
		Width = 225
	};

	private readonly ComboBox fps = new ComboBox();

	private readonly ComboBox resolution = new ComboBox();

	private readonly ComboBox mode = new ComboBox();

	private readonly ComboBox bitrate = new ComboBox();

	private readonly ComboBox codec = new ComboBox
	{
		Width = 165,
		DropDownStyle = ComboBoxStyle.DropDownList
	};

	private readonly CheckBox stats = new CheckBox();

	private readonly CheckBox showSessionBar = new CheckBox
	{
		Text = "Hiện thanh điều khiển trong phiên",
		AutoSize = true,
		Checked = true
	};

	private readonly TextBox hostMode = new TextBox
	{
		Width = 222
	};

	private readonly Label status = new Label();

	private readonly Button desktop = new Button();

	private readonly Button endSession = new Button
	{
		Text = "Ngắt phiên",
		AutoSize = true,
		Visible = false
	};

	private readonly System.Windows.Forms.Timer routeWatch = new System.Windows.Forms.Timer();

	private readonly System.Windows.Forms.Timer enrollmentTimeout = new System.Windows.Forms.Timer();

	private readonly System.Windows.Forms.Timer wakeWatch = new System.Windows.Forms.Timer();
	private readonly System.Windows.Forms.Timer clipboardWatch = new System.Windows.Forms.Timer { Interval = 3000 };

	private readonly EventWaitHandle wake;

	private ClipboardLink link;

	private ClipboardLink enrollmentListener;

	private ClipboardSync clipboardSync;

	private KeyboardBridge typingBridge;

	private readonly CheckBox typingBridgeOption = new CheckBox
	{
		Text = "Gõ tiếng Việt bằng bộ gõ máy này (EVKey, UniKey)",
		AutoSize = true,
		Checked = true
	};

	private NotifyIcon tray;

	private ToolStripMenuItem trayLarge;

	private bool exiting;

	private DateTime lastTaskManagerRequest;

	private string moonlightPath;

	private Process videoProcess;

	private SessionBar sessionBar;

	private Action<string> sessionNote;

	private string videoPeer;

	private bool watching;

	private int routeMisses;

	private readonly bool startMinimized;

	internal RemoteWindow(bool background, EventWaitHandle wakeSignal, string layoutRole = null)
	{
		startMinimized = background;
		wake = wakeSignal;
		string text = layoutRole ?? AppPaths.Role;
		bool flag = text == "host" || text == "host-video";
		Text = "May AI Remote";
		Font = new Font("Segoe UI", 10f);
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(860, 645);
		MinimumSize = new Size(800, 600);
		base.StartPosition = FormStartPosition.CenterScreen;
		BackColor = Color.FromArgb(244, 247, 249);
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			Padding = new Padding(26, 22, 26, 14),
			ColumnCount = 1,
			RowCount = 4
		};
		base.Controls.Add(tableLayoutPanel);
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.Controls.Add(new Label
		{
			Text = "May AI Remote",
			AutoSize = true,
			Font = new Font("Segoe UI Semibold", 21f),
			ForeColor = Color.FromArgb(19, 34, 47),
			Margin = new Padding(0, 0, 0, 3)
		});
		tableLayoutPanel.Controls.Add(new Label
		{
			Text = ((!flag) ? "Điều khiển máy tính qua mạng riêng" : (AppPaths.UseCurrentDisplay ? "Màn hình chia sẻ · Màn hình chính" : WindowsDisplay.Describe())),
			AutoSize = true,
			ForeColor = Color.FromArgb(80, 97, 110),
			Margin = new Padding(0, 1, 0, 17)
		});
		var pages = new TabControl { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Point(18, 8) };
		var connection = AddPage(pages, "Kết nối");
		var settings = AddPage(pages, "Hình ảnh");
		var clipboardPage = AddPage(pages, "Clipboard");
		tableLayoutPanel.Controls.Add(pages);
		Button devices = new Button
		{
			Text = "Tìm máy",
			AutoSize = true
		};
		devices.Click += async delegate
		{
			devices.Enabled = false;
			try
			{
				string previous = server.Text;
				List<RemoteDevice> found = await Task.Run((Func<List<RemoteDevice>>)PrivateRoute.Devices);
				server.Items.Clear();
				server.Items.AddRange(found.Where((RemoteDevice device) => device.Platform == "Windows").Cast<object>().ToArray());
				server.Text = previous;
				if (server.Items.Count == 0)
				{
					status.Text = "Chưa tìm thấy máy Windows nào đang kết nối Tailscale.";
				}
				else
				{
					server.Focus();
					server.DroppedDown = true;
				}
			}
			catch (Exception ex)
			{
				status.Text = ex.GetBaseException().Message;
			}
			finally
			{
				devices.Enabled = true;
			}
		};
		fps.DropDownStyle = ComboBoxStyle.DropDownList;
		fps.Items.AddRange(new object[6] { "60", "90", "120", "144", "165", "175" });
		fps.SelectedItem = "120";
		resolution.Items.AddRange(new object[6] { "Theo màn máy này", "1920x1080", "1920x1200", "2560x1440", "2560x1600", "3840x2160" });
		resolution.Text = "Theo màn máy này";
		resolution.Width = 255;
		mode.DropDownStyle = ComboBoxStyle.DropDownList;
		mode.Width = 160;
		mode.Items.AddRange(new object[2] { "Làm việc", "Chơi game" });
		mode.SelectedIndex = 0;
		bitrate.DropDownStyle = ComboBoxStyle.DropDownList;
		bitrate.Items.AddRange(new object[8] { "Tự động", "25", "40", "60", "80", "100", "120", "150" });
		bitrate.SelectedIndex = 0;
		codec.Items.AddRange(new object[3] { "Tự động", "HEVC", "H.264" });
		codec.SelectedIndex = 0;
		stats.Text = "Hiện FPS và độ trễ";
		stats.AutoSize = true;
		stats.Checked = true;
		desktop.Text = "Kết nối";
		desktop.AutoSize = true;
		desktop.Padding = new Padding(11, 3, 11, 3);
		desktop.BackColor = Color.FromArgb(8, 104, 110);
		desktop.ForeColor = Color.White;
		desktop.FlatStyle = FlatStyle.Flat;
		desktop.FlatAppearance.BorderSize = 0;
		desktop.Click += delegate
		{
			Process process = videoProcess;
			if (process == null || process.HasExited)
			{
				OpenDesktop();
			}
			else if (sessionBar == null || !sessionBar.ReturnToStream())
			{
				status.Text = "Chọn biểu tượng phiên đang mở trên thanh tác vụ để quay lại.";
			}
		};
		endSession.Click += delegate
		{
			EndStream();
		};
		Button pair = new Button
		{
			Text = "Ghép máy",
			AutoSize = true
		};
		pair.Click += async delegate
		{
			await PairVideo(pair);
		};
		Button button = new Button
		{
			Text = "Thống kê",
			AutoSize = true
		};
		button.Click += delegate
		{
			try
			{
				string text2 = SessionMetrics.Latest();
				if (text2.Length == 0)
				{
					status.Text = "Thống kê sẽ xuất hiện sau khi kết thúc phiên đầu tiên.";
					return;
				}
				using (ReportWindow reportWindow = new ReportWindow(text2))
				{
					reportWindow.ShowDialog(this);
				}
			}
			catch (Exception ex)
			{
				status.Text = ex.GetBaseException().Message;
			}
		};
		connection.Controls.Add(SectionLabel("Máy đích"));
		server.AccessibleName = "Tên hoặc địa chỉ Tailscale của máy đích";
		connection.Controls.Add(Actions(server, devices));
		connection.Controls.Add(Actions(desktop, pair, endSession));
		connection.Controls.Add(SectionLabel("Thiết bị và hỗ trợ"));
		settings.Controls.Add(Row("Độ phân giải", resolution));
		settings.Controls.Add(Row("FPS / Chế độ", fps, mode));
		settings.Controls.Add(Row("Mã hóa video", codec));
		settings.Controls.Add(Row("Tốc độ bit (Mbps)", bitrate, stats));
		settings.Controls.Add(Actions(showSessionBar));
		settings.Controls.Add(Actions(typingBridgeOption));
		settings.Controls.Add(new Label
		{
			Text = "Chế độ Làm việc: chữ do bộ gõ tạo ra được gửi thẳng sang máy đích. Chế độ Chơi game gửi phím thô.",
			AutoSize = true,
			MaximumSize = new Size(560, 0),
			ForeColor = Color.FromArgb(80, 97, 110),
			Margin = new Padding(3, 0, 0, 6)
		});
		Button incoming = new Button
		{
			Text = (flag ? "Máy được phép" : "Bật nhận kết nối"),
			AutoSize = true
		};
		Button button2 = new Button
		{
			Text = "Điện thoại",
			AutoSize = true
		};
		Button applyMode = new Button
		{
			Text = "Áp dụng",
			AutoSize = true
		};
		applyMode.Click += async delegate
		{
			await SetHostMode(applyMode);
		};
		hostMode.AccessibleName = "Độ phân giải và tần số màn hình ảo, ví dụ 2560x1600@120";
		var displaySettings = new FlowLayoutPanel {
			AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
			WrapContents = false, Margin = Padding.Empty
		};
		displaySettings.Controls.Add(Row("Màn hình ảo", hostMode, applyMode));
		displaySettings.Controls.Add(new Label {
			Text = "Ví dụ 2560×1600@120", AutoSize = true, ForeColor = Color.FromArgb(80, 97, 110),
			Margin = new Padding(204, 2, 0, 0)
		});
		displaySettings.Visible = flag && !AppPaths.UseCurrentDisplay;
		settings.Controls.Add(displaySettings);
		incoming.Click += async delegate
		{
			if (AppPaths.Role == "host")
			{
				ShowDeviceAccess(false);
				return;
			}
			using (DisplayChoiceWindow display = new DisplayChoiceWindow())
			{
				if (display.ShowDialog(this) == DialogResult.OK && await EnableIncoming(display.UseCurrent, incoming))
				{
					incoming.Text = "Máy được phép";
					displaySettings.Visible = !display.UseCurrent;
					ShowDeviceAccess(false);
				}
			}
		};
		button2.Click += delegate
		{
			if (AppPaths.Role == "host")
			{
				ShowDeviceAccess(true);
			}
			else
			{
				MessageBox.Show(this, "Bấm Bật nhận kết nối trên máy muốn điều khiển, sau đó mở mục Điện thoại trên máy đó.", "Điện thoại");
			}
		};
		Button button3 = new Button
		{
			Text = "Trợ giúp",
			AutoSize = true
		};
		button3.Click += delegate {
			using (var support = new SupportWindow(SelectedTarget, () => moonlightPath)) {
				support.ShowDialog(this);
				if (support.RemovalStarted) ExitApp();
			}
		};
		connection.Controls.Add(Actions(incoming, button2, button, button3));
		IPAddress iPAddress = ClipboardLink.FindLocal();
		clipboardPage.Controls.Add(SectionLabel("Đồng bộ với máy đã ghép"));
		if (iPAddress != null)
		{
			clipboardPage.Controls.Add(new Label
			{
				AutoSize = true,
				Text = "Địa chỉ Tailscale của máy này · " + iPAddress,
				Margin = new Padding(0, 5, 0, 5)
			});
		}
		clipboardStatus.Text = "Clipboard tự bật sau khi ghép máy Windows.";
		clipboardPage.Controls.Add(clipboardStatus);
		var received = new Button { Text = "Mở thư mục nhận tệp", AutoSize = true };
		received.Click += delegate { OpenFolder(Path.Combine(AppPaths.Root, "Received")); };
		clipboardPage.Controls.Add(Actions(received));
		status.Text = "Nhập tên Tailscale hoặc bấm Tìm máy.";
		status.AutoSize = true;
		status.MaximumSize = new Size(650, 105);
		status.Margin = new Padding(0, 16, 0, 4);
		status.ForeColor = Color.FromArgb(72, 89, 103);
		tableLayoutPanel.Controls.Add(status);
		routeWatch.Interval = 2000;
		routeWatch.Tick += GuardRoute;
		enrollmentTimeout.Interval = 120000;
		enrollmentTimeout.Tick += delegate
		{
			StopEnrollment();
			StartClipboard();
			status.Text = "Đã hết thời gian ghép clipboard. Bấm Ghép máy để thử lại.";
		};
		clipboardWatch.Tick += delegate
		{
			if (link == null && enrollmentListener == null) StartClipboard();
		};
		wakeWatch.Interval = 250;
		wakeWatch.Tick += delegate
		{
			if (wake.WaitOne(0))
			{
				ShowFromTray();
			}
		};
		base.Shown += delegate
		{
			LoadVideoProfile();
			if (layoutRole == "host-video") pages.SelectedIndex = 1;
			if (layoutRole == "clipboard") pages.SelectedIndex = 2;
			ActiveControl = pages;
			wakeWatch.Start();
			if (layoutRole == null)
			{
				CreateTray();
				try
				{
					clipboardSync = new ClipboardSync(this, () => link);
					clipboardSync.Status += line => clipboardStatus.Text = line;
					clipboardSync.Notify += (title, body) => Balloon(title, body);
					clipboardSync.Progress += percent =>
					{
						if (tray != null) tray.Text = percent < 0 ? "May AI Remote" : "May AI Remote · đang chép " + percent + "%";
						if (trayLarge != null) trayLarge.Visible = clipboardSync.HasPendingLarge;
					};
				}
				catch (Exception ex)
				{
					AppLog.Write("Clipboard watcher: " + ex);
					clipboardStatus.Text = ex.GetBaseException().Message;
				}
				StartClipboard();
				clipboardWatch.Start();
			}
			if (startMinimized && tray != null)
			{
				BeginInvoke((Action)Hide);
			}
			else if (startMinimized)
			{
				base.WindowState = FormWindowState.Minimized;
			}
		};
		base.FormClosing += (sender, e) =>
		{
			if (!exiting && tray != null && e.CloseReason == CloseReason.UserClosing)
			{
				e.Cancel = true;
				Hide();
				Balloon("May AI Remote vẫn chạy", "App nằm dưới khay hệ thống để giữ clipboard và kết nối. Chọn Thoát trong menu khay để tắt hẳn.", true);
			}
		};
		base.FormClosed += delegate
		{
			AppLog.Write("Main window closed.");
			StopEnrollment();
			StopSharing();
			StopTypingBridge();
			if (clipboardSync != null)
			{
				clipboardSync.Dispose();
			}
			if (tray != null)
			{
				tray.Visible = false;
				tray.Dispose();
			}
			if (sessionBar != null)
			{
				sessionBar.Dispose();
			}
			clipboardWatch.Dispose();
			routeWatch.Dispose();
			enrollmentTimeout.Dispose();
			wakeWatch.Dispose();
		};
	}

	private bool balloonShown;

	private void CreateTray()
	{
		Icon icon = null;
		try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
		Icon = icon ?? SystemIcons.Application;
		var menu = new ContextMenuStrip();
		menu.Items.Add("Mở May AI Remote", null, delegate { ShowFromTray(); });
		menu.Items.Add("Kết nối / về phiên", null, delegate { ShowFromTray(); desktop.PerformClick(); });
		menu.Items.Add("Ngắt phiên", null, delegate { EndStream(); });
		trayLarge = new ToolStripMenuItem("Gửi tệp lớn đang chờ", null, delegate { if (clipboardSync != null) clipboardSync.SendPendingLarge(); trayLarge.Visible = false; }) { Visible = false };
		menu.Items.Add(trayLarge);
		menu.Items.Add("Thư mục nhận tệp", null, delegate { OpenFolder(Path.Combine(AppPaths.Root, "Received")); });
		menu.Items.Add("Nhật ký", null, delegate { OpenFolder(AppLog.Folder); });
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add("Thoát", null, delegate { ExitApp(); });
		tray = new NotifyIcon { Icon = Icon, Text = "May AI Remote", ContextMenuStrip = menu, Visible = true };
		tray.DoubleClick += delegate { ShowFromTray(); };
		tray.BalloonTipClicked += delegate
		{
			if (clipboardSync != null && clipboardSync.HasPendingLarge)
			{
				clipboardSync.SendPendingLarge();
				trayLarge.Visible = false;
			}
		};
	}

	private void Balloon(string title, string text, bool once = false)
	{
		if (tray == null || (once && balloonShown)) return;
		if (once) balloonShown = true;
		if (clipboardSync != null && trayLarge != null) trayLarge.Visible = clipboardSync.HasPendingLarge;
		tray.ShowBalloonTip(4000, title, text, ToolTipIcon.None);
	}

	private void ShowFromTray()
	{
		Show();
		if (base.WindowState == FormWindowState.Minimized) base.WindowState = FormWindowState.Normal;
		Activate();
	}

	private void ExitApp()
	{
		exiting = true;
		Close();
	}

	private void OpenFolder(string folder)
	{
		try
		{
			Directory.CreateDirectory(folder);
			using (Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })) { }
		}
		catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
	}

	private static FlowLayoutPanel AddPage(TabControl tabs, string name)
	{
		var page = new TabPage(name) { BackColor = Color.White };
		var content = new FlowLayoutPanel {
			Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
			WrapContents = false, Padding = new Padding(16, 12, 16, 12)
		};
		page.Controls.Add(content);
		tabs.TabPages.Add(page);
		return content;
	}

	private static Label SectionLabel(string text)
	{
		Label label = new Label();
		label.Text = text;
		label.AutoSize = true;
		label.Font = new Font("Segoe UI Semibold", 10f);
		label.ForeColor = Color.FromArgb(19, 34, 47);
		label.Margin = new Padding(0, 8, 0, 5);
		return label;
	}

	private static Control Actions(params Control[] controls)
	{
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel();
		flowLayoutPanel.AutoSize = true;
		flowLayoutPanel.WrapContents = true;
		flowLayoutPanel.Margin = new Padding(0, 0, 0, 5);
		FlowLayoutPanel flowLayoutPanel2 = flowLayoutPanel;
		foreach (Control control in controls)
		{
			Button button = control as Button;
			if (button != null && button.FlatStyle != FlatStyle.Flat)
			{
				button.FlatStyle = FlatStyle.Flat;
				button.BackColor = Color.White;
				button.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 223);
				button.ForeColor = Color.FromArgb(31, 50, 65);
				button.Padding = new Padding(5, 1, 5, 1);
			}
			flowLayoutPanel2.Controls.Add(control);
		}
		return flowLayoutPanel2;
	}

	private static Control Row(string label, params Control[] controls)
	{
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel();
		flowLayoutPanel.AutoSize = true;
		flowLayoutPanel.WrapContents = false;
		flowLayoutPanel.Margin = new Padding(0, 1, 0, 1);
		FlowLayoutPanel flowLayoutPanel2 = flowLayoutPanel;
		flowLayoutPanel2.Controls.Add(new Label
		{
			Text = label,
			Width = 195,
			TextAlign = ContentAlignment.MiddleLeft,
			Height = 28
		});
		foreach (Control control in controls)
		{
			if (control is ComboBox && control.Width < 72)
			{
				control.Width = 72;
			}
			flowLayoutPanel2.Controls.Add(control);
		}
		return flowLayoutPanel2;
	}

	private async void OpenDesktop()
	{
		desktop.Enabled = false;
		try
		{
			string host = SelectedTarget();
			string chosen = StreamResolution();
			int frameRate = int.Parse((string)fps.SelectedItem);
			bool game = mode.SelectedIndex == 1;
			bool overlay = stats.Checked;
			string quality = (string)bitrate.SelectedItem;
			status.Text = "Đang kiểm tra đường truyền trực tiếp…";
			string target = await Task.Run(() => PrivateRoute.ResolvePeer(host));
			string route = await Task.Run(() => PrivateRoute.EndpointOf(PrivateRoute.RequireDirect(target)));
			SaveVideoProfile(target);
			await PrepareVideo();
			if (Process.GetProcessesByName("Moonlight").Length != 0)
			{
				throw new IOException("Hãy ngắt phiên đang mở trước khi kết nối máy khác.");
			}
			string format = (string)codec.SelectedItem;
			string args = StreamArguments(target, chosen, frameRate, game, overlay, quality, showSessionBar.Checked, format);
			videoProcess = LaunchVideo(args, frameRate, chosen, game, quality, route, format, showSessionBar.Checked);
			if (sessionBar != null)
			{
				sessionBar.Dispose();
			}
			sessionBar = new SessionBar(videoProcess, GoLocal, EndStream, showSessionBar.Checked, OpenRemoteTaskManager);
			videoPeer = target;
			routeMisses = 0;
			routeWatch.Start();
			desktop.Text = "Về phiên";
			endSession.Visible = true;
			UseClipboardPeer(target);
			StartTypingBridge(game);
			AppLog.Write("Session started: " + chosen + "@" + frameRate + ", " + (game ? "game" : "work") + ", route " + route);
			status.Text = "Ctrl+Alt+Shift+D về máy này. Ctrl+Alt+Shift+Q ngắt phiên.";
		}
		catch (Exception ex)
		{
			status.Text = ex.GetBaseException().Message;
		}
		finally
		{
			desktop.Enabled = true;
		}
	}

	private void GoLocal()
	{
		if (sessionBar == null || !sessionBar.GoLocal())
		{
			status.Text = "Bấm Ctrl+Alt+Shift+D trong phiên để về máy này.";
			return;
		}
		Show();
		base.WindowState = FormWindowState.Normal;
		Activate();
		status.Text = "Phiên vẫn kết nối. Bấm Về phiên để quay lại.";
	}

	private void EndStream()
	{
		try
		{
			Process process = videoProcess;
			if (process != null && !process.HasExited)
			{
				status.Text = (process.CloseMainWindow() ? "Đang ngắt phiên…" : "Quay lại phiên và bấm Ctrl+Alt+Shift+Q để thoát.");
			}
		}
		catch (InvalidOperationException)
		{
		}
	}

	private async Task<string> OpenRemoteTaskManager()
	{
		ClipboardLink session = link;
		if (session == null || videoProcess == null || videoProcess.HasExited || clipboardPeer != videoPeer)
		{
			return "Clipboard chưa kết nối với máy này. Hãy kiểm tra ghép máy và Tailscale.";
		}
		try
		{
			await Task.Run(delegate
			{
				session.Send(new ClipItem
				{
					OpenTaskManager = true
				});
			});
			return "Đã yêu cầu mở Trình quản lý tác vụ.";
		}
		catch (Exception)
		{
			return "Máy kia chưa nhận thao tác. Kiểm tra phiên và phiên bản của hai máy.";
		}
	}

	internal static string StreamArguments(string target, string size, int frames, bool game, bool overlay, string quality, bool toolbar = true, string format = null)
	{
		IPAddress address;
		if (!IPAddress.TryParse(target, out address) || !ClipboardLink.IsTailnet(address))
		{
			throw new ArgumentException("Máy đích không hợp lệ.");
		}
		if (!Regex.IsMatch(size, "^[0-9]{3,4}x[0-9]{3,4}$") || frames < 30 || frames > 240)
		{
			throw new ArgumentException("Cấu hình video không hợp lệ.");
		}
		string text = "stream --resolution " + size + " --fps " + frames + " --display-mode " + (toolbar ? "borderless" : "fullscreen") + " --capture-system-keys always --video-decoder auto " + (game ? "--no-absolute-mouse --no-frame-pacing --no-vsync" : "--absolute-mouse --frame-pacing --vsync");
		if (overlay)
		{
			text += " --performance-overlay";
		}
		if (format == "HEVC" || format == "H.264")
		{
			text = text + " --video-codec " + format;
		}
		int result;
		if (int.TryParse(quality, out result) && result >= 10 && result <= 150)
		{
			text = text + " --bitrate " + result * 1000;
		}
		return string.Concat(text, " ", address, " Desktop");
	}

	private string StreamResolution()
	{
		if (resolution.Text == "Theo màn máy này")
		{
			Rectangle bounds = Screen.FromControl(this).Bounds;
			return (bounds.Width & -2) + "x" + (bounds.Height & -2);
		}
		string text = resolution.Text.Trim().ToLowerInvariant().Replace("×", "x");
		string[] array = text.Split('x');
		int result;
		int result2;
		if (array.Length != 2 || !int.TryParse(array[0], out result) || !int.TryParse(array[1], out result2) || result < 640 || result > 7680 || result2 < 360 || result2 > 4320 || result % 2 != 0 || result2 % 2 != 0)
		{
			throw new ArgumentException("Nhập độ phân giải dạng 2560x1600, dùng hai số chẵn.");
		}
		return result + "x" + result2;
	}

	private async Task PrepareVideo()
	{
		if (moonlightPath == null)
		{
			status.Text = "Đang chuẩn bị bộ nhận hình…";
			moonlightPath = await Task.Run((Func<string>)VideoClient.Prepare);
		}
	}

	private async Task PairVideo(Button button)
	{
		button.Enabled = false;
		try
		{
			string selected = SelectedTarget();
			string target = await Task.Run(delegate
			{
				string result = PrivateRoute.ResolvePeer(selected);
				PrivateRoute.RequireDirect(result);
				return result;
			});
			await PrepareVideo();
			if (Process.GetProcessesByName("Moonlight").Length != 0)
			{
				throw new IOException("Hãy đóng Moonlight trước khi ghép máy.");
			}
			string pairingPin = ClipboardEnrollment.CreatePin();
			BeginEnrollment(target, pairingPin);
			SaveVideoProfile(target);
			Process.Start(new ProcessStartInfo(moonlightPath, "pair --pin " + pairingPin + " " + target)
			{
				WorkingDirectory = Path.GetDirectoryName(moonlightPath)
			});
			status.Text = "Nhập PIN " + pairingPin + " trong mục Máy được phép trên máy kia.";
		}
		catch (Exception ex)
		{
			StopEnrollment();
			status.Text = ex.GetBaseException().Message;
		}
		finally
		{
			button.Enabled = true;
		}
	}

	private async Task<string> ApprovePair(string pinValue, string device)
	{
		string partner = await Task.Run(() => LocalEngine.Approve(pinValue, device));
		string secret;
		try
		{
			secret = await Task.Run(() => ClipboardEnrollment.Deliver(pinValue, partner));
		}
		catch (Exception)
		{
			return "Đã ghép video. Chưa nhận được xác nhận ghép clipboard từ thiết bị kia.";
		}
		ClipboardEnrollment.Remember(partner, secret);
		UseClipboardPeer(partner);
		return (link != null) ? "Đã ghép video và clipboard." : ("Đã ghép video. " + clipboardStatus.Text);
	}

	private string SelectedTarget()
	{
		RemoteDevice remoteDevice = server.SelectedItem as RemoteDevice;
		return (remoteDevice != null) ? remoteDevice.Address : server.Text.Trim();
	}

	private static bool IsApprovedPeer(string value)
	{
		IPAddress address;
		return IPAddress.TryParse(value, out address) && ClipboardLink.IsTailnet(address) && File.Exists(LocalEngine.ApprovedMarker(address.ToString()));
	}

	private void ShowDeviceAccess(bool mobileOnly)
	{
		using (DeviceAccessWindow deviceAccessWindow = new DeviceAccessWindow(ApprovePair, mobileOnly))
		{
			deviceAccessWindow.DeviceRevoked += delegate(string address)
			{
				if (clipboardPeer == address || clipboardTarget == address)
				{
					StopSharing();
					clipboardTarget = address;
				}
				ClipboardEnrollment.Forget(address);
				if (clipboardTarget == address) clipboardTarget = null;
			};
			deviceAccessWindow.ShowDialog(this);
		}
	}

	private void BeginEnrollment(string target, string pairingPin)
	{
		StopEnrollment();
		StopSharing();
		IPAddress iPAddress = ClipboardLink.FindLocal();
		IPAddress host = IPAddress.Parse(target);
		if (iPAddress == null)
		{
			throw new IOException("Không thấy địa chỉ mạng riêng của máy này.");
		}
		string receiveRoot = Path.Combine(AppPaths.Root, "Enrollment");
		ClipboardLink listener = null;
		listener = new ClipboardLink(iPAddress, host, 21421, ClipboardEnrollment.Key(pairingPin, host, iPAddress), receiveRoot, delegate(ClipItem item)
		{
			if (item.Files != null || item.Text == null)
			{
				throw new IOException("Gói ghép không hợp lệ.");
			}
			try
			{
				ClipboardLink.ParseCode(item.Text);
			}
			catch (ArgumentException)
			{
				throw new IOException("Gói ghép không hợp lệ.");
			}
			try
			{
				Invoke((Action)delegate
				{
					if (enrollmentListener != listener)
					{
						throw new InvalidOperationException();
					}
					ClipboardEnrollment.Remember(target, item.Text);
					StopEnrollment();
					UseClipboardPeer(target);
					status.Text = "Đã ghép clipboard.";
				});
			}
			catch (Exception innerException)
			{
				throw new IOException("Máy nhận chưa lưu được cấu hình ghép.", innerException);
			}
		}, () => PrivateRoute.DirectNow(target), false);
		listener.Start();
		enrollmentListener = listener;
		enrollmentTimeout.Start();
	}

	private void StopEnrollment()
	{
		enrollmentTimeout.Stop();
		ClipboardLink clipboardLink = enrollmentListener;
		enrollmentListener = null;
		if (clipboardLink != null)
		{
			clipboardLink.Dispose();
		}
	}

	private Process LaunchVideo(string arguments, int frames, string size, bool game, string quality, string route, string codecName, bool toolbar)
	{
		string text = Path.Combine(AppPaths.Root, "Sessions");
		Directory.CreateDirectory(text);
		string path = Path.Combine(text, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + frames + "fps.log");
		File.WriteAllLines(path, new string[7]
		{
			"Requested FPS: " + frames,
			"Stream resolution: " + size,
			"Control mode: " + (game ? "Chơi game" : "Làm việc"),
			"Requested bitrate: " + quality,
			"Route kind: Direct " + route,
			"Video codec preference: " + codecName,
			"Display mode: " + (toolbar ? "borderless" : "fullscreen")
		});
		Process proc = new Process
		{
			StartInfo = new ProcessStartInfo(moonlightPath, arguments)
			{
				WorkingDirectory = Path.GetDirectoryName(moonlightPath),
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true
			}
		};
		object gate = new object();
		Action<string> append = delegate(string line)
		{
			try
			{
				lock (gate)
				{
					File.AppendAllText(path, line + Environment.NewLine);
				}
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		};
		sessionNote = append;
		DataReceivedEventHandler value = delegate(object sender, DataReceivedEventArgs e)
		{
			if (e.Data != null)
			{
				append(e.Data);
			}
		};
		proc.OutputDataReceived += value;
		proc.ErrorDataReceived += value;
		proc.Exited += delegate
		{
			try
			{
				proc.WaitForExit();
				append("Session exit code: " + proc.ExitCode);
			}
			catch (InvalidOperationException)
			{
			}
		};
		proc.Start();
		proc.BeginOutputReadLine();
		proc.BeginErrorReadLine();
		proc.EnableRaisingEvents = true;
		return proc;
	}

	private async void GuardRoute(object sender, EventArgs args)
	{
		Process process = videoProcess;
		if (process == null || process.HasExited)
		{
			routeWatch.Stop();
			StopTypingBridge();
			if (link == null) clipboardTarget = null;
			if (sessionBar != null)
			{
				sessionBar.Dispose();
				sessionBar = null;
			}
			desktop.Text = "Kết nối";
			endSession.Visible = false;
			if (status.Text == "Đang ngắt phiên…")
			{
				status.Text = "Đã ngắt phiên. Các ứng dụng trên máy nhận vẫn mở.";
			}
		}
		else
		{
			if (watching)
			{
				return;
			}
			watching = true;
			try
			{
				string destination = videoPeer;
				bool direct;
				try
				{
					direct = await Task.Run(() => PrivateRoute.DirectNow(destination));
				}
				catch (Exception)
				{
					direct = false;
				}
				if (direct)
				{
					routeMisses = 0;
				}
				else if (++routeMisses >= 2 && videoProcess == process && !process.HasExited)
				{
					if (sessionNote != null)
					{
						sessionNote("Route interruption: direct path lost");
					}
					if (!process.CloseMainWindow())
					{
						process.Kill();
					}
					status.Text = "Đã dừng phiên vì đường truyền trực tiếp bị mất.";
				}
			}
			catch (InvalidOperationException)
			{
			}
			finally
			{
				watching = false;
			}
		}
	}

	private async Task<bool> EnableIncoming(bool useCurrentDisplay, Button button)
	{
		button.Enabled = false;
		try
		{
			status.Text = "Đang cài các thành phần của May AI Remote…";
			switch (await Task.Run(() => Installer.Run("host", null, useCurrentDisplay)))
			{
			case 12:
				status.Text = "Đăng nhập Tailscale rồi thử lại.";
				return false;
			default:
			{
				string path = Path.Combine(AppPaths.Install, "install-status.txt");
				status.Text = (File.Exists(path) ? File.ReadLines(path).LastOrDefault() : "Cài đặt chưa hoàn tất.");
				return false;
			}
			case 0:
				status.Text = "Đã bật nhận kết nối trên máy này.";
				return true;
			}
		}
		catch (Exception ex)
		{
			status.Text = ex.GetBaseException().Message;
			return false;
		}
		finally
		{
			button.Enabled = true;
		}
	}

	private async Task SetHostMode(Button button)
	{
		Match value = Regex.Match(hostMode.Text.Trim(), "^(\\d{3,4})[x×](\\d{3,4})@(\\d{2,3})$");
		if (!value.Success)
		{
			status.Text = "Nhập chế độ màn ảo dạng 2560x1600@165.";
			return;
		}
		button.Enabled = false;
		try
		{
			status.Text = await Task.Run(delegate
			{
				string text = Path.Combine(AppPaths.Install, "DisplayMode.ps1");
				string arguments = "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + text + "\" -Apply -Width " + value.Groups[1].Value + " -Height " + value.Groups[2].Value + " -Refresh " + value.Groups[3].Value;
				using (Process process = Process.Start(new ProcessStartInfo("powershell.exe", arguments)
				{
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = true,
					RedirectStandardError = true
				}))
				{
					Task<string> task = process.StandardOutput.ReadToEndAsync();
					Task<string> task2 = process.StandardError.ReadToEndAsync();
					if (!process.WaitForExit(10000))
					{
						process.Kill();
						throw new IOException("Windows chưa phản hồi khi đổi màn ảo.");
					}
					if (process.ExitCode != 0)
					{
						throw new IOException("Chế độ màn ảo không được Windows chấp nhận. " + task2.Result.Split('\n')[0]);
					}
					return "Đã áp dụng " + value.Value + " cho màn ảo.";
				}
			});
		}
		catch (Exception ex)
		{
			status.Text = ex.GetBaseException().Message;
		}
		finally
		{
			button.Enabled = true;
		}
	}

	private void UseClipboardPeer(string target)
	{
		clipboardTarget = target;
		if (link != null && clipboardPeer != target) StopSharing();
		StartClipboard();
	}

	private void SaveVideoProfile(string target)
	{
		Directory.CreateDirectory(AppPaths.Root);
		string[] contents = new string[9]
		{
			target,
			resolution.Text.Trim(),
			(string)fps.SelectedItem,
			mode.SelectedIndex.ToString(),
			(string)bitrate.SelectedItem,
			stats.Checked.ToString(),
			showSessionBar.Checked.ToString(),
			(string)codec.SelectedItem,
			typingBridgeOption.Checked.ToString()
		};
		string text = Path.Combine(AppPaths.Root, "video-profile.txt");
		string text2 = text + ".new";
		File.WriteAllLines(text2, contents);
		if (File.Exists(text))
		{
			File.Replace(text2, text, null);
		}
		else
		{
			File.Move(text2, text);
		}
		lastVideoTarget = target;
	}

	private void LoadVideoProfile()
	{
		string path = Path.Combine(AppPaths.Root, "video-profile.txt");
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			string[] array = File.ReadAllLines(path);
			if (array.Length >= 6 && array.Length <= 9)
			{
				server.Text = array[0];
				lastVideoTarget = array[0];
				resolution.Text = ((array[1] == "Theo màn laptop") ? "Theo màn máy này" : array[1]);
				if (fps.Items.Contains(array[2]))
				{
					fps.SelectedItem = array[2];
				}
				mode.SelectedIndex = ((array[3] == "1") ? 1 : 0);
				if (bitrate.Items.Contains(array[4]))
				{
					bitrate.SelectedItem = array[4];
				}
				stats.Checked = array[5] == "True";
				if (array.Length >= 7)
				{
					showSessionBar.Checked = array[6] == "True";
				}
				if (array.Length >= 8 && codec.Items.Contains(array[7]))
				{
					codec.SelectedItem = array[7];
				}
				if (array.Length == 9)
				{
					typingBridgeOption.Checked = array[8] != "False";
				}
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private void StartClipboard()
	{
		if (link != null || enrollmentListener != null) return;
		try
		{
			string[] profile = ClipboardEnrollment.ReadProfile(clipboardTarget);
			if (profile == null)
			{
				clipboardStatus.Text = "Clipboard tự bật sau khi ghép máy Windows.";
				return;
			}
			if (AppPaths.Role == "host" && clipboardTarget == null && profile[0] != lastVideoTarget && !IsApprovedPeer(profile[0]))
			{
				clipboardStatus.Text = "Clipboard tự bật sau khi ghép máy Windows.";
				return;
			}
			IPAddress local = ClipboardLink.FindLocal();
			if (local == null)
			{
				clipboardStatus.Text = "Đang chờ Tailscale để tự bật clipboard.";
				return;
			}
			IPAddress other;
			if (!IPAddress.TryParse(profile[0], out other) || !ClipboardLink.IsTailnet(other) || local.Equals(other))
			{
				throw new IOException("Địa chỉ máy đã ghép không hợp lệ. Hãy ghép lại.");
			}
			string receiveRoot = Path.Combine(AppPaths.Root, "Received");
			ClipboardLink next = null;
			next = new ClipboardLink(local, other, ClipboardLink.Port, ClipboardLink.ParseCode(profile[1]), receiveRoot, delegate(ClipItem item)
			{
				if (base.IsDisposed)
				{
					throw new IOException("App đang đóng.");
				}
				try
				{
					Invoke((Action)delegate
					{
						ApplyClipboard(next, item);
					});
				}
				catch (InvalidOperationException)
				{
					throw new IOException("Không ghi được vào clipboard của phiên Windows.");
				}
				catch (TargetInvocationException)
				{
					throw new IOException("Không ghi được vào clipboard của phiên Windows.");
				}
			});
			// Tailscale already encrypts end to end and the link authenticates every connection,
			// so clipboard and typing work on relayed routes too.
			string peerAddress = other.ToString();
			if (AppPaths.Role == "host" && IsApprovedPeer(peerAddress))
			{
				next.InputReceived = HostInjector.Apply;
			}
			int lastPercent = -1;
			next.ReceiveProgress = (done, total) =>
			{
				int percent = total == 0 ? 100 : (int)(done * 100 / total);
				if (percent == lastPercent || base.IsDisposed) return;
				lastPercent = percent;
				BeginInvoke((Action)delegate
				{
					clipboardStatus.Text = "Đang nhận tệp: " + percent + "% (" + ClipboardSync.Size(done) + " / " + ClipboardSync.Size(total) + ")";
					if (tray != null) tray.Text = percent >= 100 ? "May AI Remote" : "May AI Remote · đang nhận " + percent + "%";
				});
			};
			next.Start();
			link = next;
			clipboardPeer = peerAddress;
			if (clipboardTarget != null) ClipboardEnrollment.Remember(clipboardPeer, profile[1]);
			AppLog.Write("Clipboard link up with " + clipboardPeer + (next.InputReceived != null ? " (accepts typing bridge)" : ""));
			clipboardStatus.Text = "Đã bật cho " + clipboardPeer + ". Copy chữ, ảnh, tệp hoặc thư mục ở một máy rồi dán ở máy kia.";
		}
		catch (CryptographicException)
		{
			StopSharing();
			clipboardStatus.Text = "Không mở được mã ghép đã lưu. Hãy ghép lại thiết bị.";
		}
		catch (Exception ex)
		{
			StopSharing();
			AppLog.Write("Clipboard start failed: " + ex.GetBaseException().Message);
			clipboardStatus.Text = ex.GetBaseException().Message;
		}
	}

	private void StopSharing()
	{
		ClipboardLink clipboardLink = link;
		link = null;
		clipboardPeer = null;
		if (clipboardLink != null)
		{
			clipboardLink.Dispose();
			AppLog.Write("Clipboard link stopped.");
		}
		clipboardStatus.Text = "Clipboard tự bật sau khi ghép máy Windows.";
	}

	private void StartTypingBridge(bool game)
	{
		StopTypingBridge();
		if (game || !typingBridgeOption.Checked) return;
		Process stream = videoProcess;
		int pid;
		try { pid = stream.Id; } catch (InvalidOperationException) { return; }
		try
		{
			typingBridge = new KeyboardBridge(() => clipboardPeer == videoPeer ? link : null, () => pid, () => typingBridgeOption.Checked);
			typingBridge.Notice += text =>
			{
				try { BeginInvoke((Action)delegate { status.Text = text; }); } catch (InvalidOperationException) { }
			};
		}
		catch (Exception ex)
		{
			AppLog.Write("Typing bridge start failed: " + ex.Message);
			status.Text = ex.GetBaseException().Message;
		}
	}

	private void StopTypingBridge()
	{
		KeyboardBridge bridge = typingBridge;
		typingBridge = null;
		if (bridge != null) bridge.Dispose();
	}

	private void ApplyClipboard(ClipboardLink session, ClipItem item)
	{
		if (session != link)
		{
			throw new InvalidOperationException();
		}
		if (item.OpenTaskManager)
		{
			if (AppPaths.Role != "host" || !IsApprovedPeer(clipboardPeer))
			{
				throw new IOException("Thiết bị chưa được phép điều khiển.");
			}
			if (!(DateTime.UtcNow - lastTaskManagerRequest >= TimeSpan.FromSeconds(2.0)))
			{
				return;
			}
			ProcessStartInfo processStartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"));
			processStartInfo.UseShellExecute = false;
			using (Process process = Process.Start(processStartInfo))
			{
				if (process == null)
				{
					throw new IOException("Không mở được Trình quản lý tác vụ.");
				}
			}
			lastTaskManagerRequest = DateTime.UtcNow;
			return;
		}
		if (clipboardSync == null)
		{
			throw new IOException("Clipboard của máy nhận chưa sẵn sàng.");
		}
		clipboardSync.Apply(item);
		status.Text = clipboardStatus.Text;
	}
}
internal static class VideoClient
{
	private sealed class PackageClient : WebClient
	{
		protected override WebRequest GetWebRequest(Uri address)
		{
			WebRequest webRequest = base.GetWebRequest(address);
			webRequest.Timeout = 120000;
			HttpWebRequest httpWebRequest = webRequest as HttpWebRequest;
			if (httpWebRequest != null)
			{
				httpWebRequest.ReadWriteTimeout = 120000;
			}
			return webRequest;
		}
	}

	private const string Url = "https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip";

	private const string Hash = "6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF";

	internal static string Prepare()
	{
		return Prepare(Path.Combine(AppPaths.Root, "Video"));
	}

	internal static string PreparedPath()
	{
		string text = Path.Combine(AppPaths.Root, "Video", "Moonlight-6.2.0");
		return Directory.Exists(text) ? FindLauncher(text) : null;
	}

	internal static string Prepare(string root)
	{
		string text = Path.Combine(root, "Moonlight-6.2.0");
		if (Directory.Exists(text))
		{
			return FindLauncher(text);
		}
		if (!Environment.Is64BitOperatingSystem || !string.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"), "AMD64", StringComparison.OrdinalIgnoreCase))
		{
			throw new PlatformNotSupportedException("Bản thử nghiệm này tải engine cho Windows x64.");
		}
		Directory.CreateDirectory(root);
		string text2 = Path.Combine(root, Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(text2);
		try
		{
			string text3 = Path.Combine(text2, "client.zip");
			ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
			using (PackageClient packageClient = new PackageClient())
			{
				packageClient.Headers[HttpRequestHeader.UserAgent] = "MayAiRemote-dev";
				packageClient.DownloadFile("https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip", text3);
			}
			using (SHA256 sHA = SHA256.Create())
			{
				using (FileStream inputStream = File.OpenRead(text3))
				{
					string a = BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "");
					if (!string.Equals(a, "6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF", StringComparison.Ordinal))
					{
						throw new IOException("Bộ stream tải về không khớp SHA-256 của bản phát hành chính thức.");
					}
				}
			}
			string text4 = Path.Combine(text2, "payload");
			ZipFile.ExtractToDirectory(text3, text4);
			FindLauncher(text4);
			try
			{
				Directory.Move(text4, text);
			}
			catch (IOException)
			{
				if (!Directory.Exists(text))
				{
					throw;
				}
			}
			return FindLauncher(text);
		}
		finally
		{
			Directory.Delete(text2, true);
		}
	}

	private static string FindLauncher(string root)
	{
		string[] files = Directory.GetFiles(root, "Moonlight.exe", SearchOption.AllDirectories);
		if (files.Length != 1)
		{
			throw new IOException("Không tìm thấy đúng một Moonlight.exe trong bộ stream.");
		}
		return files[0];
	}
}
internal static class WindowsDisplay
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DisplayDevice
	{
		public int Size;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string DeviceName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceString;

		public uint StateFlags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceID;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceKey;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool EnumDisplayDevices(string name, uint index, ref DisplayDevice result, uint flags);

	internal static bool VirtualPrimary()
	{
		string deviceName = Screen.PrimaryScreen.DeviceName;
		uint num = 0u;
		while (true)
		{
			DisplayDevice result = new DisplayDevice
			{
				Size = Marshal.SizeOf(typeof(DisplayDevice))
			};
			if (!EnumDisplayDevices(deviceName, num, ref result, 0u))
			{
				return false;
			}
			if (result.DeviceID != null && result.DeviceID.IndexOf("MTT1337", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				break;
			}
			num++;
		}
		return true;
	}

	internal static string Describe()
	{
		Rectangle bounds = Screen.PrimaryScreen.Bounds;
		return (VirtualPrimary() ? "Màn hình ảo chính" : "Màn hình Windows chính") + " · " + bounds.Width + " × " + bounds.Height;
	}
}
