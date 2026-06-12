using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxCraftingMetadataState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxCraftingMetadataResult(
    CraftingModifierCatalog CraftingModifiers,
    HideoutPowerLevelCatalog HideoutPowerLevels,
    LinuxCraftingMetadataState State,
    string Message,
    string CraftingModifiersPath,
    string HideoutPowerLevelsPath,
    string? GameFolder);

internal interface ICraftingMetadataExtractor
{
    bool IsCraftingModifiersSourceNewer(
        string catalogPath,
        string gameFolder);

    bool IsHideoutSourceNewer(
        string catalogPath,
        string gameFolder);

    Task ExtractAsync(
        string gameFolder,
        string? craftingModifiersOutputPath,
        string? hideoutOutputPath);
}

internal sealed class CraftingMetadataExtractor : ICraftingMetadataExtractor
{
    public bool IsCraftingModifiersSourceNewer(
        string catalogPath,
        string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            "craftingmodifiers");
    }

    public bool IsHideoutSourceNewer(
        string catalogPath,
        string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            "hideouts");
    }

    public async Task ExtractAsync(
        string gameFolder,
        string? craftingModifiersOutputPath,
        string? hideoutOutputPath)
    {
        var targetPath = craftingModifiersOutputPath ?? hideoutOutputPath
                         ?? throw new ArgumentException(
                             "At least one crafting-data output is required.");
        var parent = Path.GetDirectoryName(targetPath)
                     ?? throw new InvalidDataException(
                         "The crafting-data output path has no directory.");
        var stagingDirectory = Path.Combine(
            parent,
            $".crafting-extract.{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        Extractor? extractor = null;
        try
        {
            extractor = new Extractor(gameFolder, ServerType.Live);
            var names = new List<string>();
            if (craftingModifiersOutputPath is not null)
            {
                names.Add("craftingmodifiers");
            }

            if (hideoutOutputPath is not null)
            {
                names.Add("hideouts");
            }

            await extractor.ExtractGameDataAsync(
                    stagingDirectory,
                    names.ToArray())
                .ConfigureAwait(false);
            if (craftingModifiersOutputPath is not null)
            {
                MoveExtractedFile(
                    stagingDirectory,
                    "craftingmodifiers.json",
                    craftingModifiersOutputPath);
            }

            if (hideoutOutputPath is not null)
            {
                MoveExtractedFile(
                    stagingDirectory,
                    "hideouts.json",
                    hideoutOutputPath);
            }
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

    private static void MoveExtractedFile(
        string stagingDirectory,
        string fileName,
        string outputPath)
    {
        var extractedPath = Path.Combine(stagingDirectory, fileName);
        if (!File.Exists(extractedPath))
        {
            throw new InvalidDataException(
                $"The extractor did not produce {fileName}.");
        }

        File.Move(extractedPath, outputPath, overwrite: true);
    }
}

internal sealed class LinuxCraftingMetadataService
{
    private readonly ICraftingMetadataExtractor _extractor;

    public LinuxCraftingMetadataService()
        : this(new CraftingMetadataExtractor())
    {
    }

    internal LinuxCraftingMetadataService(
        ICraftingMetadataExtractor extractor)
    {
        _extractor = extractor;
    }

    public Task<LinuxCraftingMetadataResult> PrepareAsync(
        string? craftingModifiersOverride,
        string? hideoutOverride,
        string? gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        return PrepareAsync(
            craftingModifiersOverride,
            hideoutOverride,
            gameFolder,
            LinuxDesktopPaths.GetCraftingModifiersCatalogPath(),
            LinuxDesktopPaths.GetHideoutPowerLevelsCatalogPath(),
            progress,
            cancellationToken);
    }

    internal async Task<LinuxCraftingMetadataResult> PrepareAsync(
        string? craftingModifiersOverride,
        string? hideoutOverride,
        string? gameFolder,
        string defaultCraftingModifiersPath,
        string defaultHideoutPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(5);
        var modifiersPathIsValid = TryResolvePath(
                craftingModifiersOverride ?? defaultCraftingModifiersPath,
                out var craftingModifiersPath,
                out var craftingPathError);
        var hideoutPathIsValid = TryResolvePath(
                hideoutOverride ?? defaultHideoutPath,
                out var hideoutPath,
                out var hideoutPathError);
        if (!modifiersPathIsValid || !hideoutPathIsValid)
        {
            return CreateResult(
                CraftingModifierCatalog.Empty,
                HideoutPowerLevelCatalog.Empty,
                LinuxCraftingMetadataState.Faulted,
                "The crafting-data cache path is invalid: "
                + (craftingPathError ?? hideoutPathError),
                craftingModifiersPath,
                hideoutPath,
                gameFolder);
        }

        var modifiers = await TryLoadModifiersAsync(
                craftingModifiersPath,
                cancellationToken)
            .ConfigureAwait(false);
        var hideouts = await TryLoadHideoutsAsync(
                hideoutPath,
                cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(craftingModifiersOverride)
            && modifiers is null)
        {
            progress?.Report(100);
            return CreateResult(
                CraftingModifierCatalog.Empty,
                hideouts ?? HideoutPowerLevelCatalog.Empty,
                LinuxCraftingMetadataState.Faulted,
                "The requested crafting-modifier catalog could not be "
                + "loaded: " + craftingModifiersPath,
                craftingModifiersPath,
                hideoutPath,
                gameFolder);
        }

        if (!string.IsNullOrWhiteSpace(hideoutOverride)
            && hideouts is null)
        {
            progress?.Report(100);
            return CreateResult(
                modifiers ?? CraftingModifierCatalog.Empty,
                HideoutPowerLevelCatalog.Empty,
                LinuxCraftingMetadataState.Faulted,
                "The requested hideout catalog could not be loaded: "
                + hideoutPath,
                craftingModifiersPath,
                hideoutPath,
                gameFolder);
        }

        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            progress?.Report(100);
            return modifiers is not null && hideouts is not null
                ? CreateResult(
                    modifiers,
                    hideouts,
                    LinuxCraftingMetadataState.Cached,
                    BuildMessage(
                        modifiers,
                        hideouts,
                        "Albion game files were not found; using cached "
                        + "crafting metadata."),
                    craftingModifiersPath,
                    hideoutPath,
                    null)
                : CreateResult(
                    modifiers ?? CraftingModifierCatalog.Empty,
                    hideouts ?? HideoutPowerLevelCatalog.Empty,
                    LinuxCraftingMetadataState.Missing,
                    "Crafting metadata is unavailable. Select a valid "
                    + "Albion Online game folder.",
                    craftingModifiersPath,
                    hideoutPath,
                    null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(15);
        var refreshModifiers =
            string.IsNullOrWhiteSpace(craftingModifiersOverride)
            && (modifiers is null
                || _extractor.IsCraftingModifiersSourceNewer(
                    craftingModifiersPath,
                    gameFolder));
        var refreshHideouts =
            string.IsNullOrWhiteSpace(hideoutOverride)
            && (hideouts is null
                || _extractor.IsHideoutSourceNewer(
                    hideoutPath,
                    gameFolder));
        if (!refreshModifiers && !refreshHideouts)
        {
            progress?.Report(100);
            return CreateResult(
                modifiers!,
                hideouts!,
                string.IsNullOrWhiteSpace(craftingModifiersOverride)
                && string.IsNullOrWhiteSpace(hideoutOverride)
                    ? LinuxCraftingMetadataState.Current
                    : LinuxCraftingMetadataState.Cached,
                BuildMessage(
                    modifiers!,
                    hideouts!,
                    "Crafting metadata is current."),
                craftingModifiersPath,
                hideoutPath,
                gameFolder);
        }

        try
        {
            return await ExtractCatalogsAsync(
                    modifiers,
                    hideouts,
                    refreshModifiers,
                    refreshHideouts,
                    craftingModifiersPath,
                    hideoutPath,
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
            var fallbackModifiers = await TryLoadModifiersAsync(
                    craftingModifiersPath,
                    cancellationToken)
                .ConfigureAwait(false);
            var fallbackHideouts = await TryLoadHideoutsAsync(
                    hideoutPath,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return fallbackModifiers is not null
                   && fallbackHideouts is not null
                ? CreateResult(
                    fallbackModifiers,
                    fallbackHideouts,
                    LinuxCraftingMetadataState.Cached,
                    BuildMessage(
                        fallbackModifiers,
                        fallbackHideouts,
                        "Crafting-metadata refresh failed; using the "
                        + $"previous caches: {ex.Message}"),
                    craftingModifiersPath,
                    hideoutPath,
                    gameFolder)
                : CreateResult(
                    fallbackModifiers ?? CraftingModifierCatalog.Empty,
                    fallbackHideouts ?? HideoutPowerLevelCatalog.Empty,
                    LinuxCraftingMetadataState.Faulted,
                    $"Crafting-metadata preparation failed: {ex.Message}",
                    craftingModifiersPath,
                    hideoutPath,
                    gameFolder);
        }
    }

    private async Task<LinuxCraftingMetadataResult> ExtractCatalogsAsync(
        CraftingModifierCatalog? currentModifiers,
        HideoutPowerLevelCatalog? currentHideouts,
        bool refreshModifiers,
        bool refreshHideouts,
        string modifiersPath,
        string hideoutPath,
        string gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var modifiersDirectory = Path.GetDirectoryName(modifiersPath)
                                 ?? throw new InvalidDataException(
                                     "The crafting-modifier cache has no "
                                     + "directory.");
        var hideoutDirectory = Path.GetDirectoryName(hideoutPath)
                               ?? throw new InvalidDataException(
                                   "The hideout cache has no directory.");
        Directory.CreateDirectory(modifiersDirectory);
        Directory.CreateDirectory(hideoutDirectory);
        var rawModifiers = TemporaryPath(
            modifiersDirectory,
            "craftingmodifiers-raw");
        var rawHideouts = TemporaryPath(
            hideoutDirectory,
            "hideouts-raw");
        var modifiersCache = TemporaryPath(
            modifiersDirectory,
            Path.GetFileName(modifiersPath));
        var hideoutCache = TemporaryPath(
            hideoutDirectory,
            Path.GetFileName(hideoutPath));
        try
        {
            await _extractor.ExtractAsync(
                    gameFolder,
                    refreshModifiers ? rawModifiers : null,
                    refreshHideouts ? rawHideouts : null)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(55);
            var modifiers = currentModifiers;
            if (refreshModifiers)
            {
                modifiers = await CraftingModifierCatalog.LoadAsync(
                        rawModifiers,
                        cancellationToken)
                    .ConfigureAwait(false);
                await modifiers.SaveWindowsCacheAsync(
                        modifiersCache,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var hideouts = currentHideouts;
            if (refreshHideouts)
            {
                hideouts = await HideoutPowerLevelCatalog.LoadAsync(
                        rawHideouts,
                        cancellationToken)
                    .ConfigureAwait(false);
                await hideouts.SaveWindowsCacheAsync(
                        hideoutCache,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(85);
            if (refreshModifiers)
            {
                File.Move(modifiersCache, modifiersPath, overwrite: true);
            }

            if (refreshHideouts)
            {
                File.Move(hideoutCache, hideoutPath, overwrite: true);
            }

            progress?.Report(100);
            return CreateResult(
                modifiers!,
                hideouts!,
                LinuxCraftingMetadataState.Refreshed,
                BuildMessage(
                    modifiers!,
                    hideouts!,
                    "Crafting metadata loaded from the current game files."),
                modifiersPath,
                hideoutPath,
                gameFolder);
        }
        finally
        {
            DeleteTemporaryFile(rawModifiers);
            DeleteTemporaryFile(rawHideouts);
            DeleteTemporaryFile(modifiersCache);
            DeleteTemporaryFile(hideoutCache);
        }
    }

    private static async Task<CraftingModifierCatalog?>
        TryLoadModifiersAsync(
            string path,
            CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await CraftingModifierCatalog.LoadAsync(
                    path,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDataFailure(ex))
        {
            return null;
        }
    }

    private static async Task<HideoutPowerLevelCatalog?>
        TryLoadHideoutsAsync(
            string path,
            CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await HideoutPowerLevelCatalog.LoadAsync(
                    path,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDataFailure(ex))
        {
            return null;
        }
    }

    private static bool TryResolvePath(
        string path,
        out string fullPath,
        out string? error)
    {
        try
        {
            fullPath = Path.GetFullPath(path);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            fullPath = path;
            error = ex.Message;
            return false;
        }
    }

    private static bool IsDataFailure(Exception ex)
    {
        return ex is IOException
            or UnauthorizedAccessException
            or System.Text.Json.JsonException
            or InvalidDataException
            or FormatException;
    }

    private static LinuxCraftingMetadataResult CreateResult(
        CraftingModifierCatalog modifiers,
        HideoutPowerLevelCatalog hideouts,
        LinuxCraftingMetadataState state,
        string message,
        string modifiersPath,
        string hideoutPath,
        string? gameFolder)
    {
        return new LinuxCraftingMetadataResult(
            modifiers,
            hideouts,
            state,
            message,
            modifiersPath,
            hideoutPath,
            gameFolder);
    }

    private static string BuildMessage(
        CraftingModifierCatalog modifiers,
        HideoutPowerLevelCatalog hideouts,
        string suffix)
    {
        return $"{modifiers.Count:N0} crafting locations and "
               + $"{hideouts.Count:N0} hideout power levels loaded. "
               + suffix;
    }

    private static string TemporaryPath(
        string directory,
        string name)
    {
        return Path.Combine(
            directory,
            $".{name}.{Guid.NewGuid():N}.tmp");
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
