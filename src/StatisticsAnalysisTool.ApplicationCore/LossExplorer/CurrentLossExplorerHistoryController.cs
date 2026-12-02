namespace StatisticsAnalysisTool.ApplicationCore.LossExplorer;

public static class CurrentLossExplorerHistoryController
{
    public const int RetainedDayCount = 7;
    public const int MaximumRememberedEventCount = 2500;

    public static CurrentLossExplorerCache PrepareCache(
        CurrentLossExplorerCache? cache,
        DateTime utcNow,
        TimeZoneInfo? localTimeZone = null)
    {
        var tz = localTimeZone ?? TimeZoneInfo.Local;
        if (cache is null)
        {
            return new CurrentLossExplorerCache { CreatedUtc = utcNow };
        }

        cache.CreatedUtc = cache.CreatedUtc > DateTime.MinValue
            ? cache.CreatedUtc
            : utcNow;
        cache.ObservedDays ??= [];
        cache.DailyEventCounts ??= [];
        cache.DailyItems ??= [];
        cache.RecentProcessedEvents ??= [];
        cache.Items ??= [];

        if (cache.ObservedDays.Count == 0)
        {
            cache.ObservedDays = cache.DailyItems
                .Select(x => x.Day)
                .Concat(cache.RecentProcessedEvents
                    .Where(x => x.TimeStampUtc > DateTime.MinValue)
                    .Select(x => ToLocalDay(x.TimeStampUtc, tz)))
                .Distinct()
                .ToList();
        }

        if (cache.DailyEventCounts.Count == 0)
        {
            cache.DailyEventCounts = CreateDailyEventCounts(
                cache.RecentProcessedEvents,
                tz);
        }

        NormalizeHistory(cache, utcNow, tz);
        RebuildAverageItems(cache);
        return cache;
    }

    public static void ApplyEvents(
        CurrentLossExplorerCache cache,
        IReadOnlyCollection<CurrentLossExplorerEvent> events,
        DateTime utcNow,
        TimeZoneInfo? localTimeZone = null)
    {
        ArgumentNullException.ThrowIfNull(cache);
        var tz = localTimeZone ?? TimeZoneInfo.Local;
        if (events is null || events.Count == 0)
        {
            NormalizeHistory(cache, utcNow, tz);
            RebuildAverageItems(cache);
            return;
        }

        var itemsByKey = cache.DailyItems.ToDictionary(
            x => CreateDailyItemKey(x.Day, x.ItemUniqueName, x.QualityLevel),
            StringComparer.Ordinal);
        var observedDays = cache.ObservedDays.ToHashSet();
        var eventCountsByDay = cache.DailyEventCounts
            .ToDictionary(x => x.Day, x => x.EventCount);
        var processedEvents = cache.RecentProcessedEvents
            .ToDictionary(x => x.EventId);
        var earliestRetainedDay = GetEarliestRetainedDay(utcNow, tz);

        foreach (var lossEvent in events)
        {
            var eventDay = ToLocalDay(lossEvent.TimeStampUtc, tz);
            if (eventDay < earliestRetainedDay)
            {
                continue;
            }

            if (processedEvents.ContainsKey(lossEvent.EventId))
            {
                continue;
            }

            observedDays.Add(eventDay);
            eventCountsByDay[eventDay] =
                eventCountsByDay.GetValueOrDefault(eventDay) + 1;
            processedEvents[lossEvent.EventId] = new CurrentLossExplorerProcessedEvent
            {
                EventId = lossEvent.EventId,
                TimeStampUtc = lossEvent.TimeStampUtc
            };
            AggregateItems(itemsByKey, eventDay, lossEvent.EquipmentItems, isEquipment: true);
            AggregateItems(itemsByKey, eventDay, lossEvent.InventoryItems, isEquipment: false);
        }

        cache.ObservedDays = observedDays.ToList();
        cache.DailyEventCounts = eventCountsByDay
            .Select(x => new CurrentLossExplorerDailyEventCount
            {
                Day = x.Key,
                EventCount = x.Value
            })
            .ToList();
        cache.DailyItems = itemsByKey.Values.ToList();
        cache.RecentProcessedEvents = processedEvents.Values.ToList();
        NormalizeHistory(cache, utcNow, tz);
        RebuildAverageItems(cache);
    }

    public static DateOnly GetEarliestRetainedDay(
        DateTime utcNow,
        TimeZoneInfo? localTimeZone = null)
    {
        var tz = localTimeZone ?? TimeZoneInfo.Local;
        return ToLocalDay(utcNow, tz).AddDays(-(RetainedDayCount - 1));
    }

    public static bool IsValidCache(CurrentLossExplorerCache? cache)
    {
        return cache is not null
               && cache.CreatedUtc > DateTime.MinValue
               && cache.ObservedDays is not null
               && cache.ObservedDays.Count <= RetainedDayCount
               && cache.DailyEventCounts is not null
               && cache.DailyItems is not null
               && cache.RecentProcessedEvents is not null
               && cache.Items is not null;
    }

    internal static DateOnly ToLocalDay(DateTime utcTimestamp, TimeZoneInfo timeZone)
    {
        var normalizedUtc = utcTimestamp.Kind switch
        {
            DateTimeKind.Utc => utcTimestamp,
            DateTimeKind.Local => utcTimestamp.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utcTimestamp, DateTimeKind.Utc)
        };
        var local = TimeZoneInfo.ConvertTimeFromUtc(normalizedUtc, timeZone);
        return DateOnly.FromDateTime(local);
    }

    private static List<CurrentLossExplorerDailyEventCount> CreateDailyEventCounts(
        IEnumerable<CurrentLossExplorerProcessedEvent>? processedEvents,
        TimeZoneInfo timeZone)
    {
        return (processedEvents ?? [])
            .Where(x => x.EventId > 0 && x.TimeStampUtc > DateTime.MinValue)
            .GroupBy(x => ToLocalDay(x.TimeStampUtc, timeZone))
            .Select(g => new CurrentLossExplorerDailyEventCount
            {
                Day = g.Key,
                EventCount = g.Select(y => y.EventId).Distinct().LongCount()
            })
            .OrderBy(x => x.Day)
            .ToList();
    }

    private static void NormalizeHistory(
        CurrentLossExplorerCache cache,
        DateTime utcNow,
        TimeZoneInfo timeZone)
    {
        var earliestRetainedDay = GetEarliestRetainedDay(utcNow, timeZone);
        var retainedDays = cache.ObservedDays
            .Where(x => x >= earliestRetainedDay)
            .Distinct()
            .OrderByDescending(x => x)
            .Take(RetainedDayCount)
            .OrderBy(x => x)
            .ToList();
        var retainedDaySet = retainedDays.ToHashSet();

        cache.ObservedDays = retainedDays;
        cache.DailyEventCounts = cache.DailyEventCounts
            .Where(x => retainedDaySet.Contains(x.Day) && x.EventCount > 0)
            .GroupBy(x => x.Day)
            .Select(g => new CurrentLossExplorerDailyEventCount
            {
                Day = g.Key,
                EventCount = g.Sum(y => y.EventCount)
            })
            .OrderBy(x => x.Day)
            .ToList();
        cache.DailyItems = cache.DailyItems
            .Where(x => retainedDaySet.Contains(x.Day)
                        && !string.IsNullOrWhiteSpace(x.ItemUniqueName)
                        && (x.EquipmentQuantity > 0 || x.InventoryQuantity > 0))
            .GroupBy(
                x => CreateDailyItemKey(x.Day, x.ItemUniqueName, x.QualityLevel),
                StringComparer.Ordinal)
            .Select(g => new CurrentLossExplorerDailyItem
            {
                Day = g.First().Day,
                ItemUniqueName = g.First().ItemUniqueName,
                QualityLevel = g.First().QualityLevel,
                EquipmentQuantity = g.Sum(y => y.EquipmentQuantity),
                InventoryQuantity = g.Sum(y => y.InventoryQuantity)
            })
            .OrderBy(x => x.Day)
            .ThenBy(x => x.ItemUniqueName, StringComparer.Ordinal)
            .ThenBy(x => x.QualityLevel)
            .ToList();
        cache.RecentProcessedEvents = cache.RecentProcessedEvents
            .Where(x => x.EventId > 0
                        && x.TimeStampUtc > DateTime.MinValue
                        && ToLocalDay(x.TimeStampUtc, timeZone) >= earliestRetainedDay)
            .GroupBy(x => x.EventId)
            .Select(g => g.OrderByDescending(y => y.TimeStampUtc).First())
            .OrderByDescending(x => x.TimeStampUtc)
            .ThenByDescending(x => x.EventId)
            .Take(MaximumRememberedEventCount)
            .ToList();
    }

    private static void RebuildAverageItems(CurrentLossExplorerCache cache)
    {
        var pricesByKey = cache.Items
            .GroupBy(
                x => CreateItemKey(x.ItemUniqueName, x.QualityLevel),
                StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
        var observedDayCount = cache.ObservedDays.Count;

        if (observedDayCount == 0)
        {
            cache.Items = [];
            return;
        }

        cache.Items = cache.DailyItems
            .GroupBy(
                x => CreateItemKey(x.ItemUniqueName, x.QualityLevel),
                StringComparer.Ordinal)
            .Select(g =>
            {
                var first = g.First();
                pricesByKey.TryGetValue(g.Key, out var previous);
                return new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = first.ItemUniqueName,
                    QualityLevel = first.QualityLevel,
                    EquipmentQuantity = g.Sum(y => y.EquipmentQuantity) / (decimal)observedDayCount,
                    InventoryQuantity = g.Sum(y => y.InventoryQuantity) / (decimal)observedDayCount,
                    UnitValue = previous?.UnitValue ?? 0,
                    HasPrice = previous?.HasPrice ?? false
                };
            })
            .OrderBy(x => x.ItemUniqueName, StringComparer.Ordinal)
            .ThenBy(x => x.QualityLevel)
            .ToList();
    }

    private static void AggregateItems(
        IDictionary<string, CurrentLossExplorerDailyItem> itemsByKey,
        DateOnly day,
        IEnumerable<CurrentLossExplorerEventItem>? eventItems,
        bool isEquipment)
    {
        foreach (var eventItem in eventItems ?? [])
        {
            if (string.IsNullOrWhiteSpace(eventItem.ItemUniqueName)
                || eventItem.Count <= 0)
            {
                continue;
            }

            var key = CreateDailyItemKey(
                day,
                eventItem.ItemUniqueName,
                eventItem.QualityLevel);
            if (!itemsByKey.TryGetValue(key, out var dailyItem))
            {
                dailyItem = new CurrentLossExplorerDailyItem
                {
                    Day = day,
                    ItemUniqueName = eventItem.ItemUniqueName,
                    QualityLevel = eventItem.QualityLevel
                };
                itemsByKey[key] = dailyItem;
            }

            if (isEquipment)
            {
                dailyItem.EquipmentQuantity += eventItem.Count;
            }
            else
            {
                dailyItem.InventoryQuantity += eventItem.Count;
            }
        }
    }

    private static string CreateDailyItemKey(
        DateOnly day,
        string itemUniqueName,
        int qualityLevel)
    {
        return $"{day:yyyy-MM-dd}\u001f{CreateItemKey(itemUniqueName, qualityLevel)}";
    }

    internal static string CreateItemKey(string itemUniqueName, int qualityLevel)
    {
        return $"{itemUniqueName}\u001f{qualityLevel}";
    }
}

public sealed record CurrentLossExplorerQueryFilter(
    string? SearchText = null,
    string? ShopCategory = null,
    int? Tier = null,
    int? EnchantmentLevel = null,
    int? QualityLevel = null);

public sealed record CurrentLossExplorerItemRow(
    string ItemUniqueName,
    string ItemName,
    string ShopCategory,
    string ShopSubCategory1,
    int Tier,
    int EnchantmentLevel,
    int QualityLevel,
    decimal Quantity,
    ulong UnitValue)
{
    public decimal TotalValue => Quantity * UnitValue;
    public decimal RoundedQuantity => decimal.Round(Quantity, 0, MidpointRounding.AwayFromZero);
    public string TierText => Tier is >= 1 and <= 8 ? $"T{Tier}" : "T?";
    public string EnchantmentText => $".{EnchantmentLevel}";
}

public sealed record CurrentLossExplorerProjection(
    long StoredEventCount,
    int ObservedDayCount,
    IReadOnlyList<CurrentLossExplorerItemRow> EquipmentItems,
    IReadOnlyList<CurrentLossExplorerItemRow> InventoryItems,
    IReadOnlyList<CurrentLossExplorerItemRow> CraftingItems);

public static class CurrentLossExplorerQueryService
{
    private const string CraftingShopCategory = "crafting";
    private const string ArtefactShopCategory = "artefacts";

    private static readonly HashSet<string> CraftingResourceSubCategories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "resources",
            "refinedresources",
            "cityresources",
            "fish",
            "alchemy"
        };

    public static bool IsCraftingResourceOrArtefact(
        string? shopCategory,
        string? shopSubCategory1)
    {
        if (string.Equals(shopCategory, ArtefactShopCategory, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(shopCategory, CraftingShopCategory, StringComparison.OrdinalIgnoreCase)
               && !string.IsNullOrWhiteSpace(shopSubCategory1)
               && CraftingResourceSubCategories.Contains(shopSubCategory1);
    }

    public static CurrentLossExplorerProjection Project(
        CurrentLossExplorerCache? cache,
        Func<string, CurrentLossExplorerItemMetadata?>? resolveMetadata = null,
        CurrentLossExplorerQueryFilter? filter = null)
    {
        var equipment = new List<CurrentLossExplorerItemRow>();
        var inventory = new List<CurrentLossExplorerItemRow>();
        var crafting = new List<CurrentLossExplorerItemRow>();

        foreach (var cached in cache?.Items ?? [])
        {
            var metadata = resolveMetadata?.Invoke(cached.ItemUniqueName);
            if (cached.EquipmentQuantity > 0)
            {
                var row = CreateRow(cached, cached.EquipmentQuantity, metadata);
                if (MatchesFilter(row, filter))
                {
                    equipment.Add(row);
                }
            }

            if (cached.InventoryQuantity <= 0)
            {
                continue;
            }

            var invRow = CreateRow(cached, cached.InventoryQuantity, metadata);
            if (MatchesFilter(invRow, filter))
            {
                inventory.Add(invRow);
                if (IsCraftingResourceOrArtefact(invRow.ShopCategory, invRow.ShopSubCategory1))
                {
                    crafting.Add(invRow);
                }
            }
        }

        return new CurrentLossExplorerProjection(
            StoredEventCount: cache?.DailyEventCounts?.Sum(x => x.EventCount) ?? 0,
            ObservedDayCount: cache?.ObservedDays?.Count ?? 0,
            EquipmentItems: SortRows(equipment),
            InventoryItems: SortRows(inventory),
            CraftingItems: SortRows(crafting));
    }

    private static CurrentLossExplorerItemRow CreateRow(
        CurrentLossExplorerCachedItem cached,
        decimal quantity,
        CurrentLossExplorerItemMetadata? metadata)
    {
        var tier = metadata?.Tier ?? ParseTier(cached.ItemUniqueName);
        var enchantment = metadata?.EnchantmentLevel ?? ParseEnchantment(cached.ItemUniqueName);
        var name = !string.IsNullOrWhiteSpace(metadata?.LocalizedName)
            ? metadata!.LocalizedName
            : cached.ItemUniqueName;

        return new CurrentLossExplorerItemRow(
            ItemUniqueName: cached.ItemUniqueName,
            ItemName: name,
            ShopCategory: metadata?.ShopCategory ?? string.Empty,
            ShopSubCategory1: metadata?.ShopSubCategory1 ?? string.Empty,
            Tier: tier,
            EnchantmentLevel: enchantment,
            QualityLevel: cached.QualityLevel,
            Quantity: quantity,
            UnitValue: cached.UnitValue);
    }

    private static IReadOnlyList<CurrentLossExplorerItemRow> SortRows(
        IEnumerable<CurrentLossExplorerItemRow> rows)
    {
        return rows
            .OrderByDescending(x => x.TotalValue)
            .ThenBy(x => x.ItemName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool MatchesFilter(
        CurrentLossExplorerItemRow row,
        CurrentLossExplorerQueryFilter? filter)
    {
        if (filter is null)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchText)
            && !row.ItemName.Contains(filter.SearchText, StringComparison.OrdinalIgnoreCase)
            && !row.ItemUniqueName.Contains(filter.SearchText, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filter.ShopCategory)
            && !string.Equals(row.ShopCategory, filter.ShopCategory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filter.Tier.HasValue && row.Tier != filter.Tier.Value)
        {
            return false;
        }

        if (filter.EnchantmentLevel.HasValue
            && row.EnchantmentLevel != filter.EnchantmentLevel.Value)
        {
            return false;
        }

        return !filter.QualityLevel.HasValue
               || row.QualityLevel == filter.QualityLevel.Value;
    }

    private static int ParseTier(string? uniqueName)
    {
        if (!string.IsNullOrWhiteSpace(uniqueName)
            && uniqueName.Length >= 2
            && (uniqueName[0] == 'T' || uniqueName[0] == 't')
            && char.IsDigit(uniqueName[1]))
        {
            var value = uniqueName[1] - '0';
            if (value is >= 1 and <= 8)
            {
                return value;
            }
        }

        return -1;
    }

    private static int ParseEnchantment(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return 0;
        }

        var atIndex = uniqueName.IndexOf('@');
        if (atIndex >= 0
            && atIndex + 1 < uniqueName.Length
            && int.TryParse(uniqueName[(atIndex + 1)..], out var level)
            && level is >= 0 and <= 4)
        {
            return level;
        }

        return 0;
    }
}
