using Avalonia.Controls;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class StorageHistoryControl : UserControl
{
    public StorageHistoryControl()
    {
        InitializeComponent();
    }

    private async void ButtonDeleteCurrentStorage_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StorageHistoryPanelViewModel viewModel)
        {
            return;
        }

        await viewModel.DeleteSelectedVaultAsync(async (title, message) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner)
            {
                return false;
            }

            var dialog = new ConfirmationDialogWindow
            {
                DataContext = new ConfirmationDialogViewModel(
                    title,
                    message,
                    viewModel.Translations.Yes,
                    viewModel.Translations.No)
            };
            var result = await dialog.ShowDialog<bool?>(owner);
            return result == true;
        });
    }
}
