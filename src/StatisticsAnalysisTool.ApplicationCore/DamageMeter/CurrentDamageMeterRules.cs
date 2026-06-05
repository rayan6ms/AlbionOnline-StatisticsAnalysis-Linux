using System.Security.Cryptography;
using System.Text;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public enum CurrentDamageType
{
    Unknown = 0,
    Physical = 1,
    Magic = 2,
    True = 3
}

public enum CurrentDamageEffectType
{
    Unknown = 0,
    Physical = 1,
    Magic = 2
}

public enum CurrentMobRankCategory
{
    Normal = 0,
    Elite = 1,
    Boss = 2
}

public static class CurrentDamageMeterRules
{
    public static CurrentMobRankCategory ResolveMobRankCategory(
        string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return CurrentMobRankCategory.Normal;
        }

        var normalized = uniqueName.ToUpperInvariant();
        if (normalized.Contains("_MINIBOSS", StringComparison.Ordinal)
            || normalized.Contains("ELITE", StringComparison.Ordinal))
        {
            return CurrentMobRankCategory.Elite;
        }

        return normalized.Contains("_BOSS", StringComparison.Ordinal)
            ? CurrentMobRankCategory.Boss
            : CurrentMobRankCategory.Normal;
    }

    public static CurrentDamageType ResolveDamageType(
        CurrentDamageEffectType effectType,
        bool? ignoresArmorAgainstPlayers,
        bool? ignoresArmorAgainstMobs,
        bool isMobTarget)
    {
        var ignoresArmor = isMobTarget
            ? ignoresArmorAgainstMobs
            : ignoresArmorAgainstPlayers;
        if (ignoresArmor == true)
        {
            return CurrentDamageType.True;
        }

        return MapEffectType(effectType);
    }

    public static CurrentDamageType ResolveDamageTypeFromSpell(
        int spellIndex,
        bool? ignoresArmorAgainstPlayers,
        bool? ignoresArmorAgainstMobs,
        CurrentDamageEffectType? damageEffectAgainstPlayers,
        CurrentDamageEffectType? damageEffectAgainstMobs)
    {
        if (spellIndex == 0)
        {
            return CurrentDamageType.Physical;
        }

        var playerType = ResolveForTarget(
            ignoresArmorAgainstPlayers,
            damageEffectAgainstPlayers);
        var mobType = ResolveForTarget(
            ignoresArmorAgainstMobs,
            damageEffectAgainstMobs);
        return playerType == mobType ? playerType : CurrentDamageType.Unknown;
    }

    public static long ComputePeakDps(long burstValue, int windowSeconds)
    {
        if (windowSeconds <= 0)
        {
            return 0;
        }

        return (long)Math.Round(
            (double)burstValue / windowSeconds,
            MidpointRounding.AwayFromZero);
    }

    public static string FormatTrackedFightDuration(TimeSpan duration)
    {
        var totalHours = (int)duration.TotalHours;
        if (totalHours > 0)
        {
            return $"{totalHours}h {duration.Minutes}m";
        }

        return duration.Minutes > 0
            ? $"{duration.Minutes}m {duration.Seconds}s"
            : $"{duration.Seconds}s";
    }

    public static Guid CreateLegacySnapshotId(
        DateTime timestamp,
        string? location,
        bool isAutoSave,
        int index)
    {
        var identity = FormattableString.Invariant(
            $"{timestamp.ToBinary()}|{location ?? string.Empty}|{isAutoSave}|{index}");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static CurrentDamageType ResolveForTarget(
        bool? ignoresArmor,
        CurrentDamageEffectType? effectType)
    {
        if (ignoresArmor == true)
        {
            return CurrentDamageType.True;
        }

        return effectType.HasValue
            ? MapEffectType(effectType.Value)
            : CurrentDamageType.Unknown;
    }

    private static CurrentDamageType MapEffectType(
        CurrentDamageEffectType effectType)
    {
        return effectType switch
        {
            CurrentDamageEffectType.Physical => CurrentDamageType.Physical,
            CurrentDamageEffectType.Magic => CurrentDamageType.Magic,
            _ => CurrentDamageType.Unknown
        };
    }
}
