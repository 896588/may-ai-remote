using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal sealed class ClipboardCopyIntent : IDisposable {
    private const int KeyboardLowLevel = 13;
    private const int KeyDown = 0x0100;
    private const int Control = 0x11;
    private const int Alt = 0x12;
    private const int Shift = 0x10;
    private const int KeyC = 0x43;
    private const int KeyX = 0x58;
    private readonly KeyboardCallback callback;
    private IntPtr hook;

    private delegate IntPtr KeyboardCallback(int code, IntPtr message, IntPtr information);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, KeyboardCallback callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr information);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string module);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    internal ClipboardCopyIntent(CopyGate gate) {
        callback = (code, message, information) => {
            if (code >= 0 && message.ToInt64() == KeyDown) {
                int key = Marshal.ReadInt32(information);
                if ((key == KeyC || key == KeyX) && Down(Control) && !Down(Alt) && !Down(Shift))
                    gate.Arm(GetClipboardSequenceNumber(), Stopwatch.GetTimestamp());
            }
            return CallNextHookEx(hook, code, message, information);
        };
        hook = SetWindowsHookEx(KeyboardLowLevel, callback, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Không theo dõi được thao tác copy của Windows.");
    }

    private static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

    public void Dispose() {
        if (hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }
}

internal sealed class CopyGate {
    private static readonly long Settle = Stopwatch.Frequency * 70 / 1000;
    private static readonly long Timeout = Stopwatch.Frequency * 900 / 1000;
    private bool pending;
    private uint baseline;
    private uint candidate;
    private long started;
    private long changed;

    internal bool Pending { get { return pending; } }

    internal void Arm(uint sequence, long now) {
        pending = true;
        baseline = candidate = sequence;
        started = changed = now;
    }

    internal void Cancel() { pending = false; }

    internal bool Ready(uint sequence, long now) {
        if (pending && now - started >= Timeout) Cancel();
        if (!pending || sequence == baseline) return false;
        if (sequence != candidate) {
            candidate = sequence;
            changed = now;
        }
        return now - changed >= Settle;
    }
}
