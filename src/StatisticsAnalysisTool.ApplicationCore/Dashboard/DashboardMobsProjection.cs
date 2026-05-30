using System.Globalization;
using System.Text.RegularExpressions;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardMobFilter(string Value, string Name);
public sealed record DashboardMobDetail(string Name, string Value);
public sealed record DashboardMobItem(string UniqueName, string MobName, string NameLocatag, string Avatar, short Tier,
    string MobTypeCategory, string MobTypeCategoryDisplay, string CategoryDisplay, string FactionDisplay, string AttackTypeDisplay,
    int Kills, double KillsPerHour, DateTime? FirstAttackedUtc, DateTime? LastKilledUtc, string FirstAttackedDisplay, string LastKilledDisplay,
    IReadOnlyList<DashboardMobDetail> OverviewStats, IReadOnlyList<DashboardMobDetail> CombatStats,
    IReadOnlyList<DashboardMobDetail> AggroStats, IReadOnlyList<DashboardMobDetail> SpawnStats)
{
    public string TierDisplay => Tier > 0 ? $"T{Tier}" : string.Empty;
    public bool HasTier => Tier > 0;
    public bool HasMobTypeCategory => !string.IsNullOrWhiteSpace(MobTypeCategoryDisplay);
    public bool HasCategory => !string.IsNullOrWhiteSpace(CategoryDisplay);
    public bool HasFaction => !string.IsNullOrWhiteSpace(FactionDisplay);
    public bool HasAttackType => !string.IsNullOrWhiteSpace(AttackTypeDisplay);
}
public sealed record DashboardMobsSnapshot(DashboardMetric TotalKillsSummary, DashboardMobItem MostKilledMob, DashboardMobItem LastKilledMob,
    IReadOnlyList<DashboardMobItem> VisibleMobs, IReadOnlyList<DashboardMobFilter> MobTypeCategoryFilters,
    IReadOnlyList<DashboardMobFilter> FactionFilters, string SearchText, string SelectedMobTypeCategory, string SelectedFaction, string MobCountText);

public sealed class DashboardMobsIndex(Func<DateTime, DateTime> toLocal)
{
    private readonly Dictionary<(DashboardChartRangeUnit Unit, DateTime Start), List<DashboardStatisticEntry>> _rows = [];
    public void Add(DashboardStatisticEntry entry)
    {
        if (entry.OccurredAtUtc == default || entry.ValueType != 20 || string.IsNullOrWhiteSpace(entry.MobUniqueName)) return;
        var local = toLocal(entry.OccurredAtUtc);
        foreach (var unit in Enum.GetValues<DashboardChartRangeUnit>())
        {
            var key = (unit, DashboardTimeBuckets.Align(local, unit));
            if (!_rows.TryGetValue(key, out var rows)) _rows.Add(key, rows = []);
            rows.Add(entry);
        }
    }
    public IReadOnlyList<DashboardStatisticEntry> Get(IReadOnlyCollection<DateTime> buckets, DashboardChartRangeUnit unit,
        Guid? session = null, DashboardContentType? content = null)
        => buckets.Distinct().SelectMany(x => _rows.GetValueOrDefault((unit, x)) ?? [])
            .Where(x => (session is null || x.SessionId == session)
                && (content is null || DashboardContentClassifier.Resolve(x.MapType, x.DungeonMode, x.ClusterMode) == content)).ToArray();
}

public static class DashboardMobsProjection
{
    private sealed record Aggregate(int Kills, DateTime First, DateTime Last);
    private static readonly Regex WordBoundary = new("(?<=[a-z])(?=[A-Z])", RegexOptions.Compiled);
    public static string Humanize(string? value, CultureInfo culture, bool preserveEmpty = false)
    {
        if (string.IsNullOrWhiteSpace(value)) return preserveEmpty ? "—" : string.Empty;
        var text = value.Replace("_", " ", StringComparison.Ordinal).Replace("miniboss", "mini boss", StringComparison.OrdinalIgnoreCase)
            .Replace("hidemob", "hide mob", StringComparison.OrdinalIgnoreCase);
        return culture.TextInfo.ToTitleCase(WordBoundary.Replace(text, " ").ToLower(culture));
    }
    public static DashboardMobsSnapshot? Create(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone, CultureInfo culture,
        DashboardMobCatalog catalog, Func<string, string> translate, Func<string, string> gameTranslate, DashboardChartRangeOption? range = null,
        DashboardContentType? content = null, string? search = null, string? mobType = null, string? faction = null,
        string? configuredCultureTag = null, CultureInfo? dateCulture = null)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(catalog); ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(culture); ArgumentNullException.ThrowIfNull(translate); ArgumentNullException.ThrowIfNull(gameTranslate);
        if (!catalog.HasDashboardMetadata) return null;
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Mobs projection needs UTC.", nameof(nowUtc));
        range ??= DashboardTimeBuckets.Default; dateCulture ??= culture; configuredCultureTag ??= string.Empty;
        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        var current = DashboardTimeBuckets.Create(range, Local(nowUtc), culture).Select(x => x.Start).ToArray();
        var previous = current.Select(x => DashboardTimeBuckets.Add(x, -range.BucketCount, range.Unit)).ToArray();
        var index = new DashboardMobsIndex(Local); foreach (var file in host.Files) foreach (var row in file.Entries) index.Add(row);
        return FromEntries(index.Get(current, range.Unit, host.SelectedSessionId, content), index.Get(previous, range.Unit, host.SelectedSessionId, content),
            DashboardTimeBuckets.RangeHours(range.BucketCount, range.Unit), catalog, zone, culture, translate, gameTranslate,
            search, mobType, faction, configuredCultureTag, dateCulture);
    }
    public static DashboardMobsSnapshot FromEntries(IReadOnlyCollection<DashboardStatisticEntry> current, IReadOnlyCollection<DashboardStatisticEntry> previous,
        double rangeHours, DashboardMobCatalog catalog, TimeZoneInfo zone, CultureInfo culture, Func<string, string> translate, Func<string, string> gameTranslate,
        string? search = null, string? mobType = null, string? faction = null, string? configuredCultureTag = null, CultureInfo? dateCulture = null,
        IReadOnlyDictionary<string, string>? catalogDisplayNames = null, bool normalizeFilters = true)
    {
        if (!catalog.HasDashboardMetadata) throw new InvalidOperationException("Current full Dashboard mob metadata is required.");
        dateCulture ??= culture; configuredCultureTag ??= string.Empty; rangeHours = Math.Max(rangeHours, 0);
        bool Valid(DashboardStatisticEntry row) => row.ValueType == 20 && !string.IsNullOrWhiteSpace(row.MobUniqueName);
        var rows = current.Where(Valid).ToArray(); var kills = new Dictionary<string, Aggregate>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var old = kills.GetValueOrDefault(row.MobUniqueName, new(0, row.OccurredAtUtc, row.OccurredAtUtc));
            kills[row.MobUniqueName] = new(old.Kills + 1, row.OccurredAtUtc < old.First ? row.OccurredAtUtc : old.First,
                row.OccurredAtUtc > old.Last ? row.OccurredAtUtc : old.Last);
        }
        string Name(DashboardMobDefinition mob) { var name = catalog.Name(mob, gameTranslate); return string.IsNullOrWhiteSpace(name) ? mob.UniqueName ?? "" : name; }
        string Text(string key, string de, string en)
        {
            var text = translate(key); return text != key ? text : configuredCultureTag.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? de : en;
        }
        var mobs = catalog.Entries.Where(x => !string.IsNullOrWhiteSpace(x.UniqueName)).GroupBy(x => x.UniqueName!, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First()).Select(x => (Mob: x, Name: catalogDisplayNames?.GetValueOrDefault(x.UniqueName!) ?? Name(x))).OrderBy(x => x.Name, StringComparer.Create(culture, true))
            .ThenBy(x => x.Mob.UniqueName, StringComparer.OrdinalIgnoreCase).ToArray();
        IReadOnlyList<DashboardMobFilter> Options(IEnumerable<string?> values, string all)
            => new[] { new DashboardMobFilter("", all) }.Concat(values.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Select(x => new DashboardMobFilter(x!, culture.TextInfo.ToTitleCase(
                    x!.Replace("_", " ", StringComparison.Ordinal).Replace("miniboss", "mini boss", StringComparison.OrdinalIgnoreCase).ToLowerInvariant())))).ToArray();
        var types = Options(mobs.Select(x => x.Mob.MobTypeCategory), Text("ALL_MOB_TYPES", "Alle Mob-Typen", "All mob types"));
        var factions = Options(mobs.Select(x => x.Mob.Faction), translate("ALL_FACTIONS"));
        search ??= ""; mobType ??= ""; faction ??= "";
        if (normalizeFilters && !types.Any(x => x.Value.Equals(mobType, StringComparison.OrdinalIgnoreCase))) mobType = "";
        if (normalizeFilters && !factions.Any(x => x.Value.Equals(faction, StringComparison.OrdinalIgnoreCase))) faction = "";
        DashboardMobItem Item(DashboardMobDefinition mob, Aggregate? aggregate = null)
        {
            var number = aggregate?.Kills ?? 0; var first = number > 0 ? aggregate!.First : (DateTime?)null; var last = number > 0 ? aggregate!.Last : (DateTime?)null;
            string Date(DateTime? utc) => utc is null ? "—" : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), zone).ToString("G", dateCulture);
            string Integer(long? value) => value?.ToString("N0", culture) ?? "—";
            string Number(double? value, string format = "0.##") => value?.ToString(format, culture) ?? "—";
            string Unit(double? value, string unit) => value is null ? "—" : $"{Number(value)} {unit}";
            string Range(double? min, double? max, string unit) => min is null && max is null ? "—"
                : min.HasValue && max.HasValue && Math.Abs(min.Value - max.Value) > double.Epsilon ? $"{Number(min)}–{Number(max)} {unit}" : Unit(min ?? max, unit);
            string Boolean(string? value) => bool.TryParse(value, out var parsed) ? parsed ? Text("TRUE", "Ja", "True") : Text("FALSE", "Nein", "False") : "—";
            DashboardMobDetail D(string key, string de, string en, string value) => new(Text(key, de, en), value);
            DashboardMobDetail Direct(string key, string value) => new(translate(key), value);
            return new(mob.UniqueName ?? "", Name(mob), string.IsNullOrWhiteSpace(mob.NameLocatag) ? mob.UniqueName ?? "" : mob.NameLocatag,
                MobCatalog.NormalizeAvatarFileName(mob.Avatar), mob.Tier, mob.MobTypeCategory ?? "", Humanize(mob.MobTypeCategory, culture),
                Humanize(mob.Category, culture), Humanize(mob.Faction, culture), Humanize(mob.AttackType, culture), number,
                rangeHours > 0 ? number / rangeHours : 0, first, last, Date(first), Date(last),
                [Direct("FAME", Integer(mob.Fame)), D("ABILITY_POWER", "Fähigkeitsstärke", "Ability power", Number(mob.AbilityPower)),
                    D("HEALTH", "Lebenspunkte", "Health", Number(mob.HitPointsMax, "N0")), D("ENERGY", "Energie", "Energy", Number(mob.EnergyMax, "N0")),
                    D("MOVE_SPEED", "Bewegungsgeschwindigkeit", "Move speed", Number(mob.MoveSpeed)), D("DANGER_STATE", "Gefahrenstatus", "Danger state", Humanize(mob.DangerState, culture, true)),
                    D("ENERGY_REWARD", "Energiebelohnung", "Energy reward", Integer(mob.EnergyReward)), D("MOB_VALUE", "Mob-Wert", "Mob value", Integer(mob.MobValue))],
                [D("ATTACK_DAMAGE", "Angriffsschaden", "Attack damage", Number(mob.AttackDamage, "N0")), D("ATTACK_RANGE", "Angriffsreichweite", "Attack range", Unit(mob.AttackRange, "m")),
                    D("ATTACK_SPEED", "Angriffsgeschwindigkeit", "Attack speed", Unit(mob.AttackSpeed, "s")), D("MELEE_DAMAGE_TIME", "Nahkampf-Schadenszeit", "Melee damage time", Unit(mob.MeleeAttackDamageTime, "s")),
                    D("ATTACK_MOVE_SPEED", "Angriffsbewegung", "Attack move speed", Number(mob.AttackMoveSpeed)), D("PHYSICAL_ARMOR", "Physische Rüstung", "Physical armor", Number(mob.PhysicalArmor, "N0")),
                    D("MAGIC_RESISTANCE", "Magieresistenz", "Magic resistance", Number(mob.MagicResistance, "N0")), D("CROWD_CONTROL_RESISTANCE", "Kontrollresistenz", "Crowd control resistance", Number(mob.CrowdControlResistance, "N0")),
                    D("ATTACK_COLLISION_RADIUS", "Angriffskollisionsradius", "Attack collision radius", Number(mob.AttackCollisionRadius))],
                [D("AGGRO_RADIUS", "Aggro-Radius", "Aggro radius", Number(mob.AggroRadius)), D("ALERT_RADIUS", "Alarmradius", "Alert radius", Number(mob.AlertRadius)),
                    D("PURSUIT_RADIUS", "Verfolgungsradius", "Pursuit radius", Number(mob.PursuitRadius)), D("ROAMING_RADIUS", "Streifradius", "Roaming radius", Number(mob.RoamingRadius)),
                    D("ROAMING_IDLE_TIME", "Leerlauf beim Streifen", "Roaming idle time", Range(mob.RoamingIdleTimeMin, mob.RoamingIdleTimeMax, "s")),
                    D("DAMAGE_AGGRO_FACTOR", "Schadens-Aggrofaktor", "Damage aggro factor", Number(mob.DamageAggroFactor)), D("HEALING_AGGRO_FACTOR", "Heilungs-Aggrofaktor", "Healing aggro factor", Number(mob.HealingAggroFactor)),
                    D("SHIELD_AGGRO_FACTOR", "Schild-Aggrofaktor", "Shield aggro factor", Number(mob.ShieldAggroFactor)), D("AGGRO_DELAY_AFTER_SPAWN", "Aggroverzögerung nach Spawn", "Aggro delay after spawn", Unit(mob.AggroDelayAfterSpawn, "s"))],
                [D("RESPAWN_TIME", "Respawn-Zeit", "Respawn time", Range(mob.RespawnTimeSecondsMin, mob.RespawnTimeSecondsMax, "s")), D("MAX_CHARGES", "Max. Aufladungen", "Max charges", Integer(mob.MaxCharges)),
                    D("TIME_PER_CHARGE", "Zeit pro Aufladung", "Time per charge", Unit(mob.TimePerChargeSeconds, "s")), D("CHARGES_PER_CHARGE_UP", "Aufladungen pro Stufe", "Charges per charge-up", Integer(mob.ChargesPerChargeUp)),
                    D("CHARGE_UP_CHANCE", "Aufladungschance", "Charge-up chance", mob.ChargeUpChance is null ? "—" : (mob.ChargeUpChance.Value * 100).ToString("0.##", culture) + "%"),
                    D("IGNORE_DIFFICULTY_BONUS", "Schwierigkeitsbonus ignoriert", "Ignore difficulty bonus", Boolean(mob.IgnoreDifficultyBonus))]);
        }
        DashboardMobItem Summary(string key, Aggregate aggregate) => Item(mobs.FirstOrDefault(x => x.Mob.UniqueName!.Equals(key, StringComparison.OrdinalIgnoreCase)).Mob
            ?? new DashboardMobDefinition { UniqueName = key }, aggregate);
        var most = kills.OrderByDescending(x => x.Value.Kills).ThenByDescending(x => x.Value.Last).FirstOrDefault();
        var lastKill = kills.OrderByDescending(x => x.Value.Last).FirstOrDefault();
        var visible = mobs.Where(x => string.IsNullOrWhiteSpace(search) || culture.CompareInfo.IndexOf(x.Name, search, CompareOptions.IgnoreCase) >= 0
                || x.Mob.UniqueName!.Contains(search, StringComparison.OrdinalIgnoreCase) || (x.Mob.NameLocatag?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .Where(x => string.IsNullOrWhiteSpace(mobType) || string.Equals(x.Mob.MobTypeCategory, mobType, StringComparison.OrdinalIgnoreCase))
            .Where(x => string.IsNullOrWhiteSpace(faction) || string.Equals(x.Mob.Faction, faction, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => kills.GetValueOrDefault(x.Mob.UniqueName!)?.Kills ?? 0).ThenByDescending(x => kills.GetValueOrDefault(x.Mob.UniqueName!)?.Last ?? default)
            .ThenBy(x => x.Name, StringComparer.Create(culture, true)).Select(x => Item(x.Mob, kills.GetValueOrDefault(x.Mob.UniqueName!))).ToArray();
        var empty = new DashboardMobDefinition { UniqueName = "—" };
        return new(DashboardTimeBuckets.Metric(rows.Length, rows.Length, previous.Count(Valid), rangeHours),
            most.Key is null ? Item(empty) : Summary(most.Key, most.Value), lastKill.Key is null ? Item(empty) : Summary(lastKill.Key, lastKill.Value),
            visible, types, factions, search, mobType, faction, visible.Length.ToString("N0", culture));
    }
}
