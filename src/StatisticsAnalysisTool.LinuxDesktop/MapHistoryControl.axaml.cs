using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class MapHistoryControl : UserControl
{
    public MapHistoryControl()
    {
        InitializeComponent();
    }

    private void RowSelectionArea_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (sender is Control { DataContext: MapHistoryEntryViewModel row })
        {
            row.ToggleSelection();
            e.Handled = true;
        }
    }

    private async void BtnCopySelectedMapHistoryToClipboard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MapHistoryPanelViewModel viewModel
            || TopLevel.GetTopLevel(this) is not { Clipboard: { } clipboard })
        {
            return;
        }

        await viewModel.CopySelectedToClipboardAsync(
            text => clipboard.SetTextAsync(text));
    }

    private async void BtnDeleteAllMapHistoryEntries_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MapHistoryPanelViewModel viewModel)
        {
            return;
        }

        await viewModel.DeleteAllEntriesAsync(async (title, message) =>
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
