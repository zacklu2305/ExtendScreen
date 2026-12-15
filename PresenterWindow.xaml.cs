using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ExtendScreen;

public partial class PresenterWindow : Window
{
    // Stage 3 switches: change to false (or another ScalingMode) to turn off individually
    public static readonly bool EnableWallpaperIdleScreen = true;
    public static readonly bool EnableFrozenLastFrame = true;
    public static readonly ScalingMode DefaultScalingMode = ScalingMode.Fit;

    private Rectangle _targetBounds;
    private IntPtr _targetHandle = IntPtr.Zero;
    private IntPtr _thumbnailHandle = IntPtr.Zero;
    private ScalingMode _scalingMode;
    private ImageSource? _lastFrame;
    private bool _isFrozen;

    private readonly DispatcherTimer _watchTimer;
    private readonly DispatcherTimer _snapshotTimer;

    public event Action? ReturnedToIdle;

    public PresenterWindow(Rectangle targetBounds, ScalingMode initialMode)
    {
        InitializeComponent();
        _targetBounds = targetBounds;
        _scalingMode = initialMode;

        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _watchTimer.Tick += WatchTimer_Tick;

        _snapshotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
        _snapshotTimer.Tick += SnapshotTimer_Tick;

        SourceInitialized += PresenterWindow_SourceInitialized;
        Loaded += PresenterWindow_Loaded;
        SizeChanged += (_, _) => UpdateThumbnailLayout();
        Closed += PresenterWindow_Closed;
    }

    private void PresenterWindow_SourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            WindowCapture.MakeClickThroughNoFocus(myHandle);
            ApplyBounds(myHandle);
        }
        catch
        {
            // Keep app open
        }
    }

    private void PresenterWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            WindowCapture.MakeClickThroughNoFocus(myHandle);
            ApplyBounds(myHandle);
            LoadWallpaper();
            ShowIdleScreen();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Could not initialize projector window.\n\n{ex.Message}",
                "ExtendScreen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    public void UpdateBounds(Rectangle newBounds)
    {
        try
        {
            _targetBounds = newBounds;
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            if (myHandle != IntPtr.Zero)
            {
                ApplyBounds(myHandle);
                UpdateThumbnailLayout();
            }
        }
        catch
        {
            // Ignore transient display change errors
        }
    }

    public void SetScalingMode(ScalingMode mode)
    {
        _scalingMode = mode;
        ApplyFrozenStretch();
        UpdateThumbnailLayout();
    }

    public bool PresentWindow(IntPtr targetHandle)
    {
        try
        {
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            if (myHandle == IntPtr.Zero)
                return false;

            int hr = WindowCapture.DwmRegisterThumbnail(myHandle, targetHandle, out IntPtr newThumb);
            if (hr != 0 || newThumb == IntPtr.Zero)
            {
                System.Windows.MessageBox.Show(
                    "Could not start live capture for the selected window.",
                    "ExtendScreen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            // Swap thumbnail cleanly before unregistering the old one so there is no flash
            IntPtr oldThumb = _thumbnailHandle;
            _thumbnailHandle = newThumb;
            _targetHandle = targetHandle;
            _isFrozen = false;

            WallpaperImage.Visibility = Visibility.Collapsed;
            FrozenFrameImage.Visibility = Visibility.Collapsed;
            FrozenFrameImage.Source = null;

            ApplyFrozenStretch();
            UpdateThumbnailLayout();

            if (oldThumb != IntPtr.Zero)
            {
                try { WindowCapture.DwmUnregisterThumbnail(oldThumb); } catch { }
            }

            // Capture an initial frame right away in case the user minimizes immediately
            if (EnableFrozenLastFrame)
                _lastFrame = WindowCapture.CaptureWindowSnapshot(_targetHandle);

            _watchTimer.Start();
            _snapshotTimer.Start();
            return true;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Could not start presenting.\n\n{ex.Message}",
                "ExtendScreen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }

    public void ShowIdleScreen()
    {
        try
        {
            _watchTimer.Stop();
            _snapshotTimer.Stop();
            _isFrozen = false;
            _targetHandle = IntPtr.Zero;
            _lastFrame = null;

            UnregisterThumbnail();

            FrozenFrameImage.Visibility = Visibility.Collapsed;
            FrozenFrameImage.Source = null;

            if (EnableWallpaperIdleScreen && WallpaperImage.Source != null)
                WallpaperImage.Visibility = Visibility.Visible;
            else
                WallpaperImage.Visibility = Visibility.Collapsed;
        }
        catch
        {
            // Keep app open
        }
    }

    private void LoadWallpaper()
    {
        if (!EnableWallpaperIdleScreen)
        {
            WallpaperImage.Source = null;
            return;
        }

        WallpaperImage.Source = WindowCapture.LoadCurrentWallpaper();
    }

    private void ApplyBounds(IntPtr myHandle)
    {
        WindowCapture.SetWindowPos(
            myHandle,
            WindowCapture.HWND_TOPMOST,
            _targetBounds.Left,
            _targetBounds.Top,
            _targetBounds.Width,
            _targetBounds.Height,
            WindowCapture.SWP_NOACTIVATE | WindowCapture.SWP_SHOWWINDOW);
    }

    private void WatchTimer_Tick(object? sender, EventArgs e)
    {
        try
        {
            if (_targetHandle == IntPtr.Zero)
                return;

            // Target window was closed -> return to idle wallpaper
            if (!WindowCapture.IsWindow(_targetHandle))
            {
                ShowIdleScreen();
                ReturnedToIdle?.Invoke();
                return;
            }

            bool isMinimized = WindowCapture.IsIconic(_targetHandle);

            if (isMinimized && !_isFrozen)
            {
                if (EnableFrozenLastFrame)
                {
                    EnterFrozenMode();
                }
                else
                {
                    ShowIdleScreen();
                    ReturnedToIdle?.Invoke();
                }
                return;
            }

            if (!isMinimized && _isFrozen)
            {
                ResumeLiveFromFrozen();
                return;
            }

            if (!_isFrozen)
                UpdateThumbnailLayout();
        }
        catch
        {
            // Never crash during live watch
        }
    }

    private void SnapshotTimer_Tick(object? sender, EventArgs e)
    {
        try
        {
            if (!EnableFrozenLastFrame || _isFrozen || _targetHandle == IntPtr.Zero)
                return;

            if (WindowCapture.IsWindow(_targetHandle) && !WindowCapture.IsIconic(_targetHandle))
            {
                var snap = WindowCapture.CaptureWindowSnapshot(_targetHandle);
                if (snap != null)
                    _lastFrame = snap;
            }
        }
        catch
        {
            // Keep last valid frame
        }
    }

    private void EnterFrozenMode()
    {
        _isFrozen = true;

        // Show last captured frame BEFORE hiding thumbnail so there is no flash
        if (_lastFrame != null)
        {
            ApplyFrozenStretch();
            FrozenFrameImage.Source = _lastFrame;
            FrozenFrameImage.Visibility = Visibility.Visible;
        }

        SetThumbnailVisible(false);
    }

    private void ResumeLiveFromFrozen()
    {
        _isFrozen = false;

        if (_thumbnailHandle == IntPtr.Zero && _targetHandle != IntPtr.Zero)
        {
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            WindowCapture.DwmRegisterThumbnail(myHandle, _targetHandle, out _thumbnailHandle);
        }

        UpdateThumbnailLayout();
        FrozenFrameImage.Visibility = Visibility.Collapsed;
    }

    private void ApplyFrozenStretch()
    {
        FrozenFrameImage.Stretch = _scalingMode switch
        {
            ScalingMode.Fill => Stretch.UniformToFill,
            ScalingMode.Stretch => Stretch.Fill,
            _ => Stretch.Uniform
        };
    }

    private void SetThumbnailVisible(bool visible)
    {
        if (_thumbnailHandle == IntPtr.Zero)
            return;

        var props = new WindowCapture.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = WindowCapture.DWM_TNP_VISIBLE,
            fVisible = visible
        };
        WindowCapture.DwmUpdateThumbnailProperties(_thumbnailHandle, ref props);
    }

    private void UpdateThumbnailLayout()
    {
        if (_thumbnailHandle == IntPtr.Zero || _isFrozen)
            return;

        try
        {
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            if (!WindowCapture.GetClientRect(myHandle, out var clientRect))
                return;

            int hr = WindowCapture.DwmQueryThumbnailSourceSize(_thumbnailHandle, out var srcSize);
            if (hr != 0 || srcSize.x <= 0 || srcSize.y <= 0)
                return;

            var props = new WindowCapture.DWM_THUMBNAIL_PROPERTIES
            {
                opacity = 255,
                fVisible = true,
                fSourceClientAreaOnly = false
            };

            if (_scalingMode == ScalingMode.Fill)
            {
                props.dwFlags = WindowCapture.DWM_TNP_RECTDESTINATION
                              | WindowCapture.DWM_TNP_RECTSOURCE
                              | WindowCapture.DWM_TNP_VISIBLE
                              | WindowCapture.DWM_TNP_OPACITY
                              | WindowCapture.DWM_TNP_SOURCECLIENTAREAONLY;
                props.rcSource = WindowCapture.CropSourceToFill(srcSize.x, srcSize.y, clientRect);
                props.rcDestination = clientRect;
            }
            else if (_scalingMode == ScalingMode.Stretch)
            {
                props.dwFlags = WindowCapture.DWM_TNP_RECTDESTINATION
                              | WindowCapture.DWM_TNP_RECTSOURCE
                              | WindowCapture.DWM_TNP_VISIBLE
                              | WindowCapture.DWM_TNP_OPACITY
                              | WindowCapture.DWM_TNP_SOURCECLIENTAREAONLY;
                props.rcSource = new WindowCapture.RECT { Left = 0, Top = 0, Right = srcSize.x, Bottom = srcSize.y };
                props.rcDestination = clientRect;
            }
            else
            {
                // Fit (default): keep aspect ratio, black bars only if shapes differ
                props.dwFlags = WindowCapture.DWM_TNP_RECTDESTINATION
                              | WindowCapture.DWM_TNP_RECTSOURCE
                              | WindowCapture.DWM_TNP_VISIBLE
                              | WindowCapture.DWM_TNP_OPACITY
                              | WindowCapture.DWM_TNP_SOURCECLIENTAREAONLY;
                props.rcSource = new WindowCapture.RECT { Left = 0, Top = 0, Right = srcSize.x, Bottom = srcSize.y };
                props.rcDestination = WindowCapture.FitCentered(srcSize.x, srcSize.y, clientRect);
            }

            WindowCapture.DwmUpdateThumbnailProperties(_thumbnailHandle, ref props);
        }
        catch
        {
            // Keep app open
        }
    }

    private void UnregisterThumbnail()
    {
        if (_thumbnailHandle != IntPtr.Zero)
        {
            try { WindowCapture.DwmUnregisterThumbnail(_thumbnailHandle); } catch { }
            _thumbnailHandle = IntPtr.Zero;
        }
    }

    private void PresenterWindow_Closed(object? sender, EventArgs e)
    {
        _watchTimer.Stop();
        _snapshotTimer.Stop();
        UnregisterThumbnail();
    }
}
