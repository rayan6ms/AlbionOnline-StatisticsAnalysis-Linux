using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Localization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

// The caller supplies the current item/name catalogs. Frozen values never reprice.
public sealed record DashboardLootCatalogItem(int Index, string Name, int Tier, int Level);
public sealed record DashboardLootItem(DashboardLootCatalogItem Item, int Quantity, double TotalValue,
    double UnitValue, double DisplayValue, bool ShowQuantity, DateTime LootedAtLocal);
public sealed record DashboardLootBreakdown(string Name, long ItemCount, double SharePercentage);
public sealed record DashboardLootArea(string Name, string AreaIndex, long ItemCount, double TotalValue,
    double LootPerHour, double LootPerMap, long VisitCount, double SharePercentage, int ClusterType, int DungeonMode)
{
    public string IconSource => DungeonMode switch
    {
        4 => "/Assets/hellgate.png", 5 => "/Assets/currupted_dungeon.png", 6 => "/Assets/dungeon.png",
        7 => "/Assets/shiny_common.png", 8 => "/Assets/mists_dungeon.png", 9 => "/Assets/abyssal_depths.png", 10 => string.Empty,
        _ => ClusterType switch { 4 => "/Assets/map_blue_icon.png", 5 => "/Assets/map_yellow_icon.png",
            6 => "/Assets/map_red_icon.png", 7 => "/Assets/map_black_icon.png", _ => "/Assets/map_white_icon.png" }
    };
}
public sealed record DashboardLootSnapshot(DashboardMetric TotalValueSummary, double AverageValue, double LootPerHour,
    IReadOnlyList<DashboardLootItem> RecentItems, IReadOnlyList<DashboardLootItem> MostValuableItems,
    IReadOnlyList<DashboardLootBreakdown> ValueDistribution, IReadOnlyList<DashboardLootBreakdown> TierDistribution,
    IReadOnlyList<DashboardLootBreakdown> EnchantmentDistribution, IReadOnlyList<DashboardLootArea> TopAreas);
public sealed record DashboardLootedChestContent(DashboardContentType ContentType, DashboardMetric TotalSummary,
    int Common, int Uncommon, int Rare, int Legendary, double AveragePerMap)
{
    public string TranslationKey => DashboardContentClassifier.TranslationKey(ContentType);
    public string ContentIconSource => ContentType switch
    {
        DashboardContentType.SoloDungeon => "/Assets/MiniMapMarker/solo_dungeon.png",
        DashboardContentType.StandardDungeon or DashboardContentType.StaticDungeon => "/Assets/MiniMapMarker/group_dungeon.png",
        DashboardContentType.AvalonDungeon => "/Assets/MiniMapMarker/raid_dungeon.png",
        DashboardContentType.AncientLands => "/Assets/ancient_lands_portal_small.png",
        DashboardContentType.AvalonianRoads => "/Assets/MiniMapMarker/road_chest_group.png",
        DashboardContentType.OpenWorld => string.Empty, DashboardContentType.HellGate => "/Assets/hellgate.png",
        DashboardContentType.CorruptedDungeon => "/Assets/currupted_dungeon.png",
        DashboardContentType.MistsDungeon => "/Assets/mists_dungeon.png", _ => "/Assets/dungeon.png"
    };
    public string ChestIconSource => ContentType == DashboardContentType.AvalonDungeon ? "/Assets/ava_chest.png" : "/Assets/static_chest.png";
    public int ChestIconSize => ContentType == DashboardContentType.AvalonDungeon ? 31 : 23;
}

public static class DashboardLootProjection
{
    public static IReadOnlyList<DashboardContentType> ChestOrder { get; } = Array.AsReadOnly(new[]
    {
        DashboardContentType.SoloDungeon, DashboardContentType.StandardDungeon, DashboardContentType.AvalonDungeon,
        DashboardContentType.StaticDungeon, DashboardContentType.AncientLands, DashboardContentType.AvalonianRoads,
        DashboardContentType.OpenWorld, DashboardContentType.HellGate, DashboardContentType.CorruptedDungeon
    });
    public static DashboardLootSnapshot Create(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone,
        CultureInfo culture, Func<int, DashboardLootCatalogItem?> item, Func<string, string> translate,
        Func<string, string?> areaName, DashboardChartRangeOption? range = null, DashboardContentType? content = null)
    {
        ArgumentNullException.ThrowIfNull(item); ArgumentNullException.ThrowIfNull(translate); ArgumentNullException.ThrowIfNull(areaName);
        var (index, values, current, previous, selectedRange) = Index(host, nowUtc, zone, culture, range);
        var entries = index.Get(10, current, selectedRange.Unit, host.SelectedSessionId, content);
        var totals = values.Aggregate(current.Concat(previous).Distinct().ToArray(), selectedRange.Unit, host.SelectedSessionId, content)
            .GetValueOrDefault(10) ?? [];
        var total = totals.Where(x => current.Contains(x.Key)).Sum(x => x.Value);
        var previousTotal = totals.Where(x => previous.Contains(x.Key)).Sum(x => x.Value);
        var hours = DashboardTimeBuckets.RangeHours(selectedRange.BucketCount, selectedRange.Unit);
        var counts = new long[4]; var classValues = new double[4]; var tiers = new long[5]; var levels = new long[5];
        var items = new List<DashboardLootItem>();
        foreach (var entry in entries)
        {
            var unit = entry.Value / entry.ItemQuantity; var cls = DashboardLootRules.ValueClass(unit);
            counts[cls] += entry.ItemQuantity; classValues[cls] += entry.Value;
            var catalogItem = item(entry.ItemIndex);
            if (catalogItem is null) continue;
            if (catalogItem.Tier is >= 4 and <= 8) tiers[catalogItem.Tier - 4] += entry.ItemQuantity;
            if (catalogItem.Level is >= 0 and <= 4) levels[catalogItem.Level] += entry.ItemQuantity;
            items.Add(new(catalogItem, entry.ItemQuantity, entry.Value, unit, entry.Value, true, Local(entry.OccurredAtUtc, zone)));
        }
        var templates = new[] { ("LOOT_VALUE_UNDER_10000", new object[] { 10_000 }),
            ("LOOT_VALUE_10000_TO_100000", new object[] { 10_000, 100_000 }),
            ("LOOT_VALUE_100000_TO_500000", new object[] { 100_000, 500_000 }), ("LOOT_VALUE_OVER_500000", new object[] { 500_000 }) };
        var distribution = templates.Select((x, i) => new DashboardLootBreakdown(
            LocalizationCatalog.FormatTemplate(x.Item1, translate(x.Item1), null, culture, x.Item2),
            counts[i], DashboardLootRules.Share(classValues[i], total))).ToArray();
        var areas = entries.Where(x => DashboardLootRules.IsStandaloneArea(x.DungeonMode) || !string.IsNullOrWhiteSpace(x.LootAreaIndex))
            .GroupBy(x => DashboardLootRules.IsStandaloneArea(x.DungeonMode) ? (Dungeon: x.DungeonMode, Area: "") : (Dungeon: 0, Area: x.LootAreaIndex ?? ""))
            .Select(x => new { x.Key, Count = x.Sum(e => (long)e.ItemQuantity), Value = x.Sum(e => e.Value), Cluster = x.First().LootAreaClusterType,
                Visits = x.Select(e => (e.SessionId, e.LootAreaEnteredAtUtc)).Distinct().LongCount() })
            .OrderByDescending(x => x.Value).ThenBy(x => x.Key.Area, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Key.Dungeon).Take(5)
            .Select(x => new DashboardLootArea(AreaName(x.Key.Dungeon, x.Key.Area, translate, areaName), x.Key.Area, x.Count, x.Value,
                hours > 0 ? x.Value / hours : 0, x.Visits > 0 ? x.Value / x.Visits : 0, x.Visits,
                DashboardLootRules.Share(x.Value, total), x.Cluster, x.Key.Dungeon)).ToArray();
        return new(DashboardTimeBuckets.Metric(total, total, previousTotal), entries.Count > 0 ? total / entries.Count : 0,
            hours > 0 ? total / hours : 0, items.OrderByDescending(x => x.LootedAtLocal).Take(10).ToArray(),
            items.OrderByDescending(x => x.UnitValue).ThenByDescending(x => x.LootedAtLocal).Take(10)
                .Select(x => x with { DisplayValue = x.UnitValue, ShowQuantity = false }).ToArray(),
            distribution, CountDistribution(["T4", "T5", "T6", "T7", "T8"], tiers), CountDistribution([".0", ".1", ".2", ".3", ".4"], levels), areas);
    }

    public static IReadOnlyList<DashboardLootedChestContent> Chests(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone,
        CultureInfo culture, DashboardChartRangeOption? range = null, DashboardContentType? content = null)
    {
        var (index, _, current, previous, selectedRange) = Index(host, nowUtc, zone, culture, range);
        static DashboardContentType Content(DashboardStatisticEntry e) => DashboardContentClassifier.Resolve(e.MapType, e.DungeonMode, e.ClusterMode);
        var rows = index.Get(11, current, selectedRange.Unit, host.SelectedSessionId, content).GroupBy(Content).ToDictionary(x => x.Key, x => x.ToArray());
        var prior = index.Get(11, previous, selectedRange.Unit, host.SelectedSessionId, content).GroupBy(Content).ToDictionary(x => x.Key, x => x.Count());
        return ChestOrder.Select(type =>
        {
            var entries = rows.GetValueOrDefault(type) ?? []; var maps = entries.Select(ChestAreaKey).Distinct().Count();
            return new DashboardLootedChestContent(type, DashboardTimeBuckets.Metric(entries.Length, entries.Length, prior.GetValueOrDefault(type)),
                entries.Count(x => x.TreasureRarity == 1), entries.Count(x => x.TreasureRarity == 2), entries.Count(x => x.TreasureRarity == 3),
                entries.Count(x => x.TreasureRarity == 4), maps > 0 ? (double)entries.Length / maps : 0);
        }).ToArray();
    }
    // Tuple keys preserve the exact ordinal map/content distinction, including unknown enum numbers.
    private static (int Kind, string Area, int Dungeon, int Map, int Cluster) ChestAreaKey(DashboardStatisticEntry e)
        => !string.IsNullOrWhiteSpace(e.LootAreaIndex) ? (0, e.LootAreaIndex, 0, 0, 0)
            : e.DungeonMode != 0 ? (1, "", e.DungeonMode, 0, 0) : (2, "", 0, e.MapType, e.ClusterMode);
    private static IReadOnlyList<DashboardLootBreakdown> CountDistribution(string[] names, long[] counts)
    {
        var total = 0L; foreach (var count in counts) total += count;
        return names.Select((x, i) => new DashboardLootBreakdown(x, counts[i], DashboardLootRules.Share(counts[i], total))).ToArray();
    }
    private static string AreaName(int dungeon, string index, Func<string, string> translate, Func<string, string?> areaName)
    {
        if (!DashboardLootRules.IsStandaloneArea(dungeon)) { var name = areaName(index); return string.IsNullOrWhiteSpace(name) ? index : name; }
        return translate(dungeon switch { 4 => "HELLGATE", 5 => "CORRUPTED", 6 => "EXPEDITION", 7 => "MISTS", 8 => "MISTS_DUNGEON",
            9 => "ABYSSALDEPTHS", 10 => "DRAGONAREA", _ => "UNKNOWN" });
    }
    private static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(utc.Kind == DateTimeKind.Local
        ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    private static (DashboardLootIndex Rich, DashboardValueIndex Values, DateTime[] Current, DateTime[] Previous, DashboardChartRangeOption Range)
        Index(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone, CultureInfo culture, DashboardChartRangeOption? range)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(zone); ArgumentNullException.ThrowIfNull(culture);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Loot projection needs UTC.", nameof(nowUtc));
        range ??= DashboardTimeBuckets.Default;
        var current = DashboardTimeBuckets.Create(range, Local(nowUtc, zone), culture).Select(x => x.Start).ToArray();
        var previous = current.Select(x => DashboardTimeBuckets.Add(x, -range.BucketCount, range.Unit)).ToArray();
        var rich = new DashboardLootIndex(x => Local(x, zone)); var values = new DashboardValueIndex(x => Local(x, zone));
        foreach (var file in host.Files) foreach (var entry in file.Entries) { rich.Add(entry); values.Add(entry, historical: true); }
        return (rich, values, current, previous, range);
    }
}
