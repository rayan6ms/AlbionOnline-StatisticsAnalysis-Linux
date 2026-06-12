using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class AvaloniaLoggingHostServices
{
    public static LoggingHostServices Create(
        Window owner,
        DashboardTranslations translations)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(translations);
        return new LoggingHostServices(
            new AvaloniaLoggingFilePicker(owner, translations),
            new Utf8LoggingTextFileStore(),
            new AvaloniaLoggingConfirmationHost(owner, translations),
            new AvaloniaLoggingClipboardHost(owner),
            new LocalizedLoggingHostText(translations.Translate));
    }
}

internal sealed class AvaloniaLoggingFilePicker : ILoggingFilePicker
{
    private static readonly FilePickerFileType CsvFileType = new("CSV files")
    {
        Patterns = ["*.csv"],
        MimeTypes = ["text/csv"]
    };

    private static readonly FilePickerFileType JsonFileType = new("JSON files")
    {
        Patterns = ["*.json"],
        MimeTypes = ["application/json"]
    };

    private readonly Window _owner;
    private readonly DashboardTranslations _translations;

    public AvaloniaLoggingFilePicker(
        Window owner,
        DashboardTranslations translations)
    {
        _owner = owner;
        _translations = translations;
    }

    public async Task<IReadOnlyList<string>> PickImportFilesAsync(
        LoggingImportKind kind,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = await _owner.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = kind == LoggingImportKind.ChestLog
                    ? _translations.SelectChestLogFiles
                    : _translations.SelectLootLogFiles,
                AllowMultiple = true,
                FileTypeFilter = [CsvFileType]
            });
        cancellationToken.ThrowIfCancellationRequested();
        return files
            .Select(file => file.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFullPath(path!))
            .ToArray();
    }

    public async Task<string?> PickExportFileAsync(
        LoggingExportFormat format,
        string suggestedFileName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fileType = format == LoggingExportFormat.Csv
            ? CsvFileType
            : JsonFileType;
        var file = await _owner.StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = format == LoggingExportFormat.Csv
                    ? _translations.ExportLootToFile
                    : _translations.ExportLootToJsonFile,
                SuggestedFileName = suggestedFileName,
                DefaultExtension = format == LoggingExportFormat.Csv
                    ? "csv"
                    : "json",
                FileTypeChoices = [fileType]
            });
        cancellationToken.ThrowIfCancellationRequested();
        var path = file?.TryGetLocalPath();
        return string.IsNullOrWhiteSpace(path)
            ? null
            : Path.GetFullPath(path);
    }
}

internal sealed class AvaloniaLoggingConfirmationHost
    : ILoggingConfirmationHost
{
    private readonly Window _owner;
    private readonly DashboardTranslations _translations;

    public AvaloniaLoggingConfirmationHost(
        Window owner,
        DashboardTranslations translations)
    {
        _owner = owner;
        _translations = translations;
    }

    public async Task<bool> ConfirmAsync(
        LoggingConfirmationRequest request,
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
        var result = await dialog.ShowDialog<bool>(_owner);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}

internal sealed class AvaloniaLoggingClipboardHost : ILoggingClipboardHost
{
    private readonly Window _owner;

    public AvaloniaLoggingClipboardHost(Window owner)
    {
        _owner = owner;
    }

    public async Task SetTextAsync(
        string text,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clipboard = _owner.Clipboard
                        ?? throw new InvalidOperationException(
                            "The desktop clipboard is unavailable.");
        await clipboard.SetTextAsync(text);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
