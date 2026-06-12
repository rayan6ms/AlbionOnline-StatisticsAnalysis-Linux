using Avalonia.Controls;
using Avalonia.Platform.Storage;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class AvaloniaTradeHostServices
{
    public static TradeHostServices Create(
        Window owner,
        DashboardTranslations translations)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(translations);
        return new TradeHostServices(
            new AvaloniaTradeFilePicker(owner),
            new Utf8TradeTextFileStore(),
            new AvaloniaTradeConfirmationHost(owner, translations),
            new LocalizedTradeHostText(translations.Translate));
    }
}

internal sealed class AvaloniaTradeFilePicker : ITradeFilePicker
{
    private static readonly FilePickerFileType CsvFileType = new("CSV documents (.csv)")
    {
        Patterns = ["*.csv"],
        MimeTypes = ["text/csv"]
    };

    private readonly Window _owner;
    public AvaloniaTradeFilePicker(Window owner)
    {
        _owner = owner;
    }

    public async Task<string?> PickCsvExportFileAsync(
        string suggestedFileName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = await _owner.StorageProvider.SaveFilePickerAsync(
            CreateSaveOptions(suggestedFileName));
        cancellationToken.ThrowIfCancellationRequested();
        var path = file?.TryGetLocalPath();
        return string.IsNullOrWhiteSpace(path)
            ? null
            : Path.GetFullPath(path);
    }

    internal static FilePickerSaveOptions CreateSaveOptions(
        string suggestedFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suggestedFileName);
        return new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "csv",
            FileTypeChoices = [CsvFileType]
        };
    }
}

internal sealed class AvaloniaTradeConfirmationHost
    : ITradeConfirmationHost
{
    private readonly Window _owner;
    private readonly DashboardTranslations _translations;

    public AvaloniaTradeConfirmationHost(
        Window owner,
        DashboardTranslations translations)
    {
        _owner = owner;
        _translations = translations;
    }

    public async Task<bool> ConfirmAsync(
        TradeConfirmationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = new ConfirmationDialogWindow
        {
            DataContext = new ConfirmationDialogViewModel(
                request.Title,
                request.Message,
                _translations.Yes,
                _translations.No)
        };
        var result = await dialog.ShowDialog<bool?>(_owner);
        cancellationToken.ThrowIfCancellationRequested();
        return result == true;
    }
}
