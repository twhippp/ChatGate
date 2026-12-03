using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ChatGate.Services;

public static partial class HotkeyService
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID = 1;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hWnd, int id);

    public static bool Register(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        // Ctrl+Shift+O; another app may already own it, which the caller must report.
        return RegisterHotKey(hwnd, HOTKEY_ID, 0x0002 | 0x0004, (uint)'O');
    }

    public static void Unregister(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        UnregisterHotKey(hwnd, HOTKEY_ID);
    }

    public static void Hook(Window window, Action onToggle)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        source?.AddHook((IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                onToggle();
                handled = true;
            }
            return IntPtr.Zero;
        });
    }
}
