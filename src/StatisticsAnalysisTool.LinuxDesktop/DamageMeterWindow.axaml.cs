using Avalonia.Controls;
using Avalonia.Input;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class DamageMeterWindow : Window
{
    public DamageMeterWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
    }

    private void CloseButton_Click(
        object? sender,
        Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close();
    }

    private void MinimizeButton_Click(
        object? sender,
        Avalonia.Interactivity.RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(
        object? sender,
        Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void TitleBar_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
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

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }
}
