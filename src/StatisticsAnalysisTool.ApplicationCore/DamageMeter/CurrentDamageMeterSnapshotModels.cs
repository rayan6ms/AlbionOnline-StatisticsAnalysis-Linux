using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public sealed class CurrentDamageMeterSnapshotIndexEntryDto
{
    public Guid Id { get; set; }
    public DateTime Timestamp { get; set; }
    public string Location { get; set; } = string.Empty;
    public bool IsAutoSave { get; set; }
}

public sealed class CurrentDamageMeterSnapshotDto
{
    public DateTime Timestamp { get; set; }
    public string Location { get; set; } = string.Empty;
    public bool IsAutoSave { get; set; }
    public List<CurrentDamageMeterSnapshotFragmentDto> DamageMeter { get; set; } = [];
    public List<CurrentMobDamageMeterFragmentDto> MobDamageMeter { get; set; } = [];
    public List<CurrentMobDamageMeterPlayerIdentityDto> MobDamageMeterPlayers { get; set; } = [];
    public CurrentDamageStatsSnapshotDto? DamageStats { get; set; }
    public CurrentDamageMeterYourStatsSnapshotDto? YourStats { get; set; }
    public Dictionary<DashboardContentType, CurrentDamageMeterContentSnapshotDto>
        ContentSnapshots { get; set; } = [];
}

public sealed class CurrentDamageMeterContentSnapshotDto
{
    public List<CurrentDamageMeterSnapshotFragmentDto> DamageMeter { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CurrentMobDamageMeterFragmentDto>? MobDamageMeter { get; set; }
    public CurrentDamageStatsSnapshotDto? DamageStats { get; set; }
    public CurrentDamageMeterYourStatsSnapshotDto? YourStats { get; set; }
}

public sealed class CurrentDamageMeterSnapshotFragmentDto
{
    public string Name { get; set; } = string.Empty;
    public Guid CauserGuid { get; set; }
    public TimeSpan CombatTime { get; set; }
    public long Damage { get; set; }
    public string? DamageShortString { get; set; }
    public double Dps { get; set; }
    public string? DpsString { get; set; }
    public double DamageInPercent { get; set; }
    public double DamagePercentage { get; set; }
    public long Heal { get; set; }
    public string? HealShortString { get; set; }
    public string? HpsString { get; set; }
    public double Hps { get; set; }
    public double HealInPercent { get; set; }
    public double HealPercentage { get; set; }
    public double OverhealedPercentageOfTotalHealing { get; set; }
    public long TakenDamage { get; set; }
    public string? TakenDamageShortString { get; set; }
    public double TakenDamageInPercent { get; set; }
    public double TakenDamagePercentage { get; set; }
    public List<CurrentSpellFragmentDto> Spells { get; set; } = [];
    public string? CauserMainHandItemUniqueName { get; set; }
    public string? ShopSubCategory { get; set; }
}

public sealed class CurrentSpellFragmentDto
{
    public int SpellIndex { get; set; }
    public int ItemIndex { get; set; }
    public string? UniqueName { get; set; }
    public long DamageHealValue { get; set; }
    public string? DamageHealShortString { get; set; }
    public string? Target { get; set; }
    public string? Category { get; set; }
    public int Ticks { get; set; }
    public double DamageInPercent { get; set; }
    public double DamagePercentage { get; set; }
    public int HealthChangeType { get; set; }
}

public sealed class CurrentMobDamageMeterFragmentDto
{
    public Guid MobInstanceId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long MobObjectId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
    public string UniqueName { get; set; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClusterName { get; set; }
    public long Damage { get; set; }
    public DateTime FirstAttackTime { get; set; }
    public TimeSpan CombatTime { get; set; }
    public DashboardContentType ContentType { get; set; }
    public string MapName { get; set; } = string.Empty;
    public int MapTier { get; set; } = -1;
    public List<CurrentMobDamageMeterPlayerDto> Players { get; set; } = [];
}

public sealed class CurrentMobDamageMeterPlayerDto
{
    public int PlayerId { get; set; }
    public TimeSpan CombatTime { get; set; }
    public long Damage { get; set; }
    public string CauserMainHandItemUniqueName { get; set; } = string.Empty;
    public List<CurrentMobDamageMeterSpellDto> Spells { get; set; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid CauserGuid { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
}

public sealed class CurrentMobDamageMeterPlayerIdentityDto
{
    public Guid CauserGuid { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class CurrentMobDamageMeterSpellDto
{
    public int SpellIndex { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ItemUniqueName { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ItemIndex { get; set; }
    public long DamageHealValue { get; set; }
    public int Ticks { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UniqueName { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Target { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }
}

public sealed class CurrentDamageStatsEntryDto
{
    public int Rank { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public long Value { get; init; }
    public double BarPercentage { get; init; }
    public double SharePercentage { get; init; }
    public string Detail { get; init; } = string.Empty;
}

public sealed class CurrentDamageTypeStatsEntryDto
{
    public int Rank { get; init; }
    public CurrentDamageType DamageType { get; init; }
    public long Value { get; init; }
    public double BarPercentage { get; init; }
    public double SharePercentage { get; init; }
}

public sealed class CurrentDamageSpellStatsEntryDto
{
    public int Rank { get; init; }
    public int SpellIndex { get; init; }
    public string UniqueName { get; init; } = string.Empty;
    public long Value { get; init; }
    public double BarPercentage { get; init; }
    public double SharePercentage { get; init; }
}

public sealed class CurrentDamageStatsSnapshotDto
{
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopSingleHits { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopSingleHeals { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopTotalDamage { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopEffectiveHealing { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopLastHits { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopMobKillContribution { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopOverheals { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopTakenDamage { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopBurstDamageFiveSeconds { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopBurstDamageTenSeconds { get; init; } = [];
    public IReadOnlyList<CurrentDamageStatsEntryDto> TopAttackedTargets { get; init; } = [];
    public IReadOnlyList<CurrentDamageTypeStatsEntryDto> DamageTypeTotals { get; init; } = [];
    public IReadOnlyList<CurrentDamageSpellStatsEntryDto> TopDamageSpells { get; init; } = [];
    public int TrackedFightCount { get; init; }
    public TimeSpan TrackedFightDuration { get; init; }
}

public sealed class CurrentDamageMeterYourStatsTopEntryDto
{
    public int Rank { get; init; }
    public string Name { get; init; } = string.Empty;
    public long Value { get; init; }
}

public sealed class CurrentDamageMeterYourStatsSnapshotDto
{
    private const string ZeroValue = "0";
    private const string ZeroPercent = "0.00%";
    private const string ZeroDuration = "0:00";

    public bool HasData { get; init; }
    public string TotalDamage { get; init; } = ZeroValue;
    public string TotalDps { get; init; } = ZeroValue;
    public string PeakDpsThreeSeconds { get; init; } = ZeroValue;
    public string PeakDpsFiveSeconds { get; init; } = ZeroValue;
    public string PeakDpsTenSeconds { get; init; } = ZeroValue;
    public string BiggestHit { get; init; } = ZeroValue;
    public string PveDamage { get; init; } = ZeroValue;
    public string PvpDamage { get; init; } = ZeroValue;
    public string TotalHealing { get; init; } = ZeroValue;
    public string EffectiveHealing { get; init; } = ZeroValue;
    public string OverhealPercent { get; init; } = ZeroPercent;
    public IReadOnlyList<CurrentDamageMeterYourStatsTopEntryDto> TopHealingTargets { get; init; } = [];
    public string DamageTaken { get; init; } = ZeroValue;
    public string Dtps { get; init; } = ZeroValue;
    public IReadOnlyList<CurrentDamageMeterYourStatsTopEntryDto> TopDamageTakenBySpell { get; init; } = [];
    public string CombatTime { get; init; } = ZeroDuration;
    public string FightCount { get; init; } = ZeroValue;
    public string AverageFightDuration { get; init; } = ZeroDuration;
}

public static class CurrentDamageMeterSnapshotMigration
{
    public static void Migrate(
        IEnumerable<CurrentDamageMeterSnapshotDto>? snapshots,
        Func<int, string?>? resolveItemUniqueName = null)
    {
        if (snapshots is null)
        {
            return;
        }

        foreach (var snapshot in snapshots)
        {
            Migrate(snapshot, resolveItemUniqueName);
        }
    }

    public static void Migrate(
        CurrentDamageMeterSnapshotDto? snapshot,
        Func<int, string?>? resolveItemUniqueName = null)
    {
        if (snapshot is null)
        {
            return;
        }

        var migratedMobs = new List<CurrentMobDamageMeterFragmentDto>();
        var knownMobs = new HashSet<MobIdentity>();
        AddMobs(migratedMobs, knownMobs, snapshot.MobDamageMeter);

        foreach (var contentSnapshot in snapshot.ContentSnapshots ?? [])
        {
            AddMobs(
                migratedMobs,
                knownMobs,
                contentSnapshot.Value?.MobDamageMeter,
                contentSnapshot.Key);
            if (contentSnapshot.Value is not null)
            {
                contentSnapshot.Value.MobDamageMeter = null;
            }
        }

        snapshot.MobDamageMeter = migratedMobs;
        MigratePlayers(snapshot, resolveItemUniqueName);
    }

    private static void AddMobs(
        ICollection<CurrentMobDamageMeterFragmentDto> target,
        ISet<MobIdentity> knownMobs,
        IEnumerable<CurrentMobDamageMeterFragmentDto>? mobs,
        DashboardContentType? contentType = null)
    {
        if (mobs is null)
        {
            return;
        }

        foreach (var mob in mobs)
        {
            if (mob is null)
            {
                continue;
            }

            if (contentType.HasValue)
            {
                mob.ContentType = contentType.Value;
            }

            if (string.IsNullOrWhiteSpace(mob.MapName))
            {
                mob.MapName = mob.ClusterName ?? string.Empty;
            }

            if (knownMobs.Add(CreateMobIdentity(mob)))
            {
                target.Add(mob);
            }
        }
    }

    private static MobIdentity CreateMobIdentity(
        CurrentMobDamageMeterFragmentDto mob)
    {
        return mob.MobInstanceId != Guid.Empty
            ? new MobIdentity(
                mob.MobInstanceId,
                0,
                mob.ContentType,
                default,
                string.Empty,
                string.Empty)
            : new MobIdentity(
                Guid.Empty,
                mob.MobObjectId,
                mob.ContentType,
                mob.FirstAttackTime,
                mob.UniqueName ?? string.Empty,
                mob.MapName ?? string.Empty);
    }

    private static void MigratePlayers(
        CurrentDamageMeterSnapshotDto snapshot,
        Func<int, string?>? resolveItemUniqueName)
    {
        snapshot.MobDamageMeterPlayers ??= [];
        var playerIds = new Dictionary<PlayerIdentity, int>();

        for (var index = 0; index < snapshot.MobDamageMeterPlayers.Count; index++)
        {
            var player = snapshot.MobDamageMeterPlayers[index];
            playerIds.TryAdd(
                CreatePlayerIdentity(player.CauserGuid, player.Name),
                index + 1);
        }

        foreach (var mob in snapshot.MobDamageMeter)
        {
            foreach (var player in mob.Players ?? [])
            {
                if (player.PlayerId > 0
                    && player.PlayerId <= snapshot.MobDamageMeterPlayers.Count)
                {
                    continue;
                }

                var identity = CreatePlayerIdentity(
                    player.CauserGuid,
                    player.Name);
                if (!playerIds.TryGetValue(identity, out var playerId))
                {
                    snapshot.MobDamageMeterPlayers.Add(
                        new CurrentMobDamageMeterPlayerIdentityDto
                        {
                            CauserGuid = player.CauserGuid,
                            Name = player.Name ?? string.Empty
                        });
                    playerId = snapshot.MobDamageMeterPlayers.Count;
                    playerIds.Add(identity, playerId);
                }

                player.PlayerId = playerId;
            }

            MigrateSpellItems(mob, resolveItemUniqueName);
        }
    }

    private static void MigrateSpellItems(
        CurrentMobDamageMeterFragmentDto mob,
        Func<int, string?>? resolveItemUniqueName)
    {
        if (resolveItemUniqueName is null)
        {
            return;
        }

        foreach (var player in mob.Players ?? [])
        {
            foreach (var spell in player.Spells ?? [])
            {
                if (!string.IsNullOrWhiteSpace(spell.ItemUniqueName)
                    || spell.ItemIndex <= 0)
                {
                    continue;
                }

                spell.ItemUniqueName = resolveItemUniqueName(spell.ItemIndex);
            }
        }
    }

    private static PlayerIdentity CreatePlayerIdentity(
        Guid causerGuid,
        string? name)
    {
        return causerGuid != Guid.Empty
            ? new PlayerIdentity(causerGuid, string.Empty)
            : new PlayerIdentity(
                Guid.Empty,
                name?.Trim().ToUpperInvariant() ?? string.Empty);
    }

    private readonly record struct MobIdentity(
        Guid MobInstanceId,
        long MobObjectId,
        DashboardContentType ContentType,
        DateTime FirstAttackTime,
        string UniqueName,
        string MapName);

    private readonly record struct PlayerIdentity(Guid CauserGuid, string Name);
}
