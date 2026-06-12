using System.Text;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LoggingImportKind
{
    ChestLog,
    LootLog
}

internal enum LoggingExportFormat
{
    Csv,
    Json
}

internal enum LoggingConfirmationKind
{
    ResetNotifications,
    ReplaceComparatorState,
    DeleteComparatorState
}

internal enum LoggingHostMessageKind
{
    InvalidChestLogFile,
    InvalidChestLogText,
    InvalidLootLogFile,
    FileReadFailed,
    ExportWriteFailed,
    ClipboardWriteFailed,
    HostOperationFailed,
    StateSaveFailed,
    StateLoadFailed,
    StateDeleteFailed
}

internal sealed record LoggingConfirmationRequest(
    LoggingConfirmationKind Kind,
    string Title,
    string Message);

internal sealed record LoggingHostMessage(
    LoggingHostMessageKind Kind,
    string SourceName = "",
    string Detail = "");

internal interface ILoggingFilePicker
{
    Task<IReadOnlyList<string>> PickImportFilesAsync(
        LoggingImportKind kind,
        CancellationToken cancellationToken);

    Task<string?> PickExportFileAsync(
        LoggingExportFormat format,
        string suggestedFileName,
        CancellationToken cancellationToken);
}

internal interface ILoggingTextFileStore
{
    Task<string> ReadUtf8Async(
        string path,
        CancellationToken cancellationToken);

    Task WriteUtf8Async(
        string path,
        string content,
        CancellationToken cancellationToken);
}

internal interface ILoggingConfirmationHost
{
    Task<bool> ConfirmAsync(
        LoggingConfirmationRequest request,
        CancellationToken cancellationToken);
}

internal interface ILoggingClipboardHost
{
    Task SetTextAsync(
        string text,
        CancellationToken cancellationToken);
}

internal interface ILoggingHostText
{
    string Format(LoggingHostMessage message);
}

internal sealed record LoggingHostServices(
    ILoggingFilePicker FilePicker,
    ILoggingTextFileStore TextFileStore,
    ILoggingConfirmationHost Confirmation,
    ILoggingClipboardHost Clipboard,
    ILoggingHostText Text)
{
    public static LoggingHostServices CreateDormant(
        Func<string, string> translate)
    {
        return new LoggingHostServices(
            DormantLoggingFilePicker.Instance,
            new Utf8LoggingTextFileStore(),
            DormantLoggingConfirmationHost.Instance,
            DormantLoggingClipboardHost.Instance,
            new LocalizedLoggingHostText(translate));
    }
}

internal sealed class Utf8LoggingTextFileStore : ILoggingTextFileStore
{
    private static readonly Encoding Utf8WithBom =
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public Task<string> ReadUtf8Async(
        string path,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return File.ReadAllTextAsync(path, cancellationToken);
    }

    public Task WriteUtf8Async(
        string path,
        string content,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return File.WriteAllTextAsync(
            path,
            content ?? string.Empty,
            Utf8WithBom,
            cancellationToken);
    }
}

internal sealed class LocalizedLoggingHostText : ILoggingHostText
{
    private readonly Func<string, string> _translate;

    public LocalizedLoggingHostText(Func<string, string> translate)
    {
        _translate = translate
                     ?? throw new ArgumentNullException(nameof(translate));
    }

    public string Format(LoggingHostMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var sourceName = Path.GetFileName(message.SourceName);
        return message.Kind switch
        {
            LoggingHostMessageKind.InvalidChestLogFile =>
                WithFileName(
                    "LOOT_COMPARATOR_INVALID_CHEST_LOG_FILE",
                    sourceName),
            LoggingHostMessageKind.InvalidChestLogText =>
                TranslateOrFallback(
                    "LOOT_COMPARATOR_INVALID_CHEST_LOG_TEXT",
                    "Invalid chest log text was not loaded."),
            LoggingHostMessageKind.InvalidLootLogFile =>
                WithFileName(
                    "LOOT_COMPARATOR_INVALID_LOOT_LOG_FILE",
                    sourceName),
            LoggingHostMessageKind.FileReadFailed =>
                $"Could not read '{sourceName}': {message.Detail}",
            LoggingHostMessageKind.ExportWriteFailed =>
                $"Could not export '{sourceName}': {message.Detail}",
            LoggingHostMessageKind.ClipboardWriteFailed =>
                $"Could not copy the Logging export: {message.Detail}",
            LoggingHostMessageKind.HostOperationFailed =>
                $"The Logging host operation failed: {message.Detail}",
            LoggingHostMessageKind.StateSaveFailed =>
                TranslateOrFallback(
                    "LOOT_COMPARATOR_SAVE_FAILED",
                    "The loot comparator state could not be saved."),
            LoggingHostMessageKind.StateLoadFailed =>
                TranslateOrFallback(
                    "LOOT_COMPARATOR_SAVE_LOAD_FAILED",
                    "The loot comparator state could not be loaded."),
            LoggingHostMessageKind.StateDeleteFailed =>
                TranslateOrFallback(
                    "LOOT_COMPARATOR_SAVE_DELETE_FAILED",
                    "The loot comparator state could not be deleted."),
            _ => message.Detail
        };
    }

    private string WithFileName(string key, string sourceName)
    {
        var fallback = key == "LOOT_COMPARATOR_INVALID_CHEST_LOG_FILE"
            ? "Invalid Chest-Log file skipped: {FILE_NAME}"
            : "Invalid loot log file skipped: {FILE_NAME}";
        return TranslateOrFallback(key, fallback)
            .Replace("{FILE_NAME}", sourceName, StringComparison.Ordinal);
    }

    private string TranslateOrFallback(string key, string fallback)
    {
        var translated = _translate(key);
        return string.IsNullOrWhiteSpace(translated)
               || string.Equals(translated, key, StringComparison.Ordinal)
            ? fallback
            : translated;
    }
}

internal sealed class DormantLoggingFilePicker : ILoggingFilePicker
{
    public static DormantLoggingFilePicker Instance { get; } = new();

    public Task<IReadOnlyList<string>> PickImportFilesAsync(
        LoggingImportKind kind,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<string?> PickExportFileAsync(
        LoggingExportFormat format,
        string suggestedFileName,
        CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);
}

internal sealed class DormantLoggingConfirmationHost
    : ILoggingConfirmationHost
{
    public static DormantLoggingConfirmationHost Instance { get; } = new();

    public Task<bool> ConfirmAsync(
        LoggingConfirmationRequest request,
        CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

internal sealed class DormantLoggingClipboardHost : ILoggingClipboardHost
{
    public static DormantLoggingClipboardHost Instance { get; } = new();

    public Task SetTextAsync(
        string text,
        CancellationToken cancellationToken) =>
        Task.FromException(
            new InvalidOperationException(
                "The Logging UI clipboard host is not attached."));
}
