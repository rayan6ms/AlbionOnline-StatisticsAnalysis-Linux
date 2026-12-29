using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.MapHistory;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class MapHistoryEntryViewModel : INotifyPropertyChanged
{
    private static readonly Color Background1Color = Color.Parse("#FF1D2329");
    private static readonly Color ClusterSafeAreaColor = Color.Parse("#FF4B6EA0");
    private static readonly Color ClusterIslandColor = Color.Parse("#FF1F9E6E");
    private static readonly Color ClusterYellowColor = Color.Parse("#FFF2A60D");
    private static readonly Color ClusterRedColor = Color.Parse("#FFD81320");
    private static readonly Color ClusterBlackColor = Color.Parse("#FF323B43");
    private static readonly Color ClusterAvalonColor = Color.Parse("#FFE9C86D");
    private static readonly Color ClusterMistsColor = Color.Parse("#FF705BCF");

    private static readonly ConcurrentDictionary<CurrentClusterMode, Bitmap?> ModeIconCache = new();
    private static readonly ConcurrentDictionary<int, Bitmap?> ButterflyIconCache = new();
    private static readonly ConcurrentDictionary<CurrentClusterMode, IBrush> BackgroundBrushCache = new();

    private readonly int _entryIndex;
    private readonly Action<int> _onSelectionToggled;
    private readonly Action<int, string> _onNoteChanged;
    private bool _isSelectedInMapHistory;
    private string _mapHistoryNote;

    public MapHistoryEntryViewModel(
        int entryIndex,
        CurrentClusterHistoryEntry entry,
        DashboardTranslations translations,
        Action<int> onSelectionToggled,
        Action<int, string> onNoteChanged)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(translations);

        _entryIndex = entryIndex;
        _onSelectionToggled = onSelectionToggled;
        _onNoteChanged = onNoteChanged;

        Entered = entry.Entered;
        EnteredText = entry.Entered.ToString(translations.Culture);
        TierRomanString = entry.TierRomanString;
        ClusterMode = entry.ClusterMode;
        MapType = entry.MapType;
        ClusterHistoryString1 = entry.ClusterHistoryString1;
        ClusterHistoryString2 = entry.ClusterHistoryString2;
        ClusterHistoryString3 = entry.ClusterHistoryString3;
        HasRandomDungeonLevelIcon = entry.HasRandomDungeonLevelIcon;
        RandomDungeonLevel = entry.RandomDungeonLevel;
        RandomDungeonTierLevelToolTip = entry.RandomDungeonTierLevelToolTip;
        NoteLabel = translations.Note;
        RowBackground = GetRowBackground(entry.ClusterMode);
        ClusterModeIcon = LoadClusterModeIcon(entry.ClusterMode);
        RandomDungeonLevelIcon = entry.HasRandomDungeonLevelIcon
            ? LoadButterflyIcon(entry.RandomDungeonLevel)
            : null;
        _isSelectedInMapHistory = entry.IsSelectedInMapHistory;
        _mapHistoryNote = entry.MapHistoryNote;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DateTime Entered { get; }
    public string EnteredText { get; }
    public string TierRomanString { get; }
    public CurrentClusterMode ClusterMode { get; }
    public CurrentDungeonMapType MapType { get; }
    public string ClusterHistoryString1 { get; }
    public string ClusterHistoryString2 { get; }
    public string ClusterHistoryString3 { get; }
    public bool HasRandomDungeonLevelIcon { get; }
    public int RandomDungeonLevel { get; }
    public string RandomDungeonTierLevelToolTip { get; }
    public string NoteLabel { get; }
    public IBrush RowBackground { get; }
    public Bitmap? ClusterModeIcon { get; }
    public Bitmap? RandomDungeonLevelIcon { get; }

    public Thickness SelectionBorderThickness =>
        IsSelectedInMapHistory ? new Thickness(1) : new Thickness(0);

    public bool IsSelectedInMapHistory
    {
        get => _isSelectedInMapHistory;
        set
        {
            if (_isSelectedInMapHistory == value)
            {
                return;
            }

            _isSelectedInMapHistory = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectionBorderThickness));
        }
    }

    public string MapHistoryNote
    {
        get => _mapHistoryNote;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_mapHistoryNote, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _mapHistoryNote = normalized;
            OnPropertyChanged();
            _onNoteChanged(_entryIndex, normalized);
        }
    }

    public void ToggleSelection()
    {
        IsSelectedInMapHistory = !IsSelectedInMapHistory;
        _onSelectionToggled(_entryIndex);
    }

    internal static IBrush GetRowBackground(CurrentClusterMode mode)
    {
        return BackgroundBrushCache.GetOrAdd(mode, static clusterMode =>
        {
            var startColor = clusterMode switch
            {
                CurrentClusterMode.SafeArea => ClusterSafeAreaColor,
                CurrentClusterMode.Island => ClusterIslandColor,
                CurrentClusterMode.Yellow => ClusterYellowColor,
                CurrentClusterMode.Red => ClusterRedColor,
                CurrentClusterMode.AvalonTunnel => ClusterAvalonColor,
                CurrentClusterMode.Mists => ClusterMistsColor,
                _ => ClusterBlackColor
            };

            return new ImmutableLinearGradientBrush(
                [
                    new ImmutableGradientStop(0.0, startColor),
                    new ImmutableGradientStop(1.0, Background1Color)
                ],
                startPoint: new RelativePoint(0, 1, RelativeUnit.Relative),
                endPoint: new RelativePoint(0.9, 0, RelativeUnit.Relative));
        });
    }

    internal static string GetClusterModeIconFileName(CurrentClusterMode mode) =>
        mode switch
        {
            CurrentClusterMode.SafeArea => "map_blue_icon.png",
            CurrentClusterMode.Yellow => "map_yellow_icon.png",
            CurrentClusterMode.Red => "map_red_icon.png",
            CurrentClusterMode.Black => "map_black_icon.png",
            _ => "map_white_icon.png"
        };

    internal static string? GetButterflyIconFileName(int level) =>
        level switch
        {
            0 => "butterfly_common.png",
            1 => "butterfly_uncommon.png",
            2 => "butterfly_rare.png",
            3 => "butterfly_epic.png",
            4 => "butterfly_legendary.png",
            _ => null
        };

    private static Bitmap? LoadClusterModeIcon(CurrentClusterMode mode)
    {
        return ModeIconCache.GetOrAdd(mode, static clusterMode =>
        {
            var uri = new Uri($"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{GetClusterModeIconFileName(clusterMode)}");
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        });
    }

    private static Bitmap? LoadButterflyIcon(int level)
    {
        return ButterflyIconCache.GetOrAdd(level, static dungeonLevel =>
        {
            var fileName = GetButterflyIconFileName(dungeonLevel);
            if (fileName is null)
            {
                return null;
            }

            var uri = new Uri($"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{fileName}");
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class MapHistoryPanelViewModel : INotifyPropertyChanged
{
    private readonly DashboardTranslations _translations;
    private readonly CurrentMapHistoryService _service = new();
    private readonly CurrentMapHistoryCaptureAdapter _captureAdapter;
    private readonly Func<string, CurrentWorldClusterMetadata?>? _resolveWorld;
    private readonly CurrentMapHistoryLocalization _localization;
    private CurrentMapHistoryStore? _store;

    public MapHistoryPanelViewModel(
        DashboardTranslations translations,
        string? storeFilePath = null,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        Func<bool>? isTrackingAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(translations);
        _translations = translations;
        _resolveWorld = resolveWorld;
        _localization = CreateLocalization(translations);
        _store = string.IsNullOrWhiteSpace(storeFilePath)
            ? null
            : new CurrentMapHistoryStore(storeFilePath);
        _captureAdapter = new CurrentMapHistoryCaptureAdapter(
            _service,
            resolveWorld: _resolveWorld,
            isTrackingAllowed: isTrackingAllowed,
            localization: _localization);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations => _translations;
    public CurrentMapHistoryService Service => _service;
    public CurrentMapHistoryLocalization Localization => _localization;
    public ObservableCollection<MapHistoryEntryViewModel> Entries { get; } = [];
    public bool CanCopySelected => Entries.Any(x => x.IsSelectedInMapHistory);

    private bool _isHostVisible = true;
    private bool _refreshPending;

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
            if (value && _refreshPending)
            {
                _refreshPending = false;
                Refresh();
            }
        }
    }

    public CurrentMapHistoryCaptureReplayResult ApplyCaptureSnapshot(
        TrackingPacketSnapshot? snapshot)
    {
        var result = _captureAdapter.Apply(snapshot);
        if (result.ProcessedMapTransitionCount > 0)
        {
            if (_isHostVisible)
            {
                _refreshPending = false;
                Refresh();
            }
            else
            {
                _refreshPending = true;
            }
        }

        return result;
    }

    public string FormatSelectedForClipboard()
    {
        return _service.FormatSelectedForClipboard();
    }

    public async Task<bool> CopySelectedToClipboardAsync(
        Func<string, Task> setClipboardTextAsync)
    {
        ArgumentNullException.ThrowIfNull(setClipboardTextAsync);
        var text = FormatSelectedForClipboard();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        await setClipboardTextAsync(text);
        return true;
    }

    public async Task<bool> DeleteAllEntriesAsync(
        Func<string, string, Task<bool>> confirmAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmAsync);
        var confirmed = await confirmAsync(
            _translations.DeleteAllMapHistoryEntries,
            _translations.SureDeleteAllMapHistoryEntries);
        if (!confirmed)
        {
            return false;
        }

        _service.Clear();
        Refresh();
        if (_store is not null)
        {
            await _store.SaveAsync(_service.ToDtos(), cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }

    private long _lastSavedRevision = -1;
    private string? _lastSavedStorePath;

    public async Task LoadFromStoreAsync(CancellationToken cancellationToken = default)
    {
        var store = _store;
        if (store is null)
        {
            return;
        }

        var dtos = await store.LoadAsync(cancellationToken);
        var trimmed = _service.LoadFromDtos(dtos, _resolveWorld, _localization);
        if (trimmed)
        {
            var trimmedSaved = await store.SaveAsync(_service.ToDtos(), cancellationToken)
                .ConfigureAwait(false);
            _lastSavedRevision = trimmedSaved ? _service.PersistenceRevision : -1;
            _lastSavedStorePath = trimmedSaved ? store.FilePath : null;
        }
        else
        {
            _lastSavedRevision = _service.PersistenceRevision;
            _lastSavedStorePath = store.FilePath;
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            Refresh();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(Refresh);
        }
    }

    public async Task<bool> SaveToStoreAsync(CancellationToken cancellationToken = default)
    {
        var store = _store;
        if (store is null)
        {
            return false;
        }

        var revision = _service.PersistenceRevision;
        if (_lastSavedRevision == revision
            && string.Equals(_lastSavedStorePath, store.FilePath, StringComparison.Ordinal))
        {
            return true;
        }

        var saved = await store.SaveAsync(_service.ToDtos(), cancellationToken)
            .ConfigureAwait(false);
        if (saved)
        {
            _lastSavedRevision = revision;
            _lastSavedStorePath = store.FilePath;
        }

        return saved;
    }

    public void SwitchStore(string? storeFilePath)
    {
        _store = string.IsNullOrWhiteSpace(storeFilePath)
            ? null
            : new CurrentMapHistoryStore(storeFilePath);
        _lastSavedRevision = -1;
        _lastSavedStorePath = null;
        _captureAdapter.Reset();
    }

    public void Refresh()
    {
        var entries = _service.Entries;
        Entries.Clear();
        for (var i = 0; i < entries.Count; i++)
        {
            Entries.Add(new MapHistoryEntryViewModel(
                i,
                entries[i],
                _translations,
                OnEntrySelectionToggled,
                OnEntryNoteChanged));
        }

        OnPropertyChanged(nameof(CanCopySelected));
    }

    private void OnEntrySelectionToggled(int index)
    {
        _service.ToggleSelection(index);
        OnPropertyChanged(nameof(CanCopySelected));
    }

    private void OnEntryNoteChanged(int index, string note)
    {
        _service.SetNote(index, note);
    }

    private static CurrentMapHistoryLocalization CreateLocalization(
        DashboardTranslations translations)
    {
        return new CurrentMapHistoryLocalization(
            ClusterModeLabel: mode => mode switch
            {
                CurrentClusterMode.SafeArea => translations.SafeArea,
                CurrentClusterMode.Yellow => translations.YellowZone,
                CurrentClusterMode.Red => translations.RedZone,
                CurrentClusterMode.Black => translations.BlackZone,
                CurrentClusterMode.AvalonTunnel => translations.AvalonRoad,
                CurrentClusterMode.Island => translations.Island,
                CurrentClusterMode.Mists => translations.Mists,
                CurrentClusterMode.Unknown => translations.UnknownZone,
                _ => string.Empty
            },
            MapTypeLabel: mapType => mapType switch
            {
                CurrentDungeonMapType.RandomDungeon => translations.Translate("DUNGEON"),
                CurrentDungeonMapType.HellGate => translations.Hellgate,
                CurrentDungeonMapType.CorruptedDungeon => translations.CorruptedLair,
                CurrentDungeonMapType.Island => translations.Island,
                CurrentDungeonMapType.Hideout => translations.Hideout,
                CurrentDungeonMapType.Expedition => translations.Expedition,
                CurrentDungeonMapType.Arena => translations.Arena,
                CurrentDungeonMapType.MistsDungeon => translations.MistsDungeon,
                CurrentDungeonMapType.Mists => translations.Mists,
                CurrentDungeonMapType.AbyssalDepths => translations.AbyssalDepths,
                CurrentDungeonMapType.DragonArea => CurrentClusterRules.DefaultMapTypeLabel(mapType),
                CurrentDungeonMapType.StaticDungeon => CurrentClusterRules.DefaultMapTypeLabel(mapType),
                _ => string.Empty
            });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
