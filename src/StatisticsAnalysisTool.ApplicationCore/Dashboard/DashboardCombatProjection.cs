using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardCombatPlayer(string Name, IReadOnlyList<DashboardLootCatalogItem> Equipment, double EstimatedValue);
public sealed record DashboardCombatEvent(DateTime OccurredAtUtc, string RelativeTime, string Result, bool IsPositiveResult,
    string MapName, string OpponentName, DashboardCombatPlayer Killer, DashboardCombatPlayer Victim)
{
    public double EstimatedValue => Victim.EstimatedValue;
}
public sealed record DashboardCombatLocation(string Name, long Count, double SharePercentage, double BarPercentage,
    double EstimatedLootValue, int ClusterType)
{
    public string IconSource => ClusterType switch
    {
        4 => "/Assets/map_blue_icon.png", 5 => "/Assets/map_yellow_icon.png", 6 => "/Assets/map_red_icon.png",
        7 => "/Assets/map_black_icon.png", 8 => "/Assets/map_orange_icon.png", _ => "/Assets/map_white_icon.png"
    };
}
public sealed record DashboardCombatSnapshot(long KillCount, long DeathCount, long KnockoutCount, long KnockedOutCount,
    double KillDeathRatio, double TotalKillLootValue, double TotalDeathLootValue,
    IReadOnlyList<DashboardCombatLocation> TopKillLocations, IReadOnlyList<DashboardCombatLocation> TopDeathLocations,
    IReadOnlyList<DashboardCombatEvent> RecentEvents);

/// <summary>Current rolling UTC history, with local day/insertion order and historical Arena normalization.</summary>
public sealed class DashboardCombatIndex(Func<DateTime, DateTime> toLocal)
{
    private readonly Dictionary<DateTime, List<DashboardStatisticEntry>> _days = [];
    public void Add(DashboardStatisticEntry entry, bool historical = false)
    {
        if (entry.OccurredAtUtc == default || !DashboardCombatRules.IsEntryType(entry.ValueType)) return;
        if (historical && entry.MapType == 7) entry = entry with { ValueType = entry.ValueType switch { 18 => 21, 19 => 22, _ => entry.ValueType } };
        var day = toLocal(entry.OccurredAtUtc).Date;
        if (!_days.TryGetValue(day, out var rows)) _days.Add(day, rows = []);
        rows.Add(entry);
    }
    public IReadOnlyList<DashboardStatisticEntry> Get(DateTime startUtc, DateTime endUtc, Guid? session = null, DashboardContentType? content = null)
    {
        if (startUtc >= endUtc) return [];
        var first = toLocal(startUtc).Date; var last = toLocal(endUtc).Date;
        return Enumerable.Range(0, (last - first).Days + 1).Select(x => first.AddDays(x)).Where(_days.ContainsKey)
            .SelectMany(x => _days[x]).Where(x => x.OccurredAtUtc >= startUtc && x.OccurredAtUtc < endUtc
                && (session is null || x.SessionId == session)
                && (content is null || DashboardContentClassifier.Resolve(x.MapType, x.DungeonMode, x.ClusterMode) == content)).ToArray();
    }
}

public static class DashboardCombatText
{
    public static string Translate(string key, string german, string english, CultureInfo culture, Func<string, string> translate)
    {
        var text = translate(key);
        return text != key ? text : culture.TwoLetterISOLanguageName.Equals("de", StringComparison.OrdinalIgnoreCase) ? german : english;
    }
    public static string Result(int type, CultureInfo culture, Func<string, string> translate) => type switch
    {
        18 => Translate("KILL", "Tötung", "Kill", culture, translate),
        19 => Translate("DEATH", "Tod", "Death", culture, translate),
        21 => Translate("KNOCKOUT", "Knockout", "Knockout", culture, translate),
        22 => Translate("KNOCKED_OUT", "Ausgeknockt", "Knocked out", culture, translate), _ => string.Empty
    };
    public static string Relative(DateTime occurredAtUtc, DateTime nowUtc, CultureInfo culture, Func<string, string> translate,
        Func<string, string, string> translateValue)
    {
        var elapsed = nowUtc - occurredAtUtc;
        if (elapsed < TimeSpan.FromMinutes(1)) return Translate("JUST_NOW", "Gerade eben", "Just now", culture, translate);
        var (key, value, german, english) = elapsed < TimeSpan.FromHours(1)
            ? ("MINUTES_AGO", Math.Max(1, (int)elapsed.TotalMinutes), "vor {value} Min.", "{value} min ago")
            : elapsed < TimeSpan.FromDays(1)
                ? ("HOURS_AGO", Math.Max(1, (int)elapsed.TotalHours), "vor {value} Std.", "{value} h ago")
                : ("DAYS_AGO", Math.Max(1, (int)elapsed.TotalDays), "vor {value} T.", "{value} d ago");
        var formatted = value.ToString(culture); var translated = translateValue(key, formatted);
        return translated != key ? translated : Translate(key, german, english, culture, translate).Replace("{value}", formatted, StringComparison.Ordinal);
    }
}

public static class DashboardCombatProjection
{
    public static DashboardCombatSnapshot Create(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone, CultureInfo culture,
        Func<int, DashboardLootCatalogItem?> item, Func<string, string> translate, Func<string, string?> areaName,
        Func<string, string, string> translateValue, DashboardChartRangeOption? range = null, DashboardContentType? content = null,
        string currentLocalPlayerName = "", Func<DashboardStatisticEntry, bool>? historicalEntry = null)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(zone); ArgumentNullException.ThrowIfNull(culture);
        ArgumentNullException.ThrowIfNull(item); ArgumentNullException.ThrowIfNull(translate); ArgumentNullException.ThrowIfNull(areaName);
        ArgumentNullException.ThrowIfNull(translateValue);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Combat projection needs UTC.", nameof(nowUtc));
        range ??= DashboardTimeBuckets.Default;
        var index = new DashboardCombatIndex(utc => TimeZoneInfo.ConvertTimeFromUtc(utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));
        // A record-image rebuild is historical by default, as in the WPF
        // aggregator constructor. A live caller must certify entry lineage:
        // WPF Add does not normalize current Arena results.
        historicalEntry ??= host.HistoricalEntries().Contains;
        foreach (var file in host.Files) foreach (var entry in file.Entries)
            index.Add(entry, historical: historicalEntry(entry));
        var entries = index.Get(DashboardTimeBuckets.Add(nowUtc, -range.BucketCount, range.Unit), nowUtc, host.SelectedSessionId, content);
        var kills = entries.Where(x => x.ValueType == 18).ToArray(); var deaths = entries.Where(x => x.ValueType == 19).ToArray();
        var names = host.Files.ToDictionary(x => x.Session.Id, x => x.Session.CharacterName ?? string.Empty);
        string Area(DashboardStatisticEntry entry)
        {
            var raw = entry.CombatAreaIndex ?? string.Empty;
            var name = DashboardLootRules.IsStandaloneArea(entry.DungeonMode) ? translate(entry.DungeonMode switch
            { 4 => "HELLGATE", 5 => "CORRUPTED", 6 => "EXPEDITION", 7 => "MISTS", 8 => "MISTS_DUNGEON",
                9 => "ABYSSALDEPTHS", 10 => "DRAGONAREA", _ => "UNKNOWN" }) : areaName(raw);
            if (!DashboardLootRules.IsStandaloneArea(entry.DungeonMode) && string.IsNullOrWhiteSpace(name)) name = raw;
            return string.IsNullOrWhiteSpace(name) ? translate("UNKNOWN") : name;
        }
        IReadOnlyList<DashboardCombatLocation> Locations(DashboardStatisticEntry[] rows)
        {
            var groups = rows.GroupBy(x => (x.MapType, x.DungeonMode, Area: x.MapType == 7 ? "" : x.CombatAreaIndex ?? "", x.CombatAreaClusterType))
                .Select(x => new { First = x.First(), Count = x.LongCount(), Value = x.Sum(Estimated) })
                .OrderByDescending(x => x.Count).ThenBy(x => Area(x.First), StringComparer.Create(culture, true)).ToArray();
            var total = groups.Sum(x => x.Count); var maximum = groups.Select(x => x.Count).DefaultIfEmpty(0).Max();
            return groups.Select(x => new DashboardCombatLocation(Area(x.First), x.Count, total > 0 ? x.Count * 100d / total : 0,
                maximum > 0 ? x.Count * 100d / maximum : 0, x.Value, x.First.CombatAreaClusterType)).ToArray();
        }
        DashboardCombatPlayer Player(DashboardCombatPlayerRecord? snapshot, string fallback, double fallbackValue = 0)
        {
            var equipment = (snapshot?.EquipmentItemIndexes ?? []).Select(item).OfType<DashboardLootCatalogItem>().ToArray();
            var name = string.IsNullOrWhiteSpace(snapshot?.Name) ? fallback : snapshot.Name;
            return new(string.IsNullOrWhiteSpace(name) ? "—" : name, equipment,
                DashboardCombatRules.EstimatedValue(snapshot is null ? fallbackValue : snapshot.EstimatedEquipmentValue));
        }
        var recent = entries.OrderByDescending(x => x.OccurredAtUtc).Select(x =>
        {
            var positive = x.ValueType is 18 or 21; var opponent = string.IsNullOrWhiteSpace(x.CombatOpponentName) ? "—" : x.CombatOpponentName;
            var local = names.GetValueOrDefault(x.SessionId, currentLocalPlayerName);
            return new DashboardCombatEvent(x.OccurredAtUtc, DashboardCombatText.Relative(x.OccurredAtUtc, nowUtc, culture, translate, translateValue),
                DashboardCombatText.Result(x.ValueType, culture, translate), positive, Area(x), opponent,
                Player(x.CombatKiller, positive ? local : opponent), Player(x.CombatVictim, positive ? opponent : local,
                    x.CombatVictim is null ? x.CombatLootValue : 0));
        }).ToArray();
        return new(kills.LongLength, deaths.LongLength, entries.LongCount(x => x.ValueType == 21), entries.LongCount(x => x.ValueType == 22),
            deaths.Length > 0 ? (double)kills.Length / deaths.Length : kills.Length,
            kills.Sum(x => x.CombatLootValue), deaths.Sum(Estimated), Locations(kills), Locations(deaths), recent);
    }
    public static double Estimated(DashboardStatisticEntry entry)
        => DashboardCombatRules.EstimatedValue(entry.ValueType == 19 ? entry.CombatVictim?.EstimatedEquipmentValue ?? 0 : entry.CombatLootValue);
}
