using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public enum CurrentAlertActivationResult
{
    Success,
    InvalidPriceThreshold,
    InvalidMaximumPriceAge,
    MaximumActiveAlertsReached,
    ItemNotFound,
    ItemNotBlackMarketEligible
}

public enum CurrentItemAlertType
{
    PriceThreshold,
    MarketAvailability,
    BlackMarketBuyOrder
}

public sealed record CurrentAlertMarketQuote(
    string City,
    bool IsBlackMarket,
    ulong SellPriceMin,
    DateTime SellPriceMinDateUtc,
    ulong BuyPriceMax,
    DateTime BuyPriceMaxDateUtc);

public sealed record CurrentTriggeredAlertEvent<TItem>(
    TItem Item,
    CurrentItemAlertType AlertType,
    CurrentAlertMarketQuote Quote,
    bool PlaySound)
    where TItem : class, IItemUserDataState;

public static class CurrentAlertEvaluator
{
    public static DateTime GetOldestAcceptedPriceDate(
        uint maximumPriceAgeMinutes,
        DateTime referenceTimeUtc)
    {
        if (maximumPriceAgeMinutes == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumPriceAgeMinutes));
        }

        var maximumPriceAge = TimeSpan.FromMinutes(maximumPriceAgeMinutes);
        return maximumPriceAge >= referenceTimeUtc - DateTime.MinValue
            ? DateTime.MinValue
            : referenceTimeUtc.Subtract(maximumPriceAge);
    }

    public static CurrentAlertMarketQuote? FindPriceThresholdResponse(
        IReadOnlyCollection<CurrentAlertMarketQuote>? quotes,
        ulong priceThreshold,
        uint maximumPriceAgeMinutes,
        DateTime referenceTimeUtc)
    {
        var oldest = GetOldestAcceptedPriceDate(maximumPriceAgeMinutes, referenceTimeUtc);
        if (quotes is null || quotes.Count == 0)
        {
            return null;
        }

        return quotes
            .Where(q => IsValidSellOffer(q, oldest))
            .Where(q => q.SellPriceMin <= priceThreshold)
            .OrderBy(q => q.SellPriceMin)
            .FirstOrDefault();
    }

    public static CurrentAlertMarketQuote? FindAvailabilityResponse(
        IReadOnlyCollection<CurrentAlertMarketQuote>? quotes,
        uint maximumPriceAgeMinutes,
        DateTime referenceTimeUtc)
    {
        var oldest = GetOldestAcceptedPriceDate(maximumPriceAgeMinutes, referenceTimeUtc);
        if (quotes is null || quotes.Count == 0)
        {
            return null;
        }

        return quotes
            .Where(q => IsValidSellOffer(q, oldest))
            .OrderByDescending(q => q.SellPriceMinDateUtc)
            .FirstOrDefault();
    }

    public static CurrentAlertMarketQuote? FindBlackMarketBuyOrderResponse(
        IReadOnlyCollection<CurrentAlertMarketQuote>? quotes,
        ulong minimumBuyOrderPrice,
        uint maximumPriceAgeMinutes,
        DateTime referenceTimeUtc)
    {
        var oldest = GetOldestAcceptedPriceDate(maximumPriceAgeMinutes, referenceTimeUtc);
        if (quotes is null || quotes.Count == 0)
        {
            return null;
        }

        return quotes
            .Where(q => IsValidBlackMarketBuyOrder(q, oldest))
            .Where(q => q.BuyPriceMax >= minimumBuyOrderPrice)
            .OrderByDescending(q => q.BuyPriceMax)
            .FirstOrDefault();
    }

    private static bool IsValidSellOffer(
        CurrentAlertMarketQuote? quote,
        DateTime oldestAcceptedPriceDate)
    {
        return quote is not null
               && !quote.IsBlackMarket
               && quote.SellPriceMin > 0
               && quote.SellPriceMinDateUtc > DateTime.MinValue
               && quote.SellPriceMinDateUtc >= oldestAcceptedPriceDate;
    }

    private static bool IsValidBlackMarketBuyOrder(
        CurrentAlertMarketQuote? quote,
        DateTime oldestAcceptedPriceDate)
    {
        return quote is not null
               && quote.IsBlackMarket
               && quote.BuyPriceMax > 0
               && quote.BuyPriceMaxDateUtc > DateTime.MinValue
               && quote.BuyPriceMaxDateUtc >= oldestAcceptedPriceDate;
    }
}

public sealed class CurrentItemAlertController<TItem>
    where TItem : class, IItemUserDataState
{
    private readonly Dictionary<string, CurrentAlertMonitor<TItem>> _alerts = new(StringComparer.Ordinal);
    private readonly Func<string?, TItem?> _resolveItem;
    private readonly Func<TItem, string> _getUniqueName;
    private readonly Func<TItem, bool> _isBlackMarketEligible;
    private readonly Func<CurrentAlertMonitor<TItem>, CancellationToken, Task> _monitorCallback;
    private readonly Action<IReadOnlyList<CurrentAlertSaveObject>>? _onSave;
    private readonly Action<string>? _onStateChanged;
    private readonly Action? _onRefresh;
    private readonly Action<CurrentTriggeredAlertEvent<TItem>>? _onTriggered;

    public CurrentItemAlertController(
        Func<string?, TItem?> resolveItem,
        Func<TItem, string> getUniqueName,
        Func<TItem, bool> isBlackMarketEligible,
        Func<CurrentAlertMonitor<TItem>, CancellationToken, Task>? monitorCallback = null,
        Action<IReadOnlyList<CurrentAlertSaveObject>>? onSave = null,
        Action<string>? onStateChanged = null,
        Action? onRefresh = null,
        Action<CurrentTriggeredAlertEvent<TItem>>? onTriggered = null)
    {
        _resolveItem = resolveItem ?? throw new ArgumentNullException(nameof(resolveItem));
        _getUniqueName = getUniqueName ?? throw new ArgumentNullException(nameof(getUniqueName));
        _isBlackMarketEligible = isBlackMarketEligible ?? throw new ArgumentNullException(nameof(isBlackMarketEligible));
        _monitorCallback = monitorCallback ?? ((_, _) => Task.CompletedTask);
        _onSave = onSave;
        _onStateChanged = onStateChanged;
        _onRefresh = onRefresh;
        _onTriggered = onTriggered;
    }

    public int ActiveAlertCount => _alerts.Count;

    public bool IsPriceAlertActive(string? uniqueName) =>
        GetAlert(uniqueName)?.IsPriceAlertActive == true;

    public bool IsAvailabilityAlertActive(string? uniqueName) =>
        GetAlert(uniqueName)?.IsAvailabilityAlertActive == true;

    public bool IsBlackMarketBuyOrderAlertActive(string? uniqueName) =>
        GetAlert(uniqueName)?.IsBlackMarketBuyOrderAlertActive == true;

    public CurrentAlertActivationResult SetPriceAlert(
        string? uniqueName,
        bool isActive,
        ulong priceThreshold,
        uint maximumPriceAgeMinutes,
        bool playSound)
    {
        var trackedItem = _resolveItem(uniqueName);
        if (trackedItem is null)
        {
            return CurrentAlertActivationResult.ItemNotFound;
        }

        if (isActive && priceThreshold == 0)
        {
            return CurrentAlertActivationResult.InvalidPriceThreshold;
        }

        if (isActive && maximumPriceAgeMinutes == 0)
        {
            return CurrentAlertActivationResult.InvalidMaximumPriceAge;
        }

        var itemKey = _getUniqueName(trackedItem);
        var alert = GetAlert(itemKey);
        var shouldStart = isActive && alert is null;
        if (shouldStart)
        {
            if (_alerts.Count >= CurrentAlertUserDataSequence.MaximumSimultaneousAlerts)
            {
                return CurrentAlertActivationResult.MaximumActiveAlertsReached;
            }

            alert = new CurrentAlertMonitor<TItem>(trackedItem, _monitorCallback);
            _alerts.Add(itemKey, alert);
        }

        if (alert is not null)
        {
            alert.SetPriceAlert(isActive, priceThreshold, maximumPriceAgeMinutes);
            alert.SetPlaySound(playSound);
        }

        trackedItem.AlertModeMinSellPriceIsUndercutPrice = priceThreshold;
        if (maximumPriceAgeMinutes > 0)
        {
            trackedItem.PriceAlertMaximumPriceAgeMinutes = maximumPriceAgeMinutes;
        }

        trackedItem.IsPriceAlertActive = isActive;

        if (shouldStart)
        {
            alert!.Start();
        }

        CompleteAlertStateChange(trackedItem, alert);
        return CurrentAlertActivationResult.Success;
    }

    public CurrentAlertActivationResult SetAvailabilityAlert(
        string? uniqueName,
        bool isActive,
        uint maximumPriceAgeMinutes,
        bool playSound)
    {
        var trackedItem = _resolveItem(uniqueName);
        if (trackedItem is null)
        {
            return CurrentAlertActivationResult.ItemNotFound;
        }

        if (isActive && maximumPriceAgeMinutes == 0)
        {
            return CurrentAlertActivationResult.InvalidMaximumPriceAge;
        }

        var itemKey = _getUniqueName(trackedItem);
        var alert = GetAlert(itemKey);
        var shouldStart = isActive && alert is null;
        if (shouldStart)
        {
            if (_alerts.Count >= CurrentAlertUserDataSequence.MaximumSimultaneousAlerts)
            {
                return CurrentAlertActivationResult.MaximumActiveAlertsReached;
            }

            alert = new CurrentAlertMonitor<TItem>(trackedItem, _monitorCallback);
            _alerts.Add(itemKey, alert);
        }

        if (alert is not null)
        {
            alert.SetAvailabilityAlert(isActive, maximumPriceAgeMinutes);
            alert.SetPlaySound(playSound);
        }

        if (maximumPriceAgeMinutes > 0)
        {
            trackedItem.AvailabilityAlertMaximumPriceAgeMinutes = maximumPriceAgeMinutes;
        }

        trackedItem.IsAvailabilityAlertActive = isActive;

        if (shouldStart)
        {
            alert!.Start();
        }

        CompleteAlertStateChange(trackedItem, alert);
        return CurrentAlertActivationResult.Success;
    }

    public CurrentAlertActivationResult SetBlackMarketBuyOrderAlert(
        string? uniqueName,
        bool isActive,
        ulong minimumBuyOrderPrice,
        uint maximumPriceAgeMinutes,
        bool playSound)
    {
        var trackedItem = _resolveItem(uniqueName);
        if (trackedItem is null)
        {
            return CurrentAlertActivationResult.ItemNotFound;
        }

        if (isActive && !_isBlackMarketEligible(trackedItem))
        {
            return CurrentAlertActivationResult.ItemNotBlackMarketEligible;
        }

        if (isActive && minimumBuyOrderPrice == 0)
        {
            return CurrentAlertActivationResult.InvalidPriceThreshold;
        }

        if (isActive && maximumPriceAgeMinutes == 0)
        {
            return CurrentAlertActivationResult.InvalidMaximumPriceAge;
        }

        var itemKey = _getUniqueName(trackedItem);
        var alert = GetAlert(itemKey);
        var shouldStart = isActive && alert is null;
        if (shouldStart)
        {
            if (_alerts.Count >= CurrentAlertUserDataSequence.MaximumSimultaneousAlerts)
            {
                return CurrentAlertActivationResult.MaximumActiveAlertsReached;
            }

            alert = new CurrentAlertMonitor<TItem>(trackedItem, _monitorCallback);
            _alerts.Add(itemKey, alert);
        }

        if (alert is not null)
        {
            alert.SetBlackMarketBuyOrderAlert(isActive, minimumBuyOrderPrice, maximumPriceAgeMinutes);
            alert.SetPlaySound(playSound);
        }

        trackedItem.BlackMarketBuyOrderAlertThreshold = minimumBuyOrderPrice;
        if (maximumPriceAgeMinutes > 0)
        {
            trackedItem.BlackMarketAlertMaximumPriceAgeMinutes = maximumPriceAgeMinutes;
        }

        trackedItem.IsBlackMarketBuyOrderAlertActive = isActive;

        if (shouldStart)
        {
            alert!.Start();
        }

        CompleteAlertStateChange(trackedItem, alert);
        return CurrentAlertActivationResult.Success;
    }

    public void UpdateSoundPreference(string? uniqueName, bool playSound)
    {
        var trackedItem = _resolveItem(uniqueName);
        if (trackedItem is null)
        {
            return;
        }

        trackedItem.IsAlertSoundEnabled = playSound;

        var itemKey = _getUniqueName(trackedItem);
        var alert = GetAlert(itemKey);
        if (alert is null)
        {
            return;
        }

        alert.SetPlaySound(playSound);
        _onSave?.Invoke(ExportSaveObjects());
        _onStateChanged?.Invoke(itemKey);
    }

    public IReadOnlyList<CurrentTriggeredAlertEvent<TItem>> EvaluateMarketQuotes(
        string? uniqueName,
        IReadOnlyCollection<CurrentAlertMarketQuote> quotes,
        DateTime referenceTimeUtc)
    {
        var alert = GetAlert(uniqueName);
        if (alert is null || quotes is null || quotes.Count == 0)
        {
            return [];
        }

        var triggered = new List<CurrentTriggeredAlertEvent<TItem>>();

        if (alert.IsPriceAlertActive && alert.PriceThreshold > 0)
        {
            var match = CurrentAlertEvaluator.FindPriceThresholdResponse(
                quotes,
                alert.PriceThreshold,
                alert.PriceMaximumAgeMinutes,
                referenceTimeUtc);
            if (match is not null
                && TryHandleTriggeredAlert(alert, CurrentItemAlertType.PriceThreshold, match, out var ev))
            {
                triggered.Add(ev!);
            }
        }

        if (alert.IsAvailabilityAlertActive)
        {
            var match = CurrentAlertEvaluator.FindAvailabilityResponse(
                quotes,
                alert.AvailabilityMaximumAgeMinutes,
                referenceTimeUtc);
            if (match is not null
                && TryHandleTriggeredAlert(alert, CurrentItemAlertType.MarketAvailability, match, out var ev))
            {
                triggered.Add(ev!);
            }
        }

        if (alert.IsBlackMarketBuyOrderAlertActive && alert.BlackMarketBuyOrderThreshold > 0)
        {
            var match = CurrentAlertEvaluator.FindBlackMarketBuyOrderResponse(
                quotes,
                alert.BlackMarketBuyOrderThreshold,
                alert.BlackMarketMaximumAgeMinutes,
                referenceTimeUtc);
            if (match is not null
                && TryHandleTriggeredAlert(alert, CurrentItemAlertType.BlackMarketBuyOrder, match, out var ev))
            {
                triggered.Add(ev!);
            }
        }

        return triggered;
    }

    public bool TryHandleTriggeredAlert(
        CurrentAlertMonitor<TItem> alert,
        CurrentItemAlertType alertType,
        CurrentAlertMarketQuote quote,
        out CurrentTriggeredAlertEvent<TItem>? triggeredEvent)
    {
        triggeredEvent = null;
        if (alert is null || quote is null)
        {
            return false;
        }

        var key = _getUniqueName(alert.Item);
        if (!_alerts.TryGetValue(key, out var activeAlert)
            || !ReferenceEquals(activeAlert, alert)
            || !IsAlertTypeActive(alert, alertType))
        {
            return false;
        }

        switch (alertType)
        {
            case CurrentItemAlertType.PriceThreshold:
                alert.SetPriceAlert(false, alert.PriceThreshold, alert.PriceMaximumAgeMinutes);
                alert.Item.IsPriceAlertActive = false;
                break;
            case CurrentItemAlertType.MarketAvailability:
                alert.SetAvailabilityAlert(false, alert.AvailabilityMaximumAgeMinutes);
                alert.Item.IsAvailabilityAlertActive = false;
                break;
            case CurrentItemAlertType.BlackMarketBuyOrder:
                alert.SetBlackMarketBuyOrderAlert(false, alert.BlackMarketBuyOrderThreshold, alert.BlackMarketMaximumAgeMinutes);
                alert.Item.IsBlackMarketBuyOrderAlertActive = false;
                break;
            default:
                return false;
        }

        triggeredEvent = new CurrentTriggeredAlertEvent<TItem>(alert.Item, alertType, quote, alert.PlaySound);
        _onTriggered?.Invoke(triggeredEvent);
        CompleteAlertStateChange(alert.Item, alert);
        return true;
    }

    public void StopAllAlerts()
    {
        CurrentAlertUserDataSequence.StopAll(
            _alerts,
            _getUniqueName,
            key => _onStateChanged?.Invoke(key));
    }

    public Task LoadAsync(
        Func<Task<List<CurrentAlertSaveObject>?>> read,
        uint defaultMaximumPriceAgeMinutes = ItemUserDataRules.DefaultMaximumPriceAgeMinutes)
    {
        return CurrentAlertUserDataSequence.LoadAsync(
            read,
            _alerts,
            _resolveItem,
            _isBlackMarketEligible,
            _getUniqueName,
            item => new CurrentAlertMonitor<TItem>(item, _monitorCallback),
            key => _onStateChanged?.Invoke(key),
            () => _onRefresh?.Invoke(),
            defaultMaximumPriceAgeMinutes);
    }

    public IReadOnlyList<CurrentAlertSaveObject> ExportSaveObjects()
    {
        return _alerts.Values
            .Select(alert => new CurrentAlertSaveObject
            {
                UniqueName = _getUniqueName(alert.Item),
                MinSellUndercutPrice = alert.PriceThreshold,
                MaximumPriceAgeMinutes = alert.PriceMaximumAgeMinutes,
                PriceMaximumPriceAgeMinutes = alert.PriceMaximumAgeMinutes,
                AvailabilityMaximumPriceAgeMinutes = alert.AvailabilityMaximumAgeMinutes,
                IsPriceAlertActive = alert.IsPriceAlertActive,
                IsAvailabilityAlertActive = alert.IsAvailabilityAlertActive,
                BlackMarketMinimumBuyOrderPrice = alert.BlackMarketBuyOrderThreshold,
                BlackMarketMaximumPriceAgeMinutes = alert.BlackMarketMaximumAgeMinutes,
                IsBlackMarketBuyOrderAlertActive = alert.IsBlackMarketBuyOrderAlertActive,
                PlaySound = alert.PlaySound
            })
            .ToList();
    }

    private CurrentAlertMonitor<TItem>? GetAlert(string? uniqueName)
    {
        return !string.IsNullOrWhiteSpace(uniqueName)
               && _alerts.TryGetValue(uniqueName, out var alert)
            ? alert
            : null;
    }

    private static bool IsAlertTypeActive(
        CurrentAlertMonitor<TItem> alert,
        CurrentItemAlertType alertType) => alertType switch
    {
        CurrentItemAlertType.PriceThreshold => alert.IsPriceAlertActive,
        CurrentItemAlertType.MarketAvailability => alert.IsAvailabilityAlertActive,
        CurrentItemAlertType.BlackMarketBuyOrder => alert.IsBlackMarketBuyOrderAlertActive,
        _ => false
    };

    private void CompleteAlertStateChange(TItem item, CurrentAlertMonitor<TItem>? alert)
    {
        var key = _getUniqueName(item);
        if (alert is not null && !alert.HasActiveAlert)
        {
            alert.Stop();
            _alerts.Remove(key);
            alert = null;
        }

        item.IsAlertActive = alert?.HasActiveAlert == true;
        _onSave?.Invoke(ExportSaveObjects());
        _onStateChanged?.Invoke(key);
        _onRefresh?.Invoke();
    }
}

public sealed class CurrentAlertStore
{
    public const string DefaultFileName = "ActiveAlerts.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;

    public CurrentAlertStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public async Task<List<CurrentAlertSaveObject>?> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
        {
            return null;
        }

        try
        {
            await using var stream = new FileStream(
                _filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                16_384,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<List<CurrentAlertSaveObject>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task SaveAsync(
        IReadOnlyList<CurrentAlertSaveObject> alerts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                16_384,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        tempPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                await JsonSerializer.SerializeAsync(
                        stream,
                        alerts,
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    _filePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
        }
    }
}
