using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ExtendScreen;

public enum ScalingMode
{
    Fit,
    Fill,
    Stretch
}

public static class WindowCapture
{
    public const int DWM_TNP_RECTDESTINATION = 0x00000001;
    public const int DWM_TNP_RECTSOURCE = 0x00000002;
    public const int DWM_TNP_OPACITY = 0x00000004;
    public const int DWM_TNP_VISIBLE = 0x00000008;
    public const int DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    public const int SW_RESTORE = 9;
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    private const uint SPI_GETDESKWALLPAPER = 0x0073;
    private const uint PW_RENDERFULLCONTENT = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PSIZE
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fSourceClientAreaOnly;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("dwmapi.dll")]
    public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);

    [DllImport("dwmapi.dll")]
    public static extern int DwmUnregisterThumbnail(IntPtr thumb);

    [DllImport("dwmapi.dll")]
    public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out PSIZE size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmUpdateThumbnailProperties(IntPtr hThumb, ref DWM_THUMBNAIL_PROPERTIES props);

    public static void MakeClickThroughNoFocus(IntPtr hWnd)
    {
        int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
        SetWindowLong(hWnd, GWL_EXSTYLE, exStyle);
    }

    public static ImageSource? LoadCurrentWallpaper()
    {
        try
        {
            var sb = new StringBuilder(512);
            if (!SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                return null;

            string path = sb.ToString().Trim('\0', ' ');
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource? CaptureWindowSnapshot(IntPtr hWnd)
    {
        try
        {
            if (!IsWindow(hWnd) || IsIconic(hWnd))
                return null;

            if (!GetWindowRect(hWnd, out var rect))
                return null;

            int width = rect.Width;
            int height = rect.Height;
            if (width <= 0 || height <= 0)
                return null;

            using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    bool ok = PrintWindow(hWnd, hdc, PW_RENDERFULLCONTENT);
                    if (!ok)
                        PrintWindow(hWnd, hdc, 0);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            IntPtr hBitmap = bitmap.GetHbitmap();
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }
        catch
        {
            return null;
        }
    }

    public static RECT FitCentered(int srcWidth, int srcHeight, RECT destArea)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || destArea.Width <= 0 || destArea.Height <= 0)
            return destArea;

        double scale = Math.Min((double)destArea.Width / srcWidth, (double)destArea.Height / srcHeight);
        int fittedW = Math.Max(1, (int)(srcWidth * scale));
        int fittedH = Math.Max(1, (int)(srcHeight * scale));

        int offsetX = destArea.Left + (destArea.Width - fittedW) / 2;
        int offsetY = destArea.Top + (destArea.Height - fittedH) / 2;

        return new RECT
        {
            Left = offsetX,
            Top = offsetY,
            Right = offsetX + fittedW,
            Bottom = offsetY + fittedH
        };
    }

    public static RECT CropSourceToFill(int srcWidth, int srcHeight, RECT destArea)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || destArea.Width <= 0 || destArea.Height <= 0)
            return new RECT { Left = 0, Top = 0, Right = Math.Max(1, srcWidth), Bottom = Math.Max(1, srcHeight) };

        double srcAspect = (double)srcWidth / srcHeight;
        double destAspect = (double)destArea.Width / destArea.Height;

        if (srcAspect > destAspect)
        {
            // Source is wider than destination: crop left and right
            int cropW = Math.Max(1, (int)(srcHeight * destAspect));
            int offsetX = (srcWidth - cropW) / 2;
            return new RECT { Left = offsetX, Top = 0, Right = offsetX + cropW, Bottom = srcHeight };
        }
        else
        {
            // Source is taller than destination: crop top and bottom
            int cropH = Math.Max(1, (int)(srcWidth / destAspect));
            int offsetY = (srcHeight - cropH) / 2;
            return new RECT { Left = 0, Top = offsetY, Right = srcWidth, Bottom = offsetY + cropH };
        }
    }
}
