using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class GameDataPreparationWindow : Window
{
    public GameDataPreparationWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
    }

    private async void SelectFolderButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not GameDataPreparationViewModel viewModel)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = viewModel.Title,
                AllowMultiple = false
            });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            viewModel.SelectFolder(path);
        }
    }

    private void ConfirmButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GameDataPreparationViewModel
            {
                CanConfirm: true,
                SelectedPath: not null
            } viewModel)
        {
            Close(viewModel.SelectedPath);
        }
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    private void Header_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
