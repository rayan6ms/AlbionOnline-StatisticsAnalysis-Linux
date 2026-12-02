using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class ItemWindow : Window
{
    private readonly DispatcherTimer _timer;
    private bool _tickActive;

    public ItemWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1),
            DispatcherPriority.Background,
            Timer_Tick);
        Opened += (_, _) => _timer.Start();
    }

    public event EventHandler? SessionCloseRequested;

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();

    private void MinimizeButton_Click(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object? sender, RoutedEventArgs e) =>
        ToggleMaximize();

    private async void RefreshButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemWindowPanelViewModel panel)
        {
            await panel.ManualRefreshAsync();
        }
    }

    private async void RefreshButton_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ItemWindowPanelViewModel panel)
        {
            await panel.ToggleAutomaticRefreshAsync();
        }
    }

    private async void CopyCell_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ItemWindowPanelViewModel panel
            && sender is TextBlock cell)
        {
            await panel.CopyAsync(cell.Text);
        }
    }

    private async void CopyCell_AutomationInvoked(object? sender, EventArgs e)
    {
        if (DataContext is ItemWindowPanelViewModel panel
            && sender is AccessibleCopyTextBlock cell)
        {
            await panel.CopyAsync(cell.Text);
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        BeginMoveDrag(e);
    }

    private void ResizeGrip_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginResizeDrag(WindowEdge.SouthEast, e);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _timer.Tick -= Timer_Tick;
        SessionCloseRequested?.Invoke(this, EventArgs.Empty);
        DataContext = null;
        base.OnClosed(e);
    }

    private async void Timer_Tick(object? sender, EventArgs e)
    {
        if (_tickActive
            || WindowState == WindowState.Minimized
            || !IsVisible
            || DataContext is not ItemWindowPanelViewModel panel)
        {
            return;
        }

        _tickActive = true;
        try
        {
            await panel.TickAsync(DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _tickActive = false;
        }
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }
}
