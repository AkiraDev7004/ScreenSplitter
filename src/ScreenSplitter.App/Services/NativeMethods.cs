// ============================================================================
//  ScreenSplitter - Win32 helpers used by the GUI
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
using System.Runtime.InteropServices;

namespace ScreenSplitter.App.Services;

internal static class NativeMethods
{
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr hObject);

    public const int WM_HOTKEY = 0x0312;
    public const int WM_DISPLAYCHANGE = 0x007E;
    public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
    public const uint VK_F12 = 0x7B;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hWnd, int index);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    /// <summary>
    /// True if the user is in a game or a fullscreen video. SHQueryUserNotificationState is
    /// no help: the picture of the split display itself counts as a fullscreen program there.
    /// </summary>
    public static bool IsFullscreenProgramActive()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || !GetWindowRect(window, out var r)) return false;
        GetWindowThreadProcessId(window, out uint process);
        GetWindowThreadProcessId(GetShellWindow(), out uint shell);
        const int GWL_STYLE = -16, WS_CAPTION = 0x00C00000;
        if (process == shell || (GetWindowLongW(window, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false; // desktop, normal or maximized window
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfoW(MonitorFromWindow(window, 2), ref info) &&
               r.Left <= info.Monitor.Left && r.Top <= info.Monitor.Top && r.Right >= info.Monitor.Right && r.Bottom >= info.Monitor.Bottom;
    }
}
