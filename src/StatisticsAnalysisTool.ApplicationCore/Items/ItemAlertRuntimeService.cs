namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record ItemAlertDefinition(
    string UniqueName,
    int MinSellUndercutPrice);

public sealed record ItemAlertMatch(
    ItemAlertDefinition Alert,
    ItemWindowMarketPrice MarketPrice);

public interface IItemAlertPriceSource
{
    Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
        GetAlertPricesAsync(
            string itemUniqueName,
            CancellationToken cancellationToken);
}

public interface IItemAlertLifecycleHost
{
    Task PlaySoundAsync(
        ItemAlertMatch match,
        CancellationToken cancellationToken);

    Task DeactivateAsync(
        ItemAlertDefinition alert,
        CancellationToken cancellationToken);

    Task ShowWindowAsync(
        ItemAlertMatch match,
        CancellationToken cancellationToken);
}

public enum ItemAlertPollingStatus
{
    Waiting,
    SuspendedByRateLimit
}

public sealed record ItemAlertRuntimeEntry(
    ItemAlertDefinition Alert,
    ItemAlertPollingStatus Status,
    DateTimeOffset? LastEvaluationAt,
    DateTimeOffset? NextEvaluationAt,
    string? ErrorDetail);

public sealed record ItemAlertRuntimeSnapshot(
    IReadOnlyList<ItemAlertRuntimeEntry> Entries,
    long Revision);

/// <summary>
/// Pure evaluator for the Windows Item Search alert rule. The first qualifying
/// response wins; source order is deliberately significant.
/// </summary>
public static class ItemAlertEvaluationService
{
    public static ItemAlertMatch? FindFirstMatch(
        ItemAlertDefinition alert,
        IEnumerable<ItemWindowMarketPrice> prices,
        DateTimeOffset observedAt)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(prices);
        if (string.IsNullOrWhiteSpace(alert.UniqueName)
            || alert.MinSellUndercutPrice <= 0)
        {
            return null;
        }

        var freshestAllowed = observedAt.UtcDateTime.AddMinutes(-5);
        foreach (var price in prices)
        {
            if (ItemWindowMarketService.ResolveLocation(price.City)
                    == ItemWindowMarketLocation.BlackMarket
                || price.SellPriceMin == 0
                || price.SellPriceMinDate < freshestAllowed
                || price.SellPriceMin
                    > (ulong) alert.MinSellUndercutPrice)
            {
                continue;
            }

            return new ItemAlertMatch(alert, price);
        }

        return null;
    }
}

/// <summary>
/// UI-neutral owner of the Windows 25-second active-alert polling lifecycle.
/// A successful trigger is removed before side effects and executes sound,
/// durable deactivation, then window presentation exactly once.
/// </summary>
public sealed class ItemAlertRuntimeService
{
    public static readonly TimeSpan WindowsPollingInterval =
        TimeSpan.FromSeconds(25);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IItemAlertPriceSource _source;
    private readonly IItemAlertLifecycleHost _host;
    private readonly TimeSpan _pollingInterval;
    private readonly Dictionary<string, ItemAlertRuntimeEntry> _entries =
        new(StringComparer.Ordinal);
    private long _revision;

    public ItemAlertRuntimeService(
        IItemAlertPriceSource source,
        IItemAlertLifecycleHost host,
        TimeSpan? pollingInterval = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _pollingInterval = pollingInterval ?? WindowsPollingInterval;
        if (_pollingInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollingInterval));
        }

        Current = CreateSnapshot();
    }

    public ItemAlertRuntimeSnapshot Current { get; private set; }

    public async Task<ItemAlertRuntimeSnapshot> SynchronizeAsync(
        IEnumerable<ItemAlertDefinition> alerts,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var next = alerts
            .Where(alert => !string.IsNullOrWhiteSpace(alert.UniqueName)
                            && alert.MinSellUndercutPrice > 0)
            .GroupBy(alert => alert.UniqueName, StringComparer.Ordinal)
            .Select(group => group.Last())
            .Take(ItemSearchUserStateService.MaximumActiveAlerts)
            .ToArray();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var activeNames = next
                .Select(alert => alert.UniqueName)
                .ToHashSet(StringComparer.Ordinal);
            var changed = false;

            foreach (var stale in _entries.Keys
                         .Where(name => !activeNames.Contains(name))
                         .ToArray())
            {
                _entries.Remove(stale);
                changed = true;
            }

            foreach (var alert in next)
            {
                if (_entries.TryGetValue(alert.UniqueName, out var existing)
                    && existing.Alert == alert)
                {
                    continue;
                }

                _entries[alert.UniqueName] = new ItemAlertRuntimeEntry(
                    alert,
                    ItemAlertPollingStatus.Waiting,
                    null,
                    observedAt,
                    null);
                changed = true;
            }

            return changed ? Publish() : Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemAlertRuntimeSnapshot> TickAsync(
        DateTimeOffset observedAt,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dueNames = _entries.Values
                .Where(entry => entry.Status == ItemAlertPollingStatus.Waiting
                                && entry.NextEvaluationAt <= observedAt)
                .Select(entry => entry.Alert.UniqueName)
                .ToArray();
            if (dueNames.Length == 0)
            {
                return Current;
            }

            var evaluations = await Task.WhenAll(dueNames.Select(
                    uniqueName => EvaluateAsync(
                        _entries[uniqueName],
                        observedAt,
                        cancellationToken)))
                .ConfigureAwait(false);
            var matches = new List<ItemAlertMatch>();
            foreach (var evaluation in evaluations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = evaluation.Entry;
                var uniqueName = entry.Alert.UniqueName;
                if (!_entries.ContainsKey(uniqueName))
                {
                    continue;
                }

                var result = evaluation.Result;
                if (result.Status == ItemWindowSourceStatus.TooManyRequests)
                {
                    _entries[uniqueName] = entry with
                    {
                        Status = ItemAlertPollingStatus.SuspendedByRateLimit,
                        LastEvaluationAt = observedAt,
                        NextEvaluationAt = null,
                        ErrorDetail = result.Message
                    };
                    continue;
                }

                var match = evaluation.Match;
                if (match is null)
                {
                    _entries[uniqueName] = entry with
                    {
                        LastEvaluationAt = observedAt,
                        NextEvaluationAt = observedAt + _pollingInterval,
                        ErrorDetail = result.Status
                            == ItemWindowSourceStatus.Failure
                            ? result.Message
                            : null
                    };
                    continue;
                }

                _entries.Remove(uniqueName);
                matches.Add(match);
            }

            Publish();

            // Every Windows Alert owns an independent loop. Preserve that
            // concurrency while retaining strict effect order per alert.
            await Task.WhenAll(matches.Select(match =>
                    ExecuteLifecycleAsync(match, cancellationToken)))
                .ConfigureAwait(false);
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AlertEvaluation> EvaluateAsync(
        ItemAlertRuntimeEntry entry,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        var result = await _source.GetAlertPricesAsync(
                entry.Alert.UniqueName,
                cancellationToken)
            .ConfigureAwait(false);
        var prices = result.Status == ItemWindowSourceStatus.Success
            ? result.Value ?? []
            : [];
        return new AlertEvaluation(
            entry,
            result,
            ItemAlertEvaluationService.FindFirstMatch(
                entry.Alert,
                prices,
                observedAt));
    }

    private async Task ExecuteLifecycleAsync(
        ItemAlertMatch match,
        CancellationToken cancellationToken)
    {
        await _host.PlaySoundAsync(match, cancellationToken)
            .ConfigureAwait(false);
        await _host.DeactivateAsync(match.Alert, cancellationToken)
            .ConfigureAwait(false);
        await _host.ShowWindowAsync(match, cancellationToken)
            .ConfigureAwait(false);
    }

    private ItemAlertRuntimeSnapshot Publish()
    {
        _revision++;
        return Current = CreateSnapshot();
    }

    private ItemAlertRuntimeSnapshot CreateSnapshot() => new(
        _entries.Values.ToArray(),
        _revision);

    private sealed record AlertEvaluation(
        ItemAlertRuntimeEntry Entry,
        ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>> Result,
        ItemAlertMatch? Match);
}
