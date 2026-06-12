using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxMistsCatalogState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxMistsCatalogResult(
    MistsCatalog Catalog,
    LinuxMistsCatalogState State,
    string Message,
    string CatalogPath,
    string? GameFolder);

internal interface IMistsCatalogExtractor
{
    bool IsSourceNewer(string catalogPath, string gameFolder);

    Task ExtractRawAsync(
        string gameFolder,
        string outputPath);
}

internal sealed class MistsCatalogExtractor : IMistsCatalogExtractor
{
    public bool IsSourceNewer(string catalogPath, string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            "mists");
    }

    public async Task ExtractRawAsync(
        string gameFolder,
        string outputPath)
    {
        var parent = Path.GetDirectoryName(outputPath)
                     ?? throw new InvalidDataException(
                         "The Mists-data output path has no directory.");
        var stagingDirectory = Path.Combine(
            parent,
            $".mists-extract.{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        Extractor? extractor = null;
        try
        {
            extractor = new Extractor(
                gameFolder,
                ServerType.Live);
            await extractor.ExtractGameDataAsync(
                    stagingDirectory,
                    ["mists"])
                .ConfigureAwait(false);
            var extractedPath = Path.Combine(
                stagingDirectory,
                "mists.json");
            if (!File.Exists(extractedPath))
            {
                throw new InvalidDataException(
                    "The extractor did not produce mists.json.");
            }

            File.Move(extractedPath, outputPath, overwrite: true);
        }
        finally
        {
            extractor?.Dispose();
            try
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException)
            {
            }
        }
    }
}

internal sealed class LinuxMistsCatalogService
{
    private readonly IMistsCatalogExtractor _extractor;

    public LinuxMistsCatalogService()
        : this(new MistsCatalogExtractor())
    {
    }

    internal LinuxMistsCatalogService(IMistsCatalogExtractor extractor)
    {
        _extractor = extractor;
    }

    public async Task<LinuxMistsCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        return await PrepareAsync(
                catalogOverride,
                gameFolder,
                LinuxDesktopPaths.GetMistsCatalogPath(),
                progress,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<LinuxMistsCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolder,
        string defaultCatalogPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(5);
        string catalogPath;
        try
        {
            catalogPath = Path.GetFullPath(
                catalogOverride ?? defaultCatalogPath);
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            return new LinuxMistsCatalogResult(
                MistsCatalog.Empty,
                LinuxMistsCatalogState.Faulted,
                $"The Mists-data cache path is invalid: {ex.Message}",
                catalogOverride ?? defaultCatalogPath,
                gameFolder);
        }

        if (!string.IsNullOrWhiteSpace(catalogOverride))
        {
            var explicitResult = await TryLoadAsync(
                    catalogPath,
                    LinuxMistsCatalogState.Cached,
                    "Mists data loaded from the requested catalog.",
                    gameFolder,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return explicitResult
                   ?? new LinuxMistsCatalogResult(
                       MistsCatalog.Empty,
                       LinuxMistsCatalogState.Faulted,
                       "The requested Mists catalog could not be loaded: "
                       + catalogPath,
                       catalogPath,
                       gameFolder);
        }

        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            var cachedResult = await TryLoadAsync(
                    catalogPath,
                    LinuxMistsCatalogState.Cached,
                    "Albion game files were not found; using cached Mists "
                    + "data.",
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return cachedResult
                   ?? new LinuxMistsCatalogResult(
                       MistsCatalog.Empty,
                       LinuxMistsCatalogState.Missing,
                       "Mists data is unavailable. Select a valid Albion "
                       + "Online game folder.",
                       catalogPath,
                       null);
        }

        progress?.Report(15);
        if (!_extractor.IsSourceNewer(catalogPath, gameFolder))
        {
            var current = await TryLoadAsync(
                    catalogPath,
                    LinuxMistsCatalogState.Current,
                    "Mists data is current.",
                    gameFolder,
                    cancellationToken)
                .ConfigureAwait(false);
            if (current is not null)
            {
                progress?.Report(100);
                return current;
            }
        }

        try
        {
            return await ExtractCatalogAsync(
                    catalogPath,
                    gameFolder,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var fallback = await TryLoadAsync(
                    catalogPath,
                    LinuxMistsCatalogState.Cached,
                    "Mists-data refresh failed; using the previous cache: "
                    + ex.Message,
                    gameFolder,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return fallback
                   ?? new LinuxMistsCatalogResult(
                       MistsCatalog.Empty,
                       LinuxMistsCatalogState.Faulted,
                       $"Mists-data preparation failed: {ex.Message}",
                       catalogPath,
                       gameFolder);
        }
    }

    private async Task<LinuxMistsCatalogResult> ExtractCatalogAsync(
        string catalogPath,
        string gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(catalogPath)
                        ?? throw new InvalidDataException(
                            "The Mists-data cache path has no directory.");
        Directory.CreateDirectory(directory);
        var rawPath = Path.Combine(
            directory,
            $".mists-raw.{Guid.NewGuid():N}.tmp");
        var cachePath = Path.Combine(
            directory,
            $".{Path.GetFileName(catalogPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await _extractor.ExtractRawAsync(gameFolder, rawPath)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(65);
            var catalog = await MistsCatalog.LoadAsync(
                    rawPath,
                    cancellationToken)
                .ConfigureAwait(false);
            await catalog.SaveWindowsCacheAsync(
                    cachePath,
                    cancellationToken)
                .ConfigureAwait(false);
            File.Move(cachePath, catalogPath, overwrite: true);
            progress?.Report(100);
            return new LinuxMistsCatalogResult(
                catalog,
                LinuxMistsCatalogState.Refreshed,
                $"{catalog.Count:N0} Mists maps loaded from the current "
                + "game files.",
                catalogPath,
                gameFolder);
        }
        finally
        {
            DeleteTemporaryFile(rawPath);
            DeleteTemporaryFile(cachePath);
        }
    }

    private static async Task<LinuxMistsCatalogResult?> TryLoadAsync(
        string catalogPath,
        LinuxMistsCatalogState state,
        string message,
        string? gameFolder,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(catalogPath))
        {
            return null;
        }

        try
        {
            var catalog = await MistsCatalog.LoadAsync(
                    catalogPath,
                    cancellationToken)
                .ConfigureAwait(false);
            return new LinuxMistsCatalogResult(
                catalog,
                state,
                $"{catalog.Count:N0} Mists maps loaded. {message}",
                catalogPath,
                gameFolder);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Text.Json.JsonException
                                       or InvalidDataException
                                       or FormatException)
        {
            return null;
        }
    }

    private static void DeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
        }
    }
}
