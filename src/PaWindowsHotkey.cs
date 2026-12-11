using System;
using System.Runtime.InteropServices;
using System.Threading;

internal static class PaWindowsHotkey
{
    private const uint KeyDown = 0x0100;
    private const int F3 = 0x72;
    private static readonly UIntPtr HookId = new UIntPtr(0x464D27);
    private static readonly Subclass Callback = OnMessage;
    private static IntPtr _hooked;
    private static IntPtr _previousForeground;
    private static int _pressed;
    private static bool _held;

    internal static bool Read()
    {
        var window = GetForegroundWindow();
        uint owner = 0;
        uint thread = window == IntPtr.Zero ? 0 : GetWindowThreadProcessId(window, out owner);
        if (thread == 0 || owner != (uint)Environment.ProcessId)
        {
            Interlocked.Exchange(ref _pressed, 0);
            _held = false;
            _previousForeground = IntPtr.Zero;
            return false;
        }

        if (thread == GetCurrentThreadId() && window != _hooked)
        {
            if (_hooked != IntPtr.Zero) RemoveWindowSubclass(_hooked, Callback, HookId);
            _hooked = SetWindowSubclass(window, Callback, HookId, UIntPtr.Zero) ? window : IntPtr.Zero;
        }

        short key = GetAsyncKeyState(F3);
        bool held = (key & 0x8000) != 0;
        bool pressed = Interlocked.Exchange(ref _pressed, 0) != 0
            || window == _previousForeground && ((key & 1) != 0 || held && !_held);
        _previousForeground = window;
        _held = held;
        return pressed;
    }

    private static IntPtr OnMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr state)
    {
        if (message == KeyDown && wParam.ToUInt64() == F3 && (lParam.ToInt64() & (1L << 30)) == 0)
            Interlocked.Exchange(ref _pressed, 1);
        return DefSubclassProc(window, message, wParam, lParam);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr Subclass(IntPtr hWnd, uint message, UIntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr state);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr window, Subclass callback, UIntPtr id, UIntPtr state);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(IntPtr window, Subclass callback, UIntPtr id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
}
