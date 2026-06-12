using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

/// <summary>
/// Manages the Linux system-tray icon (Avalonia <see cref="TrayIcon"/>) and
/// minimize-to-tray / start-in-tray window visibility transitions. Degrades
/// gracefully to a no-op when running headless or when no desktop tray host
/// is available so the main window is never hidden without a way to restore it.
/// </summary>
internal sealed class LinuxTrayIconController : IDisposable
{
    private const string TrayIconAssetUri = "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/sat-icon.png";

    private readonly Action _showWindow;
    private readonly Action _hideWindow;
    private readonly Action _exitApplication;
    private readonly Func<bool> _isWindowVisible;
    private readonly Application? _application;
    private TrayIcon? _trayIcon;
    private bool _disposed;

    public LinuxTrayIconController(
        Window window,
        Action exitApplication,
        Application? application = null)
        : this(
            showWindow: () => RestoreWindow(window),
            hideWindow: () => HideWindow(window),
            exitApplication: exitApplication,
            isWindowVisible: () => window.IsVisible && window.WindowState != WindowState.Minimized,
            application: application ?? Application.Current)
    {
    }

    internal LinuxTrayIconController(
        Action showWindow,
        Action hideWindow,
        Action exitApplication,
        Func<bool> isWindowVisible,
        Application? application = null)
    {
        _showWindow = showWindow ?? throw new ArgumentNullException(nameof(showWindow));
        _hideWindow = hideWindow ?? throw new ArgumentNullException(nameof(hideWindow));
        _exitApplication = exitApplication ?? throw new ArgumentNullException(nameof(exitApplication));
        _isWindowVisible = isWindowVisible ?? throw new ArgumentNullException(nameof(isWindowVisible));
        _application = application;
    }

    public bool IsTrayAvailable { get; private set; }
    public bool IsHiddenInTray { get; private set; }

    public bool TryInitialize(bool enablePlatformTray = true)
    {
        if (_disposed || IsTrayAvailable)
        {
            return IsTrayAvailable;
        }

        if (!enablePlatformTray)
        {
            return false;
        }

        try
        {
            var app = _application ?? Application.Current;
            if (app is null)
            {
                return false;
            }

            var menu = new NativeMenu();
            var toggleItem = new NativeMenuItem("Show / Hide");
            toggleItem.Click += (_, _) => ToggleWindowVisibility();
            menu.Items.Add(toggleItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            var exitItem = new NativeMenuItem("Exit");
            exitItem.Click += (_, _) => RequestExit();
            menu.Items.Add(exitItem);

            var trayIcon = new TrayIcon
            {
                ToolTipText = "AlbionOnline - StatisticsAnalysisTool",
                Menu = menu,
                IsVisible = true
            };

            if (TryLoadWindowIcon() is { } windowIcon)
            {
                trayIcon.Icon = windowIcon;
            }

            trayIcon.Clicked += (_, _) => RestoreFromTray();
            TrayIcon.SetIcons(app, [trayIcon]);
            _trayIcon = trayIcon;
            IsTrayAvailable = true;
            return true;
        }
        catch
        {
            // Headless / minimal Linux environments without StatusNotifierWatcher.
            _trayIcon = null;
            IsTrayAvailable = false;
            return false;
        }
    }

    internal void MarkAvailableForTesting()
    {
        if (!_disposed)
        {
            IsTrayAvailable = true;
        }
    }

    public bool TryHideToTray(bool minimizeToTrayEnabled)
    {
        if (!minimizeToTrayEnabled || !IsTrayAvailable || _disposed)
        {
            return false;
        }

        IsHiddenInTray = true;
        _hideWindow();
        return true;
    }

    public bool TryStartInTray(bool shouldStartInTray)
    {
        if (!shouldStartInTray || !IsTrayAvailable || _disposed)
        {
            return false;
        }

        IsHiddenInTray = true;
        _hideWindow();
        return true;
    }

    public void RestoreFromTray()
    {
        if (_disposed)
        {
            return;
        }

        IsHiddenInTray = false;
        _showWindow();
    }

    public void ToggleWindowVisibility()
    {
        if (_disposed)
        {
            return;
        }

        if (IsHiddenInTray || !_isWindowVisible())
        {
            RestoreFromTray();
        }
        else if (IsTrayAvailable)
        {
            IsHiddenInTray = true;
            _hideWindow();
        }
    }

    public void RequestExit()
    {
        if (_disposed)
        {
            return;
        }

        IsHiddenInTray = false;
        _exitApplication();
    }

    private static void HideWindow(Window window)
    {
        window.ShowInTaskbar = false;
        window.Hide();
    }

    private static void RestoreWindow(Window window)
    {
        window.ShowInTaskbar = true;
        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    private static WindowIcon? TryLoadWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(TrayIconAssetUri));
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IsTrayAvailable = false;
        IsHiddenInTray = false;

        try
        {
            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = false;
                if (_application is not null)
                {
                    TrayIcon.SetIcons(_application, []);
                }

                _trayIcon.Dispose();
                _trayIcon = null;
            }
        }
        catch
        {
            // Ignore tray cleanup failures on shutdown.
        }
    }
}
