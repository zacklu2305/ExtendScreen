using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ExtendScreen;

public static class WindowLister
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_CLOAKED = 14;
    private const uint WM_GETICON = 0x007F;
    private const int ICON_SMALL2 = 2;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const int GCL_HICON = -14;
    private const int GCL_HICONSM = -34;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtr")]
    private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetClassLong")]
    private static extern IntPtr GetClassLong32(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    public static List<WindowItem> GetOpenWindows(IntPtr ignoreHandle)
    {
        var results = new List<WindowItem>();
        IntPtr shellWindow = GetShellWindow();

        EnumWindows((hWnd, _) =>
        {
            try
            {
                if (hWnd == shellWindow || hWnd == ignoreHandle)
                    return true;

                if (!IsWindowVisible(hWnd))
                    return true;

                int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
                if ((exStyle & WS_EX_TOOLWINDOW) != 0)
                    return true;

                // Skip hidden/cloaked Windows 10/11 background UWP windows
                if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                int length = GetWindowTextLength(hWnd);
                if (length <= 0)
                    return true;

                var sb = new StringBuilder(length + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();
                if (string.IsNullOrEmpty(title))
                    return true;

                results.Add(new WindowItem
                {
                    Handle = hWnd,
                    Title = title,
                    Icon = GetWindowIcon(hWnd)
                });
            }
            catch
            {
                // Skip any window that cannot be inspected
            }

            return true;
        }, IntPtr.Zero);

        return results;
    }

    private static ImageSource? GetWindowIcon(IntPtr hWnd)
    {
        try
        {
            IntPtr hIcon = GetIconHandle(hWnd);
            if (hIcon != IntPtr.Zero)
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(24, 24));
                source.Freeze();
                return source;
            }

            // Fallback: extract icon from the executable file
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != 0)
            {
                using var process = Process.GetProcessById((int)pid);
                string? exePath = process.MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    using Icon? icon = Icon.ExtractAssociatedIcon(exePath);
                    if (icon != null)
                    {
                        var source = Imaging.CreateBitmapSourceFromHIcon(
                            icon.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromWidthAndHeight(24, 24));
                        source.Freeze();
                        return source;
                    }
                }
            }
        }
        catch
        {
            // Some elevated or system apps deny icon access
        }

        return null;
    }

    private static IntPtr GetIconHandle(IntPtr hWnd)
    {
        SendMessageTimeout(hWnd, WM_GETICON, (IntPtr)ICON_SMALL2, IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out IntPtr hIcon);
        if (hIcon != IntPtr.Zero) return hIcon;

        SendMessageTimeout(hWnd, WM_GETICON, (IntPtr)ICON_SMALL, IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out hIcon);
        if (hIcon != IntPtr.Zero) return hIcon;

        SendMessageTimeout(hWnd, WM_GETICON, (IntPtr)ICON_BIG, IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out hIcon);
        if (hIcon != IntPtr.Zero) return hIcon;

        hIcon = GetClassLongPtr(hWnd, GCL_HICONSM);
        if (hIcon != IntPtr.Zero) return hIcon;

        return GetClassLongPtr(hWnd, GCL_HICON);
    }

    private static IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8 ? GetClassLongPtr64(hWnd, nIndex) : GetClassLong32(hWnd, nIndex);
    }
}
