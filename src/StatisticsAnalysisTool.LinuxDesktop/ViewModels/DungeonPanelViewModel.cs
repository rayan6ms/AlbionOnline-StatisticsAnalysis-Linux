using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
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

internal sealed class DungeonHistoryRunViewModel : INotifyPropertyChanged
{
    private readonly Action<DungeonRunIdentity, bool> _selectionChanged;
    private readonly Action<DungeonRunIdentity, bool> _lootVisibilityChanged;
    private bool _isSelected;
    private bool _isLootVisible;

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
        Action<DungeonRunIdentity, bool> lootVisibilityChanged)
    {
        Run = run;
        Translations = translations;
        Identity = DungeonRunIdentity.From(run);
        _selectionChanged = selectionChanged;
        _lootVisibilityChanged = lootVisibilityChanged;
        _isSelected = isSelected;
        _isLootVisible = isLootVisible && run.Loot.Count > 0;
        ToggleLootCommand = new DelegateCommand(ToggleLoot);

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
        RunTime = TimeSpan.FromSeconds(Math.Max(0, run.TotalRunTimeInSeconds))
            .ToString(@"hh\:mm\:ss", translations.Culture);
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
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public DungeonSessionRunSnapshot Run { get; }
    public DashboardTranslations Translations { get; }
    public DungeonRunIdentity Identity { get; }
    public ICommand ToggleLootCommand { get; }
    public string FactionBannerUri { get; }
    public IImage? FactionBannerImage => LinuxAssetBitmapCache.TryGetOrLoad(FactionBannerUri, decodeWidth: 500);
    public IImage? LevelImage => LinuxAssetBitmapCache.TryGetOrLoad(LevelImageUri, decodeWidth: 64);
    public IImage? HistoryClusterIconImage => LinuxAssetBitmapCache.TryGetOrLoad(HistoryClusterIconUri, decodeWidth: 40);
    public IImage? KillIconImage => LinuxAssetBitmapCache.TryGetOrLoad(KillIconUri, decodeWidth: 36);
    public double FactionBannerOpacity { get; }
    public IBrush ActivityBrush { get; }
    public IBrush ModeBrush { get; }
    public string ModeToolTip { get; }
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
        CachedBrushes.GetOrAdd(hex, static key => new SolidColorBrush(Color.Parse(key)));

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

    private void ToggleLoot()
    {
        if (HasLoot)
        {
            IsLootVisible = !IsLootVisible;
        }
    }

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
            DungeonSessionMode.Standard => translations.Standard,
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
    private readonly Services.DungeonFeatureAdapter _feature;
    private readonly string? _fixtureMode;
    private readonly DateTimeOffset _fixtureNow;
    private readonly Func<string, string> _mapNameResolver;
    private readonly Func<string, ItemCatalogEntry?> _itemResolver;
    private readonly IImage? _fallbackItemImage;
    private readonly LinuxItemImageService? _itemImageService;
    private readonly CancellationToken _cancellationToken;
    private readonly HashSet<DungeonRunIdentity> _expandedLootRuns = [];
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
        Func<int, string>? v10UniqueItemNameResolver = null)
    {
        _feature = feature ?? throw new ArgumentNullException(nameof(feature));
        Translations = translations
            ?? throw new ArgumentNullException(nameof(translations));
        _fixtureMode = NormalizeFixture(fixtureMode);
        _fixtureNow = fixtureNow ?? FixtureNow;
        _mapNameResolver = mapNameResolver
            ?? (index => string.IsNullOrWhiteSpace(index)
                ? Translations.Unknown
                : index);
        _itemResolver = itemResolver ?? (_ => null);
        _fallbackItemImage = fallbackItemImage;
        _itemImageService = itemImageService;
        _cancellationToken = cancellationToken;
        _v10ClusterResolver = v10ClusterResolver ?? DefaultResolveV10Cluster;
        _v10UniqueItemNameResolver = v10UniqueItemNameResolver ?? (idx => $"ITEM_{idx}");
        _v10CaptureAdapter = new CurrentDungeonCaptureAdapter(
            _v10Host,
            _v10ClusterResolver,
            v10MobCatalog ?? MobCatalog.Empty,
            v10MistsCatalog,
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
                value < 0 ? "?" : string.Empty,
                value,
                true,
                value < 0
                    ? null
                    : $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/gem_level{value}.png",
                value switch
                {
                    < 0 => Translations.Unknown,
                    0 => Translations.Flat,
                    _ => $".{value - 1}"
                },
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
    public bool IsDungeonTrackingActive => _v10Host.IsTrackingActive;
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
        _projection.SelectedRuns.Count > 0;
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
        _v10CaptureAdapter = new CurrentDungeonCaptureAdapter(
            _v10Host,
            _v10ClusterResolver,
            mobCatalog ?? MobCatalog.Empty,
            mistsCatalog,
            resolveUniqueItemName: _v10UniqueItemNameResolver);
    }

    private void ToggleDungeonTracking()
    {
        var nextActive = !_v10Host.IsTrackingActive;
        if (_v10Lifecycle is { IsQuiesced: false } lifecycle)
        {
            lifecycle.ApplyTrackingStateAsync(nextActive, DateTime.UtcNow, _cancellationToken)
                .GetAwaiter()
                .GetResult();
        }
        else
        {
            _v10Host.ApplyTrackingState(nextActive, DateTime.UtcNow);
        }

        OnPropertyChanged(nameof(IsDungeonTrackingActive));
        OnPropertyChanged(nameof(V10TrackedRunsCount));
        Rebuild();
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

        var result = _feature.Delete(scope);
        _projection = _feature.Current;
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
            ? _feature.SetFilter(filter)
            : DungeonFeatureProjection.Create(
                _fixtureSession,
                filter,
                _projection.SelectedRuns,
                _fixtureNow);
        Rebuild();
    }

    private void Rebuild()
    {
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
        _historyRuns = _projection.FilteredRuns
            .Where(run =>
                (run.MapType == DungeonSessionMapType.RandomDungeon
                 && run.Mode is (DungeonSessionMode.Solo
                     or DungeonSessionMode.Standard
                     or DungeonSessionMode.Avalon))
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
                || run.Mode == DungeonSessionMode.AbyssalDepths)
            .Select(run => new DungeonHistoryRunViewModel(
                run,
                Translations,
                _mapNameResolver,
                _itemResolver,
                _fallbackItemImage,
                _itemImageService,
                _cancellationToken,
                _projection.SelectedRuns.Contains(
                    DungeonRunIdentity.From(run)),
                _expandedLootRuns.Contains(
                    DungeonRunIdentity.From(run)),
                SetRunSelected,
                SetLootVisibility))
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
        RebuildV10Analytics();
        OnPropertyChanged(nameof(V10Analytics));
        OnPropertyChanged(nameof(V10TrackedRunsCount));
        OnPropertyChanged(nameof(IsDungeonTrackingActive));
        RaiseTimer();
        RaiseStatus();
    }

    private void RebuildV10Analytics()
    {
        var sourceRuns = _hasV10LiveRuns
            ? _v10Host.GetRunsSnapshot()
            : ConvertLegacyRunsToCurrent(_projection.Session.Runs);
        var utcNow = _fixtureSession is not null ? _fixtureNow.UtcDateTime : DateTime.UtcNow;
        var mode = MapModeToV10(SelectedMode.Value);
        var selectedTiers = TierFilters
            .Where(t => t.IsSelected)
            .Select(t => MapTierToV10(t.Value))
            .ToHashSet();
        var selectedLevels = LevelFilters
            .Where(l => l.IsSelected)
            .Select(l => l.Value)
            .ToHashSet();
        var rangeDuration = SelectedTime.Value switch
        {
            DungeonStatisticsTimeRange.Today => TimeSpan.FromDays(1),
            DungeonStatisticsTimeRange.Last7Days => TimeSpan.FromDays(7),
            DungeonStatisticsTimeRange.Last30Days => TimeSpan.FromDays(30),
            DungeonStatisticsTimeRange.Last365Days => TimeSpan.FromDays(365),
            _ => TimeSpan.FromDays(3650)
        };

        var periods = CurrentDungeonProjection.FilterPeriods(
            sourceRuns,
            mode,
            selectedTiers,
            selectedLevels,
            rangeDuration,
            utcNow);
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

    private static IReadOnlyList<CurrentDungeonRunRecord> ConvertLegacyRunsToCurrent(
        IReadOnlyList<DungeonSessionRunSnapshot> runs)
    {
        return runs.Select(r => new CurrentDungeonRunRecord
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
            BrecilianStanding = 0d,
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
                    idx + 1,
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
                    0,
                    string.Empty,
                    CurrentDungeonLootSourceType.Chest))
                .ToArray()
        }).ToArray();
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
        var mapGuid = Guid.TryParse(instanceName, out var parsed) ? parsed : (Guid?)null;
        var mapType = CurrentDungeonMapType.Unknown;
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
        if (_fixtureSession is null)
        {
            _projection = _feature.SelectRun(
                identity,
                isSelected,
                DateTimeOffset.UtcNow);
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
