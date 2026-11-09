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

internal sealed class DashboardSessionFilterItem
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

internal sealed class DashboardSummaryCardViewModel
{
    public DashboardSummaryCardViewModel(
        string title,
        string formattedValue,
        string formattedPerHour,
        string changeIndicator,
        string formattedPercentage,
        string comparisonText,
        string deltaColorHex,
        IImage? icon = null)
    {
        Title = title;
        FormattedValue = formattedValue;
        FormattedPerHour = formattedPerHour;
        ChangeIndicator = changeIndicator;
        FormattedPercentage = formattedPercentage;
        ComparisonText = comparisonText;
        DeltaColorHex = deltaColorHex;
        Icon = icon;
    }

    public string Title { get; }
    public string FormattedValue { get; }
    public string FormattedPerHour { get; }
    public string ChangeIndicator { get; }
    public string FormattedPercentage { get; }
    public string ComparisonText { get; }
    public string DeltaColorHex { get; }
    public IImage? Icon { get; }
    public string DeltaDisplay => $"{ChangeIndicator} {FormattedPercentage}";
    public bool HasPerHour => !string.IsNullOrWhiteSpace(FormattedPerHour);
}

internal sealed class DashboardContentRankingRowViewModel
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

internal sealed class DashboardLootedChestCardViewModel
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

internal sealed class DashboardLootBreakdownRowViewModel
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

internal sealed class DashboardLootAreaRowViewModel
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

internal sealed class DashboardLootItemRowViewModel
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

internal sealed class DashboardCombatLocationRowViewModel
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

internal sealed class DashboardCombatEventRowViewModel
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

internal sealed class DashboardQualityRerollRowViewModel
{
    public DashboardQualityRerollRowViewModel(
        string qualityName,
        string colorHex,
        string countText,
        string successText,
        string percentageText)
    {
        QualityName = qualityName;
        ColorHex = colorHex;
        CountText = countText;
        SuccessText = successText;
        PercentageText = percentageText;
    }

    public string QualityName { get; }
    public string ColorHex { get; }
    public string CountText { get; }
    public string SuccessText { get; }
    public string PercentageText { get; }
}

internal sealed class DashboardMobRowViewModel : INotifyPropertyChanged
{
    private bool _isExpanded;

    public DashboardMobRowViewModel(DashboardMobItem item, CultureInfo culture)
    {
        UniqueName = item.UniqueName;
        MobName = item.MobName;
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
        KillsPerHourText = $"{item.KillsPerHour.ToString("N1", culture)} / h";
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
        }
    }

    public string ExpandGlyph => IsExpanded ? "▾" : "▸";
}

internal sealed class DashboardPanelViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly Dictionary<string, IImage?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly IImage? FameIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/fame.png");
    private static readonly IImage? ReSpecIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/respec.png");
    private static readonly IImage? SilverIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/silver.png");
    private static readonly IImage? MightIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/might.png");
    private static readonly IImage? FavorIcon = TryLoadAsset("avares://StatisticsAnalysisTool.LinuxDesktop/Resources/favor.png");

    private readonly Func<DateTime> _utcNow;
    private readonly TimeZoneInfo _timeZone;
    private readonly SemaphoreSlim _hostGate = new(1, 1);
    private readonly Action<bool>? _onResetOnMapChangeChanged;
    private readonly Action? _onLegacyResetRequested;
    private readonly DelegateCommand _resetSessionCommand;
    private readonly DelegateCommand _deleteSessionCommand;

    private DashboardSessionHost? _host;
    private AlbionServerLocation _activeServer = AlbionServerLocation.Unknown;
    private DashboardSessionHostSnapshot _hostSnapshot = new([], [], null, null, [], false, false, false, null);
    private DashboardSessionStatisticsSnapshot? _projection;
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private DashboardWorldCatalog _dashboardWorldCatalog = new([]);
    private DashboardMobCatalog _dashboardMobCatalog = new([], hasDashboardMetadata: false);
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
    private bool _isLootedChestsExpanded = true;
    private bool _isHistoryChartExpanded = true;
    private bool _isKillLocationsExpanded = true;
    private bool _isDeathLocationsExpanded = true;
    private bool _isRecentCombatExpanded = true;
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

    private string _totalFameByContentText = "0";
    private string _totalSilverByContentText = "0";
    private Axis[] _historyXAxes = [new Axis { Labels = Array.Empty<string>() }];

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
    private string _economyRepairTodayText = "0";
    private string _economyRepair7DaysText = "0";
    private string _economyRepair30DaysText = "0";
    private string _economyQualityRerollCostsText = "0";
    private string _economyTotalRerollCountText = "0";
    private string _economyAwakenWeaponCostsText = "0";
    private string _economyAwakenWeaponDeltaText = "— 0.00%";

    // Mobs KPIs
    private string _mostKilledMobName = "—";
    private string _mostKilledMobCountText = "0";
    private string _lastKilledMobName = "—";
    private string _lastKilledMobTimeText = "—";
    private string _totalMobsKilledText = "0";
    private string _totalMobsKilledPerHourText = "0 / h";
    private string _totalMobsKilledDeltaText = "— 0.00%";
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
            new DashboardChartSeriesFilterItem(0, Translations.Fame, "#4A90E2", true, RefreshProjection),
            new DashboardChartSeriesFilterItem(2, Translations.Silver, "#F1C40F", true, RefreshProjection),
            new DashboardChartSeriesFilterItem(1, Translations.ReSpec, "#9B59B6", true, RefreshProjection),
            new DashboardChartSeriesFilterItem(5, Translations.Might, "#E67E22", false, RefreshProjection),
            new DashboardChartSeriesFilterItem(6, Translations.Favor, "#2ECC71", false, RefreshProjection),
            new DashboardChartSeriesFilterItem(3, Translations.FactionPoints, "#E74C3C", false, RefreshProjection),
            new DashboardChartSeriesFilterItem(4, Translations.FactionStanding, "#1ABC9C", false, RefreshProjection)
        };

        _resetSessionCommand = new DelegateCommand(ExecuteResetSession);
        _deleteSessionCommand = new DelegateCommand(ExecuteDeleteSession, () => CanDeleteSelectedSession);

        ToggleFactionSectionCommand = new DelegateCommand(() => IsFactionSectionExpanded = !IsFactionSectionExpanded);
        ToggleContentRankingCommand = new DelegateCommand(() => IsContentRankingExpanded = !IsContentRankingExpanded);
        ToggleLootedChestsCommand = new DelegateCommand(() => IsLootedChestsExpanded = !IsLootedChestsExpanded);
        ToggleHistoryChartCommand = new DelegateCommand(() => IsHistoryChartExpanded = !IsHistoryChartExpanded);
        ToggleKillLocationsCommand = new DelegateCommand(() => IsKillLocationsExpanded = !IsKillLocationsExpanded);
        ToggleDeathLocationsCommand = new DelegateCommand(() => IsDeathLocationsExpanded = !IsDeathLocationsExpanded);
        ToggleRecentCombatCommand = new DelegateCommand(() => IsRecentCombatExpanded = !IsRecentCombatExpanded);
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
    public ObservableCollection<DashboardMobRowViewModel> VisibleMobs { get; } = [];

    public ICommand ResetSessionCommand => _resetSessionCommand;
    public ICommand DeleteSessionCommand => _deleteSessionCommand;
    public ICommand ToggleFactionSectionCommand { get; }
    public ICommand ToggleContentRankingCommand { get; }
    public ICommand ToggleLootedChestsCommand { get; }
    public ICommand ToggleHistoryChartCommand { get; }
    public ICommand ToggleKillLocationsCommand { get; }
    public ICommand ToggleDeathLocationsCommand { get; }
    public ICommand ToggleRecentCombatCommand { get; }
    public ICommand ToggleEconomyReSpecCommand { get; }
    public ICommand ToggleEconomyRepairCommand { get; }
    public ICommand ToggleEconomyRefineCommand { get; }
    public ICommand ToggleEconomyAwakenCommand { get; }

    public DashboardSessionStatisticsSnapshot? CurrentProjection => _projection;

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetField(ref _selectedTabIndex, value);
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
            if (SetField(ref _selectedSessionFilter, value))
            {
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

    // Collapsible sections
    public bool IsFactionSectionExpanded { get => _isFactionSectionExpanded; set { if (SetField(ref _isFactionSectionExpanded, value)) OnPropertyChanged(nameof(FactionSectionGlyph)); } }
    public string FactionSectionGlyph => IsFactionSectionExpanded ? "▾" : "▸";
    public bool IsContentRankingExpanded { get => _isContentRankingExpanded; set { if (SetField(ref _isContentRankingExpanded, value)) OnPropertyChanged(nameof(ContentRankingGlyph)); } }
    public string ContentRankingGlyph => IsContentRankingExpanded ? "▾" : "▸";
    public bool IsLootedChestsExpanded { get => _isLootedChestsExpanded; set { if (SetField(ref _isLootedChestsExpanded, value)) OnPropertyChanged(nameof(LootedChestsGlyph)); } }
    public string LootedChestsGlyph => IsLootedChestsExpanded ? "▾" : "▸";
    public bool IsHistoryChartExpanded { get => _isHistoryChartExpanded; set { if (SetField(ref _isHistoryChartExpanded, value)) OnPropertyChanged(nameof(HistoryChartGlyph)); } }
    public string HistoryChartGlyph => IsHistoryChartExpanded ? "▾" : "▸";
    public bool IsKillLocationsExpanded { get => _isKillLocationsExpanded; set { if (SetField(ref _isKillLocationsExpanded, value)) OnPropertyChanged(nameof(KillLocationsGlyph)); } }
    public string KillLocationsGlyph => IsKillLocationsExpanded ? "▾" : "▸";
    public bool IsDeathLocationsExpanded { get => _isDeathLocationsExpanded; set { if (SetField(ref _isDeathLocationsExpanded, value)) OnPropertyChanged(nameof(DeathLocationsGlyph)); } }
    public string DeathLocationsGlyph => IsDeathLocationsExpanded ? "▾" : "▸";
    public bool IsRecentCombatExpanded { get => _isRecentCombatExpanded; set { if (SetField(ref _isRecentCombatExpanded, value)) OnPropertyChanged(nameof(RecentCombatGlyph)); } }
    public string RecentCombatGlyph => IsRecentCombatExpanded ? "▾" : "▸";
    public bool IsEconomyReSpecExpanded { get => _isEconomyReSpecExpanded; set { if (SetField(ref _isEconomyReSpecExpanded, value)) OnPropertyChanged(nameof(EconomyReSpecGlyph)); } }
    public string EconomyReSpecGlyph => IsEconomyReSpecExpanded ? "▾" : "▸";
    public bool IsEconomyRepairExpanded { get => _isEconomyRepairExpanded; set { if (SetField(ref _isEconomyRepairExpanded, value)) OnPropertyChanged(nameof(EconomyRepairGlyph)); } }
    public string EconomyRepairGlyph => IsEconomyRepairExpanded ? "▾" : "▸";
    public bool IsEconomyRefineExpanded { get => _isEconomyRefineExpanded; set { if (SetField(ref _isEconomyRefineExpanded, value)) OnPropertyChanged(nameof(EconomyRefineGlyph)); } }
    public string EconomyRefineGlyph => IsEconomyRefineExpanded ? "▾" : "▸";
    public bool IsEconomyAwakenExpanded { get => _isEconomyAwakenExpanded; set { if (SetField(ref _isEconomyAwakenExpanded, value)) OnPropertyChanged(nameof(EconomyAwakenGlyph)); } }
    public string EconomyAwakenGlyph => IsEconomyAwakenExpanded ? "▾" : "▸";

    // Tab 1 (Overview) properties
    public DashboardSummaryCardViewModel FameCard { get => _fameCard; private set => SetField(ref _fameCard, value); }
    public DashboardSummaryCardViewModel ReSpecCard { get => _reSpecCard; private set => SetField(ref _reSpecCard, value); }
    public DashboardSummaryCardViewModel SilverCard { get => _silverCard; private set => SetField(ref _silverCard, value); }
    public DashboardSummaryCardViewModel MightCard { get => _mightCard; private set => SetField(ref _mightCard, value); }
    public DashboardSummaryCardViewModel FavorCard { get => _favorCard; private set => SetField(ref _favorCard, value); }
    public DashboardSummaryCardViewModel SessionTimeCard { get => _sessionTimeCard; private set => SetField(ref _sessionTimeCard, value); }
    public DashboardSummaryCardViewModel FactionPointsCard { get => _factionPointsCard; private set => SetField(ref _factionPointsCard, value); }
    public DashboardSummaryCardViewModel FactionStandingCard { get => _factionStandingCard; private set => SetField(ref _factionStandingCard, value); }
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
    public string EconomyRepairTodayText { get => _economyRepairTodayText; private set => SetField(ref _economyRepairTodayText, value); }
    public string EconomyRepair7DaysText { get => _economyRepair7DaysText; private set => SetField(ref _economyRepair7DaysText, value); }
    public string EconomyRepair30DaysText { get => _economyRepair30DaysText; private set => SetField(ref _economyRepair30DaysText, value); }
    public string EconomyQualityRerollCostsText { get => _economyQualityRerollCostsText; private set => SetField(ref _economyQualityRerollCostsText, value); }
    public string EconomyTotalRerollCountText { get => _economyTotalRerollCountText; private set => SetField(ref _economyTotalRerollCountText, value); }
    public string EconomyAwakenWeaponCostsText { get => _economyAwakenWeaponCostsText; private set => SetField(ref _economyAwakenWeaponCostsText, value); }
    public string EconomyAwakenWeaponDeltaText { get => _economyAwakenWeaponDeltaText; private set => SetField(ref _economyAwakenWeaponDeltaText, value); }

    // Tab 5 (Mobs) properties
    public string MostKilledMobName { get => _mostKilledMobName; private set => SetField(ref _mostKilledMobName, value); }
    public string MostKilledMobCountText { get => _mostKilledMobCountText; private set => SetField(ref _mostKilledMobCountText, value); }
    public string LastKilledMobName { get => _lastKilledMobName; private set => SetField(ref _lastKilledMobName, value); }
    public string LastKilledMobTimeText { get => _lastKilledMobTimeText; private set => SetField(ref _lastKilledMobTimeText, value); }
    public string TotalMobsKilledText { get => _totalMobsKilledText; private set => SetField(ref _totalMobsKilledText, value); }
    public string TotalMobsKilledPerHourText { get => _totalMobsKilledPerHourText; private set => SetField(ref _totalMobsKilledPerHourText, value); }
    public string TotalMobsKilledDeltaText { get => _totalMobsKilledDeltaText; private set => SetField(ref _totalMobsKilledDeltaText, value); }
    public string MobCountText { get => _mobCountText; private set => SetField(ref _mobCountText, value); }
    public bool HasVisibleMobs => VisibleMobs.Count > 0;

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
        DashboardWorldCatalog? dashboardWorldCatalog = null)
    {
        _itemCatalog = itemCatalog ?? ItemCatalog.Empty;
        _worldCatalog = worldCatalog ?? WorldCatalog.Empty;
        if (dashboardWorldCatalog is not null)
        {
            _dashboardWorldCatalog = dashboardWorldCatalog;
        }

        if (mobCatalog is not null)
        {
            _dashboardMobCatalog = mobCatalog;
        }

        RefreshProjection();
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
            var locationProvider = new DashboardLocationEvidenceProvider(
                _dashboardWorldCatalog,
                Translations.Culture,
                Translations.Translate);
            var contextResolver = new DashboardEntryContextResolver(locationProvider.Resolve);
            var lootProvider = new DashboardLootEntryProvider(locationProvider.ResolveLootArea);
            var host = new DashboardSessionHost(store, contextResolver.Resolve, lootProvider);
            await host.LoadAsync(_utcNow(), cancellationToken: cancellationToken).ConfigureAwait(false);
            _host = host;
            _activeServer = server;
            current = host.Current;
        }
        finally
        {
            _hostGate.Release();
        }

        await RunOnUiAsync(() =>
        {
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
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is null)
            {
                return;
            }

            updated = await _host.ApplyAsync(
                snapshot,
                _utcNow(),
                ResetOnMapChange,
                mainTrackingCharacterName,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _hostGate.Release();
        }

        await RunOnUiAsync(() =>
        {
            _hostSnapshot = updated;
            _overrideNowUtc = null;
            RefreshProjection();
        }).ConfigureAwait(false);
    }

    public async Task SelectSessionAsync(Guid? sessionId, CancellationToken cancellationToken = default)
    {
        if (_host is not null)
        {
            DashboardSessionHostSnapshot? current = null;
            await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_host is not null)
                {
                    await _host.SelectAsync(sessionId, cancellationToken).ConfigureAwait(false);
                    current = _host.Current;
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
                    _hostSnapshot = current;
                    RefreshProjection();
                }).ConfigureAwait(false);
                return;
            }
        }

        await RunOnUiAsync(() =>
        {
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
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is not null)
            {
                await _host.ResetAsync(_utcNow(), cancellationToken).ConfigureAwait(false);
                current = _host.Current;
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
            await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_host is not null)
                {
                    await _host.DeleteAsync(selectedId.Value, cancellationToken).ConfigureAwait(false);
                    current = _host.Current;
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
            mobsCatalog: _dashboardMobCatalog.HasDashboardMetadata ? _dashboardMobCatalog : null,
            gameTranslate: key => _itemCatalog.TryGet(key, out var item) && item is not null
                ? item.GetLocalizedName(Translations.CultureName)
                : key,
            mobSearch: MobSearchText,
            mobType: SelectedMobTypeCategory?.Value,
            mobFaction: SelectedMobFaction?.Value,
            configuredMobCultureTag: Translations.CultureName,
            mobDateCulture: culture,
            scopes: DashboardUpdateScope.All);

        _projection = snapshot;
        ApplyProjectionToViewModel(snapshot, culture);
    }

    private void ApplyProjectionToViewModel(DashboardSessionStatisticsSnapshot snapshot, CultureInfo culture)
    {
        var comparisonText = Translations.Translate(snapshot.ComparisonKey);
        if (string.Equals(comparisonText, snapshot.ComparisonKey, StringComparison.Ordinal))
        {
            comparisonText = snapshot.ComparisonKey.Replace('_', ' ').ToLowerInvariant();
        }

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
        ReplaceCollection(FameRankingItems, snapshot.FameRanking.Select(x => BuildRankingRow(x, culture)));
        ReplaceCollection(SilverRankingItems, snapshot.SilverRanking.Select(x => BuildRankingRow(x, culture)));
        OnPropertyChanged(nameof(HasFameRanking));
        OnPropertyChanged(nameof(HasSilverRanking));

        ReplaceCollection(LootedChestCards, snapshot.LootedChests.Select(x => BuildChestCard(x, culture)));
        UpdateHistoryChart(snapshot);
        UpdateLootTab(snapshot.Loot, culture);
        UpdateCombatTab(snapshot.Combat, culture);
        UpdateEconomyTab(snapshot.Economy, culture);
        UpdateMobsTab(snapshot.Mobs, culture);

        StatusMessage = !string.IsNullOrWhiteSpace(snapshot.Error)
            ? snapshot.Error!
            : string.Empty;
    }

    private void SyncSessionFilters(IReadOnlyList<DashboardSessionLabel> labels, Guid? selectedSessionId)
    {
        _suppressSelectionCallbacks = true;
        try
        {
            SessionFilters.Clear();
            if (labels.Count == 0)
            {
                SessionFilters.Add(new DashboardSessionFilterItem(null, Translations.AllSessions, false));
            }
            else
            {
                foreach (var label in labels)
                {
                    SessionFilters.Add(new DashboardSessionFilterItem(
                        label.Choice.SessionId,
                        label.Label,
                        label.Choice.CanDelete));
                }
            }

            var match = SessionFilters.FirstOrDefault(x => x.SessionId == selectedSessionId)
                ?? SessionFilters[0];
            SetField(ref _selectedSessionFilter, match, nameof(SelectedSessionFilter));
            OnPropertyChanged(nameof(CanDeleteSelectedSession));
            _deleteSessionCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _suppressSelectionCallbacks = false;
        }
    }

    private void UpdateHistoryChart(DashboardSessionStatisticsSnapshot snapshot)
    {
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
                GeometryStroke = new SolidColorPaint(color, 2)
            });
        }
    }

    private void UpdateLootTab(DashboardLootSnapshot? loot, CultureInfo culture)
    {
        if (loot is null)
        {
            LootTotalValueText = "0";
            LootDeltaText = "— 0.00%";
            LootDeltaColorHex = "#A9B5C1";
            LootAverageValueText = "0";
            LootPerHourText = $"0 / {Translations.HourAbbreviation}";
            ValueDistribution.Clear();
            TierDistribution.Clear();
            EnchantmentDistribution.Clear();
            TopLootAreas.Clear();
            RecentLootItems.Clear();
            MostValuableLootItems.Clear();
        }
        else
        {
            LootTotalValueText = FormatShort(loot.TotalValueSummary.Value, culture);
            LootDeltaText = $"{loot.TotalValueSummary.ChangeIndicator} {loot.TotalValueSummary.PercentageText(culture)}";
            LootDeltaColorHex = ResolveDeltaColor(loot.TotalValueSummary);
            LootAverageValueText = FormatShort(loot.AverageValue, culture);
            LootPerHourText = $"{FormatShort(loot.LootPerHour, culture)} / {Translations.HourAbbreviation}";

            ReplaceCollection(ValueDistribution, loot.ValueDistribution.Select(x =>
                new DashboardLootBreakdownRowViewModel(
                    x.Name,
                    x.ItemCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.SharePercentage * 1.8, 0, 180),
                    "#3498DB")));

            ReplaceCollection(TierDistribution, loot.TierDistribution.Select(x =>
                new DashboardLootBreakdownRowViewModel(
                    x.Name,
                    x.ItemCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.SharePercentage * 1.8, 0, 180),
                    "#9B59B6")));

            ReplaceCollection(EnchantmentDistribution, loot.EnchantmentDistribution.Select(x =>
                new DashboardLootBreakdownRowViewModel(
                    x.Name,
                    x.ItemCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.SharePercentage * 1.8, 0, 180),
                    "#2ECC71")));

            ReplaceCollection(TopLootAreas, loot.TopAreas.Select(x =>
                new DashboardLootAreaRowViewModel(
                    x.Name,
                    TryLoadRelativeAsset(x.IconSource),
                    x.ItemCount.ToString("N0", culture),
                    FormatShort(x.TotalValue, culture),
                    $"{FormatShort(x.LootPerHour, culture)} / {Translations.HourAbbreviation}",
                    FormatShort(x.LootPerMap, culture),
                    x.VisitCount.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%")));

            ReplaceCollection(RecentLootItems, loot.RecentItems.Select(x => BuildLootItemRow(x, culture)));
            ReplaceCollection(MostValuableLootItems, loot.MostValuableItems.Select(x => BuildLootItemRow(x, culture)));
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
            TopKillLocations.Clear();
            TopDeathLocations.Clear();
            RecentCombatEvents.Clear();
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

            ReplaceCollection(TopKillLocations, combat.TopKillLocations.Select(x =>
                new DashboardCombatLocationRowViewModel(
                    x.Name,
                    TryLoadRelativeAsset(x.IconSource),
                    x.Count.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.BarPercentage * 1.4, 0, 140),
                    "#2ECC71",
                    FormatShort(x.EstimatedLootValue, culture))));

            ReplaceCollection(TopDeathLocations, combat.TopDeathLocations.Select(x =>
                new DashboardCombatLocationRowViewModel(
                    x.Name,
                    TryLoadRelativeAsset(x.IconSource),
                    x.Count.ToString("N0", culture),
                    $"{x.SharePercentage.ToString("0.0", culture)}%",
                    Math.Clamp(x.BarPercentage * 1.4, 0, 140),
                    "#E74C3C",
                    FormatShort(x.EstimatedLootValue, culture))));

            ReplaceCollection(RecentCombatEvents, combat.RecentEvents.Select(x =>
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
            EconomyRepairTodayText = "0";
            EconomyRepair7DaysText = "0";
            EconomyRepair30DaysText = "0";
            EconomyQualityRerollCostsText = "0";
            EconomyTotalRerollCountText = "0";
            EconomyAwakenWeaponCostsText = "0";
            EconomyAwakenWeaponDeltaText = "— 0.00%";
            QualityRerollRows.Clear();
            return;
        }

        var summaries = economy.Summaries.ToDictionary(x => x.ValueType, x => x.Metric);
        EconomyReSpecPointsText = FormatShort(economy.Values.ReSpec, culture);
        EconomyReSpecSilverCostText = FormatShort(economy.Values.ReSpecSilverCost, culture);
        EconomyReSpecAvgPerSessionText = FormatShort(economy.AverageReSpecSilverCostPerSession, culture);
        EconomySpentReSpecText = FormatShort(economy.Values.SpentReSpec, culture);
        EconomyShowSpentReSpec = economy.ShowSpentReSpec;

        EconomyRepairTotalText = FormatShort(economy.Values.RepairCosts, culture);
        EconomyRepairAvgPerSessionText = FormatShort(economy.AverageRepairCostPerSession, culture);
        EconomyRepairTodayText = economy.RepairCounters.Today.ToString("N0", culture);
        EconomyRepair7DaysText = economy.RepairCounters.Last7Days.ToString("N0", culture);
        EconomyRepair30DaysText = economy.RepairCounters.Last30Days.ToString("N0", culture);

        EconomyQualityRerollCostsText = FormatShort(economy.Values.ItemQualityRerollCosts, culture);
        EconomyTotalRerollCountText = economy.TotalItemQualityRerollCount.ToString("N0", culture);

        ReplaceCollection(QualityRerollRows, economy.QualityRerolls.Select(q =>
        {
            var (label, color) = q.ItemQuality switch
            {
                1 => (Translations.GoodQuality, "#64B5F6"),
                2 => (Translations.OutstandingQuality, "#B388FF"),
                3 => (Translations.ExcellentQuality, "#FFB74D"),
                4 => (Translations.MasterpieceQuality, "#FFD54F"),
                _ => ($"Q{q.ItemQuality}", "#A9B5C1")
            };
            return new DashboardQualityRerollRowViewModel(
                label,
                color,
                q.Count.ToString("N0", culture),
                $"{q.Successful} / {q.Eligible}",
                $"{q.Percentage.ToString("0.0", culture)}%");
        }));

        EconomyAwakenWeaponCostsText = FormatShort(economy.Values.AwakenedWeaponCosts, culture);
        var awakenMetric = summaries.GetValueOrDefault(15);
        EconomyAwakenWeaponDeltaText = awakenMetric is null
            ? "— 0.00%"
            : $"{awakenMetric.ChangeIndicator} {awakenMetric.PercentageText(culture)}";
    }

    private void UpdateMobsTab(DashboardMobsSnapshot? mobs, CultureInfo culture)
    {
        if (mobs is null)
        {
            MostKilledMobName = "—";
            MostKilledMobCountText = "0";
            LastKilledMobName = "—";
            LastKilledMobTimeText = "—";
            TotalMobsKilledText = "0";
            TotalMobsKilledPerHourText = $"0 / {Translations.HourAbbreviation}";
            TotalMobsKilledDeltaText = "— 0.00%";
            MobCountText = "0 / 0";
            VisibleMobs.Clear();
            OnPropertyChanged(nameof(HasVisibleMobs));
            return;
        }

        MostKilledMobName = string.IsNullOrWhiteSpace(mobs.MostKilledMob.MobName) ? "—" : mobs.MostKilledMob.MobName;
        MostKilledMobCountText = mobs.MostKilledMob.Kills.ToString("N0", culture);
        LastKilledMobName = string.IsNullOrWhiteSpace(mobs.LastKilledMob.MobName) ? "—" : mobs.LastKilledMob.MobName;
        LastKilledMobTimeText = mobs.LastKilledMob.LastKilledDisplay;
        TotalMobsKilledText = mobs.TotalKillsSummary.Value.ToString("N0", culture);
        TotalMobsKilledPerHourText = $"{mobs.TotalKillsSummary.ValuePerHour.ToString("N1", culture)} / {Translations.HourAbbreviation}";
        TotalMobsKilledDeltaText = $"{mobs.TotalKillsSummary.ChangeIndicator} {mobs.TotalKillsSummary.PercentageText(culture)}";
        MobCountText = mobs.MobCountText;

        _suppressSelectionCallbacks = true;
        try
        {
            ReplaceCollection(MobTypeCategoryFilters, mobs.MobTypeCategoryFilters);
            var selectedType = MobTypeCategoryFilters.FirstOrDefault(x =>
                string.Equals(x.Value, mobs.SelectedMobTypeCategory, StringComparison.OrdinalIgnoreCase))
                ?? MobTypeCategoryFilters.FirstOrDefault();
            SetField(ref _selectedMobTypeCategory, selectedType, nameof(SelectedMobTypeCategory));

            ReplaceCollection(MobFactionFilters, mobs.FactionFilters);
            var selectedFaction = MobFactionFilters.FirstOrDefault(x =>
                string.Equals(x.Value, mobs.SelectedFaction, StringComparison.OrdinalIgnoreCase))
                ?? MobFactionFilters.FirstOrDefault();
            SetField(ref _selectedMobFaction, selectedFaction, nameof(SelectedMobFaction));
        }
        finally
        {
            _suppressSelectionCallbacks = false;
        }

        ReplaceCollection(VisibleMobs, mobs.VisibleMobs.Select(x => new DashboardMobRowViewModel(x, culture)));
        OnPropertyChanged(nameof(HasVisibleMobs));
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
            $"{FormatShort(metric.ValuePerHour, culture)} / {Translations.HourAbbreviation}",
            metric.ChangeIndicator,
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
            ? $"{(int)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{span.Minutes:D2}:{span.Seconds:D2}";
        return new DashboardSummaryCardViewModel(
            title,
            formatted,
            string.Empty,
            metric.ChangeIndicator,
            metric.PercentageText(culture),
            comparisonText,
            ResolveDeltaColor(metric),
            null);
    }

    private static DashboardSummaryCardViewModel CreateEmptyCard(string title, IImage? icon)
        => new(title, "0", "0 / h", "—", "0.00%", string.Empty, "#A9B5C1", icon);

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
            TryLoadRelativeAsset(chest.ChestIconSource),
            chest.ChestIconSize,
            chest.TotalSummary.Value.ToString("N0", culture),
            $"{chest.TotalSummary.ChangeIndicator} {chest.TotalSummary.PercentageText(culture)}",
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
        metric.IsIncrease ? "#2ECC71" : metric.IsDecrease ? "#E74C3C" : "#A9B5C1";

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
        if (IconCache.TryGetValue(uri, out var cached))
        {
            return cached;
        }

        try
        {
            using var stream = AssetLoader.Open(new Uri(uri));
            var image = new Bitmap(stream);
            IconCache[uri] = image;
            return image;
        }
        catch
        {
            IconCache[uri] = null;
            return null;
        }
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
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
