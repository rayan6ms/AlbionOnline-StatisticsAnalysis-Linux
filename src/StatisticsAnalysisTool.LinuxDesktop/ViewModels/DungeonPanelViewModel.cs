using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record DungeonFilterOption<T>(string Name, T Value);

internal sealed class DungeonFilterToggleOption : INotifyPropertyChanged
{
    private readonly Action _changed;
    private bool _isSelected;

    public DungeonFilterToggleOption(
        string name,
        int value,
        bool isSelected,
        string? imageUri,
        string toolTip,
        Action changed)
    {
        Name = name;
        Value = value;
        _isSelected = isSelected;
        ImageUri = imageUri;
        ToolTip = toolTip;
        _changed = changed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name { get; }
    public int Value { get; }
    public string? ImageUri { get; }
    public string ToolTip { get; }
    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUri);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsSelected)));
            _changed();
        }
    }
}

internal sealed record DungeonMetricRowViewModel(
    string ImageUri,
    string Total,
    string PerHour,
    string Average);

internal sealed record DungeonAnalyticsMetricViewModel(
    string ValueText,
    string PerHourText,
    bool HasPerHour,
    string DeltaText,
    string DeltaColor,
    bool HasDelta)
{
    public static DungeonAnalyticsMetricViewModel Empty { get; } =
        new("0", string.Empty, false, string.Empty, "#9AA6B2", false);
}

internal sealed record DungeonEfficiencyRowViewModel(
    string TierEnchantment,
    string AverageLootText,
    double LootScore,
    string AverageFameText,
    double FameScore,
    string AverageDurationText);

internal sealed record DungeonAnalyticsViewModel(
    DungeonAnalyticsMetricViewModel TotalRuns,
    DungeonAnalyticsMetricViewModel TotalFame,
    DungeonAnalyticsMetricViewModel TotalReSpec,
    DungeonAnalyticsMetricViewModel TotalMight,
    DungeonAnalyticsMetricViewModel TotalFavor,
    DungeonAnalyticsMetricViewModel TotalSilver,
    DungeonAnalyticsMetricViewModel TotalLootValue,
    DungeonAnalyticsMetricViewModel Deaths,
    DungeonAnalyticsMetricViewModel AverageRunTime,
    string MostProfitableTierEnchantment,
    string MostProfitableLootPerHourText,
    string MostPlayedTierEnchantment,
    string MostPlayedTierRunCountText,
    string MostValuableLootName,
    string MostValuableLootValueText,
    string BestDungeonMap,
    string BestDungeonMapAverageLootText,
    bool HasFastestRun,
    string FastestRunTimeText,
    string FastestRunMetaText,
    string AverageChestsPerRunText,
    IReadOnlyList<DungeonEfficiencyRowViewModel> EfficiencyEntries)
{
    public static DungeonAnalyticsViewModel Empty { get; } = new(
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        DungeonAnalyticsMetricViewModel.Empty,
        new("0:00", string.Empty, false, string.Empty, "#9AA6B2", false),
        "—",
        "0",
        "—",
        "0",
        "—",
        "0",
        "—",
        "0",
        false,
        "—",
        string.Empty,
        "0.00",
        []);
}

internal sealed record DungeonStatisticCountViewModel(
    string ImageUri,
    string? OverlayImageUri,
    string? GlowImageUri,
    string Value,
    string ToolTip);

internal sealed record DungeonPointOfInterestViewModel(
    string? ImageUri,
    string ToolTip,
    string? BossImageUri,
    string BossToolTip,
    string? BookImageUri,
    string BookToolTip)
{
    public bool IsLockedChest => HasImage("chest_locked.png");
    public bool IsStandardChest => HasImage("chest_close_standard.png");
    public bool IsUncommonChest => HasImage("chest_close_uncommon.png");
    public bool IsRareChest => HasImage("chest_close_rare.png");
    public bool IsLegendaryChest => HasImage("chest_close_legendary.png");
    public bool IsCombatShrine => HasImage("shrine_combat_buff.png");
    public bool IsSilverShrine => HasImage("shrine_silver.png");
    public bool IsFameShrine => HasImage("shrine_fame.png");
    public bool IsBossChest => BossImageUri is not null;
    public bool IsBookChest => BookImageUri is not null;

    public IImage? PrimaryIcon => LinuxAssetBitmapCache.TryGetOrLoad(ImageUri, decodeWidth: 36);
    public IImage? BossIcon => LinuxAssetBitmapCache.TryGetOrLoad(BossImageUri, decodeWidth: 36);
    public IImage? BookIcon => LinuxAssetBitmapCache.TryGetOrLoad(BookImageUri, decodeWidth: 36);

    private bool HasImage(string fileName) =>
        ImageUri?.EndsWith(fileName, StringComparison.Ordinal) == true;
}

internal sealed record DungeonCheckPointViewModel(
    long ObjectId,
    DungeonSessionCheckPointStatus Status,
    string ToolTip,
    double Opacity)
{
    public IImage? CheckpointIcon => LinuxAssetBitmapCache.TryGetOrLoad(
        "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/checkpoint.png",
        decodeWidth: 36);
}

internal sealed class DungeonLootItemViewModel : INotifyPropertyChanged
{
    private IImage? _icon;

    public DungeonLootItemViewModel(
        DungeonSessionLootItem loot,
        ItemCatalogEntry? item,
        string cultureName,
        IImage? fallbackIcon,
        LinuxItemImageService? imageService,
        CancellationToken cancellationToken)
    {
        Loot = loot;
        Item = item;
        Name = item?.GetLocalizedName(cultureName) ?? loot.UniqueName;
        Value = loot.EstimatedMarketValue.ToString("N0");
        if (Item is not null && imageService is not null)
        {
            var loadTask = imageService.GetAsync(Item, cancellationToken);
            if (loadTask.IsCompletedSuccessfully)
            {
                _icon = loadTask.Result ?? fallbackIcon;
                return;
            }

            _icon = fallbackIcon;
            _ = AwaitIconAsync(loadTask, cancellationToken);
            return;
        }

        _icon = fallbackIcon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public DungeonSessionLootItem Loot { get; }
    public ItemCatalogEntry? Item { get; }
    public string Name { get; }
    public string Value { get; }
    public string ShortValue => DungeonPanelViewModel.FormatMetric(Loot.EstimatedMarketValue);
    public string QuantityText => $"x{Loot.Quantity}";
    public IImage? Icon
    {
        get => _icon;
        private set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    private async Task AwaitIconAsync(
        Task<IImage?> loadTask,
        CancellationToken cancellationToken)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is not null && !cancellationToken.IsCancellationRequested)
            {
                if (Dispatcher.UIThread.CheckAccess())
                {
                    Icon = image;
                }
                else
                {
                    Dispatcher.UIThread.Post(() => Icon = image);
                }
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }
}

internal sealed record DungeonRunMetricViewModel(
    string Label,
    string? IconUri,
    string ValueText,
    string ValuePerHourText,
    bool ShowValuePerHour)
{
    public bool HasIcon => !string.IsNullOrWhiteSpace(IconUri);
    public IImage? Icon => LinuxAssetBitmapCache.TryGetOrLoad(IconUri, decodeWidth: 32);
}

internal sealed record DungeonCombatEventViewModel(
    DungeonSessionKillStatus Status,
    string DiedName,
    string KilledBy,
    string KilledByLabel)
{
    private static readonly IBrush OpponentDeadBrush = new ImmutableSolidColorBrush(Color.Parse("#35DB6C"));
    private static readonly IBrush LocalPlayerDeadBrush = new ImmutableSolidColorBrush(Color.Parse("#FA494C"));

    public bool IsOpponentDead => Status == DungeonSessionKillStatus.OpponentDead;
    public bool ShowKilledBy => !string.IsNullOrEmpty(KilledBy);
    public string IconUri => IsOpponentDead
        ? "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/skull_green.png"
        : "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/skull_red.png";
    public IImage? Icon => LinuxAssetBitmapCache.TryGetOrLoad(IconUri, decodeWidth: 64);
    public IBrush BorderBrush => IsOpponentDead ? OpponentDeadBrush : LocalPlayerDeadBrush;
}

internal sealed class DungeonLootGroupViewModel : INotifyPropertyChanged
{
    private static readonly IBrush DefaultBorderBrush = new ImmutableSolidColorBrush(Color.Parse("#242C33"));
    private static readonly IBrush CommonBrush = new ImmutableSolidColorBrush(Color.Parse("#6BFF91"));
    private static readonly IBrush UncommonBrush = new ImmutableSolidColorBrush(Color.Parse("#4FF0FD"));
    private static readonly IBrush RareBrush = new ImmutableSolidColorBrush(Color.Parse("#B866FE"));
    private static readonly IBrush LegendaryBrush = new ImmutableSolidColorBrush(Color.Parse("#F3DC59"));
    private static readonly IBrush OtherLootBrush = new ImmutableSolidColorBrush(Color.Parse("#F3F6F8"));
    private static readonly IBrush UnopenedBadgeTextBrush = new ImmutableSolidColorBrush(Color.Parse("#C8D1D9"));

    private readonly DashboardTranslations _translations;
    private readonly Action<bool, long, bool>? _expandedChanged;
    private bool _isExpanded;

    public DungeonLootGroupViewModel(
        long sourceObjectId,
        DungeonSessionTreasureRarity rarity,
        DungeonSessionPointOfInterestType type,
        bool isBossChest,
        IReadOnlyList<DungeonLootItemViewModel> items,
        DashboardTranslations translations,
        bool isExpanded,
        bool isOtherLoot = false,
        bool isOpened = true,
        Action<bool, long, bool>? expandedChanged = null)
    {
        SourceObjectId = sourceObjectId;
        Rarity = rarity;
        Type = type;
        IsBossChest = isBossChest;
        IsOtherLoot = isOtherLoot;
        IsOpened = isOpened;
        _translations = translations;
        _expandedChanged = expandedChanged;
        Items = items;
        MostValuableItem = items.MaxBy(item => item.Loot.EstimatedMarketValueInternal);
        AdditionalItems = MostValuableItem is null
            ? []
            : items.Where(item => !ReferenceEquals(item, MostValuableItem)).ToArray();
        var totalValue = items.Sum(item => item.Loot.TotalEstimatedMarketValue);
        TotalValue = totalValue;
        TotalValueLabel = translations.TotalValue;
        TotalValueText = DungeonPanelViewModel.FormatMetric(totalValue);
        _isExpanded = isExpanded && AdditionalItems.Count > 0;
        ToggleAdditionalItemsCommand = new DelegateCommand(ToggleAdditionalItems);
    }

    public static DungeonLootGroupViewModel CreateOtherLoot(
        IReadOnlyList<DungeonLootItemViewModel> items,
        DashboardTranslations translations,
        bool isExpanded,
        Action<bool, long, bool>? expandedChanged = null)
    {
        return new DungeonLootGroupViewModel(
            0,
            DungeonSessionTreasureRarity.Unknown,
            DungeonSessionPointOfInterestType.Unknown,
            false,
            items,
            translations,
            isExpanded,
            isOtherLoot: true,
            isOpened: true,
            expandedChanged: expandedChanged);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public long SourceObjectId { get; }
    public DungeonSessionTreasureRarity Rarity { get; }
    public DungeonSessionPointOfInterestType Type { get; }
    public bool IsBossChest { get; }
    public bool IsOtherLoot { get; }
    public bool IsOpened { get; }
    public IReadOnlyList<DungeonLootItemViewModel> Items { get; }
    public DungeonLootItemViewModel? MostValuableItem { get; }
    public IReadOnlyList<DungeonLootItemViewModel> AdditionalItems { get; }
    public IReadOnlyList<DungeonLootItemViewModel> DisplayedAdditionalItems =>
        IsExpanded ? AdditionalItems : [];
    public double TotalValue { get; }
    public string TotalValueLabel { get; }
    public string TotalValueText { get; }
    public bool HasMostValuableItem => MostValuableItem is not null;
    public bool ShowAdditionalItems => IsExpanded && AdditionalItems.Count > 0;
    public bool ShowAdditionalItemsToggle => AdditionalItems.Count > 0;
    public int HiddenItemCount => AdditionalItems.Count;
    public ICommand ToggleAdditionalItemsCommand { get; }

    public string BadgeText => IsOtherLoot
        ? _translations.OtherLoot
        : IsOpened
            ? $"{RarityText} · {ChestTypeText}"
            : ChestTypeText;

    public string AdditionalItemsToggleText => IsExpanded
        ? _translations.ShowFewerItems
        : _translations.FormatMoreItems(HiddenItemCount);

    public string LootGroupIconUri => IsOtherLoot
        ? "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/bag.png"
        : !IsOpened
            ? "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_gray.png"
            : Rarity switch
            {
                DungeonSessionTreasureRarity.Common =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_green.png",
                DungeonSessionTreasureRarity.Uncommon =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_blue.png",
                DungeonSessionTreasureRarity.Rare =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_purple.png",
                DungeonSessionTreasureRarity.Legendary =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_gold.png",
                _ => "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/bag.png"
            };

    public IImage? LootGroupIcon => LinuxAssetBitmapCache.TryGetOrLoad(LootGroupIconUri, decodeWidth: 80);

    public IBrush CardBorderBrush => Rarity switch
    {
        DungeonSessionTreasureRarity.Common => CommonBrush,
        DungeonSessionTreasureRarity.Uncommon => UncommonBrush,
        DungeonSessionTreasureRarity.Rare => RareBrush,
        DungeonSessionTreasureRarity.Legendary => LegendaryBrush,
        _ => DefaultBorderBrush
    };

    public IBrush BadgeBorderBrush => IsOtherLoot
        ? OtherLootBrush
        : CardBorderBrush;

    public IBrush BadgeForegroundBrush => IsOtherLoot
        ? OtherLootBrush
        : Rarity is DungeonSessionTreasureRarity.Common
            or DungeonSessionTreasureRarity.Uncommon
            or DungeonSessionTreasureRarity.Rare
            or DungeonSessionTreasureRarity.Legendary
            ? CardBorderBrush
            : UnopenedBadgeTextBrush;

    public bool IsExpanded
    {
        get => _isExpanded;
        private set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayedAdditionalItems)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowAdditionalItems)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AdditionalItemsToggleText)));
            _expandedChanged?.Invoke(IsOtherLoot, SourceObjectId, value);
        }
    }

    private string RarityText => Rarity switch
    {
        DungeonSessionTreasureRarity.Common => _translations.Standard,
        DungeonSessionTreasureRarity.Uncommon => _translations.Uncommon,
        DungeonSessionTreasureRarity.Rare => _translations.Rare,
        DungeonSessionTreasureRarity.Legendary => _translations.Legendary,
        DungeonSessionTreasureRarity.Unknown => _translations.Unknown,
        _ => _translations.Standard
    };

    private string ChestTypeText => Type == DungeonSessionPointOfInterestType.BookChest
        ? _translations.BookChest
        : IsBossChest
            ? _translations.BossChest
            : _translations.NormalChest;

    private void ToggleAdditionalItems()
    {
        if (AdditionalItems.Count > 0)
        {
            IsExpanded = !IsExpanded;
        }
    }
}

internal sealed class DungeonHistoryRunViewModel : INotifyPropertyChanged
{
    private const int AlwaysVisibleLootGroupCount = 3;
    private const int AlwaysVisibleCombatEventCount = 5;
    private static readonly ConcurrentDictionary<(string Uri, double Opacity), IBrush?> CachedBannerBrushes = new();

    private readonly Action<DungeonRunIdentity, bool> _selectionChanged;
    private readonly Action<DungeonRunIdentity, bool> _lootVisibilityChanged;
    private readonly Action<DungeonRunIdentity, bool>? _additionalChestsVisibilityChanged;
    private readonly Action<DungeonRunIdentity, bool>? _additionalCombatEventsVisibilityChanged;
    private bool _isSelected;
    private bool _isLootVisible;
    private bool _areAdditionalChestsVisible;
    private bool _areAdditionalCombatEventsVisible;

    public DungeonHistoryRunViewModel(
        DungeonSessionRunSnapshot run,
        DashboardTranslations translations,
        Func<string, string> mapNameResolver,
        Func<string, ItemCatalogEntry?> itemResolver,
        IImage? fallbackItemImage,
        LinuxItemImageService? imageService,
        CancellationToken cancellationToken,
        bool isSelected,
        bool isLootVisible,
        Action<DungeonRunIdentity, bool> selectionChanged,
        Action<DungeonRunIdentity, bool> lootVisibilityChanged,
        CurrentDungeonRunRecord? v10Run = null,
        bool areAdditionalChestsVisible = false,
        bool areAdditionalCombatEventsVisible = false,
        IReadOnlySet<(bool IsOtherLoot, long SourceObjectId)>? expandedLootGroups = null,
        Action<DungeonRunIdentity, bool>? additionalChestsVisibilityChanged = null,
        Action<DungeonRunIdentity, bool>? additionalCombatEventsVisibilityChanged = null,
        Action<DungeonRunIdentity, bool, long, bool>? lootGroupExpandedChanged = null)
    {
        Run = run;
        Translations = translations;
        Identity = DungeonRunIdentity.From(run);
        _selectionChanged = selectionChanged;
        _lootVisibilityChanged = lootVisibilityChanged;
        _additionalChestsVisibilityChanged = additionalChestsVisibilityChanged;
        _additionalCombatEventsVisibilityChanged = additionalCombatEventsVisibilityChanged;
        _isSelected = isSelected;
        _isLootVisible = isLootVisible && run.Loot.Count > 0;
        ToggleLootCommand = new DelegateCommand(ToggleLoot);
        ToggleAdditionalChestsCommand = new DelegateCommand(ToggleAdditionalChests);
        ToggleAdditionalCombatEventsCommand = new DelegateCommand(ToggleAdditionalCombatEvents);

        FactionBannerUri = FactionBanner(run.Faction);
        FactionBannerOpacity = run.Faction == DungeonSessionFaction.Keeper
            ? 0.40
            : 0.25;
        ActivityBrush = Gradient(
            "#1A1D21",
            run.Status == DungeonSessionRunStatus.Active
                ? "#185D8B"
                : "#1E2126");
        var modeColors = ModeColors(run.Mode);
        ModeBrush = Gradient(modeColors.First, modeColors.Second);
        ModeToolTip = ModeName(run.Mode, translations);
        LevelImageUri = run.Level is >= 1 and <= 4
            ? $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/butterfly_{RarityName(run.Level)}.png"
            : null;
        TierLevel = $"T{(run.Tier < 0 ? "?" : run.Tier)}{LevelText(run.Level)}";
        TierLevelBrush = GetCachedBrush(LevelColor(run.Level));
        EnteredAt = run.EnteredAt.UtcDateTime.ToString(translations.Culture);
        EnteredAtShort = run.EnteredAt.UtcDateTime.ToString("g", translations.Culture);
        RunTime = TimeSpan.FromSeconds(Math.Max(0, run.TotalRunTimeInSeconds))
            .ToString(@"hh\:mm\:ss", translations.Culture);
        PartySize = Math.Max(1, v10Run?.EffectivePartySize ?? 1);
        MistsPortalType = v10Run?.MistsType ?? CurrentDungeonMistsType.Unknown;
        DragonAreaPortalSize = v10Run?.DragonAreaPortalSize ?? CurrentDungeonDragonAreaPortalSize.Unknown;
        MapName = mapNameResolver(run.MainMapIndex);
        ClusterIconUri = ClusterIcon(run.ClusterType);

        Fame = DungeonPanelViewModel.FormatMetric(run.Values.Fame);
        FamePerHour = PerHour(run.Values.Fame, run.TotalRunTimeInSeconds,
            translations.HourAbbreviation);
        ReSpec = DungeonPanelViewModel.FormatMetric(run.Values.ReSpec);
        ReSpecPerHour = PerHour(run.Values.ReSpec, run.TotalRunTimeInSeconds,
            translations.HourAbbreviation);
        Silver = DungeonPanelViewModel.FormatMetric(run.Values.Silver);
        SilverPerHour = PerHour(run.Values.Silver, run.TotalRunTimeInSeconds,
            translations.HourAbbreviation);
        Might = DungeonPanelViewModel.FormatMetric(run.Values.Might);
        MightPerHour = PerHour(run.Values.Might, run.TotalRunTimeInSeconds,
            translations.HourAbbreviation);
        Favor = DungeonPanelViewModel.FormatMetric(run.Values.Favor);
        FavorPerHour = PerHour(run.Values.Favor, run.TotalRunTimeInSeconds,
            translations.HourAbbreviation);
        ShowMightFavor = !IsExpedition
                         && (run.Values.Might > 0 || run.Values.Favor > 0);
        BrecilienStanding = DungeonPanelViewModel.FormatMetric(
            run.BrecilienStanding);
        BrecilienStandingPerHour = PerHour(
            run.BrecilienStanding,
            run.TotalRunTimeInSeconds,
            translations.HourAbbreviation);
        ShowBrecilienStanding = IsMists && run.BrecilienStanding > 0;
        TotalValue = (run.Values.Silver + run.TotalLootValue).ToString("N0");

        CheckPoints = run.CheckPoints
            .Select(checkPoint => new DungeonCheckPointViewModel(
                checkPoint.ObjectId,
                checkPoint.Status,
                translations.CheckPoint,
                checkPoint.Status switch
                {
                    DungeonSessionCheckPointStatus.Unknown => 0.25,
                    DungeonSessionCheckPointStatus.Active => 1.0,
                    DungeonSessionCheckPointStatus.Done => 0.75,
                    _ => 0.50
                }))
            .ToArray();

        PointsOfInterest = run.Events
            .Select(point => PointOfInterest(point, translations))
            .ToArray();
        Loot = run.Loot.Select(item => new DungeonLootItemViewModel(
                item,
                itemResolver(item.UniqueName),
                translations.CultureName,
                fallbackItemImage,
                imageService,
                cancellationToken))
            .ToArray();
        MostValuableLoot = run.MostValuableLoot is { } mostValuable
            ? new DungeonLootItemViewModel(
                mostValuable,
                itemResolver(mostValuable.UniqueName),
                translations.CultureName,
                fallbackItemImage,
                imageService,
                cancellationToken)
            : null;
        ShowMostValuableLoot = run.MostValuableLoot?.EstimatedMarketValue > 0;
        ShowKill = !IsExpedition
                   && run.KillStatus is (
                       DungeonSessionKillStatus.LocalPlayerDead
                       or DungeonSessionKillStatus.OpponentDead);
        KillIconUri = run.KillStatus switch
        {
            DungeonSessionKillStatus.LocalPlayerDead =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/skull_red.png",
            DungeonSessionKillStatus.OpponentDead =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/skull_green.png",
            _ => "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/skull.png"
        };
        ShowKilledBy = !string.IsNullOrEmpty(run.KilledBy);

        PerformanceMetrics = BuildPerformanceMetrics(run, v10Run, translations);
        var (chestGroups, otherLootGroup) = BuildLootGroups(
            run,
            v10Run,
            Loot,
            translations,
            itemResolver,
            fallbackItemImage,
            imageService,
            cancellationToken,
            isLootVisible,
            expandedLootGroups,
            lootGroupExpandedChanged is null
                ? null
                : (isOther, sourceId, expanded) =>
                    lootGroupExpandedChanged(Identity, isOther, sourceId, expanded));
        ChestLootGroups = chestGroups;
        OtherLootGroup = otherLootGroup;
        AllLootGroups = otherLootGroup.Items.Count > 0
            ? chestGroups.Append(otherLootGroup).ToArray()
            : chestGroups;
        _areAdditionalChestsVisible =
            (areAdditionalChestsVisible || isLootVisible)
            && AllLootGroups.Count > AlwaysVisibleLootGroupCount;
        CombatEvents = BuildCombatEvents(run, v10Run, translations);
        _areAdditionalCombatEventsVisible =
            areAdditionalCombatEventsVisible
            && CombatEvents.Count > AlwaysVisibleCombatEventCount;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public DungeonSessionRunSnapshot Run { get; }
    public DashboardTranslations Translations { get; }
    public DungeonRunIdentity Identity { get; }
    public ICommand ToggleLootCommand { get; }
    public ICommand ToggleAdditionalChestsCommand { get; }
    public ICommand ToggleAdditionalCombatEventsCommand { get; }
    public string FactionBannerUri { get; }
    public IImage? FactionBannerImage => LinuxAssetBitmapCache.TryGetOrLoad(FactionBannerUri, decodeWidth: 500);
    public IBrush? FactionBannerBrush => CachedBannerBrushes.GetOrAdd(
        (FactionBannerUri, FactionBannerOpacity),
        static key =>
        {
            var image = LinuxAssetBitmapCache.TryGetOrLoad(key.Uri, decodeWidth: 500);
            return image is IImageBrushSource brushSource
                ? new ImageBrush
                {
                    Source = brushSource,
                    Stretch = Stretch.UniformToFill,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Center,
                    Opacity = key.Opacity
                }.ToImmutable()
                : null;
        });
    public IImage? LevelImage => LinuxAssetBitmapCache.TryGetOrLoad(LevelImageUri, decodeWidth: 64);
    public IImage? HistoryClusterIconImage => LinuxAssetBitmapCache.TryGetOrLoad(HistoryClusterIconUri, decodeWidth: 40);
    public IImage? KillIconImage => LinuxAssetBitmapCache.TryGetOrLoad(KillIconUri, decodeWidth: 36);
    public double FactionBannerOpacity { get; }
    public bool IsActive => Run.Status == DungeonSessionRunStatus.Active;
    public IBrush CardBorderBrush => IsActive
        ? GetCachedBrush("#F6C96A")
        : GetCachedBrush("#242C33");
    public Thickness CardBorderThickness => IsActive
        ? new Thickness(2)
        : new Thickness(1);
    public IBrush ActivityBrush { get; }
    public IBrush ModeBrush { get; }
    public string ModeToolTip { get; }
    public string ContentDisplayName => Run.Mode switch
    {
        DungeonSessionMode.Solo => Translations.SoloDungeon,
        DungeonSessionMode.Standard => Translations.StandardDungeon,
        DungeonSessionMode.Avalon => Translations.AvalonianDungeon,
        DungeonSessionMode.HellGate => Translations.Hellgate,
        DungeonSessionMode.Corrupted => Translations.CorruptedDungeon,
        DungeonSessionMode.Expedition => Translations.Expedition,
        DungeonSessionMode.Mists => Translations.Mists,
        DungeonSessionMode.MistsDungeon => Translations.MistsDungeon,
        DungeonSessionMode.AbyssalDepths => Translations.AbyssalDepths,
        _ => Translations.Unknown
    };
    public string ContentIconUri => Run.Mode switch
    {
        DungeonSessionMode.Solo =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/MiniMapMarker/solo_dungeon.png",
        DungeonSessionMode.Standard =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/MiniMapMarker/group_dungeon.png",
        DungeonSessionMode.Avalon =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/MiniMapMarker/raid_dungeon.png",
        DungeonSessionMode.Mists => Run.MistsRarity switch
        {
            DungeonSessionMistsRarity.Uncommon =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/shiny_uncommon.png",
            DungeonSessionMistsRarity.Rare =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/shiny_rare.png",
            DungeonSessionMistsRarity.Epic =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/shiny_epic.png",
            DungeonSessionMistsRarity.Legendary =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/shiny_legendary.png",
            _ => "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/shiny_common.png"
        },
        DungeonSessionMode.MistsDungeon =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/mists_dungeon.png",
        DungeonSessionMode.HellGate =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/hellgate.png",
        DungeonSessionMode.Corrupted =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/corrupted_dungeon.png",
        DungeonSessionMode.AbyssalDepths =>
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/abyssal_depths.png",
        _ => "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/dungeon.png"
    };
    public IImage? ContentIconImage => LinuxAssetBitmapCache.TryGetOrLoad(ContentIconUri, decodeWidth: 96);
    public string EnteredAtShort { get; }
    public int PartySize { get; }
    public CurrentDungeonMistsType MistsPortalType { get; }
    public CurrentDungeonDragonAreaPortalSize DragonAreaPortalSize { get; }
    public bool ShowMapName => !string.IsNullOrWhiteSpace(MapName);
    public string ModernClusterIconUri => IsAbyssalDepths
        ? "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/map_orange_icon.png"
        : ClusterIconUri;
    public IImage? ModernClusterIconImage => LinuxAssetBitmapCache.TryGetOrLoad(ModernClusterIconUri, decodeWidth: 40);
    public bool ShowTierBadge => Run.Tier is >= 1 and <= 8;
    public string TierDisplayText => ShowTierBadge ? $"T{Run.Tier}" : string.Empty;
    public IBrush TierBadgeBrush => GetCachedBrush(TierColor(Run.Tier));
    public bool ShowEnchantmentBadge => IsRandomDungeon && Run.Level >= 0;
    public string EnchantmentDisplayText => ShowEnchantmentBadge ? $".{Run.Level}" : string.Empty;
    public IBrush EnchantmentBadgeBrush => GetCachedBrush(ModernLevelColor(Run.Level));
    public bool ShowMistsTypeBadge => IsMists
        && MistsPortalType is CurrentDungeonMistsType.Solo or CurrentDungeonMistsType.Duo;
    public string MistsTypeDisplayText => MistsPortalType switch
    {
        CurrentDungeonMistsType.Solo => Translations.Solo,
        CurrentDungeonMistsType.Duo => Translations.Duo,
        _ => string.Empty
    };
    public bool HasCheckPoints => CheckPoints.Count > 0;
    public IReadOnlyList<DungeonRunMetricViewModel> PerformanceMetrics { get; }
    public IReadOnlyList<DungeonLootGroupViewModel> ChestLootGroups { get; }
    public DungeonLootGroupViewModel OtherLootGroup { get; }
    public IReadOnlyList<DungeonLootGroupViewModel> AllLootGroups { get; }
    public IReadOnlyList<DungeonLootGroupViewModel> DisplayedLootGroups =>
        AreAdditionalChestsVisible
            ? AllLootGroups
            : AllLootGroups.Take(AlwaysVisibleLootGroupCount).ToArray();
    public bool ShowLootGroups => AllLootGroups.Count > 0;
    public int HiddenChestCount => Math.Max(0, AllLootGroups.Count - AlwaysVisibleLootGroupCount);
    public bool ShowAdditionalChestsToggle => HiddenChestCount > 0;
    public string AdditionalChestsToggleText => AreAdditionalChestsVisible
        ? Translations.ShowFewerChests
        : Translations.FormatMoreChests(HiddenChestCount);
    public IReadOnlyList<DungeonCombatEventViewModel> CombatEvents { get; }
    public IReadOnlyList<DungeonCombatEventViewModel> DisplayedCombatEvents =>
        AreAdditionalCombatEventsVisible
            ? CombatEvents
            : CombatEvents.Take(AlwaysVisibleCombatEventCount).ToArray();
    public bool ShowCombatEvents => CombatEvents.Count > 0;
    public int HiddenCombatEventCount => Math.Max(0, CombatEvents.Count - AlwaysVisibleCombatEventCount);
    public bool ShowAdditionalCombatEventsToggle => HiddenCombatEventCount > 0;
    public string AdditionalCombatEventsToggleText => AreAdditionalCombatEventsVisible
        ? Translations.ShowFewerCombatEvents
        : Translations.FormatMoreCombatEvents(HiddenCombatEventCount);
    public bool IsRandomDungeon =>
        Run.MapType == DungeonSessionMapType.RandomDungeon
        && Run.Mode is (DungeonSessionMode.Solo
            or DungeonSessionMode.Standard
            or DungeonSessionMode.Avalon);
    public bool IsHellGate =>
        Run.MapType == DungeonSessionMapType.HellGate
        || Run.Mode == DungeonSessionMode.HellGate;
    public bool IsCorrupted =>
        Run.MapType == DungeonSessionMapType.CorruptedDungeon
        || Run.Mode == DungeonSessionMode.Corrupted;
    public bool IsExpedition =>
        Run.MapType == DungeonSessionMapType.Expedition
        || Run.Mode == DungeonSessionMode.Expedition;
    public bool IsMists =>
        Run.MapType == DungeonSessionMapType.Mists
        || Run.Mode == DungeonSessionMode.Mists;
    public bool IsMistsDungeon =>
        Run.MapType == DungeonSessionMapType.MistsDungeon
        || Run.Mode == DungeonSessionMode.MistsDungeon;
    public bool IsAbyssalDepths =>
        Run.MapType == DungeonSessionMapType.AbyssalDepths
        || Run.Mode == DungeonSessionMode.AbyssalDepths;
    public bool IsTierOnly =>
        IsHellGate || IsCorrupted || IsExpedition || IsMists
        || IsMistsDungeon;
    public bool ShowTierLevel => !IsAbyssalDepths;
    public bool ShowFloorCount => IsRandomDungeon || IsAbyssalDepths;
    public string? LevelImageUri { get; }
    public bool HasLevelImage => LevelImageUri is not null && IsRandomDungeon;
    public bool HasMistsRarityImage => IsMists;
    public bool HasMistsDungeonImage => IsMistsDungeon;
    public bool HasAbyssalDepthsImage => IsAbyssalDepths;
    public bool IsMistsCommonRarity => IsMists
        && Run.MistsRarity is (
            DungeonSessionMistsRarity.Unknown
            or DungeonSessionMistsRarity.Common);
    public bool IsMistsUncommonRarity =>
        IsMists && Run.MistsRarity == DungeonSessionMistsRarity.Uncommon;
    public bool IsMistsRareRarity =>
        IsMists && Run.MistsRarity == DungeonSessionMistsRarity.Rare;
    public bool IsMistsEpicRarity =>
        IsMists && Run.MistsRarity == DungeonSessionMistsRarity.Epic;
    public bool IsMistsLegendaryRarity =>
        IsMists && Run.MistsRarity == DungeonSessionMistsRarity.Legendary;
    public string TierLevel { get; }
    public string Tier => $"T{(Run.Tier < 0 ? "?" : Run.Tier)}";
    public string DisplayTierLevel => IsTierOnly ? Tier : TierLevel;
    private static readonly ConcurrentDictionary<string, IBrush> CachedBrushes = new(StringComparer.OrdinalIgnoreCase);
    private static IBrush GetCachedBrush(string hex) =>
        CachedBrushes.GetOrAdd(hex, static key => new ImmutableSolidColorBrush(Color.Parse(key)));

    public IBrush DisplayTierLevelBrush => IsTierOnly
        ? GetCachedBrush("#DDE3E9")
        : TierLevelBrush;
    public IBrush TierLevelBrush { get; }
    public int NumberOfFloors => Run.NumberOfFloors;
    public string EnteredAt { get; }
    public string RunTime { get; }
    public string MapName { get; }
    public string ClusterIconUri { get; }
    public string HistoryClusterIconUri => IsHellGate || IsCorrupted
        ? "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/map_white_icon.png"
        : ClusterIconUri;
    public string HistoryLocationName => IsHellGate
        ? Translations.Hellgate
        : IsCorrupted
            ? Translations.Corrupted
            : MapName;
    public IBrush HistoryLocationBrush => GetCachedBrush(
        IsHellGate
            ? "#EF1527"
            : IsCorrupted
                ? "#FF662E"
                : "#E9EDF1");
    public double SecondaryMetricsWidth => IsHellGate ? 1580d : 180d;
    public string Fame { get; }
    public string FamePerHour { get; }
    public string ReSpec { get; }
    public string ReSpecPerHour { get; }
    public string Silver { get; }
    public string SilverPerHour { get; }
    public string Might { get; }
    public string MightPerHour { get; }
    public string Favor { get; }
    public string FavorPerHour { get; }
    public bool ShowMightFavor { get; }
    public string BrecilienStanding { get; }
    public string BrecilienStandingPerHour { get; }
    public bool ShowBrecilienStanding { get; }
    public string TotalValue { get; }
    public IReadOnlyList<DungeonCheckPointViewModel> CheckPoints { get; }
    public IReadOnlyList<DungeonPointOfInterestViewModel> PointsOfInterest
    { get; }
    public IReadOnlyList<DungeonPointOfInterestViewModel>
        HistoryPointsOfInterest => IsExpedition || IsMists || IsMistsDungeon
            || IsAbyssalDepths
            ? []
            : PointsOfInterest;
    public IReadOnlyList<DungeonLootItemViewModel> Loot { get; }
    public bool HasLoot => Loot.Count > 0;
    public DungeonLootItemViewModel? MostValuableLoot { get; }
    public bool ShowMostValuableLoot { get; }
    public bool ShowKill { get; }
    public string KillIconUri { get; }
    public string DiedName => Run.DiedName;
    public string KilledBy => Run.KilledBy;
    public bool ShowKilledBy { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsSelected)));
            _selectionChanged(Identity, value);
        }
    }

    public bool IsLootVisible
    {
        get => _isLootVisible;
        private set
        {
            if (_isLootVisible == value)
            {
                return;
            }

            _isLootVisible = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsLootVisible)));
            _lootVisibilityChanged(Identity, value);
        }
    }

    public bool AreAdditionalChestsVisible
    {
        get => _areAdditionalChestsVisible;
        private set
        {
            if (_areAdditionalChestsVisible == value)
            {
                return;
            }

            _areAdditionalChestsVisible = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AreAdditionalChestsVisible)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayedLootGroups)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AdditionalChestsToggleText)));
            _additionalChestsVisibilityChanged?.Invoke(Identity, value);
        }
    }

    public bool AreAdditionalCombatEventsVisible
    {
        get => _areAdditionalCombatEventsVisible;
        private set
        {
            if (_areAdditionalCombatEventsVisible == value)
            {
                return;
            }

            _areAdditionalCombatEventsVisible = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AreAdditionalCombatEventsVisible)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayedCombatEvents)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AdditionalCombatEventsToggleText)));
            _additionalCombatEventsVisibilityChanged?.Invoke(Identity, value);
        }
    }

    private void ToggleLoot()
    {
        if (HasLoot)
        {
            IsLootVisible = !IsLootVisible;
        }
    }

    private void ToggleAdditionalChests()
    {
        if (HiddenChestCount > 0)
        {
            AreAdditionalChestsVisible = !AreAdditionalChestsVisible;
        }
    }

    private void ToggleAdditionalCombatEvents()
    {
        if (HiddenCombatEventCount > 0)
        {
            AreAdditionalCombatEventsVisible = !AreAdditionalCombatEventsVisible;
        }
    }

    private static IReadOnlyList<DungeonRunMetricViewModel> BuildPerformanceMetrics(
        DungeonSessionRunSnapshot run,
        CurrentDungeonRunRecord? v10Run,
        DashboardTranslations translations)
    {
        var durationSeconds = Math.Max(0, run.TotalRunTimeInSeconds);
        var totalValue = run.Values.Silver + run.TotalLootValue;
        List<DungeonRunMetricViewModel> metrics =
        [
            CreateRunMetric(
                translations.Fame,
                "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/fame.png",
                run.Values.Fame,
                durationSeconds,
                translations.HourAbbreviation),
            CreateRunMetric(
                translations.ReSpec,
                "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/respec.png",
                run.Values.ReSpec,
                durationSeconds,
                translations.HourAbbreviation),
            CreateRunMetric(
                translations.Silver,
                "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/silver.png",
                run.Values.Silver,
                durationSeconds,
                translations.HourAbbreviation),
            CreateRunMetric(
                translations.TotalValue,
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/static_chest.png",
                totalValue,
                durationSeconds,
                translations.HourAbbreviation)
        ];

        var isExpedition = run.MapType == DungeonSessionMapType.Expedition
            || run.Mode == DungeonSessionMode.Expedition;
        if (!isExpedition)
        {
            if (run.Values.Might > 0)
            {
                metrics.Add(CreateRunMetric(
                    translations.Might,
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/might.png",
                    run.Values.Might,
                    durationSeconds,
                    translations.HourAbbreviation));
            }

            if (run.Values.Favor > 0)
            {
                metrics.Add(CreateRunMetric(
                    translations.Favor,
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/favor.png",
                    run.Values.Favor,
                    durationSeconds,
                    translations.HourAbbreviation));
            }
        }

        var isMists = run.MapType == DungeonSessionMapType.Mists
            || run.Mode == DungeonSessionMode.Mists;
        if (isMists && run.BrecilienStanding > 0)
        {
            metrics.Add(CreateRunMetric(
                translations.BrecilianStanding,
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/brecilien_standing_coin.png",
                run.BrecilienStanding,
                durationSeconds,
                translations.HourAbbreviation));
        }

        if (v10Run is not null && v10Run.IsRandomDungeon)
        {
            if (v10Run.FactionCoins > 0)
            {
                metrics.Add(CreateRunMetric(
                    translations.FactionCoins,
                    GetFactionIconUri(v10Run.CityFaction, "factioncoin"),
                    v10Run.FactionCoins,
                    durationSeconds,
                    translations.HourAbbreviation));
            }

            if (v10Run.FactionStanding > 0)
            {
                metrics.Add(CreateRunMetric(
                    translations.FactionStanding,
                    GetFactionIconUri(v10Run.CityFaction, "factionflag"),
                    v10Run.FactionStanding,
                    durationSeconds,
                    translations.HourAbbreviation));
            }
        }

        return metrics;
    }

    private static DungeonRunMetricViewModel CreateRunMetric(
        string label,
        string? iconUri,
        double value,
        int durationSeconds,
        string hourAbbreviation)
    {
        var valuePerHour = durationSeconds <= 0 || value <= 0
            ? 0d
            : value / durationSeconds * 3600d;
        var showPerHour = valuePerHour > 0 && double.IsFinite(valuePerHour);
        return new DungeonRunMetricViewModel(
            label,
            iconUri,
            DungeonPanelViewModel.FormatMetric(value),
            showPerHour
                ? $"({DungeonPanelViewModel.FormatMetric(valuePerHour)} /{hourAbbreviation})"
                : string.Empty,
            showPerHour);
    }

    private static string? GetFactionIconUri(
        CurrentDungeonCityFaction cityFaction,
        string iconPrefix)
    {
        var factionName = cityFaction switch
        {
            CurrentDungeonCityFaction.Martlock => "martlock",
            CurrentDungeonCityFaction.Lymhurst => "lymhurst",
            CurrentDungeonCityFaction.FortSterling => "fortsterling",
            CurrentDungeonCityFaction.Bridgewatch => "bridgewatch",
            CurrentDungeonCityFaction.Thetford => "thetford",
            CurrentDungeonCityFaction.Caerleon => "caerleon",
            _ => string.Empty
        };
        return string.IsNullOrEmpty(factionName)
            ? null
            : $"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/{iconPrefix}_{factionName}.png";
    }

    private static (IReadOnlyList<DungeonLootGroupViewModel> ChestGroups, DungeonLootGroupViewModel OtherLootGroup)
        BuildLootGroups(
            DungeonSessionRunSnapshot run,
            CurrentDungeonRunRecord? v10Run,
            IReadOnlyList<DungeonLootItemViewModel> legacyLootItems,
            DashboardTranslations translations,
            Func<string, ItemCatalogEntry?> itemResolver,
            IImage? fallbackItemImage,
            LinuxItemImageService? imageService,
            CancellationToken cancellationToken,
            bool expandOtherByDefault,
            IReadOnlySet<(bool IsOtherLoot, long SourceObjectId)>? expandedLootGroups,
            Action<bool, long, bool>? expandedChanged)
    {
        var hideClosedChests = run.MapType == DungeonSessionMapType.AbyssalDepths
            || run.Mode == DungeonSessionMode.AbyssalDepths;
        var hasV10AttributedChestLoot = v10Run is not null
            && v10Run.Loot.Any(item => item.SourceType == CurrentDungeonLootSourceType.Chest);

        if (hasV10AttributedChestLoot && v10Run is not null)
        {
            var v10LootViewModels = v10Run.Loot
                .Select((loot, index) => (
                    Record: loot,
                    ViewModel: new DungeonLootItemViewModel(
                        new DungeonSessionLootItem(
                            loot.SourceObjectId != 0 ? loot.SourceObjectId : index + 1,
                            0,
                            loot.UniqueName,
                            loot.Quantity,
                            new DateTimeOffset(DateTime.SpecifyKind(loot.UtcDiscoveryTime, DateTimeKind.Utc)),
                            loot.EstimatedMarketValueInternal),
                        itemResolver(loot.UniqueName),
                        translations.CultureName,
                        fallbackItemImage,
                        imageService,
                        cancellationToken)))
                .ToArray();

            var lootedChestIds = v10LootViewModels
                .Where(item => item.Record.SourceType == CurrentDungeonLootSourceType.Chest)
                .Select(item => item.Record.SourceObjectId)
                .ToHashSet();

            var chestEvents = run.Events
                .Where(point => point.Type is DungeonSessionPointOfInterestType.Chest
                    or DungeonSessionPointOfInterestType.BookChest)
                .Where(point => !hideClosedChests
                    || point.Status == DungeonSessionPointOfInterestStatus.Open
                    || lootedChestIds.Contains(point.ObjectId))
                .ToList();

            var chestGroups = new List<DungeonLootGroupViewModel>();
            foreach (var chest in chestEvents)
            {
                var items = v10LootViewModels
                    .Where(item => item.Record.SourceType == CurrentDungeonLootSourceType.Chest
                        && item.Record.SourceObjectId == chest.ObjectId)
                    .Select(item => item.ViewModel)
                    .ToArray();
                var isOpened = chest.Status == DungeonSessionPointOfInterestStatus.Open || items.Length > 0;
                chestGroups.Add(new DungeonLootGroupViewModel(
                    chest.ObjectId,
                    isOpened ? chest.Rarity : DungeonSessionTreasureRarity.Unknown,
                    chest.Type,
                    chest.IsBossChest,
                    items,
                    translations,
                    expandedLootGroups?.Contains((false, chest.ObjectId)) == true,
                    isOtherLoot: false,
                    isOpened: isOpened,
                    expandedChanged: expandedChanged));
            }

            var knownChestIds = chestEvents.Select(chest => chest.ObjectId).ToHashSet();
            foreach (var unmappedGroup in v10LootViewModels
                .Where(item => item.Record.SourceType == CurrentDungeonLootSourceType.Chest
                    && !knownChestIds.Contains(item.Record.SourceObjectId))
                .GroupBy(item => item.Record.SourceObjectId))
            {
                var items = unmappedGroup.Select(item => item.ViewModel).ToArray();
                chestGroups.Add(new DungeonLootGroupViewModel(
                    unmappedGroup.Key,
                    DungeonSessionTreasureRarity.Unknown,
                    DungeonSessionPointOfInterestType.Chest,
                    false,
                    items,
                    translations,
                    expandedLootGroups?.Contains((false, unmappedGroup.Key)) == true,
                    isOtherLoot: false,
                    isOpened: true,
                    expandedChanged: expandedChanged));
            }

            var otherItems = v10LootViewModels
                .Where(item => item.Record.SourceType != CurrentDungeonLootSourceType.Chest)
                .Select(item => item.ViewModel)
                .ToArray();
            var otherExpanded = expandOtherByDefault
                || expandedLootGroups?.Contains((true, 0)) == true;
            return (
                chestGroups,
                DungeonLootGroupViewModel.CreateOtherLoot(
                    otherItems,
                    translations,
                    otherExpanded,
                    expandedChanged));
        }

        var legacyLootedChestIds = legacyLootItems
            .Where(item => item.Loot.SourceType == DungeonSessionLootSourceType.Chest
                && item.Loot.SourceObjectId > 0)
            .Select(item => item.Loot.SourceObjectId)
            .ToHashSet();
        var legacyChestEvents = run.Events
            .Where(point => point.Type is DungeonSessionPointOfInterestType.Chest
                or DungeonSessionPointOfInterestType.BookChest)
            .Where(point => !hideClosedChests
                || point.Status == DungeonSessionPointOfInterestStatus.Open
                || legacyLootedChestIds.Contains(point.ObjectId))
            .ToArray();
        var legacyChestGroups = new List<DungeonLootGroupViewModel>(legacyChestEvents.Length);
        var legacyKnownChestIds = new HashSet<long>();
        foreach (var chest in legacyChestEvents)
        {
            legacyKnownChestIds.Add(chest.ObjectId);
            var chestItems = legacyLootItems
                .Where(item => item.Loot.SourceObjectId == chest.ObjectId
                    && (item.Loot.SourceType == DungeonSessionLootSourceType.Chest
                        || item.Loot.SourceObjectId > 0))
                .ToArray();
            var isOpened = chest.Status == DungeonSessionPointOfInterestStatus.Open
                || chestItems.Length > 0;
            legacyChestGroups.Add(new DungeonLootGroupViewModel(
                chest.ObjectId,
                isOpened ? chest.Rarity : DungeonSessionTreasureRarity.Unknown,
                chest.Type,
                chest.IsBossChest,
                chestItems,
                translations,
                expandedLootGroups?.Contains((false, chest.ObjectId)) == true,
                isOtherLoot: false,
                isOpened: isOpened,
                expandedChanged: expandedChanged));
        }

        foreach (var unmappedGroup in legacyLootItems
            .Where(item => item.Loot.SourceType == DungeonSessionLootSourceType.Chest
                && item.Loot.SourceObjectId > 0
                && !legacyKnownChestIds.Contains(item.Loot.SourceObjectId))
            .GroupBy(item => item.Loot.SourceObjectId))
        {
            legacyKnownChestIds.Add(unmappedGroup.Key);
            var items = unmappedGroup.ToArray();
            legacyChestGroups.Add(new DungeonLootGroupViewModel(
                unmappedGroup.Key,
                DungeonSessionTreasureRarity.Unknown,
                DungeonSessionPointOfInterestType.Chest,
                false,
                items,
                translations,
                expandedLootGroups?.Contains((false, unmappedGroup.Key)) == true,
                isOtherLoot: false,
                isOpened: true,
                expandedChanged: expandedChanged));
        }

        var legacyOtherItems = legacyLootItems
            .Where(item => !(item.Loot.SourceObjectId > 0
                && (item.Loot.SourceType == DungeonSessionLootSourceType.Chest
                    || legacyKnownChestIds.Contains(item.Loot.SourceObjectId))))
            .ToArray();
        var legacyOtherExpanded = expandOtherByDefault
            || expandedLootGroups?.Contains((true, 0)) == true;
        return (
            legacyChestGroups,
            DungeonLootGroupViewModel.CreateOtherLoot(
                legacyOtherItems,
                translations,
                legacyOtherExpanded,
                expandedChanged));
    }

    private static IReadOnlyList<DungeonCombatEventViewModel> BuildCombatEvents(
        DungeonSessionRunSnapshot run,
        CurrentDungeonRunRecord? v10Run,
        DashboardTranslations translations)
    {
        if (v10Run?.CombatEvents is { Count: > 0 } v10Events)
        {
            return v10Events
                .Where(ev => ev.Status != CurrentDungeonKillStatus.Unknown)
                .Select(ev => new DungeonCombatEventViewModel(
                    ev.Status == CurrentDungeonKillStatus.OpponentDead
                        ? DungeonSessionKillStatus.OpponentDead
                        : DungeonSessionKillStatus.LocalPlayerDead,
                    ev.DiedName,
                    ev.KilledBy,
                    translations.KilledBy))
                .ToArray();
        }

        if (run.KillStatus == DungeonSessionKillStatus.Unknown
            || run.MapType == DungeonSessionMapType.Expedition
            || run.Mode == DungeonSessionMode.Expedition)
        {
            return [];
        }

        return
        [
            new DungeonCombatEventViewModel(
                run.KillStatus,
                run.DiedName,
                run.KilledBy,
                translations.KilledBy)
        ];
    }

    private static string TierColor(int tier) => tier switch
    {
        1 => "#8A8A8A",
        2 => "#A87545",
        3 => "#4CAF50",
        4 => "#3F7FD8",
        5 => "#C84040",
        6 => "#D9822B",
        7 => "#D8B637",
        8 => "#E6E6E6",
        _ => "#242C33"
    };

    private static string ModernLevelColor(int level) => level switch
    {
        0 => "#B1B0AE",
        1 => "#6BFF91",
        2 => "#4FF0FD",
        3 => "#B866FE",
        4 => "#F3DC59",
        _ => "#242C33"
    };

    private static string PerHour(
        double value,
        int seconds,
        string hourAbbreviation)
    {
        var perHour = seconds <= 0
            ? double.MaxValue
            : value / (seconds / 3600d);
        return $"{DungeonPanelViewModel.FormatMetric(perHour)}/{hourAbbreviation}";
    }

    private static DungeonPointOfInterestViewModel PointOfInterest(
        DungeonSessionPointOfInterest point,
        DashboardTranslations translations)
    {
        var isChest = point.Type is DungeonSessionPointOfInterestType.Chest
            or DungeonSessionPointOfInterestType.BookChest;
        var image = point.Type switch
        {
            DungeonSessionPointOfInterestType.CombatShrine =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/shrine_combat_buff.png",
            DungeonSessionPointOfInterestType.SilverShrine =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/shrine_silver.png",
            DungeonSessionPointOfInterestType.FameShrine =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/shrine_fame.png",
            _ when isChest
                && point.Status == DungeonSessionPointOfInterestStatus.Closed =>
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_locked.png",
            _ when isChest => point.Rarity switch
            {
                DungeonSessionTreasureRarity.Common =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/chest_close_standard.png",
                DungeonSessionTreasureRarity.Uncommon =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/chest_close_uncommon.png",
                DungeonSessionTreasureRarity.Rare =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/chest_close_rare.png",
                DungeonSessionTreasureRarity.Legendary =>
                    "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/chest_close_legendary.png",
                _ => "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/chest_locked.png"
            },
            _ => null
        };
        var toolTip = point.Type switch
        {
            DungeonSessionPointOfInterestType.CombatShrine =>
                translations.CombatBuff,
            DungeonSessionPointOfInterestType.SilverShrine =>
                translations.SilverShrine,
            DungeonSessionPointOfInterestType.FameShrine =>
                translations.FameShrine,
            _ when isChest
                && point.Status == DungeonSessionPointOfInterestStatus.Closed =>
                translations.LockedChest,
            _ when isChest => point.Rarity switch
            {
                DungeonSessionTreasureRarity.Common => translations.Standard,
                DungeonSessionTreasureRarity.Uncommon => translations.Uncommon,
                DungeonSessionTreasureRarity.Rare => translations.Rare,
                DungeonSessionTreasureRarity.Legendary => translations.Legendary,
                _ => translations.UnknownChest
            },
            _ => string.Empty
        };
        return new DungeonPointOfInterestViewModel(
            image,
            toolTip,
            point.IsBossChest
                ? "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/boss.png"
                : null,
            translations.BossChest,
            point.Type == DungeonSessionPointOfInterestType.BookChest
                ? "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/book.png"
                : null,
            translations.BookChest);
    }

    private static IBrush Gradient(string first, string second)
    {
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse(first), 0),
                new GradientStop(Color.Parse(second), 1)
            ]
        };
    }

    private static (string First, string Second) ModeColors(
        DungeonSessionMode mode)
    {
        return mode switch
        {
            DungeonSessionMode.Solo => ("#37D266", "#1F8A41"),
            DungeonSessionMode.Standard => ("#09A9F6", "#0E6FA2"),
            DungeonSessionMode.Avalon => ("#FFFAEB", "#EDDAA7"),
            DungeonSessionMode.HellGate => ("#EF1527", "#9C1C26"),
            DungeonSessionMode.Corrupted => ("#FF662E", "#E24E18"),
            DungeonSessionMode.Expedition => ("#B857DB", "#8329A3"),
            DungeonSessionMode.Mists or DungeonSessionMode.MistsDungeon =>
                ("#7657DB", "#5331C4"),
            DungeonSessionMode.AbyssalDepths => ("#D95A37", "#B53B1A"),
            _ => ("#323B43", "#323B43")
        };
    }

    private static string ModeName(
        DungeonSessionMode mode,
        DashboardTranslations translations)
    {
        return mode switch
        {
            DungeonSessionMode.Solo => translations.Solo,
            DungeonSessionMode.Standard => translations.StandardDungeon,
            DungeonSessionMode.Avalon => translations.Avalon,
            DungeonSessionMode.HellGate => translations.Hellgate,
            DungeonSessionMode.Corrupted => translations.Corrupted,
            DungeonSessionMode.Expedition => translations.Expedition,
            DungeonSessionMode.Mists => translations.Mists,
            DungeonSessionMode.MistsDungeon => translations.MistsDungeon,
            DungeonSessionMode.AbyssalDepths => translations.AbyssalDepths,
            _ => translations.Unknown
        };
    }

    private static string FactionBanner(DungeonSessionFaction faction)
    {
        var file = faction switch
        {
            DungeonSessionFaction.Heretic => "faction_heretic_banner.png",
            DungeonSessionFaction.Undead => "faction_undead_banner.png",
            DungeonSessionFaction.Keeper => "faction_keeper_banner.png",
            DungeonSessionFaction.Morgana => "faction_morgana_banner.png",
            DungeonSessionFaction.Avalon => "faction_avalon_banner.png",
            DungeonSessionFaction.HellGate => "hellgate_banner.png",
            DungeonSessionFaction.Corrupted => "corrupted_banner.png",
            DungeonSessionFaction.Mists => "mists_banner.png",
            DungeonSessionFaction.MistsDungeon => "mists_dungeon_banner.png",
            DungeonSessionFaction.AbyssalDepths => "abyssal_depths_banner.png",
            _ => "faction_unknown_banner.png"
        };
        return $"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/{file}";
    }

    private static string ClusterIcon(DungeonSessionClusterType clusterType)
    {
        var file = clusterType switch
        {
            DungeonSessionClusterType.SafeArea => "map_blue_icon.png",
            DungeonSessionClusterType.Yellow => "map_yellow_icon.png",
            DungeonSessionClusterType.Red => "map_red_icon.png",
            DungeonSessionClusterType.Black => "map_black_icon.png",
            _ => "map_white_icon.png"
        };
        return $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{file}";
    }

    private static string LevelText(int level)
    {
        return level is >= 0 and <= 4 ? $".{level}" : ".?";
    }

    private static string RarityName(int level)
    {
        return level switch
        {
            1 => "uncommon",
            2 => "rare",
            3 => "epic",
            4 => "legendary",
            _ => "common"
        };
    }

    private static string LevelColor(int level)
    {
        return level switch
        {
            0 => "#CBD4DC",
            1 => "#6BFF91",
            2 => "#4FF0FD",
            3 => "#B866FE",
            4 => "#F3DC59",
            _ => "#677683"
        };
    }
}

internal sealed class DungeonPanelViewModel : INotifyPropertyChanged
{
    private static readonly DateTimeOffset FixtureNow =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly IBrush TrackingActiveBrush =
        new ImmutableSolidColorBrush(Color.Parse("#3AA6E8"));
    private static readonly IBrush TrackingInactiveBrush =
        new ImmutableSolidColorBrush(Color.Parse("#8C99A6"));
    private readonly Services.DungeonFeatureAdapter _feature;
    private readonly string? _fixtureMode;
    private readonly DateTimeOffset _fixtureNow;
    private readonly Func<string, string> _mapNameResolver;
    private readonly Func<string, ItemCatalogEntry?> _itemResolver;
    private readonly IImage? _fallbackItemImage;
    private readonly LinuxItemImageService? _itemImageService;
    private readonly CancellationToken _cancellationToken;
    private readonly Action<bool>? _onTrackingActiveChanged;
    private readonly Func<DateTimeOffset> _nowProvider;
    private readonly HashSet<DungeonRunIdentity> _expandedLootRuns = [];
    private readonly HashSet<DungeonRunIdentity> _expandedChestRuns = [];
    private readonly HashSet<DungeonRunIdentity> _expandedCombatEventRuns = [];
    private readonly Dictionary<DungeonRunIdentity, HashSet<(bool IsOtherLoot, long SourceObjectId)>> _expandedLootGroups = [];
    private readonly HashSet<string> _selectedV10Hashes = new(StringComparer.Ordinal);
    private Dictionary<DungeonRunIdentity, string> _v10OnlyHashesByIdentity = [];
    private readonly CurrentDungeonSessionHost _v10Host = new();
    private readonly Func<TrackingDashboardDungeonEvent, CurrentDungeonCaptureZoneResolution?> _v10ClusterResolver;
    private readonly Func<int, string> _v10UniqueItemNameResolver;
    private CurrentDungeonCaptureAdapter _v10CaptureAdapter;
    private CurrentDungeonSessionLifecycle? _v10Lifecycle;
    private bool _hasV10LiveRuns;
    private DungeonAnalyticsViewModel _v10Analytics = DungeonAnalyticsViewModel.Empty;
    private DungeonSessionSnapshot? _fixtureSession;
    private DungeonFeatureProjection _projection;
    private DungeonFilterOption<DungeonStatisticsTimeRange> _selectedTime;
    private DungeonFilterOption<DungeonSessionMode> _selectedMode;
    private IReadOnlyList<DungeonMetricRowViewModel> _metrics = [];
    private IReadOnlyList<DungeonStatisticCountViewModel> _typeCounts = [];
    private IReadOnlyList<DungeonStatisticCountViewModel> _chestCounts = [];
    private IReadOnlyList<DungeonStatisticCountViewModel> _bookChestCounts = [];
    private IReadOnlyList<DungeonStatisticCountViewModel> _fightCounts = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _historyRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _randomDungeonRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _hellGateRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _corruptedRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _expeditionRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _mistsRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _mistsDungeonRuns = [];
    private IReadOnlyList<DungeonHistoryRunViewModel> _abyssalDepthsRuns = [];
    private double _splitterPosition;
    private string? _actionError;

    public DungeonPanelViewModel(
        Services.DungeonFeatureAdapter feature,
        DashboardTranslations translations,
        string? fixtureMode,
        DateTimeOffset? fixtureNow = null,
        Func<string, string>? mapNameResolver = null,
        Func<string, ItemCatalogEntry?>? itemResolver = null,
        IImage? fallbackItemImage = null,
        LinuxItemImageService? itemImageService = null,
        CancellationToken cancellationToken = default,
        Func<TrackingDashboardDungeonEvent, CurrentDungeonCaptureZoneResolution?>? v10ClusterResolver = null,
        MobCatalog? v10MobCatalog = null,
        MistsCatalog? v10MistsCatalog = null,
        Func<int, string>? v10UniqueItemNameResolver = null,
        Func<int>? getPartySize = null,
        Action<bool>? onTrackingActiveChanged = null,
        Func<DateTimeOffset>? nowProvider = null)
    {
        _feature = feature ?? throw new ArgumentNullException(nameof(feature));
        Translations = translations
            ?? throw new ArgumentNullException(nameof(translations));
        _fixtureMode = NormalizeFixture(fixtureMode);
        _fixtureNow = fixtureNow ?? FixtureNow;
        _nowProvider = nowProvider ?? (() => DateTimeOffset.UtcNow);
        _mapNameResolver = mapNameResolver
            ?? (index => string.IsNullOrWhiteSpace(index)
                ? Translations.Unknown
                : index);
        _itemResolver = itemResolver ?? (_ => null);
        _fallbackItemImage = fallbackItemImage;
        _itemImageService = itemImageService;
        _cancellationToken = cancellationToken;
        _onTrackingActiveChanged = onTrackingActiveChanged;
        _v10ClusterResolver = v10ClusterResolver ?? DefaultResolveV10Cluster;
        _v10UniqueItemNameResolver = v10UniqueItemNameResolver ?? (idx => $"ITEM_{idx}");
        _v10CaptureAdapter = new CurrentDungeonCaptureAdapter(
            _v10Host,
            _v10ClusterResolver,
            v10MobCatalog ?? MobCatalog.Empty,
            v10MistsCatalog,
            getPartySize: getPartySize,
            resolveUniqueItemName: _v10UniqueItemNameResolver);
        _fixtureSession = CreateFixtureSession(_fixtureMode, _fixtureNow);
        _projection = _fixtureSession is null
            ? _feature.Current
            : DungeonFeatureProjection.Create(
                _fixtureSession,
                DungeonFeatureFilter.Default,
                null,
                _fixtureNow);
        _splitterPosition = _feature.PresentationSettings.GridSplitterPosition;

        TimeOptions =
        [
            new(Translations.TodayTitle, DungeonStatisticsTimeRange.Today),
            new(Translations.Last7Days, DungeonStatisticsTimeRange.Last7Days),
            new(Translations.Last30Days, DungeonStatisticsTimeRange.Last30Days),
            new(Translations.Last365Days, DungeonStatisticsTimeRange.Last365Days),
            new(Translations.Total, DungeonStatisticsTimeRange.Total)
        ];
        ModeOptions =
        [
            new(Translations.TotalOverview, DungeonSessionMode.Unknown),
            new(Translations.SoloDungeon, DungeonSessionMode.Solo),
            new(Translations.StandardDungeon, DungeonSessionMode.Standard),
            new(Translations.AvalonianDungeon, DungeonSessionMode.Avalon),
            new(Translations.Corrupted, DungeonSessionMode.Corrupted),
            new(Translations.Hellgate, DungeonSessionMode.HellGate),
            new(Translations.HceExpedition, DungeonSessionMode.Expedition),
            new(Translations.Mists, DungeonSessionMode.Mists),
            new(Translations.MistsDungeon, DungeonSessionMode.MistsDungeon),
            new(Translations.AbyssalDepths, DungeonSessionMode.AbyssalDepths)
        ];
        _selectedTime = TimeOptions[^1];
        _selectedMode = ModeOptions[0];

        TierFilters = new[] { -1 }
            .Concat(Enumerable.Range(1, 8))
            .Select(value => new DungeonFilterToggleOption(
                value < 0 ? "T?" : $"T{value}",
                value,
                true,
                null,
                value < 0 ? Translations.Unknown : $"T{value}",
                ApplyFilter))
            .ToArray();
        LevelFilters = Enumerable.Range(-1, 6)
            .Select(value => new DungeonFilterToggleOption(
                value < 0 ? "?" : $".{value}",
                value,
                true,
                value < 0
                    ? null
                    : $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/gem_level{value}.png",
                value < 0 ? Translations.Unknown : $".{value}",
                ApplyFilter))
            .ToArray();

        ResetTimerCommand = new DelegateCommand(ResetTimer);
        ToggleSoundCommand = new DelegateCommand(ToggleSound);
        ToggleDungeonTrackingCommand = new DelegateCommand(ToggleDungeonTracking);
        ApplyInitialFixtureFilter();
        ApplyInitialFixturePresentation();
        Rebuild();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public DashboardTranslations Translations { get; }
    public IReadOnlyList<DungeonFilterOption<DungeonStatisticsTimeRange>>
        TimeOptions { get; }
    public IReadOnlyList<DungeonFilterOption<DungeonSessionMode>> ModeOptions
    { get; }
    public IReadOnlyList<DungeonFilterToggleOption> TierFilters { get; }
    public IReadOnlyList<DungeonFilterToggleOption> LevelFilters { get; }
    public ICommand ResetTimerCommand { get; }
    public ICommand ToggleSoundCommand { get; }
    public ICommand ToggleDungeonTrackingCommand { get; }
    public bool IsDungeonTrackingActive =>
        _v10Host.IsTrackingActive && _feature.IsTrackingActive;
    public string TrackingToggleIcon =>
        IsDungeonTrackingActive ? "\uF205" : "\uF204";
    public IBrush TrackingToggleIconBrush =>
        IsDungeonTrackingActive ? TrackingActiveBrush : TrackingInactiveBrush;
    public string TrackingToggleText => IsDungeonTrackingActive
        ? Translations.TrackingIsActive
        : Translations.TrackingIsNotActive;
    public int V10TrackedRunsCount => _v10Host.GetRunsSnapshot().Count;
    public DungeonAnalyticsViewModel V10Analytics => _v10Analytics;
    public IReadOnlyList<DungeonMetricRowViewModel> Metrics => _metrics;
    public IReadOnlyList<DungeonStatisticCountViewModel> TypeCounts =>
        _typeCounts;
    public IReadOnlyList<DungeonStatisticCountViewModel> ChestCounts =>
        _chestCounts;
    public IReadOnlyList<DungeonStatisticCountViewModel> BookChestCounts =>
        _bookChestCounts;
    public IReadOnlyList<DungeonStatisticCountViewModel> FightCounts =>
        _fightCounts;
    public IReadOnlyList<DungeonHistoryRunViewModel> DungeonHistoryRuns =>
        _historyRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> RandomDungeonRuns =>
        _randomDungeonRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> HellGateRuns =>
        _hellGateRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> CorruptedRuns =>
        _corruptedRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> ExpeditionRuns =>
        _expeditionRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> MistsRuns =>
        _mistsRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> MistsDungeonRuns =>
        _mistsDungeonRuns;
    public IReadOnlyList<DungeonHistoryRunViewModel> AbyssalDepthsRuns =>
        _abyssalDepthsRuns;
    public bool IsFixture => _fixtureMode is not null;
    public bool HasError => !string.IsNullOrWhiteSpace(StatusMessage);
    public string StatusMessage => _actionError ?? FixtureStatusMessage();
    public string StatisticsTitle => ModeTitle(SelectedMode.Value);
    public string EnteredText => _projection.Statistics.Entered.ToString("N0");
    public bool ShowTypeCounts => SelectedMode.Value is
        DungeonSessionMode.Solo or DungeonSessionMode.Standard
            or DungeonSessionMode.Avalon or DungeonSessionMode.Mists;
    public bool ShowChestCounts => SelectedMode.Value is
        DungeonSessionMode.Solo or DungeonSessionMode.Standard
            or DungeonSessionMode.Avalon or DungeonSessionMode.Corrupted
            or DungeonSessionMode.HellGate
            or DungeonSessionMode.AbyssalDepths;
    public bool ShowBookChestCounts => SelectedMode.Value is
        DungeonSessionMode.Solo or DungeonSessionMode.Standard
            or DungeonSessionMode.Avalon or DungeonSessionMode.Corrupted
            or DungeonSessionMode.HellGate;
    public bool ShowFightCounts => SelectedMode.Value is
        DungeonSessionMode.HellGate or DungeonSessionMode.AbyssalDepths;
    public bool IsTimerVisible => TimerState.IsVisible;
    public bool IsTimerSafe => TimerState.IsDungeonClosed;
    public bool IsTimerRunning => !TimerState.IsDungeonClosed;
    public string TimerText => TimerState.TimerText;
    public bool IsSoundActive =>
        _feature.PresentationSettings.IsDungeonClosedSoundActive;
    public bool CanDeleteSelected =>
        _projection.SelectedRuns.Count > 0 || _selectedV10Hashes.Count > 0;
    public string MostValuableLootName =>
        _projection.Statistics.MostValuableLoot?.UniqueName ?? string.Empty;
    public string MostValuableLootValue =>
        _projection.Statistics.MostValuableLoot is { } loot
            ? loot.EstimatedMarketValue.ToString("N0")
            : string.Empty;

    public DungeonFilterOption<DungeonStatisticsTimeRange> SelectedTime
    {
        get => _selectedTime;
        set
        {
            if (value is null || ReferenceEquals(_selectedTime, value))
            {
                return;
            }

            _selectedTime = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public DungeonFilterOption<DungeonSessionMode> SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (value is null || ReferenceEquals(_selectedMode, value))
            {
                return;
            }

            _selectedMode = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public double SplitterPosition
    {
        get => _splitterPosition;
        set
        {
            if (!double.IsFinite(value)
                || value <= 0
                || Math.Abs(_splitterPosition - value) < 0.5)
            {
                return;
            }

            var result = _feature.UpdatePresentationSettings(
                new Services.DungeonPresentationSettings(
                    IsSoundActive,
                    value));
            if (!result.IsPersisted)
            {
                _actionError = Translations.DungeonSettingsSaveFailed;
                RaiseStatus();
                return;
            }

            _splitterPosition = result.Settings.GridSplitterPosition;
            _actionError = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SplitterGridLength));
            RaiseStatus();
        }
    }

    public GridLength SplitterGridLength
    {
        get => new(SplitterPosition, GridUnitType.Pixel);
        set
        {
            if (value.GridUnitType != GridUnitType.Pixel)
            {
                return;
            }

            SplitterPosition = value.Value;
        }
    }

    public void Refresh()
    {
        if (_fixtureSession is null)
        {
            _projection = _feature.Current;
        }

        Rebuild();
    }

    internal bool HasV10Lifecycle => _v10Lifecycle is not null;
    internal CurrentDungeonSessionLifecycle? V10Lifecycle => _v10Lifecycle;

    public async Task<CurrentDungeonLoadResult?> InitializeV10StoreAsync(
        string storeFilePath,
        DateTime? retentionUtcNow = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storeFilePath))
        {
            return null;
        }

        var normalizedPath = Path.GetFullPath(storeFilePath);
        if (_v10Lifecycle is { } existing)
        {
            if (string.Equals(existing.Store.FilePath, normalizedPath, StringComparison.Ordinal))
            {
                return null;
            }

            if (!existing.IsStopped)
            {
                await existing.SaveAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var lifecycle = new CurrentDungeonSessionLifecycle(
            new CurrentDungeonStore(normalizedPath),
            _v10Host);
        var loaded = await lifecycle.StartupLoadAsync(
                retentionUtcNow ?? DateTime.UtcNow,
                cancellationToken)
            .ConfigureAwait(false);
        _v10Lifecycle = lifecycle;
        _hasV10LiveRuns = _v10Host.GetRunsSnapshot().Count > 0;

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            Rebuild();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(Rebuild);
        }

        return loaded;
    }

    public async Task<bool> SaveV10StoreAsync(CancellationToken cancellationToken = default)
    {
        if (_v10Lifecycle is not { } lifecycle)
        {
            return true;
        }

        return await lifecycle.SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> StopV10StoreAsync(CancellationToken cancellationToken = default)
    {
        if (_v10Lifecycle is not { } lifecycle)
        {
            return true;
        }

        return await lifecycle.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private bool _isHostVisible = true;
    private bool _rebuildPending;
    private int _v10SavePending;
    private bool _lastTimerVisible;
    private string _lastTimerValue = string.Empty;

    internal bool IsHostVisible
    {
        get => _isHostVisible;
        set
        {
            if (_isHostVisible == value)
            {
                return;
            }

            _isHostVisible = value;
            if (value && _rebuildPending)
            {
                _rebuildPending = false;
                Rebuild();
            }
        }
    }

    public CurrentDungeonCaptureReplayResult ApplyCaptureSnapshot(
        TrackingPacketSnapshot? snapshot)
    {
        var result = _v10CaptureAdapter.Apply(snapshot);
        if (result.ProcessedDashboardDungeonEventCount > 0
            || result.ProcessedDungeonEventCount > 0
            || result.ProcessedSessionValueCount > 0)
        {
            _hasV10LiveRuns = _v10Host.GetRunsSnapshot().Count > 0;
            if (_v10Lifecycle is { IsQuiesced: false } lifecycle)
            {
                ScheduleV10Save(lifecycle);
            }

            if (_isHostVisible)
            {
                _rebuildPending = false;
                Rebuild();
            }
            else
            {
                _rebuildPending = true;
            }
        }

        return result;
    }

    private void ScheduleV10Save(CurrentDungeonSessionLifecycle lifecycle)
    {
        if (Interlocked.Exchange(ref _v10SavePending, 1) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), _cancellationToken).ConfigureAwait(false);
                await lifecycle.SaveAsync(_cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Deferred dungeon save failed: {ex}");
            }
            finally
            {
                Interlocked.Exchange(ref _v10SavePending, 0);
            }
        }, _cancellationToken);
    }

    public void SetV10Catalogs(MobCatalog mobCatalog, MistsCatalog? mistsCatalog)
    {
        _v10CaptureAdapter.SetCatalogs(mobCatalog, mistsCatalog);
    }

    public void SyncTrackingActive(bool isTrackingActive)
    {
        if (IsDungeonTrackingActive == isTrackingActive)
        {
            return;
        }

        ApplyTrackingActive(isTrackingActive, notifyParent: false);
    }

    private void ToggleDungeonTracking()
    {
        ApplyTrackingActive(!IsDungeonTrackingActive, notifyParent: true);
    }

    private void ApplyTrackingActive(bool nextActive, bool notifyParent)
    {
        var now = DateTimeOffset.UtcNow;
        if (_fixtureSession is null)
        {
            _projection = _feature.SetTrackingActive(nextActive, now);
        }

        if (_v10Lifecycle is { IsQuiesced: false } lifecycle)
        {
            lifecycle.ApplyTrackingStateAsync(nextActive, now.UtcDateTime, _cancellationToken)
                .GetAwaiter()
                .GetResult();
        }
        else
        {
            _v10Host.ApplyTrackingState(nextActive, now.UtcDateTime);
        }

        if (notifyParent)
        {
            _onTrackingActiveChanged?.Invoke(nextActive);
        }

        RaiseTrackingToggleProperties();
        OnPropertyChanged(nameof(V10TrackedRunsCount));
        Rebuild();
    }

    private void RaiseTrackingToggleProperties()
    {
        OnPropertyChanged(nameof(IsDungeonTrackingActive));
        OnPropertyChanged(nameof(TrackingToggleIcon));
        OnPropertyChanged(nameof(TrackingToggleIconBrush));
        OnPropertyChanged(nameof(TrackingToggleText));
    }

    public void RefreshTimer()
    {
        var visible = IsTimerVisible;
        var value = TimerText;
        if (visible == _lastTimerVisible && string.Equals(value, _lastTimerValue, StringComparison.Ordinal))
        {
            return;
        }

        _lastTimerVisible = visible;
        _lastTimerValue = value;
        RaiseTimer();
    }

    public void DeleteConfirmed(DungeonRunDeleteScope scope)
    {
        if (_fixtureSession is not null)
        {
            return;
        }

        var v10RunsBeforeDelete = _v10Host.GetRunsSnapshot();
        var selectedRunsBeforeDelete = scope == DungeonRunDeleteScope.Selected
            ? _projection.Session.Runs
                .Where(run => _projection.SelectedRuns.Contains(DungeonRunIdentity.From(run)))
                .ToArray()
            : [];

        var result = _feature.Delete(scope);
        _projection = _feature.Current;

        var v10Changed = false;
        switch (scope)
        {
            case DungeonRunDeleteScope.All:
                if (v10RunsBeforeDelete.Count > 0)
                {
                    _v10Host.ResetAll();
                    v10Changed = true;
                }
                break;
            case DungeonRunDeleteScope.Today:
                v10Changed = _v10Host.ResetByDateAscending(DateTime.UtcNow.Date) > 0;
                break;
            case DungeonRunDeleteScope.CompletedWithZeroFame:
                v10Changed = _v10Host.DeleteZeroFameCompleted() > 0;
                break;
            case DungeonRunDeleteScope.Selected:
                var hashesToRemove = selectedRunsBeforeDelete
                    .Select(run => FindMatchingV10Run(run, v10RunsBeforeDelete)?.DungeonHash)
                    .Concat(_selectedV10Hashes)
                    .Where(hash => !string.IsNullOrWhiteSpace(hash))
                    .Cast<string>()
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                _selectedV10Hashes.Clear();
                if (hashesToRemove.Length > 0)
                {
                    v10Changed = _v10Host.RemoveByHashes(hashesToRemove) > 0;
                }
                break;
        }

        if (v10Changed)
        {
            var remainingV10 = _v10Host.GetRunsSnapshot();
            _hasV10LiveRuns = remainingV10.Count > 0;
            _selectedV10Hashes.IntersectWith(remainingV10.Select(run => run.DungeonHash));
            if (_v10Lifecycle is { IsQuiesced: false } lifecycle)
            {
                ScheduleV10Save(lifecycle);
            }
        }

        _actionError = result.IsPersisted
            ? null
            : Translations.DungeonHistorySaveFailed;
        Rebuild();
    }

    private DungeonCloseTimerState TimerState => _fixtureMode switch
    {
        "timer-running" => new DungeonCloseTimerState(
            true,
            true,
            false,
            _fixtureNow.AddSeconds(42),
            TimeSpan.FromSeconds(42)),
        "timer-safe" => new DungeonCloseTimerState(
            true,
            false,
            true,
            _fixtureNow,
            TimeSpan.Zero),
        "active" => new DungeonCloseTimerState(
            true,
            true,
            false,
            _fixtureNow.AddSeconds(74),
            TimeSpan.FromSeconds(74)),
        _ => _feature.CloseTimer
    };

    private void ToggleSound()
    {
        var result = _feature.UpdatePresentationSettings(
            new Services.DungeonPresentationSettings(
                !IsSoundActive,
                SplitterPosition));
        _actionError = result.IsPersisted
            ? null
            : Translations.DungeonSettingsSaveFailed;
        OnPropertyChanged(nameof(IsSoundActive));
        RaiseStatus();
    }

    private void ResetTimer()
    {
        if (_fixtureMode is null)
        {
            _feature.ResetCloseTimer();
        }

        RaiseTimer();
    }

    private void ApplyInitialFixtureFilter()
    {
        if (!string.Equals(
                _fixtureMode,
                "filtered",
                StringComparison.Ordinal))
        {
            return;
        }

        _selectedTime = TimeOptions[0];
        _selectedMode = ModeOptions.First(option =>
            option.Value == DungeonSessionMode.HellGate);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var filter = new DungeonFeatureFilter(
            SelectedTime.Value,
            SelectedMode.Value,
            TierFilters.Where(option => option.IsSelected)
                .Select(option => option.Value)
                .ToHashSet(),
            LevelFilters.Where(option => option.IsSelected)
                .Select(option => option.Value)
                .ToHashSet());
        _projection = _fixtureSession is null
            ? _feature.SetFilter(filter, CurrentNow())
            : DungeonFeatureProjection.Create(
                _fixtureSession,
                filter,
                _projection.SelectedRuns,
                _fixtureNow);
        Rebuild();
    }

    private DateTimeOffset CurrentNow() =>
        _fixtureSession is not null ? _fixtureNow : _nowProvider();

    private void Rebuild()
    {
        var now = CurrentNow();
        var stats = _projection.Statistics;
        _metrics =
        [
            Metric("Resources/fame.png", stats.Values.Fame,
                stats.FamePerHour, stats.FameAverage),
            Metric("Resources/respec.png", stats.Values.ReSpec,
                stats.ReSpecPerHour, stats.ReSpecAverage),
            Metric("Resources/might.png", stats.Values.Might,
                stats.MightPerHour, stats.MightAverage),
            Metric("Resources/favor.png", stats.Values.Favor,
                stats.FavorPerHour, stats.FavorAverage),
            Metric("Resources/silver.png", stats.Values.Silver,
                stats.SilverPerHour, stats.SilverAverage),
            Metric("Assets/bag.png", stats.LootInSilver,
                stats.LootInSilverPerHour, stats.LootInSilverAverage)
        ];
        _typeCounts = CreateTypeCounts(stats);
        _chestCounts = CreateChestCounts(stats, false);
        _bookChestCounts = CreateChestCounts(stats, true);
        _fightCounts =
        [
            Count("skull.png", stats.Fights, Translations.Fights),
            Count("skull_green.png", stats.Kills, Translations.Kills),
            Count("skull_red.png", stats.Deaths, Translations.Deaths)
        ];
        var v10Runs = _hasV10LiveRuns
            ? _v10Host.GetRunsSnapshot()
            : [];
        _selectedV10Hashes.IntersectWith(v10Runs.Select(run => run.DungeonHash));

        var unifiedEntries = BuildUnifiedDungeonEntries(v10Runs);
        _v10OnlyHashesByIdentity = unifiedEntries
            .Where(entry => entry.IsV10Only && entry.MatchedV10Run is not null)
            .GroupBy(entry => DungeonRunIdentity.From(entry.LegacyRun))
            .ToDictionary(
                group => group.Key,
                group => group.First().MatchedV10Run!.DungeonHash);

        var entryByV10Record = new Dictionary<CurrentDungeonRunRecord, UnifiedDungeonEntry>(
            unifiedEntries.Count,
            ReferenceEqualityComparer.Instance);
        var sourceRuns = new List<CurrentDungeonRunRecord>(unifiedEntries.Count);
        foreach (var entry in unifiedEntries)
        {
            entryByV10Record[entry.UnifiedV10Run] = entry;
            sourceRuns.Add(entry.UnifiedV10Run);
        }

        var periods = FilterUnifiedV10Periods(sourceRuns, now.UtcDateTime);
        RebuildV10Analytics(periods);

        _historyRuns = periods.Current
            .Select(record => entryByV10Record[record])
            .Where(entry => IsSupportedHistoryRun(entry.LegacyRun))
            .Select(entry =>
            {
                var run = entry.LegacyRun;
                var identity = DungeonRunIdentity.From(run);
                _expandedLootGroups.TryGetValue(identity, out var expandedGroups);
                var isSelected = entry.IsV10Only
                    ? entry.MatchedV10Run is not null
                      && _selectedV10Hashes.Contains(entry.MatchedV10Run.DungeonHash)
                    : _projection.SelectedRuns.Contains(identity);
                return new DungeonHistoryRunViewModel(
                    run,
                    Translations,
                    _mapNameResolver,
                    _itemResolver,
                    _fallbackItemImage,
                    _itemImageService,
                    _cancellationToken,
                    isSelected,
                    _expandedLootRuns.Contains(identity),
                    SetRunSelected,
                    SetLootVisibility,
                    entry.MatchedV10Run,
                    _expandedChestRuns.Contains(identity),
                    _expandedCombatEventRuns.Contains(identity),
                    expandedGroups,
                    SetAdditionalChestsVisibility,
                    SetAdditionalCombatEventsVisibility,
                    SetLootGroupExpanded);
            })
            .ToArray();
        _randomDungeonRuns = _historyRuns
            .Where(run => run.IsRandomDungeon)
            .ToArray();
        _hellGateRuns = _historyRuns
            .Where(run => run.IsHellGate)
            .ToArray();
        _corruptedRuns = _historyRuns
            .Where(run => run.IsCorrupted)
            .ToArray();
        _expeditionRuns = _historyRuns
            .Where(run => run.IsExpedition)
            .ToArray();
        _mistsRuns = _historyRuns
            .Where(run => run.IsMists)
            .ToArray();
        _mistsDungeonRuns = _historyRuns
            .Where(run => run.IsMistsDungeon)
            .ToArray();
        _abyssalDepthsRuns = _historyRuns
            .Where(run => run.IsAbyssalDepths)
            .ToArray();
        OnPropertyChanged(nameof(Metrics));
        OnPropertyChanged(nameof(TypeCounts));
        OnPropertyChanged(nameof(ChestCounts));
        OnPropertyChanged(nameof(BookChestCounts));
        OnPropertyChanged(nameof(FightCounts));
        OnPropertyChanged(nameof(DungeonHistoryRuns));
        OnPropertyChanged(nameof(RandomDungeonRuns));
        OnPropertyChanged(nameof(HellGateRuns));
        OnPropertyChanged(nameof(CorruptedRuns));
        OnPropertyChanged(nameof(ExpeditionRuns));
        OnPropertyChanged(nameof(MistsRuns));
        OnPropertyChanged(nameof(MistsDungeonRuns));
        OnPropertyChanged(nameof(AbyssalDepthsRuns));
        OnPropertyChanged(nameof(StatisticsTitle));
        OnPropertyChanged(nameof(EnteredText));
        OnPropertyChanged(nameof(ShowTypeCounts));
        OnPropertyChanged(nameof(ShowChestCounts));
        OnPropertyChanged(nameof(ShowBookChestCounts));
        OnPropertyChanged(nameof(ShowFightCounts));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(MostValuableLootName));
        OnPropertyChanged(nameof(MostValuableLootValue));
        OnPropertyChanged(nameof(V10Analytics));
        OnPropertyChanged(nameof(V10TrackedRunsCount));
        RaiseTrackingToggleProperties();
        RaiseTimer();
        RaiseStatus();
    }

    private CurrentDungeonFilteredPeriods FilterUnifiedV10Periods(
        IReadOnlyList<CurrentDungeonRunRecord> sourceRuns,
        DateTime utcNow)
    {
        var mode = MapModeToV10(SelectedMode.Value);
        var selectedTiers = TierFilters
            .Where(t => t.IsSelected)
            .Select(t => MapTierToV10(t.Value))
            .ToHashSet();
        var selectedLevels = LevelFilters
            .Where(l => l.IsSelected)
            .Select(l => l.Value)
            .ToHashSet();

        if (SelectedTime.Value is DungeonStatisticsTimeRange.Total
            or DungeonStatisticsTimeRange.Unknown)
        {
            var effectiveEnd = utcNow;
            foreach (var run in sourceRuns)
            {
                var entered = run.EnterDungeonFirstTimeUtc.Kind == DateTimeKind.Utc
                    ? run.EnterDungeonFirstTimeUtc
                    : DateTime.SpecifyKind(run.EnterDungeonFirstTimeUtc, DateTimeKind.Utc);
                if (entered > effectiveEnd)
                {
                    effectiveEnd = entered;
                }
            }

            var allPeriods = CurrentDungeonProjection.FilterPeriods(
                sourceRuns,
                mode,
                selectedTiers,
                selectedLevels,
                TimeSpan.FromDays(36500),
                effectiveEnd);
            return new CurrentDungeonFilteredPeriods(allPeriods.Current, []);
        }

        var rangeDuration = SelectedTime.Value switch
        {
            DungeonStatisticsTimeRange.Today => TimeSpan.FromDays(1),
            DungeonStatisticsTimeRange.Last7Days => TimeSpan.FromDays(7),
            DungeonStatisticsTimeRange.Last30Days => TimeSpan.FromDays(30),
            DungeonStatisticsTimeRange.Last365Days => TimeSpan.FromDays(365),
            _ => TimeSpan.FromDays(3650)
        };

        return CurrentDungeonProjection.FilterPeriods(
            sourceRuns,
            mode,
            selectedTiers,
            selectedLevels,
            rangeDuration,
            utcNow);
    }

    private void RebuildV10Analytics(CurrentDungeonFilteredPeriods periods)
    {
        var analytics = CurrentDungeonProjection.ComputeAnalytics(
            periods.Current,
            periods.Previous,
            isPlayerLootVisible: true,
            resolveMainMapName: _mapNameResolver,
            translate: Translations.Translate);

        var mvlName = analytics.MostValuableLoot is { } mvl
            ? _itemResolver(mvl.UniqueName)?.GetLocalizedName(Translations.CultureName) ?? mvl.UniqueName
            : "—";
        var mvlValue = analytics.MostValuableLoot is { } mvl2
            ? mvl2.EstimatedMarketValue.ToString("N0", Translations.Culture)
            : "0";
        var fastestDuration = analytics.HasFastestRun
            ? FormatDurationSeconds(analytics.FastestRunTimeInSeconds)
            : "—";
        var fastestMeta = analytics.HasFastestRun
            ? $"{analytics.FastestRunTierEnchantment} · {analytics.FastestRunPartySize} {Translations.PartySize}"
            : string.Empty;

        _v10Analytics = new DungeonAnalyticsViewModel(
            FormatAnalyticsMetric(analytics.TotalRuns, showPerHour: false),
            FormatAnalyticsMetric(analytics.TotalFame, showPerHour: true),
            FormatAnalyticsMetric(analytics.TotalReSpec, showPerHour: true),
            FormatAnalyticsMetric(analytics.TotalMight, showPerHour: true),
            FormatAnalyticsMetric(analytics.TotalFavor, showPerHour: true),
            FormatAnalyticsMetric(analytics.TotalSilver, showPerHour: true),
            FormatAnalyticsMetric(analytics.TotalLootValue, showPerHour: true),
            FormatAnalyticsMetric(analytics.Deaths, showPerHour: false),
            new DungeonAnalyticsMetricViewModel(
                FormatDurationSeconds((int)Math.Round(analytics.AverageRunTime.CurrentValue)),
                string.Empty,
                false,
                string.Empty,
                "#9AA6B2",
                false),
            analytics.MostProfitableTierEnchantment,
            FormatMetric(analytics.MostProfitableLootPerHour),
            analytics.MostPlayedTierEnchantment,
            analytics.MostPlayedTierRunCount.ToString("N0", Translations.Culture),
            mvlName,
            mvlValue,
            analytics.BestDungeonMap,
            FormatMetric(analytics.BestDungeonMapAverageLoot),
            analytics.HasFastestRun,
            fastestDuration,
            fastestMeta,
            analytics.AverageChestsPerRun.ToString("N2", Translations.Culture),
            analytics.EfficiencyEntries
                .Select(e => new DungeonEfficiencyRowViewModel(
                    e.TierEnchantment,
                    FormatMetric(e.AverageLootPerRun),
                    Math.Clamp(e.LootScore, 0d, 100d),
                    FormatMetric(e.AverageFamePerRun),
                    Math.Clamp(e.FameScore, 0d, 100d),
                    FormatDurationSeconds((int)Math.Round(e.AverageDurationInSeconds))))
                .ToArray());
    }

    private DungeonAnalyticsMetricViewModel FormatAnalyticsMetric(
        CurrentDungeonPeriodMetric metric,
        bool showPerHour)
    {
        var delta = metric.Delta;
        var hasDelta = Math.Abs(metric.PreviousValue) > 0.001 || Math.Abs(delta) > 0.001 && metric.PreviousValue > 0;
        var deltaText = hasDelta
            ? $"{(delta >= 0 ? "+" : string.Empty)}{FormatMetric(delta)}"
            : string.Empty;
        var deltaColor = delta < 0 ? "#FA494C" : "#35DB6C";
        var perHourText = showPerHour && metric.ValuePerHour > 0
            ? $"{FormatMetric(metric.ValuePerHour)}/{Translations.HourAbbreviation}"
            : string.Empty;
        return new DungeonAnalyticsMetricViewModel(
            FormatMetric(metric.CurrentValue),
            perHourText,
            !string.IsNullOrEmpty(perHourText),
            deltaText,
            deltaColor,
            hasDelta);
    }

    private static string FormatDurationSeconds(int totalSeconds)
    {
        if (totalSeconds <= 0)
        {
            return "0:00";
        }

        var span = TimeSpan.FromSeconds(totalSeconds);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{(int)span.TotalMinutes}:{span.Seconds:00}";
    }

    private sealed record UnifiedDungeonEntry(
        DungeonSessionRunSnapshot LegacyRun,
        CurrentDungeonRunRecord? MatchedV10Run,
        CurrentDungeonRunRecord UnifiedV10Run,
        bool IsV10Only);

    private static bool IsSupportedHistoryRun(DungeonSessionRunSnapshot run)
    {
        return run.MapType == DungeonSessionMapType.RandomDungeon
               || run.Mode is (DungeonSessionMode.Solo
                   or DungeonSessionMode.Standard
                   or DungeonSessionMode.Avalon)
               || run.MapType == DungeonSessionMapType.HellGate
               || run.Mode == DungeonSessionMode.HellGate
               || run.MapType == DungeonSessionMapType.CorruptedDungeon
               || run.Mode == DungeonSessionMode.Corrupted
               || run.MapType == DungeonSessionMapType.Expedition
               || run.Mode == DungeonSessionMode.Expedition
               || run.MapType == DungeonSessionMapType.Mists
               || run.Mode == DungeonSessionMode.Mists
               || run.MapType == DungeonSessionMapType.MistsDungeon
               || run.Mode == DungeonSessionMode.MistsDungeon
               || run.MapType == DungeonSessionMapType.AbyssalDepths
               || run.Mode == DungeonSessionMode.AbyssalDepths;
    }

    private IReadOnlyList<UnifiedDungeonEntry> BuildUnifiedDungeonEntries(
        IReadOnlyList<CurrentDungeonRunRecord> v10Runs)
    {
        var legacyRuns = _projection.Session.Runs;
        if (v10Runs.Count == 0)
        {
            return legacyRuns
                .Select(legacy => new UnifiedDungeonEntry(
                    legacy,
                    null,
                    ConvertLegacyRunToCurrent(legacy),
                    IsV10Only: false))
                .ToArray();
        }

        var matchedV10Hashes = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<UnifiedDungeonEntry>(legacyRuns.Count + v10Runs.Count);
        foreach (var legacy in legacyRuns)
        {
            var converted = ConvertLegacyRunToCurrent(legacy);
            var matched = FindMatchingV10Run(legacy, v10Runs);
            if (matched is not null)
            {
                matchedV10Hashes.Add(matched.DungeonHash);
                var hasV10ChestLoot = matched.Loot.Any(item =>
                    item.SourceType == CurrentDungeonLootSourceType.Chest);
                var hasLegacyChestLoot = converted.Loot.Any(item =>
                    item.SourceType == CurrentDungeonLootSourceType.Chest);
                var unified = converted with
                {
                    Tier = converted.Tier != CurrentDungeonTier.Unknown
                        ? converted.Tier
                        : matched.Tier,
                    Level = converted.Level >= 0
                        ? converted.Level
                        : matched.Level,
                    PartySize = Math.Max(converted.EffectivePartySize, matched.EffectivePartySize),
                    FactionCoins = Math.Max(converted.FactionCoins, matched.FactionCoins),
                    FactionStanding = Math.Max(converted.FactionStanding, matched.FactionStanding),
                    CityFaction = matched.CityFaction != CurrentDungeonCityFaction.Unknown
                        ? matched.CityFaction
                        : converted.CityFaction,
                    MistsType = matched.MistsType != CurrentDungeonMistsType.Unknown
                        ? matched.MistsType
                        : converted.MistsType,
                    DragonAreaPortalSize = matched.DragonAreaPortalSize != CurrentDungeonDragonAreaPortalSize.Unknown
                        ? matched.DragonAreaPortalSize
                        : converted.DragonAreaPortalSize,
                    CombatEvents = matched.CombatEvents.Count > 0
                        ? matched.CombatEvents
                        : converted.CombatEvents,
                    Loot = hasV10ChestLoot && !hasLegacyChestLoot
                        ? matched.Loot
                        : converted.Loot
                };
                var enrichedLegacy = legacy with
                {
                    Tier = legacy.Tier > 0
                        ? legacy.Tier
                        : matched.Tier != CurrentDungeonTier.Unknown
                            ? (int)matched.Tier
                            : legacy.Tier,
                    Level = legacy.Level >= 0
                        ? legacy.Level
                        : matched.Level >= 0
                            ? matched.Level
                            : legacy.Level
                };
                entries.Add(new UnifiedDungeonEntry(
                    enrichedLegacy,
                    matched,
                    unified,
                    IsV10Only: false));
            }
            else
            {
                entries.Add(new UnifiedDungeonEntry(
                    legacy,
                    null,
                    converted,
                    IsV10Only: false));
            }
        }

        foreach (var v10Only in v10Runs)
        {
            if (!matchedV10Hashes.Contains(v10Only.DungeonHash))
            {
                entries.Add(new UnifiedDungeonEntry(
                    ConvertCurrentRunToLegacySnapshot(v10Only),
                    v10Only,
                    v10Only,
                    IsV10Only: true));
            }
        }

        return entries;
    }

    private static DungeonSessionRunSnapshot ConvertCurrentRunToLegacySnapshot(
        CurrentDungeonRunRecord run)
    {
        var enteredAt = new DateTimeOffset(
            run.EnterDungeonFirstTimeUtc.Kind == DateTimeKind.Utc
                ? run.EnterDungeonFirstTimeUtc
                : DateTime.SpecifyKind(run.EnterDungeonFirstTimeUtc, DateTimeKind.Utc));
        var durationSeconds = Math.Max(0, run.EffectiveRunTimeInSeconds);
        var events = run.Events
            .Select(ev => new DungeonSessionPointOfInterest(
                ev.Id,
                ev.UniqueName ?? string.Empty,
                ev.Type switch
                {
                    CurrentDungeonEventType.Chest => DungeonSessionPointOfInterestType.Chest,
                    CurrentDungeonEventType.BookChest => DungeonSessionPointOfInterestType.BookChest,
                    CurrentDungeonEventType.CombatShrine => DungeonSessionPointOfInterestType.CombatShrine,
                    CurrentDungeonEventType.SilverShrine => DungeonSessionPointOfInterestType.SilverShrine,
                    CurrentDungeonEventType.FameShrine => DungeonSessionPointOfInterestType.FameShrine,
                    _ => DungeonSessionPointOfInterestType.Unknown
                },
                ev.Rarity switch
                {
                    CurrentDungeonTreasureRarity.Common => DungeonSessionTreasureRarity.Common,
                    CurrentDungeonTreasureRarity.Uncommon => DungeonSessionTreasureRarity.Uncommon,
                    CurrentDungeonTreasureRarity.Rare => DungeonSessionTreasureRarity.Rare,
                    CurrentDungeonTreasureRarity.Legendary => DungeonSessionTreasureRarity.Legendary,
                    _ => DungeonSessionTreasureRarity.Unknown
                },
                ev.ShrineType switch
                {
                    CurrentDungeonShrineType.Combat => DungeonSessionShrineType.Combat,
                    CurrentDungeonShrineType.Standard => DungeonSessionShrineType.Standard,
                    _ => DungeonSessionShrineType.Unknown
                },
                ev.ShrineBuff switch
                {
                    CurrentDungeonShrineBuff.Fame => DungeonSessionShrineBuff.Fame,
                    CurrentDungeonShrineBuff.Silver => DungeonSessionShrineBuff.Silver,
                    CurrentDungeonShrineBuff.Combat => DungeonSessionShrineBuff.Combat,
                    _ => DungeonSessionShrineBuff.Unknown
                },
                ev.IsBossChest,
                ev.Status == CurrentDungeonChestStatus.Open
                    ? DungeonSessionPointOfInterestStatus.Open
                    : DungeonSessionPointOfInterestStatus.Closed,
                ev.OpenedUtc == default
                    ? null
                    : new DateTimeOffset(
                        ev.OpenedUtc.Kind == DateTimeKind.Utc
                            ? ev.OpenedUtc
                            : DateTime.SpecifyKind(ev.OpenedUtc, DateTimeKind.Utc))))
            .ToArray();
        var loot = run.Loot
            .Select((item, idx) => new DungeonSessionLootItem(
                idx + 1,
                0,
                item.UniqueName ?? string.Empty,
                item.Quantity,
                item.UtcDiscoveryTime == default
                    ? enteredAt
                    : new DateTimeOffset(
                        item.UtcDiscoveryTime.Kind == DateTimeKind.Utc
                            ? item.UtcDiscoveryTime
                            : DateTime.SpecifyKind(item.UtcDiscoveryTime, DateTimeKind.Utc)),
                item.EstimatedMarketValueInternal)
            {
                SourceObjectId = item.SourceObjectId,
                SourceName = item.SourceName ?? string.Empty,
                SourceType = item.SourceType switch
                {
                    CurrentDungeonLootSourceType.Chest => DungeonSessionLootSourceType.Chest,
                    CurrentDungeonLootSourceType.Mob => DungeonSessionLootSourceType.Mob,
                    CurrentDungeonLootSourceType.Player => DungeonSessionLootSourceType.Player,
                    _ => DungeonSessionLootSourceType.Unknown
                }
            })
            .ToArray();
        var checkPoints = run.CheckPoints
            .Select(cp => new DungeonSessionCheckPoint(
                cp.Id,
                cp.Status switch
                {
                    CurrentDungeonCheckPointStatus.Active => DungeonSessionCheckPointStatus.Active,
                    CurrentDungeonCheckPointStatus.Done => DungeonSessionCheckPointStatus.Done,
                    _ => DungeonSessionCheckPointStatus.Unknown
                }))
            .ToArray();

        return new DungeonSessionRunSnapshot(
            run.GuidList,
            run.MapType switch
            {
                CurrentDungeonMapType.RandomDungeon => DungeonSessionMapType.RandomDungeon,
                CurrentDungeonMapType.HellGate => DungeonSessionMapType.HellGate,
                CurrentDungeonMapType.CorruptedDungeon => DungeonSessionMapType.CorruptedDungeon,
                CurrentDungeonMapType.Island => DungeonSessionMapType.Island,
                CurrentDungeonMapType.Hideout => DungeonSessionMapType.Hideout,
                CurrentDungeonMapType.Expedition => DungeonSessionMapType.Expedition,
                CurrentDungeonMapType.Arena => DungeonSessionMapType.Arena,
                CurrentDungeonMapType.Mists => DungeonSessionMapType.Mists,
                CurrentDungeonMapType.MistsDungeon => DungeonSessionMapType.MistsDungeon,
                CurrentDungeonMapType.AbyssalDepths => DungeonSessionMapType.AbyssalDepths,
                _ => DungeonSessionMapType.Unknown
            },
            run.Mode switch
            {
                CurrentDungeonMode.Solo => DungeonSessionMode.Solo,
                CurrentDungeonMode.Standard => DungeonSessionMode.Standard,
                CurrentDungeonMode.Avalon => DungeonSessionMode.Avalon,
                CurrentDungeonMode.HellGate => DungeonSessionMode.HellGate,
                CurrentDungeonMode.Corrupted => DungeonSessionMode.Corrupted,
                CurrentDungeonMode.Expedition => DungeonSessionMode.Expedition,
                CurrentDungeonMode.Mists => DungeonSessionMode.Mists,
                CurrentDungeonMode.MistsDungeon => DungeonSessionMode.MistsDungeon,
                CurrentDungeonMode.AbyssalDepths => DungeonSessionMode.AbyssalDepths,
                _ => DungeonSessionMode.Unknown
            },
            run.MainMapIndex ?? string.Empty,
            enteredAt,
            run.Status == CurrentDungeonStatus.Active
                ? DungeonSessionRunStatus.Active
                : DungeonSessionRunStatus.Done,
            [
                new DungeonSessionInterval(
                    enteredAt,
                    run.Status == CurrentDungeonStatus.Active
                        ? null
                        : enteredAt.AddSeconds(durationSeconds))
            ],
            durationSeconds,
            new DungeonSessionValues(
                run.Fame,
                run.ReSpec,
                run.Silver,
                run.Might,
                run.Favor),
            run.Tier != CurrentDungeonTier.Unknown ? (int)run.Tier : -1,
            run.Level,
            false,
            run.Faction switch
            {
                CurrentDungeonFaction.Keeper => DungeonSessionFaction.Keeper,
                CurrentDungeonFaction.Undead => DungeonSessionFaction.Undead,
                CurrentDungeonFaction.Morgana => DungeonSessionFaction.Morgana,
                CurrentDungeonFaction.Heretic => DungeonSessionFaction.Heretic,
                CurrentDungeonFaction.Avalon => DungeonSessionFaction.Avalon,
                CurrentDungeonFaction.HellGate => DungeonSessionFaction.HellGate,
                CurrentDungeonFaction.Corrupted => DungeonSessionFaction.Corrupted,
                CurrentDungeonFaction.Mists => DungeonSessionFaction.Mists,
                CurrentDungeonFaction.MistsDungeon => DungeonSessionFaction.MistsDungeon,
                CurrentDungeonFaction.AbyssalDepths => DungeonSessionFaction.AbyssalDepths,
                _ => DungeonSessionFaction.Unknown
            },
            events)
        {
            Loot = loot,
            TotalLootValue = loot.Sum(item => item.TotalEstimatedMarketValue),
            MostValuableLoot = loot.MaxBy(item => item.EstimatedMarketValueInternal),
            DiedName = run.DiedName ?? string.Empty,
            KilledBy = run.KilledBy ?? string.Empty,
            KillStatus = run.KillStatus switch
            {
                CurrentDungeonKillStatus.LocalPlayerDead => DungeonSessionKillStatus.LocalPlayerDead,
                CurrentDungeonKillStatus.OpponentDead => DungeonSessionKillStatus.OpponentDead,
                _ => DungeonSessionKillStatus.Unknown
            },
            CheckPoints = checkPoints,
            BrecilienStanding = run.BrecilianStanding,
            MistsRarity = run.MistsRarity switch
            {
                CurrentDungeonMistsRarity.Common => DungeonSessionMistsRarity.Common,
                CurrentDungeonMistsRarity.Uncommon => DungeonSessionMistsRarity.Uncommon,
                CurrentDungeonMistsRarity.Rare => DungeonSessionMistsRarity.Rare,
                CurrentDungeonMistsRarity.Epic => DungeonSessionMistsRarity.Epic,
                CurrentDungeonMistsRarity.Legendary => DungeonSessionMistsRarity.Legendary,
                _ => DungeonSessionMistsRarity.Unknown
            }
        };
    }

    private static CurrentDungeonRunRecord ConvertLegacyRunToCurrent(
        DungeonSessionRunSnapshot r)
    {
        return new CurrentDungeonRunRecord
        {
            Mode = MapModeToV10(r.Mode),
            MapType = MapMapTypeToV10(r.MapType),
            MainMapIndex = r.MainMapIndex ?? string.Empty,
            GuidList = r.MapGuids,
            Tier = MapTierToV10(r.Tier),
            Level = r.Level,
            EnterDungeonFirstTimeUtc = r.EnteredAt.UtcDateTime,
            TotalRunTimeInSeconds = Math.Max(0, r.TotalRunTimeInSeconds),
            PartySize = 1,
            Status = r.Status == DungeonSessionRunStatus.Active
                ? CurrentDungeonStatus.Active
                : CurrentDungeonStatus.Done,
            Fame = r.Values.Fame,
            ReSpec = r.Values.ReSpec,
            Silver = r.Values.Silver,
            Might = r.Values.Might,
            Favor = r.Values.Favor,
            BrecilianStanding = r.BrecilienStanding,
            DiedName = r.DiedName ?? string.Empty,
            KilledBy = r.KilledBy ?? string.Empty,
            KillStatus = r.KillStatus switch
            {
                DungeonSessionKillStatus.LocalPlayerDead => CurrentDungeonKillStatus.LocalPlayerDead,
                DungeonSessionKillStatus.OpponentDead => CurrentDungeonKillStatus.OpponentDead,
                _ => CurrentDungeonKillStatus.Unknown
            },
            Events = r.Events
                .Select((poi, idx) => new CurrentDungeonEventRecord(
                    poi.ObjectId is > 0 and <= int.MaxValue ? (int)poi.ObjectId : idx + 1,
                    r.EnteredAt.UtcDateTime,
                    poi.IsBossChest,
                    poi.Status == DungeonSessionPointOfInterestStatus.Open,
                    poi.Rarity switch
                    {
                        DungeonSessionTreasureRarity.Common => CurrentDungeonTreasureRarity.Common,
                        DungeonSessionTreasureRarity.Uncommon => CurrentDungeonTreasureRarity.Uncommon,
                        DungeonSessionTreasureRarity.Rare => CurrentDungeonTreasureRarity.Rare,
                        DungeonSessionTreasureRarity.Legendary => CurrentDungeonTreasureRarity.Legendary,
                        _ => CurrentDungeonTreasureRarity.Unknown
                    },
                    poi.Status == DungeonSessionPointOfInterestStatus.Open
                        ? CurrentDungeonChestStatus.Open
                        : CurrentDungeonChestStatus.Close,
                    poi.Type switch
                    {
                        DungeonSessionPointOfInterestType.Chest => CurrentDungeonEventType.Chest,
                        DungeonSessionPointOfInterestType.BookChest => CurrentDungeonEventType.BookChest,
                        DungeonSessionPointOfInterestType.CombatShrine => CurrentDungeonEventType.CombatShrine,
                        DungeonSessionPointOfInterestType.SilverShrine => CurrentDungeonEventType.SilverShrine,
                        DungeonSessionPointOfInterestType.FameShrine => CurrentDungeonEventType.FameShrine,
                        _ => CurrentDungeonEventType.Unknown
                    },
                    poi.UniqueName ?? string.Empty,
                    CurrentDungeonShrineType.Unknown,
                    CurrentDungeonShrineBuff.Unknown))
                .ToArray(),
            Loot = r.Loot
                .Select(l => new CurrentDungeonLootRecord(
                    l.UniqueName,
                    r.EnteredAt.UtcDateTime,
                    l.Quantity,
                    (long)Math.Round(l.EstimatedMarketValue * CurrentDungeonLootRecord.FixPointFactor),
                    l.SourceObjectId,
                    l.SourceName ?? string.Empty,
                    l.SourceType switch
                    {
                        DungeonSessionLootSourceType.Chest => CurrentDungeonLootSourceType.Chest,
                        DungeonSessionLootSourceType.Mob => CurrentDungeonLootSourceType.Mob,
                        DungeonSessionLootSourceType.Player => CurrentDungeonLootSourceType.Player,
                        _ => CurrentDungeonLootSourceType.Unknown
                    }))
                .ToArray()
        };
    }

    private static CurrentDungeonMode MapModeToV10(DungeonSessionMode mode) => mode switch
    {
        DungeonSessionMode.Solo => CurrentDungeonMode.Solo,
        DungeonSessionMode.Standard => CurrentDungeonMode.Standard,
        DungeonSessionMode.Avalon => CurrentDungeonMode.Avalon,
        DungeonSessionMode.HellGate => CurrentDungeonMode.HellGate,
        DungeonSessionMode.Corrupted => CurrentDungeonMode.Corrupted,
        DungeonSessionMode.Expedition => CurrentDungeonMode.Expedition,
        DungeonSessionMode.Mists => CurrentDungeonMode.Mists,
        DungeonSessionMode.MistsDungeon => CurrentDungeonMode.MistsDungeon,
        DungeonSessionMode.AbyssalDepths => CurrentDungeonMode.AbyssalDepths,
        _ => CurrentDungeonMode.Unknown
    };

    private static CurrentDungeonMapType MapMapTypeToV10(DungeonSessionMapType mapType) => mapType switch
    {
        DungeonSessionMapType.RandomDungeon => CurrentDungeonMapType.RandomDungeon,
        DungeonSessionMapType.HellGate => CurrentDungeonMapType.HellGate,
        DungeonSessionMapType.CorruptedDungeon => CurrentDungeonMapType.CorruptedDungeon,
        DungeonSessionMapType.Island => CurrentDungeonMapType.Island,
        DungeonSessionMapType.Hideout => CurrentDungeonMapType.Hideout,
        DungeonSessionMapType.Expedition => CurrentDungeonMapType.Expedition,
        DungeonSessionMapType.Arena => CurrentDungeonMapType.Arena,
        DungeonSessionMapType.Mists => CurrentDungeonMapType.Mists,
        DungeonSessionMapType.MistsDungeon => CurrentDungeonMapType.MistsDungeon,
        DungeonSessionMapType.AbyssalDepths => CurrentDungeonMapType.AbyssalDepths,
        _ => CurrentDungeonMapType.Unknown
    };

    private static CurrentDungeonTier MapTierToV10(int tier) => tier switch
    {
        1 => CurrentDungeonTier.T1,
        2 => CurrentDungeonTier.T2,
        3 => CurrentDungeonTier.T3,
        4 => CurrentDungeonTier.T4,
        5 => CurrentDungeonTier.T5,
        6 => CurrentDungeonTier.T6,
        7 => CurrentDungeonTier.T7,
        8 => CurrentDungeonTier.T8,
        _ => CurrentDungeonTier.Unknown
    };

    private static CurrentDungeonCaptureZoneResolution? DefaultResolveV10Cluster(
        TrackingDashboardDungeonEvent ev)
    {
        var loc = ev.Location;
        if (loc is null)
        {
            return null;
        }

        var index = ev.JoinMapIndex ?? loc.Index ?? string.Empty;
        var instanceName = loc.InstanceName ?? ev.UniqueName ?? string.Empty;
        var mapGuid = Guid.TryParse(instanceName, out var parsed)
            ? parsed
            : DungeonSessionClassifier.GetMapGuid(index);
        var classifiedMapType = DungeonSessionClassifier.GetMapType(index);
        var mapType = classifiedMapType switch
        {
            DungeonSessionMapType.RandomDungeon => CurrentDungeonMapType.RandomDungeon,
            DungeonSessionMapType.HellGate => CurrentDungeonMapType.HellGate,
            DungeonSessionMapType.CorruptedDungeon => CurrentDungeonMapType.CorruptedDungeon,
            DungeonSessionMapType.Island => CurrentDungeonMapType.Island,
            DungeonSessionMapType.Hideout => CurrentDungeonMapType.Hideout,
            DungeonSessionMapType.Expedition => CurrentDungeonMapType.Expedition,
            DungeonSessionMapType.Arena => CurrentDungeonMapType.Arena,
            DungeonSessionMapType.Mists => CurrentDungeonMapType.Mists,
            DungeonSessionMapType.MistsDungeon => CurrentDungeonMapType.MistsDungeon,
            DungeonSessionMapType.AbyssalDepths => CurrentDungeonMapType.AbyssalDepths,
            _ => CurrentDungeonMapType.Unknown
        };
        if (mapType == CurrentDungeonMapType.Unknown)
        {
            var combined = $"{index} {instanceName} {ev.DungeonType}".ToUpperInvariant();
            if (combined.Contains("CORRUPTED", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.CorruptedDungeon;
            }
            else if (combined.Contains("HELLGATE", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.HellGate;
            }
            else if (combined.Contains("ABYSSAL", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.AbyssalDepths;
            }
            else if (combined.Contains("DRAGON", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.DragonArea;
            }
            else if (combined.Contains("STATIC", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.StaticDungeon;
            }
            else if (combined.Contains("MISTS_DUNGEON", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.MistsDungeon;
            }
            else if (combined.Contains("MISTS", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.Mists;
            }
            else if (combined.Contains("EXPEDITION", StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.Expedition;
            }
            else if (mapGuid.HasValue
                     || combined.Contains("DUNGEON", StringComparison.Ordinal)
                     || index.Contains('@', StringComparison.Ordinal))
            {
                mapType = CurrentDungeonMapType.RandomDungeon;
            }
        }

        var sourceCluster = ev.JoinParents is not null
            ? JoinClusterResolver.ResolveSourceClusterIndex(
                ev.JoinParents.Primary,
                ev.JoinParents.Secondary,
                mapType == CurrentDungeonMapType.StaticDungeon)
            : loc.Index ?? string.Empty;
        return new CurrentDungeonCaptureZoneResolution(
            mapType,
            mapGuid,
            sourceCluster,
            sourceCluster,
            index,
            string.Empty,
            instanceName,
            instanceName,
            string.Empty,
            CurrentDungeonMistsRarity.Unknown,
            CurrentDungeonTier.Unknown,
            CurrentDungeonTier.Unknown);
    }

    private DungeonMetricRowViewModel Metric(
        string relativeImage,
        double total,
        double perHour,
        double average)
    {
        return new DungeonMetricRowViewModel(
            $"avares://StatisticsAnalysisTool.LinuxDesktop/{relativeImage}",
            FormatMetric(total),
            $"{FormatMetric(perHour)}/{Translations.HourAbbreviation}",
            $"{FormatMetric(average)} {Translations.AverageAbbreviation}");
    }

    internal static string FormatMetric(double value)
    {
        return !double.IsFinite(value)
               || value > (double) decimal.MaxValue
               || value < (double) decimal.MinValue
            ? "0"
            : DamageMeterSnapshotFactory.FormatShort(value);
    }

    private IReadOnlyList<DungeonStatisticCountViewModel> CreateTypeCounts(
        DungeonStatisticsSnapshot stats)
    {
        var prefix = SelectedMode.Value == DungeonSessionMode.Mists
            ? "shiny"
            : "butterfly";
        return
        [
            Count($"{prefix}_common.png", stats.EnteredCommon,
                Translations.Common),
            Count($"{prefix}_uncommon.png", stats.EnteredUncommon,
                Translations.Uncommon),
            Count($"{prefix}_rare.png", stats.EnteredRare,
                Translations.Rare),
            Count($"{prefix}_epic.png", stats.EnteredEpic,
                Translations.Epic),
            Count($"{prefix}_legendary.png", stats.EnteredLegendary,
                Translations.Legendary)
        ];
    }

    private IReadOnlyList<DungeonStatisticCountViewModel> CreateChestCounts(
        DungeonStatisticsSnapshot stats,
        bool book)
    {
        List<DungeonStatisticCountViewModel> counts =
        [
            ChestCount("green_glow.png", book,
                book ? stats.OpenedStandardBookChests : stats.OpenedStandardChests,
                Translations.StandardChests),
            ChestCount("blue_glow.png", book,
                book ? stats.OpenedUncommonBookChests : stats.OpenedUncommonChests,
                Translations.UncommonChests),
            ChestCount("purple_glow.png", book,
                book ? stats.OpenedRareBookChests : stats.OpenedRareChests,
                Translations.RareChests)
        ];
        if (!book)
        {
            counts.Add(ChestCount(
                "gold_glow.png",
                false,
                stats.OpenedLegendaryChests,
                Translations.LegendaryChests));
        }

        return counts;
    }

    private DungeonStatisticCountViewModel Count(
        string image,
        int value,
        string toolTip)
    {
        return new DungeonStatisticCountViewModel(
            $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{image}",
            null,
            null,
            value.ToString("N0"),
            toolTip);
    }

    private DungeonStatisticCountViewModel ChestCount(
        string glow,
        bool book,
        int value,
        string toolTip)
    {
        return new DungeonStatisticCountViewModel(
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/static_chest.png",
            book
                ? "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/book_oblique.png"
                : null,
            $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{glow}",
            value.ToString("N0"),
            toolTip);
    }

    private string ModeTitle(DungeonSessionMode mode)
    {
        return ModeOptions.First(option => option.Value == mode).Name;
    }

    private string FixtureStatusMessage()
    {
        return _fixtureMode switch
        {
            "malformed-history" => Translations.DungeonHistoryMalformed,
            "persistence-error" => Translations.DungeonHistorySaveFailed,
            _ => string.Empty
        };
    }

    private void RaiseTimer()
    {
        OnPropertyChanged(nameof(IsTimerVisible));
        OnPropertyChanged(nameof(IsTimerSafe));
        OnPropertyChanged(nameof(IsTimerRunning));
        OnPropertyChanged(nameof(TimerText));
    }

    private void RaiseStatus()
    {
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(HasError));
    }

    private void ApplyInitialFixturePresentation()
    {
        var first = _projection.FilteredRuns.FirstOrDefault(run =>
            run.MapType is DungeonSessionMapType.RandomDungeon
                or DungeonSessionMapType.HellGate
                or DungeonSessionMapType.CorruptedDungeon
                or DungeonSessionMapType.Expedition
                or DungeonSessionMapType.Mists
                or DungeonSessionMapType.MistsDungeon
                or DungeonSessionMapType.AbyssalDepths);
        if (first is null)
        {
            return;
        }

        var identity = DungeonRunIdentity.From(first);
        if (_fixtureMode is "random-expanded" or "random-populated-loot"
            or "hellgate-expanded" or "hellgate-populated-loot"
            or "corrupted-expanded" or "corrupted-populated-loot"
            or "expedition-expanded" or "expedition-populated-loot"
            or "mists-expanded" or "mists-populated-loot"
            or "mists-dungeon-expanded"
            or "mists-dungeon-populated-loot"
            or "abyssal-expanded" or "abyssal-populated-loot")
        {
            _expandedLootRuns.Add(identity);
        }

        if (_fixtureMode is "random-selected" or "hellgate-selected"
            or "corrupted-selected" or "expedition-selected"
            or "mists-selected" or "mists-dungeon-selected"
            or "abyssal-selected")
        {
            _projection = DungeonFeatureProjection.Create(
                _fixtureSession!,
                _projection.Filter,
                [identity],
                _fixtureNow);
        }
    }

    private void SetRunSelected(
        DungeonRunIdentity identity,
        bool isSelected)
    {
        if (_v10OnlyHashesByIdentity.TryGetValue(identity, out var v10Hash))
        {
            if (isSelected)
            {
                _selectedV10Hashes.Add(v10Hash);
            }
            else
            {
                _selectedV10Hashes.Remove(v10Hash);
            }
        }
        else if (_fixtureSession is null)
        {
            _projection = _feature.SelectRun(
                identity,
                isSelected,
                CurrentNow());
        }
        else
        {
            var selected = _projection.SelectedRuns.ToHashSet();
            if (isSelected)
            {
                selected.Add(identity);
            }
            else
            {
                selected.Remove(identity);
            }

            _projection = DungeonFeatureProjection.Create(
                _fixtureSession,
                _projection.Filter,
                selected,
                _fixtureNow);
        }

        Rebuild();
    }

    private void SetLootVisibility(
        DungeonRunIdentity identity,
        bool isVisible)
    {
        if (isVisible)
        {
            _expandedLootRuns.Add(identity);
        }
        else
        {
            _expandedLootRuns.Remove(identity);
        }
    }

    private void SetAdditionalChestsVisibility(
        DungeonRunIdentity identity,
        bool isVisible)
    {
        if (isVisible)
        {
            _expandedChestRuns.Add(identity);
        }
        else
        {
            _expandedChestRuns.Remove(identity);
        }
    }

    private void SetAdditionalCombatEventsVisibility(
        DungeonRunIdentity identity,
        bool isVisible)
    {
        if (isVisible)
        {
            _expandedCombatEventRuns.Add(identity);
        }
        else
        {
            _expandedCombatEventRuns.Remove(identity);
        }
    }

    private void SetLootGroupExpanded(
        DungeonRunIdentity identity,
        bool isOtherLoot,
        long sourceObjectId,
        bool isExpanded)
    {
        if (isExpanded)
        {
            if (!_expandedLootGroups.TryGetValue(identity, out var set))
            {
                set = [];
                _expandedLootGroups[identity] = set;
            }

            set.Add((isOtherLoot, sourceObjectId));
        }
        else if (_expandedLootGroups.TryGetValue(identity, out var set))
        {
            set.Remove((isOtherLoot, sourceObjectId));
            if (set.Count == 0)
            {
                _expandedLootGroups.Remove(identity);
            }
        }
    }

    private static CurrentDungeonRunRecord? FindMatchingV10Run(
        DungeonSessionRunSnapshot run,
        IReadOnlyList<CurrentDungeonRunRecord> v10Runs)
    {
        if (v10Runs.Count == 0)
        {
            return null;
        }

        if (run.MapGuids.Count > 0)
        {
            foreach (var candidate in v10Runs)
            {
                if (candidate.GuidList.Any(guid => run.MapGuids.Contains(guid)))
                {
                    return candidate;
                }
            }
        }

        var enteredUtc = run.EnteredAt.UtcDateTime;
        return v10Runs.FirstOrDefault(candidate =>
            Math.Abs((candidate.EnterDungeonFirstTimeUtc - enteredUtc).TotalSeconds) <= 2
            && string.Equals(candidate.MainMapIndex, run.MainMapIndex, StringComparison.Ordinal));
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
    }

    private static string? NormalizeFixture(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "empty" => "empty",
            "active" => "active",
            "completed" => "completed",
            "filtered" => "filtered",
            "malformed-history" => "malformed-history",
            "persistence-error" => "persistence-error",
            "timer-running" => "timer-running",
            "timer-safe" => "timer-safe",
            "random-collapsed" => "random-collapsed",
            "random-expanded" => "random-expanded",
            "random-selected" => "random-selected",
            "random-empty-loot" => "random-empty-loot",
            "random-populated-loot" => "random-populated-loot",
            "random-poi" => "random-poi",
            "hellgate-collapsed" => "hellgate-collapsed",
            "hellgate-expanded" => "hellgate-expanded",
            "hellgate-selected" => "hellgate-selected",
            "hellgate-empty-loot" => "hellgate-empty-loot",
            "hellgate-populated-loot" => "hellgate-populated-loot",
            "hellgate-fight-win" => "hellgate-fight-win",
            "hellgate-fight-loss" => "hellgate-fight-loss",
            "corrupted-collapsed" => "corrupted-collapsed",
            "corrupted-expanded" => "corrupted-expanded",
            "corrupted-selected" => "corrupted-selected",
            "corrupted-empty-loot" => "corrupted-empty-loot",
            "corrupted-populated-loot" => "corrupted-populated-loot",
            "corrupted-fight-win" => "corrupted-fight-win",
            "corrupted-fight-loss" => "corrupted-fight-loss",
            "expedition-collapsed" => "expedition-collapsed",
            "expedition-expanded" => "expedition-expanded",
            "expedition-selected" => "expedition-selected",
            "expedition-empty-loot" => "expedition-empty-loot",
            "expedition-populated-loot" => "expedition-populated-loot",
            "expedition-checkpoints" => "expedition-checkpoints",
            "expedition-no-checkpoints" => "expedition-no-checkpoints",
            "mists-collapsed" => "mists-collapsed",
            "mists-expanded" => "mists-expanded",
            "mists-selected" => "mists-selected",
            "mists-empty-loot" => "mists-empty-loot",
            "mists-populated-loot" => "mists-populated-loot",
            "mists-fight-win" => "mists-fight-win",
            "mists-fight-loss" => "mists-fight-loss",
            "mists-no-standing" => "mists-no-standing",
            "mists-rarities" => "mists-rarities",
            "mists-dungeon-collapsed" => "mists-dungeon-collapsed",
            "mists-dungeon-expanded" => "mists-dungeon-expanded",
            "mists-dungeon-selected" => "mists-dungeon-selected",
            "mists-dungeon-empty-loot" => "mists-dungeon-empty-loot",
            "mists-dungeon-populated-loot" =>
                "mists-dungeon-populated-loot",
            "mists-dungeon-fight-win" => "mists-dungeon-fight-win",
            "mists-dungeon-fight-loss" => "mists-dungeon-fight-loss",
            "mists-dungeon-unknown-tier" => "mists-dungeon-unknown-tier",
            "mists-dungeon-no-might-favor" =>
                "mists-dungeon-no-might-favor",
            "abyssal-collapsed" => "abyssal-collapsed",
            "abyssal-expanded" => "abyssal-expanded",
            "abyssal-selected" => "abyssal-selected",
            "abyssal-empty-loot" => "abyssal-empty-loot",
            "abyssal-populated-loot" => "abyssal-populated-loot",
            "abyssal-fight-win" => "abyssal-fight-win",
            "abyssal-fight-loss" => "abyssal-fight-loss",
            "abyssal-no-might-favor" => "abyssal-no-might-favor",
            "abyssal-poi-hidden" => "abyssal-poi-hidden",
            _ => null
        };
    }

    private static DungeonSessionSnapshot? CreateFixtureSession(
        string? mode,
        DateTimeOffset now)
    {
        if (mode is null)
        {
            return null;
        }

        if (mode is "empty" or "malformed-history" or "persistence-error")
        {
            return DungeonSessionSnapshot.Empty(now);
        }

        if (mode is "active" or "timer-running" or "timer-safe")
        {
            var active = Run(1, now.AddMinutes(-16),
                DungeonSessionRunStatus.Active, 960,
                new DungeonSessionValues(48_240, 2_130, 18_450, 540, 220));
            return new DungeonSessionSnapshot(
                [active], active.MapGuids[0], false, 12, now);
        }

        if (mode.StartsWith("random-", StringComparison.Ordinal))
        {
            var run = Run(
                4,
                now.AddMinutes(-21),
                DungeonSessionRunStatus.Done,
                1_260,
                new DungeonSessionValues(
                    91_400,
                    5_210,
                    34_800,
                    1_260,
                    510),
                withLoot: mode != "random-empty-loot",
                withPointsOfInterest: mode == "random-poi");
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                54,
                now);
        }

        if (mode.StartsWith("hellgate-", StringComparison.Ordinal))
        {
            var killStatus = mode switch
            {
                "hellgate-fight-win" =>
                    DungeonSessionKillStatus.OpponentDead,
                "hellgate-fight-loss" =>
                    DungeonSessionKillStatus.LocalPlayerDead,
                _ => DungeonSessionKillStatus.Unknown
            };
            var run = Run(
                7,
                now.AddMinutes(-18),
                DungeonSessionRunStatus.Done,
                1_080,
                new DungeonSessionValues(
                    72_600,
                    4_320,
                    28_500,
                    2_940,
                    1_180),
                withLoot: mode != "hellgate-empty-loot",
                mapType: DungeonSessionMapType.HellGate,
                dungeonMode: DungeonSessionMode.HellGate,
                faction: DungeonSessionFaction.HellGate,
                tier: 7,
                level: 0,
                killStatus: killStatus);
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                51,
                now);
        }

        if (mode.StartsWith("corrupted-", StringComparison.Ordinal))
        {
            var killStatus = mode switch
            {
                "corrupted-fight-win" =>
                    DungeonSessionKillStatus.OpponentDead,
                "corrupted-fight-loss" =>
                    DungeonSessionKillStatus.LocalPlayerDead,
                _ => DungeonSessionKillStatus.Unknown
            };
            var run = Run(
                8,
                now.AddMinutes(-24),
                DungeonSessionRunStatus.Done,
                1_440,
                new DungeonSessionValues(
                    108_900,
                    6_480,
                    42_750,
                    3_360,
                    1_420),
                withLoot: mode != "corrupted-empty-loot",
                mapType: DungeonSessionMapType.CorruptedDungeon,
                dungeonMode: DungeonSessionMode.Corrupted,
                faction: DungeonSessionFaction.Corrupted,
                tier: 8,
                level: 0,
                killStatus: killStatus);
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                63,
                now);
        }

        if (mode.StartsWith("expedition-", StringComparison.Ordinal))
        {
            var run = Run(
                9,
                now.AddMinutes(-27),
                DungeonSessionRunStatus.Done,
                1_620,
                new DungeonSessionValues(
                    84_200,
                    4_560,
                    31_250,
                    0,
                    0),
                withLoot: mode != "expedition-empty-loot",
                mapType: DungeonSessionMapType.Expedition,
                dungeonMode: DungeonSessionMode.Expedition,
                faction: DungeonSessionFaction.Unknown,
                tier: 8,
                level: 3,
                withCheckPoints: mode != "expedition-no-checkpoints",
                clusterType: DungeonSessionClusterType.Expedition);
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                71,
                now);
        }

        if (mode == "mists-rarities")
        {
            DungeonSessionMistsRarity[] rarities =
            [
                DungeonSessionMistsRarity.Unknown,
                DungeonSessionMistsRarity.Common,
                DungeonSessionMistsRarity.Uncommon,
                DungeonSessionMistsRarity.Rare,
                DungeonSessionMistsRarity.Epic,
                DungeonSessionMistsRarity.Legendary
            ];
            var runs = rarities
                .Select((rarity, index) => Run(
                    20 + index,
                    now.AddMinutes(-30 - index),
                    DungeonSessionRunStatus.Done,
                    1_800,
                    new DungeonSessionValues(
                        132_500,
                        7_250,
                        48_900,
                        4_200,
                        1_800),
                    withLoot: false,
                    mapType: DungeonSessionMapType.Mists,
                    dungeonMode: DungeonSessionMode.Mists,
                    faction: DungeonSessionFaction.Mists,
                    tier: 7,
                    level: 4,
                    clusterType: DungeonSessionClusterType.Black,
                    brecilienStanding: 7_650,
                    mistsRarity: rarity))
                .ToArray();
            return new DungeonSessionSnapshot(
                runs,
                null,
                false,
                83,
                now);
        }

        if (mode.StartsWith("mists-", StringComparison.Ordinal)
            && !mode.StartsWith("mists-dungeon-", StringComparison.Ordinal))
        {
            var killStatus = mode switch
            {
                "mists-fight-win" =>
                    DungeonSessionKillStatus.OpponentDead,
                "mists-fight-loss" =>
                    DungeonSessionKillStatus.LocalPlayerDead,
                _ => DungeonSessionKillStatus.Unknown
            };
            var run = Run(
                10,
                now.AddMinutes(-30),
                DungeonSessionRunStatus.Done,
                1_800,
                new DungeonSessionValues(
                    132_500,
                    7_250,
                    48_900,
                    4_200,
                    1_800),
                withLoot: mode != "mists-empty-loot",
                mapType: DungeonSessionMapType.Mists,
                dungeonMode: DungeonSessionMode.Mists,
                faction: DungeonSessionFaction.Mists,
                tier: 7,
                level: 4,
                killStatus: killStatus,
                clusterType: DungeonSessionClusterType.Black,
                brecilienStanding: mode == "mists-no-standing" ? 0 : 7_650,
                mistsRarity: DungeonSessionMistsRarity.Epic);
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                83,
                now);
        }

        if (mode.StartsWith("mists-dungeon-", StringComparison.Ordinal))
        {
            var killStatus = mode switch
            {
                "mists-dungeon-fight-win" =>
                    DungeonSessionKillStatus.OpponentDead,
                "mists-dungeon-fight-loss" =>
                    DungeonSessionKillStatus.LocalPlayerDead,
                _ => DungeonSessionKillStatus.Unknown
            };
            var values = mode == "mists-dungeon-no-might-favor"
                ? new DungeonSessionValues(
                    118_750,
                    6_400,
                    44_300,
                    0,
                    0)
                : new DungeonSessionValues(
                    118_750,
                    6_400,
                    44_300,
                    3_900,
                    1_650);
            var run = Run(
                11,
                now.AddMinutes(-29),
                DungeonSessionRunStatus.Done,
                1_740,
                values,
                withLoot: mode != "mists-dungeon-empty-loot",
                mapType: DungeonSessionMapType.MistsDungeon,
                dungeonMode: DungeonSessionMode.MistsDungeon,
                faction: DungeonSessionFaction.MistsDungeon,
                tier: mode == "mists-dungeon-unknown-tier" ? -1 : 8,
                level: 4,
                killStatus: killStatus,
                clusterType: DungeonSessionClusterType.Black);
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                91,
                now);
        }

        if (mode.StartsWith("abyssal-", StringComparison.Ordinal))
        {
            var killStatus = mode switch
            {
                "abyssal-fight-win" =>
                    DungeonSessionKillStatus.OpponentDead,
                "abyssal-fight-loss" =>
                    DungeonSessionKillStatus.LocalPlayerDead,
                _ => DungeonSessionKillStatus.Unknown
            };
            var values = mode == "abyssal-no-might-favor"
                ? new DungeonSessionValues(
                    146_800,
                    8_150,
                    56_400,
                    0,
                    0)
                : new DungeonSessionValues(
                    146_800,
                    8_150,
                    56_400,
                    5_200,
                    2_100);
            var run = Run(
                12,
                now.AddMinutes(-32),
                DungeonSessionRunStatus.Done,
                1_920,
                values,
                withLoot: mode != "abyssal-empty-loot",
                withPointsOfInterest: mode == "abyssal-poi-hidden",
                mapType: DungeonSessionMapType.AbyssalDepths,
                dungeonMode: DungeonSessionMode.AbyssalDepths,
                faction: DungeonSessionFaction.AbyssalDepths,
                tier: 8,
                level: 4,
                killStatus: killStatus,
                clusterType: DungeonSessionClusterType.Black);
            return new DungeonSessionSnapshot(
                [run],
                null,
                false,
                99,
                now);
        }

        return new DungeonSessionSnapshot(
            [
                Run(3, now.AddHours(-1), DungeonSessionRunStatus.Done, 1_260,
                    new DungeonSessionValues(91_400, 5_210, 34_800, 1_260, 510)),
                Run(2, now.AddDays(-1), DungeonSessionRunStatus.Done, 1_020,
                    new DungeonSessionValues(67_300, 3_920, 29_650, 840, 330)),
                Run(1, now.AddDays(-8), DungeonSessionRunStatus.Done, 1_440,
                    new DungeonSessionValues(112_800, 6_440, 41_200, 1_560, 660))
            ],
            null,
            false,
            48,
            now);
    }

    private static DungeonSessionRunSnapshot Run(
        int id,
        DateTimeOffset enteredAt,
        DungeonSessionRunStatus status,
        int seconds,
        DungeonSessionValues values,
        bool withLoot = true,
        bool withPointsOfInterest = false,
        DungeonSessionMapType mapType = DungeonSessionMapType.RandomDungeon,
        DungeonSessionMode dungeonMode = DungeonSessionMode.Solo,
        DungeonSessionFaction faction = DungeonSessionFaction.Keeper,
        int tier = 6,
        int? level = null,
        DungeonSessionKillStatus killStatus = DungeonSessionKillStatus.Unknown,
        bool withCheckPoints = false,
        DungeonSessionClusterType clusterType = DungeonSessionClusterType.Red,
        double brecilienStanding = 0,
        DungeonSessionMistsRarity mistsRarity =
            DungeonSessionMistsRarity.Unknown)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(id).CopyTo(bytes, 0);
        DungeonSessionLootItem[] loot = withLoot
            ?
            [
                new DungeonSessionLootItem(
                    id,
                    9_101,
                    "T6_MAIN_SWORD_FIXTURE",
                    1,
                    enteredAt.AddMinutes(8),
                    245_000_000 + id * 1_000_000),
                new DungeonSessionLootItem(
                    id + 100,
                    2_715,
                    "T4_WOOD",
                    3,
                    enteredAt.AddMinutes(9),
                    8_000_000)
            ]
            : [];
        DungeonSessionPointOfInterest[] points = withPointsOfInterest
            ?
            [
                Point(1, DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Unknown,
                    DungeonSessionPointOfInterestStatus.Closed),
                Point(2, DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Common,
                    DungeonSessionPointOfInterestStatus.Open),
                Point(3, DungeonSessionPointOfInterestType.BookChest,
                    DungeonSessionTreasureRarity.Rare,
                    DungeonSessionPointOfInterestStatus.Open,
                    isBoss: true),
                Point(4, DungeonSessionPointOfInterestType.CombatShrine,
                    DungeonSessionTreasureRarity.Unknown,
                    DungeonSessionPointOfInterestStatus.Closed),
                Point(5, DungeonSessionPointOfInterestType.SilverShrine,
                    DungeonSessionTreasureRarity.Unknown,
                    DungeonSessionPointOfInterestStatus.Closed),
                Point(6, DungeonSessionPointOfInterestType.FameShrine,
                    DungeonSessionTreasureRarity.Unknown,
                    DungeonSessionPointOfInterestStatus.Closed)
            ]
            : [];
        var mostValuable = loot.MaxBy(item =>
            item.EstimatedMarketValueInternal);
        return new DungeonSessionRunSnapshot(
            [new Guid(bytes)],
            mapType,
            dungeonMode,
            mapType switch
            {
                DungeonSessionMapType.HellGate => "2001",
                DungeonSessionMapType.CorruptedDungeon => "3001",
                DungeonSessionMapType.Expedition => "4001",
                DungeonSessionMapType.Mists => "5001",
                DungeonSessionMapType.MistsDungeon => "6001",
                DungeonSessionMapType.AbyssalDepths => "7001",
                _ => "1001"
            },
            enteredAt,
            status,
            [new DungeonSessionInterval(
                enteredAt,
                status == DungeonSessionRunStatus.Done
                    ? enteredAt.AddSeconds(seconds)
                    : null)],
            seconds,
            values,
            tier,
            level ?? id % 5,
            true,
            faction,
            points)
        {
            Loot = loot,
            TotalLootValue = loot.Sum(item =>
                item.TotalEstimatedMarketValue),
            MostValuableLoot = mostValuable,
            DiedName = killStatus switch
            {
                DungeonSessionKillStatus.OpponentDead => "Fixture Invader",
                DungeonSessionKillStatus.LocalPlayerDead => "Fixture Player",
                _ when withPointsOfInterest => "Fixture Invader",
                _ => string.Empty
            },
            KilledBy = killStatus switch
            {
                DungeonSessionKillStatus.OpponentDead => "Fixture Player",
                DungeonSessionKillStatus.LocalPlayerDead => "Fixture Invader",
                _ when withPointsOfInterest => "Fixture Player",
                _ => string.Empty
            },
            KillStatus = killStatus == DungeonSessionKillStatus.Unknown
                         && withPointsOfInterest
                ? DungeonSessionKillStatus.OpponentDead
                : killStatus,
            ClusterType = clusterType,
            BrecilienStanding = brecilienStanding,
            MistsRarity = mistsRarity,
            CheckPoints = withCheckPoints
                ?
                [
                    new DungeonSessionCheckPoint(
                        id * 100 + 1,
                        DungeonSessionCheckPointStatus.Unknown),
                    new DungeonSessionCheckPoint(
                        id * 100 + 2,
                        DungeonSessionCheckPointStatus.Active),
                    new DungeonSessionCheckPoint(
                        id * 100 + 3,
                        DungeonSessionCheckPointStatus.Done)
                ]
                : []
        };
    }

    private static DungeonSessionPointOfInterest Point(
        long id,
        DungeonSessionPointOfInterestType type,
        DungeonSessionTreasureRarity rarity,
        DungeonSessionPointOfInterestStatus status,
        bool isBoss = false)
    {
        return new DungeonSessionPointOfInterest(
            id,
            $"FIXTURE_POI_{id}",
            type,
            rarity,
            DungeonSessionShrineType.Standard,
            type switch
            {
                DungeonSessionPointOfInterestType.CombatShrine =>
                    DungeonSessionShrineBuff.Combat,
                DungeonSessionPointOfInterestType.SilverShrine =>
                    DungeonSessionShrineBuff.Silver,
                DungeonSessionPointOfInterestType.FameShrine =>
                    DungeonSessionShrineBuff.Fame,
                _ => DungeonSessionShrineBuff.Unknown
            },
            isBoss,
            status,
            status == DungeonSessionPointOfInterestStatus.Open
                ? FixtureNow.AddMinutes(-5)
                : null);
    }
}
