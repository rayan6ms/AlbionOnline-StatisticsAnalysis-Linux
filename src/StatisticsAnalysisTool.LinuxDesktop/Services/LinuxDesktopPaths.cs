using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class LinuxDesktopPaths
{
    private const string ApplicationDirectoryName = "albion-statistics-analysis";
    private const string ChestHistoryFileName = "treasure-stats.json";
    private const string PlayerKillDeathFileName = "player-kills-deaths.json";
    private const string DashboardStatisticsFileName = "dashboard-statistics.json";
    private const string GatheringHistoryFileName = "gathering.json";
    private const string EstimatedMarketValuesFileName =
        "EstimatedMarketValues.json";
    private const string FavoriteItemsFileName = "FavoriteItems.json";
    private const string ActiveAlertsFileName = "ActiveAlerts.json";
    private const string LocalMarketPricesFileName = "Market.json";
    private const string DamageMeterSnapshotsFileName =
        "DamageMeterSnapshots.json";
    private const string DamageMeterSnapshotsDirectoryName =
        "DamageMeterSnapshots";
    private const string TradeRecordsFileName = "Trades.json";
    private const string DungeonHistoryFileName = "DungeonRuns.json";
    private const string CurrentDungeonRunsFileName = "Dungeons-v10.json";
    private const string LootComparatorDirectoryName = "LootComparator";
    private const string IndexedItemsFileName = "indexedItems.json";
    private const string WorldCatalogFileName = "world-modified.json";
    private const string MobCatalogFileName = "mobs-modified.json";
    private const string DashboardMobCatalogFileName = "dashboard-mobs.json";
    private const string SpellCatalogFileName = "spells.xml";
    private const string MistsCatalogFileName = "mists-modified.json";
    private const string CraftingModifiersCatalogFileName =
        "craftingmodifiers-modified.json";
    private const string HideoutPowerLevelsCatalogFileName =
        "hideouts-modified.json";
    private const string ItemsMetadataCatalogFileName =
        "items-metadata.json";
    private const string SettingsFileName = "settings.json";
    private const string AutostartDesktopFileName = "albion-statistics-analysis.desktop";

    public static string GetSettingsPath()
    {
        return Path.GetFullPath(
            Path.Combine(GetConfigHome(), ApplicationDirectoryName, SettingsFileName));
    }

    public static string GetAutostartDesktopEntryPath()
    {
        return Path.GetFullPath(
            Path.Combine(GetConfigHome(), "autostart", AutostartDesktopFileName));
    }

    private static string GetConfigHome()
    {
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(configHome) || !Path.IsPathRooted(configHome))
        {
            configHome = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData);
        }

        if (string.IsNullOrWhiteSpace(configHome))
        {
            var userProfile = Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile);
            configHome = Path.Combine(userProfile, ".config");
        }

        return configHome;
    }

    public static string GetPlayerKillDeathPath()
    {
        return GetDataPath(PlayerKillDeathFileName);
    }

    public static string GetChestHistoryPath()
    {
        return GetDataPath(ChestHistoryFileName);
    }

    public static string GetDashboardStatisticsPath()
    {
        return GetDataPath(DashboardStatisticsFileName);
    }

    // Dormant v10 storage boundary; never migrate the legacy aggregate file.
    public static string GetDashboardSessionDirectory(AlbionServerLocation server)
        => GetDashboardSessionDirectory(GetDataDirectory(), server);

    internal static string GetDashboardSessionDirectory(string dataDirectory, AlbionServerLocation server)
        => Path.Combine(GetServerDataDirectory(dataDirectory, server), "Data");

    public static string GetGatheringSessionDirectory(AlbionServerLocation server)
        => GetGatheringSessionDirectory(GetDataDirectory(), server);

    internal static string GetGatheringSessionDirectory(string dataDirectory, AlbionServerLocation server)
        => Path.Combine(GetServerDataDirectory(dataDirectory, server), "Gathering");

    public static string GetIsolatedServerUserDataRoot()
        => GetIsolatedServerUserDataRoot(GetDataDirectory());

    internal static string GetIsolatedServerUserDataRoot(string dataDirectory)
        => Path.Combine(dataDirectory, "UserData-v10");

    public static string GetGatheringHistoryPath()
    {
        return GetDataPath(GatheringHistoryFileName);
    }

    public static string GetEstimatedMarketValuesPath()
    {
        return GetDataPath(EstimatedMarketValuesFileName);
    }

    public static string GetEstimatedMarketValuesPath(
        AlbionServerLocation server)
    {
        return GetEstimatedMarketValuesPath(GetDataDirectory(), server);
    }

    public static string GetFavoriteItemsPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, FavoriteItemsFileName);
    }

    public static string GetActiveAlertsPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, ActiveAlertsFileName);
    }

    public static string GetDamageMeterSnapshotsPath(
        AlbionServerLocation server)
    {
        return GetDamageMeterSnapshotsPath(GetDataDirectory(), server);
    }

    public static string GetDamageMeterSnapshotsDirectory(
        AlbionServerLocation server)
    {
        return GetDamageMeterSnapshotsDirectory(GetDataDirectory(), server);
    }

    public static string GetLocalMarketPricesPath(
        AlbionServerLocation server)
    {
        return GetLocalMarketPricesPath(GetDataDirectory(), server);
    }

    public static string GetDungeonHistoryPath(
        AlbionServerLocation server)
    {
        return GetDungeonHistoryPath(GetDataDirectory(), server);
    }

    public static string GetCurrentDungeonRunsPath(
        AlbionServerLocation server)
    {
        return GetCurrentDungeonRunsPath(GetDataDirectory(), server);
    }

    public static string GetTradeRecordsPath(
        AlbionServerLocation server)
    {
        return GetTradeRecordsPath(GetDataDirectory(), server);
    }

    public static string GetLootComparatorStatesPath(
        AlbionServerLocation server)
    {
        return GetLootComparatorStatesPath(GetDataDirectory(), server);
    }

    internal static string GetLootComparatorStatesPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            LootComparatorDirectoryName);
    }

    internal static string GetDungeonHistoryPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            DungeonHistoryFileName);
    }

    internal static string GetCurrentDungeonRunsPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            CurrentDungeonRunsFileName);
    }

    internal static string GetDamageMeterSnapshotsPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            DamageMeterSnapshotsFileName);
    }

    internal static string GetDamageMeterSnapshotsDirectory(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            DamageMeterSnapshotsDirectoryName);
    }

    internal static string GetLocalMarketPricesPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            LocalMarketPricesFileName);
    }

    internal static string GetTradeRecordsPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            TradeRecordsFileName);
    }

    internal static string GetEstimatedMarketValuesPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            EstimatedMarketValuesFileName);
    }

    internal static string GetFavoriteItemsPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            FavoriteItemsFileName);
    }

    internal static string GetActiveAlertsPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            ActiveAlertsFileName);
    }

    public static string GetGuildPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, "Guild.json");
    }

    internal static string GetGuildPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            "Guild.json");
    }

    public static string GetMapHistoryPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, "Maphistory.json");
    }

    internal static string GetMapHistoryPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            "Maphistory.json");
    }

    public static string GetStorageHistoryPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, "Vaults.json");
    }

    internal static string GetStorageHistoryPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            "Vaults.json");
    }

    public static string GetCraftingsPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, "Craftings.json");
    }

    internal static string GetCraftingsPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            "Craftings.json");
    }

    public static string GetBlackMarketHistoryPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, "BlackMarketHistory.json");
    }

    internal static string GetBlackMarketHistoryPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            "BlackMarketHistory.json");
    }

    public static string GetLossExplorerPath(AlbionServerLocation server)
    {
        return GetServerFilePath(server, "LossExplorer.json");
    }

    internal static string GetLossExplorerPath(
        string dataDirectory,
        AlbionServerLocation server)
    {
        return GetServerFilePath(
            dataDirectory,
            server,
            "LossExplorer.json");
    }

    public static string GetBackupsDirectory()
    {
        return Path.Combine(GetDataDirectory(), "backups");
    }

    private static string GetServerFilePath(
        AlbionServerLocation server,
        string fileName)
    {
        return GetServerFilePath(GetDataDirectory(), server, fileName);
    }

    private static string GetServerFilePath(
        string dataDirectory,
        AlbionServerLocation server,
        string fileName)
    {
        return Path.Combine(
            GetServerDataDirectory(dataDirectory, server),
            fileName);
    }

    private static string GetServerDataDirectory(
        string dataDirectory,
        AlbionServerLocation server)
    {
        var serverDirectory = server switch
        {
            AlbionServerLocation.America => "america",
            AlbionServerLocation.Asia => "asia",
            AlbionServerLocation.Europe => "europe",
            _ => throw new ArgumentOutOfRangeException(nameof(server))
        };
        return Path.Combine(
            dataDirectory,
            "server-data",
            serverDirectory);
    }

    public static void TryMigrateEstimatedMarketValues(
        AlbionServerLocation startupServer)
    {
        TryMigrateEstimatedMarketValues(
            GetDataDirectory(),
            startupServer);
    }

    internal static void TryMigrateEstimatedMarketValues(
        string dataDirectory,
        AlbionServerLocation startupServer)
    {
        var source = Path.Combine(
            dataDirectory,
            EstimatedMarketValuesFileName);
        var destination = GetEstimatedMarketValuesPath(
            dataDirectory,
            startupServer);
        var marker = Path.Combine(
            dataDirectory,
            "EstimatedMarketValues.server-migration-v1");
        if (!File.Exists(source) || File.Exists(marker))
        {
            return;
        }

        try
        {
            if (!File.Exists(destination))
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(destination)!);
                File.Copy(source, destination);
            }

            using var markerStream = new FileStream(
                marker,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    destination,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
                File.SetUnixFileMode(
                    marker,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            using var writer = new StreamWriter(markerStream);
            writer.Write(startupServer.ToString());
            writer.Flush();
            markerStream.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
        }
    }

    public static string GetIndexedItemsPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            IndexedItemsFileName);
    }

    public static string GetWorldCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            WorldCatalogFileName);
    }

    public static string GetMobCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            MobCatalogFileName);
    }

    public static string GetDashboardMobCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            DashboardMobCatalogFileName);
    }

    public static string GetSpellCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            SpellCatalogFileName);
    }

    public static string GetMistsCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            MistsCatalogFileName);
    }

    public static string GetCraftingModifiersCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            CraftingModifiersCatalogFileName);
    }

    public static string GetHideoutPowerLevelsCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            HideoutPowerLevelsCatalogFileName);
    }

    public static string GetItemsMetadataCatalogPath()
    {
        return Path.Combine(
            GetDataDirectory(),
            "game-data",
            ItemsMetadataCatalogFileName);
    }

    public static string GetItemImagesDirectory()
    {
        return Path.Combine(GetDataDirectory(), "item-images");
    }

    private static string GetDataPath(string fileName)
    {
        return Path.Combine(GetDataDirectory(), fileName);
    }

    private static string GetDataDirectory()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(dataHome) || !Path.IsPathRooted(dataHome))
        {
            dataHome = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData);
        }

        if (string.IsNullOrWhiteSpace(dataHome))
        {
            var userProfile = Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile);
            dataHome = Path.Combine(userProfile, ".local", "share");
        }

        return Path.GetFullPath(
            Path.Combine(dataHome, ApplicationDirectoryName));
    }
}
