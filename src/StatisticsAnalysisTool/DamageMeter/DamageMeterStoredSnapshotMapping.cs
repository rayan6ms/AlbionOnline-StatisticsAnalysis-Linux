using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Enumerations;
using System.Linq;

namespace StatisticsAnalysisTool.DamageMeter;

public static class DamageMeterStoredSnapshotMapping
{
    public static DamageMeterStoredSnapshot ToStored(
        DamageMeterSnapshot snapshot)
    {
        return new DamageMeterStoredSnapshot
        {
            Timestamp = snapshot.Timestamp,
            Location = snapshot.Location ?? string.Empty,
            IsAutoSave = snapshot.IsAutoSave,
            DamageMeter = (snapshot.DamageMeter ?? [])
                .Select(ToStored)
                .ToArray(),
            DamageStats = ToStored(snapshot.DamageStats),
            YourStats = ToStored(snapshot.YourStats)
        };
    }

    public static DamageMeterSnapshot ToWindows(
        DamageMeterStoredSnapshot snapshot)
    {
        return new DamageMeterSnapshot
        {
            Timestamp = snapshot.Timestamp,
            Location = snapshot.Location ?? string.Empty,
            IsAutoSave = snapshot.IsAutoSave,
            DamageMeter = (snapshot.DamageMeter ?? [])
                .Select(ToWindows)
                .ToList(),
            DamageStats = ToWindows(snapshot.DamageStats),
            YourStats = ToWindows(snapshot.YourStats)
        };
    }

    private static DamageMeterStoredPlayer ToStored(
        DamageMeterSnapshotFragment player)
    {
        return new DamageMeterStoredPlayer
        {
            Name = player.Name ?? string.Empty,
            CauserGuid = player.CauserGuid,
            CombatTime = player.CombatTime,
            Damage = player.Damage,
            DamageShortString = player.DamageShortString ?? string.Empty,
            Dps = player.Dps,
            DpsString = player.DpsString ?? string.Empty,
            DamageInPercent = player.DamageInPercent,
            DamagePercentage = player.DamagePercentage,
            Heal = player.Heal,
            HealShortString = player.HealShortString ?? string.Empty,
            HpsString = player.HpsString ?? string.Empty,
            Hps = player.Hps,
            HealInPercent = player.HealInPercent,
            HealPercentage = player.HealPercentage,
            OverhealedPercentageOfTotalHealing =
                player.OverhealedPercentageOfTotalHealing,
            TakenDamage = player.TakenDamage,
            TakenDamageShortString =
                player.TakenDamageShortString ?? string.Empty,
            TakenDamageInPercent = player.TakenDamageInPercent,
            TakenDamagePercentage = player.TakenDamagePercentage,
            Spells = (player.Spells ?? [])
                .Select(ToStored)
                .ToArray(),
            CauserMainHandItemUniqueName =
                player.CauserMainHandItemUniqueName ?? string.Empty,
            ShopSubCategory = player.ShopSubCategory ?? string.Empty
        };
    }

    private static DamageMeterSnapshotFragment ToWindows(
        DamageMeterStoredPlayer player)
    {
        return new DamageMeterSnapshotFragment
        {
            Name = player.Name ?? string.Empty,
            CauserGuid = player.CauserGuid,
            CombatTime = player.CombatTime,
            Damage = player.Damage,
            DamageShortString = player.DamageShortString ?? string.Empty,
            Dps = player.Dps,
            DpsString = player.DpsString ?? string.Empty,
            DamageInPercent = player.DamageInPercent,
            DamagePercentage = player.DamagePercentage,
            Heal = player.Heal,
            Hps = player.Hps,
            HealInPercent = player.HealInPercent,
            HealPercentage = player.HealPercentage,
            OverhealedPercentageOfTotalHealing =
                player.OverhealedPercentageOfTotalHealing,
            TakenDamage = player.TakenDamage,
            TakenDamageInPercent = player.TakenDamageInPercent,
            TakenDamagePercentage = player.TakenDamagePercentage,
            Spells = (player.Spells ?? [])
                .Select(ToWindows)
                .ToList(),
            CauserMainHandItemUniqueName =
                player.CauserMainHandItemUniqueName ?? string.Empty,
            ShopSubCategory = player.ShopSubCategory ?? string.Empty
        };
    }

    private static DamageMeterStoredSpell ToStored(
        SpellsSnapshotFragment spell)
    {
        return new DamageMeterStoredSpell
        {
            SpellIndex = spell.SpellIndex,
            ItemIndex = spell.ItemIndex,
            UniqueName = spell.UniqueName ?? string.Empty,
            DamageHealValue = spell.DamageHealValue,
            DamageHealShortString =
                spell.DamageHealShortString ?? string.Empty,
            Target = spell.Target ?? string.Empty,
            Category = spell.Category ?? string.Empty,
            Ticks = spell.Ticks,
            DamageInPercent = spell.DamageInPercent,
            DamagePercentage = spell.DamagePercentage,
            HealthChangeType = (int) spell.HealthChangeType
        };
    }

    private static SpellsSnapshotFragment ToWindows(
        DamageMeterStoredSpell spell)
    {
        return new SpellsSnapshotFragment
        {
            SpellIndex = spell.SpellIndex,
            ItemIndex = spell.ItemIndex,
            UniqueName = spell.UniqueName ?? string.Empty,
            DamageHealValue = spell.DamageHealValue,
            DamageHealShortString =
                spell.DamageHealShortString ?? string.Empty,
            Target = spell.Target ?? string.Empty,
            Category = spell.Category ?? string.Empty,
            Ticks = spell.Ticks,
            DamageInPercent = spell.DamageInPercent,
            DamagePercentage = spell.DamagePercentage,
            HealthChangeType = spell.HealthChangeType == 1
                ? HealthChangeType.Heal
                : HealthChangeType.Damage
        };
    }

    private static DamageMeterStoredTopStatistics ToStored(
        DamageStatsSnapshot snapshot)
    {
        snapshot ??= DamageStatsSnapshot.Empty;
        return new DamageMeterStoredTopStatistics
        {
            TopSingleHits = snapshot.TopSingleHits.Select(ToStored).ToArray(),
            TopSingleHeals =
                snapshot.TopSingleHeals.Select(ToStored).ToArray(),
            TopLastHits = snapshot.TopLastHits.Select(ToStored).ToArray(),
            TopOverheals = snapshot.TopOverheals.Select(ToStored).ToArray(),
            TopTakenDamage =
                snapshot.TopTakenDamage.Select(ToStored).ToArray(),
            TopBurstDamageFiveSeconds = snapshot
                .TopBurstDamageFiveSeconds.Select(ToStored).ToArray(),
            TopBurstDamageTenSeconds = snapshot
                .TopBurstDamageTenSeconds.Select(ToStored).ToArray(),
            TopAttackedTargets =
                snapshot.TopAttackedTargets.Select(ToStored).ToArray()
        };
    }

    public static DamageStatsSnapshot ToWindows(
        DamageMeterStoredTopStatistics snapshot)
    {
        snapshot ??= new DamageMeterStoredTopStatistics();
        return new DamageStatsSnapshot
        {
            TopSingleHits = snapshot.TopSingleHits.Select(ToWindows).ToArray(),
            TopSingleHeals =
                snapshot.TopSingleHeals.Select(ToWindows).ToArray(),
            TopLastHits = snapshot.TopLastHits.Select(ToWindows).ToArray(),
            TopOverheals = snapshot.TopOverheals.Select(ToWindows).ToArray(),
            TopTakenDamage =
                snapshot.TopTakenDamage.Select(ToWindows).ToArray(),
            TopBurstDamageFiveSeconds = snapshot
                .TopBurstDamageFiveSeconds.Select(ToWindows).ToArray(),
            TopBurstDamageTenSeconds = snapshot
                .TopBurstDamageTenSeconds.Select(ToWindows).ToArray(),
            TopAttackedTargets =
                snapshot.TopAttackedTargets.Select(ToWindows).ToArray()
        };
    }

    private static DamageMeterStoredTopEntry ToStored(
        DamageStatsEntry entry)
    {
        return new DamageMeterStoredTopEntry
        {
            Rank = entry.Rank,
            PlayerName = entry.PlayerName ?? string.Empty,
            Value = entry.Value,
            Detail = entry.Detail ?? string.Empty
        };
    }

    private static DamageStatsEntry ToWindows(
        DamageMeterStoredTopEntry entry)
    {
        return new DamageStatsEntry
        {
            Rank = entry.Rank,
            PlayerName = entry.PlayerName ?? string.Empty,
            Value = entry.Value,
            Detail = entry.Detail ?? string.Empty
        };
    }

    private static DamageMeterStoredYourStats ToStored(
        DamageMeterYourStatsSnapshot snapshot)
    {
        snapshot ??= DamageMeterYourStatsSnapshot.Empty;
        return new DamageMeterStoredYourStats
        {
            HasData = snapshot.HasData,
            TotalDamage = snapshot.TotalDamage,
            TotalDps = snapshot.TotalDps,
            PeakDpsThreeSeconds = snapshot.PeakDpsThreeSeconds,
            PeakDpsFiveSeconds = snapshot.PeakDpsFiveSeconds,
            PeakDpsTenSeconds = snapshot.PeakDpsTenSeconds,
            BiggestHit = snapshot.BiggestHit,
            PveDamage = snapshot.PveDamage,
            PvpDamage = snapshot.PvpDamage,
            TotalHealing = snapshot.TotalHealing,
            EffectiveHealing = snapshot.EffectiveHealing,
            OverhealPercent = snapshot.OverhealPercent,
            TopHealingTargets = snapshot.TopHealingTargets
                .Select(ToStored)
                .ToArray(),
            DamageTaken = snapshot.DamageTaken,
            Dtps = snapshot.Dtps,
            TopDamageTakenBySpell = snapshot.TopDamageTakenBySpell
                .Select(ToStored)
                .ToArray(),
            CombatTime = snapshot.CombatTime,
            FightCount = snapshot.FightCount,
            AverageFightDuration = snapshot.AverageFightDuration
        };
    }

    public static DamageMeterYourStatsSnapshot ToWindows(
        DamageMeterStoredYourStats snapshot)
    {
        snapshot ??= new DamageMeterStoredYourStats();
        return new DamageMeterYourStatsSnapshot
        {
            HasData = snapshot.HasData,
            TotalDamage = snapshot.TotalDamage,
            TotalDps = snapshot.TotalDps,
            PeakDpsThreeSeconds = snapshot.PeakDpsThreeSeconds,
            PeakDpsFiveSeconds = snapshot.PeakDpsFiveSeconds,
            PeakDpsTenSeconds = snapshot.PeakDpsTenSeconds,
            BiggestHit = snapshot.BiggestHit,
            PveDamage = snapshot.PveDamage,
            PvpDamage = snapshot.PvpDamage,
            TotalHealing = snapshot.TotalHealing,
            EffectiveHealing = snapshot.EffectiveHealing,
            OverhealPercent = snapshot.OverhealPercent,
            TopHealingTargets = snapshot.TopHealingTargets
                .Select(ToWindows)
                .ToArray(),
            DamageTaken = snapshot.DamageTaken,
            Dtps = snapshot.Dtps,
            TopDamageTakenBySpell = snapshot.TopDamageTakenBySpell
                .Select(ToWindows)
                .ToArray(),
            CombatTime = snapshot.CombatTime,
            FightCount = snapshot.FightCount,
            AverageFightDuration = snapshot.AverageFightDuration
        };
    }

    private static DamageMeterStoredYourStatsTopEntry ToStored(
        DamageMeterYourStatsTopEntry entry)
    {
        return new DamageMeterStoredYourStatsTopEntry
        {
            Rank = entry.Rank,
            Name = entry.Name ?? string.Empty,
            Value = entry.Value
        };
    }

    private static DamageMeterYourStatsTopEntry ToWindows(
        DamageMeterStoredYourStatsTopEntry entry)
    {
        return new DamageMeterYourStatsTopEntry
        {
            Rank = entry.Rank,
            Name = entry.Name ?? string.Empty,
            Value = entry.Value
        };
    }
}
