// Complete handler and Vault bodies frozen from upstream e7fb96ed; callbacks instrument native host phases.
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Events;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class CurrentPriceHandlerReference
{
    public readonly List<string> Trace = new();
    public readonly Tracker trackingController;
    private Tracker _trackingController => trackingController;
    private readonly Price EstimatedMarketValueController;
    private readonly Services ServiceLocator = new();
    public Action<int, long, ItemQuality> Add { get; set; } = (_, _, _) => { };
    public CurrentPriceHandlerReference() { trackingController = new(this); EstimatedMarketValueController = new(this); }
    public sealed class Tracker
    {
        private readonly CurrentPriceHandlerReference _owner;
        public Func<bool> Policy { get; set; } = () => true;
        public Vault VaultController { get; }
        public Entities EntityController { get; }
        public Later LootController { get; }
        public Later DungeonController { get; }
        public Later GatheringController { get; }
        internal Tracker(CurrentPriceHandlerReference owner)
        { _owner = owner; VaultController = new(owner); EntityController = new(owner); LootController = new(owner, "loot"); DungeonController = new(owner, "dungeon"); GatheringController = new(owner, "gathering"); }
        public bool IsTrackingAllowedByMainCharacter() { _owner.Trace.Add("policy"); return Policy(); }
        public void TrackEquipmentItem(DiscoveredItem item) => _owner.Trace.Add("track-equipment");
    }
    public sealed class Vault(CurrentPriceHandlerReference owner)
    {
        public List<DiscoveredItem> Items => _discoveredItems;
        private readonly List<DiscoveredItem> _discoveredItems = new();
        public Action Before { get; set; } = () => { };
        public void AddDiscoveredItem(DiscoveredItem item) { owner.Trace.Add("vault"); Before(); AddBody(item); }
        private void AddBody(DiscoveredItem item)
{
        if (_discoveredItems.Exists(x => x.ObjectId == item.ObjectId))
        {
            return;
        }

        _discoveredItems.Add(item);
    }
    }
    public sealed class Entities(CurrentPriceHandlerReference owner)
    {
        public Action Before { get; set; } = () => { };
        public void AddEquipmentItem(EquipmentItemInternal item) { owner.Trace.Add("equipment"); Before(); }
    }
    public sealed class EquipmentItemInternal { public int ItemIndex { get; set; } public Dictionary<int,int> SpellDictionary { get; set; } }
    public sealed class Later(CurrentPriceHandlerReference owner, string phase)
    {
        public Action Before { get; set; } = () => { };
        public void AddDiscoveredItem(DiscoveredItem item) { owner.Trace.Add(phase); Before(); }
        public void AddFishedItem(DiscoveredItem item) { owner.Trace.Add(phase); Before(); }
    }
    private sealed class Price(CurrentPriceHandlerReference owner)
    { public void Add(int index, long value, ItemQuality quality) { owner.Trace.Add("price"); owner.Add(index, value, quality); } }
    private sealed class Services { public T Resolve<T>() where T : new() => new(); }
    private sealed class MainWindowViewModel { public Crafting CraftingBindings { get; } = new(); }
    private sealed class Crafting { public BlackMarket BlackMarket { get; } = new(); }
    private sealed class BlackMarket { public void RecordEstimatedDailyPrice(int item, int quality, long value, DateTime clock) { } }
    public async Task Simple(NewSimpleItemEvent value)
{


        if (trackingController.IsTrackingAllowedByMainCharacter())
        {
            trackingController.VaultController.AddDiscoveredItem(value.Item);
        }

        EstimatedMarketValueController.Add(value.Item.ItemIndex, value.Item.EstimatedMarketValueInternal, value.Item.Quality);
        trackingController.LootController.AddDiscoveredItem(value.Item);
        trackingController.DungeonController.AddDiscoveredItem(value.Item);
        trackingController.GatheringController.AddFishedItem(value.Item);
        await Task.CompletedTask;
    }
    public async Task Equipment(NewEquipmentItemEvent value)
{
        if (trackingController.IsTrackingAllowedByMainCharacter())
        {
            trackingController.VaultController.AddDiscoveredItem(value.Item);
        }

        trackingController.EntityController.AddEquipmentItem(new EquipmentItemInternal
        {
            ItemIndex = value.Item.ItemIndex,
            SpellDictionary = value.Item.SpellDictionary
        });

        EstimatedMarketValueController.Add(value.Item.ItemIndex, value.Item.EstimatedMarketValueInternal, value.Item.Quality);

        var mainWindowViewModel = ServiceLocator.Resolve<MainWindowViewModel>();
        mainWindowViewModel?.CraftingBindings?.BlackMarket?.RecordEstimatedDailyPrice(value.Item.ItemIndex, (int) value.Item.Quality + 1, value.EstimatedBlackMarketValueInternal, value.Item.UtcDiscoveryTime);

        trackingController.TrackEquipmentItem(value.Item);

        trackingController.LootController.AddDiscoveredItem(value.Item);
        trackingController.DungeonController.AddDiscoveredItem(value.Item);
        trackingController.GatheringController.AddFishedItem(value.Item);

        await Task.CompletedTask;
    }
    public async Task Furniture(NewFurnitureItemEvent value)
{


        if (trackingController.IsTrackingAllowedByMainCharacter())
        {
            trackingController.VaultController.AddDiscoveredItem(value.Item);
        }

        EstimatedMarketValueController.Add(value.Item.ItemIndex, value.Item.EstimatedMarketValueInternal, value.Item.Quality);
        trackingController.LootController.AddDiscoveredItem(value.Item);
        trackingController.DungeonController.AddDiscoveredItem(value.Item);
        trackingController.GatheringController.AddFishedItem(value.Item);
        await Task.CompletedTask;
    }
    public async Task Journal(NewJournalItemEvent value)
{


        if (trackingController.IsTrackingAllowedByMainCharacter())
        {
            trackingController.VaultController.AddDiscoveredItem(value.Item);
        }

        EstimatedMarketValueController.Add(value.Item.ItemIndex, value.Item.EstimatedMarketValueInternal, value.Item.Quality);
        trackingController.LootController.AddDiscoveredItem(value.Item);
        trackingController.DungeonController.AddDiscoveredItem(value.Item);
        await Task.CompletedTask;
    }
    public async Task KillTrophy(NewKillTrophyItemEvent value)
{


        if (trackingController.IsTrackingAllowedByMainCharacter())
        {
            trackingController.VaultController.AddDiscoveredItem(value.Item);
        }

        EstimatedMarketValueController.Add(value.Item.ItemIndex, value.Item.EstimatedMarketValueInternal, value.Item.Quality);
        trackingController.LootController.AddDiscoveredItem(value.Item);
        trackingController.DungeonController.AddDiscoveredItem(value.Item);
        await Task.CompletedTask;
    }
    public async Task Laborer(NewLaborerItemEvent value)
{


        if (_trackingController.IsTrackingAllowedByMainCharacter())
        {
            _trackingController.VaultController.AddDiscoveredItem(value.Item);
        }

        EstimatedMarketValueController.Add(value.Item.ItemIndex, value.Item.EstimatedMarketValueInternal, value.Item.Quality);
        _trackingController.LootController.AddDiscoveredItem(value.Item);
        _trackingController.DungeonController.AddDiscoveredItem(value.Item);
        await Task.CompletedTask;
    }
    public Task SiegeBanner(NewSiegeBannerItemEvent value)
{
        if (value.Item != null)
        {
            EstimatedMarketValueController.Add(
                value.Item.ItemIndex,
                value.Item.EstimatedMarketValueInternal,
                value.Item.Quality);
        }

        return Task.CompletedTask;
    }
}
