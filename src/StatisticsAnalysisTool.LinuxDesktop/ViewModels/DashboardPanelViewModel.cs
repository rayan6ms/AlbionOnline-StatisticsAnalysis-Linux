using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class DashboardRangeFilterItem
{
    public DashboardRangeFilterItem(DashboardChartRangeOption option, string displayName)
    {
        Option = option;
        DisplayName = displayName;
    }

    public DashboardChartRangeOption Option { get; }
    public string DisplayName { get; }
    public override string ToString() => DisplayName;
}

internal sealed class DashboardContentFilterItem
{
    public DashboardContentFilterItem(DashboardContentType? contentType, string displayName)
    {
        ContentType = contentType;
        DisplayName = displayName;
    }

    public DashboardContentType? ContentType { get; }
    public string DisplayName { get; }
    public override string ToString() => DisplayName;
}

internal sealed record DashboardSessionFilterItem
{
    public DashboardSessionFilterItem(Guid? sessionId, string displayName, bool canDelete)
    {
        SessionId = sessionId;
        DisplayName = displayName;
        CanDelete = canDelete;
    }

    public Guid? SessionId { get; }
    public string DisplayName { get; }
    public bool CanDelete { get; }
    public override string ToString() => DisplayName;
}

internal sealed class DashboardFactionOptionItem
{
    public DashboardFactionOptionItem(
        int factionId,
        string displayName,
        IImage? sealIcon,
        IImage? coinIcon,
        IImage? flagIcon)
    {
        FactionId = factionId;
        DisplayName = displayName;
        SealIcon = sealIcon;
        CoinIcon = coinIcon;
        FlagIcon = flagIcon;
    }

    public int FactionId { get; }
    public string DisplayName { get; }
    public IImage? SealIcon { get; }
    public IImage? CoinIcon { get; }
    public IImage? FlagIcon { get; }
    public override string ToString() => DisplayName;
}

internal sealed record DashboardSummaryCardViewModel
{
    public DashboardSummaryCardViewModel(
        string title,
        string formattedValue,
        string formattedPerHour,
        string changeIndicator,
        string formattedChangeAmount,
        string formattedPercentage,
        string comparisonText,
        string deltaColorHex,
        IImage? icon = null,
        bool isDuration = false)
    {
        Title = title;
        FormattedValue = formattedValue;
        FormattedPerHour = formattedPerHour;
        ChangeIndicator = changeIndicator;
        FormattedChangeAmount = formattedChangeAmount;
        FormattedPercentage = formattedPercentage;
        ComparisonText = comparisonText;
        DeltaColorHex = deltaColorHex;
        Icon = icon;
        IsDuration = isDuration;
    }

    public string Title { get; }
    public string FormattedValue { get; }
    public string FormattedPerHour { get; }
    public string ChangeIndicator { get; }
    public string FormattedChangeAmount { get; }
    public string FormattedPercentage { get; }
    public string ComparisonText { get; }
    public string DeltaColorHex { get; }
    public IImage? Icon { get; }
    public bool IsDuration { get; }
    public string FormattedPerHourInline => HasPerHour ? $"({FormattedPerHour})" : string.Empty;
    public string DeltaDisplay => IsDuration
        ? $"{ChangeIndicator} {FormattedPercentage}"
        : $"{ChangeIndicator} {FormattedChangeAmount} ({FormattedPercentage})";
    public bool HasPerHour => !string.IsNullOrWhiteSpace(FormattedPerHour);
}

internal sealed record DashboardContentRankingRowViewModel
{
    public DashboardContentRankingRowViewModel(
        DashboardContentType content,
        string displayName,
        string formattedValue,
        string shareText,
        double barWidth,
        string barColorHex)
    {
        Content = content;
        DisplayName = displayName;
        FormattedValue = formattedValue;
        ShareText = shareText;
        BarWidth = barWidth;
        BarColorHex = barColorHex;
    }

    public DashboardContentType Content { get; }
    public string DisplayName { get; }
    public string FormattedValue { get; }
    public string ShareText { get; }
    public double BarWidth { get; }
    public string BarColorHex { get; }
}

internal sealed record DashboardLootedChestCardViewModel
{
    public DashboardLootedChestCardViewModel(
        DashboardContentType contentType,
        string displayName,
        IImage? contentIcon,
        IImage? chestIcon,
        int chestIconSize,
        string totalText,
        string deltaText,
        string deltaColorHex,
        int common,
        int uncommon,
        int rare,
        int legendary,
        string averagePerMapText)
    {
        ContentType = contentType;
        DisplayName = displayName;
        ContentIcon = contentIcon;
        ChestIcon = chestIcon;
        ChestIconSize = chestIconSize;
        TotalText = totalText;
        DeltaText = deltaText;
        DeltaColorHex = deltaColorHex;
        Common = common;
        Uncommon = uncommon;
        Rare = rare;
        Legendary = legendary;
        AveragePerMapText = averagePerMapText;
    }

    public DashboardContentType ContentType { get; }
    public string DisplayName { get; }
    public IImage? ContentIcon { get; }
    public IImage? ChestIcon { get; }
    public int ChestIconSize { get; }
    public string TotalText { get; }
    public string DeltaText { get; }
    public string DeltaColorHex { get; }
    public int Common { get; }
    public int Uncommon { get; }
    public int Rare { get; }
    public int Legendary { get; }
    public string AveragePerMapText { get; }
    public bool IsOpenWorld => ContentType == DashboardContentType.OpenWorld;
    public bool HasContentIconImage => !IsOpenWorld && ContentIcon is not null;
}

internal sealed class DashboardChartSeriesFilterItem : INotifyPropertyChanged
{
    private readonly Action _onChanged;
    private bool _isSelected;

    public DashboardChartSeriesFilterItem(
        int valueType,
        string displayName,
        string colorHex,
        bool isSelected,
        Action onChanged)
    {
        ValueType = valueType;
        DisplayName = displayName;
        ColorHex = colorHex;
        _isSelected = isSelected;
        _onChanged = onChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int ValueType { get; }
    public string DisplayName { get; }
    public string ColorHex { get; }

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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            _onChanged();
        }
    }
}

internal sealed record DashboardLootBreakdownRowViewModel
{
    public DashboardLootBreakdownRowViewModel(
        string name,
        string countText,
        string shareText,
        double barWidth,
        string barColorHex)
    {
        Name = name;
        CountText = countText;
        ShareText = shareText;
        BarWidth = barWidth;
        BarColorHex = barColorHex;
    }

    public string Name { get; }
    public string CountText { get; }
    public string ShareText { get; }
    public double BarWidth { get; }
    public string BarColorHex { get; }
}

internal sealed record DashboardLootAreaRowViewModel
{
    public DashboardLootAreaRowViewModel(
        string name,
        IImage? icon,
        string itemCountText,
        string totalValueText,
        string lootPerHourText,
        string lootPerMapText,
        string visitCountText,
        string shareText)
    {
        Name = name;
        Icon = icon;
        ItemCountText = itemCountText;
        TotalValueText = totalValueText;
        LootPerHourText = lootPerHourText;
        LootPerMapText = lootPerMapText;
        VisitCountText = visitCountText;
        ShareText = shareText;
    }

    public string Name { get; }
    public IImage? Icon { get; }
    public string ItemCountText { get; }
    public string TotalValueText { get; }
    public string LootPerHourText { get; }
    public string LootPerMapText { get; }
    public string VisitCountText { get; }
    public string ShareText { get; }
}

internal sealed record DashboardLootItemRowViewModel
{
    public DashboardLootItemRowViewModel(
        string name,
        string tierEnchantText,
        string quantityText,
        bool showQuantity,
        string valueText,
        string timeText)
    {
        Name = name;
        TierEnchantText = tierEnchantText;
        QuantityText = quantityText;
        ShowQuantity = showQuantity;
        ValueText = valueText;
        TimeText = timeText;
    }

    public string Name { get; }
    public string TierEnchantText { get; }
    public string QuantityText { get; }
    public bool ShowQuantity { get; }
    public string ValueText { get; }
    public string TimeText { get; }
}

internal sealed record DashboardCombatLocationRowViewModel
{
    public DashboardCombatLocationRowViewModel(
        string name,
        IImage? icon,
        string countText,
        string shareText,
        double barWidth,
        string barColorHex,
        string estimatedLootText)
    {
        Name = name;
        Icon = icon;
        CountText = countText;
        ShareText = shareText;
        BarWidth = barWidth;
        BarColorHex = barColorHex;
        EstimatedLootText = estimatedLootText;
    }

    public string Name { get; }
    public IImage? Icon { get; }
    public string CountText { get; }
    public string ShareText { get; }
    public double BarWidth { get; }
    public string BarColorHex { get; }
    public string EstimatedLootText { get; }
}

internal sealed record DashboardCombatEventRowViewModel
{
    public DashboardCombatEventRowViewModel(
        string relativeTime,
        string result,
        bool isPositiveResult,
        string mapName,
        string opponentName,
        string killerName,
        string victimName,
        string estimatedValueText)
    {
        RelativeTime = relativeTime;
        Result = result;
        IsPositiveResult = isPositiveResult;
        MapName = mapName;
        OpponentName = opponentName;
        KillerName = killerName;
        VictimName = victimName;
        EstimatedValueText = estimatedValueText;
    }

    public string RelativeTime { get; }
    public string Result { get; }
    public bool IsPositiveResult { get; }
    public string ResultBadgeBackground => IsPositiveResult ? "#1F4B36" : "#4E2226";
    public string ResultBadgeForeground => IsPositiveResult ? "#4CD98A" : "#FF6B6B";
    public string MapName { get; }
    public string OpponentName { get; }
    public string KillerName { get; }
    public string VictimName { get; }
    public string EstimatedValueText { get; }
}

internal sealed record DashboardQualityRerollRowViewModel
{
    public DashboardQualityRerollRowViewModel(
        string qualityName,
        string colorHex,
        string countText,
        string successText,
        string percentageText,
        IImage? borderImage = null)
    {
        QualityName = qualityName;
        ColorHex = colorHex;
        CountText = countText;
        SuccessText = successText;
        PercentageText = percentageText;
        BorderImage = borderImage;
    }

    public string QualityName { get; }
    public string ColorHex { get; }
    public string CountText { get; }
    public string SuccessText { get; }
    public string PercentageText { get; }
    public IImage? BorderImage { get; }
}

internal sealed class DashboardMobRowViewModel : INotifyPropertyChanged
{
    private bool _isExpanded;

    public DashboardMobRowViewModel(DashboardMobItem item, CultureInfo culture, IImage? avatarIcon = null)
    {
        UniqueName = item.UniqueName;
        MobName = item.MobName;
        AvatarIcon = avatarIcon;
        TierDisplay = item.TierDisplay;
        HasTier = item.HasTier;
        MobTypeCategoryDisplay = item.MobTypeCategoryDisplay;
        HasMobTypeCategory = item.HasMobTypeCategory;
        CategoryDisplay = item.CategoryDisplay;
        HasCategory = item.HasCategory;
        FactionDisplay = item.FactionDisplay;
        HasFaction = item.HasFaction;
        AttackTypeDisplay = item.AttackTypeDisplay;
        HasAttackType = item.HasAttackType;
        Kills = item.Kills;
        KillsText = item.Kills.ToString("N0", culture);
        KillsPerHourText = $"{item.KillsPerHour.ToString("N1", culture)}/h";
        FirstAttackedDisplay = item.FirstAttackedDisplay;
        LastKilledDisplay = item.LastKilledDisplay;
        OverviewStats = item.OverviewStats;
        CombatStats = item.CombatStats;
        AggroStats = item.AggroStats;
        SpawnStats = item.SpawnStats;
        ToggleExpandCommand = new DelegateCommand(() => IsExpanded = !IsExpanded);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string UniqueName { get; }
    public string MobName { get; }
    public IImage? AvatarIcon { get; }
    public string TierDisplay { get; }
    public bool HasTier { get; }
    public string MobTypeCategoryDisplay { get; }
    public bool HasMobTypeCategory { get; }
    public string CategoryDisplay { get; }
    public bool HasCategory { get; }
    public string FactionDisplay { get; }
    public bool HasFaction { get; }
    public string AttackTypeDisplay { get; }
    public bool HasAttackType { get; }
    public int Kills { get; }
    public string KillsText { get; }
    public string KillsPerHourText { get; }
    public string FirstAttackedDisplay { get; }
    public string LastKilledDisplay { get; }
    public IReadOnlyList<DashboardMobDetail> OverviewStats { get; }
    public IReadOnlyList<DashboardMobDetail> CombatStats { get; }
    public IReadOnlyList<DashboardMobDetail> AggroStats { get; }
    public IReadOnlyList<DashboardMobDetail> SpawnStats { get; }
    public IReadOnlyList<DashboardMobDetail> VisibleOverviewStats => _isExpanded ? OverviewStats : Array.Empty<DashboardMobDetail>();
    public IReadOnlyList<DashboardMobDetail> VisibleCombatStats => _isExpanded ? CombatStats : Array.Empty<DashboardMobDetail>();
    public IReadOnlyList<DashboardMobDetail> VisibleAggroStats => _isExpanded ? AggroStats : Array.Empty<DashboardMobDetail>();
    public IReadOnlyList<DashboardMobDetail> VisibleSpawnStats => _isExpanded ? SpawnStats : Array.Empty<DashboardMobDetail>();
    public ICommand ToggleExpandCommand { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandGlyph)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandChevronGlyph)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleOverviewStats)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleCombatStats)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleAggroStats)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleSpawnStats)));
        }
    }

    public string ExpandGlyph => IsExpanded ? "▾" : "▸";
    public string ExpandChevronGlyph => IsExpanded ? "\uF077" : "\uF078";
}

internal sealed class DashboardPanelViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly IImage? FameIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/fame.png");
    private static readonly IImage? ReSpecIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/respec.png");
    private static readonly IImage? SilverIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/silver.png");
    private static readonly IImage? MightIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/might.png");
    private static readonly IImage? FavorIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/favor.png");
    private static readonly IImage? EmptyIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/empty_icon.png");
    private static readonly IImage? DefaultChestIcon = LinuxAssetBitmapCache.TryGetOrLoad("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/goldchest.png", decodeWidth: 64);
    private static readonly IImage? QualityGoodBorder = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/quality_border_good.png");
    private static readonly IImage? QualityOutstandingBorder = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/quality_border_outstanding.png");
    private static readonly IImage? QualityExcellentBorder = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/quality_border_excellent.png");
    private static readonly IImage? QualityMasterpieceBorder = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/quality_border_masterpiece.png");

    private readonly Func<DateTime> _utcNow;
    private readonly TimeZoneInfo _timeZone;
    private readonly SemaphoreSlim _hostGate = new(1, 1);
    private readonly Action<bool>? _onResetOnMapChangeChanged;
    private readonly Action? _onLegacyResetRequested;
    private readonly DelegateCommand _resetSessionCommand;
    private readonly DelegateCommand _deleteSessionCommand;

    private DashboardSessionHost? _host;
    private LinuxLiveDashboardEvidenceBridge? _evidenceBridge;
    private AlbionServerLocation _activeServer = AlbionServerLocation.Unknown;
    private DashboardSessionHostSnapshot _hostSnapshot = new([], [], null, null, [], false, false, false, null);
    private long _hostSnapshotVersion;
    private long _appliedHostSnapshotVersion;
    private DashboardSessionStatisticsSnapshot? _projection;
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private MobCatalog _mobCatalog = MobCatalog.Empty;
    private DashboardWorldCatalog _dashboardWorldCatalog = new([]);
    private DashboardMobCatalog _dashboardMobCatalog = new([], hasDashboardMetadata: false);
    private Func<int, long> _resolveUnitPrice = _ => 0L;
    private string _currentLocalPlayerName = string.Empty;
    private DateTime? _overrideNowUtc;
    private bool _suppressSelectionCallbacks;
    private bool _disposed;

    private int _selectedTabIndex;
    private DashboardRangeFilterItem _selectedChartRange;
    private DashboardContentFilterItem _selectedContentFilter;
    private DashboardSessionFilterItem? _selectedSessionFilter;
    private DashboardFactionOptionItem _selectedFaction;
    private bool _resetOnMapChange;
    private string _mobSearchText = string.Empty;
    private DashboardMobFilter? _selectedMobTypeCategory;
    private DashboardMobFilter? _selectedMobFaction;

    // Collapsible sections
    private bool _isFactionSectionExpanded = true;
    private bool _isContentRankingExpanded = true;
    private bool _isSilverRankingExpanded = true;
    private bool _isLootedChestsExpanded = true;
    private bool _isImportantLootExpanded = true;
    private bool _isLootValueDistributionExpanded = true;
    private bool _isLootTierEnchantmentExpanded = true;
    private bool _isTopLootAreasExpanded = true;
    private bool _isHistoryChartExpanded = true;
    private bool _isKillLocationsExpanded = true;
    private bool _isDeathLocationsExpanded = true;
    private bool _isRecentCombatExpanded = true;
    private bool _isKillsDeathsExpanded = true;
    private bool _isEconomyReSpecExpanded = true;
    private bool _isEconomyRepairExpanded = true;
    private bool _isEconomyRefineExpanded = true;
    private bool _isEconomyAwakenExpanded = true;

    // Capture bridge (optional Linux desktop host actions)
    private bool _isTrackingLive;
    private string _captureStatusText = string.Empty;

    // Summary cards
    private DashboardSummaryCardViewModel _fameCard;
    private DashboardSummaryCardViewModel _reSpecCard;
    private DashboardSummaryCardViewModel _silverCard;
    private DashboardSummaryCardViewModel _mightCard;
    private DashboardSummaryCardViewModel _favorCard;
    private DashboardSummaryCardViewModel _sessionTimeCard;
    private DashboardSummaryCardViewModel _factionPointsCard;
    private DashboardSummaryCardViewModel _factionStandingCard;
    private string _summaryComparisonText = string.Empty;

    private string _totalFameByContentText = "0";
    private string _totalSilverByContentText = "0";
    private Axis[] _historyXAxes = [new Axis { Labels = Array.Empty<string>() }];
    private string? _lastHistoryChartFingerprint;
    private string? _lastVisibleMobsFingerprint;
    private string? _lastMobTypeFiltersFingerprint;
    private string? _lastMobFactionFiltersFingerprint;
    private IReadOnlyList<DashboardMobRowViewModel> _visibleMobs = Array.Empty<DashboardMobRowViewModel>();
    private DashboardMobsSnapshot? _pendingMobsSnapshot;
    private CultureInfo _pendingMobsCulture = CultureInfo.CurrentCulture;
    private bool _visibleMobsDirty;
    private bool _mobsProjectionDeferred;

    // Loot KPIs
    private string _lootTotalValueText = "0";
    private string _lootDeltaText = "— 0.00%";
    private string _lootDeltaColorHex = "#A9B5C1";
    private string _lootAverageValueText = "0";
    private string _lootPerHourText = "0 / h";

    // Combat KPIs
    private string _combatKillsText = "0";
    private string _combatDeathsText = "0";
    private string _combatKnockoutsText = "0";
    private string _combatKnockedOutText = "0";
    private string _combatKillDeathRatioText = "0.00";
    private string _combatPlayerCorpseLootText = "0";
    private string _combatKillLootValueText = "0";
    private string _combatDeathLootValueText = "0";

    // Economy KPIs
    private string _economyReSpecPointsText = "0";
    private string _economyReSpecSilverCostText = "0";
    private string _economyReSpecAvgPerSessionText = "0";
    private string _economySpentReSpecText = "0";
    private bool _economyShowSpentReSpec;
    private string _economyRepairTotalText = "0";
    private string _economyRepairAvgPerSessionText = "0";
    private string _economyRepairHighestText = "0";
    private string _economyRepairTodayText = "0";
    private string _economyRepair7DaysText = "0";
    private string _economyRepair30DaysText = "0";
    private string _economyQualityRerollCostsText = "0";
    private string _economyTotalRerollCountText = "0";
    private string _economyAwakenWeaponCostsText = "0";
    private string _economyAwakenWeaponDeltaText = "→ 0 (0.0%)";
    private string _economyAwakenTraitsUpgradedText = "0";
    private string _economyAwakenTraitProcsText = "0";
    private string _economyReSpecDeltaText = "→ 0 (0.0%)";
    private string _economyRepairDeltaText = "→ 0 (0.0%)";
    private string _economyQualityDeltaText = "→ 0 (0.0%)";

    // Mobs KPIs
    private string _mostKilledMobName = "—";
    private string _mostKilledMobCountText = "0";
    private IImage? _mostKilledMobAvatar = EmptyIcon;
    private string _lastKilledMobName = "—";
    private string _lastKilledMobTimeText = "-";
    private IImage? _lastKilledMobAvatar = EmptyIcon;
    private string _totalMobsKilledText = "0";
    private string _totalMobsKilledPerHourText = "0 / h";
    private string _totalMobsKilledDeltaText = "→ 0 (0.0%)";
    private string _mobCountText = "0 / 0";

    private string _statusMessage = string.Empty;

    public DashboardPanelViewModel(
        DashboardTranslations translations,
        Func<DateTime>? utcNow = null,
        TimeZoneInfo? timeZone = null,
        Action<bool>? onResetOnMapChangeChanged = null,
        Action? onLegacyResetRequested = null,
        ICommand? startCaptureCommand = null,
        ICommand? stopCaptureCommand = null,
        ICommand? openExtendedWindowCommand = null)
    {
        Translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        _onResetOnMapChangeChanged = onResetOnMapChangeChanged;
        _onLegacyResetRequested = onLegacyResetRequested;
        StartCaptureCommand = startCaptureCommand;
        StopCaptureCommand = stopCaptureCommand;
        OpenExtendedWindowCommand = openExtendedWindowCommand;

        ChartRanges = DashboardTimeBuckets.DashboardDefaults
            .Select(option => new DashboardRangeFilterItem(option, FormatRangeOption(option)))
            .ToArray();
        _selectedChartRange = ChartRanges.FirstOrDefault(x =>
            x.Option.BucketCount == 24 && x.Option.Unit == DashboardChartRangeUnit.Hour)
            ?? ChartRanges[0];

        ContentFilters = new[] { new DashboardContentFilterItem(null, Translations.AllContent) }
            .Concat(DashboardContentClassifier.ContentTypes.Select(type =>
                new DashboardContentFilterItem(type, TranslateContentType(type))))
            .ToArray();
        _selectedContentFilter = ContentFilters[0];

        FactionOptions = DashboardSessionProjection.FactionOrder
            .Select(CreateFactionOption)
            .ToArray();
        _selectedFaction = FactionOptions[0];

        ChartSeriesFilters = new[]
        {
            new DashboardChartSeriesFilterItem(0, Translations.Fame, "#CF2026", true, RefreshProjection),
            new DashboardChartSeriesFilterItem(2, Translations.Silver, "#B7B7B7", true, RefreshProjection),
            new DashboardChartSeriesFilterItem(1, Translations.ReSpec, "#FBBA00", true, RefreshProjection),
            new DashboardChartSeriesFilterItem(4, Translations.FactionStanding, "#A1434F", false, RefreshProjection),
            new DashboardChartSeriesFilterItem(3, Translations.FactionPoints, "#80436C", false, RefreshProjection),
            new DashboardChartSeriesFilterItem(5, Translations.Might, "#60AEE2", false, RefreshProjection),
            new DashboardChartSeriesFilterItem(6, Translations.Favor, "#1D70A2", false, RefreshProjection)
        };

        _resetSessionCommand = new DelegateCommand(ExecuteResetSession);
        _deleteSessionCommand = new DelegateCommand(ExecuteDeleteSession, () => CanDeleteSelectedSession);

        ToggleFactionSectionCommand = new DelegateCommand(() => IsFactionSectionExpanded = !IsFactionSectionExpanded);
        ToggleContentRankingCommand = new DelegateCommand(() => IsContentRankingExpanded = !IsContentRankingExpanded);
        ToggleSilverRankingCommand = new DelegateCommand(() => IsSilverRankingExpanded = !IsSilverRankingExpanded);
        ToggleLootedChestsCommand = new DelegateCommand(() => IsLootedChestsExpanded = !IsLootedChestsExpanded);
        ToggleImportantLootCommand = new DelegateCommand(() => IsImportantLootExpanded = !IsImportantLootExpanded);
        ToggleLootValueDistributionCommand = new DelegateCommand(() => IsLootValueDistributionExpanded = !IsLootValueDistributionExpanded);
        ToggleLootTierEnchantmentCommand = new DelegateCommand(() => IsLootTierEnchantmentExpanded = !IsLootTierEnchantmentExpanded);
        ToggleTopLootAreasCommand = new DelegateCommand(() => IsTopLootAreasExpanded = !IsTopLootAreasExpanded);
        ToggleHistoryChartCommand = new DelegateCommand(() => IsHistoryChartExpanded = !IsHistoryChartExpanded);
        ToggleKillLocationsCommand = new DelegateCommand(() => IsKillLocationsExpanded = !IsKillLocationsExpanded);
        ToggleDeathLocationsCommand = new DelegateCommand(() => IsDeathLocationsExpanded = !IsDeathLocationsExpanded);
        ToggleRecentCombatCommand = new DelegateCommand(() => IsRecentCombatExpanded = !IsRecentCombatExpanded);
        ToggleKillsDeathsCommand = new DelegateCommand(() => IsKillsDeathsExpanded = !IsKillsDeathsExpanded);
        ToggleEconomyReSpecCommand = new DelegateCommand(() => IsEconomyReSpecExpanded = !IsEconomyReSpecExpanded);
        ToggleEconomyRepairCommand = new DelegateCommand(() => IsEconomyRepairExpanded = !IsEconomyRepairExpanded);
        ToggleEconomyRefineCommand = new DelegateCommand(() => IsEconomyRefineExpanded = !IsEconomyRefineExpanded);
        ToggleEconomyAwakenCommand = new DelegateCommand(() => IsEconomyAwakenExpanded = !IsEconomyAwakenExpanded);

        _fameCard = CreateEmptyCard(Translations.Fame, FameIcon);
        _reSpecCard = CreateEmptyCard(Translations.ReSpec, ReSpecIcon);
        _silverCard = CreateEmptyCard(Translations.Silver, SilverIcon);
        _mightCard = CreateEmptyCard(Translations.Might, MightIcon);
        _favorCard = CreateEmptyCard(Translations.Favor, FavorIcon);
        _sessionTimeCard = CreateEmptyCard(Translations.SessionTime, null);
        _factionPointsCard = CreateEmptyCard(Translations.FactionPoints, _selectedFaction.CoinIcon);
        _factionStandingCard = CreateEmptyCard(Translations.FactionStanding, _selectedFaction.FlagIcon);

        SessionFilters.Add(new DashboardSessionFilterItem(null, Translations.AllSessions, false));
        _selectedSessionFilter = SessionFilters[0];

        MobTypeCategoryFilters.Add(new DashboardMobFilter(string.Empty, Translations.AllMobTypes));
        _selectedMobTypeCategory = MobTypeCategoryFilters[0];
        MobFactionFilters.Add(new DashboardMobFilter(string.Empty, Translations.AllFactions));
        _selectedMobFaction = MobFactionFilters[0];

        RefreshProjection();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }
    public ICommand? StartCaptureCommand { get; }
    public ICommand? StopCaptureCommand { get; }
    public ICommand? OpenExtendedWindowCommand { get; }
    public bool HasCaptureControls => StartCaptureCommand is not null || StopCaptureCommand is not null;
    public bool HasExtendedWindowButton => OpenExtendedWindowCommand is not null;

    public IReadOnlyList<DashboardRangeFilterItem> ChartRanges { get; }
    public IReadOnlyList<DashboardContentFilterItem> ContentFilters { get; }
    public IReadOnlyList<DashboardFactionOptionItem> FactionOptions { get; }
    public IReadOnlyList<DashboardChartSeriesFilterItem> ChartSeriesFilters { get; }

    public ObservableCollection<DashboardSessionFilterItem> SessionFilters { get; } = [];
    public ObservableCollection<DashboardContentRankingRowViewModel> FameRankingItems { get; } = [];
    public ObservableCollection<DashboardContentRankingRowViewModel> SilverRankingItems { get; } = [];
    public ObservableCollection<DashboardLootedChestCardViewModel> LootedChestCards { get; } = [];
    public ObservableCollection<ISeries> HistorySeries { get; } = [];

    public ObservableCollection<DashboardLootBreakdownRowViewModel> ValueDistribution { get; } = [];
    public ObservableCollection<DashboardLootBreakdownRowViewModel> TierDistribution { get; } = [];
    public ObservableCollection<DashboardLootBreakdownRowViewModel> EnchantmentDistribution { get; } = [];
    public ObservableCollection<DashboardLootAreaRowViewModel> TopLootAreas { get; } = [];
    public ObservableCollection<DashboardLootItemRowViewModel> RecentLootItems { get; } = [];
    public ObservableCollection<DashboardLootItemRowViewModel> MostValuableLootItems { get; } = [];

    public ObservableCollection<DashboardCombatLocationRowViewModel> TopKillLocations { get; } = [];
    public ObservableCollection<DashboardCombatLocationRowViewModel> TopDeathLocations { get; } = [];
    public ObservableCollection<DashboardCombatEventRowViewModel> RecentCombatEvents { get; } = [];

    public ObservableCollection<DashboardQualityRerollRowViewModel> QualityRerollRows { get; } = [];

    public ObservableCollection<DashboardMobFilter> MobTypeCategoryFilters { get; } = [];
    public ObservableCollection<DashboardMobFilter> MobFactionFilters { get; } = [];
    public IReadOnlyList<DashboardMobRowViewModel> VisibleMobs
    {
        get
        {
            EnsureMobsProjectionLoaded();
            MaterializeVisibleMobsIfNeeded(notify: false);
            return _visibleMobs;
        }
        private set
        {
            if (SetField(ref _visibleMobs, value))
            {
                OnPropertyChanged(nameof(HasVisibleMobs));
            }
        }
    }

    public ICommand ResetSessionCommand => _resetSessionCommand;
    public ICommand DeleteSessionCommand => _deleteSessionCommand;
    public ICommand ToggleFactionSectionCommand { get; }
    public ICommand ToggleContentRankingCommand { get; }
    public ICommand ToggleSilverRankingCommand { get; }
    public ICommand ToggleLootedChestsCommand { get; }
    public ICommand ToggleImportantLootCommand { get; }
    public ICommand ToggleLootValueDistributionCommand { get; }
    public ICommand ToggleLootTierEnchantmentCommand { get; }
    public ICommand ToggleTopLootAreasCommand { get; }
    public ICommand ToggleHistoryChartCommand { get; }
    public ICommand ToggleKillLocationsCommand { get; }
    public ICommand ToggleDeathLocationsCommand { get; }
    public ICommand ToggleRecentCombatCommand { get; }
    public ICommand ToggleKillsDeathsCommand { get; }
    public ICommand ToggleEconomyReSpecCommand { get; }
    public ICommand ToggleEconomyRepairCommand { get; }
    public ICommand ToggleEconomyRefineCommand { get; }
    public ICommand ToggleEconomyAwakenCommand { get; }

    public DashboardSessionStatisticsSnapshot? CurrentProjection => _projection;

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetField(ref _selectedTabIndex, value) && value == 4)
            {
                EnsureMobsProjectionLoaded();
                MaterializeVisibleMobsIfNeeded(notify: true);
            }
        }
    }

    public DashboardRangeFilterItem SelectedChartRange
    {
        get => _selectedChartRange;
        set
        {
            if (value is not null && SetField(ref _selectedChartRange, value))
            {
                RefreshProjection();
            }
        }
    }

    public DashboardContentFilterItem SelectedContentFilter
    {
        get => _selectedContentFilter;
        set
        {
            if (value is not null && SetField(ref _selectedContentFilter, value))
            {
                RefreshProjection();
            }
        }
    }

    public DashboardSessionFilterItem? SelectedSessionFilter
    {
        get => _selectedSessionFilter;
        set
        {
            if (!ReferenceEquals(_selectedSessionFilter, value))
            {
                _selectedSessionFilter = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanDeleteSelectedSession));
                _deleteSessionCommand.RaiseCanExecuteChanged();
                if (!_suppressSelectionCallbacks)
                {
                    _ = SelectSessionAsync(value?.SessionId);
                }
            }
        }
    }

    public bool CanDeleteSelectedSession => SelectedSessionFilter?.CanDelete == true && SelectedSessionFilter.SessionId.HasValue;

    public DashboardFactionOptionItem SelectedFaction
    {
        get => _selectedFaction;
        set
        {
            if (value is not null && SetField(ref _selectedFaction, value))
            {
                RefreshProjection();
            }
        }
    }

    public bool ResetOnMapChange
    {
        get => _resetOnMapChange;
        set
        {
            if (SetField(ref _resetOnMapChange, value))
            {
                _onResetOnMapChangeChanged?.Invoke(value);
            }
        }
    }

    public void SyncResetOnMapChangeFromParent(bool value)
    {
        SetField(ref _resetOnMapChange, value, nameof(ResetOnMapChange));
    }

    public bool IsTrackingLive
    {
        get => _isTrackingLive;
        set => SetField(ref _isTrackingLive, value);
    }

    public string CaptureStatusText
    {
        get => _captureStatusText;
        set
        {
            if (SetField(ref _captureStatusText, value))
            {
                OnPropertyChanged(nameof(HasCaptureStatusText));
            }
        }
    }

    public bool HasCaptureStatusText => !string.IsNullOrWhiteSpace(_captureStatusText);

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetField(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);

    // Collapsible sections (FontAwesome SolidMinus / SolidPlus matching WPF)
    public bool IsFactionSectionExpanded { get => _isFactionSectionExpanded; set { if (SetField(ref _isFactionSectionExpanded, value)) OnPropertyChanged(nameof(FactionSectionGlyph)); } }
    public string FactionSectionGlyph => IsFactionSectionExpanded ? "\uF068" : "\uF067";
    public bool IsContentRankingExpanded { get => _isContentRankingExpanded; set { if (SetField(ref _isContentRankingExpanded, value)) OnPropertyChanged(nameof(ContentRankingGlyph)); } }
    public string ContentRankingGlyph => IsContentRankingExpanded ? "\uF068" : "\uF067";
    public bool IsSilverRankingExpanded { get => _isSilverRankingExpanded; set { if (SetField(ref _isSilverRankingExpanded, value)) OnPropertyChanged(nameof(SilverRankingGlyph)); } }
    public string SilverRankingGlyph => IsSilverRankingExpanded ? "\uF068" : "\uF067";
    public bool IsLootedChestsExpanded { get => _isLootedChestsExpanded; set { if (SetField(ref _isLootedChestsExpanded, value)) OnPropertyChanged(nameof(LootedChestsGlyph)); } }
    public string LootedChestsGlyph => IsLootedChestsExpanded ? "\uF068" : "\uF067";
    public bool IsImportantLootExpanded { get => _isImportantLootExpanded; set { if (SetField(ref _isImportantLootExpanded, value)) OnPropertyChanged(nameof(ImportantLootGlyph)); } }
    public string ImportantLootGlyph => IsImportantLootExpanded ? "\uF068" : "\uF067";
    public bool IsLootValueDistributionExpanded { get => _isLootValueDistributionExpanded; set { if (SetField(ref _isLootValueDistributionExpanded, value)) OnPropertyChanged(nameof(LootValueDistributionGlyph)); } }
    public string LootValueDistributionGlyph => IsLootValueDistributionExpanded ? "\uF068" : "\uF067";
    public bool IsLootTierEnchantmentExpanded { get => _isLootTierEnchantmentExpanded; set { if (SetField(ref _isLootTierEnchantmentExpanded, value)) OnPropertyChanged(nameof(LootTierEnchantmentGlyph)); } }
    public string LootTierEnchantmentGlyph => IsLootTierEnchantmentExpanded ? "\uF068" : "\uF067";
    public bool IsTopLootAreasExpanded { get => _isTopLootAreasExpanded; set { if (SetField(ref _isTopLootAreasExpanded, value)) OnPropertyChanged(nameof(TopLootAreasGlyph)); } }
    public string TopLootAreasGlyph => IsTopLootAreasExpanded ? "\uF068" : "\uF067";
    public bool IsHistoryChartExpanded { get => _isHistoryChartExpanded; set { if (SetField(ref _isHistoryChartExpanded, value)) OnPropertyChanged(nameof(HistoryChartGlyph)); } }
    public string HistoryChartGlyph => IsHistoryChartExpanded ? "\uF068" : "\uF067";
    public bool IsKillLocationsExpanded { get => _isKillLocationsExpanded; set { if (SetField(ref _isKillLocationsExpanded, value)) OnPropertyChanged(nameof(KillLocationsGlyph)); } }
    public string KillLocationsGlyph => IsKillLocationsExpanded ? "\uF068" : "\uF067";
    public bool IsDeathLocationsExpanded { get => _isDeathLocationsExpanded; set { if (SetField(ref _isDeathLocationsExpanded, value)) OnPropertyChanged(nameof(DeathLocationsGlyph)); } }
    public string DeathLocationsGlyph => IsDeathLocationsExpanded ? "\uF068" : "\uF067";
    public bool IsRecentCombatExpanded { get => _isRecentCombatExpanded; set { if (SetField(ref _isRecentCombatExpanded, value)) OnPropertyChanged(nameof(RecentCombatGlyph)); } }
    public string RecentCombatGlyph => IsRecentCombatExpanded ? "\uF068" : "\uF067";
    public bool IsKillsDeathsExpanded { get => _isKillsDeathsExpanded; set { if (SetField(ref _isKillsDeathsExpanded, value)) OnPropertyChanged(nameof(KillsDeathsGlyph)); } }
    public string KillsDeathsGlyph => IsKillsDeathsExpanded ? "\uF068" : "\uF067";
    public bool IsEconomyReSpecExpanded { get => _isEconomyReSpecExpanded; set { if (SetField(ref _isEconomyReSpecExpanded, value)) OnPropertyChanged(nameof(EconomyReSpecGlyph)); } }
    public string EconomyReSpecGlyph => IsEconomyReSpecExpanded ? "\uF068" : "\uF067";
    public bool IsEconomyRepairExpanded { get => _isEconomyRepairExpanded; set { if (SetField(ref _isEconomyRepairExpanded, value)) OnPropertyChanged(nameof(EconomyRepairGlyph)); } }
    public string EconomyRepairGlyph => IsEconomyRepairExpanded ? "\uF068" : "\uF067";
    public bool IsEconomyRefineExpanded { get => _isEconomyRefineExpanded; set { if (SetField(ref _isEconomyRefineExpanded, value)) OnPropertyChanged(nameof(EconomyRefineGlyph)); } }
    public string EconomyRefineGlyph => IsEconomyRefineExpanded ? "\uF068" : "\uF067";
    public bool IsEconomyAwakenExpanded { get => _isEconomyAwakenExpanded; set { if (SetField(ref _isEconomyAwakenExpanded, value)) OnPropertyChanged(nameof(EconomyAwakenGlyph)); } }
    public string EconomyAwakenGlyph => IsEconomyAwakenExpanded ? "\uF068" : "\uF067";

    // Tab 1 (Overview) properties
    public DashboardSummaryCardViewModel FameCard { get => _fameCard; private set => SetField(ref _fameCard, value); }
    public DashboardSummaryCardViewModel ReSpecCard { get => _reSpecCard; private set => SetField(ref _reSpecCard, value); }
    public DashboardSummaryCardViewModel SilverCard { get => _silverCard; private set => SetField(ref _silverCard, value); }
    public DashboardSummaryCardViewModel MightCard { get => _mightCard; private set => SetField(ref _mightCard, value); }
    public DashboardSummaryCardViewModel FavorCard { get => _favorCard; private set => SetField(ref _favorCard, value); }
    public DashboardSummaryCardViewModel SessionTimeCard { get => _sessionTimeCard; private set => SetField(ref _sessionTimeCard, value); }
    public DashboardSummaryCardViewModel FactionPointsCard { get => _factionPointsCard; private set => SetField(ref _factionPointsCard, value); }
    public DashboardSummaryCardViewModel FactionStandingCard { get => _factionStandingCard; private set => SetField(ref _factionStandingCard, value); }
    public string SummaryComparisonText { get => _summaryComparisonText; private set => SetField(ref _summaryComparisonText, value); }
    public string TotalFameByContentText { get => _totalFameByContentText; private set => SetField(ref _totalFameByContentText, value); }
    public string TotalSilverByContentText { get => _totalSilverByContentText; private set => SetField(ref _totalSilverByContentText, value); }
    public bool HasFameRanking => FameRankingItems.Count > 0;
    public bool HasSilverRanking => SilverRankingItems.Count > 0;
    public Axis[] HistoryXAxes { get => _historyXAxes; private set => SetField(ref _historyXAxes, value); }

    // Tab 2 (Loot) properties
    public string LootTotalValueText { get => _lootTotalValueText; private set => SetField(ref _lootTotalValueText, value); }
    public string LootDeltaText { get => _lootDeltaText; private set => SetField(ref _lootDeltaText, value); }
    public string LootDeltaColorHex { get => _lootDeltaColorHex; private set => SetField(ref _lootDeltaColorHex, value); }
    public string LootAverageValueText { get => _lootAverageValueText; private set => SetField(ref _lootAverageValueText, value); }
    public string LootPerHourText { get => _lootPerHourText; private set => SetField(ref _lootPerHourText, value); }
    public bool HasTopLootAreas => TopLootAreas.Count > 0;
    public bool HasRecentLootItems => RecentLootItems.Count > 0;
    public bool HasMostValuableLootItems => MostValuableLootItems.Count > 0;

    // Tab 3 (Combat) properties
    public string CombatKillsText { get => _combatKillsText; private set => SetField(ref _combatKillsText, value); }
    public string CombatDeathsText { get => _combatDeathsText; private set => SetField(ref _combatDeathsText, value); }
    public string CombatKnockoutsText { get => _combatKnockoutsText; private set => SetField(ref _combatKnockoutsText, value); }
    public string CombatKnockedOutText { get => _combatKnockedOutText; private set => SetField(ref _combatKnockedOutText, value); }
    public string CombatKillDeathRatioText { get => _combatKillDeathRatioText; private set => SetField(ref _combatKillDeathRatioText, value); }
    public string CombatPlayerCorpseLootText { get => _combatPlayerCorpseLootText; private set => SetField(ref _combatPlayerCorpseLootText, value); }
    public string CombatKillLootValueText { get => _combatKillLootValueText; private set => SetField(ref _combatKillLootValueText, value); }
    public string CombatDeathLootValueText { get => _combatDeathLootValueText; private set => SetField(ref _combatDeathLootValueText, value); }
    public bool HasTopKillLocations => TopKillLocations.Count > 0;
    public bool HasTopDeathLocations => TopDeathLocations.Count > 0;
    public bool HasRecentCombatEvents => RecentCombatEvents.Count > 0;

    // Tab 4 (Economy) properties
    public string EconomyReSpecPointsText { get => _economyReSpecPointsText; private set => SetField(ref _economyReSpecPointsText, value); }
    public string EconomyReSpecSilverCostText { get => _economyReSpecSilverCostText; private set => SetField(ref _economyReSpecSilverCostText, value); }
    public string EconomyReSpecAvgPerSessionText { get => _economyReSpecAvgPerSessionText; private set => SetField(ref _economyReSpecAvgPerSessionText, value); }
    public string EconomySpentReSpecText { get => _economySpentReSpecText; private set => SetField(ref _economySpentReSpecText, value); }
    public bool EconomyShowSpentReSpec { get => _economyShowSpentReSpec; private set => SetField(ref _economyShowSpentReSpec, value); }
    public string EconomyRepairTotalText { get => _economyRepairTotalText; private set => SetField(ref _economyRepairTotalText, value); }
    public string EconomyRepairAvgPerSessionText { get => _economyRepairAvgPerSessionText; private set => SetField(ref _economyRepairAvgPerSessionText, value); }
    public string EconomyRepairHighestText { get => _economyRepairHighestText; private set => SetField(ref _economyRepairHighestText, value); }
    public string EconomyRepairTodayText { get => _economyRepairTodayText; private set => SetField(ref _economyRepairTodayText, value); }
    public string EconomyRepair7DaysText { get => _economyRepair7DaysText; private set => SetField(ref _economyRepair7DaysText, value); }
    public string EconomyRepair30DaysText { get => _economyRepair30DaysText; private set => SetField(ref _economyRepair30DaysText, value); }
    public string EconomyQualityRerollCostsText { get => _economyQualityRerollCostsText; private set => SetField(ref _economyQualityRerollCostsText, value); }
    public string EconomyTotalRerollCountText { get => _economyTotalRerollCountText; private set => SetField(ref _economyTotalRerollCountText, value); }
    public string EconomyAwakenWeaponCostsText { get => _economyAwakenWeaponCostsText; private set => SetField(ref _economyAwakenWeaponCostsText, value); }
    public string EconomyAwakenWeaponDeltaText { get => _economyAwakenWeaponDeltaText; private set => SetField(ref _economyAwakenWeaponDeltaText, value); }
    public string EconomyAwakenTraitsUpgradedText { get => _economyAwakenTraitsUpgradedText; private set => SetField(ref _economyAwakenTraitsUpgradedText, value); }
    public string EconomyAwakenTraitProcsText { get => _economyAwakenTraitProcsText; private set => SetField(ref _economyAwakenTraitProcsText, value); }
    public string EconomyReSpecDeltaText { get => _economyReSpecDeltaText; private set => SetField(ref _economyReSpecDeltaText, value); }
    public string EconomyRepairDeltaText { get => _economyRepairDeltaText; private set => SetField(ref _economyRepairDeltaText, value); }
    public string EconomyQualityDeltaText { get => _economyQualityDeltaText; private set => SetField(ref _economyQualityDeltaText, value); }
    public int EconomyReSpecDetailColumns => EconomyShowSpentReSpec ? 3 : 2;

    // Tab 5 (Mobs) properties
    public string MostKilledMobName { get => _mostKilledMobName; private set => SetField(ref _mostKilledMobName, value); }
    public string MostKilledMobCountText { get => _mostKilledMobCountText; private set => SetField(ref _mostKilledMobCountText, value); }
    public IImage? MostKilledMobAvatar { get => _mostKilledMobAvatar; private set => SetField(ref _mostKilledMobAvatar, value); }
    public string LastKilledMobName { get => _lastKilledMobName; private set => SetField(ref _lastKilledMobName, value); }
    public string LastKilledMobTimeText { get => _lastKilledMobTimeText; private set => SetField(ref _lastKilledMobTimeText, value); }
    public IImage? LastKilledMobAvatar { get => _lastKilledMobAvatar; private set => SetField(ref _lastKilledMobAvatar, value); }
    public string TotalMobsKilledText { get => _totalMobsKilledText; private set => SetField(ref _totalMobsKilledText, value); }
    public string TotalMobsKilledPerHourText { get => _totalMobsKilledPerHourText; private set => SetField(ref _totalMobsKilledPerHourText, value); }
    public string TotalMobsKilledPerHourInline => $"({TotalMobsKilledPerHourText})";
    public string TotalMobsKilledDeltaText { get => _totalMobsKilledDeltaText; private set => SetField(ref _totalMobsKilledDeltaText, value); }
    public string MobCountText { get => _mobCountText; private set => SetField(ref _mobCountText, value); }
    public bool HasVisibleMobs => VisibleMobs.Count > 0;
    public string LootPerHourInline => $"({LootPerHourText})";

    public string MobSearchText
    {
        get => _mobSearchText;
        set
        {
            if (SetField(ref _mobSearchText, value ?? string.Empty))
            {
                RefreshProjection();
            }
        }
    }

    public DashboardMobFilter? SelectedMobTypeCategory
    {
        get => _selectedMobTypeCategory;
        set
        {
            if (SetField(ref _selectedMobTypeCategory, value) && !_suppressSelectionCallbacks)
            {
                RefreshProjection();
            }
        }
    }

    public DashboardMobFilter? SelectedMobFaction
    {
        get => _selectedMobFaction;
        set
        {
            if (SetField(ref _selectedMobFaction, value) && !_suppressSelectionCallbacks)
            {
                RefreshProjection();
            }
        }
    }

    public void SetCatalogs(
        ItemCatalog itemCatalog,
        WorldCatalog worldCatalog,
        DashboardMobCatalog? mobCatalog = null,
        DashboardWorldCatalog? dashboardWorldCatalog = null,
        MobCatalog? runtimeMobCatalog = null,
        Func<int, long>? resolveUnitPrice = null)
    {
        _itemCatalog = itemCatalog ?? ItemCatalog.Empty;
        _worldCatalog = worldCatalog ?? WorldCatalog.Empty;
        if (runtimeMobCatalog is not null)
        {
            _mobCatalog = runtimeMobCatalog;
        }

        if (dashboardWorldCatalog is not null)
        {
            _dashboardWorldCatalog = dashboardWorldCatalog;
        }

        if (mobCatalog is not null)
        {
            _dashboardMobCatalog = mobCatalog;
        }

        if (resolveUnitPrice is not null)
        {
            _resolveUnitPrice = resolveUnitPrice;
        }

        _evidenceBridge?.UpdateCatalogs(
            dashboardWorldCatalog,
            runtimeMobCatalog,
            resolveUnitPrice);

        RefreshProjection();
    }

    public bool HasActiveSession => _hostSnapshot.ActiveSession is not null;

    public void RefreshLiveSessionTime()
    {
        if (!_isHostTabActive || _overrideNowUtc is not null || _hostSnapshot.ActiveSession is null)
        {
            return;
        }

        var nowUtc = _utcNow();
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            nowUtc = nowUtc.ToUniversalTime();
        }

        var metric = DashboardSessionProjection.SessionTime(
            _hostSnapshot,
            nowUtc,
            _timeZone,
            SelectedChartRange.Option);
        var updatedCard = BuildDurationCard(
            Translations.SessionTime,
            metric,
            SummaryComparisonText,
            Translations.Culture);
        if (!Equals(SessionTimeCard, updatedCard))
        {
            SessionTimeCard = updatedCard;
        }
    }

    public void ReleaseMobsCatalogForMemory()
    {
        _dashboardMobCatalog = new([], hasDashboardMetadata: false);
        _pendingMobsSnapshot = null;
        _lastVisibleMobsFingerprint = null;
        _visibleMobsDirty = true;
        _mobsProjectionDeferred = true;
        if (_projection is not null)
        {
            _projection = _projection with { Mobs = null };
        }

        if (_visibleMobs.Count > 0)
        {
            VisibleMobs = Array.Empty<DashboardMobRowViewModel>();
        }
    }

    private bool _isHostTabActive = true;
    private bool _projectionRefreshPending;

    public bool IsHostTabActive
    {
        get => _isHostTabActive;
        set
        {
            if (_isHostTabActive == value)
            {
                return;
            }

            _isHostTabActive = value;
            if (value)
            {
                if (_projectionRefreshPending)
                {
                    _projectionRefreshPending = false;
                    RefreshProjection();
                }
                else if (_selectedTabIndex == 4 && _mobsProjectionDeferred)
                {
                    EnsureMobsProjectionLoaded();
                    MaterializeVisibleMobsIfNeeded(notify: true);
                }
            }
        }
    }

    public void SetLocalPlayerName(string? playerName)
    {
        var normalized = playerName?.Trim() ?? string.Empty;
        if (string.Equals(_currentLocalPlayerName, normalized, StringComparison.Ordinal))
        {
            return;
        }

        _currentLocalPlayerName = normalized;
        RefreshProjection();
    }

    /// <summary>
    /// Deterministic snapshot ingestion for tests or externally owned hosts.
    /// </summary>
    public void ApplyHostSnapshot(
        DashboardSessionHostSnapshot snapshot,
        DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _appliedHostSnapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
        _hostSnapshot = snapshot;
        _overrideNowUtc = nowUtc;
        RefreshProjection();
    }

    public async Task InitializeHostAsync(
        AlbionServerLocation server,
        string sessionDirectory,
        CancellationToken cancellationToken = default)
    {
        if (server is not (AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe))
        {
            return;
        }

        DashboardSessionHostSnapshot current;
        long snapshotVersion;
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is not null && _activeServer == server)
            {
                return;
            }

            if (_host is not null)
            {
                await _host.SaveAsync(cancellationToken).ConfigureAwait(false);
            }

            var store = new DashboardSessionRecordStore(sessionDirectory, server);
            var bridge = new LinuxLiveDashboardEvidenceBridge(
                _dashboardWorldCatalog,
                _mobCatalog,
                Translations.Culture,
                Translations.Translate,
                _resolveUnitPrice);
            var contextResolver = new DashboardEntryContextResolver(bridge.ResolveLocation);
            var lootProvider = new DashboardLootEntryProvider(
                bridge.ResolveLootArea,
                bridge.ResolveFallbackLootUnitPrice,
                bridge.ResolveTrackedChestRarity);
            var combatProvider = new DashboardCombatEntryProvider(
                bridge.ResolveLootArea,
                bridge.ResolveCombatParticipants);
            var mobsProvider = new DashboardMobsEntryProvider(bridge.ResolveMobKills);
            var host = new DashboardSessionHost(
                store,
                contextResolver.Resolve,
                lootProvider,
                combatProvider,
                mobsProvider,
                bridge.ResolveTrackingAllowed);
            await host.LoadAsync(_utcNow(), cancellationToken: cancellationToken).ConfigureAwait(false);
            _evidenceBridge = bridge;
            _host = host;
            _activeServer = server;
            current = host.Current;
            snapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
        }
        finally
        {
            _hostGate.Release();
        }

        await RunOnUiAsync(() =>
        {
            if (snapshotVersion < _appliedHostSnapshotVersion)
            {
                return;
            }

            _appliedHostSnapshotVersion = snapshotVersion;
            _hostSnapshot = current;
            _overrideNowUtc = null;
            RefreshProjection();
        }).ConfigureAwait(false);
    }

    public async Task SaveDurableStateAsync(CancellationToken cancellationToken = default)
    {
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is not null)
            {
                await _host.SaveAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _hostGate.Release();
        }
    }

    public async Task HandleLiveSnapshotAsync(
        TrackingPacketSnapshot snapshot,
        string? mainTrackingCharacterName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.IsNullOrWhiteSpace(snapshot.CurrentPlayer?.CharacterName))
        {
            _currentLocalPlayerName = snapshot.CurrentPlayer.CharacterName;
        }

        DashboardSessionHostSnapshot updated;
        long snapshotVersion;
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is null)
            {
                return;
            }

            _evidenceBridge?.PrepareForSnapshot(snapshot, mainTrackingCharacterName);
            try
            {
                updated = await _host.ApplyAsync(
                    snapshot,
                    _utcNow(),
                    ResetOnMapChange,
                    mainTrackingCharacterName,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _evidenceBridge?.ClearBatch();
            }

            snapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
        }
        finally
        {
            _hostGate.Release();
        }

        await RunOnUiAsync(() =>
        {
            if (snapshotVersion < _appliedHostSnapshotVersion)
            {
                return;
            }

            if (ReferenceEquals(_hostSnapshot, updated) && _overrideNowUtc is null)
            {
                return;
            }

            _appliedHostSnapshotVersion = snapshotVersion;
            _hostSnapshot = updated;
            _overrideNowUtc = null;
            if (_isHostTabActive)
            {
                _projectionRefreshPending = false;
                RefreshProjection();
            }
            else
            {
                _projectionRefreshPending = true;
            }
        }).ConfigureAwait(false);
    }

    public async Task SelectSessionAsync(Guid? sessionId, CancellationToken cancellationToken = default)
    {
        if (_host is not null)
        {
            DashboardSessionHostSnapshot? current = null;
            long snapshotVersion = 0;
            await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_host is not null)
                {
                    await _host.SelectAsync(sessionId, cancellationToken).ConfigureAwait(false);
                    current = _host.Current;
                    snapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
                }
            }
            finally
            {
                _hostGate.Release();
            }

            if (current is not null)
            {
                await RunOnUiAsync(() =>
                {
                    if (snapshotVersion < _appliedHostSnapshotVersion)
                    {
                        return;
                    }

                    _appliedHostSnapshotVersion = snapshotVersion;
                    _hostSnapshot = current;
                    RefreshProjection();
                }).ConfigureAwait(false);
                return;
            }
        }

        await RunOnUiAsync(() =>
        {
            _appliedHostSnapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
            _hostSnapshot = _hostSnapshot with { SelectedSessionId = sessionId };
            RefreshProjection();
        }).ConfigureAwait(false);
    }

    public async Task ResetSessionAsync(CancellationToken cancellationToken = default)
    {
        _onLegacyResetRequested?.Invoke();
        if (_host is null)
        {
            return;
        }

        DashboardSessionHostSnapshot? current = null;
        long snapshotVersion = 0;
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is not null)
            {
                await _host.ResetAsync(_utcNow(), cancellationToken).ConfigureAwait(false);
                current = _host.Current;
                snapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
            }
        }
        finally
        {
            _hostGate.Release();
        }

        if (current is not null)
        {
            await RunOnUiAsync(() =>
            {
                if (snapshotVersion < _appliedHostSnapshotVersion)
                {
                    return;
                }

                _appliedHostSnapshotVersion = snapshotVersion;
                _hostSnapshot = current;
                RefreshProjection();
            }).ConfigureAwait(false);
        }
    }

    public async Task DeleteSelectedSessionAsync(CancellationToken cancellationToken = default)
    {
        var selectedId = SelectedSessionFilter?.SessionId;
        if (!selectedId.HasValue || !CanDeleteSelectedSession)
        {
            return;
        }

        if (_host is not null)
        {
            DashboardSessionHostSnapshot? current = null;
            long snapshotVersion = 0;
            await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_host is not null)
                {
                    await _host.DeleteAsync(selectedId.Value, cancellationToken).ConfigureAwait(false);
                    current = _host.Current;
                    snapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
                }
            }
            finally
            {
                _hostGate.Release();
            }

            if (current is not null)
            {
                await RunOnUiAsync(() =>
                {
                    if (snapshotVersion < _appliedHostSnapshotVersion)
                    {
                        return;
                    }

                    _appliedHostSnapshotVersion = snapshotVersion;
                    _hostSnapshot = current;
                    RefreshProjection();
                }).ConfigureAwait(false);
                return;
            }
        }

        await RunOnUiAsync(() =>
        {
            var remainingFiles = _hostSnapshot.Files.Where(f => f.Session.Id != selectedId.Value).ToArray();
            var remainingChoices = _hostSnapshot.Choices.Where(c => c.SessionId != selectedId.Value).ToArray();
            _appliedHostSnapshotVersion = Interlocked.Increment(ref _hostSnapshotVersion);
            _hostSnapshot = _hostSnapshot with
            {
                Files = remainingFiles,
                Choices = remainingChoices,
                SelectedSessionId = null
            };
            RefreshProjection();
        }).ConfigureAwait(false);
    }

    public void RefreshProjection()
    {
        var nowUtc = _overrideNowUtc ?? _utcNow();
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            nowUtc = nowUtc.ToUniversalTime();
        }

        var selectedSeries = ChartSeriesFilters
            .Where(x => x.IsSelected)
            .Select(x => x.ValueType)
            .ToHashSet();

        var includeMobs = _isHostTabActive && _selectedTabIndex == 4;
        var scopes = includeMobs
            ? DashboardUpdateScope.All
            : DashboardUpdateScope.All & ~DashboardUpdateScope.Mobs;

        var culture = Translations.Culture;
        var snapshot = DashboardSessionProjection.Create(
            _hostSnapshot,
            nowUtc,
            _timeZone,
            culture,
            SelectedChartRange.Option,
            SelectedContentFilter.ContentType,
            SelectedFaction.FactionId,
            selectedSeries,
            Translations.AllSessions,
            ResolveLootCatalogItem,
            Translations.Translate,
            ResolveAreaName,
            TranslateWithValue,
            _currentLocalPlayerName,
            mobsCatalog: includeMobs && _dashboardMobCatalog.HasDashboardMetadata ? _dashboardMobCatalog : null,
            gameTranslate: key => _itemCatalog.TryGet(key, out var item) && item is not null
                ? item.GetLocalizedName(Translations.CultureName)
                : key,
            mobSearch: MobSearchText,
            mobType: SelectedMobTypeCategory?.Value,
            mobFaction: SelectedMobFaction?.Value,
            configuredMobCultureTag: Translations.CultureName,
            mobDateCulture: culture,
            scopes: scopes);

        _mobsProjectionDeferred = !includeMobs;
        _projection = snapshot;
        ApplyProjectionToViewModel(snapshot, culture, updateMobs: includeMobs);
    }

    private void EnsureMobsProjectionLoaded()
    {
        if (!_mobsProjectionDeferred)
        {
            return;
        }

        _mobsProjectionDeferred = false;
        var nowUtc = _overrideNowUtc ?? _utcNow();
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            nowUtc = nowUtc.ToUniversalTime();
        }

        var culture = Translations.Culture;
        var mobsSnapshot = DashboardSessionProjection.Create(
            _hostSnapshot,
            nowUtc,
            _timeZone,
            culture,
            SelectedChartRange.Option,
            SelectedContentFilter.ContentType,
            SelectedFaction.FactionId,
            null,
            Translations.AllSessions,
            ResolveLootCatalogItem,
            Translations.Translate,
            ResolveAreaName,
            TranslateWithValue,
            _currentLocalPlayerName,
            mobsCatalog: _dashboardMobCatalog.HasDashboardMetadata ? _dashboardMobCatalog : null,
            gameTranslate: key => _itemCatalog.TryGet(key, out var item) && item is not null
                ? item.GetLocalizedName(Translations.CultureName)
                : key,
            mobSearch: MobSearchText,
            mobType: SelectedMobTypeCategory?.Value,
            mobFaction: SelectedMobFaction?.Value,
            configuredMobCultureTag: Translations.CultureName,
            mobDateCulture: culture,
            scopes: DashboardUpdateScope.Mobs);
        UpdateMobsTab(mobsSnapshot.Mobs, culture);
    }

    private void ApplyProjectionToViewModel(DashboardSessionStatisticsSnapshot snapshot, CultureInfo culture, bool updateMobs)
    {
        var comparisonText = Translations.Translate(snapshot.ComparisonKey);
        if (string.Equals(comparisonText, snapshot.ComparisonKey, StringComparison.Ordinal))
        {
            comparisonText = snapshot.ComparisonKey.Replace('_', ' ').ToLowerInvariant();
        }

        SummaryComparisonText = comparisonText;

        var byType = snapshot.Summaries.ToDictionary(x => x.ValueType, x => x.Metric);

        FameCard = BuildMetricCard(Translations.Fame, byType.GetValueOrDefault(0), comparisonText, FameIcon, culture);
        ReSpecCard = BuildMetricCard(Translations.ReSpec, byType.GetValueOrDefault(1), comparisonText, ReSpecIcon, culture);
        SilverCard = BuildMetricCard(Translations.Silver, byType.GetValueOrDefault(2), comparisonText, SilverIcon, culture);
        MightCard = BuildMetricCard(Translations.Might, byType.GetValueOrDefault(5), comparisonText, MightIcon, culture);
        FavorCard = BuildMetricCard(Translations.Favor, byType.GetValueOrDefault(6), comparisonText, FavorIcon, culture);
        SessionTimeCard = BuildDurationCard(Translations.SessionTime, snapshot.SessionTime, comparisonText, culture);
        FactionPointsCard = BuildMetricCard(Translations.FactionPoints, byType.GetValueOrDefault(3), comparisonText, SelectedFaction.CoinIcon, culture);
        FactionStandingCard = BuildMetricCard(Translations.FactionStanding, byType.GetValueOrDefault(4), comparisonText, SelectedFaction.FlagIcon, culture);

        SyncSessionFilters(snapshot.Sessions, snapshot.SelectedSessionId);

        TotalFameByContentText = FormatShort(snapshot.TotalFameByContent, culture);
        TotalSilverByContentText = FormatShort(snapshot.TotalSilverByContent, culture);
        UpdateCollection(FameRankingItems, snapshot.FameRanking.Select(x => BuildRankingRow(x, culture)));
        UpdateCollection(SilverRankingItems, snapshot.SilverRanking.Select(x => BuildRankingRow(x, culture)));
        OnPropertyChanged(nameof(HasFameRanking));
        OnPropertyChanged(nameof(HasSilverRanking));

        UpdateCollection(LootedChestCards, snapshot.LootedChests.Select(x => BuildChestCard(x, culture)));
        UpdateHistoryChart(snapshot);
        UpdateLootTab(snapshot.Loot, culture);
        UpdateCombatTab(snapshot.Combat, culture);
        UpdateEconomyTab(snapshot.Economy, culture);
        if (updateMobs)
        {
            UpdateMobsTab(snapshot.Mobs, culture);
        }

        StatusMessage = !string.IsNullOrWhiteSpace(snapshot.Error)
            ? snapshot.Error!
            : string.Empty;
    }

    private void SyncSessionFilters(IReadOnlyList<DashboardSessionLabel> labels, Guid? selectedSessionId)
    {
        _suppressSelectionCallbacks = true;
        try
        {
            IEnumerable<DashboardSessionFilterItem> options = labels.Count == 0
                ? [new DashboardSessionFilterItem(null, Translations.AllSessions, false)]
                : labels.Select(label => new DashboardSessionFilterItem(
                    label.Choice.SessionId, label.Label, label.Choice.CanDelete));
            UpdateCollection(SessionFilters, options);
            var match = SessionFilters.FirstOrDefault(x => x.SessionId == selectedSessionId)
                ?? SessionFilters[0];
            SelectedSessionFilter = match;
        }
        finally
        {
            _suppressSelectionCallbacks = false;
        }
    }

    private void UpdateHistoryChart(DashboardSessionStatisticsSnapshot snapshot)
    {
        var fingerprint = BuildHistoryChartFingerprint(snapshot);
        if (string.Equals(_lastHistoryChartFingerprint, fingerprint, StringComparison.Ordinal))
        {
            return;
        }

        _lastHistoryChartFingerprint = fingerprint;

        var labels = snapshot.Buckets.Select(b => b.Label).ToArray();
        HistoryXAxes =
        [
            new Axis
            {
                Labels = labels,
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#A9B5C1")),
                TextSize = 11
            }
        ];

        HistorySeries.Clear();
        foreach (var series in snapshot.Series)
        {
            var filter = ChartSeriesFilters.FirstOrDefault(x => x.ValueType == series.ValueType);
            var name = filter?.DisplayName ?? $"Metric {series.ValueType}";
            var color = SKColor.Parse(filter?.ColorHex ?? "#3498DB");
            HistorySeries.Add(new LineSeries<double>
            {
                Name = name,
                Values = series.Values.ToArray(),
                Fill = null,
                GeometrySize = 4,
                Stroke = new SolidColorPaint(color, 2),
                GeometryStroke = new SolidColorPaint(color, 2),
                YToolTipLabelFormatter = point =>
                    Math.Round(point.Coordinate.PrimaryValue).ToString("N0", CultureInfo.CurrentCulture)
            });
        }
    }

    private string BuildHistoryChartFingerprint(DashboardSessionStatisticsSnapshot snapshot)
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append(snapshot.Buckets.Count).Append('|');
        foreach (var bucket in snapshot.Buckets)
        {
            sb.Append(bucket.Label).Append('\x1F');
        }

        sb.Append('|').Append(snapshot.Series.Count).Append('|');
        foreach (var series in snapshot.Series)
        {
            var filter = ChartSeriesFilters.FirstOrDefault(x => x.ValueType == series.ValueType);
            sb.Append(series.ValueType).Append(':')
              .Append(filter?.DisplayName ?? string.Empty).Append(':')
              .Append(filter?.ColorHex ?? "#3498DB").Append(':');
            foreach (var value in series.Values)
            {
                sb.Append(BitConverter.DoubleToInt64Bits(value)).Append(',');
            }

            sb.Append(';');
        }

        return sb.ToString();
    }

    private void UpdateLootTab(DashboardLootSnapshot? loot, CultureInfo culture)
    {
        if (loot is null)
        {
            LootTotalValueText = "0";
            LootDeltaText = "→ 0 (0.0%)";
            LootDeltaColorHex = "#B3BDC7";
            LootAverageValueText = "0";
            LootPerHourText = $"0/{Translations.HourAbbreviation}";
            OnPropertyChanged(nameof(LootPerHourInline));
            UpdateCollection(ValueDistribution, []);
            UpdateCollection(TierDistribution, []);
            UpdateCollection(EnchantmentDistribution, []);
            UpdateCollection(TopLootAreas, []);
            UpdateCollection(RecentLootItems, []);
            UpdateCollection(MostValuableLootItems, []);
        }
        else
        {
            LootTotalValueText = FormatShort(loot.TotalValueSummary.Value, culture);
            LootDeltaText = FormatDeltaWithAmount(loot.TotalValueSummary, culture);
            LootDeltaColorHex = ResolveDeltaColor(loot.TotalValueSummary);
            LootAverageValueText = FormatShort(loot.AverageValue, culture);
            LootPerHourText = $"{FormatShort(loot.LootPerHour, culture)}/{Translations.HourAbbreviation}";
            OnPropertyChanged(nameof(LootPerHourInline));

            UpdateCollection(ValueDistribution, loot.ValueDistribution.Select(x =>
                new DashboardLootBreakdownRowViewModel(
                    x.Name,
                    x.ItemCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.SharePercentage * 1.8, 0, 180),
                    "#3498DB")));

            UpdateCollection(TierDistribution, loot.TierDistribution.Select(x =>
                new DashboardLootBreakdownRowViewModel(
                    x.Name,
                    x.ItemCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.SharePercentage * 1.8, 0, 180),
                    "#9B59B6")));

            UpdateCollection(EnchantmentDistribution, loot.EnchantmentDistribution.Select(x =>
                new DashboardLootBreakdownRowViewModel(
                    x.Name,
                    x.ItemCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.SharePercentage * 1.8, 0, 180),
                    "#2ECC71")));

            UpdateCollection(TopLootAreas, loot.TopAreas.Select(x =>
                new DashboardLootAreaRowViewModel(
                    x.Name,
                    TryLoadRelativeAsset(x.IconSource),
                    x.ItemCount.ToString("N0", culture),
                    FormatShort(x.TotalValue, culture),
                    $"{FormatShort(x.LootPerHour, culture)} / {Translations.HourAbbreviation}",
                    FormatShort(x.LootPerMap, culture),
                    x.VisitCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%")));

            UpdateCollection(RecentLootItems, loot.RecentItems.Select(x => BuildLootItemRow(x, culture)));
            UpdateCollection(MostValuableLootItems, loot.MostValuableItems.Select(x => BuildLootItemRow(x, culture)));
        }

        OnPropertyChanged(nameof(HasTopLootAreas));
        OnPropertyChanged(nameof(HasRecentLootItems));
        OnPropertyChanged(nameof(HasMostValuableLootItems));
    }

    private void UpdateCombatTab(DashboardCombatSnapshot? combat, CultureInfo culture)
    {
        if (combat is null)
        {
            CombatKillsText = "0";
            CombatDeathsText = "0";
            CombatKnockoutsText = "0";
            CombatKnockedOutText = "0";
            CombatKillDeathRatioText = "0.00";
            CombatPlayerCorpseLootText = "0";
            CombatKillLootValueText = "0";
            CombatDeathLootValueText = "0";
            UpdateCollection(TopKillLocations, []);
            UpdateCollection(TopDeathLocations, []);
            UpdateCollection(RecentCombatEvents, []);
        }
        else
        {
            CombatKillsText = combat.KillCount.ToString("N0", culture);
            CombatDeathsText = combat.DeathCount.ToString("N0", culture);
            CombatKnockoutsText = combat.KnockoutCount.ToString("N0", culture);
            CombatKnockedOutText = combat.KnockedOutCount.ToString("N0", culture);
            CombatKillDeathRatioText = combat.KillDeathRatio.ToString("0.00", culture);
            CombatKillLootValueText = FormatShort(combat.TotalKillLootValue, culture);
            CombatDeathLootValueText = FormatShort(combat.TotalDeathLootValue, culture);
            CombatPlayerCorpseLootText = $"{CombatKillLootValueText} / {CombatDeathLootValueText}";

            UpdateCollection(TopKillLocations, combat.TopKillLocations.Select(x =>
                new DashboardCombatLocationRowViewModel(
                    x.Name,
                    TryLoadRelativeAsset(x.IconSource),
                    x.Count.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.BarPercentage * 1.4, 0, 140),
                    "#2ECC71",
                    FormatShort(x.EstimatedLootValue, culture))));

            UpdateCollection(TopDeathLocations, combat.TopDeathLocations.Select(x =>
                new DashboardCombatLocationRowViewModel(
                    x.Name,
                    TryLoadRelativeAsset(x.IconSource),
                    x.Count.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.BarPercentage * 1.4, 0, 140),
                    "#E74C3C",
                    FormatShort(x.EstimatedLootValue, culture))));

            UpdateCollection(RecentCombatEvents, combat.RecentEvents.Select(x =>
                new DashboardCombatEventRowViewModel(
                    x.RelativeTime,
                    x.Result,
                    x.IsPositiveResult,
                    x.MapName,
                    x.OpponentName,
                    x.Killer.Name,
                    x.Victim.Name,
                    FormatShort(x.EstimatedValue, culture))));
        }

        OnPropertyChanged(nameof(HasTopKillLocations));
        OnPropertyChanged(nameof(HasTopDeathLocations));
        OnPropertyChanged(nameof(HasRecentCombatEvents));
    }

    private void UpdateEconomyTab(DashboardEconomySnapshot? economy, CultureInfo culture)
    {
        if (economy is null)
        {
            EconomyReSpecPointsText = "0";
            EconomyReSpecSilverCostText = "0";
            EconomyReSpecAvgPerSessionText = "0";
            EconomySpentReSpecText = "0";
            EconomyShowSpentReSpec = false;
            EconomyRepairTotalText = "0";
            EconomyRepairAvgPerSessionText = "0";
            EconomyRepairHighestText = "0";
            EconomyRepairTodayText = "0";
            EconomyRepair7DaysText = "0";
            EconomyRepair30DaysText = "0";
            EconomyQualityRerollCostsText = "0";
            EconomyTotalRerollCountText = "0";
            EconomyAwakenWeaponCostsText = "0";
            EconomyAwakenWeaponDeltaText = "→ 0 (0.0%)";
            EconomyAwakenTraitsUpgradedText = "0";
            EconomyAwakenTraitProcsText = "0";
            EconomyReSpecDeltaText = "→ 0 (0.0%)";
            EconomyRepairDeltaText = "→ 0 (0.0%)";
            EconomyQualityDeltaText = "→ 0 (0.0%)";
            OnPropertyChanged(nameof(EconomyReSpecDetailColumns));
            UpdateCollection(QualityRerollRows, []);
            return;
        }

        var summaries = economy.Summaries.ToDictionary(x => x.ValueType, x => x.Metric);
        EconomyReSpecPointsText = FormatShort(economy.Values.ReSpec, culture);
        EconomyReSpecSilverCostText = FormatShort(economy.Values.ReSpecSilverCost, culture);
        EconomyReSpecAvgPerSessionText = FormatShort(economy.AverageReSpecSilverCostPerSession, culture);
        EconomySpentReSpecText = FormatShort(economy.Values.SpentReSpec, culture);
        EconomyShowSpentReSpec = economy.ShowSpentReSpec;
        OnPropertyChanged(nameof(EconomyReSpecDetailColumns));
        EconomyReSpecDeltaText = FormatDeltaWithAmount(summaries.GetValueOrDefault(1), culture);

        EconomyRepairTotalText = FormatShort(economy.Values.RepairCosts, culture);
        EconomyRepairAvgPerSessionText = FormatShort(economy.AverageRepairCostPerSession, culture);
        EconomyRepairHighestText = FormatShort(economy.Values.HighestRepairCost, culture);
        EconomyRepairTodayText = economy.RepairCounters.Today.ToString("N0", culture);
        EconomyRepair7DaysText = economy.RepairCounters.Last7Days.ToString("N0", culture);
        EconomyRepair30DaysText = economy.RepairCounters.Last30Days.ToString("N0", culture);
        EconomyRepairDeltaText = FormatDeltaWithAmount(summaries.GetValueOrDefault(7), culture);

        EconomyQualityRerollCostsText = FormatShort(economy.Values.ItemQualityRerollCosts, culture);
        EconomyTotalRerollCountText = economy.TotalItemQualityRerollCount.ToString("N0", culture);
        EconomyQualityDeltaText = FormatDeltaWithAmount(summaries.GetValueOrDefault(12), culture);

        UpdateCollection(QualityRerollRows, economy.QualityRerolls.Select(q =>
        {
            var (label, color, borderImage) = q.ItemQuality switch
            {
                1 => (Translations.GoodQuality, "#64B5F6", QualityGoodBorder),
                2 => (Translations.OutstandingQuality, "#B388FF", QualityOutstandingBorder),
                3 => (Translations.ExcellentQuality, "#FFB74D", QualityExcellentBorder),
                4 => (Translations.MasterpieceQuality, "#FFD54F", QualityMasterpieceBorder),
                _ => ($"Q{q.ItemQuality}", "#A9B5C1", QualityGoodBorder)
            };
            return new DashboardQualityRerollRowViewModel(
                label,
                color,
                q.Count.ToString("N0", culture),
                $"{q.Successful} / {q.Eligible}",
                $"{q.Percentage.ToString("0.0", culture)}%",
                borderImage);
        }));

        EconomyAwakenWeaponCostsText = FormatShort(economy.Values.AwakenedWeaponCosts, culture);
        EconomyAwakenTraitsUpgradedText = economy.Values.AwakenedWeaponTraitUpgradeCount.ToString("N0", culture);
        EconomyAwakenTraitProcsText = economy.Values.AwakenedWeaponTraitUpgradeProcCount.ToString("N0", culture);
        EconomyAwakenWeaponDeltaText = FormatDeltaWithAmount(summaries.GetValueOrDefault(15), culture);
    }

    private void UpdateMobsTab(DashboardMobsSnapshot? mobs, CultureInfo culture)
    {
        if (mobs is null)
        {
            MostKilledMobName = "—";
            MostKilledMobCountText = "0";
            MostKilledMobAvatar = EmptyIcon;
            LastKilledMobName = "—";
            LastKilledMobTimeText = "-";
            LastKilledMobAvatar = EmptyIcon;
            TotalMobsKilledText = "0";
            TotalMobsKilledPerHourText = $"0 /{Translations.HourAbbreviation}";
            OnPropertyChanged(nameof(TotalMobsKilledPerHourInline));
            TotalMobsKilledDeltaText = "→ 0 (0.0%)";
            MobCountText = "0 / 0";
            _pendingMobsSnapshot = null;
            _visibleMobsDirty = false;
            _lastVisibleMobsFingerprint = null;
            VisibleMobs = Array.Empty<DashboardMobRowViewModel>();
            return;
        }

        MostKilledMobName = string.IsNullOrWhiteSpace(mobs.MostKilledMob.MobName) ? "—" : mobs.MostKilledMob.MobName;
        MostKilledMobCountText = mobs.MostKilledMob.Kills.ToString("N0", culture);
        MostKilledMobAvatar = ResolveMobAvatar(mobs.MostKilledMob.UniqueName, mobs.MostKilledMob.FactionDisplay);
        LastKilledMobName = string.IsNullOrWhiteSpace(mobs.LastKilledMob.MobName) ? "—" : mobs.LastKilledMob.MobName;
        LastKilledMobTimeText = string.IsNullOrWhiteSpace(mobs.LastKilledMob.LastKilledDisplay) ? "-" : mobs.LastKilledMob.LastKilledDisplay;
        LastKilledMobAvatar = ResolveMobAvatar(mobs.LastKilledMob.UniqueName, mobs.LastKilledMob.FactionDisplay);
        TotalMobsKilledText = mobs.TotalKillsSummary.Value.ToString("N0", culture);
        TotalMobsKilledPerHourText = $"{mobs.TotalKillsSummary.ValuePerHour.ToString("N0", culture)} /{Translations.HourAbbreviation}";
        OnPropertyChanged(nameof(TotalMobsKilledPerHourInline));
        TotalMobsKilledDeltaText = FormatDeltaWithAmount(mobs.TotalKillsSummary, culture);
        MobCountText = mobs.MobCountText;

        _suppressSelectionCallbacks = true;
        try
        {
            var typeFiltersFingerprint = BuildMobFilterFingerprint(mobs.MobTypeCategoryFilters);
            if (!string.Equals(_lastMobTypeFiltersFingerprint, typeFiltersFingerprint, StringComparison.Ordinal))
            {
                _lastMobTypeFiltersFingerprint = typeFiltersFingerprint;
                UpdateCollection(MobTypeCategoryFilters, mobs.MobTypeCategoryFilters);
            }

            var selectedType = MobTypeCategoryFilters.FirstOrDefault(x =>
                string.Equals(x.Value, mobs.SelectedMobTypeCategory, StringComparison.OrdinalIgnoreCase))
                ?? MobTypeCategoryFilters.FirstOrDefault();
            SetField(ref _selectedMobTypeCategory, selectedType, nameof(SelectedMobTypeCategory));

            var factionFiltersFingerprint = BuildMobFilterFingerprint(mobs.FactionFilters);
            if (!string.Equals(_lastMobFactionFiltersFingerprint, factionFiltersFingerprint, StringComparison.Ordinal))
            {
                _lastMobFactionFiltersFingerprint = factionFiltersFingerprint;
                UpdateCollection(MobFactionFilters, mobs.FactionFilters);
            }

            var selectedFaction = MobFactionFilters.FirstOrDefault(x =>
                string.Equals(x.Value, mobs.SelectedFaction, StringComparison.OrdinalIgnoreCase))
                ?? MobFactionFilters.FirstOrDefault();
            SetField(ref _selectedMobFaction, selectedFaction, nameof(SelectedMobFaction));
        }
        finally
        {
            _suppressSelectionCallbacks = false;
        }

        _pendingMobsSnapshot = mobs;
        _pendingMobsCulture = culture;
        _visibleMobsDirty = true;

        if (_selectedTabIndex == 4)
        {
            MaterializeVisibleMobsIfNeeded(notify: true);
        }
    }

    private void MaterializeVisibleMobsIfNeeded(bool notify)
    {
        if (!_visibleMobsDirty)
        {
            return;
        }

        _visibleMobsDirty = false;
        var mobs = _pendingMobsSnapshot;
        var culture = _pendingMobsCulture;
        if (mobs is null)
        {
            _lastVisibleMobsFingerprint = null;
            if (notify)
            {
                VisibleMobs = Array.Empty<DashboardMobRowViewModel>();
            }
            else
            {
                _visibleMobs = Array.Empty<DashboardMobRowViewModel>();
            }

            return;
        }

        var visibleMobsFingerprint = BuildVisibleMobsFingerprint(mobs.VisibleMobs, culture);
        if (string.Equals(_lastVisibleMobsFingerprint, visibleMobsFingerprint, StringComparison.Ordinal))
        {
            return;
        }

        _lastVisibleMobsFingerprint = visibleMobsFingerprint;

        HashSet<string>? expandedUniqueNames = null;
        foreach (var existing in _visibleMobs)
        {
            if (existing.IsExpanded)
            {
                expandedUniqueNames ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                expandedUniqueNames.Add(existing.UniqueName);
            }
        }

        var rows = new DashboardMobRowViewModel[mobs.VisibleMobs.Count];
        for (var i = 0; i < mobs.VisibleMobs.Count; i++)
        {
            var item = mobs.VisibleMobs[i];
            var row = new DashboardMobRowViewModel(item, culture, ResolveMobAvatar(item.UniqueName, item.FactionDisplay));
            if (expandedUniqueNames is not null && expandedUniqueNames.Contains(item.UniqueName))
            {
                row.IsExpanded = true;
            }

            rows[i] = row;
        }

        if (notify)
        {
            VisibleMobs = rows;
        }
        else
        {
            _visibleMobs = rows;
        }
    }

    private static string BuildMobFilterFingerprint(IReadOnlyList<DashboardMobFilter> filters)
    {
        var sb = new System.Text.StringBuilder(filters.Count * 16);
        foreach (var filter in filters)
        {
            sb.Append(filter.Value).Append('=').Append(filter.Name).Append('\x1F');
        }

        return sb.ToString();
    }

    private static string BuildVisibleMobsFingerprint(IReadOnlyList<DashboardMobItem> items, CultureInfo culture)
    {
        var hash = new HashCode();
        hash.Add(items.Count);
        hash.Add(culture.Name, StringComparer.Ordinal);
        foreach (var item in items)
        {
            hash.Add(item.UniqueName, StringComparer.Ordinal);
            hash.Add(item.MobName, StringComparer.Ordinal);
            hash.Add(item.Kills);
            hash.Add(BitConverter.DoubleToInt64Bits(item.KillsPerHour));
            hash.Add(item.FirstAttackedDisplay, StringComparer.Ordinal);
        }

        return $"{items.Count}:{culture.Name}:{hash.ToHashCode()}";
    }

    private static IImage? ResolveMobAvatar(string? uniqueName, string? faction)
    {
        var key = (uniqueName ?? string.Empty).ToUpperInvariant();
        var fac = (faction ?? string.Empty).ToUpperInvariant();
        string? file = null;
        if (key.Contains("UNDEAD") || fac.Contains("UNDEAD")) file = "undead.png";
        else if (key.Contains("MORGANA") || fac.Contains("MORGANA")) file = "morgana.png";
        else if (key.Contains("KEEPER") || fac.Contains("KEEPER")) file = "keeper.png";
        else if (key.Contains("HERETIC") || fac.Contains("HERETIC")) file = "heretic.png";
        else if (key.Contains("AVALON") || fac.Contains("AVALON")) file = "avalon.png";
        else if (key.Contains("MISTS") || fac.Contains("MISTS")) file = "mists.png";
        else if (key.Contains("DEMON") || key.Contains("HELLGATE") || fac.Contains("DEMON")) file = "demon.png";
        else if (key.Contains("CORRUPTED")) file = "corrupted.png";
        if (file is not null)
        {
            var img = TryLoadAsset($"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/MobAvatars/{file}");
            if (img is not null)
            {
                return img;
            }
        }
        return EmptyIcon;
    }

    private DashboardLootCatalogItem? ResolveLootCatalogItem(int itemIndex)
    {
        if (!_itemCatalog.TryGet(itemIndex, out var item) || item is null)
        {
            return new DashboardLootCatalogItem(itemIndex, $"Item #{itemIndex}", 0, 0);
        }

        var localized = item.GetLocalizedName(Translations.CultureName);
        return new DashboardLootCatalogItem(item.Index, localized, item.Tier, item.EnchantmentLevel);
    }

    private string? ResolveAreaName(string areaIndex)
    {
        if (string.IsNullOrWhiteSpace(areaIndex))
        {
            return null;
        }

        var fromDashboardWorld = _dashboardWorldCatalog.Find(areaIndex)?.UniqueName;
        if (!string.IsNullOrWhiteSpace(fromDashboardWorld))
        {
            return fromDashboardWorld;
        }

        var resolved = _worldCatalog.ResolveDisplayName(areaIndex, null, Translations.Translate);
        return string.IsNullOrWhiteSpace(resolved) || string.Equals(resolved, areaIndex, StringComparison.Ordinal)
            ? null
            : resolved;
    }

    private string TranslateWithValue(string key, string value)
    {
        var translated = Translations.Translate(key);
        return string.Equals(translated, key, StringComparison.Ordinal)
            ? key
            : translated.Replace("{value}", value, StringComparison.Ordinal);
    }

    private DashboardSummaryCardViewModel BuildMetricCard(
        string title,
        DashboardMetric? metric,
        string comparisonText,
        IImage? icon,
        CultureInfo culture)
    {
        if (metric is null)
        {
            return CreateEmptyCard(title, icon);
        }

        return new DashboardSummaryCardViewModel(
            title,
            FormatShort(metric.Value, culture),
            $"{FormatShort(metric.ValuePerHour, culture)} /{Translations.HourAbbreviation}",
            NormalizeIndicator(metric.ChangeIndicator),
            FormatShort(metric.ChangeAmount, culture),
            metric.PercentageText(culture),
            comparisonText,
            ResolveDeltaColor(metric),
            icon);
    }

    private DashboardSummaryCardViewModel BuildDurationCard(
        string title,
        DashboardMetric metric,
        string comparisonText,
        CultureInfo culture)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, metric.Value));
        var formatted = span.TotalHours >= 1
            ? $"{(int)span.TotalHours}h {span.Minutes}m"
            : $"{span.Minutes}m";
        return new DashboardSummaryCardViewModel(
            title,
            formatted,
            string.Empty,
            NormalizeIndicator(metric.ChangeIndicator),
            string.Empty,
            metric.PercentageText(culture),
            comparisonText,
            ResolveDeltaColor(metric),
            null,
            isDuration: true);
    }

    private static DashboardSummaryCardViewModel CreateEmptyCard(string title, IImage? icon)
        => new(title, "0", "0 /h", "→", "0", "0.0%", string.Empty, "#B3BDC7", icon);

    private static string NormalizeIndicator(string indicator)
        => string.IsNullOrWhiteSpace(indicator) || indicator == "—" || indicator == "-" ? "→" : indicator;

    private static string FormatDeltaWithAmount(DashboardMetric? metric, CultureInfo culture)
    {
        if (metric is null)
        {
            return "→ 0 (0.0%)";
        }

        return $"{NormalizeIndicator(metric.ChangeIndicator)} {FormatShort(metric.ChangeAmount, culture)} ({metric.PercentageText(culture)})";
    }

    private DashboardContentRankingRowViewModel BuildRankingRow(
        DashboardContentRanking ranking,
        CultureInfo culture)
    {
        return new DashboardContentRankingRowViewModel(
            ranking.Content,
            TranslateContentType(ranking.Content),
            FormatShort(ranking.Value, culture),
            $"{ranking.SharePercentage.ToString("0.0", culture)}%",
            Math.Clamp(ranking.BarPercentage * 1.8, 4, 180),
            ResolveContentBrushHex(ranking.Content));
    }

    private DashboardLootedChestCardViewModel BuildChestCard(
        DashboardLootedChestContent chest,
        CultureInfo culture)
    {
        return new DashboardLootedChestCardViewModel(
            chest.ContentType,
            TranslateContentType(chest.ContentType),
            TryLoadRelativeAsset(chest.ContentIconSource),
            TryLoadRelativeAsset(chest.ChestIconSource) ?? DefaultChestIcon,
            chest.ChestIconSize > 0 ? chest.ChestIconSize : 32,
            chest.TotalSummary.Value.ToString("N0", culture),
            FormatDeltaWithAmount(chest.TotalSummary, culture),
            ResolveDeltaColor(chest.TotalSummary),
            chest.Common,
            chest.Uncommon,
            chest.Rare,
            chest.Legendary,
            chest.AveragePerMap.ToString("0.00", culture));
    }

    private DashboardLootItemRowViewModel BuildLootItemRow(
        DashboardLootItem item,
        CultureInfo culture)
    {
        var tierText = item.Item.Tier > 0
            ? item.Item.Level > 0 ? $"T{item.Item.Tier}.{item.Item.Level}" : $"T{item.Item.Tier}"
            : string.Empty;
        return new DashboardLootItemRowViewModel(
            item.Item.Name,
            tierText,
            $"x{item.Quantity}",
            item.ShowQuantity,
            FormatShort(item.DisplayValue, culture),
            item.LootedAtLocal.ToString("t", culture));
    }

    private DashboardFactionOptionItem CreateFactionOption(int factionId)
    {
        var (name, slug) = factionId switch
        {
            1 => (Translations.Bridgewatch, "bridgewatch"),
            2 => (Translations.Lymhurst, "lymhurst"),
            3 => (Translations.FortSterling, "fortsterling"),
            4 => (Translations.Martlock, "martlock"),
            5 => (Translations.Thetford, "thetford"),
            _ => (Translations.Caerleon, "caerleon")
        };

        return new DashboardFactionOptionItem(
            factionId,
            name,
            TryLoadAsset($"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/seal_{slug}.png"),
            TryLoadAsset($"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/factioncoin_{slug}.png"),
            TryLoadAsset($"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/factionflag_{slug}.png"));
    }

    private string FormatRangeOption(DashboardChartRangeOption option) => option.Unit switch
    {
        DashboardChartRangeUnit.Minute => $"{option.BucketCount} min",
        DashboardChartRangeUnit.Hour => option.BucketCount == 1
            ? $"1 {Translations.HourAbbreviation}"
            : $"{option.BucketCount} {Translations.Hours}",
        DashboardChartRangeUnit.Day => option.BucketCount == 7
            ? Translations.Last7Days
            : option.BucketCount == 30
                ? Translations.Last30Days
                : $"{option.BucketCount} {Translations.Days}",
        _ => option.BucketCount.ToString(Translations.Culture)
    };

    private string TranslateContentType(DashboardContentType type)
    {
        var key = DashboardContentClassifier.TranslationKey(type);
        var translated = Translations.Translate(key);
        return string.Equals(translated, key, StringComparison.Ordinal)
            ? type.ToString()
            : translated;
    }

    private static string ResolveDeltaColor(DashboardMetric metric) =>
        metric.IsIncrease ? "#35DB6C" : metric.IsDecrease ? "#FC6163" : "#B3BDC7";

    private static string ResolveContentBrushHex(DashboardContentType content) => content switch
    {
        DashboardContentType.SoloDungeon => "#2ECC71",
        DashboardContentType.StandardDungeon => "#3498DB",
        DashboardContentType.AvalonDungeon => "#F1C40F",
        DashboardContentType.StaticDungeon => "#1ABC9C",
        DashboardContentType.AvalonianRoads => "#D4AC0D",
        DashboardContentType.HellGate => "#E74C3C",
        DashboardContentType.CorruptedDungeon => "#C0392B",
        DashboardContentType.Expedition => "#5DADE2",
        DashboardContentType.Mists => "#9B59B6",
        DashboardContentType.MistsDungeon => "#8E44AD",
        DashboardContentType.AbyssalDepths => "#E67E22",
        DashboardContentType.AncientLands => "#F39C12",
        DashboardContentType.OpenWorld => "#27AE60",
        DashboardContentType.Arena => "#2980B9",
        _ => "#7F8C8D"
    };

    private static string FormatShort(double value, CultureInfo culture)
    {
        var abs = Math.Abs(value);
        if (abs >= 1_000_000_000)
        {
            return (value / 1_000_000_000d).ToString("0.##", culture) + "B";
        }

        if (abs >= 1_000_000)
        {
            return (value / 1_000_000d).ToString("0.##", culture) + "M";
        }

        if (abs >= 10_000)
        {
            return (value / 1_000d).ToString("0.#", culture) + "K";
        }

        return Math.Round(value).ToString("N0", culture);
    }

    private static IImage? TryLoadRelativeAsset(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        var trimmed = relativePath.TrimStart('/');
        return TryLoadAsset($"avares://StatisticsAnalysisTool.LinuxDesktop/{trimmed}");
    }

    private static IImage? TryLoadAsset(string uri)
    {
        return LinuxAssetBitmapCache.TryGetOrLoad(uri, decodeWidth: 64);
    }

    private static void UpdateCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        var index = 0;
        foreach (var item in items)
        {
            if (index == target.Count)
            {
                target.Add(item);
            }
            else if (!EqualityComparer<T>.Default.Equals(target[index], item))
            {
                target[index] = item;
            }

            index++;
        }

        while (target.Count > index)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private static async Task RunOnUiAsync(Action action)
    {
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(action);
    }

    private async void ExecuteResetSession()
    {
        try
        {
            await ResetSessionAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => StatusMessage = ex.Message).ConfigureAwait(false);
        }
    }

    private async void ExecuteDeleteSession()
    {
        try
        {
            await DeleteSelectedSessionAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => StatusMessage = ex.Message).ConfigureAwait(false);
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_host is { } host)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                Task.Run(() => host.SaveAsync(cts.Token), cts.Token)
                    .Wait(TimeSpan.FromSeconds(3));
            }
        }
        catch
        {
            // Ignore shutdown flush failures on dispose.
        }
    }
}
