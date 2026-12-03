using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class StorageVaultOptionViewModel
{
    public StorageVaultOptionViewModel(
        CurrentVaultState vault,
        string locationDisplayString)
    {
        ArgumentNullException.ThrowIfNull(vault);
        Vault = vault;
        Location = vault.Location;
        LocationDisplayString = locationDisplayString;
    }

    public CurrentVaultState Vault { get; }
    public string Location { get; }
    public string LocationDisplayString { get; }
}

internal sealed class StorageContainerOptionViewModel
{
    public StorageContainerOptionViewModel(CurrentVaultContainerState container)
    {
        ArgumentNullException.ThrowIfNull(container);
        Container = container;
        Guid = container.Guid;
        Name = container.Name;
        LastUpdate = container.LastUpdate;
        RepairCosts = container.RepairCosts;
    }

    public CurrentVaultContainerState Container { get; }
    public Guid Guid { get; }
    public string Name { get; }
    public DateTime LastUpdate { get; }
    public double RepairCosts { get; }
}

internal sealed class StorageContainerItemViewModel : INotifyPropertyChanged
{
    private static readonly IBrush PriceForegroundBrush = new ImmutableSolidColorBrush(Color.Parse("#FF35DB6C"));

    private bool _showAveragePriceOverlay;
    private IImage? _icon;

    public StorageContainerItemViewModel(
        int itemIndex,
        int quantity,
        string localizedName,
        double totalAvgEstMarketValue,
        double totalWeight,
        IImage? icon,
        CultureInfo culture,
        bool isAveragePricesDisplayedOnItem)
    {
        ItemIndex = itemIndex;
        Quantity = quantity;
        LocalizedName = localizedName;
        TotalAvgEstMarketValue = totalAvgEstMarketValue;
        TotalWeight = totalWeight;
        _icon = icon;
        TotalAvgEstMarketValueText = string.Format(culture, "{0:N0}", totalAvgEstMarketValue);
        _showAveragePriceOverlay = isAveragePricesDisplayedOnItem && totalAvgEstMarketValue > 0;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int ItemIndex { get; }
    public int Quantity { get; }
    public bool ShowQuantity => Quantity > 0;
    public string LocalizedName { get; }
    public double TotalAvgEstMarketValue { get; }
    public double TotalWeight { get; }
    public string TotalAvgEstMarketValueText { get; }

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
            OnPropertyChanged();
        }
    }

    public IBrush PriceForeground => PriceForegroundBrush;

    public bool ShowAveragePriceOverlay
    {
        get => _showAveragePriceOverlay;
        set
        {
            if (_showAveragePriceOverlay == value)
            {
                return;
            }

            _showAveragePriceOverlay = value;
            OnPropertyChanged();
        }
    }

    public void UpdateAveragePriceOverlay(bool isEnabled)
    {
        ShowAveragePriceOverlay = isEnabled && TotalAvgEstMarketValue > 0;
    }

    private bool _iconHydrationRequested;

    internal bool TryBeginIconHydration()
    {
        if (_iconHydrationRequested)
        {
            return false;
        }

        _iconHydrationRequested = true;
        return true;
    }

    internal void SetIcon(IImage image)
    {
        Icon = image;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class StorageSearchItemViewModel : INotifyPropertyChanged
{
    private static readonly IBrush DefaultLocationBrush = new ImmutableSolidColorBrush(Color.Parse("#FFC8D1D9"));
    private static readonly IBrush CaerleonBrush = new ImmutableSolidColorBrush(Color.Parse("#FFDE2643"));
    private static readonly IBrush ThetfordBrush = new ImmutableSolidColorBrush(Color.Parse("#FF873FD4"));
    private static readonly IBrush BridgewatchBrush = new ImmutableSolidColorBrush(Color.Parse("#FFFFA64D"));
    private static readonly IBrush MartlockBrush = new ImmutableSolidColorBrush(Color.Parse("#FF5066CC"));
    private static readonly IBrush LymhurstBrush = new ImmutableSolidColorBrush(Color.Parse("#FF18A170"));
    private static readonly IBrush FortSterlingBrush = new ImmutableSolidColorBrush(Color.Parse("#FFE1F7FA"));
    private static readonly IBrush BrecilienBrush = new ImmutableSolidColorBrush(Color.Parse("#FFEE68BB"));
    private static readonly IBrush ArthursRestBrush = new ImmutableSolidColorBrush(Color.Parse("#FFF75656"));
    private static readonly IBrush MerlynsRestBrush = new ImmutableSolidColorBrush(Color.Parse("#FF3A9DC7"));
    private static readonly IBrush MorganasRestBrush = new ImmutableSolidColorBrush(Color.Parse("#FF83AF00"));

    private IImage? _icon;

    public StorageSearchItemViewModel(
        CurrentVaultSearchEntry entry,
        DashboardTranslations translations,
        IImage? icon)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(translations);

        ItemIndex = entry.ItemIndex;
        Quantity = entry.Quantity;
        QuantityText = $"{entry.Quantity}x";
        TierLevelString = entry.ItemTier > 0
            ? $"T{entry.ItemTier}.{entry.ItemLevel}"
            : "T?";
        ItemLocalizedName = entry.ItemLocalizedName;
        VaultContainerName = entry.VaultContainerName;
        Location = entry.Location;
        OutputString = entry.FormatLocation(
            translations.Hideout,
            translations.Island);
        LocationForeground = ResolveLocationBrush(entry.Location);
        StorageNameLabel = translations.StorageName;
        LocationLabel = translations.Location;
        _icon = icon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int ItemIndex { get; }
    public int Quantity { get; }
    public string QuantityText { get; }
    public string TierLevelString { get; }
    public string ItemLocalizedName { get; }
    public string VaultContainerName { get; }
    public string Location { get; }
    public string OutputString { get; }
    public IBrush LocationForeground { get; }
    public string StorageNameLabel { get; }
    public string LocationLabel { get; }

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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    private bool _iconHydrationRequested;

    internal bool TryBeginIconHydration()
    {
        if (_iconHydrationRequested)
        {
            return false;
        }

        _iconHydrationRequested = true;
        return true;
    }

    internal void SetIcon(IImage image)
    {
        Icon = image;
    }

    internal static IBrush ResolveLocationBrush(string? location) =>
        location switch
        {
            "Caerleon" => CaerleonBrush,
            "Thetford" or "Thetford Portal" or "Bank of Thetford" => ThetfordBrush,
            "Bridgewatch" or "Bridgewatch Portal" or "Bank of Bridgewatch" => BridgewatchBrush,
            "Martlock" or "Martlock Portal" or "Bank of Martlock" => MartlockBrush,
            "Lymhurst" or "Lymhurst Portal" or "Bank of Lymhurst" => LymhurstBrush,
            "Fort Sterling" or "Fort Sterling Portal" or "Bank of Fort Sterling" => FortSterlingBrush,
            "Brecilien" or "Brecilien Bank" => BrecilienBrush,
            "Arthur's Rest" => ArthursRestBrush,
            "Merlyn's Rest" => MerlynsRestBrush,
            "Morgana's Rest" => MorganasRestBrush,
            _ => DefaultLocationBrush
        };
}

internal sealed class StorageHistoryPanelViewModel : INotifyPropertyChanged
{
    private const int MaxInitialStorageIconHydrations = 24;

    private readonly DashboardTranslations _translations;
    private readonly CurrentStorageHistoryService _service = new();
    private readonly CurrentStorageHistoryCaptureAdapter _captureAdapter;
    private readonly Func<int, CurrentVaultItemMetadata?>? _resolveItemMetadata;
    private readonly Func<string, string>? _resolveMainLocation;
    private readonly Func<int, IImage?>? _resolveItemImage;
    private readonly Func<int, CancellationToken, Task<IImage?>>? _resolveItemImageAsync;
    private readonly CancellationToken _cancellationToken;
    private readonly IImage? _fallbackItemImage;
    private CurrentStorageHistoryStore? _store;
    private StorageVaultOptionViewModel? _selectedVault;
    private StorageContainerOptionViewModel? _selectedContainer;
    private string _searchText = string.Empty;
    private bool _isAveragePricesDisplayedOnItem;
    private double _totalVaultValue;
    private double _totalContainerValue;
    private double _totalWeight;
    private double _currentRepairCosts;
    private DateTime _lastUpdate;

    public StorageHistoryPanelViewModel(
        DashboardTranslations translations,
        Func<TrackingZoneIdentity?, CurrentStorageZoneMetadata?> resolveZone,
        string? storeFilePath = null,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata = null,
        Func<string, string>? resolveMainLocation = null,
        Func<int, IImage?>? resolveItemImage = null,
        IImage? fallbackItemImage = null,
        Func<bool>? isTrackingAllowed = null,
        Func<int, CancellationToken, Task<IImage?>>? resolveItemImageAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(translations);
        ArgumentNullException.ThrowIfNull(resolveZone);

        _translations = translations;
        _resolveItemMetadata = resolveItemMetadata;
        _resolveMainLocation = resolveMainLocation;
        _resolveItemImage = resolveItemImage;
        _resolveItemImageAsync = resolveItemImageAsync;
        _cancellationToken = cancellationToken;
        _fallbackItemImage = fallbackItemImage;
        _store = string.IsNullOrWhiteSpace(storeFilePath)
            ? null
            : new CurrentStorageHistoryStore(storeFilePath);
        _captureAdapter = new CurrentStorageHistoryCaptureAdapter(
            _service,
            resolveZone,
            resolveItemMetadata,
            resolveMainLocation,
            isTrackingAllowed);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations => _translations;
    public CurrentStorageHistoryService Service => _service;
    public ObservableCollection<StorageVaultOptionViewModel> Vaults { get; } = [];
    public ObservableCollection<StorageContainerOptionViewModel> Containers { get; } = [];
    public ObservableCollection<StorageContainerItemViewModel> ContainerItems { get; } = [];
    public ObservableCollection<StorageSearchItemViewModel> SearchResults { get; } = [];

    public bool HasSelectedVault => SelectedVault is not null;
    public bool HasLastUpdate => _lastUpdate.Ticks > 1;
    public string LastUpdatePrefix => $"{_translations.LastUpdate}: ";
    public string LastUpdateText => HasLastUpdate
        ? $"{_lastUpdate.ToString(_translations.Culture)} UTC"
        : "00:00:00";

    public double TotalVaultValue => _totalVaultValue;
    public double TotalContainerValue => _totalContainerValue;
    public double TotalWeight => _totalWeight;
    public double CurrentRepairCosts => _currentRepairCosts;

    public string TotalVaultValueText => string.Format(_translations.Culture, "{0:N0}", _totalVaultValue);
    public string TotalContainerValueText => string.Format(_translations.Culture, "{0:N0}", _totalContainerValue);
    public string TotalWeightText => string.Format(_translations.Culture, "{0:N0}", _totalWeight);
    public string CurrentRepairCostsText => string.Format(_translations.Culture, "{0:N0}", _currentRepairCosts);

    public StorageVaultOptionViewModel? SelectedVault
    {
        get => _selectedVault;
        set
        {
            if (ReferenceEquals(_selectedVault, value))
            {
                return;
            }

            _selectedVault = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedVault));
            PopulateContainersForSelectedVault();
        }
    }

    public StorageContainerOptionViewModel? SelectedContainer
    {
        get => _selectedContainer;
        set
        {
            if (ReferenceEquals(_selectedContainer, value))
            {
                return;
            }

            _selectedContainer = value;
            OnPropertyChanged();
            PopulateItemsForSelectedContainer();
        }
    }

    public bool IsAveragePricesDisplayedOnItem
    {
        get => _isAveragePricesDisplayedOnItem;
        set
        {
            if (!SetField(ref _isAveragePricesDisplayedOnItem, value))
            {
                return;
            }

            foreach (var item in ContainerItems)
            {
                item.UpdateAveragePriceOverlay(value);
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            var normalized = value ?? string.Empty;
            if (!SetField(ref _searchText, normalized))
            {
                return;
            }

            RefreshSearchResults();
        }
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

    public CurrentStorageHistoryCaptureReplayResult ApplyCaptureSnapshot(
        TrackingPacketSnapshot? snapshot)
    {
        var result = _captureAdapter.Apply(snapshot);
        if (result.ProcessedEventCount > 0)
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

    public async Task<bool> DeleteSelectedVaultAsync(
        Func<string, string, Task<bool>> confirmAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmAsync);
        var vaultLocation = SelectedVault?.Location;
        if (string.IsNullOrEmpty(vaultLocation))
        {
            return false;
        }

        var confirmed = await confirmAsync(
            _translations.DeleteCurrentStorage,
            _translations.SureDeleteSelectedStorage);
        if (!confirmed)
        {
            return false;
        }

        var removed = _service.RemoveVault(vaultLocation);
        Refresh();
        if (removed && _store is not null)
        {
            await _store.SaveAsync(_service.ToDtos(), cancellationToken)
                .ConfigureAwait(false);
        }

        return removed;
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
        _service.LoadFromDtos(dtos);
        _lastSavedRevision = _service.PersistenceRevision;
        _lastSavedStorePath = store.FilePath;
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
            : new CurrentStorageHistoryStore(storeFilePath);
        _lastSavedRevision = -1;
        _lastSavedStorePath = null;
        _captureAdapter.Reset();
    }

    public void Refresh()
    {
        var previousVaultLocation = _selectedVault?.Location;
        var previousContainerGuid = _selectedContainer?.Guid;

        Vaults.Clear();
        foreach (var vault in _service.Vaults)
        {
            var display = CurrentStorageHistoryService.FormatLocationDisplayString(
                vault,
                _resolveMainLocation,
                _translations.Hideout,
                _translations.Island);
            Vaults.Add(new StorageVaultOptionViewModel(vault, display));
        }

        var matchingVault = previousVaultLocation is null
            ? Vaults.FirstOrDefault()
            : Vaults.FirstOrDefault(x =>
                string.Equals(x.Location, previousVaultLocation, StringComparison.Ordinal))
              ?? Vaults.FirstOrDefault();

        _selectedVault = matchingVault;
        OnPropertyChanged(nameof(SelectedVault));
        OnPropertyChanged(nameof(HasSelectedVault));

        PopulateContainersForSelectedVault(previousContainerGuid);
        RefreshSearchResults();
    }

    private void PopulateContainersForSelectedVault(Guid? preferredContainerGuid = null)
    {
        var targetGuid = preferredContainerGuid ?? _selectedContainer?.Guid;
        Containers.Clear();

        if (_selectedVault is not null)
        {
            var displayContainers = _service.GetDisplayContainers(_selectedVault.Location);
            foreach (var container in displayContainers)
            {
                Containers.Add(new StorageContainerOptionViewModel(container));
            }
        }

        _selectedContainer = targetGuid.HasValue
            ? Containers.FirstOrDefault(x => x.Guid == targetGuid.Value) ?? Containers.FirstOrDefault()
            : Containers.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedContainer));

        PopulateItemsForSelectedContainer();
    }

    private void PopulateItemsForSelectedContainer()
    {
        ContainerItems.Clear();

        if (_selectedVault is null || _selectedContainer is null)
        {
            UpdateMetrics(0, 0, 0, 0, default);
            return;
        }

        var hydratedCount = 0;
        foreach (var item in _selectedContainer.Container.Items)
        {
            var meta = item.ItemIndex > 0 ? _resolveItemMetadata?.Invoke(item.ItemIndex) : null;
            var totalValue = meta is not null && item.Quantity > 0
                ? meta.EstimatedMarketValue * item.Quantity
                : 0d;
            var totalWeight = meta is not null && item.Quantity > 0
                ? meta.Weight * item.Quantity
                : 0d;
            var icon = item.ItemIndex > 0
                ? _resolveItemImage?.Invoke(item.ItemIndex) ?? _fallbackItemImage
                : null;

            var itemVm = new StorageContainerItemViewModel(
                item.ItemIndex,
                item.Quantity,
                meta?.LocalizedName ?? string.Empty,
                totalValue,
                totalWeight,
                icon,
                _translations.Culture,
                IsAveragePricesDisplayedOnItem);
            if (item.ItemIndex > 0 && _resolveItemImageAsync is not null && hydratedCount < MaxInitialStorageIconHydrations)
            {
                hydratedCount++;
                EnsureContainerItemIconLoaded(itemVm);
            }

            ContainerItems.Add(itemVm);
        }

        var (containerValue, vaultValue, containerWeight) = _resolveItemMetadata is null
            ? (0d, 0d, 0d)
            : _service.ComputeTotals(
                _selectedVault.Location,
                _selectedContainer.Guid,
                _resolveItemMetadata);

        UpdateMetrics(
            vaultValue,
            containerValue,
            containerWeight,
            _selectedContainer.RepairCosts,
            _selectedContainer.LastUpdate);
    }

    private void RefreshSearchResults()
    {
        SearchResults.Clear();
        var entries = _service.Search(
            SearchText,
            _resolveItemMetadata,
            _resolveMainLocation);
        var hydratedCount = 0;
        foreach (var entry in entries)
        {
            var icon = entry.ItemIndex > 0
                ? _resolveItemImage?.Invoke(entry.ItemIndex) ?? _fallbackItemImage
                : _fallbackItemImage;
            var searchVm = new StorageSearchItemViewModel(
                entry,
                _translations,
                icon);
            if (entry.ItemIndex > 0 && _resolveItemImageAsync is not null && hydratedCount < MaxInitialStorageIconHydrations)
            {
                hydratedCount++;
                EnsureSearchItemIconLoaded(searchVm);
            }

            SearchResults.Add(searchVm);
        }
    }

    internal void EnsureContainerItemIconLoaded(StorageContainerItemViewModel item)
    {
        if (item.ItemIndex <= 0 || !item.TryBeginIconHydration())
        {
            return;
        }

        HydrateIcon(item.ItemIndex, item.SetIcon);
    }

    internal void EnsureSearchItemIconLoaded(StorageSearchItemViewModel item)
    {
        if (item.ItemIndex <= 0 || !item.TryBeginIconHydration())
        {
            return;
        }

        HydrateIcon(item.ItemIndex, item.SetIcon);
    }

    private void HydrateIcon(int itemIndex, Action<IImage> apply)
    {
        if (_resolveItemImageAsync is null || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var loadTask = _resolveItemImageAsync(itemIndex, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                apply(cached);
            }

            return;
        }

        _ = AwaitIconAsync(loadTask, apply);
    }

    private async Task AwaitIconAsync(Task<IImage?> loadTask, Action<IImage> apply)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is null || _cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                apply(image);
            }
            else
            {
                Dispatcher.UIThread.Post(() => apply(image));
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void UpdateMetrics(
        double vaultValue,
        double containerValue,
        double containerWeight,
        double repairCosts,
        DateTime lastUpdate)
    {
        _totalVaultValue = vaultValue;
        _totalContainerValue = containerValue;
        _totalWeight = containerWeight;
        _currentRepairCosts = repairCosts;
        _lastUpdate = lastUpdate;

        OnPropertyChanged(nameof(TotalVaultValue));
        OnPropertyChanged(nameof(TotalVaultValueText));
        OnPropertyChanged(nameof(TotalContainerValue));
        OnPropertyChanged(nameof(TotalContainerValueText));
        OnPropertyChanged(nameof(TotalWeight));
        OnPropertyChanged(nameof(TotalWeightText));
        OnPropertyChanged(nameof(CurrentRepairCosts));
        OnPropertyChanged(nameof(CurrentRepairCostsText));
        OnPropertyChanged(nameof(HasLastUpdate));
        OnPropertyChanged(nameof(LastUpdateText));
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
