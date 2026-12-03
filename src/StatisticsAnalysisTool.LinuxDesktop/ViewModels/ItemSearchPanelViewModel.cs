using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record ItemSearchFilterOption<T>(T Value, string Name);

internal sealed class ItemSearchRowViewModel : INotifyPropertyChanged
{
    private IImage _image;
    private int _alertMinSellPrice;

    public ItemSearchRowViewModel(
        ItemSearchResult result,
        IImage image,
        string estimatedMarketValueText,
        string estimatedMarketValueTooltip,
        string alertAutomationName,
        string thresholdAutomationName,
        string favoriteAutomationName)
    {
        Result = result;
        _image = image;
        EstimatedMarketValueText = estimatedMarketValueText;
        EstimatedMarketValueTooltip = estimatedMarketValueTooltip;
        AlertAutomationName = alertAutomationName;
        ThresholdAutomationName = thresholdAutomationName;
        FavoriteAutomationName = favoriteAutomationName;
        _alertMinSellPrice = result.AlertMinSellPrice;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ItemSearchResult Result { get; }
    public IImage Image
    {
        get => _image;
        private set
        {
            if (ReferenceEquals(_image, value))
            {
                return;
            }

            _image = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(Image)));
        }
    }

    public string EstimatedMarketValueText { get; }
    public string EstimatedMarketValueTooltip { get; }
    public string AlertAutomationName { get; }
    public string ThresholdAutomationName { get; }
    public string FavoriteAutomationName { get; }
    public string DisplayName => Result.DisplayName;
    public bool IsAlertActive => Result.IsAlertActive;
    public int AlertMinSellPrice
    {
        get => _alertMinSellPrice;
        private set
        {
            if (_alertMinSellPrice == value)
            {
                return;
            }

            _alertMinSellPrice = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(AlertMinSellPrice)));
        }
    }
    public bool IsFavorite => Result.IsFavorite;

    public void SetImage(IImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Image = image;
    }

    public void SetAlertMinSellPrice(int value) =>
        AlertMinSellPrice = Math.Max(0, value);
}

internal sealed class ItemSearchPanelViewModel : INotifyPropertyChanged
{
    private readonly ItemSearchService _service = new();
    private readonly DashboardTranslations _translations;
    private readonly IImage _fallbackImage;
    private readonly DateTimeOffset _fixtureNow;
    private readonly Func<ItemWindowOpenRequest, Task> _openItemWindow;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>
        _resolveImage;
    private readonly Func<int> _getCachedImageCount;
    private readonly CancellationToken _cancellationToken;
    private readonly Func<string, bool, ItemSearchUserStateChange>
        _setFavorite;
    private readonly Func<string, bool, int, ItemSearchUserStateChange>
        _setAlert;
    private ItemCatalog _catalog = ItemCatalog.Empty;
    private IReadOnlyDictionary<string, ItemSearchItemState> _states =
        new Dictionary<string, ItemSearchItemState>();
    private string _searchText = string.Empty;
    private ItemSearchFilterOption<string?> _selectedCategory = null!;
    private ItemSearchFilterOption<string?> _selectedSubCategory1 = null!;
    private ItemSearchFilterOption<string?> _selectedSubCategory2 = null!;
    private ItemSearchFilterOption<string?> _selectedSubCategory3 = null!;
    private ItemSearchFilterOption<int> _selectedTier = null!;
    private ItemSearchFilterOption<int> _selectedLevel = null!;
    private bool _showOnlyAlerts;
    private bool _showOnlyFavorites;
    private bool _showInformation;
    private ItemSearchRowViewModel? _selectedRow;
    private long _imageLoadRevision;

    public ItemSearchPanelViewModel(
        DashboardTranslations translations,
        IImage fallbackImage,
        string? fixtureMode,
        DateTimeOffset fixtureNow,
        Func<ItemWindowOpenRequest, Task> openItemWindow,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>?
            resolveImage = null,
        Func<int>? getCachedImageCount = null,
        Func<string, bool, ItemSearchUserStateChange>? setFavorite = null,
        Func<string, bool, int, ItemSearchUserStateChange>? setAlert = null,
        CancellationToken cancellationToken = default,
        string? activeAlertsStorePath = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<ItemWindowMarketPrice>>>? priceFetcher = null,
        Func<string, IReadOnlyList<string>, ItemWindowQuality, DateTime, CancellationToken, Task<IReadOnlyList<ItemWindowMarketHistory>>>? historyFetcher = null,
        Func<DateTimeOffset>? clock = null)
    {
        _translations = translations;
        _fallbackImage = fallbackImage;
        _fixtureNow = fixtureNow;
        _openItemWindow = openItemWindow;
        _resolveImage = resolveImage ?? ((_, _) => Task.FromResult<IImage?>(null));
        _getCachedImageCount = getCachedImageCount ?? (() => 0);
        _setFavorite = setFavorite ?? ((_, _) => new(
            ItemSearchUserStateChangeStatus.Rejected,
            ItemSearchStoredUserState.Empty));
        _setAlert = setAlert ?? ((_, _, _) => new(
            ItemSearchUserStateChangeStatus.Rejected,
            ItemSearchStoredUserState.Empty));
        _cancellationToken = cancellationToken;
        FixtureMode = ItemSearchFixtureData.NormalizeMode(fixtureMode);
        IsFixture = FixtureMode is not null;

        ItemDetails = new ItemDetailsPanelViewModel(
            translations,
            activeAlertsStorePath: activeAlertsStorePath,
            fallbackIcon: fallbackImage,
            itemImageResolver: resolveImage,
            priceFetcher: priceFetcher,
            historyFetcher: historyFetcher,
            clock: clock,
            cancellationToken: cancellationToken);

        CategoryOptions = EmptyStringOptions();
        SubCategory1Options = EmptyStringOptions();
        SubCategory2Options = EmptyStringOptions();
        SubCategory3Options = EmptyStringOptions();
        TierOptions = CreateNumberOptions("T", 1, 8);
        LevelOptions = CreateNumberOptions("@", 0, 4);
        _selectedCategory = CategoryOptions[0];
        _selectedSubCategory1 = SubCategory1Options[0];
        _selectedSubCategory2 = SubCategory2Options[0];
        _selectedSubCategory3 = SubCategory3Options[0];
        _selectedTier = TierOptions[0];
        _selectedLevel = LevelOptions[0];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsFixture { get; }
    public string? FixtureMode { get; }
    public ItemDetailsPanelViewModel ItemDetails { get; }
    public bool IsItemDetailsSelected => ItemDetails.HasSelectedItem;

    public ItemSearchRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetField(ref _selectedRow, value))
            {
                SelectItemDetails(value);
            }
        }
    }

    private IReadOnlyList<ItemSearchRowViewModel> _rows = Array.Empty<ItemSearchRowViewModel>();

    public IReadOnlyList<ItemSearchRowViewModel> Rows
    {
        get => _rows;
        private set => SetField(ref _rows, value);
    }
    public IReadOnlyList<ItemSearchFilterOption<string?>> CategoryOptions
        { get; private set; }
    public IReadOnlyList<ItemSearchFilterOption<string?>> SubCategory1Options
        { get; private set; }
    public IReadOnlyList<ItemSearchFilterOption<string?>> SubCategory2Options
        { get; private set; }
    public IReadOnlyList<ItemSearchFilterOption<string?>> SubCategory3Options
        { get; private set; }
    public IReadOnlyList<ItemSearchFilterOption<int>> TierOptions { get; }
    public IReadOnlyList<ItemSearchFilterOption<int>> LevelOptions { get; }
    public string CounterText { get; private set; } = "0/0";
    public string LocalImageCounterText { get; private set; } = "0";
    public string StateErrorText { get; private set; } = string.Empty;
    public bool HasStateError => !string.IsNullOrWhiteSpace(StateErrorText);
    public string ItemSearchText => T("ITEM_SEARCH");
    public string ResetText => T("RESET");
    public string CategoryText => T("SHOP_CATEGORY");
    public string SubCategoryText => T("SHOP_SUB_CATEGORY");
    public string SubCategory1Text => $"{T("SHOP_SUB_CATEGORY")} 1";
    public string SubCategory2Text => $"{T("SHOP_SUB_CATEGORY")} 2";
    public string SubCategory3Text => $"{T("SHOP_SUB_CATEGORY")} 3";
    public string TierText => T("TIER");
    public string LevelText => T("LEVEL");
    public string ShowOnlyAlertsText => T("SHOW_ONLY_ITEMS_WITH_ALERT_ON");
    public string ShowOnlyFavoritesText => T("SHOW_ONLY_FAVORITES");
    public string IconText => T("ICON");
    public string NameText => T("NAME");
    public string AlertText => T("IS_ALERT_ACTIVATE");
    public string ThresholdText => T("UNDERCUTTING_PRICE");
    public string FavoriteText => T("FAVORITE");
    public string InformationText => T("INFORMATION");
    public string InformationDescription1 => T("ITEM_SEARCH_DESCRIPTION_1");
    public string InformationDescription2 => T("ITEM_SEARCH_DESCRIPTION_2");
    public string InformationDescription3 => T("ITEM_SEARCH_DESCRIPTION_3");
    public string ImageCounterAutomationText =>
        $"{IconText}: {LocalImageCounterText}";
    public string ItemCounterAutomationText =>
        $"{ItemSearchText}: {CounterText}";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    public ItemSearchFilterOption<string?> SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (!SetField(ref _selectedCategory, value))
            {
                return;
            }

            RebuildSubCategories();
            Refresh();
        }
    }

    public ItemSearchFilterOption<string?> SelectedSubCategory1
    {
        get => _selectedSubCategory1;
        set
        {
            if (!SetField(ref _selectedSubCategory1, value))
            {
                return;
            }

            RebuildSubCategory2();
            Refresh();
        }
    }

    public ItemSearchFilterOption<string?> SelectedSubCategory2
    {
        get => _selectedSubCategory2;
        set
        {
            if (!SetField(ref _selectedSubCategory2, value))
            {
                return;
            }

            RebuildSubCategory3();
            Refresh();
        }
    }

    public ItemSearchFilterOption<string?> SelectedSubCategory3
    {
        get => _selectedSubCategory3;
        set
        {
            if (SetField(ref _selectedSubCategory3, value))
            {
                Refresh();
            }
        }
    }

    public ItemSearchFilterOption<int> SelectedTier
    {
        get => _selectedTier;
        set
        {
            if (SetField(ref _selectedTier, value))
            {
                Refresh();
            }
        }
    }

    public ItemSearchFilterOption<int> SelectedLevel
    {
        get => _selectedLevel;
        set
        {
            if (SetField(ref _selectedLevel, value))
            {
                Refresh();
            }
        }
    }

    public bool ShowOnlyAlerts
    {
        get => _showOnlyAlerts;
        set
        {
            if (SetField(ref _showOnlyAlerts, value))
            {
                if (value && _showOnlyFavorites)
                {
                    _showOnlyFavorites = false;
                    OnPropertyChanged(nameof(ShowOnlyFavorites));
                }

                Refresh();
            }
        }
    }

    public bool ShowOnlyFavorites
    {
        get => _showOnlyFavorites;
        set
        {
            if (SetField(ref _showOnlyFavorites, value))
            {
                if (value && _showOnlyAlerts)
                {
                    _showOnlyAlerts = false;
                    OnPropertyChanged(nameof(ShowOnlyAlerts));
                }

                Refresh();
            }
        }
    }

    public bool ShowInformation
    {
        get => _showInformation;
        private set => SetField(ref _showInformation, value);
    }

    public void SetCatalog(
        ItemCatalog catalog,
        IReadOnlyDictionary<string, ItemSearchItemState>? states = null)
    {
        var previousCategory = _selectedCategory?.Value;
        var previousSubCategory1 = _selectedSubCategory1?.Value;
        var previousSubCategory2 = _selectedSubCategory2?.Value;
        var previousSubCategory3 = _selectedSubCategory3?.Value;
        _catalog = catalog ?? ItemCatalog.Empty;
        if (states is not null)
        {
            _states = states;
        }
        ItemDetails.SetCatalog(_catalog);
        if (IsFixture && _states.Count == 0)
        {
            _states = ItemSearchFixtureData.CreateStates(
                FixtureMode,
                _fixtureNow);
        }
        CategoryOptions = CreateStringOptions(
            _catalog.Entries.Select(item => item.ShopCategory));
        OnPropertyChanged(nameof(CategoryOptions));
        _selectedCategory = (!IsFixture && !string.IsNullOrWhiteSpace(previousCategory))
            ? CategoryOptions.FirstOrDefault(o => string.Equals(o.Value, previousCategory, StringComparison.Ordinal)) ?? CategoryOptions[0]
            : CategoryOptions[0];
        OnPropertyChanged(nameof(SelectedCategory));
        RebuildSubCategories();
        if (!IsFixture && !string.IsNullOrWhiteSpace(previousSubCategory1))
        {
            var matchedSub1 = SubCategory1Options.FirstOrDefault(o => string.Equals(o.Value, previousSubCategory1, StringComparison.Ordinal));
            if (matchedSub1 is not null)
            {
                _selectedSubCategory1 = matchedSub1;
                OnPropertyChanged(nameof(SelectedSubCategory1));
                RebuildSubCategory2();
                if (!string.IsNullOrWhiteSpace(previousSubCategory2))
                {
                    var matchedSub2 = SubCategory2Options.FirstOrDefault(o => string.Equals(o.Value, previousSubCategory2, StringComparison.Ordinal));
                    if (matchedSub2 is not null)
                    {
                        _selectedSubCategory2 = matchedSub2;
                        OnPropertyChanged(nameof(SelectedSubCategory2));
                        RebuildSubCategory3();
                        if (!string.IsNullOrWhiteSpace(previousSubCategory3))
                        {
                            var matchedSub3 = SubCategory3Options.FirstOrDefault(o => string.Equals(o.Value, previousSubCategory3, StringComparison.Ordinal));
                            if (matchedSub3 is not null)
                            {
                                _selectedSubCategory3 = matchedSub3;
                                OnPropertyChanged(nameof(SelectedSubCategory3));
                            }
                        }
                    }
                }
            }
        }

        if (string.Equals(FixtureMode, "filtered", StringComparison.Ordinal))
        {
            _searchText = "fixture";
            _selectedTier = TierOptions.First(option => option.Value == 6);
            _showOnlyFavorites = true;
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(SelectedTier));
            OnPropertyChanged(nameof(ShowOnlyFavorites));
        }

        ShowInformation = string.Equals(
            FixtureMode,
            "information",
            StringComparison.Ordinal);
        Refresh();
    }

    public void ReleaseCatalogForMemory()
    {
        _catalog = ItemCatalog.Empty;
        _selectedRow = null;
        Rows = Array.Empty<ItemSearchRowViewModel>();
        ItemDetails.ReleaseTransientCatalogForMemory();
        OnPropertyChanged(nameof(SelectedRow));
        OnPropertyChanged(nameof(IsItemDetailsSelected));
    }

    public void SetStates(
        IReadOnlyDictionary<string, ItemSearchItemState>? states)
    {
        _states = states ??
            new Dictionary<string, ItemSearchItemState>(StringComparer.Ordinal);
        Refresh();
    }

    public void Reset()
    {
        _searchText = string.Empty;
        _selectedCategory = CategoryOptions[0];
        _selectedTier = TierOptions[0];
        _selectedLevel = LevelOptions[0];
        RebuildSubCategories();
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(SelectedTier));
        OnPropertyChanged(nameof(SelectedLevel));
        Refresh();
    }

    public void ShowInformationOverlay() => ShowInformation = true;
    public void HideInformationOverlay() => ShowInformation = false;

    public void SelectItemDetails(ItemSearchRowViewModel? row)
    {
        var resolvedIcon = row is not null && !ReferenceEquals(row.Image, _fallbackImage)
            ? row.Image
            : null;
        ItemDetails.SelectItem(row?.Result.Metadata, resolvedIcon);
        OnPropertyChanged(nameof(IsItemDetailsSelected));
    }

    public void ClearSelectedItemDetails()
    {
        _selectedRow = null;
        ItemDetails.SelectItem(null);
        OnPropertyChanged(nameof(SelectedRow));
        OnPropertyChanged(nameof(IsItemDetailsSelected));
    }

    public void SetSpellCatalog(SpellCatalog spellCatalog) =>
        ItemDetails.SetSpellCatalog(spellCatalog);

    public void RegisterDetailsMetadata(IEnumerable<CurrentItemDetailsMetadata> metadata) =>
        ItemDetails.RegisterDetailsMetadata(metadata);

    public void SwitchAlertStore(string? activeAlertsStorePath) =>
        ItemDetails.SwitchAlertStore(activeAlertsStorePath);

    public Task LoadAlertsAsync(CancellationToken cancellationToken = default) =>
        ItemDetails.LoadAlertsAsync(cancellationToken);

    public Task SaveAlertsAsync(CancellationToken cancellationToken = default) =>
        ItemDetails.SaveAlertsAsync(cancellationToken);

    public Task OpenAsync(ItemSearchRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ItemSearchService.TryCreateOpenRequest(
            row.Result.Metadata,
            ItemWindowOpenMode.OpenNewWindow,
            out var request)
            ? _openItemWindow(request!)
            : Task.CompletedTask;
    }

    public ItemSearchUserStateChange SetFavorite(
        ItemSearchRowViewModel row,
        bool isFavorite)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ApplyStateChange(_setFavorite(
            row.Result.Item.UniqueName,
            isFavorite));
    }

    public ItemSearchUserStateChange SetAlert(
        ItemSearchRowViewModel row,
        bool isActive,
        int minSellUndercutPrice)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ApplyStateChange(_setAlert(
            row.Result.Item.UniqueName,
            isActive,
            minSellUndercutPrice));
    }

    private ItemSearchUserStateChange ApplyStateChange(
        ItemSearchUserStateChange change)
    {
        StateErrorText = change.Status is ItemSearchUserStateChangeStatus.Rejected
            or ItemSearchUserStateChangeStatus.SaveFailed
            ? T("ERROR_GENERAL_ERROR")
            : string.Empty;
        OnPropertyChanged(nameof(StateErrorText));
        OnPropertyChanged(nameof(HasStateError));
        return change;
    }

    private void Refresh()
    {
        if (!IsFixture && _catalog.Count == 0)
        {
            Rows = Array.Empty<ItemSearchRowViewModel>();
            CounterText = "0/0";
            LocalImageCounterText = _getCachedImageCount().ToString("N0");
            OnPropertyChanged(nameof(CounterText));
            OnPropertyChanged(nameof(LocalImageCounterText));
            OnPropertyChanged(nameof(ItemCounterAutomationText));
            OnPropertyChanged(nameof(ImageCounterAutomationText));
            return;
        }

        var snapshot = _service.Search(
            _catalog,
            new ItemSearchQuery(
                string.Equals(FixtureMode, "empty", StringComparison.Ordinal)
                    ? "__NO_FIXTURE_ITEM__"
                    : SearchText,
                SelectedCategory?.Value,
                SelectedSubCategory1?.Value,
                SelectedSubCategory2?.Value,
                SelectedSubCategory3?.Value,
                SelectedTier?.Value ?? -1,
                SelectedLevel?.Value ?? -1,
                ShowOnlyAlerts,
                ShowOnlyFavorites),
            _translations.CultureName,
            _states);
        var revision = ++_imageLoadRevision;
        var nextRows = new ItemSearchRowViewModel[snapshot.Items.Count];
        var initialBatchCount = Math.Min(nextRows.Length, MaxInitialImageLoads);
        List<(ItemSearchRowViewModel Row, Task<IImage?> LoadTask)>? pendingLoads = null;
        for (var i = 0; i < snapshot.Items.Count; i++)
        {
            var result = snapshot.Items[i];
            var initialImage = _fallbackImage;
            Task<IImage?>? pendingTask = null;
            if (i < initialBatchCount && !_cancellationToken.IsCancellationRequested)
            {
                var loadTask = _resolveImage(result.Metadata, _cancellationToken);
                if (loadTask.IsCompletedSuccessfully)
                {
                    initialImage = loadTask.Result ?? _fallbackImage;
                }
                else
                {
                    pendingTask = loadTask;
                }
            }

            var row = new ItemSearchRowViewModel(
                result,
                initialImage,
                result.EstimatedMarketValue <= 0
                    ? "-"
                    : result.EstimatedMarketValue.ToString(
                        "N0",
                        _translations.Culture),
                FormatEstimatedValueTooltip(
                    result.EstimatedMarketValueUpdatedAt),
                $"{AlertText}: {result.DisplayName}",
                $"{ThresholdText}: {result.DisplayName}",
                $"{FavoriteText}: {result.DisplayName}");
            nextRows[i] = row;
            if (pendingTask is not null)
            {
                pendingLoads ??= [];
                pendingLoads.Add((row, pendingTask));
            }
        }

        Rows = nextRows;

        CounterText = $"{snapshot.FilteredCount:N0}/{snapshot.TotalCount:N0}";
        LocalImageCounterText = _getCachedImageCount().ToString("N0");
        OnPropertyChanged(nameof(CounterText));
        OnPropertyChanged(nameof(LocalImageCounterText));
        OnPropertyChanged(nameof(ItemCounterAutomationText));
        OnPropertyChanged(nameof(ImageCounterAutomationText));
        if (pendingLoads is { Count: > 0 })
        {
            _ = AwaitImagesAsync(pendingLoads, revision);
        }
    }

    private const int MaxInitialImageLoads = 30;

    internal void EnsureRowImageLoaded(ItemSearchRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!ReferenceEquals(row.Image, _fallbackImage)
            || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var loadTask = _resolveImage(row.Result.Metadata, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                row.SetImage(cached);
                UpdateLocalImageCounter();
            }

            return;
        }

        _ = AwaitImagesAsync([(row, loadTask)], _imageLoadRevision);
    }

    private async Task AwaitImagesAsync(
        IReadOnlyList<(ItemSearchRowViewModel Row, Task<IImage?> LoadTask)> loads,
        long revision)
    {
        try
        {
            foreach (var (row, loadTask) in loads)
            {
                if (revision != _imageLoadRevision
                    || _cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (!ReferenceEquals(row.Image, _fallbackImage))
                {
                    continue;
                }

                var image = await loadTask;
                if (image is null
                    || revision != _imageLoadRevision
                    || _cancellationToken.IsCancellationRequested)
                {
                    continue;
                }

                row.SetImage(image);
                UpdateLocalImageCounter();
            }
        }
        catch (OperationCanceledException) when (
            _cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void UpdateLocalImageCounter()
    {
        var updatedCount = _getCachedImageCount().ToString("N0");
        if (!string.Equals(updatedCount, LocalImageCounterText, StringComparison.Ordinal))
        {
            LocalImageCounterText = updatedCount;
            OnPropertyChanged(nameof(LocalImageCounterText));
            OnPropertyChanged(nameof(ImageCounterAutomationText));
        }
    }

    private void RebuildSubCategories()
    {
        SubCategory1Options = CreateStringOptions(_catalog.Entries
            .Where(item => Matches(SelectedCategory?.Value, item.ShopCategory))
            .Select(item => item.ShopSubCategory1));
        OnPropertyChanged(nameof(SubCategory1Options));
        _selectedSubCategory1 = SubCategory1Options[0];
        OnPropertyChanged(nameof(SelectedSubCategory1));
        RebuildSubCategory2();
    }

    private void RebuildSubCategory2()
    {
        SubCategory2Options = CreateStringOptions(_catalog.Entries
            .Where(item => Matches(SelectedCategory?.Value, item.ShopCategory)
                           && Matches(SelectedSubCategory1?.Value,
                               item.ShopSubCategory1))
            .Select(item => item.ShopSubCategory2));
        OnPropertyChanged(nameof(SubCategory2Options));
        _selectedSubCategory2 = SubCategory2Options[0];
        OnPropertyChanged(nameof(SelectedSubCategory2));
        RebuildSubCategory3();
    }

    private void RebuildSubCategory3()
    {
        SubCategory3Options = CreateStringOptions(_catalog.Entries
            .Where(item => Matches(SelectedCategory?.Value, item.ShopCategory)
                           && Matches(SelectedSubCategory1?.Value,
                               item.ShopSubCategory1)
                           && Matches(SelectedSubCategory2?.Value,
                               item.ShopSubCategory2))
            .Select(item => item.ShopSubCategory3));
        OnPropertyChanged(nameof(SubCategory3Options));
        _selectedSubCategory3 = SubCategory3Options[0];
        OnPropertyChanged(nameof(SelectedSubCategory3));
    }

    private IReadOnlyList<ItemSearchFilterOption<string?>>
        CreateStringOptions(IEnumerable<string> values)
    {
        var options = new List<ItemSearchFilterOption<string?>>
        {
            new(null, _translations.Unknown)
        };
        options.AddRange(values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.CurrentCulture)
            .Select(value => new ItemSearchFilterOption<string?>(
                value,
                _translations.Translate(value.ToUpperInvariant()))));
        return options;
    }

    private IReadOnlyList<ItemSearchFilterOption<string?>> EmptyStringOptions()
        => [new(null, _translations.Unknown)];

    private IReadOnlyList<ItemSearchFilterOption<int>> CreateNumberOptions(
        string prefix,
        int minimum,
        int maximum)
    {
        var options = new List<ItemSearchFilterOption<int>>
        {
            new(-1, _translations.Unknown)
        };
        for (var value = minimum; value <= maximum; value++)
        {
            options.Add(new(value, $"{prefix}{value}"));
        }

        return options;
    }

    private string FormatEstimatedValueTooltip(DateTimeOffset? updatedAt)
    {
        if (updatedAt is null)
        {
            return string.Empty;
        }

        var now = IsFixture ? _fixtureNow : DateTimeOffset.UtcNow;
        var age = now - updatedAt.Value;
        var value = age.TotalDays > 365
            ? T("OVER_A_YEAR")
            : age.TotalHours > 48
                ? $"{Math.Floor(age.TotalDays):N0} {T("DAYS")}"
                : age.TotalMinutes > 120
                    ? $"{Math.Floor(age.TotalHours):N0} {T("HOURS")}"
                    : $"{Math.Max(0, Math.Floor(age.TotalMinutes)):N0} {T("MINUTES")}";
        return $"{T("LAST_ESTIMATED_VALUE_UPDATE")}: {value}";
    }

    private string T(string key) => _translations.Translate(key);

    private static bool Matches(string? selected, string value) =>
        string.IsNullOrWhiteSpace(selected)
        || string.Equals(selected, value, StringComparison.Ordinal);

    private bool SetField<T>(ref T field, T value,
        [CallerMemberName] string? propertyName = null)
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
        => PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}

internal static class ItemSearchFixtureData
{
    public static string? NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return null;
        }

        return mode.Trim().ToLowerInvariant() switch
        {
            "empty" => "empty",
            "populated" or "overview" => "populated",
            "filtered" => "filtered",
            "information" or "info" => "information",
            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Item Search fixture must be empty, populated, filtered, or information.")
        };
    }

    public static IReadOnlyDictionary<string, ItemSearchItemState> CreateStates(
        string? mode,
        DateTimeOffset observedAt)
    {
        if (mode is null or "empty")
        {
            return new Dictionary<string, ItemSearchItemState>();
        }

        return new Dictionary<string, ItemSearchItemState>(StringComparer.Ordinal)
        {
            ["T6_MAIN_SWORD_FIXTURE"] = new(
                IsAlertActive: true,
                AlertMinSellPrice: 875_000,
                IsFavorite: true,
                EstimatedMarketValue: new EstimatedMarketValuePoint(
                    observedAt.UtcDateTime.AddMinutes(-18),
                    9_425_000_000,
                    TrackingItemQuality.Excellent)),
            ["T6_MAIN_HOLYSTAFF_FIXTURE"] = new(
                EstimatedMarketValue: new EstimatedMarketValuePoint(
                    observedAt.UtcDateTime.AddHours(-3),
                    5_710_000_000,
                    TrackingItemQuality.Good)),
            ["T6_MAIN_MACE_FIXTURE"] = new(IsFavorite: true)
        };
    }
}
