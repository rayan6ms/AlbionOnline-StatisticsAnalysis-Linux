namespace StatisticsAnalysisTool.ApplicationCore.Items;

// Current WPF AlertSaveObject shape. Struct semantics deliberately reject JSON null list elements.
public struct CurrentAlertSaveObject
{
    public string? UniqueName { get; init; }
    public ulong MinSellUndercutPrice { get; init; }
    public uint? MaximumPriceAgeMinutes { get; init; }
    public uint? PriceMaximumPriceAgeMinutes { get; init; }
    public uint? AvailabilityMaximumPriceAgeMinutes { get; init; }
    public bool? IsPriceAlertActive { get; init; }
    public bool IsAvailabilityAlertActive { get; init; }
    public ulong BlackMarketMinimumBuyOrderPrice { get; init; }
    public uint? BlackMarketMaximumPriceAgeMinutes { get; init; }
    public bool IsBlackMarketBuyOrderAlertActive { get; init; }
    public bool? PlaySound { get; init; }
}

public interface ICurrentItemAlert<out TItem> where TItem : IItemUserDataState
{
    TItem Item { get; }
    ulong PriceThreshold { get; }
    uint PriceMaximumAgeMinutes { get; }
    uint AvailabilityMaximumAgeMinutes { get; }
    ulong BlackMarketBuyOrderThreshold { get; }
    uint BlackMarketMaximumAgeMinutes { get; }
    bool IsPriceAlertActive { get; }
    bool IsAvailabilityAlertActive { get; }
    bool IsBlackMarketBuyOrderAlertActive { get; }
    bool PlaySound { get; }
    bool HasActiveAlert { get; }
    void SetPriceAlert(bool active, ulong threshold, uint maximumAge);
    void SetAvailabilityAlert(bool active, uint maximumAge);
    void SetBlackMarketBuyOrderAlert(bool active, ulong threshold, uint maximumAge);
    void SetPlaySound(bool playSound);
    void Start();
    void Stop();
}

public static class CurrentAlertAgeRules
{
    public static uint GetMaximumPriceAgeMinutes(bool isActive, uint maximumPriceAgeMinutes, uint currentMaximumPriceAgeMinutes)
    {
        if (isActive && maximumPriceAgeMinutes == 0) throw new ArgumentOutOfRangeException(nameof(maximumPriceAgeMinutes));
        return maximumPriceAgeMinutes > 0 ? maximumPriceAgeMinutes : currentMaximumPriceAgeMinutes;
    }
    public static uint Saved(uint? value, uint fallback) => value is > 0 ? value.Value : fallback;
}

public enum CurrentBlackMarketItemKind { Other, Weapon, TransformationWeapon, Equipment }
// Facts attest the current full item family, source SlotTypeEnum and CanHarvest nullness, not legacy normalized catalog guesses.
public sealed record CurrentBlackMarketItemFacts(CurrentBlackMarketItemKind Kind, bool IsMainHand,
    bool IsEquipmentSlot, bool HasCanHarvestValue);
public static class CurrentBlackMarketEligibility
{
    public static bool IsEligible(CurrentBlackMarketItemFacts facts) => facts.Kind switch
    {
        CurrentBlackMarketItemKind.Weapon => facts.IsMainHand && !facts.HasCanHarvestValue,
        CurrentBlackMarketItemKind.TransformationWeapon => facts.IsMainHand,
        CurrentBlackMarketItemKind.Equipment => facts.IsEquipmentSlot,
        _ => false
    };
}

public static class CurrentAlertUserDataSequence
{
    public const int MaximumSimultaneousAlerts = 10;
    public static void StopAll<TItem, TAlert>(IDictionary<string, TAlert> alerts, Func<TItem, string> name, Action<string> changed)
        where TItem : class, IItemUserDataState where TAlert : ICurrentItemAlert<TItem>
    {
        foreach (var alert in alerts.Values.ToArray())
        {
            alert.SetPriceAlert(false, alert.PriceThreshold, alert.PriceMaximumAgeMinutes);
            alert.SetAvailabilityAlert(false, alert.AvailabilityMaximumAgeMinutes);
            alert.SetBlackMarketBuyOrderAlert(false, alert.BlackMarketBuyOrderThreshold, alert.BlackMarketMaximumAgeMinutes);
            alert.Stop();
            alert.Item.IsPriceAlertActive = false;
            alert.Item.IsAvailabilityAlertActive = false;
            alert.Item.IsBlackMarketBuyOrderAlertActive = false;
            alert.Item.IsAlertActive = false;
            changed(name(alert.Item));
        }
        alerts.Clear();
    }

    public static async Task LoadAsync<TItem, TAlert>(Func<Task<List<CurrentAlertSaveObject>?>> read,
        IDictionary<string, TAlert> alerts, Func<string?, TItem?> resolve, Func<TItem, bool> eligible,
        Func<TItem, string> name, Func<TItem, TAlert> create, Action<string> changed, Action refresh,
        uint defaultAge = ItemUserDataRules.DefaultMaximumPriceAgeMinutes)
        where TItem : class, IItemUserDataState where TAlert : ICurrentItemAlert<TItem>
    {
        var rows = await read();
        if (rows is null) return;
        foreach (var saved in rows)
        {
            var price = saved.IsPriceAlertActive ?? saved.MinSellUndercutPrice > 0;
            var black = saved.IsBlackMarketBuyOrderAlertActive && saved.BlackMarketMinimumBuyOrderPrice > 0;
            if (!price && !saved.IsAvailabilityAlertActive && !black) continue;
            var item = resolve(saved.UniqueName);
            if (item is null || alerts.Count >= MaximumSimultaneousAlerts) continue;
            if (black && !eligible(item)) black = false;
            if (!price && !saved.IsAvailabilityAlertActive && !black) continue;
            var legacyAge = CurrentAlertAgeRules.Saved(saved.MaximumPriceAgeMinutes, defaultAge);
            var priceAge = CurrentAlertAgeRules.Saved(saved.PriceMaximumPriceAgeMinutes, legacyAge);
            var availabilityAge = CurrentAlertAgeRules.Saved(saved.AvailabilityMaximumPriceAgeMinutes, legacyAge);
            var blackAge = CurrentAlertAgeRules.Saved(saved.BlackMarketMaximumPriceAgeMinutes, defaultAge);
            var sound = saved.PlaySound ?? true;
            item.AlertModeMinSellPriceIsUndercutPrice = saved.MinSellUndercutPrice;
            item.PriceAlertMaximumPriceAgeMinutes = priceAge;
            item.AvailabilityAlertMaximumPriceAgeMinutes = availabilityAge;
            item.BlackMarketBuyOrderAlertThreshold = saved.BlackMarketMinimumBuyOrderPrice;
            item.BlackMarketAlertMaximumPriceAgeMinutes = blackAge;
            item.IsPriceAlertActive = price;
            item.IsAvailabilityAlertActive = saved.IsAvailabilityAlertActive;
            item.IsBlackMarketBuyOrderAlertActive = black;
            item.IsAlertSoundEnabled = sound;
            item.IsAlertActive = true;
            var alert = create(item);
            alert.SetPriceAlert(price, saved.MinSellUndercutPrice, priceAge);
            alert.SetAvailabilityAlert(saved.IsAvailabilityAlertActive, availabilityAge);
            alert.SetBlackMarketBuyOrderAlert(black, saved.BlackMarketMinimumBuyOrderPrice, blackAge);
            alert.SetPlaySound(sound);
            alerts.Add(name(item), alert);
            alert.Start();
            changed(name(item));
        }
        refresh();
    }
}

public static class CurrentAlertSchedulingPolicy
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan RateLimitRetryDelay = TimeSpan.FromMinutes(1);
}

/// <summary>Owned nonvisual monitor state. A caller explicitly supplies monitoring/scheduling; no API, timer, sound or trigger UI is installed.</summary>
public sealed class CurrentAlertMonitor<TItem> : ICurrentItemAlert<TItem> where TItem : class, IItemUserDataState
{
    private readonly Func<CurrentAlertMonitor<TItem>, CancellationToken, Task> _monitor;
    private readonly CancellationTokenSource _cancellation = new();
    public CurrentAlertMonitor(TItem item, Func<CurrentAlertMonitor<TItem>, CancellationToken, Task> monitor)
    { ArgumentNullException.ThrowIfNull(item); ArgumentNullException.ThrowIfNull(monitor); Item = item; _monitor = monitor; }
    public TItem Item { get; }
    public ulong PriceThreshold { get; private set; }
    public uint PriceMaximumAgeMinutes { get; private set; } = ItemUserDataRules.DefaultMaximumPriceAgeMinutes;
    public bool IsPriceAlertActive { get; private set; }
    public uint AvailabilityMaximumAgeMinutes { get; private set; } = ItemUserDataRules.DefaultMaximumPriceAgeMinutes;
    public bool IsAvailabilityAlertActive { get; private set; }
    public ulong BlackMarketBuyOrderThreshold { get; private set; }
    public uint BlackMarketMaximumAgeMinutes { get; private set; } = ItemUserDataRules.DefaultMaximumPriceAgeMinutes;
    public bool IsBlackMarketBuyOrderAlertActive { get; private set; }
    public bool PlaySound { get; private set; } = true;
    public bool HasActiveAlert => IsPriceAlertActive || IsAvailabilityAlertActive || IsBlackMarketBuyOrderAlertActive;
    public bool IsStarted { get; private set; }
    public bool IsCancellationRequested => _cancellation.IsCancellationRequested;
    public Task? MonitoringTask { get; private set; }
    public void Start()
    {
        if (IsStarted || !HasActiveAlert) return;
        IsStarted = true; MonitoringTask = MonitorAsync(_cancellation.Token);
    }
    public void Stop()
    {
        if (!IsStarted) return;
        IsStarted = false; _cancellation.Cancel();
    }
    private async Task MonitorAsync(CancellationToken token)
    {
        if (!token.IsCancellationRequested && HasActiveAlert) await _monitor(this, token).ConfigureAwait(false);
    }
    public void SetPriceAlert(bool isActive, ulong priceThreshold, uint maximumPriceAgeMinutes)
    {
        IsPriceAlertActive = isActive; PriceThreshold = priceThreshold;
        PriceMaximumAgeMinutes = CurrentAlertAgeRules.GetMaximumPriceAgeMinutes(isActive, maximumPriceAgeMinutes, PriceMaximumAgeMinutes);
    }
    public void SetAvailabilityAlert(bool isActive, uint maximumPriceAgeMinutes)
    {
        IsAvailabilityAlertActive = isActive;
        AvailabilityMaximumAgeMinutes = CurrentAlertAgeRules.GetMaximumPriceAgeMinutes(isActive, maximumPriceAgeMinutes, AvailabilityMaximumAgeMinutes);
    }
    public void SetBlackMarketBuyOrderAlert(bool isActive, ulong minimumBuyOrderPrice, uint maximumPriceAgeMinutes)
    {
        IsBlackMarketBuyOrderAlertActive = isActive; BlackMarketBuyOrderThreshold = minimumBuyOrderPrice;
        BlackMarketMaximumAgeMinutes = CurrentAlertAgeRules.GetMaximumPriceAgeMinutes(isActive, maximumPriceAgeMinutes, BlackMarketMaximumAgeMinutes);
    }
    public void SetPlaySound(bool playSound) => PlaySound = playSound;
}
