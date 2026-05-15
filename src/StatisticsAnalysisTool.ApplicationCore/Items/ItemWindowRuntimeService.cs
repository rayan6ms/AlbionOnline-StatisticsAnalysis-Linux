using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public enum ItemWindowSourceStatus
{
    Success,
    TooManyRequests,
    Failure
}

public enum ItemWindowRuntimeError
{
    None,
    NoItemInformation,
    GeneralError,
    TooManyRequests
}

public sealed record ItemWindowSourceResult<T>(
    ItemWindowSourceStatus Status,
    T? Value,
    string? Message = null)
{
    public static ItemWindowSourceResult<T> Success(T value) =>
        new(ItemWindowSourceStatus.Success, value);

    public static ItemWindowSourceResult<T> TooManyRequests(
        string? message = null) =>
        new(ItemWindowSourceStatus.TooManyRequests, default, message);

    public static ItemWindowSourceResult<T> Failure(string? message = null) =>
        new(ItemWindowSourceStatus.Failure, default, message);
}

public interface IItemWindowRuntimeSource
{
    Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
        GetLocalPricesAsync(
            string itemUniqueName,
            CancellationToken cancellationToken);

    Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
        GetApiPricesAsync(
            string itemUniqueName,
            IReadOnlyList<string> locations,
            CancellationToken cancellationToken);

    Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketHistory>>>
        GetHistoryAsync(
            ItemWindowHistoryRequest request,
            CancellationToken cancellationToken);

    Task<ItemWindowSourceResult<int>> GetGoldPriceAsync(
        CancellationToken cancellationToken);
}

public sealed record ItemWindowRealMoneyPrice(
    ItemWindowMarketLocation Location,
    string DisplayName,
    bool IsVisible,
    IReadOnlyDictionary<ItemWindowQuality, string> Prices);

public sealed record ItemWindowClipboardIntent(string Text);

public sealed record ItemWindowRuntimeState(
    string ItemUniqueName,
    IReadOnlyList<ItemWindowLocationFilter> LocationFilters,
    ItemWindowQuality MainQuality,
    ItemWindowQuality HistoryQuality,
    ItemWindowPriceSnapshot Prices,
    IReadOnlyList<ItemWindowRealMoneyPrice> RealMoneyPrices,
    ItemWindowHistoryProjection? History,
    ItemWindowInformationProjection Information,
    bool IsInitialMarketRefreshComplete,
    bool IsAutomaticRefreshActive,
    bool IsRefreshInProgress,
    ItemWindowRuntimeError Error,
    string? ErrorDetail,
    DateTimeOffset? LastMarketRefresh,
    DateTimeOffset? NextMarketRefresh,
    TimeSpan RefreshInterval,
    long Revision);

public static class ItemWindowRealMoneyService
{
    public const int DefaultGoldPrice = 3000;

    private const double MinOneGoldInCent = 4.95 / 800;
    private const double MaxOneGoldInCent = 99.95 / 19000;

    public static string Format(
        ulong itemSilverPrice,
        int currentGoldPrice = DefaultGoldPrice,
        string? cultureName = null)
    {
        if (itemSilverPrice == 0 || currentGoldPrice == 0)
        {
            return 0.ToString(ResolveCulture(cultureName));
        }

        var itemPriceInGold = itemSilverPrice / (ulong) currentGoldPrice;
        var maximum = MinOneGoldInCent * itemPriceInGold;
        var minimum = MaxOneGoldInCent * itemPriceInGold;
        var culture = ResolveCulture(cultureName);
        return $"{minimum.ToString("0.00", culture)} - "
               + $"{maximum.ToString("0.00", culture)} $";
    }

    public static IReadOnlyList<ItemWindowRealMoneyPrice> CreateProjection(
        IEnumerable<ItemWindowQualityPrice> qualityPrices,
        int currentGoldPrice = DefaultGoldPrice,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(qualityPrices);
        return qualityPrices.Select(row => new ItemWindowRealMoneyPrice(
            row.Location,
            row.DisplayName,
            row.IsVisible,
            row.Prices.ToDictionary(
                pair => pair.Key,
                pair => Format(
                    pair.Value.SellPriceMin,
                    currentGoldPrice,
                    cultureName))))
            .ToArray();
    }

    private static CultureInfo ResolveCulture(string? cultureName)
    {
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            try
            {
                return CultureInfo.GetCultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return CultureInfo.CurrentCulture;
    }
}

public static class ItemWindowClipboardService
{
    public static ItemWindowClipboardIntent CreateIntent(object? parameter) =>
        new(parameter as string ?? string.Empty);
}

public sealed class ItemWindowRuntimeService
{
    private static readonly TimeSpan GoldRefreshInterval =
        TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IItemWindowRuntimeSource _source;
    private readonly string _cultureName;
    private readonly bool _hasItem;
    private IReadOnlyList<ItemWindowMarketPrice> _localPrices = [];
    private IReadOnlyList<ItemWindowMarketPrice> _apiPrices = [];
    private int _currentGoldPrice = ItemWindowRealMoneyService.DefaultGoldPrice;
    private DateTimeOffset? _lastGoldRefresh;

    public ItemWindowRuntimeService(
        string itemUniqueName,
        ItemCatalogEntry? item,
        ItemWindowPreferences? preferences,
        IItemWindowRuntimeSource source,
        TimeSpan refreshInterval,
        string? cultureName = null,
        DateTimeOffset? createdAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemUniqueName);
        ArgumentNullException.ThrowIfNull(source);
        if (refreshInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(refreshInterval));
        }

        _source = source;
        _cultureName = cultureName ?? CultureInfo.CurrentCulture.Name;
        _hasItem = item is not null;
        var startup = ItemWindowPreferencesService.CreateStartupState(
            preferences);
        var filters = startup.LocationFilters.ToArray();
        var emptyPrices = ItemWindowMarketService.CreateSnapshot(
            [],
            [],
            FilterStates(filters),
            startup.MainQualitySelection);
        Current = new ItemWindowRuntimeState(
            itemUniqueName,
            filters,
            startup.MainQualitySelection,
            startup.HistoryQualitySelection,
            emptyPrices,
            [],
            null,
            ItemWindowInformationService.Create(item),
            false,
            false,
            true,
            item is null
                ? ItemWindowRuntimeError.NoItemInformation
                : ItemWindowRuntimeError.None,
            null,
            null,
            null,
            refreshInterval,
            0);
    }

    public ItemWindowRuntimeState Current { get; private set; }

    public async Task<ItemWindowRuntimeState> InitializeAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_hasItem)
            {
                return Current;
            }

            await RefreshMarketCoreAsync(now, cancellationToken)
                .ConfigureAwait(false);
            Publish(Current with
            {
                IsInitialMarketRefreshComplete = true,
                IsAutomaticRefreshActive = true,
                NextMarketRefresh = now + Current.RefreshInterval
            });
            await RefreshHistoryCoreAsync(now, cancellationToken)
                .ConfigureAwait(false);
            return Current;
        }
        catch (OperationCanceledException)
        {
            Publish(Current with { IsRefreshInProgress = false });
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<ItemWindowRuntimeState> RefreshMarketAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default) =>
        RunSerializedAsync(
            now => RefreshMarketCoreAsync(now, cancellationToken),
            observedAt,
            cancellationToken);

    public async Task<ItemWindowRuntimeState> RefreshIfDueAsync(
        TimeSpan configuredInterval,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        if (configuredInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(configuredInterval));
        }

        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var refreshWasDue = Current.IsAutomaticRefreshActive
                                && Current.NextMarketRefresh is not null
                                && now >= Current.NextMarketRefresh.Value;
            if (configuredInterval != Current.RefreshInterval)
            {
                Publish(Current with
                {
                    RefreshInterval = configuredInterval,
                    NextMarketRefresh = Current.IsAutomaticRefreshActive
                        ? now + configuredInterval
                        : null
                });
            }

            if (!refreshWasDue)
            {
                return Current;
            }

            await RefreshMarketCoreAsync(now, cancellationToken)
                .ConfigureAwait(false);
            Publish(Current with
            {
                NextMarketRefresh = now + Current.RefreshInterval
            });
            return Current;
        }
        catch (OperationCanceledException)
        {
            Publish(Current with { IsRefreshInProgress = false });
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<ItemWindowRuntimeState> RefreshHistoryAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default) =>
        RunSerializedAsync(
            now => RefreshHistoryCoreAsync(now, cancellationToken),
            observedAt,
            cancellationToken);

    public async Task<ItemWindowRuntimeState> SetAutomaticRefreshAsync(
        bool isActive,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Publish(Current with
            {
                IsAutomaticRefreshActive = isActive,
                NextMarketRefresh = isActive
                    ? now + Current.RefreshInterval
                    : null
            });
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowRuntimeState> SetLocationFiltersAsync(
        IEnumerable<ItemWindowLocationFilterState>? filters,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var projectedFilters = ItemWindowMarketService
                .CreateLocationFilters(filters)
                .ToArray();
            Publish(ReprojectPrices(Current with
            {
                LocationFilters = projectedFilters
            }));
            await RefreshHistoryCoreAsync(now, cancellationToken)
                .ConfigureAwait(false);
            return Current;
        }
        catch (OperationCanceledException)
        {
            Publish(Current with { IsRefreshInProgress = false });
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowRuntimeState> SetMainQualityAsync(
        ItemWindowQuality quality,
        CancellationToken cancellationToken = default)
    {
        ValidateQuality(quality);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Publish(ReprojectPrices(Current with { MainQuality = quality }));
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowRuntimeState> SetHistoryQualityAsync(
        ItemWindowQuality quality,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ValidateQuality(quality);
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Publish(Current with { HistoryQuality = quality });
            await RefreshHistoryCoreAsync(now, cancellationToken)
                .ConfigureAwait(false);
            return Current;
        }
        catch (OperationCanceledException)
        {
            Publish(Current with { IsRefreshInProgress = false });
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public ItemWindowPreferences CapturePreferences() =>
        ItemWindowPreferencesService.Capture(
            FilterStates(Current.LocationFilters),
            Current.MainQuality,
            Current.HistoryQuality);

    public static ItemWindowClipboardIntent CreateClipboardIntent(
        object? commandParameter) =>
        ItemWindowClipboardService.CreateIntent(commandParameter);

    private async Task<ItemWindowRuntimeState> RunSerializedAsync(
        Func<DateTimeOffset, Task> operation,
        DateTimeOffset? observedAt,
        CancellationToken cancellationToken)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await operation(now).ConfigureAwait(false);
            return Current;
        }
        catch (OperationCanceledException)
        {
            Publish(Current with { IsRefreshInProgress = false });
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshMarketCoreAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Publish(Current with { IsRefreshInProgress = true });
        var local = await _source.GetLocalPricesAsync(
                Current.ItemUniqueName,
                cancellationToken)
            .ConfigureAwait(false);
        if (!TryAcceptMarketResult(local, out var localPrices))
        {
            return;
        }

        var api = await _source.GetApiPricesAsync(
                Current.ItemUniqueName,
                ItemWindowMarketService.GetApiLocationParameters(),
                cancellationToken)
            .ConfigureAwait(false);
        if (!TryAcceptMarketResult(api, out var apiPrices))
        {
            return;
        }

        _localPrices = localPrices;
        _apiPrices = apiPrices;
        var updated = ReprojectPrices(Current with
        {
            IsRefreshInProgress = false,
            Error = ItemWindowRuntimeError.None,
            ErrorDetail = null,
            LastMarketRefresh = now
        });
        Publish(updated);
        await RefreshGoldPriceIfNeededAsync(now, cancellationToken)
            .ConfigureAwait(false);
    }

    private bool TryAcceptMarketResult(
        ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>> result,
        out IReadOnlyList<ItemWindowMarketPrice> prices)
    {
        prices = [];
        if (result.Status == ItemWindowSourceStatus.Success
            && result.Value is not null)
        {
            prices = result.Value;
            return true;
        }

        Publish(Current with
        {
            IsRefreshInProgress = false,
            Error = result.Status == ItemWindowSourceStatus.TooManyRequests
                ? ItemWindowRuntimeError.TooManyRequests
                : ItemWindowRuntimeError.GeneralError,
            ErrorDetail = result.Message
        });
        return false;
    }

    private async Task RefreshHistoryCoreAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var request = ItemWindowHistoryService.CreateRequest(
            Current.ItemUniqueName,
            FilterStates(Current.LocationFilters),
            now.LocalDateTime,
            Current.HistoryQuality);
        var result = await _source.GetHistoryAsync(request, cancellationToken)
            .ConfigureAwait(false);
        if (result.Status != ItemWindowSourceStatus.Success
            || result.Value is null)
        {
            return;
        }

        var normalized = ItemWindowHistoryService.NormalizeApiHistory(
            result.Value);
        Publish(Current with
        {
            History = ItemWindowHistoryService.CreateProjection(
                normalized,
                _cultureName)
        });
    }

    private async Task RefreshGoldPriceIfNeededAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (_lastGoldRefresh.HasValue
            && _lastGoldRefresh.Value > now - GoldRefreshInterval)
        {
            return;
        }

        var result = await _source.GetGoldPriceAsync(cancellationToken)
            .ConfigureAwait(false);
        if (result.Status != ItemWindowSourceStatus.Success)
        {
            return;
        }

        _currentGoldPrice = result.Value > 0
            ? result.Value
            : ItemWindowRealMoneyService.DefaultGoldPrice;
        _lastGoldRefresh = now;
    }

    private ItemWindowRuntimeState ReprojectPrices(
        ItemWindowRuntimeState state)
    {
        var prices = ItemWindowMarketService.CreateSnapshot(
            _localPrices,
            _apiPrices,
            FilterStates(state.LocationFilters),
            state.MainQuality);
        return state with
        {
            Prices = prices,
            RealMoneyPrices = ItemWindowRealMoneyService.CreateProjection(
                prices.QualityPrices,
                _currentGoldPrice,
                _cultureName)
        };
    }

    private void Publish(ItemWindowRuntimeState state)
    {
        Current = state with { Revision = Current.Revision + 1 };
    }

    private static IReadOnlyList<ItemWindowLocationFilterState> FilterStates(
        IEnumerable<ItemWindowLocationFilter> filters) =>
        filters.Select(filter => new ItemWindowLocationFilterState(
                filter.Location,
                filter.IsChecked))
            .ToArray();

    private static void ValidateQuality(ItemWindowQuality quality)
    {
        if (quality is < ItemWindowQuality.Normal
            or > ItemWindowQuality.Masterpiece)
        {
            throw new ArgumentOutOfRangeException(nameof(quality));
        }
    }
}
