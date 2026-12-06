using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum LinuxCaptureSetupMode
{
    ManagedService,
    ManualHelper
}

public sealed record DashboardSettings
{
    public string CurrentCultureIetfLanguageTag { get; init; } = "en-US";
    public bool HasCompletedFirstStartGuide { get; init; }
    public string MainGameFolderPath { get; init; } = string.Empty;
    public AlbionServerLocation StartupUserDataServerLocation { get; init; } =
        AlbionServerLocation.Europe;
    public bool HasSelectedStartupUserDataServer { get; init; }
    public LinuxCaptureSetupMode LinuxCaptureSetupMode { get; init; } =
        LinuxCaptureSetupMode.ManagedService;
    public bool IsNavigationMenuOpen { get; init; } = true;
    public bool IsDashboardNaviTabActive { get; init; } = true;
    public bool IsItemSearchNaviTabActive { get; init; } = true;
    public bool IsLoggingNaviTabActive { get; init; } = true;
    public bool IsGuildTabActive { get; init; } = true;
    public bool IsDungeonsNaviTabActive { get; init; } = true;
    public bool IsDamageMeterNaviTabActive { get; init; } = true;
    public bool IsTradeMonitoringNaviTabActive { get; init; } = true;
    public bool IsTradeMonitoringActive { get; init; } = true;
    public bool IsPlayerTradeMonitoringActive { get; init; } = true;
    public bool IgnoreMailsWithZeroValues { get; init; }
    public int DeleteTradesOlderThanSpecifiedDays { get; init; }
    public double TradeMonitoringMarketTaxRate { get; init; } = 4;
    public double TradeMonitoringMarketTaxSetupRate { get; init; } = 2.5;
    public double TradeMonitoringGridSplitterPosition { get; init; } = 125;
    public bool IsGatheringNaviTabActive { get; init; } = true;
    public bool IsCraftingNaviTabActive { get; init; } = true;
    public bool IsPartyNaviTabActive { get; init; } = true;
    public bool IsStorageHistoryNaviTabActive { get; init; } = true;
    public bool IsMapHistoryNaviTabActive { get; init; } = true;
    public bool IsPlayerInformationNaviTabActive { get; init; } = true;
    public bool IsDamageMeterTrackingActive { get; init; } = true;
    public bool OnlyDamageToPlayersCounts { get; init; }
    public bool IsDamageMeterResetByMapChangeActive { get; init; }
    public bool IsDamageMeterResetBeforeCombatActive { get; init; }
    public bool IsSnapshotAfterMapChangeActive { get; init; }
    public bool ShortDamageMeterToClipboard { get; init; }
    public double DamageMeterGridSplitterPosition { get; init; } = 125;
    public bool IsDungeonTrackingActive { get; init; } = true;
    public bool IsDungeonClosedSoundActive { get; init; }
    public double DungeonsGridSplitterPosition { get; init; } = 125;
    public bool IsGatheringActive { get; init; } = true;
    public GatheringAutoDelete AutoDeleteGatheringStats { get; init; } =
        GatheringAutoDelete.NeverDelete;
    public bool IsTrackingResetByMapChangeActive { get; init; }
    public bool IsKillDeathStatsVisible { get; init; } = true;
    public bool IsLootedChestsStatsVisible { get; init; } = true;
    public bool IsReSpecStatsVisible { get; init; } = true;
    public bool IsRepairCostsStatsVisible { get; init; } = true;
    public bool IsActivityChartVisible { get; init; } = true;
    public bool IsTrackingPartyLootOnly { get; init; }
    public bool IsTrackingSilver { get; init; }
    public bool IsTrackingFame { get; init; }
    public bool IsTrackingMobLoot { get; init; }
    public bool IsTrackingKill { get; init; }
    public string MainTrackingCharacterName { get; init; } = string.Empty;
    public bool IsMainTrackerFilterFame { get; init; }
    public bool IsMainTrackerFilterSilver { get; init; }
    public bool IsMainTrackerFilterFaction { get; init; }
    public bool IsMainTrackerFilterEquipmentLoot { get; init; } = true;
    public bool IsMainTrackerFilterConsumableLoot { get; init; } = true;
    public bool IsMainTrackerFilterSimpleLoot { get; init; } = true;
    public bool IsMainTrackerFilterUnknownLoot { get; init; } = true;
    public bool IsLootFromMobShown { get; init; }
    public bool IsMainTrackerFilterKill { get; init; }
    public List<ItemWindowLocationFilterState> ItemWindowLocationFilters
    {
        get;
        init;
    } = [];
    public int ItemWindowMainQualitySelection { get; init; }
    public int ItemWindowHistoryQualitySelection { get; init; }
    public int ItemWindowRefreshRateMilliseconds { get; init; } = 10_000;
    public bool IsOpenItemWindowInNewWindowChecked { get; init; } = true;
    public string AlbionDataProjectBaseUrlWest { get; init; } =
        "https://west.albion-online-data.com/api/v2/";
    public string AlbionDataProjectBaseUrlEast { get; init; } =
        "https://east.albion-online-data.com/api/v2/";
    public string AlbionDataProjectBaseUrlEurope { get; init; } =
        "https://europe.albion-online-data.com/api/v2/";
    public string PacketFilter { get; init; } =
        "udp and (port 5055 or port 5056 or port 5058)";
    public Settings.CurrentServerType ServerType { get; init; } =
        Settings.CurrentServerType.Live;
    public bool IsSuggestPreReleaseUpdatesActive { get; init; }
    public string ProxyUrlWithPort { get; init; } = string.Empty;
    public string AnotherAppToStartPath { get; init; } = string.Empty;
    public bool IsNotificationFilterTradeActive { get; init; }
    public bool IsNotificationTrackingStatusActive { get; init; }
    public bool IsStartWithWindowsActive { get; init; }
    public bool IsStartInSystemTrayActive { get; init; }
    public bool IsMinimizeToSystemTrayActive { get; init; }
    public bool IsOpenWithGameActive { get; init; }
    public bool IsHideWithGameActive { get; init; }
    public bool IsStartTrackingWithGameActive { get; init; }
    public bool IsStopTrackingWithGameActive { get; init; }
    public short ExactMatchPlayerNamesLineNumber { get; init; }
    public string SelectedAlertSound { get; init; } = string.Empty;
    public double AlertSoundVolumePercentage { get; init; } = 100;
    public string SelectedDeathAlertSound { get; init; } = string.Empty;
    public double DeathAlertSoundVolumePercentage { get; init; } = 100;
    public string DebugConsoleFilter { get; init; } = string.Empty;
    public bool IsOpenDebugConsoleWhenStartingTheToolChecked { get; init; }
    public int BackupIntervalByDays { get; init; } = 1;
    public int MaximumNumberOfBackups { get; init; } = 10;
    public string BackupStorageDirectoryPath { get; init; } = string.Empty;
}

public sealed class DashboardSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public DashboardSettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public DashboardSettings Load()
    {
        if (!File.Exists(Path))
        {
            return new DashboardSettings();
        }

        try
        {
            using var stream = File.OpenRead(Path);
            return JsonSerializer.Deserialize<DashboardSettings>(stream, JsonOptions)
                   ?? new DashboardSettings();
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or JsonException)
        {
            return new DashboardSettings();
        }
    }

    public bool Save(DashboardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var tempPath = $"{Path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        tempPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                JsonSerializer.Serialize(stream, settings, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
