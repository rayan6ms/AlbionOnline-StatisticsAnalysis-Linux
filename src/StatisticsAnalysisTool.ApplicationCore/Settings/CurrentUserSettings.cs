using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Settings;

public enum CurrentServerType
{
    Live,
    Staging,
    Playground
}

public enum CurrentPacketProviderKind
{
    Sockets = 1,
    Npcap = 2
}

public enum CurrentAutoDeleteGatheringStats
{
    Unknown,
    NeverDelete,
    DeleteAfter7Days,
    DeleteAfter14Days,
    DeleteAfter30Days,
    DeleteAfter365Days
}

public sealed class CurrentMainTabLocationFilterSettingsObject
{
    public int Location { get; set; }
    public bool IsChecked { get; set; }
}

public sealed class CurrentNetworkDeviceSettingsObject
{
    public string Identifier { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsSelected { get; set; } = true;
}

public sealed class CurrentSettingsObject
{
    public const string DefaultPacketFilter = "udp and (port 5055 or port 5056 or port 5058)";

    public string? CurrentCultureIetfLanguageTag { get; set; }
    public bool HasCompletedFirstStartGuide { get; set; }
    public string PacketFilter { get; set; } = DefaultPacketFilter;
    public CurrentPacketProviderKind PacketProvider { get; set; } = CurrentPacketProviderKind.Npcap;
    public CurrentServerType ServerType { get; set; } = CurrentServerType.Live;
    public AlbionServerLocation StartupUserDataServerLocation { get; set; } = AlbionServerLocation.Europe;
    public string? MainTrackingCharacterName { get; set; }
    public int BackupIntervalByDays { get; set; } = 1;
    public int MaximumNumberOfBackups { get; set; } = 10;
    public string? BackupStorageDirectoryPath { get; set; }
    public bool IsInfoWindowShownOnStart { get; set; } = true;
    public string SelectedAlertSound { get; set; } = string.Empty;
    public string SelectedDeathAlertSound { get; set; } = string.Empty;
    public double AlertSoundVolumePercentage { get; set; } = 100;
    public double DeathAlertSoundVolumePercentage { get; set; } = 100;
    public string AlbionDataProjectBaseUrlWest { get; set; } = "https://west.albion-online-data.com/api/v2/";
    public string AlbionDataProjectBaseUrlEast { get; set; } = "https://east.albion-online-data.com/api/v2/";
    public string AlbionDataProjectBaseUrlEurope { get; set; } = "https://europe.albion-online-data.com/api/v2/";
    public string AlbionOnlineApiBaseUrlWest { get; set; } = "https://gameinfo.albiononline.com";
    public string AlbionOnlineApiBaseUrlEast { get; set; } = "https://gameinfo-sgp.albiononline.com";
    public string AlbionOnlineApiBaseUrlEurope { get; set; } = "https://gameinfo-ams.albiononline.com";
    public double MainWindowHeight { get; set; } = 100;
    public double MainWindowWidth { get; set; } = 100;
    public double MainWindowLeftPosition { get; set; }
    public double MainWindowTopPosition { get; set; }
    public bool MainWindowMaximized { get; set; }
    public bool IsStartWithWindowsActive { get; set; }
    public bool IsStartInSystemTrayActive { get; set; }
    public bool IsOpenWithGameActive { get; set; }
    public bool IsHideWithGameActive { get; set; }
    public bool IsStartTrackingWithGameActive { get; set; }
    public bool IsStopTrackingWithGameActive { get; set; }
    public bool IsMinimizeToSystemTrayActive { get; set; }
    public bool IsNavigationMenuOpen { get; set; } = true;
    public bool IsTrackingResetByMapChangeActive { get; set; }
    public bool IsMainTrackerFilterSilver { get; set; }
    public bool IsMainTrackerFilterFame { get; set; }
    public bool IsMainTrackerFilterFaction { get; set; }
    public bool IsMainTrackerFilterSeasonPoints { get; set; }
    public bool IsMainTrackerFilterEquipmentLoot { get; set; } = true;
    public bool IsMainTrackerFilterConsumableLoot { get; set; } = true;
    public bool IsMainTrackerFilterSimpleLoot { get; set; } = true;
    public bool IsMainTrackerFilterUnknownLoot { get; set; } = true;
    public bool IsMainTrackerFilterKill { get; set; }
    public bool IsDamageMeterTrackingActive { get; set; } = true;
    public DashboardContentType? DamageMeterContentType { get; set; }
    public DashboardContentType? DamageMeterSnapshotContentType { get; set; }
    public bool IsTrackingPartyLootOnly { get; set; }
    public bool IsTrackingSilver { get; set; }
    public bool IsTrackingFame { get; set; }
    public bool IsTrackingMobLoot { get; set; }
    public bool IsTrackingPlayerLoot { get; set; } = true;
    public bool IsTrackingKill { get; set; }
    public bool IsSuggestPreReleaseUpdatesActive { get; set; }
    public bool IsLootFromMobShown { get; set; }
    public double MailMonitoringGridSplitterPosition { get; set; } = 125;
    public double DungeonsGridSplitterPosition { get; set; } = 125;
    public double StorageHistoryGridSplitterPosition { get; set; } = 125;
    public double DamageMeterGridSplitterPosition { get; set; } = 125;
    public double PartyBuilderGridSplitterPosition { get; set; } = 125;
    public double GuildGridSplitterPosition { get; set; } = 125;
    public bool ShortDamageMeterToClipboard { get; set; }
    public bool OnlyDamageToPlayersCounts { get; set; }
    public bool IsTradeMonitoringActive { get; set; } = true;
    public bool IsTradeMonitoringFilterCardExpanded { get; set; } = true;
    public bool IsCraftingCostsMonitoringActive { get; set; } = true;
    public bool IsPlayerTradeMonitoringActive { get; set; } = true;
    public bool IgnoreMailsWithZeroValues { get; set; }
    public int DeleteTradesOlderThanSpecifiedDays { get; set; }
    public bool IsSnapshotAfterMapChangeActive { get; set; }
    public bool IsDamageMeterResetByMapChangeActive { get; set; }
    public bool IsDamageMeterResetBeforeCombatActive { get; set; }
    public double TradeMonitoringMarketTaxRate { get; set; } = 4;
    public double TradeMonitoringMarketTaxSetupRate { get; set; } = 2.5;
    public bool IsDungeonPlayerLootVisible { get; set; }
    public bool IsDungeonTrackingActive { get; set; } = true;
    public bool IsLoggingTrackingActive { get; set; } = true;
    public bool IsLootComparatorTrackingActive { get; set; } = true;

    [JsonPropertyName("ItemWindowMainTabLocationFilters")]
    public List<CurrentMainTabLocationFilterSettingsObject> ItemDetailsLocationFilters { get; set; } = [];

    public double GatheringGridSplitterPosition { get; set; } = 125;
    public bool IsGatheringActive { get; set; }
    public bool IsDashboardNaviTabActive { get; set; } = true;
    public bool IsItemSearchNaviTabActive { get; set; } = true;
    public double ItemSearchIconColumnWidth { get; set; } = 75;
    public double ItemSearchNameColumnWidth { get; set; } = 215;
    public double ItemSearchFavoriteColumnWidth { get; set; } = 55;
    public bool IsLoggingNaviTabActive { get; set; } = true;
    public bool IsDungeonsNaviTabActive { get; set; } = true;
    public bool IsDamageMeterNaviTabActive { get; set; } = true;
    public bool IsTradeMonitoringNaviTabActive { get; set; } = true;
    public bool IsGatheringNaviTabActive { get; set; } = true;
    public bool IsCraftingNaviTabActive { get; set; } = true;
    public bool IsPartyNaviTabActive { get; set; } = true;
    public bool IsStorageHistoryNaviTabActive { get; set; } = true;
    public bool IsMapHistoryNaviTabActive { get; set; } = true;
    public bool IsPlayerInformationNaviTabActive { get; set; } = true;
    public bool IsGuildTabActive { get; set; } = true;
    public bool IsNotificationFilterTradeActive { get; set; }
    public bool IsNotificationTrackingStatusActive { get; set; }
    public CurrentAutoDeleteGatheringStats AutoDeleteGatheringStats { get; set; } = CurrentAutoDeleteGatheringStats.NeverDelete;
    public short ExactMatchPlayerNamesLineNumber { get; set; }
    public DateTime TradeMonitoringDatePickerTradeFrom { get; set; } = new(2017, 1, 1);
    public DateTime TradeMonitoringDatePickerTradeTo { get; set; } = DateTime.UtcNow.AddDays(1);
    public double PartyBuilderMinimalItemPower { get; set; } = 600;
    public double PartyBuilderMaximumItemPower { get; set; } = 900;
    public double PartyBuilderMinimalBasicItemPower { get; set; } = 600;
    public double PartyBuilderMaximumBasicItemPower { get; set; } = 900;
    public string? AnotherAppToStartPath { get; set; }
    public string MainGameFolderPath { get; set; } = string.Empty;
    public bool IsKillDeathStatsVisible { get; set; } = true;
    public bool IsTopKillLocationsVisible { get; set; } = true;
    public bool IsTopDeathLocationsVisible { get; set; } = true;
    public bool IsRecentKillsDeathsVisible { get; set; } = true;
    public bool IsFactionSummaryVisible { get; set; } = true;
    public bool IsFameContentRankingVisible { get; set; } = true;
    public bool IsSilverContentRankingVisible { get; set; } = true;
    public bool IsLootedChestsStatsVisible { get; set; } = true;
    public bool IsLootStatsVisible { get; set; } = true;
    public bool IsReSpecStatsVisible { get; set; } = true;
    public bool IsRepairCostsStatsVisible { get; set; } = true;
    public bool IsActivityChartVisible { get; set; } = true;
    public int SelectedDashboardChartRangeBucketCount { get; set; } = 10;
    public int SelectedDashboardChartRangeUnit { get; set; } = 1; // Minute
    public DashboardContentType? SelectedDashboardContentType { get; set; }
    public Guid? SelectedDashboardSessionId { get; set; }
    public int SelectedDashboardFaction { get; set; } = 6; // CityFaction.Caerleon
    public int SelectedDungeonChartRangeBucketCount { get; set; } = 30;
    public int SelectedDungeonChartRangeUnit { get; set; } = 1; // Minute
    public CurrentDungeonMode SelectedDungeonMode { get; set; } = CurrentDungeonMode.Unknown;
    public string? ProxyUrlWithPort { get; set; }
    public string? DebugConsoleFilter { get; set; }
    public bool IsOpenDebugConsoleWhenStartingTheToolChecked { get; set; }
    public int NetworkDevice { get; set; } = -1;
    public List<CurrentNetworkDeviceSettingsObject> NetworkDevices { get; set; } = [];
    public bool IsNpcapInfoDialogShownOnStart { get; set; } = true;
    public bool LossExplorer { get; set; }
    public bool Bm { get; set; }
}

public static class CurrentSettingsRules
{
    public static bool ValidateSettings(CurrentSettingsObject? settings)
    {
        if (settings is null)
        {
            return false;
        }

        if (IsInvalidNumber(settings.MainWindowHeight)
            || IsInvalidNumber(settings.MainWindowWidth)
            || IsInvalidNumber(settings.MainWindowLeftPosition)
            || IsInvalidNumber(settings.MainWindowTopPosition))
        {
            return false;
        }

        if (IsInvalidColumnWidth(settings.ItemSearchIconColumnWidth)
            || IsInvalidColumnWidth(settings.ItemSearchNameColumnWidth)
            || IsInvalidColumnWidth(settings.ItemSearchFavoriteColumnWidth))
        {
            return false;
        }

        return true;
    }

    public static void SetWindowSettings(
        CurrentSettingsObject settings,
        bool isMaximized,
        double height,
        double width,
        double left,
        double top)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!isMaximized)
        {
            settings.MainWindowHeight = double.IsInfinity(height) ? 0 : height;
            settings.MainWindowWidth = double.IsInfinity(width) ? 0 : width;
            settings.MainWindowLeftPosition = left;
            settings.MainWindowTopPosition = top;
        }

        settings.MainWindowMaximized = isMaximized;
    }

    public static void NormalizeRuntimePaths(
        CurrentSettingsObject settings,
        string backupsDirectoryPath)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.BackupStorageDirectoryPath = backupsDirectoryPath;

        if (settings.StartupUserDataServerLocation is not (AlbionServerLocation.America
            or AlbionServerLocation.Asia
            or AlbionServerLocation.Europe))
        {
            settings.StartupUserDataServerLocation = AlbionServerLocation.Europe;
        }
    }

    public static bool TryReadLegacyServerLocation(
        string json,
        out AlbionServerLocation serverLocation)
    {
        serverLocation = AlbionServerLocation.Unknown;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ServerLocation", out var element))
            {
                return false;
            }

            serverLocation = element.ValueKind switch
            {
                JsonValueKind.Number when element.TryGetInt32(out var value) => ToServerLocation(value),
                JsonValueKind.String => ToServerLocation(element.GetString()),
                _ => AlbionServerLocation.Unknown
            };

            return serverLocation is AlbionServerLocation.America
                or AlbionServerLocation.Asia
                or AlbionServerLocation.Europe;
        }
        catch
        {
            return false;
        }
    }

    public static AlbionServerLocation ToServerLocation(int value) =>
        Enum.IsDefined(typeof(AlbionServerLocation), value)
            ? (AlbionServerLocation)value
            : AlbionServerLocation.Unknown;

    public static AlbionServerLocation ToServerLocation(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return AlbionServerLocation.Unknown;
        }

        if (Enum.TryParse<AlbionServerLocation>(value, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "AMERICA" or "AMERICAS" or "US" or "WEST" => AlbionServerLocation.America,
            "ASIA" or "EAST" => AlbionServerLocation.Asia,
            "EUROPE" or "EU" => AlbionServerLocation.Europe,
            _ => AlbionServerLocation.Unknown
        };
    }

    private static bool IsInvalidNumber(double value) =>
        double.IsNaN(value) || double.IsInfinity(value);

    private static bool IsInvalidColumnWidth(double value) =>
        IsInvalidNumber(value) || value < 0;
}

public sealed record CurrentSettingsLoadResult(
    CurrentSettingsObject Settings,
    bool RecoveredFromInvalidFile,
    AlbionServerLocation? LegacyServerLocation);

public sealed class CurrentSettingsStore
{
    public const string DefaultFileName = "Settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly string _backupsDirectoryPath;

    public CurrentSettingsStore(string filePath, string backupsDirectoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        _backupsDirectoryPath = backupsDirectoryPath ?? string.Empty;
    }

    public string FilePath => _filePath;

    public async Task<CurrentSettingsLoadResult> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
        {
            var defaults = new CurrentSettingsObject();
            CurrentSettingsRules.NormalizeRuntimePaths(defaults, _backupsDirectoryPath);
            await SaveAsync(defaults, cancellationToken).ConfigureAwait(false);
            return new CurrentSettingsLoadResult(defaults, RecoveredFromInvalidFile: false, LegacyServerLocation: null);
        }

        try
        {
            var json = await File.ReadAllTextAsync(_filePath, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return await RecoverDefaultsAsync(cancellationToken).ConfigureAwait(false);
            }

            AlbionServerLocation? legacyServer = CurrentSettingsRules.TryReadLegacyServerLocation(json, out var parsedLegacy)
                ? parsedLegacy
                : null;

            var loaded = JsonSerializer.Deserialize<CurrentSettingsObject>(json, JsonOptions);
            if (!CurrentSettingsRules.ValidateSettings(loaded))
            {
                return await RecoverDefaultsAsync(cancellationToken).ConfigureAwait(false);
            }

            CurrentSettingsRules.NormalizeRuntimePaths(loaded!, _backupsDirectoryPath);
            if (legacyServer.HasValue)
            {
                loaded!.StartupUserDataServerLocation = legacyServer.Value;
            }

            return new CurrentSettingsLoadResult(loaded!, RecoveredFromInvalidFile: false, legacyServer);
        }
        catch (JsonException)
        {
            return await RecoverDefaultsAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<bool> SaveAsync(
        CurrentSettingsObject settings,
        CancellationToken cancellationToken = default)
    {
        if (!CurrentSettingsRules.ValidateSettings(settings))
        {
            return false;
        }

        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                16_384,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        tempPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                await JsonSerializer.SerializeAsync(
                        stream,
                        settings,
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    _filePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return true;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
        }
    }

    private async Task<CurrentSettingsLoadResult> RecoverDefaultsAsync(CancellationToken cancellationToken)
    {
        var defaults = new CurrentSettingsObject();
        CurrentSettingsRules.NormalizeRuntimePaths(defaults, _backupsDirectoryPath);
        await SaveAsync(defaults, cancellationToken).ConfigureAwait(false);
        return new CurrentSettingsLoadResult(defaults, RecoveredFromInvalidFile: true, LegacyServerLocation: null);
    }
}
