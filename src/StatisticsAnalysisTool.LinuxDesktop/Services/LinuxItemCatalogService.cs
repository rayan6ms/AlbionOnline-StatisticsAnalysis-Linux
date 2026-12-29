using System.Text.RegularExpressions;
using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxItemCatalogState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxItemCatalogResult(
    ItemCatalog Catalog,
    LinuxItemCatalogState State,
    string Message,
    string CatalogPath,
    string? GameFolder);

internal interface IIndexedItemCatalogExtractor
{
    bool IsValidGameFolder(string path);

    bool IsSourceNewer(
        string catalogPath,
        string gameFolder,
        string fileName);

    Task ExtractAsync(
        string gameFolder,
        string outputDirectory,
        string outputFileName);
}

internal sealed class IndexedItemCatalogExtractor
    : IIndexedItemCatalogExtractor
{
    public bool IsValidGameFolder(string path)
    {
        return Extractor.IsValidMainGameFolder(path, ServerType.Live);
    }

    public bool IsSourceNewer(
        string catalogPath,
        string gameFolder,
        string fileName)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            fileName);
    }

    public async Task ExtractAsync(
        string gameFolder,
        string outputDirectory,
        string outputFileName)
    {
        var extractor = new Extractor(gameFolder, ServerType.Live);
        try
        {
            await extractor.ExtractIndexedItemGameDataAsync(
                    outputDirectory,
                    outputFileName)
                .ConfigureAwait(false);
        }
        finally
        {
            extractor.Dispose();
        }
    }
}

internal sealed partial class LinuxItemCatalogService
{
    private const string SteamAppId = "761890";
    private const string SteamInstallDirectory = "Albion Online";
    private readonly IIndexedItemCatalogExtractor _extractor;

    public LinuxItemCatalogService()
        : this(new IndexedItemCatalogExtractor())
    {
    }

    internal LinuxItemCatalogService(
        IIndexedItemCatalogExtractor extractor)
    {
        _extractor = extractor;
    }

    public async Task<LinuxItemCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolderOverride,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default,
        string? preferredCulture = null)
    {
        return await PrepareAsync(
                catalogOverride,
                gameFolderOverride,
                null,
                progress,
                cancellationToken,
                preferredCulture)
            .ConfigureAwait(false);
    }

    public async Task<LinuxItemCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolderOverride,
        CancellationToken cancellationToken = default)
    {
        return await PrepareAsync(
                catalogOverride,
                gameFolderOverride,
                defaultCatalogOverride: null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<LinuxItemCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolderOverride,
        string? defaultCatalogOverride,
        CancellationToken cancellationToken = default)
    {
        return await PrepareAsync(
                catalogOverride,
                gameFolderOverride,
                defaultCatalogOverride,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<LinuxItemCatalogResult> PrepareAsync(
        string? catalogOverride,
        string? gameFolderOverride,
        string? defaultCatalogOverride,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default,
        string? preferredCulture = null)
    {
        progress?.Report(5);
        string catalogPath;
        try
        {
            catalogPath = Path.GetFullPath(
                catalogOverride
                ?? defaultCatalogOverride
                ?? LinuxDesktopPaths.GetIndexedItemsPath());
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            return new LinuxItemCatalogResult(
                ItemCatalog.Empty,
                LinuxItemCatalogState.Faulted,
                $"The item-data cache path is invalid: {ex.Message}",
                catalogOverride ?? defaultCatalogOverride ?? string.Empty,
                null);
        }

        if (!string.IsNullOrWhiteSpace(catalogOverride))
        {
            var explicitResult = await LoadExplicitCatalogAsync(
                    catalogPath,
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return explicitResult;
        }

        string? gameFolder;
        try
        {
            gameFolder = FindGameFolder(gameFolderOverride);
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            return await LoadCachedCatalogAsync(
                    catalogPath,
                    $"The requested Albion game path is invalid: {ex.Message}",
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (gameFolder is null)
        {
            var cachedResult = await LoadCachedCatalogAsync(
                    catalogPath,
                    "Albion game files were not found; using cached item data.",
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return cachedResult;
        }

        progress?.Report(15);
        var needsRefresh =
            _extractor.IsSourceNewer(
                catalogPath,
                gameFolder,
                "items")
            || _extractor.IsSourceNewer(
                catalogPath,
                gameFolder,
                "localization");
        if (!needsRefresh)
        {
            var current = await TryLoadAsync(
                    catalogPath,
                    LinuxItemCatalogState.Current,
                    "Item data is current.",
                    gameFolder,
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
            if (current is not null)
            {
                if (current.Catalog.HasEquipmentMetadata
                    && current.Catalog.HasLoggingTypeMetadata
                    && current.Catalog.HasItemSearchMetadata
                    && current.Catalog.HasItemWindowInformationMetadata
                    && current.Catalog.HasGatheringMetadata)
                {
                    progress?.Report(100);
                    return current;
                }
            }
        }

        try
        {
            return await ExtractCatalogAsync(
                    catalogPath,
                    gameFolder,
                    progress,
                    preferredCulture,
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
                    LinuxItemCatalogState.Cached,
                    $"Item-data refresh failed; using the previous cache: "
                    + ex.Message,
                    gameFolder,
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return fallback
                   ?? new LinuxItemCatalogResult(
                       ItemCatalog.Empty,
                       LinuxItemCatalogState.Faulted,
                       $"Item-data preparation failed: {ex.Message}",
                       catalogPath,
                       gameFolder);
        }
    }

    private async Task<LinuxItemCatalogResult> ExtractCatalogAsync(
        string catalogPath,
        string gameFolder,
        IProgress<double>? progress,
        string? preferredCulture,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(catalogPath)
                        ?? throw new InvalidDataException(
                            "The item-data cache path has no directory.");
        Directory.CreateDirectory(directory);
        var tempFileName =
            $".{Path.GetFileName(catalogPath)}.{Guid.NewGuid():N}.tmp";
        var tempPath = Path.Combine(directory, tempFileName);
        try
        {
            await _extractor.ExtractAsync(
                    gameFolder,
                    directory,
                    tempFileName)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(75);
            var catalog = await ItemCatalog.LoadAsync(
                    tempPath,
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!catalog.HasGatheringMetadata)
                throw new InvalidDataException("Extracted items lack validated Gathering metadata.");
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    tempPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, catalogPath, overwrite: true);
            progress?.Report(100);
            return new LinuxItemCatalogResult(
                catalog,
                LinuxItemCatalogState.Refreshed,
                $"{catalog.Count:N0} items loaded from the current game files.",
                catalogPath,
                gameFolder);
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<LinuxItemCatalogResult> LoadExplicitCatalogAsync(
        string catalogPath,
        string? preferredCulture,
        CancellationToken cancellationToken)
    {
        return await TryLoadAsync(
                   catalogPath,
                   LinuxItemCatalogState.Cached,
                   "Item data loaded from the requested catalog.",
                   null,
                   preferredCulture,
                   cancellationToken)
               .ConfigureAwait(false)
               ?? new LinuxItemCatalogResult(
                   ItemCatalog.Empty,
                   LinuxItemCatalogState.Faulted,
                   $"The requested item catalog could not be loaded: "
                   + catalogPath,
                   catalogPath,
                   null);
    }

    private static async Task<LinuxItemCatalogResult> LoadCachedCatalogAsync(
        string catalogPath,
        string message,
        string? preferredCulture,
        CancellationToken cancellationToken)
    {
        return await TryLoadAsync(
                   catalogPath,
                   LinuxItemCatalogState.Cached,
                   message,
                   null,
                   preferredCulture,
                   cancellationToken)
               .ConfigureAwait(false)
               ?? new LinuxItemCatalogResult(
                   ItemCatalog.Empty,
                   LinuxItemCatalogState.Missing,
                   "Item data is unavailable. Install Albion Online or pass "
                   + "--game-folder/--item-catalog.",
                   catalogPath,
                   null);
    }

    private static async Task<LinuxItemCatalogResult?> TryLoadAsync(
        string catalogPath,
        LinuxItemCatalogState state,
        string message,
        string? gameFolder,
        string? preferredCulture,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(catalogPath))
        {
            return null;
        }

        try
        {
            var catalog = await ItemCatalog.LoadAsync(
                    catalogPath,
                    preferredCulture,
                    cancellationToken)
                .ConfigureAwait(false);
            return new LinuxItemCatalogResult(
                catalog,
                state,
                $"{catalog.Count:N0} items loaded. {message}",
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

    internal bool IsValidGameFolder(string path)
    {
        try
        {
            return _extractor.IsValidGameFolder(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            return false;
        }
    }

    internal string? FindGameFolder(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var fullPath = Path.GetFullPath(explicitPath);
            return _extractor.IsValidGameFolder(fullPath)
                ? fullPath
                : null;
        }

        var candidates = new List<string>();
        AddCandidate(
            candidates,
            Environment.GetEnvironmentVariable("ALBION_ONLINE_PATH"));
        var userProfile = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile);
        foreach (var steamRoot in new[]
                 {
                     Path.Combine(userProfile, ".local", "share", "Steam"),
                     Path.Combine(userProfile, ".steam", "steam"),
                     Path.Combine(userProfile, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
                     Path.Combine(userProfile, ".var", "app", "com.valvesoftware.Steam", ".steam", "steam"),
                     Path.Combine(userProfile, ".var", "app", "com.valvesoftware.Steam", "data", "Steam"),
                     Path.Combine(userProfile, "snap", "steam", "common", ".local", "share", "Steam")
                 })
        {
            AddSteamLibraryCandidates(candidates, steamRoot);
        }

        // Standalone native Linux, Flatpak Albion, Lutris, and Heroic installs.
        foreach (var directCandidate in new[]
                 {
                     Path.Combine(userProfile, "albiononline"),
                     Path.Combine(userProfile, "albiononline", "game_x64"),
                     Path.Combine(userProfile, ".local", "share", "albiononline"),
                     Path.Combine(userProfile, ".var", "app", "com.albiononline.AlbionOnline", "data", "albiononline"),
                     Path.Combine(userProfile, ".var", "app", "com.albiononline.AlbionOnline", ".local", "share", "albiononline"),
                     Path.Combine(userProfile, "Games", "albion-online"),
                     Path.Combine(userProfile, "Games", "Heroic", "Albion Online"),
                     "/opt/albiononline"
                 })
        {
            AddCandidate(candidates, directCandidate);
        }

        return candidates.FirstOrDefault(_extractor.IsValidGameFolder);
    }

    private static void AddSteamLibraryCandidates(
        ICollection<string> candidates,
        string steamRoot)
    {
        AddCandidate(
            candidates,
            Path.Combine(
                steamRoot,
                "steamapps",
                "common",
                SteamInstallDirectory));
        foreach (var libraryFile in new[]
                 {
                     Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
                     Path.Combine(steamRoot, "config", "libraryfolders.vdf")
                 })
        {
            if (!File.Exists(libraryFile))
            {
                continue;
            }

            try
            {
                var content = File.ReadAllText(libraryFile);
                if (!content.Contains(
                        $"\"{SteamAppId}\"",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (Match match in SteamLibraryPathRegex().Matches(content))
                {
                    var path = match.Groups["path"].Value
                        .Replace(@"\\", @"\", StringComparison.Ordinal);
                    AddCandidate(
                        candidates,
                        Path.Combine(
                            path,
                            "steamapps",
                            "common",
                            SteamInstallDirectory));
                }
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void AddCandidate(
        ICollection<string> candidates,
        string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate)
            && !candidates.Contains(
                candidate,
                StringComparer.Ordinal))
        {
            candidates.Add(candidate);
        }
    }

    [GeneratedRegex(
        "\"path\"\\s+\"(?<path>[^\"]+)\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex SteamLibraryPathRegex();
}
