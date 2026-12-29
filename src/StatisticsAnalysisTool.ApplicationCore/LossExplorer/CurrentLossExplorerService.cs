using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.LossExplorer;

public interface ICurrentLossExplorerDataSource
{
    Task<IReadOnlyList<CurrentLossExplorerEvent>?> GetEventsPageAsync(
        int limit,
        int offset,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CurrentLossExplorerMarketPrice>?> GetPricesAsync(
        IReadOnlyCollection<string> itemUniqueNames,
        CancellationToken cancellationToken);
}

public static class CurrentLossExplorerApiParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string BuildEventsPageUrl(
        string gameInfoBaseUrl,
        int limit,
        int offset)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameInfoBaseUrl);
        return $"{gameInfoBaseUrl.TrimEnd('/')}/api/gameinfo/events?limit={limit}&offset={offset}&sort=recent";
    }

    public static string BuildPricesUrl(
        string albionDataProjectBaseUrl,
        IReadOnlyCollection<string> itemUniqueNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(albionDataProjectBaseUrl);
        var itemList = string.Join(",", itemUniqueNames.Select(Uri.EscapeDataString));
        return $"{albionDataProjectBaseUrl.TrimEnd('/')}/stats/prices/{itemList}.json?qualities=1,2,3,4,5";
    }

    public static IReadOnlyList<CurrentLossExplorerEvent> ParseEventsJson(string json)
    {
        var responses = JsonSerializer.Deserialize<List<LossEventResponse>>(json, JsonOptions);
        return MapResponses(responses);
    }

    public static async Task<IReadOnlyList<CurrentLossExplorerEvent>> ParseEventsJsonAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        var responses = await JsonSerializer.DeserializeAsync<List<LossEventResponse>>(
            stream,
            JsonOptions,
            cancellationToken).ConfigureAwait(false);
        return MapResponses(responses);
    }

    private static IReadOnlyList<CurrentLossExplorerEvent> MapResponses(List<LossEventResponse>? responses)
    {
        if (responses is null)
        {
            return [];
        }

        return responses
            .Where(x => x is not null)
            .Select(MapEvent)
            .ToList();
    }

    public static int NormalizeQualityLevel(int qualityLevel)
    {
        return qualityLevel is >= 1 and <= 5 ? qualityLevel : 1;
    }

    private static CurrentLossExplorerEvent MapEvent(LossEventResponse response)
    {
        var equipment = response.Victim?.Equipment?
            .Values
            .Where(IsValidItem)
            .Select(MapItem)
            .ToList() ?? [];

        var inventory = response.Victim?.Inventory?
            .Where(IsValidItem)
            .Select(MapItem)
            .ToList() ?? [];

        return new CurrentLossExplorerEvent
        {
            EventId = response.EventId,
            TimeStampUtc = response.TimeStamp.Kind switch
            {
                DateTimeKind.Utc => response.TimeStamp,
                DateTimeKind.Local => response.TimeStamp.ToUniversalTime(),
                _ => DateTime.SpecifyKind(response.TimeStamp, DateTimeKind.Utc)
            },
            EquipmentItems = equipment,
            InventoryItems = inventory
        };
    }

    private static bool IsValidItem(LossItemResponse? item)
    {
        return item is not null
               && !string.IsNullOrWhiteSpace(item.Type)
               && item.Count > 0;
    }

    private static CurrentLossExplorerEventItem MapItem(LossItemResponse item)
    {
        return new CurrentLossExplorerEventItem
        {
            ItemUniqueName = item.Type,
            Count = item.Count,
            QualityLevel = NormalizeQualityLevel(item.Quality)
        };
    }

    private sealed class LossEventResponse
    {
        public long EventId { get; set; }
        public DateTime TimeStamp { get; set; }
        public LossVictimResponse? Victim { get; set; }
    }

    private sealed class LossVictimResponse
    {
        public Dictionary<string, LossItemResponse>? Equipment { get; set; }
        public List<LossItemResponse>? Inventory { get; set; }
    }

    private sealed class LossItemResponse
    {
        public string Type { get; set; } = string.Empty;
        public int Count { get; set; }
        public int Quality { get; set; }
    }
}

public sealed class CurrentLossExplorerService
{
    public const string CacheFileName = "LossExplorer.json";
    public const int EventPageSize = 51;
    public const int MaximumEventOffset = 1000;
    public const int ConsecutiveKnownPageLimit = 2;
    public const int PriceRequestMaximumLength = 3000;
    public static readonly TimeSpan PriceRefreshInterval = TimeSpan.FromDays(1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ICurrentLossExplorerDataSource _dataSource;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeZoneInfo _localTimeZone;

    public CurrentLossExplorerService(
        ICurrentLossExplorerDataSource dataSource,
        Func<DateTime>? utcNow = null,
        TimeZoneInfo? localTimeZone = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _localTimeZone = localTimeZone ?? TimeZoneInfo.Local;
    }

    public async Task<CurrentLossExplorerCache> LoadCacheAsync(
        string cacheFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheFilePath);
        CurrentLossExplorerCache? loaded = null;
        var loadFailed = false;
        if (File.Exists(cacheFilePath))
        {
            try
            {
                await using var stream = File.OpenRead(cacheFilePath);
                loaded = await JsonSerializer.DeserializeAsync<CurrentLossExplorerCache>(
                        stream,
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                loaded = null;
                loadFailed = true;
            }
        }

        var cache = CurrentLossExplorerHistoryController.PrepareCache(
            loaded,
            _utcNow(),
            _localTimeZone);
        if (!loadFailed)
        {
            await SaveCacheAsync(cache, cacheFilePath, cancellationToken)
                .ConfigureAwait(false);
        }

        return cache;
    }

    public async Task<CurrentLossExplorerCache> UpdateAsync(
        CurrentLossExplorerCache? cache,
        string cacheFilePath,
        Action<int>? eventPageLoaded = null,
        Action<int, int>? priceBatchLoaded = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheFilePath);
        var prepareUtc = _utcNow();
        var preparedEarliestDay = CurrentLossExplorerHistoryController.GetEarliestRetainedDay(
            prepareUtc,
            _localTimeZone);
        cache = CurrentLossExplorerHistoryController.PrepareCache(
            cache,
            prepareUtc,
            _localTimeZone);

        var newEvents = await LoadNewEventsAsync(
                cache,
                eventPageLoaded,
                cancellationToken)
            .ConfigureAwait(false);
        var syncUtc = _utcNow();
        var syncEarliestDay = CurrentLossExplorerHistoryController.GetEarliestRetainedDay(
            syncUtc,
            _localTimeZone);
        if (newEvents.Count > 0 || syncEarliestDay != preparedEarliestDay)
        {
            CurrentLossExplorerHistoryController.ApplyEvents(
                cache,
                newEvents,
                syncUtc,
                _localTimeZone);
        }

        cache.LastSuccessfulSyncUtc = syncUtc;
        await SaveCacheAsync(cache, cacheFilePath, cancellationToken)
            .ConfigureAwait(false);

        await LoadMissingPricesAsync(
                cache,
                cacheFilePath,
                priceBatchLoaded,
                cancellationToken)
            .ConfigureAwait(false);

        return cache;
    }

    public static ulong GetMedianMarketValue(
        IEnumerable<CurrentLossExplorerMarketPrice> prices)
    {
        var list = prices.ToList();
        var sellPrices = list
            .Where(x => x.SellPriceMin > 0)
            .Select(x => x.SellPriceMin)
            .OrderBy(x => x)
            .ToList();
        if (sellPrices.Count > 0)
        {
            return Median(sellPrices);
        }

        var buyPrices = list
            .Where(x => x.BuyPriceMax > 0)
            .Select(x => x.BuyPriceMax)
            .OrderBy(x => x)
            .ToList();
        return buyPrices.Count > 0 ? Median(buyPrices) : 0;
    }

    public static List<List<string>> CreatePriceBatches(
        IEnumerable<string> itemUniqueNames,
        int maximumLength = PriceRequestMaximumLength)
    {
        var batches = new List<List<string>>();
        var currentBatch = new List<string>();
        var currentLength = 0;

        foreach (var itemUniqueName in itemUniqueNames)
        {
            var encodedLength = Uri.EscapeDataString(itemUniqueName).Length
                                + (currentBatch.Count > 0 ? 1 : 0);
            if (currentBatch.Count > 0 && currentLength + encodedLength > maximumLength)
            {
                batches.Add(currentBatch);
                currentBatch = [];
                currentLength = 0;
                encodedLength = Uri.EscapeDataString(itemUniqueName).Length;
            }

            currentBatch.Add(itemUniqueName);
            currentLength += encodedLength;
        }

        if (currentBatch.Count > 0)
        {
            batches.Add(currentBatch);
        }

        return batches;
    }

    private async Task<IReadOnlyList<CurrentLossExplorerEvent>> LoadNewEventsAsync(
        CurrentLossExplorerCache cache,
        Action<int>? eventPageLoaded,
        CancellationToken cancellationToken)
    {
        var knownEventIds = cache.RecentProcessedEvents
            .Select(x => x.EventId)
            .ToHashSet();
        var newEventIds = new HashSet<long>();
        var newEvents = new List<CurrentLossExplorerEvent>();
        var earliestRetainedDay = CurrentLossExplorerHistoryController.GetEarliestRetainedDay(
            _utcNow(),
            _localTimeZone);
        var consecutiveKnownPages = 0;
        var loadedPageCount = 0;
        var offset = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var requestOffset = Math.Min(offset, MaximumEventOffset);
            var isLastAvailableApiPage = offset >= MaximumEventOffset;
            var events = await _dataSource.GetEventsPageAsync(
                    EventPageSize,
                    requestOffset,
                    cancellationToken)
                .ConfigureAwait(false);
            if (events is null)
            {
                throw new InvalidOperationException(
                    "Albion Online kill events could not be loaded.");
            }

            loadedPageCount++;
            eventPageLoaded?.Invoke(loadedPageCount);
            if (events.Count == 0)
            {
                break;
            }

            var pageContainsNewEvents = false;
            var reachedRetentionBoundary = false;
            foreach (var lossEvent in events)
            {
                var eventDay = CurrentLossExplorerHistoryController.ToLocalDay(
                    lossEvent.TimeStampUtc,
                    _localTimeZone);
                if (eventDay < earliestRetainedDay)
                {
                    reachedRetentionBoundary = true;
                    continue;
                }

                if (knownEventIds.Contains(lossEvent.EventId)
                    || !newEventIds.Add(lossEvent.EventId))
                {
                    continue;
                }

                pageContainsNewEvents = true;
                newEvents.Add(lossEvent);
            }

            consecutiveKnownPages = pageContainsNewEvents
                ? 0
                : consecutiveKnownPages + 1;
            offset = requestOffset + events.Count;

            if (reachedRetentionBoundary
                || events.Count < EventPageSize
                || consecutiveKnownPages >= ConsecutiveKnownPageLimit
                || isLastAvailableApiPage)
            {
                break;
            }
        }

        return newEvents;
    }

    private async Task LoadMissingPricesAsync(
        CurrentLossExplorerCache cache,
        string cacheFilePath,
        Action<int, int>? priceBatchLoaded,
        CancellationToken cancellationToken)
    {
        var utcNow = _utcNow();
        var refreshAllPrices = cache.LastPriceSyncUtc < utcNow.Subtract(PriceRefreshInterval);
        if (refreshAllPrices)
        {
            cache.Items.ForEach(x => x.HasPrice = false);
        }

        var itemsByUniqueName = new Dictionary<string, List<CurrentLossExplorerCachedItem>>(
            StringComparer.Ordinal);
        var missingItemNames = new List<string>();
        foreach (var item in cache.Items)
        {
            if (item.HasPrice)
            {
                continue;
            }

            if (!itemsByUniqueName.TryGetValue(item.ItemUniqueName, out var bucket))
            {
                bucket = [];
                itemsByUniqueName[item.ItemUniqueName] = bucket;
                missingItemNames.Add(item.ItemUniqueName);
            }

            bucket.Add(item);
        }

        missingItemNames.Sort(StringComparer.Ordinal);

        var batches = CreatePriceBatches(missingItemNames);
        for (var i = 0; i < batches.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = batches[i];
            var prices = await _dataSource.GetPricesAsync(batch, cancellationToken)
                .ConfigureAwait(false);
            if (prices is null)
            {
                throw new InvalidOperationException(
                    "Albion Data Project prices could not be loaded.");
            }

            ApplyPrices(itemsByUniqueName, batch, prices);
            priceBatchLoaded?.Invoke(i + 1, batches.Count);
            await SaveCacheAsync(cache, cacheFilePath, cancellationToken)
                .ConfigureAwait(false);
        }

        if (refreshAllPrices)
        {
            cache.LastPriceSyncUtc = utcNow;
            await SaveCacheAsync(cache, cacheFilePath, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static void ApplyPrices(
        IReadOnlyDictionary<string, List<CurrentLossExplorerCachedItem>> itemsByUniqueName,
        IReadOnlyList<string> requestedItemNames,
        IReadOnlyList<CurrentLossExplorerMarketPrice> prices)
    {
        var pricesByKey = new Dictionary<string, List<CurrentLossExplorerMarketPrice>>(
            StringComparer.Ordinal);
        for (var i = 0; i < prices.Count; i++)
        {
            var price = prices[i];
            if (price is null || string.IsNullOrWhiteSpace(price.ItemTypeId))
            {
                continue;
            }

            var key = CurrentLossExplorerHistoryController.CreateItemKey(
                price.ItemTypeId,
                price.QualityLevel);
            if (!pricesByKey.TryGetValue(key, out var priceList))
            {
                priceList = [];
                pricesByKey[key] = priceList;
            }

            priceList.Add(price);
        }

        for (var i = 0; i < requestedItemNames.Count; i++)
        {
            if (!itemsByUniqueName.TryGetValue(requestedItemNames[i], out var matchingItems))
            {
                continue;
            }

            for (var j = 0; j < matchingItems.Count; j++)
            {
                var item = matchingItems[j];
                var key = CurrentLossExplorerHistoryController.CreateItemKey(
                    item.ItemUniqueName,
                    item.QualityLevel);
                item.UnitValue = pricesByKey.TryGetValue(key, out var itemPrices)
                    ? GetMedianMarketValue(itemPrices)
                    : 0;
                item.HasPrice = true;
            }
        }
    }

    private static ulong Median(IReadOnlyList<ulong> values)
    {
        var middle = values.Count / 2;
        if (values.Count % 2 == 1)
        {
            return values[middle];
        }

        return (ulong)(((decimal)values[middle - 1] + values[middle]) / 2m);
    }

    private static async Task<bool> SaveCacheAsync(
        CurrentLossExplorerCache cache,
        string cacheFilePath,
        CancellationToken cancellationToken)
    {
        if (!CurrentLossExplorerHistoryController.IsValidCache(cache))
        {
            return false;
        }

        var tempPath = $"{cacheFilePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(cacheFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             65_536,
                             FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(
                        stream,
                        cache,
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            RestrictPermissions(tempPath);
            File.Move(tempPath, cacheFilePath, overwrite: true);
            RestrictPermissions(cacheFilePath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
