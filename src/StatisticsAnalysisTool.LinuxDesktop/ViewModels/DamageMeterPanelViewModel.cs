using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal enum DamageMeterDisplaySort
{
    Damage,
    Dps,
    Name,
    Heal,
    Hps,
    TakenDamage,
    Mob
}

internal sealed record DamageMeterSortOption(
    string Name,
    DamageMeterDisplaySort Value);

internal sealed record DamageMeterContentFilterOption(
    DashboardContentType? ContentType,
    string Name);

internal sealed record DamageMeterPresentationSettings(
    bool ShortClipboard,
    double SplitterPosition);

internal sealed class DamageMeterPanelViewModel : INotifyPropertyChanged
{
    private const double MaximumDps = 9999;
    private static readonly ConcurrentDictionary<string, IBrush> CachedBrushes = new(StringComparer.OrdinalIgnoreCase);
    private static IBrush GetCachedBrush(string hex) =>
        CachedBrushes.GetOrAdd(hex, static key => new ImmutableSolidColorBrush(Color.Parse(key)));
    private readonly DamageMeterFeatureAdapter _feature;
    private readonly Func<int, string?> _shopCategoryResolver;
    private readonly Func<int, CancellationToken, Task<IImage?>>
        _itemImageResolver;
    private readonly Func<string, int?> _itemIndexResolver;
    private readonly Func<int, string?> _spellNameResolver;
    private readonly Func<int, string?> _itemUniqueNameResolver;
    private readonly Func<int, CancellationToken, Task<IImage?>>? _spellImageResolver;
    private readonly IImage? _autoAttackImage;
    private readonly HashSet<Guid> _expandedSpellPlayerGuids = [];
    private readonly HashSet<Guid> _expandedMobIds = [];
    private readonly CurrentDamageStatsTracker _liveStatsTracker = new();
    private readonly CurrentDamageMeterCaptureAdapter _captureAdapter;
    private readonly CancellationToken _cancellationToken;
    private readonly Action<TrackingDamageMeterPolicy,
        DamageMeterPresentationSettings> _save;
    private DamageMeterSessionSnapshot _session =
        DamageMeterSessionSnapshot.Empty;
    private IReadOnlyList<DamageMeterPlayerRowViewModel> _rows = [];
    private IReadOnlyList<DamageMeterPlayerRowViewModel> _liveRows = [];
    private IReadOnlyList<DamageMeterMobRowViewModel> _mobRows = [];
    private IReadOnlyList<DamageMeterMobRowViewModel> _liveMobRows = [];
    private IReadOnlyList<DamageMeterMobRowViewModel> _snapshotMobRows = [];
    private IReadOnlyList<CurrentCombatMobDamageStats>? _fixtureMobs;
    private CurrentDamageStatsSnapshotDto? _fixtureV10Stats;
    private bool _hasLiveCaptureData;
    private bool _isHostVisible = true;
    private bool _presentationRefreshPending;
    private DamageMeterRecoveryState _recoveryState =
        DamageMeterRecoveryState.Disconnected;
    private string _recoveryMessage =
        "Damage Meter recovery is disconnected.";
    private string? _actionError;
    private bool _isBusy;
    private bool _shortClipboard;
    private bool _isInfoVisible;
    private double _splitterPosition;
    private DamageMeterSortOption _selectedSort = null!;
    private DamageMeterSortOption _selectedSnapshotSort = null!;
    private DamageMeterContentFilterOption _selectedContentFilter = null!;
    private DamageMeterContentFilterOption _selectedSnapshotContentFilter = null!;
    private int _selectedLiveTabIndex;
    private int _selectedRootTabIndex;
    private int _selectedSnapshotTabIndex;
    private IReadOnlyList<DamageMeterSnapshotOptionViewModel> _snapshots = [];
    private DamageMeterSnapshotOptionViewModel? _selectedSnapshot;
    private IReadOnlyList<DamageMeterStoredSnapshot>? _fixtureSnapshots;
    private CurrentDamageMeterSnapshotHost? _v10SnapshotHost;
    private string? _v10SnapshotsDirectory;
    private IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto> _v10SnapshotIndex = [];
    private CurrentDamageMeterSnapshotDto? _loadedV10SelectedSnapshot;

    public DamageMeterPanelViewModel(
        DamageMeterFeatureAdapter feature,
        DashboardTranslations translations,
        DamageMeterPresentationSettings settings,
        Func<int, string?> shopCategoryResolver,
        Func<int, CancellationToken, Task<IImage?>> itemImageResolver,
        Func<string, int?> itemIndexResolver,
        CancellationToken cancellationToken,
        Action<TrackingDamageMeterPolicy,
            DamageMeterPresentationSettings> save,
        Func<TrackingZoneIdentity?, CurrentDamageMeterZoneContext>? zoneResolver = null,
        Func<int, CurrentDamageMeterSpellMetadata?>? spellMetadataResolver = null,
        Func<int, double, int, CurrentCombatMobMetadata?>? mobMetadataResolver = null,
        Func<int, string?>? spellNameResolver = null,
        Func<int, string?>? itemUniqueNameResolver = null,
        Func<int, CancellationToken, Task<IImage?>>? spellImageResolver = null,
        IImage? autoAttackImage = null)
    {
        _feature = feature ?? throw new ArgumentNullException(nameof(feature));
        Translations =
            translations ?? throw new ArgumentNullException(nameof(translations));
        _shopCategoryResolver = shopCategoryResolver
            ?? throw new ArgumentNullException(nameof(shopCategoryResolver));
        _itemImageResolver = itemImageResolver
            ?? throw new ArgumentNullException(nameof(itemImageResolver));
        _itemIndexResolver = itemIndexResolver
            ?? throw new ArgumentNullException(nameof(itemIndexResolver));
        _spellNameResolver = spellNameResolver ?? (index => index == 0 ? "AUTO ATTACK" : $"SPELL {index}");
        _itemUniqueNameResolver = itemUniqueNameResolver ?? (_ => null);
        _spellImageResolver = spellImageResolver;
        _autoAttackImage = autoAttackImage;
        _captureAdapter = new CurrentDamageMeterCaptureAdapter(
            _liveStatsTracker,
            zoneResolver,
            spellMetadataResolver,
            mobMetadataResolver);
        _cancellationToken = cancellationToken;
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _shortClipboard = settings.ShortClipboard;
        _splitterPosition = settings.SplitterPosition > 0
            ? settings.SplitterPosition
            : 125;
        SortOptions =
        [
            new(Translations.SortByDamage, DamageMeterDisplaySort.Damage),
            new(Translations.SortByDps, DamageMeterDisplaySort.Dps),
            new(Translations.SortByName, DamageMeterDisplaySort.Name),
            new(Translations.SortByHeal, DamageMeterDisplaySort.Heal),
            new(Translations.SortByHps, DamageMeterDisplaySort.Hps),
            new(Translations.TakenDamage,
                DamageMeterDisplaySort.TakenDamage),
            new(Translations.SortByMob, DamageMeterDisplaySort.Mob)
        ];
        _selectedSort = SortOptions[0];
        _selectedSnapshotSort = SortOptions[0];
        var contentFilters = new List<DamageMeterContentFilterOption>
        {
            new(null, Translations.AllContentTypes)
        };
        foreach (var contentType in DashboardContentClassifier.ContentTypes)
        {
            contentFilters.Add(new DamageMeterContentFilterOption(
                contentType,
                Translations.Translate(DashboardContentClassifier.TranslationKey(contentType))));
        }

        ContentFilterOptions = contentFilters;
        _selectedContentFilter = ContentFilterOptions[0];
        _selectedSnapshotContentFilter = ContentFilterOptions[0];
        ToggleTrackingCommand = Command(
            ToggleTrackingAsync,
            () => CanChangePolicy);
        ToggleMapResetCommand = Command(() => TogglePolicyAsync(
            policy => policy with
            {
                IsDamageMeterResetByMapChangeActive =
                    !policy.IsDamageMeterResetByMapChangeActive
            }), () => CanChangePolicy);
        ToggleCombatResetCommand = Command(() => TogglePolicyAsync(
            policy => policy with
            {
                IsDamageMeterResetBeforeCombatActive =
                    !policy.IsDamageMeterResetBeforeCombatActive
            }), () => CanChangePolicy);
        ToggleAutomaticSnapshotCommand = Command(() => TogglePolicyAsync(
            policy => policy with
            {
                IsSnapshotAfterMapChangeActive =
                    !policy.IsSnapshotAfterMapChangeActive
            }), () => CanChangePolicy);
        ToggleOnlyPlayersCommand = Command(() => TogglePolicyAsync(
            policy => policy with
            {
                OnlyDamageToPlayersCounts =
                    !policy.OnlyDamageToPlayersCounts
            }), () => CanChangePolicy);
        ToggleShortClipboardCommand = Command(
            ToggleShortClipboardAsync,
            () => true);
        TakeSnapshotCommand = Command(
            TakeSnapshotAsync,
            () => CanTakeSnapshot);
        DeleteSelectedSnapshotCommand = Command(
            DeleteSelectedSnapshotAsync,
            () => CanDeleteSelectedSnapshot);
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }
    public IReadOnlyList<DamageMeterSortOption> SortOptions { get; }
    public IReadOnlyList<DamageMeterContentFilterOption> ContentFilterOptions { get; }
    public ICommand ToggleTrackingCommand { get; }
    public ICommand ToggleMapResetCommand { get; }
    public ICommand ToggleCombatResetCommand { get; }
    public ICommand ToggleAutomaticSnapshotCommand { get; }
    public ICommand ToggleOnlyPlayersCommand { get; }
    public ICommand ToggleShortClipboardCommand { get; }
    public ICommand TakeSnapshotCommand { get; }
    public ICommand DeleteSelectedSnapshotCommand { get; }

    public IReadOnlyList<DamageMeterPlayerRowViewModel> Rows => _rows;
    public IReadOnlyList<DamageMeterPlayerRowViewModel> LiveRows => _liveRows;
    public IReadOnlyList<DamageMeterMobRowViewModel> MobRows => _mobRows;
    public IReadOnlyList<DamageMeterMobRowViewModel> LiveMobRows => _liveMobRows;
    public IReadOnlyList<DamageMeterMobRowViewModel> SnapshotMobRows => _snapshotMobRows;
    public bool IsMobMode => SelectedSort.Value == DamageMeterDisplaySort.Mob;
    public bool IsPlayerMode => !IsMobMode;
    public bool IsSnapshotMobMode => SelectedSnapshotSort.Value == DamageMeterDisplaySort.Mob;
    public bool IsSnapshotPlayerMode => !IsSnapshotMobMode;
    public string TrackingStatusText => IsTrackingActive
        ? Translations.TrackingIsActive
        : Translations.TrackingIsNotActive;
    public DamageMeterHighlightViewModel HighlightBiggestHit
    { get; private set; } = DamageMeterHighlightViewModel.Empty;
    public DamageMeterHighlightViewModel HighlightPeakDpsFiveSeconds
    { get; private set; } = DamageMeterHighlightViewModel.Empty;
    public DamageMeterHighlightViewModel HighlightPeakDpsTenSeconds
    { get; private set; } = DamageMeterHighlightViewModel.Empty;
    public DamageMeterHighlightViewModel HighlightTopHealer
    { get; private set; } = DamageMeterHighlightViewModel.Empty;
    public DamageMeterHighlightViewModel HighlightTopDamageTaken
    { get; private set; } = DamageMeterHighlightViewModel.Empty;
    public string TrackedFightCountText { get; private set; } = "0";
    public string TrackedFightDurationText { get; private set; } = "0:00";
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopSingleHits
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopSingleHeals
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopTotalDamage
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopEffectiveHealing
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopLastHits
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopMobKillContribution
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopOverheals
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopTakenDamage
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel>
        TopBurstDamageFiveSeconds
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel>
        TopBurstDamageTenSeconds
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterTopEntryViewModel> TopAttackedTargets
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterDamageTypeViewModel> DamageTypeTotals
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterSpellTopEntryViewModel> TopDamageSpellsLeftColumn
    { get; private set; } = [];
    public IReadOnlyList<DamageMeterSpellTopEntryViewModel> TopDamageSpellsRightColumn
    { get; private set; } = [];
    public DamageMeterStoredYourStats YourStats
    { get; private set; } = new();
    public IReadOnlyList<DamageMeterSnapshotOptionViewModel> Snapshots =>
        _snapshots;
    public DamageMeterRecoveryState RecoveryState => _recoveryState;
    public string RecoveryMessage => _actionError ?? _recoveryMessage;
    public bool IsRecoveryNoticeVisible =>
        RecoveryState != DamageMeterRecoveryState.Synchronized
        || !string.IsNullOrWhiteSpace(_feature.PersistenceError)
        || !string.IsNullOrWhiteSpace(_actionError);
    public bool IsBusy => _isBusy;
    public bool IsTrackingActive => _feature.Policy.IsTrackingActive;
    public bool IsMapResetActive =>
        _feature.Policy.IsDamageMeterResetByMapChangeActive;
    public bool IsCombatResetActive =>
        _feature.Policy.IsDamageMeterResetBeforeCombatActive;
    public bool IsAutomaticSnapshotActive =>
        _feature.Policy.IsSnapshotAfterMapChangeActive;
    public bool IsOnlyPlayersActive =>
        _feature.Policy.OnlyDamageToPlayersCounts;
    public bool ShortClipboard => _shortClipboard;
    public bool IsInfoVisible
    {
        get => _isInfoVisible;
        set
        {
            if (_isInfoVisible == value)
            {
                return;
            }

            _isInfoVisible = value;
            OnPropertyChanged();
        }
    }
    public bool CanChangePolicy =>
        !IsBusy && RecoveryState is
            DamageMeterRecoveryState.Synchronized
            or DamageMeterRecoveryState.Unavailable;
    public bool CanReset => CanChangePolicy;
    public bool CanTakeSnapshot =>
        !IsBusy && _session.Players.Any(x => x.Damage > 0 || x.Heal > 0);
    public bool CanDeleteSelectedSnapshot =>
        !IsBusy && SelectedSnapshot is not null;
    public bool CanDeleteAllSnapshots => !IsBusy && Snapshots.Count > 0;
    public bool CanCopySnapshot => SelectedSnapshot is not null;
    public string TrackingToggleGlyph =>
        IsTrackingActive ? "\uf205" : "\uf204";
    public IBrush TrackingToggleBrush =>
        GetCachedBrush(IsTrackingActive ? "#3498DB" : "#E9EDF1");

    private bool _snapshotsRefreshPending;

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
            if (value && (_snapshotsRefreshPending || _presentationRefreshPending))
            {
                var rebuildSnapshots = _snapshotsRefreshPending;
                _snapshotsRefreshPending = false;
                _presentationRefreshPending = false;
                if (rebuildSnapshots)
                {
                    RebuildSnapshots();
                }

                RebuildPresentation();
                if (rebuildSnapshots)
                {
                    RaiseState();
                }
            }
        }
    }

    public DamageMeterSortOption SelectedSort
    {
        get => _selectedSort;
        set
        {
            if (value is null || ReferenceEquals(_selectedSort, value))
            {
                return;
            }

            _selectedSort = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsMobMode));
            OnPropertyChanged(nameof(IsPlayerMode));
            RebuildLiveRows();
            RebuildMobRows();
        }
    }

    public DamageMeterSortOption SelectedSnapshotSort
    {
        get => _selectedSnapshotSort;
        set
        {
            if (value is null
                || ReferenceEquals(_selectedSnapshotSort, value))
            {
                return;
            }

            _selectedSnapshotSort = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSnapshotMobMode));
            OnPropertyChanged(nameof(IsSnapshotPlayerMode));
            if (SelectedRootTabIndex == 1)
            {
                RebuildRows();
                RebuildMobRows();
            }
        }
    }

    public DamageMeterContentFilterOption SelectedContentFilter
    {
        get => _selectedContentFilter;
        set
        {
            if (value is null || ReferenceEquals(_selectedContentFilter, value))
            {
                return;
            }

            _selectedContentFilter = value;
            OnPropertyChanged();
            RebuildLiveRows();
            RebuildMobRows();
            if (SelectedRootTabIndex == 0)
            {
                RebuildTopStatistics();
            }
        }
    }

    public DamageMeterContentFilterOption SelectedSnapshotContentFilter
    {
        get => _selectedSnapshotContentFilter;
        set
        {
            if (value is null || ReferenceEquals(_selectedSnapshotContentFilter, value))
            {
                return;
            }

            _selectedSnapshotContentFilter = value;
            OnPropertyChanged();
            RebuildMobRows();
            if (SelectedRootTabIndex == 1)
            {
                RebuildTopStatistics();
            }
        }
    }

    public DamageMeterSnapshotOptionViewModel? SelectedSnapshot
    {
        get => _selectedSnapshot;
        set
        {
            if (ReferenceEquals(_selectedSnapshot, value))
            {
                return;
            }

            _selectedSnapshot = value;
            _loadedV10SelectedSnapshot = null;
            OnPropertyChanged();
            RebuildPresentation();
            RaiseSnapshotState();
            if (value is not null && _v10SnapshotHost is not null)
            {
                _ = LoadSelectedV10SnapshotAsync(value);
            }
        }
    }

    public int SelectedRootTabIndex
    {
        get => _selectedRootTabIndex;
        set
        {
            if (value is < 0 or > 1 || _selectedRootTabIndex == value)
            {
                return;
            }

            _selectedRootTabIndex = value;
            OnPropertyChanged();
            RebuildPresentation();
        }
    }

    public int SelectedLiveTabIndex
    {
        get => _selectedLiveTabIndex;
        set
        {
            if (value is < 0 or > 3 || _selectedLiveTabIndex == value)
            {
                return;
            }

            _selectedLiveTabIndex = value;
            OnPropertyChanged();
        }
    }

    public int SelectedSnapshotTabIndex
    {
        get => _selectedSnapshotTabIndex;
        set
        {
            if (value is < 0 or > 2
                || _selectedSnapshotTabIndex == value)
            {
                return;
            }

            _selectedSnapshotTabIndex = value;
            OnPropertyChanged();
        }
    }

    public double SplitterPosition
    {
        get => _splitterPosition;
        set
        {
            if (value <= 0 || Math.Abs(_splitterPosition - value) < 0.5)
            {
                return;
            }

            _splitterPosition = value;
            OnPropertyChanged();
            Save();
        }
    }

    public string ClipboardText
        => FormatClipboard(Rows, SelectedSort.Value);

    public string SnapshotClipboardText =>
        FormatClipboard(Rows, SelectedSnapshotSort.Value);

    public void Refresh()
    {
        _actionError = null;
        RefreshFromFeature();
    }

    public Task ResetConfirmedAsync()
    {
        return RunAsync(ResetAsync);
    }

    private void RefreshFromFeature()
    {
        Refresh(
            _feature.Current,
            _feature.RecoveryState,
            _feature.PersistenceError ?? _feature.RecoveryMessage);
    }

    public bool HasActiveCombatInterval =>
        _session.Players.Any(p => p.CombatIntervals.Any(i => i.EndTime is null));

    public void TickLiveCombatTimers()
    {
        if (!_isHostVisible || SelectedRootTabIndex != 0 || !HasActiveCombatInterval)
        {
            return;
        }

        RebuildLiveRows();
    }

    public CurrentDamageMeterCaptureReplayResult ApplyCaptureSnapshot(
        TrackingPacketSnapshot? snapshot)
    {
        var result = _captureAdapter.Apply(
            snapshot,
            onlyDamageToPlayersCounts: IsOnlyPlayersActive,
            isTrackingActive: IsTrackingActive,
            resetByMapChange: IsMapResetActive,
            resetBeforeCombat: IsCombatResetActive);
        if (result.ProcessedHealthEventCount > 0
            || result.ProcessedLifecycleEventCount > 0
            || result.ProcessedMobCacheEventCount > 0)
        {
            _hasLiveCaptureData = true;
            if (_isHostVisible)
            {
                _presentationRefreshPending = false;
                RebuildPresentation();
            }
            else
            {
                _presentationRefreshPending = true;
            }
        }

        return result;
    }

    public bool ApplyFixture(string? mode)
    {
        switch (mode?.Trim().ToLowerInvariant())
        {
            case null:
            case "":
                return false;
            case "disconnected":
                ClearLiveV10State();
                Refresh(
                    DamageMeterSessionSnapshot.Empty,
                    DamageMeterRecoveryState.Disconnected,
                    "Capture helper is not running.");
                return true;
            case "configuring":
                ClearLiveV10State();
                Refresh(
                    DamageMeterSessionSnapshot.Empty,
                    DamageMeterRecoveryState.Configuring,
                    "Configuring authoritative Damage Meter recovery.");
                return true;
            case "rejected":
                ClearLiveV10State();
                Refresh(
                    DamageMeterSessionSnapshot.Empty,
                    DamageMeterRecoveryState.Rejected,
                    "The helper rejected Damage Meter recovery.");
                return true;
            case "empty":
                ClearLiveV10State();
                Refresh(
                    DamageMeterSessionSnapshot.Empty,
                    DamageMeterRecoveryState.Synchronized,
                    "Damage Meter recovery synchronized.");
                return true;
            case "populated":
                ClearLiveV10State();
                var now = new DateTimeOffset(
                    2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
                var fixtureSession = new DamageMeterSessionSnapshot(
                        [
                            FixturePlayer(
                                "PlayerOne",
                                18_420,
                                2_840,
                                510,
                                3_270,
                                TimeSpan.FromSeconds(74),
                                101),
                            FixturePlayer(
                                "Healer",
                                6_250,
                                12_800,
                                1_920,
                                1_410,
                                TimeSpan.FromSeconds(69),
                                202),
                            FixturePlayer(
                                "Tank",
                                3_900,
                                1_250,
                                180,
                                14_600,
                                TimeSpan.FromSeconds(81),
                                303)
                        ],
                        42,
                        12,
                        new TrackingZoneIdentity("Mardale", "Mardale"),
                        [],
                        false)
                    {
                        TopStatistics = FixtureTopStatistics(),
                        YourStats = FixtureYourStats()
                    };
                _fixtureMobs = CreateFixtureMobs(now.UtcDateTime);
                _fixtureV10Stats = CreateFixtureV10Stats();
                _fixtureSnapshots =
                [
                    CreateFixtureSnapshot(
                        fixtureSession,
                        now,
                        "Mardale",
                        false),
                    CreateFixtureSnapshot(
                        fixtureSession,
                        now.AddMinutes(-18),
                        "Cairn Darg",
                        true)
                ];
                Refresh(
                    fixtureSession,
                    DamageMeterRecoveryState.Synchronized,
                    $"Damage Meter fixture synchronized at {now:HH:mm:ss}.");
                return true;
            default:
                throw new ArgumentException(
                    $"Unknown Damage Meter fixture '{mode}'.",
                    nameof(mode));
        }
    }

    public void ApplyInitialView(string? view)
    {
        switch (view?.Trim().ToLowerInvariant())
        {
            case null:
            case "":
            case "meter":
                SelectedRootTabIndex = 0;
                SelectedLiveTabIndex = 0;
                return;
            case "mob":
                SelectedRootTabIndex = 0;
                SelectedLiveTabIndex = 0;
                SelectedSort = SortOptions.Single(x => x.Value == DamageMeterDisplaySort.Mob);
                return;
            case "top-stats":
                SelectedRootTabIndex = 0;
                SelectedLiveTabIndex = 1;
                return;
            case "your-stats":
                SelectedRootTabIndex = 0;
                SelectedLiveTabIndex = 2;
                return;
            case "settings":
                SelectedRootTabIndex = 0;
                SelectedLiveTabIndex = 3;
                return;
            case "snapshots-meter":
                SelectedRootTabIndex = 1;
                SelectedSnapshotTabIndex = 0;
                return;
            case "snapshots-top-stats":
                SelectedRootTabIndex = 1;
                SelectedSnapshotTabIndex = 1;
                return;
            case "snapshots-your-stats":
                SelectedRootTabIndex = 1;
                SelectedSnapshotTabIndex = 2;
                return;
            default:
                throw new ArgumentException(
                    $"Unknown Damage Meter view '{view}'.",
                    nameof(view));
        }
    }

    private void ClearLiveV10State()
    {
        _captureAdapter.Reset();
        _expandedSpellPlayerGuids.Clear();
        _expandedMobIds.Clear();
        _hasLiveCaptureData = false;
        _fixtureMobs = null;
        _fixtureV10Stats = null;
    }

    internal void Refresh(
        DamageMeterSessionSnapshot session,
        DamageMeterRecoveryState state,
        string message)
    {
        _session = session ?? DamageMeterSessionSnapshot.Empty;
        _recoveryState = state;
        _recoveryMessage = message;
        if (!_isHostVisible)
        {
            _snapshotsRefreshPending = true;
            _presentationRefreshPending = true;
            return;
        }

        _snapshotsRefreshPending = false;
        _presentationRefreshPending = false;
        RebuildSnapshots();
        RebuildPresentation();
        RaiseState();
    }

    private async Task ToggleTrackingAsync()
    {
        await TogglePolicyAsync(policy => policy with
        {
            IsTrackingActive = !policy.IsTrackingActive
        });
    }

    private async Task TogglePolicyAsync(
        Func<TrackingDamageMeterPolicy, TrackingDamageMeterPolicy> change)
    {
        var requested = change(_feature.Policy);
        var result = await _feature.UpdatePolicyAsync(requested);
        if (!result.Succeeded)
        {
            _actionError = result.Message;
        }
        else
        {
            Save();
        }

        RefreshFromFeature();
    }

    private Task ToggleShortClipboardAsync()
    {
        _shortClipboard = !_shortClipboard;
        Save();
        OnPropertyChanged(nameof(ShortClipboard));
        return Task.CompletedTask;
    }

    private async Task ResetAsync()
    {
        ClearLiveV10State();
        var result = await _feature.ResetAsync();
        if (!result.Succeeded)
        {
            _actionError = result.Message;
        }

        RefreshFromFeature();
    }

    internal bool HasV10SnapshotHost => _v10SnapshotHost is not null;
    internal IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto> V10SnapshotIndex => _v10SnapshotIndex;
    internal CurrentDamageMeterSnapshotDto? LoadedV10SelectedSnapshot => _loadedV10SelectedSnapshot;

    public async Task<IReadOnlyList<CurrentDamageMeterSnapshotIndexEntryDto>> InitializeV10SnapshotHostAsync(
        string snapshotsDirectory,
        string? legacyFilePath = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(snapshotsDirectory))
        {
            return [];
        }

        var normalizedDir = Path.GetFullPath(snapshotsDirectory);
        if (_v10SnapshotHost is { } existing)
        {
            if (string.Equals(_v10SnapshotsDirectory, normalizedDir, StringComparison.Ordinal))
            {
                return _v10SnapshotIndex;
            }

            await existing.SaveAsync(cancellationToken).ConfigureAwait(false);
        }

        var host = new CurrentDamageMeterSnapshotHost(
            new CurrentDamageMeterSnapshotStorage(normalizedDir));
        var index = await host.LoadAsync(
                legacyFilePath,
                _itemUniqueNameResolver,
                cancellationToken)
            .ConfigureAwait(false);

        _v10SnapshotHost = host;
        _v10SnapshotsDirectory = normalizedDir;
        _v10SnapshotIndex = index;
        _loadedV10SelectedSnapshot = null;

        if (_selectedSnapshot is { } selected)
        {
            await LoadSelectedV10SnapshotAsync(selected, cancellationToken).ConfigureAwait(false);
        }

        return index;
    }

    public async Task<Guid?> PersistV10SnapshotAsync(
        DamageMeterStoredSnapshot stored,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (_v10SnapshotHost is not { } host)
        {
            return null;
        }

        var dto = BuildV10SnapshotDto(stored);
        var id = await host.AddSnapshotAsync(dto, saveImmediately: true, cancellationToken)
            .ConfigureAwait(false);
        _v10SnapshotIndex = await host.GetIndexAsync(cancellationToken).ConfigureAwait(false);
        _loadedV10SelectedSnapshot = dto;
        return id;
    }

    public async Task SaveV10SnapshotsAsync(CancellationToken cancellationToken = default)
    {
        if (_v10SnapshotHost is not { } host)
        {
            return;
        }

        _v10SnapshotIndex = await host.SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task LoadSelectedV10SnapshotAsync(
        DamageMeterSnapshotOptionViewModel selection,
        CancellationToken cancellationToken = default)
    {
        if (_v10SnapshotHost is not { } host)
        {
            return;
        }

        var match = FindMatchingV10IndexEntry(selection.Snapshot);
        if (match is null)
        {
            return;
        }

        try
        {
            var loaded = await host.GetSnapshotAsync(
                    match.Id,
                    _itemUniqueNameResolver,
                    cancellationToken)
                .ConfigureAwait(false);
            if (loaded is null || !ReferenceEquals(_selectedSnapshot, selection))
            {
                return;
            }

            _loadedV10SelectedSnapshot = loaded;
            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                RebuildMobRows();
            }
            else
            {
                Dispatcher.UIThread.Post(RebuildMobRows);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private CurrentDamageMeterSnapshotIndexEntryDto? FindMatchingV10IndexEntry(
        DamageMeterStoredSnapshot snapshot)
    {
        var targetUtc = snapshot.Timestamp.Kind == DateTimeKind.Utc
            ? snapshot.Timestamp
            : snapshot.Timestamp.ToUniversalTime();
        return _v10SnapshotIndex.FirstOrDefault(x =>
            Math.Abs((x.Timestamp.ToUniversalTime() - targetUtc).TotalSeconds) <= 2d
            && string.Equals(x.Location ?? string.Empty, snapshot.Location ?? string.Empty, StringComparison.Ordinal)
            && x.IsAutoSave == snapshot.IsAutoSave);
    }

    private CurrentDamageMeterSnapshotDto BuildV10SnapshotDto(DamageMeterStoredSnapshot stored)
    {
        var playerDirectory = new List<CurrentMobDamageMeterPlayerIdentityDto>();
        var mobSnapshots = _hasLiveCaptureData
            ? _captureAdapter.SnapshotMobs()
            : _fixtureMobs ?? [];
        var mobFragments = mobSnapshots
            .Select(mob => mob.ToFragmentDto(playerDirectory, _itemUniqueNameResolver))
            .ToList();

        var playerFragments = stored.DamageMeter
            .Select(p => new CurrentDamageMeterSnapshotFragmentDto
            {
                Name = p.Name,
                CauserGuid = p.CauserGuid,
                CombatTime = p.CombatTime,
                Damage = p.Damage,
                DamageShortString = p.DamageShortString,
                Dps = p.Dps,
                DpsString = p.DpsString,
                DamageInPercent = p.DamageInPercent,
                DamagePercentage = p.DamagePercentage,
                Heal = p.Heal,
                HealShortString = p.HealShortString,
                Hps = p.Hps,
                HpsString = p.HpsString,
                HealInPercent = p.HealInPercent,
                HealPercentage = p.HealPercentage,
                OverhealedPercentageOfTotalHealing = p.OverhealedPercentageOfTotalHealing,
                TakenDamage = p.TakenDamage,
                TakenDamageShortString = p.TakenDamageShortString,
                TakenDamageInPercent = p.TakenDamageInPercent,
                TakenDamagePercentage = p.TakenDamagePercentage,
                CauserMainHandItemUniqueName = p.CauserMainHandItemUniqueName,
                ShopSubCategory = p.ShopSubCategory,
                Spells = p.Spells.Select(s => new CurrentSpellFragmentDto
                {
                    SpellIndex = s.SpellIndex,
                    ItemIndex = s.ItemIndex,
                    UniqueName = s.UniqueName,
                    DamageHealValue = s.DamageHealValue,
                    DamageHealShortString = s.DamageHealShortString,
                    Target = s.Target,
                    Category = s.Category,
                    Ticks = s.Ticks,
                    DamageInPercent = s.DamageInPercent,
                    DamagePercentage = s.DamagePercentage,
                    HealthChangeType = (int)s.HealthChangeType
                }).ToList()
            })
            .ToList();

        var damageStats = _hasLiveCaptureData
            ? _liveStatsTracker.CreateSnapshot(resolveSpellUniqueName: ResolveSpellDisplayName)
            : _fixtureV10Stats;

        var contentSnapshots = new Dictionary<DashboardContentType, CurrentDamageMeterContentSnapshotDto>();
        foreach (var group in mobFragments.GroupBy(m => m.ContentType))
        {
            contentSnapshots[group.Key] = new CurrentDamageMeterContentSnapshotDto
            {
                DamageMeter = playerFragments,
                MobDamageMeter = group.ToList(),
                DamageStats = damageStats
            };
        }

        return new CurrentDamageMeterSnapshotDto
        {
            Timestamp = stored.Timestamp.Kind == DateTimeKind.Utc
                ? stored.Timestamp
                : stored.Timestamp.ToUniversalTime(),
            Location = stored.Location ?? string.Empty,
            IsAutoSave = stored.IsAutoSave,
            DamageMeter = playerFragments,
            MobDamageMeter = mobFragments,
            MobDamageMeterPlayers = playerDirectory,
            DamageStats = damageStats,
            ContentSnapshots = contentSnapshots
        };
    }

    private async Task TakeSnapshotAsync()
    {
        var snapshot = await _feature.SaveManualSnapshotAsync(
            DateTimeOffset.UtcNow);
        if (snapshot is null)
        {
            _actionError = _feature.PersistenceError
                           ?? "The current Damage Meter has no snapshot data.";
        }
        else if (_v10SnapshotHost is not null)
        {
            await PersistV10SnapshotAsync(snapshot, _cancellationToken);
        }

        RefreshFromFeature();
    }

    public Task DeleteAllSnapshotsConfirmedAsync()
    {
        return RunAsync(DeleteAllSnapshotsAsync);
    }

    public async Task DeleteSelectedSnapshotAsync()
    {
        if (SelectedSnapshot is not { } selection)
        {
            return;
        }

        if (_fixtureSnapshots is not null)
        {
            _fixtureSnapshots = _fixtureSnapshots
                .Where(x => !ReferenceEquals(x, selection.Snapshot))
                .ToArray();
        }
        else if (!await _feature.DeleteStoredSnapshotAsync(
                     selection.Snapshot,
                     _cancellationToken))
        {
            _actionError = _feature.PersistenceError
                           ?? "The selected Damage Meter snapshot could not be deleted.";
        }
        else if (_v10SnapshotHost is { } host
                 && FindMatchingV10IndexEntry(selection.Snapshot) is { } match)
        {
            await host.DeleteSnapshotAsync(match.Id, saveImmediately: true, _cancellationToken);
            _v10SnapshotIndex = await host.GetIndexAsync(_cancellationToken);
            _loadedV10SelectedSnapshot = null;
        }

        RebuildSnapshots();
        RebuildPresentation();
    }

    private async Task DeleteAllSnapshotsAsync()
    {
        if (_fixtureSnapshots is not null)
        {
            _fixtureSnapshots = [];
        }
        else if (!await _feature.DeleteAllStoredSnapshotsAsync(
                     _cancellationToken)
                 && _feature.StoredSnapshots.Count > 0)
        {
            _actionError = _feature.PersistenceError
                           ?? "The Damage Meter snapshots could not be deleted.";
        }
        else if (_v10SnapshotHost is { } host)
        {
            await host.DeleteAllAsync(saveImmediately: true, _cancellationToken);
            _v10SnapshotIndex = [];
            _loadedV10SelectedSnapshot = null;
        }

        RebuildSnapshots();
        RebuildPresentation();
    }

    private DelegateCommand Command(
        Func<Task> action,
        Func<bool> canExecute)
    {
        DelegateCommand? command = null;
        command = new DelegateCommand(
            () => _ = RunAsync(action),
            canExecute);
        return command;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_isBusy)
        {
            return;
        }

        _isBusy = true;
        _actionError = null;
        RaiseState();
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _actionError = ex.Message;
        }
        finally
        {
            _isBusy = false;
            RaiseState();
        }
    }

    private void Save()
    {
        _save(
            _feature.Policy,
            new DamageMeterPresentationSettings(
                _shortClipboard,
                _splitterPosition));
    }

    private string FormatClipboard(
        IEnumerable<DamageMeterPlayerRowViewModel> rows,
        DamageMeterDisplaySort sort)
    {
        var counter = 1;
        return string.Concat(rows.Select(row =>
            sort switch
            {
                DamageMeterDisplaySort.Dps =>
                    $"{counter++}. {row.Name}: {row.RateValue:N2} DPS\n",
                DamageMeterDisplaySort.Heal when ShortClipboard =>
                    $"{counter++}. {row.Name}: {row.TotalPercentage:N2}%\n",
                DamageMeterDisplaySort.Heal =>
                    $"{counter++}. {row.Name}: {row.RawValue}"
                    + $"({row.TotalPercentage:N2}%)|"
                    + $"{row.RateValue:N2} HPS\n",
                DamageMeterDisplaySort.Hps =>
                    $"{counter++}. {row.Name}: {row.RateValue:N2} HPS\n",
                DamageMeterDisplaySort.TakenDamage =>
                    $"{counter++}. {row.Name}: {row.RawValue}"
                    + $"({row.TotalPercentage:N2}%)\n",
                _ when ShortClipboard =>
                    $"{counter++}. {row.Name}: {row.TotalPercentage:N2}%\n",
                _ =>
                    $"{counter++}. {row.Name}: {row.RawValue}"
                    + $"({row.TotalPercentage:N2}%)|"
                    + $"{row.RateValue:N2} DPS\n"
            }));
    }

    private void RebuildSnapshots()
    {
        var previous = _selectedSnapshot?.Snapshot;
        var source = _fixtureSnapshots ?? _feature.StoredSnapshots;
        _snapshots = source
            .OrderByDescending(x => x.Timestamp)
            .Select(x => new DamageMeterSnapshotOptionViewModel(
                x,
                CreateSnapshotDisplayName(x)))
            .ToArray();
        _selectedSnapshot = previous is null
            ? _snapshots.FirstOrDefault()
            : _snapshots.FirstOrDefault(x =>
                  ReferenceEquals(x.Snapshot, previous))
              ?? _snapshots.FirstOrDefault();
        OnPropertyChanged(nameof(Snapshots));
        OnPropertyChanged(nameof(SelectedSnapshot));
        RaiseSnapshotState();
    }

    private string CreateSnapshotDisplayName(
        DamageMeterStoredSnapshot snapshot)
    {
        var displayName = snapshot.Timestamp.ToString(Translations.Culture);
        if (!string.IsNullOrWhiteSpace(snapshot.Location))
        {
            displayName = $"{displayName} - {snapshot.Location}";
        }

        if (snapshot.IsAutoSave)
        {
            displayName = $"{displayName} - {Translations.Autosave}";
        }

        return displayName;
    }

    private void RebuildPresentation()
    {
        RebuildLiveRows();
        if (SelectedRootTabIndex == 1)
        {
            RebuildSnapshotRows();
        }

        RebuildMobRows();
        RebuildTopStatistics();
        RebuildYourStats();
    }

    private void RebuildMobRows()
    {
        var liveSource = _hasLiveCaptureData
            ? _captureAdapter.SnapshotMobs()
            : _fixtureMobs ?? [];
        _liveMobRows = ProjectMobRows(liveSource, SelectedContentFilter.ContentType);

        if (SelectedSnapshot is not null && _loadedV10SelectedSnapshot?.MobDamageMeter is { Count: > 0 } storedMobs)
        {
            _snapshotMobRows = ProjectStoredMobRows(
                storedMobs,
                _loadedV10SelectedSnapshot.MobDamageMeterPlayers,
                SelectedSnapshotContentFilter.ContentType);
        }
        else
        {
            var snapshotSource = SelectedSnapshot is not null && _fixtureMobs is not null
                ? _fixtureMobs
                : [];
            _snapshotMobRows = ProjectMobRows(snapshotSource, SelectedSnapshotContentFilter.ContentType);
        }

        _mobRows = SelectedRootTabIndex == 1 ? _snapshotMobRows : _liveMobRows;
        OnPropertyChanged(nameof(LiveMobRows));
        OnPropertyChanged(nameof(SnapshotMobRows));
        OnPropertyChanged(nameof(MobRows));
    }

    private IReadOnlyList<DamageMeterMobRowViewModel> ProjectStoredMobRows(
        IReadOnlyList<CurrentMobDamageMeterFragmentDto> source,
        IReadOnlyList<CurrentMobDamageMeterPlayerIdentityDto>? playerDirectory,
        DashboardContentType? contentFilter)
    {
        var filtered = source
            .Where(x => x.Damage > 0)
            .Where(x => !contentFilter.HasValue || x.ContentType == contentFilter.Value)
            .OrderByDescending(x => x.FirstAttackTime)
            .ThenByDescending(x => x.Damage)
            .ToArray();
        var totalMobDamage = filtered.Sum(x => x.Damage);

        return filtered.Select(mob =>
        {
            var mobSeconds = Math.Max(1d, mob.CombatTime.TotalSeconds);
            var mobDps = Math.Min(MaximumDps, mob.Damage / mobSeconds);
            var mobPlayers = (mob.Players ?? [])
                .Where(p => p.Damage > 0)
                .OrderByDescending(p => p.Damage)
                .ToArray();
            var maxPlayerDamage = mobPlayers.Select(p => p.Damage).DefaultIfEmpty().Max();
            var totalPlayerDamage = mobPlayers.Sum(p => p.Damage);

            var playerRows = mobPlayers.Select(player =>
            {
                var identity = playerDirectory is not null
                               && player.PlayerId >= 0
                               && player.PlayerId < playerDirectory.Count
                    ? playerDirectory[player.PlayerId]
                    : null;
                var playerGuid = identity?.CauserGuid ?? player.CauserGuid;
                var playerName = !string.IsNullOrWhiteSpace(identity?.Name)
                    ? identity!.Name
                    : !string.IsNullOrWhiteSpace(player.Name)
                        ? player.Name!
                        : "-";
                var pSeconds = Math.Max(1d, player.CombatTime.TotalSeconds);
                var pDps = Math.Min(MaximumDps, player.Damage / pSeconds);
                var spellList = player.Spells ?? [];
                var maxSpell = spellList.Select(s => s.DamageHealValue).DefaultIfEmpty().Max();
                var totalSpell = spellList.Sum(s => s.DamageHealValue);
                var spells = spellList
                    .OrderByDescending(s => s.DamageHealValue)
                    .Select(s => CreateSpellRow(
                        s.SpellIndex,
                        s.ItemIndex,
                        !string.IsNullOrWhiteSpace(s.UniqueName)
                            ? s.UniqueName!
                            : ResolveSpellDisplayName(s.SpellIndex),
                        DamageMeterSnapshotFactory.FormatShort(s.DamageHealValue),
                        s.Ticks,
                        Percent(s.DamageHealValue, maxSpell),
                        Percent(s.DamageHealValue, totalSpell),
                        isHeal: false))
                    .ToArray();
                var itemIndex = _itemIndexResolver(player.CauserMainHandItemUniqueName) ?? 0;
                var row = new DamageMeterPlayerRowViewModel(
                    playerGuid,
                    playerName,
                    player.Damage,
                    pDps,
                    Percent(player.Damage, maxPlayerDamage),
                    Percent(player.Damage, totalPlayerDamage),
                    0d,
                    0d,
                    player.CombatTime,
                    DamageMeterRowMode.Damage,
                    GetWeaponBrush(itemIndex),
                    spells);
                if (itemIndex > 0)
                {
                    AttachItemImage(row, itemIndex);
                }

                return row;
            }).ToArray();

            var displayName = !string.IsNullOrWhiteSpace(mob.Name)
                ? mob.Name!
                : FormatMobDisplayName(mob.UniqueName, 0);
            var contentTypeName = Translations.Translate(
                DashboardContentClassifier.TranslationKey(mob.ContentType));
            var firstAttackLocal = mob.FirstAttackTime.ToLocalTime();

            return new DamageMeterMobRowViewModel(
                mob.MobInstanceId,
                displayName,
                mob.UniqueName,
                mob.MapTier > 0 ? $"T{mob.MapTier}" : string.Empty,
                string.Empty,
                firstAttackLocal.ToString("g", Translations.Culture),
                mob.Damage,
                Percent(mob.Damage, totalMobDamage),
                mobDps,
                mob.CombatTime,
                playerRows.Length,
                mob.ContentType,
                contentTypeName,
                !string.IsNullOrWhiteSpace(mob.MapName) ? mob.MapName : (mob.ClusterName ?? string.Empty),
                mob.MapTier,
                playerRows,
                _expandedMobIds.Contains(mob.MobInstanceId),
                OnMobExpandedChanged);
        }).ToArray();
    }

    private IReadOnlyList<DamageMeterMobRowViewModel> ProjectMobRows(
        IReadOnlyList<CurrentCombatMobDamageStats> source,
        DashboardContentType? contentFilter)
    {
        var filtered = source
            .Where(x => x.Damage > 0)
            .Where(x => !contentFilter.HasValue || x.ContentType == contentFilter.Value)
            .OrderByDescending(x => x.FirstDamageTimeUtc)
            .ThenByDescending(x => x.Damage)
            .ToArray();
        var totalMobDamage = filtered.Sum(x => x.Damage);

        return filtered.Select(mob =>
        {
            var mobSeconds = Math.Max(1d, mob.CombatTime.TotalSeconds);
            var mobDps = Math.Min(MaximumDps, mob.Damage / mobSeconds);
            var mobPlayers = mob.Players
                .Where(p => p.Damage > 0)
                .OrderByDescending(p => p.Damage)
                .ToArray();
            var maxPlayerDamage = mobPlayers.Select(p => p.Damage).DefaultIfEmpty().Max();
            var totalPlayerDamage = mobPlayers.Sum(p => p.Damage);

            var playerRows = mobPlayers.Select(player =>
            {
                var pSeconds = Math.Max(1d, player.CombatTime.TotalSeconds);
                var pDps = Math.Min(MaximumDps, player.Damage / pSeconds);
                var maxSpell = player.DamageBySpell.Values.DefaultIfEmpty().Max();
                var totalSpell = player.DamageBySpell.Values.Sum();
                var spells = player.DamageBySpell
                    .OrderByDescending(kvp => kvp.Value)
                    .Select(kvp => CreateSpellRow(
                        kvp.Key,
                        player.LastContributionWeaponItemIndex,
                        ResolveSpellDisplayName(kvp.Key),
                        DamageMeterSnapshotFactory.FormatShort(kvp.Value),
                        player.HitCountBySpell.GetValueOrDefault(kvp.Key),
                        Percent(kvp.Value, maxSpell),
                        Percent(kvp.Value, totalSpell),
                        isHeal: false))
                    .ToArray();
                var row = new DamageMeterPlayerRowViewModel(
                    player.PlayerGuid,
                    string.IsNullOrWhiteSpace(player.PlayerName) ? "-" : player.PlayerName,
                    player.Damage,
                    pDps,
                    Percent(player.Damage, maxPlayerDamage),
                    Percent(player.Damage, totalPlayerDamage),
                    0d,
                    0d,
                    player.CombatTime,
                    DamageMeterRowMode.Damage,
                    GetWeaponBrush(player.LastContributionWeaponItemIndex),
                    spells);
                AttachItemImage(row, player.LastContributionWeaponItemIndex);
                return row;
            }).ToArray();

            var displayName = FormatMobDisplayName(mob.UniqueName, mob.MobIndex);
            var contentTypeName = Translations.Translate(
                DashboardContentClassifier.TranslationKey(mob.ContentType));
            var firstAttackLocal = mob.FirstDamageTimeUtc == default
                ? mob.FirstSeenUtc.ToLocalTime()
                : mob.FirstDamageTimeUtc.ToLocalTime();

            return new DamageMeterMobRowViewModel(
                mob.MobInstanceId,
                displayName,
                mob.UniqueName,
                mob.MapTier > 0 ? $"T{mob.MapTier}" : string.Empty,
                mob.TypeId,
                firstAttackLocal.ToString("g", Translations.Culture),
                mob.Damage,
                Percent(mob.Damage, totalMobDamage),
                mobDps,
                mob.CombatTime,
                playerRows.Length,
                mob.ContentType,
                contentTypeName,
                string.IsNullOrWhiteSpace(mob.ClusterName) ? mob.ClusterKey : mob.ClusterName,
                mob.MapTier,
                playerRows,
                _expandedMobIds.Contains(mob.MobInstanceId),
                OnMobExpandedChanged);
        }).ToArray();
    }

    private string ResolveSpellDisplayName(int spellIndex)
    {
        var name = _spellNameResolver(spellIndex);
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return spellIndex == 0 ? "AUTO ATTACK" : $"SPELL {spellIndex}";
    }

    private static string FormatMobDisplayName(string uniqueName, int mobIndex)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return $"Mob #{mobIndex}";
        }

        var cleaned = uniqueName;
        if (cleaned.Length > 3 && cleaned[0] == 'T' && char.IsDigit(cleaned[1]) && cleaned[2] == '_')
        {
            cleaned = cleaned[3..];
        }

        cleaned = cleaned.Replace("MOB_", string.Empty, StringComparison.OrdinalIgnoreCase);
        return string.Join(
            ' ',
            cleaned.Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(token => token.Length <= 1
                    ? token
                    : char.ToUpperInvariant(token[0]) + token[1..].ToLowerInvariant()));
    }

    private void RebuildRows()
    {
        if (SelectedRootTabIndex == 1)
        {
            RebuildSnapshotRows();
            return;
        }

        _rows = _liveRows;
        RaiseRows();
    }

    private void RebuildLiveRows()
    {
        var sourcePlayers = SelectedContentFilter.ContentType is { } contentType && _hasLiveCaptureData
            ? _captureAdapter.SnapshotContentPlayers(contentType)
            : _session.Players;
        var players = sourcePlayers
            .Where(x => x.Damage > 0 || x.Heal > 0 || x.Overheal > 0 || x.TakenDamage > 0)
            .ToArray();
        var maximumDamage = players.Select(x => x.Damage).DefaultIfEmpty().Max();
        var maximumHeal = players.Select(x => x.Heal).DefaultIfEmpty().Max();
        var maximumTaken =
            players.Select(x => x.TakenDamage).DefaultIfEmpty().Max();
        var totalDamage = players.Sum(x => x.Damage);
        var totalHeal = players.Sum(x => x.Heal);
        var totalTaken = players.Sum(x => x.TakenDamage);
        var now = DateTimeOffset.UtcNow;

        var rows = players.Select(player =>
        {
            var mainHandItemIndex = player.LastContributionWeaponItemIndex > 0
                ? player.LastContributionWeaponItemIndex
                : player.Equipment?.MainHand ?? 0;
            var combatTime = DamageMeterSessionService.GetEffectiveCombatTime(player, now);
            var dps = DamageMeterSessionService.CalculateRate(player.Damage, player, now);
            var hps = DamageMeterSessionService.CalculateRate(player.Heal, player, now);
            var (value, rate, maximum, total, mode) =
                SelectedSort.Value switch
                {
                    DamageMeterDisplaySort.Heal
                        or DamageMeterDisplaySort.Hps =>
                        (player.Heal, hps, maximumHeal, totalHeal,
                            DamageMeterRowMode.Heal),
                    DamageMeterDisplaySort.TakenDamage =>
                        (player.TakenDamage, 0d, maximumTaken, totalTaken,
                            DamageMeterRowMode.TakenDamage),
                    _ => (player.Damage, dps, maximumDamage, totalDamage,
                        DamageMeterRowMode.Damage)
                };
            var maxSpellValue = player.Spells.Select(x => x.Value).DefaultIfEmpty().Max();
            var totalSpellValue = player.Spells.Sum(x => x.Value);
            var spells = player.Spells
                .OrderByDescending(x => x.Value)
                .Select(spell =>
                {
                    var resolvedName = ResolveLiveSpellDisplayName(spell.SpellIndex, spell.UniqueName);
                    return CreateSpellRow(
                        spell.SpellIndex,
                        spell.ItemIndex > 0 ? spell.ItemIndex : mainHandItemIndex,
                        resolvedName,
                        DamageMeterSnapshotFactory.FormatShort(spell.Value),
                        spell.Ticks,
                        Percent(spell.Value, maxSpellValue),
                        Percent(spell.Value, totalSpellValue),
                        spell.Type == DamageMeterContributionType.Heal);
                })
                .ToArray();
            var row = new DamageMeterPlayerRowViewModel(
                player.CharacterGuid,
                player.Name,
                value,
                rate,
                Percent(value, maximum),
                Percent(value, total),
                Percent(player.Heal, maximumHeal),
                Percent(player.Overheal, player.Heal + player.Overheal),
                combatTime,
                mode,
                GetWeaponBrush(mainHandItemIndex),
                spells,
                _expandedSpellPlayerGuids.Contains(player.CharacterGuid),
                OnPlayerSpellsExpandedChanged);
            AttachItemImage(row, mainHandItemIndex);
            return row;
        });

        _liveRows = SelectedSort.Value switch
        {
            DamageMeterDisplaySort.Dps =>
                rows.OrderByDescending(x => x.RateValue).ToArray(),
            DamageMeterDisplaySort.Name =>
                rows.OrderBy(x => x.Name, StringComparer.CurrentCulture)
                    .ToArray(),
            DamageMeterDisplaySort.Hps =>
                rows.OrderByDescending(x => x.RateValue).ToArray(),
            _ => rows.OrderByDescending(x => x.RawValue).ToArray()
        };
        OnPropertyChanged(nameof(LiveRows));
        if (SelectedRootTabIndex == 0)
        {
            _rows = _liveRows;
            RaiseRows();
        }
    }

    private string ResolveLiveSpellDisplayName(int spellIndex, string uniqueName)
    {
        if (spellIndex <= 0)
        {
            return ResolveSpellDisplayName(0);
        }

        var resolved = _spellNameResolver(spellIndex);
        if (!string.IsNullOrWhiteSpace(resolved)
            && !string.Equals(resolved, $"SPELL {spellIndex}", StringComparison.Ordinal))
        {
            return resolved;
        }

        if (!string.IsNullOrWhiteSpace(uniqueName))
        {
            return uniqueName;
        }

        return $"SPELL {spellIndex}";
    }

    private DamageMeterSpellRowViewModel CreateSpellRow(
        int spellIndex,
        int itemIndex,
        string name,
        string valueText,
        long ticks,
        double barPercentage,
        double totalPercentage,
        bool isHeal)
    {
        var row = new DamageMeterSpellRowViewModel(
            name,
            valueText,
            ticks,
            barPercentage,
            totalPercentage,
            isHeal,
            spellIndex,
            itemIndex);
        if (itemIndex > 0)
        {
            AttachSpellItemImage(row, itemIndex);
        }

        if (spellIndex <= 0)
        {
            if (_autoAttackImage is not null)
            {
                row.SpellImage = _autoAttackImage;
            }
        }
        else if (_spellImageResolver is not null)
        {
            AttachSpellIconImage(row, spellIndex);
        }

        return row;
    }

    private void OnPlayerSpellsExpandedChanged(Guid playerGuid, bool isExpanded)
    {
        if (isExpanded)
        {
            _expandedSpellPlayerGuids.Add(playerGuid);
        }
        else
        {
            _expandedSpellPlayerGuids.Remove(playerGuid);
        }
    }

    private void OnMobExpandedChanged(Guid mobId, bool isExpanded)
    {
        if (isExpanded)
        {
            _expandedMobIds.Add(mobId);
        }
        else
        {
            _expandedMobIds.Remove(mobId);
        }
    }

    private void RebuildSnapshotRows()
    {
        var snapshot = SelectedSnapshot?.Snapshot;
        if (snapshot is null)
        {
            _rows = [];
            RaiseRows();
            return;
        }

        var rows = snapshot.DamageMeter.Select(player =>
        {
            var (value, rate, barPercentage, totalPercentage, mode) =
                SelectedSnapshotSort.Value switch
                {
                    DamageMeterDisplaySort.Heal
                        or DamageMeterDisplaySort.Hps =>
                        (player.Heal, player.Hps, player.HealInPercent,
                            player.HealPercentage, DamageMeterRowMode.Heal),
                    DamageMeterDisplaySort.TakenDamage =>
                        (player.TakenDamage, 0d,
                            player.TakenDamageInPercent,
                            player.TakenDamagePercentage,
                            DamageMeterRowMode.TakenDamage),
                    _ => (player.Damage, player.Dps,
                        player.DamageInPercent,
                        player.DamagePercentage,
                        DamageMeterRowMode.Damage)
                };
            var row = new DamageMeterPlayerRowViewModel(
                player.CauserGuid,
                player.Name,
                value,
                rate,
                barPercentage,
                totalPercentage,
                player.HealInPercent,
                player.OverhealedPercentageOfTotalHealing,
                player.CombatTime,
                mode,
                GetWeaponBrush(player.ShopSubCategory),
                player.Spells.Select(spell =>
                    CreateSpellRow(
                        spell.SpellIndex,
                        spell.ItemIndex,
                        ResolveLiveSpellDisplayName(spell.SpellIndex, spell.UniqueName),
                        spell.DamageHealShortString.Length > 0
                            ? spell.DamageHealShortString
                            : DamageMeterSnapshotFactory.FormatShort(
                                spell.DamageHealValue),
                        spell.Ticks,
                        spell.DamageInPercent,
                        spell.DamagePercentage,
                        spell.HealthChangeType == 1))
                    .ToArray());
            var itemIndex = _itemIndexResolver(
                player.CauserMainHandItemUniqueName);
            if (itemIndex is > 0)
            {
                AttachItemImage(row, itemIndex.Value);
            }

            return row;
        });

        _rows = SelectedSnapshotSort.Value switch
        {
            DamageMeterDisplaySort.Damage =>
                rows.OrderByDescending(x => x.BarPercentage).ToArray(),
            DamageMeterDisplaySort.Dps =>
                rows.OrderByDescending(x => x.RateValue).ToArray(),
            DamageMeterDisplaySort.Name =>
                rows.OrderBy(x => x.Name, StringComparer.CurrentCulture)
                    .ToArray(),
            DamageMeterDisplaySort.Heal =>
                rows.OrderByDescending(x => x.BarPercentage).ToArray(),
            DamageMeterDisplaySort.Hps =>
                rows.OrderByDescending(x => x.RateValue).ToArray(),
            _ => rows.OrderByDescending(x => x.RawValue).ToArray()
        };
        RaiseRows();
    }

    private void RaiseRows()
    {
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(ClipboardText));
        OnPropertyChanged(nameof(SnapshotClipboardText));
        OnPropertyChanged(nameof(CanTakeSnapshot));
    }

    private void RebuildTopStatistics()
    {
        if (SelectedRootTabIndex == 1)
        {
            RebuildSnapshotTopStatistics();
            return;
        }

        if (_hasLiveCaptureData)
        {
            var contentFilter = SelectedContentFilter.ContentType;
            var liveSnapshot = _captureAdapter.CreateStatsSnapshot(
                contentFilter,
                resolveSpellUniqueName: ResolveSpellDisplayName);
            var playersForStats = contentFilter.HasValue
                ? _captureAdapter.SnapshotContentPlayers(contentFilter.Value)
                : _session.Players;
            var legacyTop = contentFilter.HasValue
                ? DamageMeterTopStatisticsSnapshot.Empty
                : _session.TopStatistics;
            ApplyCurrentV10Stats(liveSnapshot, legacyTop, playersForStats, _session.YourStats);
            return;
        }

        if (_fixtureV10Stats is not null)
        {
            ApplyCurrentV10Stats(_fixtureV10Stats, _session.TopStatistics, _session.Players, _session.YourStats);
            return;
        }

        var top = _session.TopStatistics;
        TopSingleHits = ProjectTopEntries(top.TopSingleHits);
        TopSingleHeals = ProjectTopEntries(top.TopSingleHeals);
        TopLastHits = ProjectTopEntries(top.TopLastHits);
        TopOverheals = ProjectTopEntries(top.TopOverheals);
        TopTakenDamage = ProjectTopEntries(top.TopTakenDamage);
        TopBurstDamageFiveSeconds =
            ProjectTopEntries(top.TopBurstDamageFiveSeconds);
        TopBurstDamageTenSeconds =
            ProjectTopEntries(top.TopBurstDamageTenSeconds);
        TopAttackedTargets = ProjectTopEntries(top.TopAttackedTargets);
        TopTotalDamage = ProjectPlayerTotals(_session.Players, p => p.Damage);
        TopEffectiveHealing = ProjectPlayerTotals(_session.Players, p => p.Heal);
        TopMobKillContribution = ProjectTopEntriesWithShare(top.TopLastHits);
        DamageTypeTotals = BuildEmptyDamageTypeTotals();
        var spellTop = ProjectTopSpellsFromPlayers(_session.Players);
        TopDamageSpellsLeftColumn = spellTop.Take(5).ToArray();
        TopDamageSpellsRightColumn = spellTop.Skip(5).Take(5).ToArray();
        UpdateHighlights(_session.YourStats.FightCount, _session.YourStats.CombatTime);
        RaiseTopStatistics();
    }

    private void ApplyCurrentV10Stats(
        CurrentDamageStatsSnapshotDto dto,
        DamageMeterTopStatisticsSnapshot legacyTop,
        IReadOnlyList<DamageMeterPlayerSnapshot> players,
        DamageMeterYourStatsSnapshot yourStats)
    {
        TopSingleHits = legacyTop.TopSingleHits.Count > 0
            ? ProjectTopEntries(legacyTop.TopSingleHits)
            : ProjectV10TopEntries(dto.TopSingleHits);
        TopSingleHeals = legacyTop.TopSingleHeals.Count > 0
            ? ProjectTopEntries(legacyTop.TopSingleHeals)
            : ProjectV10TopEntries(dto.TopSingleHeals);
        TopLastHits = legacyTop.TopLastHits.Count > 0
            ? ProjectTopEntries(legacyTop.TopLastHits)
            : ProjectV10TopEntries(dto.TopLastHits);
        TopOverheals = legacyTop.TopOverheals.Count > 0
            ? ProjectTopEntries(legacyTop.TopOverheals)
            : ProjectV10TopEntries(dto.TopOverheals);
        TopTakenDamage = legacyTop.TopTakenDamage.Count > 0
            ? ProjectTopEntries(legacyTop.TopTakenDamage)
            : ProjectV10TopEntries(dto.TopTakenDamage);
        TopBurstDamageFiveSeconds = legacyTop.TopBurstDamageFiveSeconds.Count > 0
            ? ProjectTopEntries(legacyTop.TopBurstDamageFiveSeconds)
            : ProjectV10TopEntries(dto.TopBurstDamageFiveSeconds);
        TopBurstDamageTenSeconds = legacyTop.TopBurstDamageTenSeconds.Count > 0
            ? ProjectTopEntries(legacyTop.TopBurstDamageTenSeconds)
            : ProjectV10TopEntries(dto.TopBurstDamageTenSeconds);
        TopAttackedTargets = legacyTop.TopAttackedTargets.Count > 0
            ? ProjectTopEntries(legacyTop.TopAttackedTargets)
            : ProjectV10TopEntries(dto.TopAttackedTargets);

        TopTotalDamage = dto.TopTotalDamage.Count > 0
            ? ProjectV10TopEntries(dto.TopTotalDamage)
            : ProjectPlayerTotals(players, p => p.Damage);
        TopEffectiveHealing = dto.TopEffectiveHealing.Count > 0
            ? ProjectV10TopEntries(dto.TopEffectiveHealing)
            : ProjectPlayerTotals(players, p => p.Heal);
        TopMobKillContribution = dto.TopMobKillContribution.Count > 0
            ? ProjectV10TopEntries(dto.TopMobKillContribution)
            : ProjectTopEntriesWithShare(legacyTop.TopLastHits);

        DamageTypeTotals = ProjectDamageTypeTotals(dto.DamageTypeTotals);
        var spells = dto.TopDamageSpells.Count > 0
            ? dto.TopDamageSpells
                .Take(10)
                .Select(s => CreateTopSpellEntry(
                    s.Rank,
                    s.SpellIndex,
                    string.IsNullOrWhiteSpace(s.UniqueName)
                        ? ResolveSpellDisplayName(s.SpellIndex)
                        : s.UniqueName,
                    s.Value,
                    s.BarPercentage,
                    s.SharePercentage))
                .ToArray()
            : ProjectTopSpellsFromPlayers(players);
        TopDamageSpellsLeftColumn = spells.Take(5).ToArray();
        TopDamageSpellsRightColumn = spells.Skip(5).Take(5).ToArray();

        var fightCount = dto.TrackedFightCount > 0 ? dto.TrackedFightCount : yourStats.FightCount;
        var fightDuration = dto.TrackedFightDuration > TimeSpan.Zero ? dto.TrackedFightDuration : yourStats.CombatTime;
        UpdateHighlights(fightCount, fightDuration);
        RaiseTopStatistics();
    }

    private void RaiseTopStatistics()
    {
        OnPropertyChanged(nameof(HighlightBiggestHit));
        OnPropertyChanged(nameof(HighlightPeakDpsFiveSeconds));
        OnPropertyChanged(nameof(HighlightPeakDpsTenSeconds));
        OnPropertyChanged(nameof(HighlightTopHealer));
        OnPropertyChanged(nameof(HighlightTopDamageTaken));
        OnPropertyChanged(nameof(TrackedFightCountText));
        OnPropertyChanged(nameof(TrackedFightDurationText));
        OnPropertyChanged(nameof(TopSingleHits));
        OnPropertyChanged(nameof(TopSingleHeals));
        OnPropertyChanged(nameof(TopTotalDamage));
        OnPropertyChanged(nameof(TopEffectiveHealing));
        OnPropertyChanged(nameof(TopLastHits));
        OnPropertyChanged(nameof(TopMobKillContribution));
        OnPropertyChanged(nameof(TopOverheals));
        OnPropertyChanged(nameof(TopTakenDamage));
        OnPropertyChanged(nameof(TopBurstDamageFiveSeconds));
        OnPropertyChanged(nameof(TopBurstDamageTenSeconds));
        OnPropertyChanged(nameof(TopAttackedTargets));
        OnPropertyChanged(nameof(DamageTypeTotals));
        OnPropertyChanged(nameof(TopDamageSpellsLeftColumn));
        OnPropertyChanged(nameof(TopDamageSpellsRightColumn));
    }

    private void RebuildSnapshotTopStatistics()
    {
        var snapshot = SelectedSnapshot?.Snapshot;
        var top = snapshot?.DamageStats ?? new();
        TopSingleHits = ProjectTopEntries(top.TopSingleHits);
        TopSingleHeals = ProjectTopEntries(top.TopSingleHeals);
        TopLastHits = ProjectTopEntries(top.TopLastHits);
        TopOverheals = ProjectTopEntries(top.TopOverheals);
        TopTakenDamage = ProjectTopEntries(top.TopTakenDamage);
        TopBurstDamageFiveSeconds =
            ProjectTopEntries(top.TopBurstDamageFiveSeconds);
        TopBurstDamageTenSeconds =
            ProjectTopEntries(top.TopBurstDamageTenSeconds);
        TopAttackedTargets = ProjectTopEntries(top.TopAttackedTargets);
        TopTotalDamage = snapshot is null
            ? []
            : ProjectSnapshotPlayerTotals(snapshot.DamageMeter, p => p.Damage);
        TopEffectiveHealing = snapshot is null
            ? []
            : ProjectSnapshotPlayerTotals(snapshot.DamageMeter, p => p.Heal);
        TopMobKillContribution = ProjectTopEntriesWithShare(top.TopLastHits);
        DamageTypeTotals = snapshot is not null && _fixtureV10Stats is not null
            ? ProjectDamageTypeTotals(_fixtureV10Stats.DamageTypeTotals)
            : BuildEmptyDamageTypeTotals();
        var spellTop = snapshot is not null && _fixtureV10Stats is not null
            ? _fixtureV10Stats.TopDamageSpells
                .Take(10)
                .Select(s => new DamageMeterSpellTopEntryViewModel(
                    s.Rank,
                    s.UniqueName,
                    s.Value,
                    s.BarPercentage,
                    s.SharePercentage))
                .ToArray()
            : ProjectTopSpellsFromSnapshot(snapshot?.DamageMeter);
        TopDamageSpellsLeftColumn = spellTop.Take(5).ToArray();
        TopDamageSpellsRightColumn = spellTop.Skip(5).Take(5).ToArray();

        var fightCount = int.TryParse(snapshot?.YourStats?.FightCount, out var fc) ? fc : 0;
        var duration = ParseCombatDuration(snapshot?.YourStats?.CombatTime);
        UpdateHighlights(fightCount, duration);
        RaiseTopStatistics();
    }

    private void UpdateHighlights(int fightCount, TimeSpan fightDuration)
    {
        HighlightBiggestHit = TopSingleHits.Count > 0
            ? new(TopSingleHits[0].PlayerName, TopSingleHits[0].ValueText)
            : DamageMeterHighlightViewModel.Empty;
        HighlightPeakDpsFiveSeconds = TopBurstDamageFiveSeconds.Count > 0
            ? new(
                TopBurstDamageFiveSeconds[0].PlayerName,
                $"{DamageMeterSnapshotFactory.FormatShort(TopBurstDamageFiveSeconds[0].Value / 5d)}/dps")
            : DamageMeterHighlightViewModel.Empty;
        HighlightPeakDpsTenSeconds = TopBurstDamageTenSeconds.Count > 0
            ? new(
                TopBurstDamageTenSeconds[0].PlayerName,
                $"{DamageMeterSnapshotFactory.FormatShort(TopBurstDamageTenSeconds[0].Value / 10d)}/dps")
            : DamageMeterHighlightViewModel.Empty;
        HighlightTopHealer = TopEffectiveHealing.Count > 0
            ? new(TopEffectiveHealing[0].PlayerName, TopEffectiveHealing[0].ValueText)
            : TopSingleHeals.Count > 0
                ? new(TopSingleHeals[0].PlayerName, TopSingleHeals[0].ValueText)
                : DamageMeterHighlightViewModel.Empty;
        HighlightTopDamageTaken = TopTakenDamage.Count > 0
            ? new(TopTakenDamage[0].PlayerName, TopTakenDamage[0].ValueText)
            : DamageMeterHighlightViewModel.Empty;
        TrackedFightCountText = fightCount.ToString(Translations.Culture);
        TrackedFightDurationText = FormatDuration(fightDuration);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "0:00";
        }

        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{(int)duration.TotalMinutes}:{duration.Seconds:00}";
    }

    private static TimeSpan ParseCombatDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return TimeSpan.Zero;
        }

        var parts = text.Split(':');
        if (parts.Length == 2
            && int.TryParse(parts[0], out var m)
            && int.TryParse(parts[1], out var s))
        {
            return new TimeSpan(0, m, s);
        }

        if (parts.Length == 3
            && int.TryParse(parts[0], out var h)
            && int.TryParse(parts[1], out var min)
            && int.TryParse(parts[2], out var sec))
        {
            return new TimeSpan(h, min, sec);
        }

        return TimeSpan.Zero;
    }

    private IReadOnlyList<DamageMeterDamageTypeViewModel> ProjectDamageTypeTotals(
        IReadOnlyList<CurrentDamageTypeStatsEntryDto> entries)
    {
        var byType = entries.ToDictionary(e => e.DamageType);
        return
        [
            CreateDamageTypeVm(CurrentDamageType.Physical, byType.GetValueOrDefault(CurrentDamageType.Physical)),
            CreateDamageTypeVm(CurrentDamageType.Magic, byType.GetValueOrDefault(CurrentDamageType.Magic)),
            CreateDamageTypeVm(CurrentDamageType.True, byType.GetValueOrDefault(CurrentDamageType.True))
        ];
    }

    private IReadOnlyList<DamageMeterDamageTypeViewModel> BuildEmptyDamageTypeTotals()
    {
        return
        [
            CreateDamageTypeVm(CurrentDamageType.Physical, null),
            CreateDamageTypeVm(CurrentDamageType.Magic, null),
            CreateDamageTypeVm(CurrentDamageType.True, null)
        ];
    }

    private DamageMeterDamageTypeViewModel CreateDamageTypeVm(
        CurrentDamageType damageType,
        CurrentDamageTypeStatsEntryDto? entry)
    {
        var (label, colorHex, iconGlyph) = damageType switch
        {
            CurrentDamageType.Physical => (Translations.PhysicalDamage, "#C5242E", "\uf6de"),
            CurrentDamageType.Magic => (Translations.MagicDamage, "#3498DB", "\uf0d0"),
            _ => (Translations.TrueDamage, "#E67E22", "\uf0e7")
        };
        var value = entry?.Value ?? 0;
        var barPct = entry?.BarPercentage ?? 0;
        var sharePct = entry?.SharePercentage ?? 0;
        return new DamageMeterDamageTypeViewModel(
            damageType,
            label,
            value,
            barPct,
            sharePct,
            GetCachedBrush(colorHex),
            iconGlyph);
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel> ProjectV10TopEntries(
        IEnumerable<CurrentDamageStatsEntryDto>? entries)
    {
        return (entries ?? [])
            .Select(entry => new DamageMeterTopEntryViewModel(
                entry.Rank,
                entry.PlayerName,
                entry.Value,
                entry.BarPercentage,
                entry.SharePercentage,
                entry.Detail))
            .ToArray();
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel> ProjectPlayerTotals(
        IEnumerable<DamageMeterPlayerSnapshot> players,
        Func<DamageMeterPlayerSnapshot, long> selector)
    {
        var ranked = players
            .Select(p => (p.Name, Value: selector(p)))
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .Take(5)
            .ToArray();
        var max = ranked.Select(x => x.Value).DefaultIfEmpty().Max();
        var total = ranked.Sum(x => x.Value);
        return ranked
            .Select((x, idx) => new DamageMeterTopEntryViewModel(
                idx + 1,
                x.Name,
                x.Value,
                Percent(x.Value, max),
                Percent(x.Value, total)))
            .ToArray();
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel> ProjectSnapshotPlayerTotals(
        IEnumerable<DamageMeterStoredPlayer> players,
        Func<DamageMeterStoredPlayer, long> selector)
    {
        var ranked = players
            .Select(p => (p.Name, Value: selector(p)))
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .Take(5)
            .ToArray();
        var max = ranked.Select(x => x.Value).DefaultIfEmpty().Max();
        var total = ranked.Sum(x => x.Value);
        return ranked
            .Select((x, idx) => new DamageMeterTopEntryViewModel(
                idx + 1,
                x.Name,
                x.Value,
                Percent(x.Value, max),
                Percent(x.Value, total)))
            .ToArray();
    }

    private IReadOnlyList<DamageMeterSpellTopEntryViewModel> ProjectTopSpellsFromPlayers(
        IEnumerable<DamageMeterPlayerSnapshot> players)
    {
        var aggregated = players
            .SelectMany(p => p.Spells)
            .Where(s => s.Type == DamageMeterContributionType.Damage && s.Value > 0)
            .GroupBy(s => s.SpellIndex)
            .Select(g => (
                SpellIndex: g.Key,
                Name: ResolveLiveSpellDisplayName(g.Key, g.Select(x => x.UniqueName).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)) ?? string.Empty),
                Value: g.Sum(x => x.Value)))
            .OrderByDescending(x => x.Value)
            .Take(10)
            .ToArray();
        var max = aggregated.Select(x => x.Value).DefaultIfEmpty().Max();
        var total = aggregated.Sum(x => x.Value);
        return aggregated
            .Select((x, idx) => CreateTopSpellEntry(
                idx + 1,
                x.SpellIndex,
                x.Name,
                x.Value,
                Percent(x.Value, max),
                Percent(x.Value, total)))
            .ToArray();
    }

    private IReadOnlyList<DamageMeterSpellTopEntryViewModel> ProjectTopSpellsFromSnapshot(
        IEnumerable<DamageMeterStoredPlayer>? players)
    {
        if (players is null)
        {
            return [];
        }

        var aggregated = players
            .SelectMany(p => p.Spells)
            .Where(s => s.HealthChangeType == 0 && s.DamageHealValue > 0)
            .GroupBy(s => s.SpellIndex)
            .Select(g => (
                SpellIndex: g.Key,
                Name: ResolveLiveSpellDisplayName(g.Key, g.Select(x => x.UniqueName).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)) ?? string.Empty),
                Value: g.Sum(x => x.DamageHealValue)))
            .OrderByDescending(x => x.Value)
            .Take(10)
            .ToArray();
        var max = aggregated.Select(x => x.Value).DefaultIfEmpty().Max();
        var total = aggregated.Sum(x => x.Value);
        return aggregated
            .Select((x, idx) => CreateTopSpellEntry(
                idx + 1,
                x.SpellIndex,
                x.Name,
                x.Value,
                Percent(x.Value, max),
                Percent(x.Value, total)))
            .ToArray();
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel>
        ProjectTopEntries(
            IEnumerable<DamageMeterTopStatisticsEntry>? entries)
    {
        var list = (entries ?? []).ToArray();
        var max = list.Select(x => x.Value).DefaultIfEmpty().Max();
        var total = list.Sum(x => x.Value);
        return list
            .Select(entry => new DamageMeterTopEntryViewModel(
                entry.Rank,
                entry.PlayerName,
                entry.Value,
                Percent(entry.Value, max),
                Percent(entry.Value, total)))
            .ToArray();
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel>
        ProjectTopEntriesWithShare(
            IEnumerable<DamageMeterTopStatisticsEntry>? entries)
    {
        return ProjectTopEntries(entries);
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel>
        ProjectTopEntriesWithShare(
            IEnumerable<DamageMeterStoredTopEntry>? entries)
    {
        return ProjectTopEntries(entries);
    }

    private static IReadOnlyList<DamageMeterTopEntryViewModel>
        ProjectTopEntries(
            IEnumerable<DamageMeterStoredTopEntry>? entries)
    {
        var list = (entries ?? []).ToArray();
        var max = list.Select(x => x.Value).DefaultIfEmpty().Max();
        var total = list.Sum(x => x.Value);
        return list
            .Select(entry => new DamageMeterTopEntryViewModel(
                entry.Rank,
                entry.PlayerName,
                entry.Value,
                Percent(entry.Value, max),
                Percent(entry.Value, total)))
            .ToArray();
    }

    private void RebuildYourStats()
    {
        YourStats = SelectedRootTabIndex == 1
            ? SelectedSnapshot?.Snapshot.YourStats ?? new()
            : DamageMeterSnapshotFactory.CreateYourStats(
                _session.YourStats);
        OnPropertyChanged(nameof(YourStats));
    }

    private DamageMeterSpellTopEntryViewModel CreateTopSpellEntry(
        int rank,
        int spellIndex,
        string spellName,
        long value,
        double barPercentage,
        double sharePercentage)
    {
        var entry = new DamageMeterSpellTopEntryViewModel(
            rank,
            spellName,
            value,
            barPercentage,
            sharePercentage,
            spellIndex);
        if (spellIndex <= 0)
        {
            if (_autoAttackImage is not null)
            {
                entry.SpellImage = _autoAttackImage;
            }
        }
        else if (_spellImageResolver is not null)
        {
            AttachTopSpellIconImage(entry, spellIndex);
        }

        return entry;
    }

    private void AttachSpellItemImage(DamageMeterSpellRowViewModel row, int itemIndex)
    {
        if (itemIndex <= 0 || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var loadTask = _itemImageResolver(itemIndex, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                row.ItemImage = cached;
            }

            return;
        }

        _ = AwaitImageAsync(loadTask, img => row.ItemImage = img);
    }

    private void AttachSpellIconImage(DamageMeterSpellRowViewModel row, int spellIndex)
    {
        if (_spellImageResolver is null || spellIndex <= 0 || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var loadTask = _spellImageResolver(spellIndex, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                row.SpellImage = cached;
            }

            return;
        }

        _ = AwaitImageAsync(loadTask, img => row.SpellImage = img);
    }

    private void AttachTopSpellIconImage(DamageMeterSpellTopEntryViewModel entry, int spellIndex)
    {
        if (_spellImageResolver is null || spellIndex <= 0 || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var loadTask = _spellImageResolver(spellIndex, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                entry.SpellImage = cached;
            }

            return;
        }

        _ = AwaitImageAsync(loadTask, img => entry.SpellImage = img);
    }

    private async Task AwaitImageAsync(Task<IImage?> loadTask, Action<IImage> apply)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is not null && !_cancellationToken.IsCancellationRequested)
            {
                if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
                {
                    apply(image);
                }
                else
                {
                    Dispatcher.UIThread.Post(() => apply(image));
                }
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void AttachItemImage(
        DamageMeterPlayerRowViewModel row,
        int itemIndex)
    {
        if (itemIndex <= 0 || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var loadTask = _itemImageResolver(itemIndex, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                row.ItemImage = cached;
            }

            return;
        }

        _ = AwaitItemImageAsync(row, loadTask);
    }

    private async Task AwaitItemImageAsync(
        DamageMeterPlayerRowViewModel row,
        Task<IImage?> loadTask)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is not null && !_cancellationToken.IsCancellationRequested)
            {
                if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
                {
                    row.ItemImage = image;
                }
                else
                {
                    Dispatcher.UIThread.Post(() => row.ItemImage = image);
                }
            }
        }
        catch (OperationCanceledException) when (
            _cancellationToken.IsCancellationRequested)
        {
        }
    }

    private IBrush GetWeaponBrush(int itemIndex)
    {
        return GetWeaponBrush(_shopCategoryResolver(itemIndex));
    }

    private static IBrush GetWeaponBrush(string? shopCategory)
    {
        var color = shopCategory?
            .Trim()
            .ToLowerInvariant() switch
        {
            "sword" => "#FAA307",
            "spear" => "#DAB10B",
            "quarterstaff" => "#9F5EC5",
            "shapeshifterstaff" => "#1D9090",
            "naturestaff" => "#2DB53D",
            "mace" => "#D35F91",
            "holystaff" => "#AFAFAF",
            "hammer" => "#7373D9",
            "froststaff" => "#0797DF",
            "firestaff" => "#C9561D",
            "dagger" => "#A2AD1F",
            "cursestaff" => "#61358D",
            "knuckles" => "#914210",
            "crossbow" => "#00576E",
            "bow" => "#004D39",
            "axe" => "#C5242E",
            "arcanestaff" => "#732653",
            _ => "#555555"
        };
        return GetCachedBrush(color);
    }

    private static double Percent(long value, long total)
    {
        return total <= 0 ? 0 : Math.Min(100, 100d * value / total);
    }

    private static DamageMeterPlayerSnapshot FixturePlayer(
        string name,
        long damage,
        long heal,
        long overheal,
        long takenDamage,
        TimeSpan combatTime,
        int spellIndex)
    {
        var equipment = new TrackingCombatEquipment(
            9_000 + spellIndex,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0);
        return new DamageMeterPlayerSnapshot(
            Guid.NewGuid(),
            name,
            damage,
            heal,
            overheal,
            takenDamage,
            null,
            combatTime,
            [],
            [
                new DamageMeterSpellSnapshot(
                    spellIndex,
                    DamageMeterContributionType.Damage,
                    damage,
                    8)
                {
                    UniqueName = $"FIXTURE_SPELL_{spellIndex}"
                },
                new DamageMeterSpellSnapshot(
                    spellIndex + 1,
                    DamageMeterContributionType.Heal,
                    heal,
                    4)
                {
                    UniqueName = $"FIXTURE_HEAL_{spellIndex}"
                }
            ])
        {
            Equipment = equipment
        };
    }

    private static DamageMeterTopStatisticsSnapshot FixtureTopStatistics()
    {
        static DamageMeterTopStatisticsEntry Entry(
            int rank,
            string player,
            long value)
        {
            return new DamageMeterTopStatisticsEntry(rank, player, value);
        }

        return new DamageMeterTopStatisticsSnapshot(
            [
                Entry(1, "PlayerOne", 9_820),
                Entry(2, "Tank", 4_750),
                Entry(3, "Healer", 1_300)
            ],
            [
                Entry(1, "Healer", 6_400),
                Entry(2, "PlayerOne", 840)
            ],
            [
                Entry(1, "PlayerOne", 7),
                Entry(2, "Tank", 3)
            ],
            [
                Entry(1, "Healer", 1_920),
                Entry(2, "PlayerOne", 510),
                Entry(3, "Tank", 180)
            ],
            [
                Entry(1, "Tank", 14_600),
                Entry(2, "PlayerOne", 3_270),
                Entry(3, "Healer", 1_410)
            ],
            [
                Entry(1, "PlayerOne", 15_800),
                Entry(2, "Tank", 3_500),
                Entry(3, "Healer", 2_600)
            ],
            [
                Entry(1, "PlayerOne", 18_420),
                Entry(2, "Healer", 6_250),
                Entry(3, "Tank", 3_900)
            ],
            [
                Entry(1, "PlayerOne", 12),
                Entry(2, "Tank", 8),
                Entry(3, "Healer", 5)
            ]);
    }

    private static DamageMeterYourStatsSnapshot FixtureYourStats()
    {
        static DamageMeterYourStatsTopEntry Entry(
            int rank,
            string name,
            long value)
        {
            return new DamageMeterYourStatsTopEntry(rank, name, value);
        }

        return new DamageMeterYourStatsSnapshot(
            true,
            18_420,
            248.9189189189,
            3_273.3333333333,
            2_540,
            1_842,
            9_820,
            12_500,
            5_920,
            3_350,
            2_840,
            15.223880597,
            [
                Entry(1, "Tank", 1_760),
                Entry(2, "PlayerOne", 840),
                Entry(3, "Healer", 240)
            ],
            3_270,
            44.1891891892,
            [
                Entry(1, "Mighty Blow", 1_620),
                Entry(2, "Fire Bolt", 980),
                Entry(3, "Auto Attack", 670)
            ],
            TimeSpan.FromSeconds(74),
            3,
            TimeSpan.FromSeconds(24));
    }

    private static DamageMeterStoredSnapshot CreateFixtureSnapshot(
        DamageMeterSessionSnapshot session,
        DateTimeOffset timestamp,
        string location,
        bool isAutoSave)
    {
        var snapshot = new DamageMeterSnapshotFactory().Create(
                           session,
                           timestamp,
                           location,
                           isAutoSave)
                       ?? throw new InvalidOperationException(
                           "The populated fixture must produce a snapshot.");
        return snapshot with
        {
            DamageMeter = snapshot.DamageMeter
                .Select(player => player with
                {
                    CauserMainHandItemUniqueName = player.Name switch
                    {
                        "PlayerOne" => "T6_MAIN_SWORD_FIXTURE",
                        "Healer" => "T6_MAIN_HOLYSTAFF_FIXTURE",
                        "Tank" => "T6_MAIN_MACE_FIXTURE",
                        _ => string.Empty
                    },
                    ShopSubCategory = player.Name switch
                    {
                        "PlayerOne" => "sword",
                        "Healer" => "holystaff",
                        "Tank" => "mace",
                        _ => string.Empty
                    }
                })
                .ToArray()
        };
    }

    private static IReadOnlyList<CurrentCombatMobDamageStats> CreateFixtureMobs(
        DateTime nowUtc)
    {
        var playerOneGuid = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var healerGuid = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var tankGuid = Guid.Parse("33333333-3333-3333-3333-333333333333");

        var boss = new CurrentCombatMobDamageStats
        {
            MobInstanceId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            MobObjectId = 8001,
            ClusterKey = "4001",
            ClusterName = "Mardale",
            ContentType = DashboardContentType.OpenWorld,
            FirstSeenUtc = nowUtc.AddMinutes(-2)
        };
        boss.UpdateMob(new CurrentCombatMobMetadata(
            420,
            "T6_MOB_MORGANACULTIST_BOSS",
            "Boss",
            18_500,
            6,
            IsProvisional: false));
        boss.RecordDamage(playerOneGuid, "PlayerOne", 101, 9101, 11_420, nowUtc.AddSeconds(-48));
        boss.RecordDamage(playerOneGuid, "PlayerOne", 0, 9101, 1_800, nowUtc.AddSeconds(-18));
        boss.RecordDamage(healerGuid, "Healer", 202, 9202, 3_150, nowUtc.AddSeconds(-30));
        boss.RecordDamage(tankGuid, "Tank", 303, 9303, 2_130, nowUtc.AddSeconds(-15));

        var dungeonMob = new CurrentCombatMobDamageStats
        {
            MobInstanceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
            MobObjectId = 8002,
            ClusterKey = "4002",
            ClusterName = "Cairn Darg",
            ContentType = DashboardContentType.SoloDungeon,
            FirstSeenUtc = nowUtc.AddMinutes(-5)
        };
        dungeonMob.UpdateMob(new CurrentCombatMobMetadata(
            421,
            "T7_MOB_UNDEAD_ARCHER_VETERAN",
            "Veteran",
            10_070,
            7,
            IsProvisional: false));
        dungeonMob.RecordDamage(playerOneGuid, "PlayerOne", 101, 9101, 5_200, nowUtc.AddSeconds(-210));
        dungeonMob.RecordDamage(healerGuid, "Healer", 202, 9202, 3_100, nowUtc.AddSeconds(-190));
        dungeonMob.RecordDamage(tankGuid, "Tank", 303, 9303, 1_770, nowUtc.AddSeconds(-175));

        return [boss, dungeonMob];
    }

    private static CurrentDamageStatsSnapshotDto CreateFixtureV10Stats()
    {
        return new CurrentDamageStatsSnapshotDto
        {
            TopTotalDamage =
            [
                new() { Rank = 1, PlayerName = "PlayerOne", Value = 18_420, BarPercentage = 100, SharePercentage = 64.47 },
                new() { Rank = 2, PlayerName = "Healer", Value = 6_250, BarPercentage = 33.93, SharePercentage = 21.88 },
                new() { Rank = 3, PlayerName = "Tank", Value = 3_900, BarPercentage = 21.17, SharePercentage = 13.65 }
            ],
            TopEffectiveHealing =
            [
                new() { Rank = 1, PlayerName = "Healer", Value = 12_800, BarPercentage = 100, SharePercentage = 75.78 },
                new() { Rank = 2, PlayerName = "PlayerOne", Value = 2_840, BarPercentage = 22.19, SharePercentage = 16.81 },
                new() { Rank = 3, PlayerName = "Tank", Value = 1_250, BarPercentage = 9.77, SharePercentage = 7.40 }
            ],
            TopMobKillContribution =
            [
                new() { Rank = 1, PlayerName = "PlayerOne", Value = 7, BarPercentage = 100, SharePercentage = 70.0 },
                new() { Rank = 2, PlayerName = "Tank", Value = 3, BarPercentage = 42.86, SharePercentage = 30.0 }
            ],
            DamageTypeTotals =
            [
                new() { Rank = 1, DamageType = CurrentDamageType.Physical, Value = 17_820, BarPercentage = 100, SharePercentage = 62.37 },
                new() { Rank = 2, DamageType = CurrentDamageType.Magic, Value = 8_250, BarPercentage = 46.30, SharePercentage = 28.88 },
                new() { Rank = 3, DamageType = CurrentDamageType.True, Value = 2_500, BarPercentage = 14.03, SharePercentage = 8.75 }
            ],
            TopDamageSpells =
            [
                new() { Rank = 1, SpellIndex = 101, UniqueName = "Mighty Blow", Value = 14_100, BarPercentage = 100, SharePercentage = 49.35 },
                new() { Rank = 2, SpellIndex = 202, UniqueName = "Smite", Value = 6_250, BarPercentage = 44.33, SharePercentage = 21.88 },
                new() { Rank = 3, SpellIndex = 0, UniqueName = "Auto Attack", Value = 4_320, BarPercentage = 30.64, SharePercentage = 15.12 },
                new() { Rank = 4, SpellIndex = 303, UniqueName = "Defensive Slam", Value = 2_400, BarPercentage = 17.02, SharePercentage = 8.40 },
                new() { Rank = 5, SpellIndex = 304, UniqueName = "Sacred Ground", Value = 1_500, BarPercentage = 10.64, SharePercentage = 5.25 }
            ],
            TrackedFightCount = 3,
            TrackedFightDuration = TimeSpan.FromSeconds(74)
        };
    }

    private void RaiseState()
    {
        OnPropertyChanged(nameof(RecoveryState));
        OnPropertyChanged(nameof(RecoveryMessage));
        OnPropertyChanged(nameof(IsRecoveryNoticeVisible));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsTrackingActive));
        OnPropertyChanged(nameof(TrackingStatusText));
        OnPropertyChanged(nameof(IsMapResetActive));
        OnPropertyChanged(nameof(IsCombatResetActive));
        OnPropertyChanged(nameof(IsAutomaticSnapshotActive));
        OnPropertyChanged(nameof(IsOnlyPlayersActive));
        OnPropertyChanged(nameof(CanChangePolicy));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(CanTakeSnapshot));
        OnPropertyChanged(nameof(TrackingToggleGlyph));
        OnPropertyChanged(nameof(TrackingToggleBrush));
        RaiseSnapshotState();
        foreach (var command in new[]
                 {
                     ToggleTrackingCommand,
                     ToggleMapResetCommand,
                     ToggleCombatResetCommand,
                     ToggleAutomaticSnapshotCommand,
                     ToggleOnlyPlayersCommand,
                     ToggleShortClipboardCommand,
                     TakeSnapshotCommand,
                     DeleteSelectedSnapshotCommand
                 }.OfType<DelegateCommand>())
        {
            command.RaiseCanExecuteChanged();
        }
    }

    private void RaiseSnapshotState()
    {
        OnPropertyChanged(nameof(CanDeleteSelectedSnapshot));
        OnPropertyChanged(nameof(CanDeleteAllSnapshots));
        OnPropertyChanged(nameof(CanCopySnapshot));
        OnPropertyChanged(nameof(SnapshotClipboardText));
        if (DeleteSelectedSnapshotCommand is DelegateCommand command)
        {
            command.RaiseCanExecuteChanged();
        }
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
    }
}

internal enum DamageMeterRowMode
{
    Damage,
    Heal,
    TakenDamage
}

internal sealed class DamageMeterPlayerRowViewModel :
    INotifyPropertyChanged
{
    private readonly Action<Guid, bool>? _onSpellsExpandedChanged;
    private IImage? _itemImage;

    public DamageMeterPlayerRowViewModel(
        Guid characterGuid,
        string name,
        long rawValue,
        double rateValue,
        double barPercentage,
        double totalPercentage,
        double healBarPercentage,
        double overhealPercentage,
        TimeSpan combatTime,
        DamageMeterRowMode mode,
        IBrush barBrush,
        IReadOnlyList<DamageMeterSpellRowViewModel> spells,
        bool isSpellsVisible = false,
        Action<Guid, bool>? onSpellsExpandedChanged = null)
    {
        CharacterGuid = characterGuid;
        Name = name;
        RawValue = rawValue;
        RateValue = rateValue;
        BarPercentage = barPercentage;
        TotalPercentage = totalPercentage;
        HealBarPercentage = healBarPercentage;
        OverhealPercentage = overhealPercentage;
        CombatTime = combatTime;
        Mode = mode;
        BarBrush = barBrush;
        Spells = spells;
        IsSpellsVisible = isSpellsVisible;
        _onSpellsExpandedChanged = onSpellsExpandedChanged;
        ToggleSpellsCommand = new DelegateCommand(() =>
        {
            IsSpellsVisible = !IsSpellsVisible;
            _onSpellsExpandedChanged?.Invoke(CharacterGuid, IsSpellsVisible);
        });
    }

    public Guid CharacterGuid { get; }
    public string Name { get; }
    public long RawValue { get; }
    public double RateValue { get; }
    public double BarPercentage { get; }
    public double TotalPercentage { get; }
    public double HealBarPercentage { get; }
    public double OverhealPercentage { get; }
    public TimeSpan CombatTime { get; }
    public DamageMeterRowMode Mode { get; }
    public IBrush BarBrush { get; }
    public IImage? ItemImage
    {
        get => _itemImage;
        set
        {
            if (ReferenceEquals(_itemImage, value))
            {
                return;
            }

            _itemImage = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(ItemImage)));
        }
    }
    public IReadOnlyList<DamageMeterSpellRowViewModel> Spells { get; }
    public ICommand ToggleSpellsCommand { get; }
    public bool IsDamage => Mode == DamageMeterRowMode.Damage;
    public bool IsHeal => Mode == DamageMeterRowMode.Heal;
    public bool IsTakenDamage => Mode == DamageMeterRowMode.TakenDamage;
    public string ValueText => DamageMeterSnapshotFactory.FormatShort(RawValue);
    public string RateText => RateValue <= 0
        ? string.Empty
        : $"{DamageMeterSnapshotFactory.FormatShort(RateValue)}/"
          + (IsHeal ? "hps" : "dps");
    public string CombatTimeText =>
        $"{(int) CombatTime.TotalHours:00}:{CombatTime.Minutes:00}:"
        + $"{CombatTime.Seconds:00}";

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsSpellsVisible
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsSpellsVisible)));
        }
    }
}

internal sealed class DamageMeterSpellRowViewModel : INotifyPropertyChanged
{
    private static readonly IBrush DamageValueBrush = new ImmutableSolidColorBrush(Color.Parse("#D03639"));
    private static readonly IBrush HealValueBrush = new ImmutableSolidColorBrush(Color.Parse("#24A850"));
    private IImage? _itemImage;
    private IImage? _spellImage;

    public DamageMeterSpellRowViewModel(
        string name,
        string valueText,
        long ticks,
        double barPercentage,
        double totalPercentage,
        bool isHeal = false,
        int spellIndex = 0,
        int itemIndex = 0)
    {
        Name = name;
        ValueText = valueText;
        Ticks = ticks;
        BarPercentage = barPercentage;
        TotalPercentage = totalPercentage;
        IsHeal = isHeal;
        SpellIndex = spellIndex;
        ItemIndex = itemIndex;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string ValueText { get; }
    public long Ticks { get; }
    public double BarPercentage { get; }
    public double TotalPercentage { get; }
    public bool IsHeal { get; }
    public int SpellIndex { get; }
    public int ItemIndex { get; }
    public IBrush ValueBrush => IsHeal ? HealValueBrush : DamageValueBrush;

    public IImage? ItemImage
    {
        get => _itemImage;
        set
        {
            if (ReferenceEquals(_itemImage, value))
            {
                return;
            }

            _itemImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ItemImage)));
        }
    }

    public IImage? SpellImage
    {
        get => _spellImage;
        set
        {
            if (ReferenceEquals(_spellImage, value))
            {
                return;
            }

            _spellImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SpellImage)));
        }
    }
}

internal sealed record DamageMeterSnapshotOptionViewModel(
    DamageMeterStoredSnapshot Snapshot,
    string DisplayName);

internal sealed record DamageMeterTopEntryViewModel(
    int Rank,
    string PlayerName,
    long Value,
    double BarPercentage = 0,
    double SharePercentage = 0,
    string Detail = "")
{
    public string ValueText => DamageMeterSnapshotFactory.FormatShort(Value);
    public string SharePercentageText => $"{SharePercentage:N1}%";
    public bool HasSharePercentage => SharePercentage > 0;
}

internal sealed record DamageMeterHighlightViewModel(
    string PlayerName,
    string ValueText)
{
    public static DamageMeterHighlightViewModel Empty { get; } = new("-", "0");
}

internal sealed record DamageMeterDamageTypeViewModel(
    CurrentDamageType DamageType,
    string DisplayName,
    long Value,
    double BarPercentage,
    double SharePercentage,
    IBrush AccentBrush,
    string IconGlyph)
{
    public string ValueText => DamageMeterSnapshotFactory.FormatShort(Value);
    public string SharePercentageText => $"{SharePercentage:N1}%";
}

internal sealed class DamageMeterSpellTopEntryViewModel : INotifyPropertyChanged
{
    private IImage? _spellImage;

    public DamageMeterSpellTopEntryViewModel(
        int rank,
        string spellName,
        long value,
        double barPercentage,
        double sharePercentage,
        int spellIndex = 0)
    {
        Rank = rank;
        SpellName = spellName;
        Value = value;
        BarPercentage = barPercentage;
        SharePercentage = sharePercentage;
        SpellIndex = spellIndex;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Rank { get; }
    public string SpellName { get; }
    public long Value { get; }
    public double BarPercentage { get; }
    public double SharePercentage { get; }
    public int SpellIndex { get; }
    public string ValueText => DamageMeterSnapshotFactory.FormatShort(Value);
    public string SharePercentageText => $"{SharePercentage:N1}%";

    public IImage? SpellImage
    {
        get => _spellImage;
        set
        {
            if (ReferenceEquals(_spellImage, value))
            {
                return;
            }

            _spellImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SpellImage)));
        }
    }
}

internal sealed class DamageMeterMobRowViewModel : INotifyPropertyChanged
{
    private readonly Action<Guid, bool>? _onExpandedChanged;
    private bool _isExpanded;

    public DamageMeterMobRowViewModel(
        Guid mobInstanceId,
        string name,
        string uniqueName,
        string tierDisplay,
        string categoryDisplay,
        string firstAttackTimeText,
        long damage,
        double damagePercentage,
        double dps,
        TimeSpan combatTime,
        int playerCount,
        DashboardContentType contentType,
        string contentTypeName,
        string mapName,
        int mapTier,
        IReadOnlyList<DamageMeterPlayerRowViewModel> players,
        bool isExpanded = false,
        Action<Guid, bool>? onExpandedChanged = null)
    {
        MobInstanceId = mobInstanceId;
        Name = name;
        UniqueName = uniqueName;
        TierDisplay = tierDisplay;
        CategoryDisplay = categoryDisplay;
        FirstAttackTimeText = firstAttackTimeText;
        Damage = damage;
        DamagePercentage = damagePercentage;
        Dps = dps;
        CombatTime = combatTime;
        PlayerCount = playerCount;
        ContentType = contentType;
        ContentTypeName = contentTypeName;
        MapName = mapName;
        MapTier = mapTier;
        Players = players;
        _isExpanded = isExpanded;
        _onExpandedChanged = onExpandedChanged;
        ToggleExpandedCommand = new DelegateCommand(() =>
        {
            IsExpanded = !IsExpanded;
            _onExpandedChanged?.Invoke(MobInstanceId, IsExpanded);
        });
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid MobInstanceId { get; }
    public string Name { get; }
    public string UniqueName { get; }
    public string TierDisplay { get; }
    public bool HasTier => !string.IsNullOrWhiteSpace(TierDisplay);
    public string CategoryDisplay { get; }
    public bool HasCategory => !string.IsNullOrWhiteSpace(CategoryDisplay);
    public string FirstAttackTimeText { get; }
    public long Damage { get; }
    public string DamageText => DamageMeterSnapshotFactory.FormatShort(Damage);
    public double DamagePercentage { get; }
    public string DamagePercentageText => $"{DamagePercentage:N2}%";
    public double Dps { get; }
    public string DpsText => $"{DamageMeterSnapshotFactory.FormatShort(Dps)}/dps";
    public TimeSpan CombatTime { get; }
    public string CombatTimeText =>
        $"{(int)CombatTime.TotalHours:00}:{CombatTime.Minutes:00}:{CombatTime.Seconds:00}";
    public int PlayerCount { get; }
    public DashboardContentType ContentType { get; }
    public string ContentTypeName { get; }
    public string MapName { get; }
    public int MapTier { get; }
    public string MapTierString => MapTier > 0 ? $"T{MapTier}" : string.Empty;
    public bool HasMapTier => MapTier > 0;
    public IReadOnlyList<DamageMeterPlayerRowViewModel> Players { get; }
    public ICommand ToggleExpandedCommand { get; }
    public string ChevronGlyph => IsExpanded ? "\uf077" : "\uf078";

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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChevronGlyph)));
        }
    }
}
