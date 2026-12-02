using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using StatisticsAnalysisTool.ApplicationCore.Guild;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record GuildOperatorOption(
    CurrentEnergyOperator Operator,
    string DisplayName);

internal sealed class GuildSiphonedEnergyOverviewRowViewModel
{
    private static readonly IBrush AccentRed3Brush = new ImmutableSolidColorBrush(Color.Parse("#FFFA494C"));
    private static readonly IBrush AccentGreen3Brush = new ImmutableSolidColorBrush(Color.Parse("#FF35DB6C"));

    public GuildSiphonedEnergyOverviewRowViewModel(
        CurrentSiphonedEnergyOverviewEntry entry,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(culture);

        CharacterName = entry.CharacterName;
        Timestamp = entry.LatestTimestamp;
        TimestampText = entry.LatestTimestamp.ToString(culture);
        Quantity = entry.QuantityIntegerValue;
        QuantityText = entry.QuantityIntegerValue.ToString(culture);
        IsDeposit = entry.IsDeposit;
        QuantityForeground = entry.IsDeposit ? AccentRed3Brush : AccentGreen3Brush;
    }

    public string CharacterName { get; }
    public DateTime Timestamp { get; }
    public string TimestampText { get; }
    public long Quantity { get; }
    public string QuantityText { get; }
    public bool IsDeposit { get; }
    public IBrush QuantityForeground { get; }
}

internal sealed class GuildSiphonedEnergyRowViewModel : INotifyPropertyChanged
{
    private static readonly IBrush TextPrimaryBrush = new ImmutableSolidColorBrush(Color.Parse("#FFF3F6F8"));
    private static readonly IBrush AccentBlue2Brush = new ImmutableSolidColorBrush(Color.Parse("#FF78C2EE"));
    private static readonly IBrush AccentBlueTransparent2Brush = new ImmutableSolidColorBrush(Color.Parse("#3378C2EE"));
    private static readonly IBrush AccentRed3Brush = new ImmutableSolidColorBrush(Color.Parse("#FFFA494C"));
    private static readonly IBrush AccentGreen3Brush = new ImmutableSolidColorBrush(Color.Parse("#FF35DB6C"));

    private readonly Action<CurrentSiphonedEnergyKey, bool> _onDisabledChanged;
    private readonly Action<CurrentSiphonedEnergyKey, bool> _onSelectionChanged;
    private bool _isDisabled;
    private bool _isSelectedForDeletion;

    public GuildSiphonedEnergyRowViewModel(
        CurrentSiphonedEnergyEntry entry,
        DashboardTranslations translations,
        Action<CurrentSiphonedEnergyKey, bool> onDisabledChanged,
        Action<CurrentSiphonedEnergyKey, bool> onSelectionChanged)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(translations);

        Key = entry.Key;
        GuildName = entry.GuildName;
        CharacterName = entry.CharacterName;
        Timestamp = entry.Timestamp;
        TimestampText = entry.Timestamp.ToString(translations.Culture);
        Quantity = entry.QuantityIntegerValue;
        QuantityText = entry.QuantityIntegerValue.ToString(translations.Culture);
        IsDeposit = entry.IsDeposit;
        SelectToDisableToolTip = translations.SelectToDisable;
        SelectToDeleteToolTip = translations.SelectToDelete;
        _isDisabled = entry.IsDisabled;
        _isSelectedForDeletion = entry.IsSelectedForDeletion;
        _onDisabledChanged = onDisabledChanged;
        _onSelectionChanged = onSelectionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CurrentSiphonedEnergyKey Key { get; }
    public string GuildName { get; }
    public string CharacterName { get; }
    public DateTime Timestamp { get; }
    public string TimestampText { get; }
    public long Quantity { get; }
    public string QuantityText { get; }
    public bool IsDeposit { get; }
    public string SelectToDisableToolTip { get; }
    public string SelectToDeleteToolTip { get; }

    public IBrush AccentForeground =>
        IsDisabled ? AccentBlueTransparent2Brush : AccentBlue2Brush;

    public IBrush GuildForeground =>
        IsDisabled ? AccentBlueTransparent2Brush : TextPrimaryBrush;

    public IBrush QuantityForeground =>
        IsDisabled
            ? AccentBlueTransparent2Brush
            : (IsDeposit ? AccentRed3Brush : AccentGreen3Brush);

    public bool IsDisabled
    {
        get => _isDisabled;
        set
        {
            if (_isDisabled == value)
            {
                return;
            }

            _isDisabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AccentForeground));
            OnPropertyChanged(nameof(GuildForeground));
            OnPropertyChanged(nameof(QuantityForeground));
            _onDisabledChanged(Key, value);
        }
    }

    public bool IsSelectedForDeletion
    {
        get => _isSelectedForDeletion;
        set
        {
            if (_isSelectedForDeletion == value)
            {
                return;
            }

            _isSelectedForDeletion = value;
            OnPropertyChanged();
            _onSelectionChanged(Key, value);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class GuildPanelViewModel : INotifyPropertyChanged
{
    private const long MaxManualQuantity = 9_000_000_000_000L;

    private readonly DashboardTranslations _translations;
    private readonly CurrentGuildService _service = new();
    private readonly CurrentGuildCaptureAdapter _captureAdapter;
    private readonly Func<string?> _resolveGuildName;
    private CurrentGuildStore? _store;
    private string _manualCharacterName = string.Empty;
    private string _manualQuantityText = "0";
    private GuildOperatorOption _selectedOperator;
    private string _overviewNameFilter = string.Empty;
    private string _detailsNameFilter = string.Empty;
    private bool _isInfoPopupVisible;
    private bool _isDeleteEntriesButtonEnabled = true;
    private bool _isSelectAllActive;
    private DateTime? _lastUpdateUtc;
    private long _totalSiphonedEnergyQuantity;

    public GuildPanelViewModel(
        DashboardTranslations translations,
        string? storeFilePath = null,
        Func<string?>? resolveGuildName = null,
        Func<bool>? isTrackingActive = null)
    {
        ArgumentNullException.ThrowIfNull(translations);
        _translations = translations;
        _resolveGuildName = resolveGuildName ?? (() => string.Empty);
        _store = string.IsNullOrWhiteSpace(storeFilePath)
            ? null
            : new CurrentGuildStore(storeFilePath);
        _captureAdapter = new CurrentGuildCaptureAdapter(
            _service,
            _resolveGuildName,
            isTrackingActive);

        OperatorOptions =
        [
            new(CurrentEnergyOperator.Deposit, translations.Deposit),
            new(CurrentEnergyOperator.Withdraw, translations.Withdraw)
        ];
        _selectedOperator = OperatorOptions[0];
        AddManualEntryCommand = new DelegateCommand(() => AddManualEntry());
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations => _translations;
    public IReadOnlyList<GuildOperatorOption> OperatorOptions { get; }
    public ObservableCollection<GuildSiphonedEnergyOverviewRowViewModel> OverviewEntries { get; } = [];
    public ObservableCollection<GuildSiphonedEnergyRowViewModel> Entries { get; } = [];
    public ICommand AddManualEntryCommand { get; }

    public string ManualCharacterName
    {
        get => _manualCharacterName;
        set => SetField(ref _manualCharacterName, value ?? string.Empty);
    }

    public string ManualQuantityText
    {
        get => _manualQuantityText;
        set => SetField(ref _manualQuantityText, value ?? string.Empty);
    }

    public GuildOperatorOption SelectedOperator
    {
        get => _selectedOperator;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedOperator, value);
            }
        }
    }

    public string OverviewNameFilter
    {
        get => _overviewNameFilter;
        set
        {
            if (SetField(ref _overviewNameFilter, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    public string DetailsNameFilter
    {
        get => _detailsNameFilter;
        set
        {
            if (SetField(ref _detailsNameFilter, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    public bool IsInfoPopupVisible
    {
        get => _isInfoPopupVisible;
        set => SetField(ref _isInfoPopupVisible, value);
    }

    public bool IsDeleteEntriesButtonEnabled
    {
        get => _isDeleteEntriesButtonEnabled;
        private set => SetField(ref _isDeleteEntriesButtonEnabled, value);
    }

    public bool HasLastUpdate => _lastUpdateUtc.HasValue;
    public string LastUpdatePrefix => $"{_translations.LastUpdate}: ";
    public string LastUpdateText => _lastUpdateUtc.HasValue
        ? $"{_lastUpdateUtc.Value.ToString(_translations.Culture)} UTC"
        : "00:00:00";

    public string TotalPrefix => $"{_translations.Total}: ";
    public long TotalSiphonedEnergyQuantity => _totalSiphonedEnergyQuantity;
    public string TotalSiphonedEnergyQuantityText =>
        $"{_totalSiphonedEnergyQuantity} ";

    public bool AddManualEntry(DateTime? observedUtc = null)
    {
        if (!TryParseQuantity(ManualQuantityText, out var quantity) || quantity == 0)
        {
            return false;
        }

        if (quantity > MaxManualQuantity)
        {
            quantity = MaxManualQuantity;
        }

        var added = _service.AddManualEntry(
            _resolveGuildName(),
            ManualCharacterName,
            quantity,
            SelectedOperator.Operator,
            observedUtc);
        if (!added)
        {
            return false;
        }

        Refresh();
        return true;
    }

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

    public CurrentGuildCaptureReplayResult ApplyCaptureSnapshot(
        TrackingPacketSnapshot? snapshot)
    {
        var result = _captureAdapter.Apply(snapshot);
        if (result.ProcessedEventCount > 0 || result.AddedEntryCount > 0)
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

    public void ResetOverviewNameFilter()
    {
        OverviewNameFilter = string.Empty;
    }

    public void ResetDetailsNameFilter()
    {
        DetailsNameFilter = string.Empty;
    }

    public void ToggleSelectAllEntries()
    {
        var nextState = !_isSelectAllActive;
        _isSelectAllActive = nextState;
        _service.SelectAllForDeletion(nextState);
        Refresh();
    }

    public async Task<int> DeleteSelectedEntriesAsync(
        Func<string, string, Task<bool>> confirmAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmAsync);

        var confirmed = await confirmAsync(
            _translations.DeleteSelectedEntries,
            _translations.SureDeleteSelectedEntries);
        if (!confirmed)
        {
            return 0;
        }

        IsDeleteEntriesButtonEnabled = false;
        try
        {
            var removed = _service.RemoveSelectedForDeletion();
            _isSelectAllActive = false;
            Refresh();
            if (removed > 0 && _store is not null)
            {
                await _store.SaveAsync(_service.ToDto(), cancellationToken);
            }

            return removed;
        }
        finally
        {
            IsDeleteEntriesButtonEnabled = true;
        }
    }

    public string ExportAsCsv()
    {
        return _service.ExportAsCsv();
    }

    public static string SuggestCsvFileName(DateTime? utcNow = null)
    {
        var timestamp = utcNow ?? DateTime.UtcNow;
        return $"siphoned_energy_{timestamp:yyyy-MM-dd-hh-mm-ss}utc";
    }

    private long _lastSavedRevision = -1;
    private string? _lastSavedStorePath;

    public async Task LoadFromStoreAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return;
        }

        var dto = await _store.LoadAsync(cancellationToken);
        _service.LoadFromDto(dto);
        _lastSavedRevision = _service.PersistenceRevision;
        _lastSavedStorePath = _store.FilePath;
        Refresh();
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

        var saved = await store.SaveAsync(_service.ToDto(), cancellationToken)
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
            : new CurrentGuildStore(storeFilePath);
        _lastSavedRevision = -1;
        _lastSavedStorePath = null;
        _captureAdapter.Reset();
    }

    public void Refresh()
    {
        var snapshot = _service.CreateSnapshot(
            OverviewNameFilter,
            DetailsNameFilter);

        OverviewEntries.Clear();
        foreach (var item in snapshot.OverviewEntries)
        {
            OverviewEntries.Add(
                new GuildSiphonedEnergyOverviewRowViewModel(
                    item,
                    _translations.Culture));
        }

        Entries.Clear();
        foreach (var item in snapshot.Entries)
        {
            Entries.Add(
                new GuildSiphonedEnergyRowViewModel(
                    item,
                    _translations,
                    OnEntryDisabledChanged,
                    OnEntrySelectionChanged));
        }

        _lastUpdateUtc = snapshot.LastUpdateUtc;
        _totalSiphonedEnergyQuantity = snapshot.TotalSiphonedEnergyQuantity;

        OnPropertyChanged(nameof(HasLastUpdate));
        OnPropertyChanged(nameof(LastUpdateText));
        OnPropertyChanged(nameof(TotalSiphonedEnergyQuantity));
        OnPropertyChanged(nameof(TotalSiphonedEnergyQuantityText));
    }

    private void OnEntryDisabledChanged(CurrentSiphonedEnergyKey key, bool isDisabled)
    {
        if (!_service.SetDisabled(key, isDisabled))
        {
            return;
        }

        var snapshot = _service.CreateSnapshot(OverviewNameFilter, DetailsNameFilter);
        OverviewEntries.Clear();
        foreach (var item in snapshot.OverviewEntries)
        {
            OverviewEntries.Add(
                new GuildSiphonedEnergyOverviewRowViewModel(
                    item,
                    _translations.Culture));
        }

        _totalSiphonedEnergyQuantity = snapshot.TotalSiphonedEnergyQuantity;
        OnPropertyChanged(nameof(TotalSiphonedEnergyQuantity));
        OnPropertyChanged(nameof(TotalSiphonedEnergyQuantityText));
    }

    private void OnEntrySelectionChanged(CurrentSiphonedEnergyKey key, bool isSelected)
    {
        _service.SetSelectedForDeletion(key, isSelected);
    }

    private static bool TryParseQuantity(string? text, out long quantity)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            quantity = 0;
            return false;
        }

        var trimmed = text.Trim();
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out quantity))
        {
            return true;
        }

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var asDouble)
            && !double.IsNaN(asDouble)
            && !double.IsInfinity(asDouble))
        {
            quantity = (long)asDouble;
            return true;
        }

        quantity = 0;
        return false;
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
}
