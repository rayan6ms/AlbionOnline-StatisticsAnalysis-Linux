using Avalonia.Controls;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class DungeonControl : UserControl
{
    public DungeonControl()
    {
        InitializeComponent();
    }

    private async void DeleteSelected_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not DungeonPanelViewModel viewModel)
        {
            return;
        }

        await ConfirmAsync(
            viewModel.Translations.DeleteSelectedDungeons,
            viewModel.Translations.SureDeleteSelectedDungeons,
            DungeonRunDeleteScope.Selected);
    }

    private async void DeleteZeroFame_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not DungeonPanelViewModel viewModel)
        {
            return;
        }

        await ConfirmAsync(
            viewModel.Translations.DeleteZeroFameDungeons,
            viewModel.Translations.SureDeleteZeroFameDungeons,
            DungeonRunDeleteScope.CompletedWithZeroFame);
    }

    private async void ResetAll_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not DungeonPanelViewModel viewModel)
        {
            return;
        }

        await ConfirmAsync(
            viewModel.Translations.ResetDungeonTracking,
            viewModel.Translations.SureResetDungeonTracking,
            DungeonRunDeleteScope.All);
    }

    private async void ResetToday_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not DungeonPanelViewModel viewModel)
        {
            return;
        }

        await ConfirmAsync(
            viewModel.Translations.ResetTodaysDungeons,
            viewModel.Translations.SureResetTodaysDungeons,
            DungeonRunDeleteScope.Today);
    }

    private async Task ConfirmAsync(
        string title,
        string message,
        DungeonRunDeleteScope scope)
    {
        if (DataContext is not DungeonPanelViewModel viewModel
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new ConfirmationDialogWindow
        {
            DataContext = new ConfirmationDialogViewModel(
                title,
                message,
                viewModel.Translations.Yes,
                viewModel.Translations.No)
        };
        if (await dialog.ShowDialog<bool>(owner))
        {
            viewModel.DeleteConfirmed(scope);
        }
    }
}
