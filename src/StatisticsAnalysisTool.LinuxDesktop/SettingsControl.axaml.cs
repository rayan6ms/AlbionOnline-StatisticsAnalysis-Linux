using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class SettingsControl : UserControl
{
    public SettingsControl()
    {
        InitializeComponent();
    }

    public event EventHandler<PointerPressedEventArgs>? GameFolderRequested;
    public event EventHandler<RoutedEventArgs>? PrepareGameDataRequested;
    public event EventHandler<RoutedEventArgs>? CheckCaptureSetupRequested;
    public event EventHandler<RoutedEventArgs>? CheckForUpdateRequested;
    public event EventHandler<RoutedEventArgs>? OpenToolDirectoryRequested;
    public event EventHandler<RoutedEventArgs>? OpenUserDataDirectoryRequested;
    public event EventHandler<RoutedEventArgs>? BackupNowRequested;
    public event EventHandler<RoutedEventArgs>? OpenDebugConsoleRequested;
    public event EventHandler<RoutedEventArgs>? SaveRequested;

    private void MainGameFolderTextBox_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        GameFolderRequested?.Invoke(sender, e);
    }

    private void PrepareGameDataButton_Click(object? sender, RoutedEventArgs e)
    {
        PrepareGameDataRequested?.Invoke(sender, e);
    }

    private void CheckCaptureSetupButton_Click(object? sender, RoutedEventArgs e)
    {
        CheckCaptureSetupRequested?.Invoke(sender, e);
    }

    private void CheckForUpdateButton_Click(object? sender, RoutedEventArgs e)
    {
        CheckForUpdateRequested?.Invoke(sender, e);
    }

    private void OpenToolDirectoryButton_Click(object? sender, RoutedEventArgs e)
    {
        OpenToolDirectoryRequested?.Invoke(sender, e);
    }

    private void OpenUserDataDirectoryButton_Click(object? sender, RoutedEventArgs e)
    {
        OpenUserDataDirectoryRequested?.Invoke(sender, e);
    }

    private void BackupNowButton_Click(object? sender, RoutedEventArgs e)
    {
        BackupNowRequested?.Invoke(sender, e);
    }

    private void OpenDebugConsoleButton_Click(object? sender, RoutedEventArgs e)
    {
        OpenDebugConsoleRequested?.Invoke(sender, e);
    }

    private void SaveSettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        SaveRequested?.Invoke(sender, e);
    }
}
