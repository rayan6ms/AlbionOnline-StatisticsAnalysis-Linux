using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class GuildControl : UserControl
{
    private static readonly FilePickerFileType CsvFileType = new("CSV documents (.csv)")
    {
        Patterns = ["*.csv"],
        MimeTypes = ["text/csv"]
    };

    public GuildControl()
    {
        InitializeComponent();
    }

    private void ResetOverviewNameFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GuildPanelViewModel viewModel)
        {
            viewModel.ResetOverviewNameFilter();
        }
    }

    private void ResetDetailsNameFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GuildPanelViewModel viewModel)
        {
            viewModel.ResetDetailsNameFilter();
        }
    }

    private void SelectDeselectAllButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GuildPanelViewModel viewModel)
        {
            viewModel.ToggleSelectAllEntries();
        }
    }

    private async void DeleteSelectedEntriesButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GuildPanelViewModel viewModel)
        {
            return;
        }

        await viewModel.DeleteSelectedEntriesAsync(async (title, message) =>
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

    private async void ExportCsvButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GuildPanelViewModel viewModel
            || TopLevel.GetTopLevel(this) is not { StorageProvider: { } storageProvider })
        {
            return;
        }

        try
        {
            var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = GuildPanelViewModel.SuggestCsvFileName(),
                DefaultExtension = "csv",
                FileTypeChoices = [CsvFileType]
            });
            var path = file?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            await File.WriteAllTextAsync(
                path,
                viewModel.ExportAsCsv(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch
        {
        }
    }

    private void SiphonedEnergyInfoTrigger_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (DataContext is GuildPanelViewModel viewModel)
        {
            viewModel.IsInfoPopupVisible = true;
        }
    }

    private void SiphonedEnergyInfoTrigger_PointerExited(object? sender, PointerEventArgs e)
    {
        if (DataContext is GuildPanelViewModel viewModel)
        {
            viewModel.IsInfoPopupVisible = false;
        }
    }
}
