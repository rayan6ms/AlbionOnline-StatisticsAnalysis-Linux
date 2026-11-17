using System.Text.Json;
using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxCombatMetadataState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxCombatMetadataResult(
    MobCatalog MobCatalog,
    SpellCatalog SpellCatalog,
    LinuxCombatMetadataState State,
    string Message,
    string MobCatalogPath,
    string SpellCatalogPath,
    string? GameFolder,
    DashboardMobCatalog? DashboardMobCatalog = null);

internal interface ICombatMetadataExtractor
{
    bool IsMobSourceNewer(string catalogPath, string gameFolder);

    bool IsSpellSourceNewer(string catalogPath, string gameFolder);

    Task ExtractAsync(
        string gameFolder,
        string? mobOutputPath,
        string? spellOutputPath);
}

internal sealed class CombatMetadataExtractor : ICombatMetadataExtractor
{
    public bool IsMobSourceNewer(
        string catalogPath,
        string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            "mobs");
    }

    public bool IsSpellSourceNewer(
        string catalogPath,
        string gameFolder)
    {
        return Extractor.IsBinFileNewer(
            catalogPath,
            gameFolder,
            ServerType.Live,
            "spells");
    }

    public async Task ExtractAsync(
        string gameFolder,
        string? mobOutputPath,
        string? spellOutputPath)
    {
        var targetPath = mobOutputPath ?? spellOutputPath
                         ?? throw new ArgumentException(
                             "At least one combat-data output is required.");
        var parent = Path.GetDirectoryName(targetPath)
                     ?? throw new InvalidDataException(
                         "The combat-data output path has no directory.");
        var stagingDirectory = Path.Combine(
            parent,
            $".combat-extract.{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        Extractor? extractor = null;
        try
        {
            extractor = new Extractor(gameFolder, ServerType.Live);
            if (mobOutputPath is not null)
            {
                await extractor.ExtractGameDataAsync(
                        stagingDirectory,
                        ["mobs"])
                    .ConfigureAwait(false);
                MoveExtractedFile(
                    stagingDirectory,
                    "mobs.json",
                    mobOutputPath);
            }

            if (spellOutputPath is not null)
            {
                await extractor.ExtractGameDataFromXmlAsync(
                        stagingDirectory,
                        ["spells"])
                    .ConfigureAwait(false);
                MoveExtractedFile(
                    stagingDirectory,
                    "spells.xml",
                    spellOutputPath);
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

internal sealed class LinuxCombatMetadataService
{
    private readonly ICombatMetadataExtractor _extractor;

    public LinuxCombatMetadataService()
        : this(new CombatMetadataExtractor())
    {
    }

    internal LinuxCombatMetadataService(
        ICombatMetadataExtractor extractor)
    {
        _extractor = extractor;
    }

    public async Task<LinuxCombatMetadataResult> PrepareAsync(
        string? mobCatalogOverride,
        string? spellCatalogOverride,
        string? gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken = default,
        bool loadDashboardMobCatalog = true)
    {
        return await PrepareAsync(
                mobCatalogOverride,
                spellCatalogOverride,
                gameFolder,
                LinuxDesktopPaths.GetMobCatalogPath(),
                LinuxDesktopPaths.GetSpellCatalogPath(),
                progress,
                cancellationToken,
                loadDashboardMobCatalog)
            .ConfigureAwait(false);
    }

    internal async Task<DashboardMobCatalog?> LoadCachedDashboardMobCatalogAsync(
        string? mobCatalogOverride,
        CancellationToken cancellationToken = default)
    {
        var mobPathIsValid = TryResolvePath(
            mobCatalogOverride ?? LinuxDesktopPaths.GetMobCatalogPath(),
            out var mobCatalogPath,
            out _);
        if (!mobPathIsValid)
        {
            return null;
        }

        var dashboardMobCatalogPath = ResolveDashboardMobCatalogPath(mobCatalogPath);
        return await TryLoadDashboardMobAsync(dashboardMobCatalogPath, cancellationToken)
                   .ConfigureAwait(false)
               ?? await TryLoadDashboardMobAsync(mobCatalogPath, cancellationToken)
                   .ConfigureAwait(false);
    }

    internal async Task<LinuxCombatMetadataResult> PrepareAsync(
        string? mobCatalogOverride,
        string? spellCatalogOverride,
        string? gameFolder,
        string defaultMobCatalogPath,
        string defaultSpellCatalogPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        bool loadDashboardMobCatalog = true)
    {
        progress?.Report(5);
        var mobPathIsValid = TryResolvePath(
            mobCatalogOverride ?? defaultMobCatalogPath,
            out var mobCatalogPath,
            out var mobPathError);
        var spellPathIsValid = TryResolvePath(
            spellCatalogOverride ?? defaultSpellCatalogPath,
            out var spellCatalogPath,
            out var spellPathError);
        if (!mobPathIsValid || !spellPathIsValid)
        {
            return CreateResult(
                MobCatalog.Empty,
                SpellCatalog.Empty,
                LinuxCombatMetadataState.Faulted,
                "The combat-data cache path is invalid: "
                + (mobPathError ?? spellPathError),
                mobCatalogPath,
                spellCatalogPath,
                gameFolder);
        }

        var mobCatalog = await TryLoadMobAsync(
                mobCatalogPath,
                cancellationToken)
            .ConfigureAwait(false);
        var dashboardMobCatalogPath = ResolveDashboardMobCatalogPath(mobCatalogPath);
        var dashboardMobCatalog = loadDashboardMobCatalog
            ? await TryLoadDashboardMobAsync(
                    dashboardMobCatalogPath,
                    cancellationToken)
                .ConfigureAwait(false)
              ?? await TryLoadDashboardMobAsync(
                    mobCatalogPath,
                    cancellationToken)
                .ConfigureAwait(false)
            : null;
        var spellCatalog = await TryLoadSpellAsync(
                spellCatalogPath,
                cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(mobCatalogOverride)
            && mobCatalog is null)
        {
            progress?.Report(100);
            return CreateResult(
                MobCatalog.Empty,
                spellCatalog ?? SpellCatalog.Empty,
                LinuxCombatMetadataState.Faulted,
                "The requested mob catalog could not be loaded: "
                + mobCatalogPath,
                mobCatalogPath,
                spellCatalogPath,
                gameFolder);
        }

        if (!string.IsNullOrWhiteSpace(spellCatalogOverride)
            && spellCatalog is null)
        {
            progress?.Report(100);
            return CreateResult(
                mobCatalog ?? MobCatalog.Empty,
                SpellCatalog.Empty,
                LinuxCombatMetadataState.Faulted,
                "The requested spell catalog could not be loaded: "
                + spellCatalogPath,
                mobCatalogPath,
                spellCatalogPath,
                gameFolder);
        }

        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            progress?.Report(100);
            return mobCatalog is not null && spellCatalog is not null
                ? CreateResult(
                    mobCatalog,
                    spellCatalog,
                    LinuxCombatMetadataState.Cached,
                    BuildMessage(
                        mobCatalog,
                        spellCatalog,
                        "Albion game files were not found; using cached "
                        + "combat metadata."),
                    mobCatalogPath,
                    spellCatalogPath,
                    null,
                    dashboardMobCatalog)
                : CreateResult(
                    mobCatalog ?? MobCatalog.Empty,
                    spellCatalog ?? SpellCatalog.Empty,
                    LinuxCombatMetadataState.Missing,
                    "Combat metadata is unavailable. Select a valid Albion "
                    + "Online game folder.",
                    mobCatalogPath,
                    spellCatalogPath,
                    null,
                    dashboardMobCatalog);
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(15);
        var refreshMob =
            string.IsNullOrWhiteSpace(mobCatalogOverride)
            && (mobCatalog is null
                || _extractor.IsMobSourceNewer(
                    mobCatalogPath,
                    gameFolder));
        var refreshSpell =
            string.IsNullOrWhiteSpace(spellCatalogOverride)
            && (spellCatalog is null
                || _extractor.IsSpellSourceNewer(
                    spellCatalogPath,
                    gameFolder));
        if (!refreshMob && !refreshSpell)
        {
            progress?.Report(100);
            return CreateResult(
                mobCatalog!,
                spellCatalog!,
                string.IsNullOrWhiteSpace(mobCatalogOverride)
                && string.IsNullOrWhiteSpace(spellCatalogOverride)
                    ? LinuxCombatMetadataState.Current
                    : LinuxCombatMetadataState.Cached,
                BuildMessage(
                    mobCatalog!,
                    spellCatalog!,
                    "Combat metadata is current."),
                mobCatalogPath,
                spellCatalogPath,
                gameFolder,
                dashboardMobCatalog);
        }

        try
        {
            return await ExtractCatalogsAsync(
                    mobCatalog,
                    dashboardMobCatalog,
                    spellCatalog,
                    refreshMob,
                    refreshSpell,
                    mobCatalogPath,
                    dashboardMobCatalogPath,
                    spellCatalogPath,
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
            var fallbackMob = await TryLoadMobAsync(
                    mobCatalogPath,
                    cancellationToken)
                .ConfigureAwait(false);
            var fallbackSpell = await TryLoadSpellAsync(
                    spellCatalogPath,
                    cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(100);
            return fallbackMob is not null && fallbackSpell is not null
                ? CreateResult(
                    fallbackMob,
                    fallbackSpell,
                    LinuxCombatMetadataState.Cached,
                    BuildMessage(
                        fallbackMob,
                        fallbackSpell,
                        "Combat-metadata refresh failed; using the "
                        + $"previous caches: {ex.Message}"),
                    mobCatalogPath,
                    spellCatalogPath,
                    gameFolder)
                : CreateResult(
                    fallbackMob ?? MobCatalog.Empty,
                    fallbackSpell ?? SpellCatalog.Empty,
                    LinuxCombatMetadataState.Faulted,
                    $"Combat-metadata preparation failed: {ex.Message}",
                    mobCatalogPath,
                    spellCatalogPath,
                    gameFolder);
        }
    }

    private async Task<LinuxCombatMetadataResult> ExtractCatalogsAsync(
        MobCatalog? currentMobCatalog,
        DashboardMobCatalog? currentDashboardMobCatalog,
        SpellCatalog? currentSpellCatalog,
        bool refreshMob,
        bool refreshSpell,
        string mobCatalogPath,
        string dashboardMobCatalogPath,
        string spellCatalogPath,
        string gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(mobCatalogPath)
                        ?? throw new InvalidDataException(
                            "The mob-data cache path has no directory.");
        var spellDirectory = Path.GetDirectoryName(spellCatalogPath)
                             ?? throw new InvalidDataException(
                                 "The spell-data cache path has no directory.");
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(spellDirectory);
        var rawMobPath = CreateTemporaryPath(
            directory,
            "mobs-raw");
        var mobCachePath = CreateTemporaryPath(
            directory,
            Path.GetFileName(mobCatalogPath));
        var dashboardMobCachePath = CreateTemporaryPath(
            directory,
            Path.GetFileName(dashboardMobCatalogPath));
        var spellCachePath = CreateTemporaryPath(
            spellDirectory,
            Path.GetFileName(spellCatalogPath));
        try
        {
            await _extractor.ExtractAsync(
                    gameFolder,
                    refreshMob ? rawMobPath : null,
                    refreshSpell ? spellCachePath : null)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(55);

            var mobCatalog = currentMobCatalog;
            var dashboardMobCatalog = currentDashboardMobCatalog;
            if (refreshMob)
            {
                mobCatalog = await MobCatalog.LoadAsync(
                        rawMobPath,
                        cancellationToken)
                    .ConfigureAwait(false);
                await mobCatalog.SaveWindowsCacheAsync(
                        mobCachePath,
                        cancellationToken)
                    .ConfigureAwait(false);
                dashboardMobCatalog = await TryLoadDashboardMobAsync(
                        rawMobPath,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (dashboardMobCatalog is not null && dashboardMobCatalog.HasDashboardMetadata)
                {
                    await SaveDashboardMobCacheAsync(
                            dashboardMobCatalog,
                            dashboardMobCachePath,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var spellCatalog = currentSpellCatalog;
            if (refreshSpell)
            {
                spellCatalog = await SpellCatalog.LoadAsync(
                        spellCachePath,
                        cancellationToken)
                    .ConfigureAwait(false);
                SetPrivateFileMode(spellCachePath);
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(85);
            if (refreshMob)
            {
                File.Move(
                    mobCachePath,
                    mobCatalogPath,
                    overwrite: true);
                if (File.Exists(dashboardMobCachePath))
                {
                    File.Move(
                        dashboardMobCachePath,
                        dashboardMobCatalogPath,
                        overwrite: true);
                }
            }

            if (refreshSpell)
            {
                File.Move(
                    spellCachePath,
                    spellCatalogPath,
                    overwrite: true);
            }

            progress?.Report(100);
            return CreateResult(
                mobCatalog!,
                spellCatalog!,
                LinuxCombatMetadataState.Refreshed,
                BuildMessage(
                    mobCatalog!,
                    spellCatalog!,
                    "Combat metadata loaded from the current game files."),
                mobCatalogPath,
                spellCatalogPath,
                gameFolder,
                dashboardMobCatalog);
        }
        finally
        {
            DeleteTemporaryFile(rawMobPath);
            DeleteTemporaryFile(mobCachePath);
            DeleteTemporaryFile(dashboardMobCachePath);
            DeleteTemporaryFile(spellCachePath);
        }
    }

    private static LinuxCombatMetadataResult CreateResult(
        MobCatalog mobCatalog,
        SpellCatalog spellCatalog,
        LinuxCombatMetadataState state,
        string message,
        string mobCatalogPath,
        string spellCatalogPath,
        string? gameFolder,
        DashboardMobCatalog? dashboardMobCatalog = null)
    {
        return new LinuxCombatMetadataResult(
            mobCatalog,
            spellCatalog,
            state,
            message,
            mobCatalogPath,
            spellCatalogPath,
            gameFolder,
            dashboardMobCatalog);
    }

    private static string ResolveDashboardMobCatalogPath(string mobCatalogPath)
    {
        var directory = Path.GetDirectoryName(mobCatalogPath);
        return string.IsNullOrWhiteSpace(directory)
            ? LinuxDesktopPaths.GetDashboardMobCatalogPath()
            : Path.Combine(directory, "dashboard-mobs.json");
    }

    private static async Task<DashboardMobCatalog?> TryLoadDashboardMobAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var catalog = await DashboardMobCatalog.LoadAsync(stream, cancellationToken)
                .ConfigureAwait(false);
            return catalog.HasDashboardMetadata ? catalog : null;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or JsonException
                                       or InvalidDataException)
        {
            return null;
        }
    }

    private static async Task SaveDashboardMobCacheAsync(
        DashboardMobCatalog catalog,
        string outputPath,
        CancellationToken cancellationToken)
    {
        await using (var stream = File.Create(outputPath))
        {
            await JsonSerializer.SerializeAsync(
                    stream,
                    catalog.Entries,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        SetPrivateFileMode(outputPath);
    }

    private static string BuildMessage(
        MobCatalog mobCatalog,
        SpellCatalog spellCatalog,
        string suffix)
    {
        return $"{mobCatalog.Count:N0} mobs and "
               + $"{spellCatalog.Count:N0} spell indices loaded. {suffix}";
    }

    private static async Task<MobCatalog?> TryLoadMobAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await MobCatalog.LoadAsync(path, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Text.Json.JsonException
                                       or InvalidDataException)
        {
            return null;
        }
    }

    private static async Task<SpellCatalog?> TryLoadSpellAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await SpellCatalog.LoadAsync(path, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Xml.XmlException
                                       or FormatException
                                       or InvalidDataException)
        {
            return null;
        }
    }

    private static bool TryResolvePath(
        string path,
        out string resolved,
        out string? error)
    {
        try
        {
            resolved = Path.GetFullPath(path);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            resolved = path;
            error = ex.Message;
            return false;
        }
    }

    private static string CreateTemporaryPath(
        string directory,
        string name)
    {
        return Path.Combine(
            directory,
            $".{name}.{Guid.NewGuid():N}.tmp");
    }

    private static void SetPrivateFileMode(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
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
