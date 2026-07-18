// Frozen complete v10.0.3 tracking load body; only instance-owned controller/settings hosts are neutral.
using StatisticsAnalysisTool.ApplicationCore.Tracking;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class TrackingLoadReference
{
    private readonly LoadSettingsHost Settings = new();
    private readonly LoadHost EstimatedMarketValueController;
    private readonly LoadHost StatisticController;
    private readonly LoadHost TradeController;
    private readonly LoadHost TreasureController;
    private readonly LoadHost DungeonController;
    private readonly LoadHost GatheringController;
    private readonly LoadHost VaultController;
    private readonly LoadHost GuildController;
    private readonly LoadHost CombatController;
    private readonly LoadHost MarketController;
    private readonly LoadHost ClusterController;
    private readonly LoadHost CraftingController;
    public TrackingLoadReference(IReadOnlyDictionary<TrackingLoadFeature, TrackingLoadTask> loads)
    {
        EstimatedMarketValueController = new(loads[TrackingLoadFeature.EstimatedMarketValue].Load);
        Settings.EstimatedMarketValueFileName = loads[TrackingLoadFeature.EstimatedMarketValue].Name;
        StatisticController = new(loads[TrackingLoadFeature.Dashboard].Load);
        TradeController = new(loads[TrackingLoadFeature.Trade].Load);
        Settings.TradesFileName = loads[TrackingLoadFeature.Trade].Name;
        TreasureController = new(loads[TrackingLoadFeature.Treasure].Load);
        Settings.TreasureStatsFileName = loads[TrackingLoadFeature.Treasure].Name;
        DungeonController = new(loads[TrackingLoadFeature.Dungeons].Load);
        Settings.DungeonRunsFileName = loads[TrackingLoadFeature.Dungeons].Name;
        GatheringController = new(loads[TrackingLoadFeature.Gathering].Load);
        Settings.GatheringFileName = loads[TrackingLoadFeature.Gathering].Name;
        VaultController = new(loads[TrackingLoadFeature.Vault].Load);
        Settings.VaultsFileName = loads[TrackingLoadFeature.Vault].Name;
        GuildController = new(loads[TrackingLoadFeature.Guild].Load);
        Settings.GuildFileName = loads[TrackingLoadFeature.Guild].Name;
        CombatController = new(loads[TrackingLoadFeature.Combat].Load);
        Settings.DamageMeterSnapshotsFileName = loads[TrackingLoadFeature.Combat].Name;
        MarketController = new(loads[TrackingLoadFeature.Market].Load);
        Settings.MarketFileName = loads[TrackingLoadFeature.Market].Name;
        ClusterController = new(loads[TrackingLoadFeature.Cluster].Load);
        Settings.MapHistoryFileName = loads[TrackingLoadFeature.Cluster].Name;
        CraftingController = new(loads[TrackingLoadFeature.Crafting].Load);
    }
    public async Task LoadDataAsync(
        Action<double, string> reportProgress = null,
        double progressStart = 0,
        double progressEnd = 100)
    {
        List<(string Name, Func<Task> TaskFactory)> loadTaskFactories =
        [
            (Settings.Default.EstimatedMarketValueFileName, EstimatedMarketValueController.LoadFromFileAsync),
            ("statistics-*.json", StatisticController.LoadFromFileAsync),
            (Settings.Default.TradesFileName, TradeController.LoadFromFileAsync),
            (Settings.Default.TreasureStatsFileName, TreasureController.LoadFromFileAsync),
            (Settings.Default.DungeonRunsFileName, DungeonController.LoadDungeonFromFileAsync),
            (Settings.Default.GatheringFileName, GatheringController.LoadFromFileAsync),
            (Settings.Default.VaultsFileName, VaultController.LoadFromFileAsync),
            (Settings.Default.GuildFileName, GuildController.LoadFromFileAsync),
            (Settings.Default.DamageMeterSnapshotsFileName, CombatController.LoadFromFileAsync),
            (Settings.Default.MarketFileName, MarketController.LoadFromFileAsync),
            (Settings.Default.MapHistoryFileName, ClusterController.LoadMapHistoryFromFileAsync),
            ("Craftings.json", CraftingController.LoadFromFileAsync)
        ];

        var activeTaskNames = loadTaskFactories.Select(x => x.Name).ToList();
        var completedTaskCount = 0;
        var syncRoot = new object();

        reportProgress?.Invoke(progressStart, activeTaskNames[0]);

        async Task LoadAndReportAsync(string taskName, Func<Task> taskFactory)
        {
            try
            {
                await taskFactory();
            }
            finally
            {
                string currentTaskName;
                double progress;

                lock (syncRoot)
                {
                    activeTaskNames.Remove(taskName);
                    completedTaskCount++;
                    currentTaskName = activeTaskNames.FirstOrDefault() ?? taskName;
                    progress = progressStart + completedTaskCount / (double) loadTaskFactories.Count * (progressEnd - progressStart);
                }

                reportProgress?.Invoke(progress, currentTaskName);
            }
        }

        await Task.WhenAll(loadTaskFactories.Select(x => LoadAndReportAsync(x.Name, x.TaskFactory)));
    }
    private sealed class LoadHost(Func<Task> load)
    {
        public Task LoadFromFileAsync() => load();
        public Task LoadDungeonFromFileAsync() => load();
        public Task LoadMapHistoryFromFileAsync() => load();
    }
    private sealed class LoadSettingsHost
    {
        public LoadSettingsHost Default => this;
        public string EstimatedMarketValueFileName;
        public string TradesFileName;
        public string TreasureStatsFileName;
        public string DungeonRunsFileName;
        public string GatheringFileName;
        public string VaultsFileName;
        public string GuildFileName;
        public string DamageMeterSnapshotsFileName;
        public string MarketFileName;
        public string MapHistoryFileName;
    }
}
