using Avalonia.Controls;
using Avalonia.Input;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class GameDataLoadingWindow : Window
{
    public GameDataLoadingWindow()
    {
        InitializeComponent();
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
