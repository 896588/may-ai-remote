using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Small file log: %LOCALAPPDATA%\MayAiRemote\Logs\app-YYYYMMDD.log, kept 14 days.
internal static class AppLog {
    private static readonly object Gate = new object();
    internal static string Folder = Path.Combine(AppPaths.Root, "Logs");

    internal static void Write(string message) {
        try {
            lock (Gate) {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, "app-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " [" + Process.GetCurrentProcess().Id + "] " + message + Environment.NewLine, new UTF8Encoding(false));
            }
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    internal static void Prune() {
        try {
            if (!Directory.Exists(Folder)) return;
            foreach (string file in Directory.GetFiles(Folder, "app-*.log"))
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-14)) File.Delete(file);
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

// Vietnamese input methods that type by swallowing keys and injecting Backspace + Unicode.
internal static class VietComposer {
    private static readonly string[] Names = { "EVKey", "EVKey32", "EVKey64", "UniKey", "UniKeyNT", "UniKeyNT64", "UniKey64", "OpenKey", "OpenKey64", "GoTiengViet" };
    internal static bool IsComposer(string processName) { return Names.Contains(processName, StringComparer.OrdinalIgnoreCase); }
    internal static bool Running() {
        foreach (string name in Names) {
            var found = Process.GetProcessesByName(name);
            bool any = found.Length != 0;
            foreach (var p in found) p.Dispose();
            if (any) return true;
        }
        return false;
    }
}

internal struct KeyEvent {
    internal ushort Vk, Scan;
    internal bool Up, Injected, Extended;
    internal bool Shortcut; // Ctrl, Alt or Win held
    internal bool Shift;
}

// Decides, per keyboard event, whether it goes to the stream window (Moonlight) or through the
// ordered typing bridge. Pure logic so it can be tested without a hook.
internal sealed class KeyRouter {
    internal const ushort VkBack = 0x08, VkPacket = 0xE7;
    private readonly HashSet<ushort> bridged = new HashSet<ushort>();

    internal static bool IsModifier(ushort vk) {
        return vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C;
    }

    // Returns true to swallow the event (our hook returns 1). downstreamSwallowed runs the rest of the
    // hook chain, where the input method lives, and reports whether it swallowed the key.
    internal bool Route(KeyEvent e, bool active, Func<bool> downstreamSwallowed, Action<InputFrame> emit) {
        if (e.Injected) {
            if (!active) return false;
            if (e.Vk == VkPacket) {
                if (!e.Up) emit(InputFrame.Chars(((char)e.Scan).ToString()));
                return true;
            }
            emit(InputFrame.Key(e.Vk, e.Scan, e.Up, e.Extended, false));
            return true;
        }
        if (e.Up && bridged.Remove(e.Vk)) {
            downstreamSwallowed();
            emit(InputFrame.Key(e.Vk, e.Scan, true, e.Extended, e.Shift));
            return true;
        }
        if (!active || e.Up || IsModifier(e.Vk) || e.Shortcut) return false;
        if (downstreamSwallowed()) return false;
        bridged.Add(e.Vk);
        emit(InputFrame.Key(e.Vk, e.Scan, false, e.Extended, e.Shift));
        return true;
    }

    internal void Reset() { bridged.Clear(); }
}

// Controlling machine: while the session window is in front and a Vietnamese input method runs,
// sends typed keys and the input method's Unicode output through the paired channel in order.
internal sealed class KeyboardBridge : IDisposable {
    private const int KeyboardLowLevel = 13;
    private const uint Injected = 0x10, Extended = 0x01;
    private readonly HookProc callback;
    private readonly KeyRouter router = new KeyRouter();
    private readonly Func<int> streamProcess;
    private readonly Func<bool> enabled;
    private readonly Func<ClipboardLink> link;
    private readonly BlockingCollection<InputFrame> queue = new BlockingCollection<InputFrame>(4096);
    private readonly Thread sender;
    private readonly System.Threading.Timer maintenance;
    private volatile InputSender channel;
    private volatile bool composer;
    private volatile bool disposed;
    private IntPtr hook;
    internal event Action<string> Notice;

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr information);
    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLowLevel { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr information);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string module);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    internal KeyboardBridge(Func<ClipboardLink> link, Func<int> streamProcess, Func<bool> enabled) {
        this.link = link; this.streamProcess = streamProcess; this.enabled = enabled;
        callback = Hook;
        hook = SetWindowsHookEx(KeyboardLowLevel, callback, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Không bật được cầu gõ tiếng Việt.");
        sender = new Thread(Pump) { IsBackground = true, Name = "typing-bridge" };
        sender.Start();
        maintenance = new System.Threading.Timer(_ => Maintain(), null, 0, 2000);
    }

    internal bool Connected { get { var c = channel; return c != null && !c.Closed; } }
    internal bool ComposerRunning { get { return composer; } }

    private bool Active() {
        if (!composer || !Connected || !enabled()) return false;
        uint pid;
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        return pid != 0 && pid == (uint)streamProcess();
    }

    private IntPtr Hook(int code, IntPtr message, IntPtr information) {
        if (code < 0 || disposed) return CallNextHookEx(hook, code, message, information);
        var raw = (KbdLowLevel)Marshal.PtrToStructure(information, typeof(KbdLowLevel));
        int msg = message.ToInt32();
        var e = new KeyEvent {
            Vk = (ushort)raw.Vk, Scan = (ushort)raw.Scan,
            Up = msg == 0x0101 || msg == 0x0105,
            Injected = (raw.Flags & Injected) != 0,
            Extended = (raw.Flags & Extended) != 0,
            Shortcut = Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C),
            Shift = Down(0x10)
        };
        bool called = false;
        IntPtr result = IntPtr.Zero;
        Func<bool> downstream = () => {
            if (!called) { result = CallNextHookEx(hook, code, message, information); called = true; }
            return result != IntPtr.Zero;
        };
        bool swallow;
        try { swallow = router.Route(e, Active(), downstream, Enqueue); }
        catch (Exception error) { AppLog.Write("Typing bridge hook: " + error.Message); swallow = false; }
        if (swallow) return (IntPtr)1;
        return called ? result : CallNextHookEx(hook, code, message, information);
    }

    private static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

    private void Enqueue(InputFrame frame) {
        if (!queue.TryAdd(frame)) AppLog.Write("Typing bridge queue full; key dropped.");
    }

    private void Pump() {
        foreach (var frame in queue.GetConsumingEnumerable()) {
            for (int attempt = 0; attempt < 2; attempt++) {
                var c = channel;
                try {
                    if (c == null || c.Closed) { c = Open(); if (c == null) break; }
                    c.Send(frame);
                    break;
                } catch (Exception error) {
                    AppLog.Write("Typing bridge send failed: " + error.Message);
                    channel = null;
                    if (attempt == 1) Raise("Mất kênh gõ tiếng Việt; phím đang đi đường thường.");
                }
            }
        }
    }

    private readonly object opening = new object();

    private InputSender Open() {
        lock (opening) {
            var existing = channel;
            if (existing != null && !existing.Closed) return existing;
            var current = link();
            if (current == null) return null;
            var opened = current.OpenInput();
            channel = opened;
            return opened;
        }
    }

    private void Maintain() {
        if (disposed) return;
        try {
            composer = VietComposer.Running();
            if (!Connected && link() != null) {
                Open();
                AppLog.Write("Typing bridge connected.");
            }
        } catch (Exception error) {
            channel = null;
            AppLog.Write("Typing bridge connect failed: " + error.Message);
        }
    }

    private void Raise(string text) { var handler = Notice; if (handler != null) handler(text); }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        maintenance.Dispose();
        if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        queue.CompleteAdding();
        var c = channel;
        channel = null;
        if (c != null) c.Dispose();
    }
}

// Controlled machine: replays bridge frames with SendInput.
internal static class HostInjector {
    internal static readonly IntPtr Tag = new IntPtr(0x4D41494B);
    private const uint KeyUp = 0x0002, ExtendedKey = 0x0001, Unicode = 0x0004;
    private const ushort LeftShift = 0xA0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private static Input Key(ushort vk, ushort scan, uint flags) {
        return new Input { Type = 1, Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Scan = scan, Flags = flags, Extra = Tag } } };
    }

    internal static Input[] Build(InputFrame frame, bool hostShift) {
        var list = new List<Input>();
        if (frame.Kind == InputFrame.TextKind) {
            foreach (char c in frame.Text ?? "") {
                list.Add(Key(0, c, Unicode));
                list.Add(Key(0, c, Unicode | KeyUp));
            }
        } else if (frame.Kind == InputFrame.KeyKind) {
            uint flags = (frame.Up ? KeyUp : 0) | (frame.Extended ? ExtendedKey : 0);
            bool fixShift = !frame.Up && !KeyRouter.IsModifier(frame.Vk) && frame.Shift != hostShift;
            if (fixShift) list.Add(Key(LeftShift, 0x2A, frame.Shift ? 0 : KeyUp));
            list.Add(Key(frame.Vk, frame.Scan, flags));
            if (fixShift) list.Add(Key(LeftShift, 0x2A, frame.Shift ? KeyUp : 0));
        }
        return list.ToArray();
    }

    internal static void Apply(InputFrame frame) {
        var inputs = Build(frame, (GetAsyncKeyState(0x10) & 0x8000) != 0);
        if (inputs.Length == 0) return;
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input)));
        if (sent != inputs.Length) AppLog.Write("SendInput blocked (" + Marshal.GetLastWin32Error() + "): target window may run as administrator or the screen is locked.");
    }
}
