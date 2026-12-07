using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle(Brand.Name)]
[assembly: System.Reflection.AssemblyProduct(Brand.Name)]
[assembly: System.Reflection.AssemblyVersion(Brand.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(Brand.Version + ".0")]
[assembly: System.Reflection.AssemblyInformationalVersion(Brand.Version)]

internal static class Program
{
	[DllImport("user32.dll")]
	private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

	[STAThread]
	private static int Main(string[] args)
	{
		if (args.Length == 1 && args[0] == "--self-test") return SelfTest.Run();
		if (args.Length >= 1 && (args[0] == "--setup-host" || args[0] == "--setup-client"))
		{
			try { return Installer.Run(args[0] == "--setup-host" ? "host" : "client", args.Length == 2 ? args[1] : null); }
			catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, Brand.Name); return 1; }
		}
		if (args.Length == 2 && args[0] == "--test-direct")
		{
			try { Console.WriteLine(PrivateRoute.RequireDirect(PrivateRoute.ResolvePeer(args[1]))); return 0; }
			catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
		}
		if (args.Length == 1 && args[0] == "--probe-local-engine")
		{
			try { LocalEngine.Probe(); Console.WriteLine("PASS: localhost API authenticated and certificate matched."); return 0; }
			catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
		}
		if (args.Length == 1 && args[0] == "--pending-video")
		{
			try { Console.WriteLine("Pending video pairing requests: " + LocalEngine.PendingCount()); return 0; }
			catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
		}
		if (args.Length == 2 && args[0] == "--drop-pending")
		{
			try { Console.WriteLine("Dropped unfinished pairing requests: " + LocalEngine.Cancel(args[1])); return 0; }
			catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
		}
		if (args.Length == 1 && args[0] == "--report-latest")
		{
			string text = SessionMetrics.Latest();
			Console.WriteLine(text);
			return text.Length <= 0 ? 1 : 0;
		}
		if (args.Length == 2 && args[0] == "--prepare-video")
		{
			try { Console.WriteLine(VideoClient.Prepare(Path.GetFullPath(args[1]))); return 0; }
			catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
		}
		if (args.Length == 1 && args[0] == "--check-display")
		{
			SetProcessDpiAwarenessContext(new IntPtr(-4));
			Console.WriteLine(WindowsDisplay.Describe());
			return !WindowsDisplay.VirtualPrimary() ? 1 : 0;
		}
		SetProcessDpiAwarenessContext(new IntPtr(-4));
		Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
		Application.ThreadException += (sender, e) => AppLog.Write("Unhandled UI error: " + e.Exception);
		AppDomain.CurrentDomain.UnhandledException += (sender, e) => AppLog.Write("Fatal error: " + e.ExceptionObject);
		TaskScheduler.UnobservedTaskException += (sender, e) => { AppLog.Write("Background task error: " + e.Exception.GetBaseException().Message); e.SetObserved(); };
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
		L.Use(Settings.Load().Get("language", "vi"));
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
		if (args.Length == 1 && args[0] == "--uninstall") return !Removal.Confirm(null) ? 1 : 0;
		if (Path.GetFileName(Application.ExecutablePath).StartsWith(Brand.Id + "-Setup", StringComparison.OrdinalIgnoreCase))
		{
			Application.Run(new SetupWindow());
			return 0;
		}
		try { Migration.Run(AppPaths.LegacyRoot, AppPaths.Root); }
		catch (Exception ex) { AppLog.Write("Migration failed: " + ex.Message); }
		bool background = args.Contains("--background") || args.Contains("--host-background");
		if (Elevation.Wanted && !Elevation.IsElevated && Elevation.Relaunch(background))
		{
			AppLog.Write("Handed over to the administrator task (" + (background ? Elevation.LogonTask : Elevation.OpenTask) + ").");
			return 0;
		}
		using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + Brand.Id + ".Wake"))
		{
			bool createdNew;
			using (new Mutex(true, "Local\\" + Brand.Id + ".Window", out createdNew))
			{
				AppLog.Write("Start " + Brand.Version + " (" + AppPaths.Role + ")" + (createdNew ? "" : ": another window already runs, handing over") + " args: " + string.Join(" ", args));
				AppLog.Prune();
				if (!createdNew)
				{
					if (!background) wake.Set();
					return 0;
				}
				using (var main = new RemoteWindow(background, wake)) Application.Run(main);
				AppLog.Write("Exit.");
			}
		}
		return 0;
	}

#if LAYOUT_SMOKE
	private static Form CreatePreview(string role, EventWaitHandle wake)
	{
		Theme.Choice = role.EndsWith("-dark") ? "dark" : "light";
		Theme.Refresh();
		role = role.Replace("-dark", "");
		switch (role)
		{
			case "setup": return new SetupWindow();
			case "mobile": return new DeviceAccessWindow((_, __) => Task.FromResult(""), true);
			case "access": return new DeviceAccessWindow((_, __) => Task.FromResult(""), false);
			case "display": return new DisplayChoiceWindow();
			case "password": return new PairingPasswordWindow();
			case "report": return new ReportWindow("Frames per second: 120");
			case "session":
			case "session-expanded": return new SessionBar(null, () => { }, () => { }, true, () => Task.FromResult(""), () => { });
			default: return new RemoteWindow(false, wake, role);
		}
	}
#endif
}

// Shown when the downloaded file is named MayLink-Setup*.exe.
internal sealed class SetupWindow : Form
{
	private readonly Label status;
	private readonly Button install;

	private readonly PasswordInputs password = new PasswordInputs();

	internal SetupWindow()
	{
		Text = L.F("setup.title", Brand.Name);
		Theme.Prepare(this);
		ClientSize = new Size(Theme.Px(620), Theme.Px(640));
		StartPosition = FormStartPosition.CenterScreen;
		var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = Theme.Pad(26, 26, 26, 26), AutoScroll = true };
		layout.Controls.Add(Theme.MakeLabel(Brand.Name, null, 21f, true));
		layout.Controls.Add(Theme.MakeLabel(L.F("about.version", Brand.Version), "muted"));
		bool legacy = Directory.Exists(AppPaths.LegacyRoot);
		layout.Controls.Add(Theme.MakeLabel(legacy ? L.F("setup.migrate", Brand.LegacyName) : L.T("setup.hint"), "muted"));
		var passwordHint = Theme.MakeLabel(PairingPassword.IsSet() ? L.T("setup.password.keep") : L.T("password.hint"), "muted");
		passwordHint.MaximumSize = new Size(Theme.Px(560), 0);
		var passwordTitle = Theme.MakeLabel(L.T("password.title"), null, 0f, true);
		passwordTitle.Margin = Theme.Pad(0, 14, 0, 2);
		layout.Controls.Add(passwordTitle);
		layout.Controls.Add(passwordHint);
		layout.Controls.Add(password);
		install = Theme.MakeButton(L.T("setup.install"), "primary");
		install.Padding = Theme.Pad(18, 6, 18, 6);
		install.Margin = Theme.Pad(0, 14, 0, 0);
		layout.Controls.Add(install);
		status = Theme.MakeLabel("", "muted");
		status.Margin = Theme.Pad(0, 12, 0, 0);
		layout.Controls.Add(status);
		Controls.Add(layout);
		Theme.Apply(this);
		install.Click += async delegate { await Install(); };
	}

	private static bool LegacyUsesCurrentDisplay()
	{
		string path = Path.Combine(AppPaths.LegacyRoot, "App", "display-source.txt");
		return File.Exists(path) && File.ReadAllText(path).Trim() == "current";
	}

	private async Task Install()
	{
		bool keep = PairingPassword.IsSet() && password.Empty;
		string problem = keep ? null : password.Problem();
		if (problem != null) { status.Text = problem; return; }
		install.Enabled = false;
		try
		{
			status.Text = L.F("setup.preparing", Brand.Name);
			string path = Path.Combine(AppPaths.Install, Brand.Exe);
			if (Process.GetProcessesByName(Brand.Id).Any(p => !p.HasExited && p.Id != Process.GetCurrentProcess().Id) && File.Exists(path))
				throw new IOException(L.F("setup.close.running", Brand.Name));
			if (Process.GetProcessesByName(Brand.LegacyId).Length != 0)
				throw new IOException(L.F("setup.close.legacy", Brand.LegacyName));
			string role = AppPaths.Role;
			if (role == "" && Directory.Exists(AppPaths.LegacyRoot))
			{
				string legacyRole = Path.Combine(AppPaths.LegacyRoot, "App", "role.txt");
				if (File.Exists(legacyRole)) role = File.ReadAllText(legacyRole).Trim();
			}
			bool upgrade = role != "";
			if (await Task.Run(() => Installer.Run(role == "host" ? "host" : "client", null, AppPaths.UseCurrentDisplay || LegacyUsesCurrentDisplay(), upgrade)) != 0)
			{
				string log = Path.Combine(AppPaths.Install, "install-status.txt");
				status.Text = File.Exists(log) ? File.ReadLines(log).LastOrDefault() : L.T("setup.incomplete");
			}
			else
			{
				if (!keep) PairingPassword.Save(password.First.Text);
				password.Wipe();
				Process.Start(new ProcessStartInfo(path) { WorkingDirectory = AppPaths.Install });
				Close();
			}
		}
		catch (Exception ex)
		{
			status.Text = ex.GetBaseException().Message;
		}
		finally
		{
			if (!IsDisposed) install.Enabled = true;
		}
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
			throw new PlatformNotSupportedException(L.T("video.x64"));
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
				packageClient.Headers[HttpRequestHeader.UserAgent] = Brand.Id;
				packageClient.DownloadFile("https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip", text3);
			}
			using (SHA256 sHA = SHA256.Create())
			{
				using (FileStream inputStream = File.OpenRead(text3))
				{
					string a = BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "");
					if (!string.Equals(a, "6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF", StringComparison.Ordinal))
					{
						throw new IOException(L.T("video.hash"));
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
			throw new IOException(L.T("video.launcher"));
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
		return (VirtualPrimary() ? L.T("display.virtual.primary") : L.T("display.windows.primary")) + " · " + bounds.Width + " × " + bounds.Height;
	}
}
