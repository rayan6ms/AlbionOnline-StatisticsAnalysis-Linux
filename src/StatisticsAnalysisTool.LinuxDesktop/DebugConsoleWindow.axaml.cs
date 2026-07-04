using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class DebugConsoleWindow : Window
{
    public DebugConsoleWindow()
    {
        InitializeComponent();
    }

    private async void CopyButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DebugConsoleViewModel vm)
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            return;
        }

        var text = vm.BuildClipboardText();
        if (!string.IsNullOrEmpty(text))
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
