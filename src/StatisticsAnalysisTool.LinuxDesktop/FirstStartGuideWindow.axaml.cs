using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class FirstStartGuideWindow : Window
{
    private bool _completed;

    public FirstStartGuideWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
    }

    public event EventHandler? GuideCompleted;
    public event EventHandler? GuideCancelled;

    protected override void OnClosed(EventArgs e)
    {
        if (!_completed)
        {
            GuideCancelled?.Invoke(this, EventArgs.Empty);
        }

        base.OnClosed(e);
    }

    private async void SelectFolderButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not FirstStartGuideViewModel viewModel)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = viewModel.Translations.SelectAlbionMainGameFolder,
                AllowMultiple = false
            });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            viewModel.SelectFolder(path);
        }
    }

    private void BackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FirstStartGuideViewModel viewModel)
        {
            viewModel.Back();
        }
    }

    private async void NextButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is FirstStartGuideViewModel viewModel)
        {
            await viewModel.NextAsync();
        }
    }

    private async void FinishButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not FirstStartGuideViewModel viewModel
            || !await viewModel.FinishAsync())
        {
            return;
        }

        _completed = true;
        GuideCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void DonationButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url }
            || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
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
