using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LocalConverter.App;

internal static class WindowsNotifier
{
    private const int NimAdd = 0x00000000;
    private const int NimDelete = 0x00000002;
    private const int NifIcon = 0x00000002;
    private const int NifInfo = 0x00000010;
    private const int NifGuid = 0x00000020;
    private const int NiifInfo = 0x00000001;
    private const int NiifWarning = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(int dwMessage, ref NotifyIconData lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIconW(IntPtr hInst, string lpszExeFileName, int nIconIndex);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    internal static async Task ShowNotificationAsync(string title, string message, bool warning = false)
    {
        if (!OperatingSystem.IsWindows()) return;
        IntPtr hwnd = IntPtr.Zero;
        IntPtr icon = IntPtr.Zero;
        var added = false;
        var data = new NotifyIconData();
        try
        {
            hwnd = CreateWindowExW(0, "STATIC", "LocalConverterNotify", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return;
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) icon = ExtractIconW(IntPtr.Zero, exe, 0);
            data = new NotifyIconData
            {
                cbSize = Marshal.SizeOf<NotifyIconData>(),
                hWnd = hwnd,
                uID = 1,
                uFlags = NifInfo | NifGuid | (icon != IntPtr.Zero ? NifIcon : 0),
                hIcon = icon,
                szTip = "LocalConverter",
                szInfoTitle = title.Length > 63 ? title[..63] : title,
                szInfo = message.Length > 255 ? message[..255] : message,
                dwInfoFlags = warning ? NiifWarning : NiifInfo,
                guidItem = Guid.NewGuid()
            };
            added = Shell_NotifyIconW(NimAdd, ref data);
            if (added) await Task.Delay(3500);
        }
        catch { }
        finally
        {
            if (added) { try { Shell_NotifyIconW(NimDelete, ref data); } catch { } }
            if (icon != IntPtr.Zero) { try { DestroyIcon(icon); } catch { } }
            if (hwnd != IntPtr.Zero) { try { DestroyWindow(hwnd); } catch { } }
        }
    }

    internal static void RevealInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var args = System.IO.File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch { }
    }
}
