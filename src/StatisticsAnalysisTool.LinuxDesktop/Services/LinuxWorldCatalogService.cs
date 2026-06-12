using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxWorldCatalogState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxWorldCatalogResult(
    WorldCatalog Catalog,
    LinuxWorldCatalogState State,
    string Message,
    string CatalogPath,
    string? GameFolder);

internal interface IWorldCatalogExtractor
{
    bool IsSourceNewer(string catalogPath, string gameFolder);

    Task ExtractRawAsync(
        string gameFolder,
        string outputPath);
}

internal sealed class WorldCatalogExtractor : IWorldCatalogExtractor
{
    public bool IsSourceNewer(string catalogPath, string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            @"cluster\world");
    }

    public async Task ExtractRawAsync(
        string gameFolder,
        string outputPath)
    {
        var parent = Path.GetDirectoryName(outputPath)
                     ?? throw new InvalidDataException(
                         "The world-data output path has no directory.");
        var stagingDirectory = Path.Combine(
            parent,
            $".world-extract.{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        Extractor? extractor = null;
        try
        {
            extractor = new Extractor(
                gameFolder,
                ServerType.Live);
            await extractor.ExtractGameDataAsync(
                    stagingDirectory,
                    ["cluster/world"])
                .ConfigureAwait(false);
            var extractedPath = Path.Combine(
                stagingDirectory,
                "world.json");
            if (!File.Exists(extractedPath))
            {
                throw new InvalidDataException(
                    "The extractor did not produce world.json.");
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

internal sealed class LinuxWorldCatalogService
{
    private readonly IWorldCatalogExtractor _extractor;

    public LinuxWorldCatalogService()
        : this(new WorldCatalogExtractor())
    {
    }

    internal LinuxWorldCatalogService(IWorldCatalogExtractor extractor)
    {
        _extractor = extractor;
    }

    public async Task<LinuxWorldCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        return await PrepareAsync(
                catalogOverride,
                gameFolder,
                LinuxDesktopPaths.GetWorldCatalogPath(),
                progress,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<LinuxWorldCatalogResult> PrepareAsync(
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
            return new LinuxWorldCatalogResult(
                WorldCatalog.Empty,
                LinuxWorldCatalogState.Faulted,
                $"The world-data cache path is invalid: {ex.Message}",
                catalogOverride ?? defaultCatalogPath,
                gameFolder);
        }

        if (!string.IsNullOrWhiteSpace(catalogOverride))
        {
            var explicitResult = await TryLoadAsync(
                    catalogPath,
                    LinuxWorldCatalogState.Cached,
                    "World data loaded from the requested catalog.",
                    gameFolder,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return explicitResult
                   ?? new LinuxWorldCatalogResult(
                       WorldCatalog.Empty,
                       LinuxWorldCatalogState.Faulted,
                       "The requested world catalog could not be loaded: "
                       + catalogPath,
                       catalogPath,
                       gameFolder);
        }

        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            var cachedResult = await TryLoadAsync(
                    catalogPath,
                    LinuxWorldCatalogState.Cached,
                    "Albion game files were not found; using cached world "
                    + "data.",
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return cachedResult
                   ?? new LinuxWorldCatalogResult(
                       WorldCatalog.Empty,
                       LinuxWorldCatalogState.Missing,
                       "World data is unavailable. Select a valid Albion "
                       + "Online game folder.",
                       catalogPath,
                       null);
        }

        progress?.Report(15);
        if (!_extractor.IsSourceNewer(catalogPath, gameFolder))
        {
            var current = await TryLoadAsync(
                    catalogPath,
                    LinuxWorldCatalogState.Current,
                    "World data is current.",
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
                    LinuxWorldCatalogState.Cached,
                    "World-data refresh failed; using the previous cache: "
                    + ex.Message,
                    gameFolder,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return fallback
                   ?? new LinuxWorldCatalogResult(
                       WorldCatalog.Empty,
                       LinuxWorldCatalogState.Faulted,
                       $"World-data preparation failed: {ex.Message}",
                       catalogPath,
                       gameFolder);
        }
    }

    private async Task<LinuxWorldCatalogResult> ExtractCatalogAsync(
        string catalogPath,
        string gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(catalogPath)
                        ?? throw new InvalidDataException(
                            "The world-data cache path has no directory.");
        Directory.CreateDirectory(directory);
        var rawPath = Path.Combine(
            directory,
            $".world-raw.{Guid.NewGuid():N}.tmp");
        var cachePath = Path.Combine(
            directory,
            $".{Path.GetFileName(catalogPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await _extractor.ExtractRawAsync(gameFolder, rawPath)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(65);
            var catalog = await WorldCatalog.LoadAsync(
                    rawPath,
                    cancellationToken)
                .ConfigureAwait(false);
            await catalog.SaveWindowsCacheAsync(
                    cachePath,
                    cancellationToken)
                .ConfigureAwait(false);
            File.Move(cachePath, catalogPath, overwrite: true);
            progress?.Report(100);
            return new LinuxWorldCatalogResult(
                catalog,
                LinuxWorldCatalogState.Refreshed,
                $"{catalog.Count:N0} world clusters loaded from the "
                + "current game files.",
                catalogPath,
                gameFolder);
        }
        finally
        {
            DeleteTemporaryFile(rawPath);
            DeleteTemporaryFile(cachePath);
        }
    }

    private static async Task<LinuxWorldCatalogResult?> TryLoadAsync(
        string catalogPath,
        LinuxWorldCatalogState state,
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
            var catalog = await WorldCatalog.LoadAsync(
                    catalogPath,
                    cancellationToken)
                .ConfigureAwait(false);
            return new LinuxWorldCatalogResult(
                catalog,
                state,
                $"{catalog.Count:N0} world clusters loaded. {message}",
                catalogPath,
                gameFolder);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Text.Json.JsonException
                                       or InvalidDataException)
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
