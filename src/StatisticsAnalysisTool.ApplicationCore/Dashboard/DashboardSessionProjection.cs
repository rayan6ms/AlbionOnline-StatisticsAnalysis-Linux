using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardValueSummary(int ValueType, DashboardMetric Metric);
public sealed record DashboardChartSeries(int ValueType, IReadOnlyList<double> Values);
public sealed record DashboardSessionLabel(DashboardSessionChoice Choice, string Label);
public sealed record DashboardContentRanking(DashboardContentType Content, double Value, double SharePercentage,
    double BarPercentage, string TranslationKey, string BrushKey);
public sealed record DashboardSessionStatisticsSnapshot(IReadOnlyList<DashboardValueSummary> Summaries, DashboardMetric SessionTime,
    IReadOnlyList<DashboardChartBucket> Buckets, IReadOnlyList<DashboardChartSeries> Series,
    IReadOnlyList<DashboardSessionLabel> Sessions, IReadOnlyList<DashboardContentRanking> FameRanking,
    IReadOnlyList<DashboardContentRanking> SilverRanking, double TotalFameByContent, double TotalSilverByContent,
    string ComparisonKey, Guid? SelectedSessionId, bool HasSequenceGap, bool HasIncompleteIdentity, bool HasIncompleteContext, string? Error)
{
    public DashboardEconomySnapshot? Economy { get; init; }
    public DashboardLootSnapshot? Loot { get; init; }
    public DashboardCombatSnapshot? Combat { get; init; }
    public DashboardMobsSnapshot? Mobs { get; init; }
    public IReadOnlyList<DashboardLootedChestContent> LootedChests { get; init; } = [];
}

/// <summary>Pure isolated summary/chart/ranking and Economy projection.</summary>
public static class DashboardSessionProjection
{
    public static IReadOnlyList<int> ChartOrder { get; } = Array.AsReadOnly(new[] { 0, 2, 1, 3, 4, 5, 6 });
    public static IReadOnlyList<int> FactionOrder { get; } = Array.AsReadOnly(new[] { 6, 3, 5, 2, 4, 1 });
    public static DashboardSessionStatisticsSnapshot Create(DashboardSessionHostSnapshot host, DateTime nowUtc,
        TimeZoneInfo zone, CultureInfo culture, DashboardChartRangeOption? range = null,
        DashboardContentType? content = null, int faction = 6, IReadOnlySet<int>? selectedSeries = null, string allSessions = "All Sessions",
        Func<int, DashboardLootCatalogItem?>? lootItem = null, Func<string, string>? translate = null, Func<string, string?>? areaName = null,
        Func<string, string, string>? translateValue = null, string currentLocalPlayerName = "",
        Func<DashboardStatisticEntry, bool>? historicalCombatEntry = null,
        DashboardMobCatalog? mobsCatalog = null, Func<string, string>? gameTranslate = null,
        string? mobSearch = null, string? mobType = null, string? mobFaction = null, string? configuredMobCultureTag = null,
        CultureInfo? mobDateCulture = null, DashboardUpdateScope scopes = DashboardUpdateScope.All)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(zone); ArgumentNullException.ThrowIfNull(culture);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard projection needs UTC.", nameof(nowUtc));
        range ??= DashboardTimeBuckets.Default;
        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        var buckets = DashboardTimeBuckets.Create(range, Local(nowUtc), culture);
        var current = buckets.Select(x => x.Start).ToHashSet();
        var previous = current.Select(x => DashboardTimeBuckets.Add(x, -range.BucketCount, range.Unit)).ToHashSet();
        var index = new DashboardValueIndex(Local);
        var historical = host.HistoricalEntries();
        foreach (var file in host.Files)
            foreach (var entry in file.Entries) index.AddForUnit(entry, range.Unit, historical.Contains(entry));
        var aggregateBuckets = current.Concat(previous).Distinct().ToArray();
        var totals = index.Aggregate(aggregateBuckets, range.Unit, host.SelectedSessionId, content);
        var factionTotals = index.Aggregate(aggregateBuckets, range.Unit, host.SelectedSessionId, content, faction);
        var hours = DashboardTimeBuckets.RangeHours(range.BucketCount, range.Unit);
        var summaries = ChartOrder.Select(type =>
        {
            var values = (type is 3 or 4 ? factionTotals : totals).GetValueOrDefault(type) ?? [];
            var value = values.Where(x => current.Contains(x.Key)).Sum(x => x.Value);
            return new DashboardValueSummary(type, DashboardTimeBuckets.Metric(value, value,
                values.Where(x => previous.Contains(x.Key)).Sum(x => x.Value), hours));
        }).ToArray();
        var sessionTime = SessionTime(host, nowUtc, zone, range);
        var (fame, totalFame) = Ranking(index.ContentValues(current.ToArray(), range.Unit, host.SelectedSessionId, 0, content));
        var (silver, totalSilver) = Ranking(index.ContentValues(current.ToArray(), range.Unit, host.SelectedSessionId, 2, content));
        var series = ChartOrder.Where(type => selectedSeries is null || selectedSeries.Contains(type)).Select(type => new DashboardChartSeries(type,
            buckets.Select(bucket => totals.GetValueOrDefault(type)?.GetValueOrDefault(bucket.Start) ?? 0).ToArray())).ToArray();
        var labels = host.Choices.Select(choice => new DashboardSessionLabel(choice, choice.Session is null ? allSessions
            : DashboardTimeBuckets.SessionLabel(Local(choice.Session.StartedAtUtc), choice.Session.CharacterName,
                choice.Session.EndedAtUtc is null, choice.Session.Server.ToString(), culture))).ToArray();
        return new(summaries, sessionTime, buckets, series, labels, fame, silver, totalFame, totalSilver,
            ComparisonKey(range), host.SelectedSessionId, host.HasSequenceGap, host.HasIncompleteIdentity, host.HasIncompleteContext, host.Error)
        {
            Economy = scopes.HasFlag(DashboardUpdateScope.Economy) ? DashboardEconomyProjection.Create(host, nowUtc, zone, culture, range) : null,
            Loot = scopes.HasFlag(DashboardUpdateScope.Loot) && lootItem is not null && translate is not null && areaName is not null
                ? DashboardLootProjection.Create(host, nowUtc, zone, culture, lootItem, translate, areaName, range, content) : null,
            LootedChests = scopes.HasFlag(DashboardUpdateScope.LootedChests) ? DashboardLootProjection.Chests(host, nowUtc, zone, culture, range, content) : [],
            Combat = scopes.HasFlag(DashboardUpdateScope.Combat) && lootItem is not null && translate is not null && areaName is not null && translateValue is not null
                ? DashboardCombatProjection.Create(host, nowUtc, zone, culture, lootItem, translate, areaName, translateValue,
                    range, content, currentLocalPlayerName, historicalCombatEntry ?? historical.Contains) : null,
            Mobs = scopes.HasFlag(DashboardUpdateScope.Mobs) && mobsCatalog is not null && translate is not null && gameTranslate is not null
                ? DashboardMobsProjection.Create(host, nowUtc, zone, culture, mobsCatalog, translate, gameTranslate, range, content,
                    mobSearch, mobType, mobFaction, configuredMobCultureTag, mobDateCulture) : null
        };
    }
    public static DashboardMetric SessionTime(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone, DashboardChartRangeOption range)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard session time needs UTC.", nameof(nowUtc));
        var sessions = host.Files.Select(x => x.Session.ToSession()).Where(x => host.SelectedSessionId is null || x.Id == host.SelectedSessionId).ToArray();
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone);
        var start = DashboardTimeBuckets.Add(DashboardTimeBuckets.Align(localNow, range.Unit), -(range.BucketCount - 1), range.Unit);
        var startUtc = DashboardTimeBuckets.ToUtc(start, zone);
        var previousStartUtc = DashboardTimeBuckets.ToUtc(DashboardTimeBuckets.Add(start, -range.BucketCount, range.Unit), zone);
        var seconds = DashboardTimeBuckets.SumDuration(sessions, startUtc, nowUtc, nowUtc);
        return DashboardTimeBuckets.Metric(seconds, seconds, DashboardTimeBuckets.SumDuration(sessions, previousStartUtc, startUtc, nowUtc));
    }
    private static (IReadOnlyList<DashboardContentRanking>, double) Ranking(Dictionary<DashboardContentKey, double> values)
    {
        var byContent = values.Where(x => x.Value > 0).GroupBy(x => DashboardContentClassifier.Resolve(x.Key.MapType, x.Key.DungeonMode, x.Key.ClusterMode))
            .ToDictionary(x => x.Key, x => x.Sum(value => value.Value));
        var total = byContent.Values.Sum(); var top = byContent.OrderByDescending(x => x.Value).Take(8).ToArray();
        var highest = top.FirstOrDefault().Value;
        return (top.Select(x => new DashboardContentRanking(x.Key, x.Value, total > 0 ? x.Value / total * 100 : 0,
            highest > 0 ? x.Value / highest * 100 : 0, DashboardContentClassifier.TranslationKey(x.Key), DashboardContentClassifier.BrushKey(x.Key))).ToArray(), total);
    }
    public static string ComparisonKey(DashboardChartRangeOption range) => range.Unit switch
    {
        DashboardChartRangeUnit.Minute => "VS_PREVIOUS_MINUTES", DashboardChartRangeUnit.Hour when range.BucketCount == 1 => "VS_PREVIOUS_HOUR",
        DashboardChartRangeUnit.Hour => "VS_PREVIOUS_HOURS", DashboardChartRangeUnit.Day when range.BucketCount == 1 => "VS_PREVIOUS_DAY",
        DashboardChartRangeUnit.Day => "VS_PREVIOUS_DAYS", _ => "VS_PREVIOUS_DAY"
    };
}
