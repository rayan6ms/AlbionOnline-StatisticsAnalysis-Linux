using System.Text;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum TradeConfirmationKind
{
    DeleteSelectedTrades
}

internal enum TradeHostMessageKind
{
    ExportWriteFailed,
    HostOperationFailed
}

internal sealed record TradeConfirmationRequest(
    TradeConfirmationKind Kind,
    string Title,
    string Message);

internal sealed record TradeHostMessage(
    TradeHostMessageKind Kind,
    string SourceName = "",
    string Detail = "");

internal interface ITradeFilePicker
{
    Task<string?> PickCsvExportFileAsync(
        string suggestedFileName,
        CancellationToken cancellationToken);
}

internal interface ITradeTextFileStore
{
    Task WriteUtf8Async(
        string path,
        string content,
        CancellationToken cancellationToken);
}

internal interface ITradeConfirmationHost
{
    Task<bool> ConfirmAsync(
        TradeConfirmationRequest request,
        CancellationToken cancellationToken);
}

internal interface ITradeHostText
{
    string Format(TradeHostMessage message);
}

internal sealed record TradeHostServices(
    ITradeFilePicker FilePicker,
    ITradeTextFileStore TextFileStore,
    ITradeConfirmationHost Confirmation,
    ITradeHostText Text)
{
    public static TradeHostServices CreateDormant(
        Func<string, string> translate)
    {
        return new TradeHostServices(
            DormantTradeFilePicker.Instance,
            new Utf8TradeTextFileStore(),
            DormantTradeConfirmationHost.Instance,
            new LocalizedTradeHostText(translate));
    }
}

internal sealed class Utf8TradeTextFileStore : ITradeTextFileStore
{
    private static readonly Encoding Utf8WithBom =
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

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

internal sealed class LocalizedTradeHostText : ITradeHostText
{
    private readonly Func<string, string> _translate;

    public LocalizedTradeHostText(Func<string, string> translate)
    {
        _translate = translate
                     ?? throw new ArgumentNullException(nameof(translate));
    }

    public string Format(TradeHostMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var generalError = TranslateOrFallback(
            "ERROR_GENERAL_ERROR",
            "ERROR: General error.");
        var export = TranslateOrFallback(
            "EXPORT_TRADES_AS_CSV",
            "Export trades as CSV");
        var sourceName = Path.GetFileName(message.SourceName);
        var prefix = message.Kind == TradeHostMessageKind.ExportWriteFailed
            ? $"{export}: {generalError}"
            : generalError;
        if (!string.IsNullOrWhiteSpace(sourceName))
        {
            prefix = $"{prefix} ({sourceName})";
        }

        return string.IsNullOrWhiteSpace(message.Detail)
            ? prefix
            : $"{prefix} {message.Detail}";
    }

    private string TranslateOrFallback(string key, string fallback)
    {
        var translated = _translate(key);
        return string.IsNullOrWhiteSpace(translated)
               || translated.Equals(key, StringComparison.Ordinal)
            ? fallback
            : translated;
    }
}

internal sealed class DormantTradeFilePicker : ITradeFilePicker
{
    public static DormantTradeFilePicker Instance { get; } = new();

    public Task<string?> PickCsvExportFileAsync(
        string suggestedFileName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(null);
    }
}

internal sealed class DormantTradeConfirmationHost : ITradeConfirmationHost
{
    public static DormantTradeConfirmationHost Instance { get; } = new();

    public Task<bool> ConfirmAsync(
        TradeConfirmationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
