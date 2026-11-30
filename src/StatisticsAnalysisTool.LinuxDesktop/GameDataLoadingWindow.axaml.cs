using Avalonia.Controls;
using Avalonia.Input;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class GameDataLoadingWindow : Window
{
    public GameDataLoadingWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder, radius: 8);
    }

    private void Window_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
