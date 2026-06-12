using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxItemsMetadataState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxItemsMetadataResult(
    ItemsMetadataCatalog Catalog,
    LinuxItemsMetadataState State,
    string Message,
    string CatalogPath,
    string? GameFolder);

internal interface IItemsMetadataExtractor
{
    bool IsSourceNewer(string catalogPath, string gameFolder);

    Task ExtractRawItemsJsonAsync(string gameFolder, string outputPath);
}

internal sealed class ItemsMetadataExtractor : IItemsMetadataExtractor
{
    public bool IsSourceNewer(string catalogPath, string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            "items");
    }

    public async Task ExtractRawItemsJsonAsync(string gameFolder, string outputPath)
    {
        var parent = Path.GetDirectoryName(outputPath)
                     ?? throw new InvalidDataException("The items-metadata output path has no directory.");
        var stagingDirectory = Path.Combine(parent, $".items-meta-extract.{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        Extractor? extractor = null;
        try
        {
            extractor = new Extractor(gameFolder, ServerType.Live);
            await extractor.ExtractGameDataAsync(stagingDirectory, ["items"]).ConfigureAwait(false);
            var extractedPath = Path.Combine(stagingDirectory, "items.json");
            if (!File.Exists(extractedPath))
            {
                throw new InvalidDataException("The extractor did not produce items.json.");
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}

internal sealed class LinuxItemsMetadataService
{
    private readonly IItemsMetadataExtractor _extractor;

    public LinuxItemsMetadataService()
        : this(new ItemsMetadataExtractor())
    {
    }

    internal LinuxItemsMetadataService(IItemsMetadataExtractor extractor)
    {
        _extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
    }

    public Task<LinuxItemsMetadataResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        return PrepareAsync(
            catalogOverride,
            gameFolder,
            LinuxDesktopPaths.GetItemsMetadataCatalogPath(),
            progress,
            cancellationToken);
    }

    internal async Task<LinuxItemsMetadataResult> PrepareAsync(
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
            catalogPath = Path.GetFullPath(catalogOverride ?? defaultCatalogPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new LinuxItemsMetadataResult(
                ItemsMetadataCatalog.Empty,
                LinuxItemsMetadataState.Faulted,
                $"The items-metadata cache path is invalid: {ex.Message}",
                catalogOverride ?? defaultCatalogPath,
                gameFolder);
        }

        var existing = await TryLoadAsync(catalogPath, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(catalogOverride))
        {
            progress?.Report(100);
            return existing is not null
                ? new LinuxItemsMetadataResult(
                    existing,
                    LinuxItemsMetadataState.Cached,
                    $"{existing.Count:N0} item recipes/details loaded.",
                    catalogPath,
                    gameFolder)
                : new LinuxItemsMetadataResult(
                    ItemsMetadataCatalog.Empty,
                    LinuxItemsMetadataState.Faulted,
                    $"The requested items metadata could not be loaded: {catalogPath}",
                    catalogPath,
                    gameFolder);
        }

        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            progress?.Report(100);
            return existing is not null
                ? new LinuxItemsMetadataResult(
                    existing,
                    LinuxItemsMetadataState.Cached,
                    $"{existing.Count:N0} cached item recipes/details loaded.",
                    catalogPath,
                    null)
                : new LinuxItemsMetadataResult(
                    ItemsMetadataCatalog.Empty,
                    LinuxItemsMetadataState.Missing,
                    "Item recipes/details metadata is unavailable.",
                    catalogPath,
                    null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(20);
        if (existing is not null && !_extractor.IsSourceNewer(catalogPath, gameFolder))
        {
            progress?.Report(100);
            return new LinuxItemsMetadataResult(
                existing,
                LinuxItemsMetadataState.Current,
                $"{existing.Count:N0} item recipes/details are current.",
                catalogPath,
                gameFolder);
        }

        var directory = Path.GetDirectoryName(catalogPath)
                        ?? throw new InvalidDataException("The items-metadata cache path has no directory.");
        Directory.CreateDirectory(directory);
        var rawItemsTemp = Path.Combine(directory, $".items-raw.{Guid.NewGuid():N}.tmp");
        try
        {
            await _extractor.ExtractRawItemsJsonAsync(gameFolder, rawItemsTemp).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(65);
            var parsed = await ItemsMetadataCatalog.LoadAsync(rawItemsTemp, cancellationToken).ConfigureAwait(false);
            await parsed.SaveCacheAsync(catalogPath, cancellationToken).ConfigureAwait(false);
            progress?.Report(100);
            return new LinuxItemsMetadataResult(
                parsed,
                LinuxItemsMetadataState.Refreshed,
                $"{parsed.Count:N0} item recipes/details extracted from game files.",
                catalogPath,
                gameFolder);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            progress?.Report(100);
            return existing is not null
                ? new LinuxItemsMetadataResult(
                    existing,
                    LinuxItemsMetadataState.Cached,
                    $"{existing.Count:N0} cached item recipes/details retained after refresh error: {ex.Message}",
                    catalogPath,
                    gameFolder)
                : new LinuxItemsMetadataResult(
                    ItemsMetadataCatalog.Empty,
                    LinuxItemsMetadataState.Faulted,
                    $"Items metadata extraction failed: {ex.Message}",
                    catalogPath,
                    gameFolder);
        }
        finally
        {
            try { File.Delete(rawItemsTemp); } catch { /* best-effort cleanup */ }
        }
    }

    private static async Task<ItemsMetadataCatalog?> TryLoadAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await ItemsMetadataCatalog.LoadAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Text.Json.JsonException
                                       or InvalidDataException)
        {
            return null;
        }
    }
}
