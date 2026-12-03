using Avalonia.Controls;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class StorageHistoryControl : UserControl
{
    public StorageHistoryControl()
    {
        InitializeComponent();
        ContainerItemsControl.ElementPrepared += ContainerItemsControl_ElementPrepared;
        VaultSearchItemsControl.ContainerPrepared += VaultSearchItemsControl_ContainerPrepared;
    }

    private void ContainerItemsControl_ElementPrepared(object? sender, ItemsRepeaterElementPreparedEventArgs e)
    {
        if (DataContext is StorageHistoryPanelViewModel viewModel
            && e.Element.DataContext is StorageContainerItemViewModel item)
        {
            viewModel.EnsureContainerItemIconLoaded(item);
        }
    }

    private void VaultSearchItemsControl_ContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (DataContext is StorageHistoryPanelViewModel viewModel
            && e.Container.DataContext is StorageSearchItemViewModel item)
        {
            viewModel.EnsureSearchItemIconLoaded(item);
        }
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
