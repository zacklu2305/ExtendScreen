using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace ExtendScreen;

public partial class MainWindow : Window
{
    // Switches to turn off behaviors separately if needed
    private static readonly bool EnableAutoMoveToPrimary = true;
    private static readonly bool EnableAutoRestore = true;

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ExtendScreen",
        "scaling.txt");

    private PresenterWindow? _presenterWindow;
    private ScalingMode _currentScalingMode = PresenterWindow.DefaultScalingMode;
    private bool _hadSecondMonitor;
    private bool _isLoaded;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Activated += (_, _) => { if (EnableAutoMoveToPrimary) EnsureOnPrimaryMonitor(); };
        KeyDown += MainWindow_KeyDown;
        Closed += MainWindow_Closed;
        SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (EnableAutoMoveToPrimary)
            CenterOnPrimaryMonitor();

        LoadSavedScalingMode();
        _isLoaded = true;

        LoadWindows();
        SyncProjectorWithMonitors(isDisplayChange: false);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
        CloseProjector();
    }

    private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            StopPresenting();
    }

    private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (EnableAutoMoveToPrimary)
                EnsureOnPrimaryMonitor();

            SyncProjectorWithMonitors(isDisplayChange: true);
        });
    }

    private void TestModeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isLoaded)
            return;

        SyncProjectorWithMonitors(isDisplayChange: false);
    }

    private void ScalingComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded)
            return;

        if (ScalingComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            if (Enum.TryParse<ScalingMode>(tag, out var parsed))
            {
                _currentScalingMode = parsed;
                SaveScalingMode(parsed);
                _presenterWindow?.SetScalingMode(parsed);
            }
        }
    }

    private void LoadSavedScalingMode()
    {
        _currentScalingMode = PresenterWindow.DefaultScalingMode;
        try
        {
            if (File.Exists(SettingsPath))
            {
                string saved = File.ReadAllText(SettingsPath).Trim();
                if (Enum.TryParse<ScalingMode>(saved, out var parsed))
                    _currentScalingMode = parsed;
            }
        }
        catch
        {
            // Fall back to default
        }

        foreach (ComboBoxItem item in ScalingComboBox.Items)
        {
            if (item.Tag is string tag && tag == _currentScalingMode.ToString())
            {
                ScalingComboBox.SelectedItem = item;
                break;
            }
        }
    }

    private static void SaveScalingMode(ScalingMode mode)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(SettingsPath, mode.ToString());
        }
        catch
        {
            // Ignore settings write failure
        }
    }

    private Rectangle? GetProjectorBounds(out bool isRealSecondMonitor)
    {
        var secondScreen = WinForms.Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (secondScreen != null)
        {
            isRealSecondMonitor = true;
            return secondScreen.Bounds;
        }

        isRealSecondMonitor = false;
        if (TestModeCheckBox.IsChecked == true && WinForms.Screen.PrimaryScreen != null)
        {
            var area = WinForms.Screen.PrimaryScreen.WorkingArea;
            int halfW = area.Width / 2;
            return new Rectangle(area.Left + halfW, area.Top, area.Width - halfW, area.Height);
        }

        return null;
    }

    private void SyncProjectorWithMonitors(bool isDisplayChange)
    {
        try
        {
            var bounds = GetProjectorBounds(out bool isRealSecond);

            if (bounds == null)
            {
                CloseProjector();
                StatusText.Text = isDisplayChange && _hadSecondMonitor
                    ? "Second monitor unplugged. Waiting for a second monitor..."
                    : "No second monitor detected. Connect a projector or TV in Extend mode.";
                _hadSecondMonitor = false;
                return;
            }

            _hadSecondMonitor = isRealSecond;

            if (_presenterWindow == null)
            {
                _presenterWindow = new PresenterWindow(bounds.Value, _currentScalingMode);
                _presenterWindow.ReturnedToIdle += () =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        StatusText.Text = isRealSecond
                            ? "Projector ready (idle wallpaper)."
                            : "Test mode ready (idle wallpaper).";
                    });
                };
                _presenterWindow.Closed += (_, _) => _presenterWindow = null;
                _presenterWindow.Show();
                StatusText.Text = isRealSecond
                    ? "Projector ready (idle wallpaper)."
                    : "Test mode ready (idle wallpaper).";
            }
            else
            {
                _presenterWindow.UpdateBounds(bounds.Value);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Monitor update error.\n\n{ex.Message}",
                "ExtendScreen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void CloseProjector()
    {
        if (_presenterWindow != null)
        {
            try { _presenterWindow.Close(); } catch { }
            _presenterWindow = null;
        }
    }

    private void CenterOnPrimaryMonitor()
    {
        try
        {
            var primary = WinForms.Screen.PrimaryScreen;
            if (primary == null)
                return;

            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            if (myHandle == IntPtr.Zero)
                return;

            if (!WindowCapture.GetWindowRect(myHandle, out var rect))
                return;

            var area = primary.WorkingArea;
            int width = Math.Min(rect.Width, area.Width);
            int height = Math.Min(rect.Height, area.Height);
            int left = area.Left + (area.Width - width) / 2;
            int top = area.Top + (area.Height - height) / 2;

            WindowCapture.SetWindowPos(
                myHandle,
                IntPtr.Zero,
                left,
                top,
                width,
                height,
                WindowCapture.SWP_NOZORDER | WindowCapture.SWP_SHOWWINDOW);
        }
        catch
        {
            // Keep app open if monitor info is temporarily unavailable
        }
    }

    private void EnsureOnPrimaryMonitor()
    {
        try
        {
            var primary = WinForms.Screen.PrimaryScreen;
            if (primary == null)
                return;

            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            if (myHandle == IntPtr.Zero)
                return;

            var currentScreen = WinForms.Screen.FromHandle(myHandle);
            if (!WindowCapture.GetWindowRect(myHandle, out var rect))
                return;

            var area = primary.WorkingArea;
            bool isOffScreen =
                rect.Right <= area.Left + 50 ||
                rect.Left >= area.Right - 50 ||
                rect.Bottom <= area.Top + 50 ||
                rect.Top >= area.Bottom - 50;

            if (!currentScreen.Primary || isOffScreen)
                CenterOnPrimaryMonitor();
        }
        catch
        {
            // Keep app open if monitor info is temporarily unavailable
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        LoadWindows();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopPresenting();
    }

    private void StopPresenting()
    {
        try
        {
            if (_presenterWindow == null)
                return;

            _presenterWindow.ShowIdleScreen();
            bool hasSecond = WinForms.Screen.AllScreens.Any(s => !s.Primary);
            StatusText.Text = hasSecond
                ? "Projector ready (idle wallpaper)."
                : "Test mode ready (idle wallpaper).";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Could not stop presenting.\n\n{ex.Message}",
                "ExtendScreen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void PresentButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (WindowListBox.SelectedItem is not WindowItem selected)
            {
                System.Windows.MessageBox.Show(
                    "Please select a window from the list first.",
                    "ExtendScreen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (!WindowCapture.IsWindow(selected.Handle))
            {
                System.Windows.MessageBox.Show(
                    "The selected window is closed. Click Refresh to update the list.",
                    "ExtendScreen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var bounds = GetProjectorBounds(out _);
            if (bounds == null)
            {
                StatusText.Text = "No second monitor detected. Connect a projector or TV in Extend mode.";
                System.Windows.MessageBox.Show(
                    "No second monitor detected. Connect a projector or TV in Extend mode and try again.",
                    "ExtendScreen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (WindowCapture.IsIconic(selected.Handle))
            {
                if (EnableAutoRestore)
                {
                    WindowCapture.ShowWindowAsync(selected.Handle, WindowCapture.SW_RESTORE);
                    await Task.Delay(1000);
                }

                if (!WindowCapture.IsWindow(selected.Handle) || WindowCapture.IsIconic(selected.Handle))
                {
                    System.Windows.MessageBox.Show(
                        "The selected window is minimized and could not be restored automatically. Please open it and try again.",
                        "ExtendScreen",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
            }

            if (_presenterWindow == null)
                SyncProjectorWithMonitors(isDisplayChange: false);

            if (_presenterWindow != null && _presenterWindow.PresentWindow(selected.Handle))
            {
                StatusText.Text = $"Presenting: {selected.Title}";
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Could not start presenting.\n\n{ex.Message}",
                "ExtendScreen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void LoadWindows()
    {
        try
        {
            IntPtr myHandle = new WindowInteropHelper(this).Handle;
            var windows = WindowLister.GetOpenWindows(myHandle);
            WindowListBox.ItemsSource = windows;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Could not load open windows.\n\n{ex.Message}",
                "ExtendScreen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
