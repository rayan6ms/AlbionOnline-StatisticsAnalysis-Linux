using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class ServerSelectionWindow : Window
{
    public ServerSelectionWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
    }

    private void BackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ServerSelectionViewModel viewModel)
        {
            Close(new ServerSelectionResult(
                ServerSelectionAction.Back,
                viewModel.SelectedOption.Server));
        }
    }

    private void NextButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ServerSelectionViewModel
            {
                CanContinue: true
            } viewModel)
        {
            Close(new ServerSelectionResult(
                ServerSelectionAction.Next,
                viewModel.SelectedOption.Server));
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
