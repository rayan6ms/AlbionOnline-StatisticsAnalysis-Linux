using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Crafting;

public sealed class CurrentBlackMarketHistoryPoint
{
    public DateTime Date { get; set; }
    public int ItemCount { get; set; }
    public long AveragePrice { get; set; }
    public bool IsEstimatedPrice { get; set; }
    public DateTime LastUpdatedUtc { get; set; }
}

public sealed class CurrentBlackMarketHistoryEntry
{
    public string ItemUniqueName { get; set; } = string.Empty;
    public int ItemIndex { get; set; }
    public int Tier { get; set; }
    public int EnchantmentLevel { get; set; }
    public int QualityLevel { get; set; }
    public ulong CurrentBuyPrice { get; set; }
    public DateTime CurrentBuyPriceDateUtc { get; set; }
    public DateTime LastUpdatedUtc { get; set; }
    public List<CurrentBlackMarketHistoryPoint> Points { get; set; } = [];

    [JsonIgnore]
    public long LatestAveragePrice => Points
        .OrderByDescending(x => x.Date)
        .FirstOrDefault()?.AveragePrice ?? 0;

    public int GetSoldLast30Days(DateTime utcNow) =>
        GetSoldItems(NormalizeUtc(utcNow).Date.AddDays(-29));

    public int GetSoldLast365Days(DateTime utcNow) =>
        GetSoldItems(NormalizeUtc(utcNow).Date.AddDays(-364));

    private int GetSoldItems(DateTime fromDate) =>
        Points.Where(x => x.Date.Date >= fromDate.Date).Sum(x => x.ItemCount);

    internal static DateTime NormalizeUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
}

public sealed record CurrentBlackMarketAverageStatsRequestContext(
    int RequestId,
    string ItemUniqueName,
    int ItemIndex,
    int QualityLevel,
    int TimeRange,
    bool IsBlackMarketOrUnknown,
    DateTime RequestedUtc);

public sealed record CurrentBlackMarketBuyOrderObservation(
    string ItemTypeId,
    int QualityLevel,
    long UnitPriceSilverInternal);

public sealed record CurrentBlackMarketChartProjection(
    DateTime FromDateUtc,
    int ChartDays,
    IReadOnlyList<int> ItemCounts,
    IReadOnlyList<(int DayIndex, double AveragePrice)> AveragePricePoints,
    double AverageItemsPerDay);

public sealed record CurrentBlackMarketFilterCriteria(
    string? SearchText = null,
    string? ShopCategory = null,
    string? ShopSubCategory1 = null,
    string? ShopSubCategory2 = null,
    string? ShopSubCategory3 = null,
    int? Tier = null,
    int? EnchantmentLevel = null,
    int QualityLevel = -1);

public sealed record CurrentBlackMarketItemRowDescriptor(
    string ItemUniqueName,
    string LocalizedNameAndEnglish,
    string? ShopCategory,
    string? ShopSubCategory1,
    string? ShopSubCategory2,
    string? ShopSubCategory3,
    int Tier,
    int EnchantmentLevel,
    int QualityLevel);

public static class CurrentBlackMarketAverageStatsParser
{
    public const long InternalPriceFactor = 10_000L;

    public static (int RequestId, int ItemIndex, int QualityLevel, int TimeRange) ParseRequest(
        IReadOnlyDictionary<byte, object>? parameters)
    {
        if (parameters is null)
        {
            return (0, 0, 0, 0);
        }

        var itemIndex = parameters.TryGetValue(1, out var idx) ? ToInt(idx) : 0;
        var qualityLevel = parameters.TryGetValue(2, out var quality) ? ToInt(quality) : 0;
        var timeRange = parameters.TryGetValue(3, out var range) ? ToInt(range) : 0;
        var requestId = parameters.TryGetValue(255, out var reqId) ? ToInt(reqId) : 0;
        return (requestId, itemIndex, qualityLevel, timeRange);
    }

    public static (int RequestId, IReadOnlyList<CurrentBlackMarketHistoryPoint> Points) ParseResponse(
        IReadOnlyDictionary<byte, object>? parameters,
        DateTime utcNow)
    {
        if (parameters is null)
        {
            return (0, []);
        }

        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        var requestId = parameters.TryGetValue(255, out var reqId) ? ToInt(reqId) : 0;
        var counts = parameters.TryGetValue(0, out var countValues)
            ? ConvertCounts(countValues)
            : [];
        var silverTotals = parameters.TryGetValue(1, out var priceValues)
            ? ConvertLongValues(priceValues)
            : [];
        var timestamps = parameters.TryGetValue(2, out var timestampValues)
            ? ConvertLongValues(timestampValues)
            : [];

        var count = Math.Min(counts.Count, Math.Min(silverTotals.Count, timestamps.Count));
        if (count <= 0)
        {
            return (requestId, []);
        }

        var result = new List<CurrentBlackMarketHistoryPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var timestamp = ConvertTimestamp(timestamps[i]);
            if (timestamp == DateTime.MinValue)
            {
                continue;
            }

            result.Add(new CurrentBlackMarketHistoryPoint
            {
                Date = timestamp.Date,
                ItemCount = Math.Max(0, counts[i]),
                AveragePrice = ConvertSilverTotalToUnitAveragePrice(silverTotals[i], counts[i]),
                IsEstimatedPrice = false,
                LastUpdatedUtc = normalizedNow
            });
        }

        return (requestId, result);
    }

    public static long ConvertSilverTotalToUnitAveragePrice(long totalPriceInternal, int itemCount)
    {
        if (totalPriceInternal <= 0 || itemCount <= 0)
        {
            return 0;
        }

        var averagePrice = (decimal)totalPriceInternal / InternalPriceFactor / itemCount;
        return Math.Max(0, (long)Math.Round(averagePrice, MidpointRounding.AwayFromZero));
    }

    public static long ConvertInternalEstimatedPriceToSilver(long estimatedPriceInternal)
    {
        if (estimatedPriceInternal <= 0)
        {
            return 0;
        }

        return Math.Max(0, (long)Math.Round(
            (decimal)estimatedPriceInternal / InternalPriceFactor,
            MidpointRounding.AwayFromZero));
    }

    private static IReadOnlyList<int> ConvertCounts(object? value)
    {
        if (value is byte[] bytes)
        {
            return bytes.Select(static x => (int)x).ToList();
        }

        return ConvertLongValues(value)
            .Select(static x => x > int.MaxValue ? int.MaxValue : (int)Math.Max(0, x))
            .ToList();
    }

    private static IReadOnlyList<long> ConvertLongValues(object? value)
    {
        if (value is null)
        {
            return [];
        }

        if (value is string || value is not IEnumerable enumerable)
        {
            var single = ToNullableLong(value);
            return single.HasValue ? [single.Value] : [];
        }

        var result = new List<long>();
        foreach (var item in enumerable)
        {
            var longValue = ToNullableLong(item);
            if (longValue.HasValue)
            {
                result.Add(longValue.Value);
            }
        }

        return result;
    }

    private static DateTime ConvertTimestamp(long ticks)
    {
        if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
        {
            return DateTime.MinValue;
        }

        try
        {
            return new DateTime(ticks, DateTimeKind.Utc);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static int ToInt(object? value)
    {
        var parsed = ToNullableLong(value);
        if (!parsed.HasValue)
        {
            return 0;
        }

        if (parsed.Value > int.MaxValue) return int.MaxValue;
        if (parsed.Value < int.MinValue) return int.MinValue;
        return (int)parsed.Value;
    }

    private static long? ToNullableLong(object? value)
    {
        return value switch
        {
            null => null,
            byte b => b,
            sbyte sb => sb,
            short s => s,
            ushort us => us,
            int i => i,
            uint ui => ui,
            long l => l,
            ulong ul when ul <= long.MaxValue => (long)ul,
            string str when long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }
}

public sealed class CurrentBlackMarketHistoryService
{
    public const int HistoryRetentionDays = 365;
    public const int SevenDaysTimeRange = 1;
    public const int FourWeeksTimeRange = 2;
    public const int SevenDaysWindowDays = 7;
    public const int FourWeeksWindowDays = 28;

    private const int MaxPendingRequestContexts = 256;
    private readonly object _lock = new();
    private readonly Dictionary<(string ItemUniqueName, int QualityLevel), CurrentBlackMarketHistoryEntry> _history = new();
    private readonly ConcurrentDictionary<int, CurrentBlackMarketAverageStatsRequestContext> _requestContexts = new();

    public static int GetGameHistoryWindowDays(int timeRange) => timeRange switch
    {
        SevenDaysTimeRange => SevenDaysWindowDays,
        FourWeeksTimeRange => FourWeeksWindowDays,
        _ => 0
    };

    public bool CacheAverageStatsRequest(CurrentBlackMarketAverageStatsRequestContext? context)
    {
        if (context is null
            || context.RequestId <= 0
            || string.IsNullOrWhiteSpace(context.ItemUniqueName)
            || GetGameHistoryWindowDays(context.TimeRange) <= 0)
        {
            return false;
        }

        if (_requestContexts.Count >= MaxPendingRequestContexts
            && !_requestContexts.ContainsKey(context.RequestId))
        {
            var oldestKeys = _requestContexts.Keys
                .OrderBy(id => id)
                .Take(MaxPendingRequestContexts / 2)
                .ToArray();
            foreach (var key in oldestKeys)
            {
                _requestContexts.TryRemove(key, out _);
            }
        }

        _requestContexts[context.RequestId] = context;
        return true;
    }

    public IReadOnlyList<CurrentBlackMarketHistoryEntry> RecordCurrentBuyOrders(
        IEnumerable<CurrentBlackMarketBuyOrderObservation>? auctionOrders,
        bool isBlackMarketLocation,
        Func<string, (int ItemIndex, int Tier, int EnchantmentLevel)> itemMetadataLookup,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(itemMetadataLookup);
        if (!isBlackMarketLocation || auctionOrders is null)
        {
            return [];
        }

        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        var buyPrices = auctionOrders
            .Where(x => !string.IsNullOrWhiteSpace(x?.ItemTypeId) && x.QualityLevel > 0)
            .GroupBy(x => (x.ItemTypeId, x.QualityLevel))
            .Select(g => new
            {
                Key = g.Key,
                BuyPrice = g.Max(order =>
                {
                    var silver = order.UnitPriceSilverInternal / CurrentBlackMarketAverageStatsParser.InternalPriceFactor;
                    return silver > 0 ? (ulong)silver : 0UL;
                })
            })
            .Where(x => x.BuyPrice > 0)
            .ToList();

        if (buyPrices.Count == 0)
        {
            return [];
        }

        var changed = new List<CurrentBlackMarketHistoryEntry>(buyPrices.Count);
        lock (_lock)
        {
            foreach (var item in buyPrices)
            {
                if (!_history.TryGetValue(item.Key, out var entry))
                {
                    var meta = itemMetadataLookup(item.Key.ItemTypeId);
                    entry = CreateEntry(
                        item.Key.ItemTypeId,
                        meta.ItemIndex,
                        meta.Tier,
                        meta.EnchantmentLevel,
                        item.Key.QualityLevel);
                    _history[item.Key] = entry;
                }

                entry.CurrentBuyPrice = item.BuyPrice;
                entry.CurrentBuyPriceDateUtc = normalizedNow;
                entry.LastUpdatedUtc = normalizedNow;
                changed.Add(CloneAndTrim(entry, normalizedNow));
            }
        }

        return changed;
    }

    public CurrentBlackMarketHistoryEntry? RecordEstimatedDailyPrice(
        string itemUniqueName,
        int itemIndex,
        int tier,
        int enchantmentLevel,
        int qualityLevel,
        long estimatedPriceInternal,
        DateTime observedUtc,
        bool isEligible)
    {
        if (!isEligible
            || string.IsNullOrWhiteSpace(itemUniqueName)
            || estimatedPriceInternal <= 0
            || qualityLevel is < 1 or > 5)
        {
            return null;
        }

        var estimatedPrice = CurrentBlackMarketAverageStatsParser.ConvertInternalEstimatedPriceToSilver(estimatedPriceInternal);
        if (estimatedPrice <= 0)
        {
            return null;
        }

        var normalizedObservedUtc = CurrentBlackMarketHistoryEntry.NormalizeUtc(observedUtc);
        lock (_lock)
        {
            var key = (itemUniqueName, qualityLevel);
            if (!_history.TryGetValue(key, out var entry))
            {
                entry = CreateEntry(itemUniqueName, itemIndex, tier, enchantmentLevel, qualityLevel);
                _history[key] = entry;
            }

            var date = normalizedObservedUtc.Date;
            var dailyPoint = entry.Points.FirstOrDefault(x => x.Date.Date == date);
            if (dailyPoint is { IsEstimatedPrice: false, AveragePrice: > 0 })
            {
                return null;
            }

            if (dailyPoint is null)
            {
                dailyPoint = new CurrentBlackMarketHistoryPoint
                {
                    Date = date,
                    ItemCount = 0
                };
                entry.Points.Add(dailyPoint);
            }
            else if (dailyPoint.LastUpdatedUtc > normalizedObservedUtc)
            {
                return null;
            }

            dailyPoint.AveragePrice = estimatedPrice;
            dailyPoint.IsEstimatedPrice = true;
            dailyPoint.LastUpdatedUtc = normalizedObservedUtc;
            entry.LastUpdatedUtc = normalizedObservedUtc;
            TrimHistory(entry, normalizedObservedUtc);
            return CloneAndTrim(entry, normalizedObservedUtc);
        }
    }

    public CurrentBlackMarketHistoryEntry? RecordAverageStatsResponse(
        int requestId,
        IReadOnlyList<CurrentBlackMarketHistoryPoint>? points,
        Func<string, (int Tier, int EnchantmentLevel)> itemTierLookup,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(itemTierLookup);
        if (!_requestContexts.TryRemove(requestId, out var context))
        {
            return null;
        }

        if (!context.IsBlackMarketOrUnknown)
        {
            return null;
        }

        var windowDays = GetGameHistoryWindowDays(context.TimeRange);
        if (windowDays <= 0)
        {
            return null;
        }

        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        lock (_lock)
        {
            var key = (context.ItemUniqueName, context.QualityLevel);
            if (!_history.TryGetValue(key, out var entry))
            {
                var (tier, enchantment) = itemTierLookup(context.ItemUniqueName);
                entry = CreateEntry(
                    context.ItemUniqueName,
                    context.ItemIndex,
                    tier,
                    enchantment,
                    context.QualityLevel);
                _history[key] = entry;
            }

            ReplaceGameHistoryWindow(entry, points ?? [], windowDays, normalizedNow);
            return CloneAndTrim(entry, normalizedNow);
        }
    }

    public CurrentBlackMarketHistoryEntry? GetEntry(
        string itemUniqueName,
        int qualityLevel,
        DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(itemUniqueName))
        {
            return null;
        }

        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        lock (_lock)
        {
            return _history.TryGetValue((itemUniqueName, qualityLevel), out var entry)
                ? CloneAndTrim(entry, normalizedNow)
                : null;
        }
    }

    public void LoadEntries(
        IEnumerable<CurrentBlackMarketHistoryEntry>? entries,
        DateTime utcNow)
    {
        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        lock (_lock)
        {
            _history.Clear();
            foreach (var entry in entries ?? [])
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.ItemUniqueName))
                {
                    continue;
                }

                var cloned = CloneAndTrim(entry, normalizedNow);
                _history[(cloned.ItemUniqueName, cloned.QualityLevel)] = cloned;
            }
        }
    }

    public IReadOnlyList<CurrentBlackMarketHistoryEntry> ExportPersistableEntries(
        Func<string, bool> isItemEligible,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(isItemEligible);
        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        lock (_lock)
        {
            return _history.Values
                .Where(x => isItemEligible(x.ItemUniqueName))
                .Select(x => CloneAndTrim(x, normalizedNow))
                .OrderBy(x => x.ItemUniqueName, StringComparer.Ordinal)
                .ThenBy(x => x.QualityLevel)
                .ToList();
        }
    }

    public static CurrentBlackMarketChartProjection ProjectChart(
        CurrentBlackMarketHistoryEntry? entry,
        int selectedChartDays,
        DateTime utcNow)
    {
        var normalizedNow = CurrentBlackMarketHistoryEntry.NormalizeUtc(utcNow);
        var chartDays = Math.Min(HistoryRetentionDays, Math.Max(1, selectedChartDays));
        var fromDate = normalizedNow.Date.AddDays(-(chartDays - 1));

        var itemCounts = new int[chartDays];
        var priceTotals = new decimal[chartDays];
        var priceWeights = new int[chartDays];
        var totalItemCount = 0;

        foreach (var point in entry?.Points ?? [])
        {
            var index = (int)(point.Date.Date - fromDate).TotalDays;
            if (index < 0 || index >= chartDays)
            {
                continue;
            }

            var itemCount = Math.Max(0, point.ItemCount);
            itemCounts[index] += itemCount;
            totalItemCount += itemCount;

            if (point.AveragePrice > 0)
            {
                var weight = Math.Max(1, itemCount);
                priceTotals[index] += point.AveragePrice * (decimal)weight;
                priceWeights[index] += weight;
            }
        }

        var pricePoints = new List<(int DayIndex, double AveragePrice)>(chartDays);
        for (var index = 0; index < chartDays; index++)
        {
            if (priceWeights[index] <= 0)
            {
                continue;
            }

            pricePoints.Add((index, (double)(priceTotals[index] / priceWeights[index])));
        }

        var avgPerDay = chartDays > 0 ? (double)totalItemCount / chartDays : 0d;
        return new CurrentBlackMarketChartProjection(
            fromDate,
            chartDays,
            itemCounts,
            pricePoints,
            avgPerDay);
    }

    public static bool MatchesFilter(
        CurrentBlackMarketItemRowDescriptor row,
        CurrentBlackMarketFilterCriteria filter)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(filter);

        var search = filter.SearchText?.Trim() ?? string.Empty;
        var nameMatch = string.IsNullOrWhiteSpace(search)
                        || row.LocalizedNameAndEnglish.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || row.ItemUniqueName.Contains(search, StringComparison.OrdinalIgnoreCase);
        var categoryMatch = string.IsNullOrWhiteSpace(filter.ShopCategory)
                            || string.Equals(row.ShopCategory, filter.ShopCategory, StringComparison.Ordinal);
        var sub1Match = string.IsNullOrWhiteSpace(filter.ShopSubCategory1)
                        || string.Equals(row.ShopSubCategory1, filter.ShopSubCategory1, StringComparison.Ordinal);
        var sub2Match = string.IsNullOrWhiteSpace(filter.ShopSubCategory2)
                        || string.Equals(row.ShopSubCategory2, filter.ShopSubCategory2, StringComparison.Ordinal);
        var sub3Match = string.IsNullOrWhiteSpace(filter.ShopSubCategory3)
                        || string.Equals(row.ShopSubCategory3, filter.ShopSubCategory3, StringComparison.Ordinal);
        var tierMatch = !filter.Tier.HasValue || filter.Tier.Value <= 0 || row.Tier == filter.Tier.Value;
        var levelMatch = !filter.EnchantmentLevel.HasValue || filter.EnchantmentLevel.Value < 0 || row.EnchantmentLevel == filter.EnchantmentLevel.Value;
        var qualityMatch = filter.QualityLevel <= 0 || row.QualityLevel == filter.QualityLevel;

        return nameMatch && categoryMatch && sub1Match && sub2Match && sub3Match && tierMatch && levelMatch && qualityMatch;
    }

    private static CurrentBlackMarketHistoryEntry CreateEntry(
        string itemUniqueName,
        int itemIndex,
        int tier,
        int enchantmentLevel,
        int qualityLevel)
    {
        return new CurrentBlackMarketHistoryEntry
        {
            ItemUniqueName = itemUniqueName,
            ItemIndex = itemIndex,
            Tier = tier,
            EnchantmentLevel = enchantmentLevel,
            QualityLevel = qualityLevel
        };
    }

    private static void ReplaceGameHistoryWindow(
        CurrentBlackMarketHistoryEntry entry,
        IReadOnlyList<CurrentBlackMarketHistoryPoint> points,
        int windowDays,
        DateTime nowUtc)
    {
        var fromDate = nowUtc.Date.AddDays(-(windowDays - 1));
        var estimatedPointsByDate = entry.Points
            .Where(x => x.Date.Date >= fromDate && x.IsEstimatedPrice && x.AveragePrice > 0)
            .GroupBy(x => x.Date.Date)
            .ToDictionary(x => x.Key, x => x.OrderByDescending(point => point.LastUpdatedUtc).First());

        var normalizedPoints = points
            .Where(x => x.Date.Date >= fromDate)
            .GroupBy(x => x.Date.Date)
            .Select(x => CreateDailyHistoryPoint(x.Key, x, nowUtc))
            .ToList();

        foreach (var point in normalizedPoints.Where(x => x.AveragePrice <= 0))
        {
            if (!estimatedPointsByDate.TryGetValue(point.Date.Date, out var estimatedPoint))
            {
                continue;
            }

            point.AveragePrice = estimatedPoint.AveragePrice;
            point.IsEstimatedPrice = true;
        }

        var normalizedDates = normalizedPoints
            .Select(x => x.Date.Date)
            .ToHashSet();
        var estimatedFallbackPoints = estimatedPointsByDate
            .Where(x => !normalizedDates.Contains(x.Key))
            .Select(x => x.Value);

        entry.Points = entry.Points
            .Where(x => x.Date.Date < fromDate)
            .Concat(normalizedPoints)
            .Concat(estimatedFallbackPoints)
            .OrderBy(x => x.Date)
            .ToList();

        entry.LastUpdatedUtc = nowUtc;
        TrimHistory(entry, nowUtc);
    }

    private static CurrentBlackMarketHistoryPoint CreateDailyHistoryPoint(
        DateTime date,
        IEnumerable<CurrentBlackMarketHistoryPoint> points,
        DateTime lastUpdatedUtc)
    {
        var dailyPoints = points
            .Select(x => (ItemCount: Math.Max(0, x.ItemCount), AveragePrice: Math.Max(0L, x.AveragePrice)))
            .ToList();
        var itemCount = dailyPoints.Sum(x => x.ItemCount);
        var averagePrice = CalculateWeightedAveragePrice(dailyPoints);

        return new CurrentBlackMarketHistoryPoint
        {
            Date = date.Date,
            ItemCount = itemCount,
            AveragePrice = averagePrice,
            IsEstimatedPrice = false,
            LastUpdatedUtc = lastUpdatedUtc
        };
    }

    private static long CalculateWeightedAveragePrice(
        IEnumerable<(int ItemCount, long AveragePrice)> points)
    {
        decimal totalPrice = 0m;
        var totalItems = 0;

        foreach (var point in points)
        {
            if (point.ItemCount <= 0 || point.AveragePrice <= 0)
            {
                continue;
            }

            totalItems += point.ItemCount;
            totalPrice += point.AveragePrice * (decimal)point.ItemCount;
        }

        return totalItems > 0 ? (long)Math.Round(totalPrice / totalItems) : 0;
    }

    internal static CurrentBlackMarketHistoryEntry CloneAndTrim(
        CurrentBlackMarketHistoryEntry source,
        DateTime nowUtc)
    {
        var clone = new CurrentBlackMarketHistoryEntry
        {
            ItemUniqueName = source.ItemUniqueName,
            ItemIndex = source.ItemIndex,
            Tier = source.Tier,
            EnchantmentLevel = source.EnchantmentLevel,
            QualityLevel = source.QualityLevel,
            CurrentBuyPrice = source.CurrentBuyPrice,
            CurrentBuyPriceDateUtc = source.CurrentBuyPriceDateUtc,
            LastUpdatedUtc = source.LastUpdatedUtc,
            Points = source.Points
                .Select(x => new CurrentBlackMarketHistoryPoint
                {
                    Date = x.Date,
                    ItemCount = x.ItemCount,
                    AveragePrice = x.AveragePrice,
                    IsEstimatedPrice = x.IsEstimatedPrice,
                    LastUpdatedUtc = x.LastUpdatedUtc
                })
                .ToList()
        };

        TrimHistory(clone, nowUtc);
        return clone;
    }

    private static void TrimHistory(CurrentBlackMarketHistoryEntry entry, DateTime nowUtc)
    {
        var minDate = nowUtc.Date.AddDays(-(HistoryRetentionDays - 1));
        entry.Points = entry.Points
            .Where(x => x.Date.Date >= minDate)
            .GroupBy(x => x.Date.Date)
            .Select(x => x.OrderByDescending(p => p.LastUpdatedUtc).First())
            .OrderBy(x => x.Date)
            .ToList();
    }
}

public sealed class CurrentBlackMarketHistoryStore
{
    public const string DefaultFileName = "BlackMarketHistory.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;

    public CurrentBlackMarketHistoryStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public string FilePath => _filePath;

    public async Task<IReadOnlyList<CurrentBlackMarketHistoryEntry>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        try
        {
            await using var stream = new FileStream(
                _filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65_536,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<List<CurrentBlackMarketHistoryEntry>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false)
                ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public async Task SaveAsync(
        IReadOnlyList<CurrentBlackMarketHistoryEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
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
                65_536,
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
                        entries,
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

public sealed class CurrentBlackMarketHistorySessionHost
{
    private readonly CurrentBlackMarketHistoryStore _store;
    private readonly CurrentBlackMarketHistoryService _service;
    private readonly Func<string, bool> _isItemEligible;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _quiesced;
    private bool _stopped;

    public CurrentBlackMarketHistorySessionHost(
        CurrentBlackMarketHistoryStore store,
        CurrentBlackMarketHistoryService service,
        Func<string, bool> isItemEligible)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _isItemEligible = isItemEligible ?? throw new ArgumentNullException(nameof(isItemEligible));
    }

    public CurrentBlackMarketHistoryService Service => _service;

    public async Task LoadAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopped)
            {
                return;
            }

            var entries = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            _service.LoadEntries(entries, utcNow);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> SaveAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopped)
            {
                return false;
            }

            var entries = _service.ExportPersistableEntries(_isItemEligible, utcNow);
            await _store.SaveAsync(entries, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task QuiesceAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _quiesced = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> StopAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopped)
            {
                return true;
            }

            _quiesced = true;
            var entries = _service.ExportPersistableEntries(_isItemEligible, utcNow);
            await _store.SaveAsync(entries, cancellationToken).ConfigureAwait(false);
            _stopped = true;
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool IsQuiesced => _quiesced;
    public bool IsStopped => _stopped;
}
