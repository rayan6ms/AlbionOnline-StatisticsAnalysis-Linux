// Frozen complete v10.0.3 SaveDataAsync body; only controller hosts are replaced.
using StatisticsAnalysisTool.ApplicationCore.Tracking;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class TrackingSaveReference
{
    private readonly SaveHost VaultController;
    private readonly SaveHost TradeController;
    private readonly SaveHost TreasureController;
    private readonly SaveHost StatisticController;
    private readonly SaveHost DungeonController;
    private readonly SaveHost GatheringController;
    private readonly SaveHost GuildController;
    private readonly SaveHost CombatController;
    private readonly SaveHost MarketController;
    private readonly SaveHost CraftingController;
    private readonly SaveHost ClusterController;
    private readonly SaveHost EstimatedMarketValueController;
    public TrackingSaveReference(IReadOnlyDictionary<TrackingSaveFeature, Func<Task>> saves)
    {
        VaultController = new(saves[TrackingSaveFeature.Vault]);
        TradeController = new(saves[TrackingSaveFeature.Trade]);
        TreasureController = new(saves[TrackingSaveFeature.Treasure]);
        StatisticController = new(saves[TrackingSaveFeature.Dashboard]);
        DungeonController = new(saves[TrackingSaveFeature.Dungeons]);
        GatheringController = new(saves[TrackingSaveFeature.Gathering]);
        GuildController = new(saves[TrackingSaveFeature.Guild]);
        CombatController = new(saves[TrackingSaveFeature.Combat]);
        MarketController = new(saves[TrackingSaveFeature.Market]);
        CraftingController = new(saves[TrackingSaveFeature.Crafting]);
        ClusterController = new(saves[TrackingSaveFeature.Cluster]);
        EstimatedMarketValueController = new(saves[TrackingSaveFeature.EstimatedMarketValue]);
    }
    public async Task SaveDataAsync()
    {
        await Task.WhenAll(
            VaultController.SaveInFileAsync(),
            TradeController.SaveInFileAsync(),
            TreasureController.SaveInFileAsync(),
            StatisticController.SaveInFileAsync(),
            DungeonController.SaveInFileAsync(),
            GatheringController.SaveInFileAsync(),
            GuildController.SaveInFileAsync(),
            CombatController.SaveInFileAsync(),
            MarketController.SaveInFileAsync(),
            CraftingController.SaveInFileAsync(),
            ClusterController.SaveInFileAsync(),
            EstimatedMarketValueController.SaveInFileAsync()
        );
    }
    private sealed class SaveHost(Func<Task> save)
    { public Task SaveInFileAsync() => save(); }
}
