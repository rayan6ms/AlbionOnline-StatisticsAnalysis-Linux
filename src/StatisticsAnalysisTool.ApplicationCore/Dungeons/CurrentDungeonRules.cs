using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public static class CurrentDungeonRules
{
    public const int RetentionYears = 2;

    private const double RandomDungeonLevelZeroUpperHpFactor = 1.08d;
    private const double RandomDungeonLevelOneUpperHpFactor = 1.26d;
    private const double RandomDungeonLevelTwoUpperHpFactor = 1.47d;
    private const double RandomDungeonLevelThreeUpperHpFactor = 1.71d;
    private const double RandomDungeonLevelFourUpperHpFactor = 2d;

    private static readonly double[] RandomDungeonLootFactors =
        [1d, 1.4268d, 1.8768d, 2.4332d, 3.1832d];

    public static CurrentDungeonMode GetDungeonMode(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return CurrentDungeonMode.Unknown;
        }

        if (value.Contains("HD_SHRINE_WRATH_BUFF", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.AbyssalDepths;
        }

        if (value.Contains("CORRUPTED", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.Corrupted;
        }

        if (value.Contains("STATIC_", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.StaticDungeon;
        }

        if (value.Contains("HELL_", StringComparison.Ordinal)
            || value.Contains("HELLGATE", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.HellGate;
        }

        if (value.Contains("_SOLO_", StringComparison.Ordinal)
            || value.Contains(
                "GENERAL_SHRINE_COMBAT_BUFF",
                StringComparison.Ordinal))
        {
            return CurrentDungeonMode.Solo;
        }

        if (value.Contains("_VETERAN_", StringComparison.Ordinal)
            || value.Contains("_HALLOWEEN", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.Standard;
        }

        if (value.Contains("AVALON", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.Avalon;
        }

        return CurrentDungeonMode.Unknown;
    }

    public static CurrentDungeonMode GetDungeonMode(params string?[]? values)
    {
        if (values is null)
        {
            return CurrentDungeonMode.Unknown;
        }

        foreach (var value in values)
        {
            var mode = GetDungeonMode(value);
            if (mode != CurrentDungeonMode.Unknown)
            {
                return mode;
            }
        }

        return CurrentDungeonMode.Unknown;
    }

    public static CurrentDungeonMode GetRandomDungeonModeFromExit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return CurrentDungeonMode.Unknown;
        }

        if (value.Contains("AVALON", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.Avalon;
        }

        if (value.Contains("_SOLO", StringComparison.Ordinal))
        {
            return CurrentDungeonMode.Solo;
        }

        return GetDungeonTierFromExit(value) != CurrentDungeonTier.Unknown
            ? CurrentDungeonMode.Standard
            : CurrentDungeonMode.Unknown;
    }

    public static CurrentDungeonTier GetDungeonTierFromExit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || value.Length < 2
            || value[0] != 'T'
            || !int.TryParse(value.AsSpan(1, 1), out var tier)
            || tier is < 1 or > 8)
        {
            return CurrentDungeonTier.Unknown;
        }

        return (CurrentDungeonTier)tier;
    }

    public static double GetDungeonMobHitPointsFactor(string? dungeonType)
    {
        var quality = GetBlackZoneQuality(dungeonType);
        return quality > 1 ? 1d + (quality - 1) * 0.05d : 1d;
    }

    public static double GetDungeonZoneLootFactor(string? dungeonType)
    {
        var quality = GetBlackZoneQuality(dungeonType);
        if (quality > 0)
        {
            return 2.4d + quality * 0.2d;
        }

        if (dungeonType?.Contains("BLACK", StringComparison.Ordinal) == true)
        {
            return 2.6d;
        }

        if (dungeonType?.Contains("ORANGE", StringComparison.Ordinal) == true)
        {
            return 1.8d;
        }

        if (dungeonType?.Contains("RED", StringComparison.Ordinal) == true)
        {
            return 2.25d;
        }

        if (dungeonType?.Contains("YELLOW", StringComparison.Ordinal) == true)
        {
            return 1.33d;
        }

        if (dungeonType?.Contains("SAFE", StringComparison.Ordinal) == true
            || dungeonType?.Contains("BLUE", StringComparison.Ordinal) == true)
        {
            return 1.25d;
        }

        return 0d;
    }

    public static int GetDungeonLevelFromLootFactor(
        double combinedLootFactor,
        double zoneLootFactor)
    {
        if (combinedLootFactor <= 0d || zoneLootFactor <= 0d)
        {
            return -1;
        }

        var dungeonLootFactor = combinedLootFactor / zoneLootFactor;
        for (var level = 0; level < RandomDungeonLootFactors.Length; level++)
        {
            if (Math.Abs(dungeonLootFactor - RandomDungeonLootFactors[level])
                < 0.001d)
            {
                return level;
            }
        }

        return -1;
    }

    public static CurrentDungeonFaction GetFaction(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return CurrentDungeonFaction.Unknown;
        }

        if (value.Contains(
                "HIGHLAND_DEAD_DNG_HELL_BUFFSHRINE",
                StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.AbyssalDepths;
        }

        if (value.Contains("HELLGATE", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.HellGate;
        }

        if (value.Contains("CORRUPTED", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.Corrupted;
        }

        if (value.Contains("KEEPER", StringComparison.Ordinal)
            || value.Contains("DNG-KPR", StringComparison.Ordinal)
            || value.Contains("_KPR_", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.Keeper;
        }

        if (value.Contains("HERETIC", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.Heretic;
        }

        if (value.Contains("MORGANA", StringComparison.Ordinal)
            || value.Contains("DNG-MOR", StringComparison.Ordinal)
            || value.Contains("_MOR_", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.Morgana;
        }

        if (value.Contains("UNDEAD", StringComparison.Ordinal)
            || value.Contains("DNG-UND", StringComparison.Ordinal)
            || value.Contains("_UND_", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.Undead;
        }

        if (value.Contains("AVALON", StringComparison.Ordinal))
        {
            return CurrentDungeonFaction.Avalon;
        }

        return CurrentDungeonFaction.Unknown;
    }

    public static CurrentDungeonFaction GetFaction(params string?[]? values)
    {
        if (values is null)
        {
            return CurrentDungeonFaction.Unknown;
        }

        foreach (var value in values)
        {
            var faction = GetFaction(value);
            if (faction != CurrentDungeonFaction.Unknown)
            {
                return faction;
            }
        }

        return CurrentDungeonFaction.Unknown;
    }

    public static CurrentDungeonEventType GetDungeonEventType(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return CurrentDungeonEventType.Unknown;
        }

        if (value.Contains("SHRINE_COMBAT", StringComparison.Ordinal))
        {
            return CurrentDungeonEventType.CombatShrine;
        }

        if (value.Contains("SHRINE_SILVER", StringComparison.Ordinal))
        {
            return CurrentDungeonEventType.SilverShrine;
        }

        if (value.Contains("SHRINE_FAME", StringComparison.Ordinal))
        {
            return CurrentDungeonEventType.FameShrine;
        }

        if (value.Contains("BOOKCHEST", StringComparison.Ordinal))
        {
            return CurrentDungeonEventType.BookChest;
        }

        if (value.Contains("CHEST", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            || value.Contains("HELL_STD_PVP", StringComparison.Ordinal)
            || value.Contains("HELL_HRD_PVP", StringComparison.Ordinal)
            || value.Contains("HELL_STD_PVE", StringComparison.Ordinal)
            || value.Contains("HELL_HRD_PVE", StringComparison.Ordinal)
            || value.Contains("HD_DEMON_", StringComparison.Ordinal)
            || value.Contains(
                "HIGHLAND_DEAD_DNG_HELL_CHEST",
                StringComparison.Ordinal)
            || value.Contains("TREASURE_", StringComparison.Ordinal)
            || value.StartsWith("STATIC_", StringComparison.Ordinal))
        {
            return CurrentDungeonEventType.Chest;
        }

        return CurrentDungeonEventType.Unknown;
    }

    public static bool IsRandomDungeonLootChest(
        string? value,
        CurrentDungeonMode mode)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return mode switch
        {
            CurrentDungeonMode.Solo =>
                value.Contains("_SOLO_CHEST_", StringComparison.Ordinal),
            CurrentDungeonMode.Standard =>
                value.Contains("_VETERAN_CHEST_", StringComparison.Ordinal)
                || value.Contains("HALLOWEEN", StringComparison.Ordinal),
            CurrentDungeonMode.Avalon =>
                value.Contains("AVALON_ELITE", StringComparison.Ordinal),
            _ => false
        };
    }

    public static CurrentDungeonTreasureRarity GetChestRarity(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return CurrentDungeonTreasureRarity.Unknown;
        }

        if (value.Contains("_STANDARD", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("STANDARD", StringComparison.Ordinal))
        {
            return CurrentDungeonTreasureRarity.Common;
        }

        if (value.Contains("_UNCOMMON", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("UNCOMMON", StringComparison.Ordinal))
        {
            return CurrentDungeonTreasureRarity.Uncommon;
        }

        if (value.Contains("_RARE", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("RARE", StringComparison.Ordinal))
        {
            return CurrentDungeonTreasureRarity.Rare;
        }

        if (value.Contains("LEGENDARY", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("LEGENDARY", StringComparison.Ordinal))
        {
            return CurrentDungeonTreasureRarity.Legendary;
        }

        return CurrentDungeonTreasureRarity.Unknown;
    }

    public static bool IsBossChest(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var isDragonAreaChest =
            value.StartsWith("DRAGON_AREA_", StringComparison.Ordinal)
            && value.Contains("_CHEST_", StringComparison.Ordinal);
        return isDragonAreaChest
               || !value.Contains("BOSS_BUFF", StringComparison.Ordinal)
               && value.Contains("BOSS", StringComparison.Ordinal)
               || value.Contains("BOSSLAIR", StringComparison.Ordinal);
    }

    public static CurrentDungeonShrineBuff GetShrineBuff(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return CurrentDungeonShrineBuff.Unknown;
        }

        if (value.Contains("SILVER", StringComparison.Ordinal))
        {
            return CurrentDungeonShrineBuff.Silver;
        }

        if (value.Contains("FAME", StringComparison.Ordinal))
        {
            return CurrentDungeonShrineBuff.Fame;
        }

        if (value.Contains("COMBAT", StringComparison.Ordinal))
        {
            return CurrentDungeonShrineBuff.Combat;
        }

        return CurrentDungeonShrineBuff.Unknown;
    }

    public static CurrentDungeonShrineType GetShrineType(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return CurrentDungeonShrineType.Unknown;
        }

        if (!value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("STANDARD", StringComparison.Ordinal))
        {
            return CurrentDungeonShrineType.Standard;
        }

        if (value.Contains("COMBAT", StringComparison.Ordinal))
        {
            return CurrentDungeonShrineType.Combat;
        }

        return CurrentDungeonShrineType.Unknown;
    }

    public static CurrentDungeonDragonAreaPortalSize
        ResolveDragonAreaPortalSize(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName)
            || !uniqueName.StartsWith(
                "DRAGON_AREA_",
                StringComparison.Ordinal))
        {
            return CurrentDungeonDragonAreaPortalSize.Unknown;
        }

        if (uniqueName.Contains("_SMALL", StringComparison.Ordinal)
            || uniqueName.Contains("_CHEST_SOLO", StringComparison.Ordinal))
        {
            return CurrentDungeonDragonAreaPortalSize.Small;
        }

        if (uniqueName.Contains("_MEDIUM", StringComparison.Ordinal)
            || uniqueName.Contains(
                "_CHEST_VETERAN",
                StringComparison.Ordinal))
        {
            return CurrentDungeonDragonAreaPortalSize.Medium;
        }

        if (uniqueName.Contains("_LARGE", StringComparison.Ordinal)
            || uniqueName.Contains("_CHEST_ELITE", StringComparison.Ordinal))
        {
            return CurrentDungeonDragonAreaPortalSize.Large;
        }

        return CurrentDungeonDragonAreaPortalSize.Unknown;
    }

    public static CurrentDungeonMistsType ResolveMistsType(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return CurrentDungeonMistsType.Unknown;
        }

        if (uniqueName.StartsWith("MISTS_SOLO_", StringComparison.Ordinal))
        {
            return CurrentDungeonMistsType.Solo;
        }

        return uniqueName.StartsWith("MISTS_DUO_", StringComparison.Ordinal)
            ? CurrentDungeonMistsType.Duo
            : CurrentDungeonMistsType.Unknown;
    }

    public static CurrentDungeonMistsRarity ResolveMistsRarity(int value)
    {
        return value switch
        {
            0 => CurrentDungeonMistsRarity.Common,
            1 => CurrentDungeonMistsRarity.Uncommon,
            2 => CurrentDungeonMistsRarity.Rare,
            3 => CurrentDungeonMistsRarity.Epic,
            4 => CurrentDungeonMistsRarity.Legendary,
            _ => CurrentDungeonMistsRarity.Unknown
        };
    }

    public static CurrentDungeonTreasureRarity ResolveOpenedChestRarity(
        CurrentDungeonMode mode,
        CurrentDungeonTreasureRarity registeredRarity,
        CurrentDungeonTreasureRarity networkRarity)
    {
        if (networkRarity != CurrentDungeonTreasureRarity.Unknown)
        {
            return networkRarity;
        }

        if (registeredRarity != CurrentDungeonTreasureRarity.Unknown)
        {
            return registeredRarity;
        }

        return mode == CurrentDungeonMode.DragonArea
            ? CurrentDungeonTreasureRarity.Common
            : CurrentDungeonTreasureRarity.Unknown;
    }

    public static bool IsReliableRandomDungeonTierMob(MobCatalogEntry? mob)
    {
        if (mob is null
            || mob.Tier is < 1 or > 8
            || string.IsNullOrWhiteSpace(mob.UniqueName))
        {
            return false;
        }

        var uniqueName = mob.UniqueName.ToUpperInvariant();
        if (!uniqueName.Contains("_MOB_RD_", StringComparison.Ordinal))
        {
            return false;
        }

        return !uniqueName.Contains("_BOSS", StringComparison.Ordinal)
               && !uniqueName.Contains("_MINIBOSS", StringComparison.Ordinal)
               && !uniqueName.Contains("_SUMMON", StringComparison.Ordinal)
               && !uniqueName.Contains("_UNATTACKABLE", StringComparison.Ordinal)
               && !uniqueName.Contains("_TRAP", StringComparison.Ordinal);
    }

    public static CurrentDungeonTier GetMobTier(
        MobCatalog mobCatalog,
        int mobIndex)
    {
        ArgumentNullException.ThrowIfNull(mobCatalog);
        var tier = mobCatalog.GetByInGameIndexOrDefault(mobIndex)?.Tier ?? 0;
        return tier is >= 1 and <= 8
            ? (CurrentDungeonTier)tier
            : CurrentDungeonTier.Unknown;
    }

    public static CurrentDungeonTier GetRandomDungeonMobTier(
        MobCatalog mobCatalog,
        int mobIndex)
    {
        ArgumentNullException.ThrowIfNull(mobCatalog);
        var mob = mobCatalog.GetByInGameIndexOrDefault(mobIndex);
        return IsReliableRandomDungeonTierMob(mob)
            ? (CurrentDungeonTier)mob!.Tier
            : CurrentDungeonTier.Unknown;
    }

    public static int GetRandomDungeonMobLevel(
        MobCatalog mobCatalog,
        int mobIndex,
        double inGameHitPointsMax,
        double zoneHitPointsFactor = 1d)
    {
        ArgumentNullException.ThrowIfNull(mobCatalog);
        var mob = mobCatalog.GetByInGameIndexOrDefault(mobIndex);
        if (!IsReliableRandomDungeonTierMob(mob)
            || mob!.HitPointsMax <= 0d
            || inGameHitPointsMax <= 0d
            || zoneHitPointsFactor <= 0d)
        {
            return -1;
        }

        var dungeonHitPointsFactor =
            inGameHitPointsMax / zoneHitPointsFactor / mob.HitPointsMax;
        return dungeonHitPointsFactor switch
        {
            < RandomDungeonLevelZeroUpperHpFactor => 0,
            < RandomDungeonLevelOneUpperHpFactor => 1,
            < RandomDungeonLevelTwoUpperHpFactor => 2,
            < RandomDungeonLevelThreeUpperHpFactor => 3,
            <= RandomDungeonLevelFourUpperHpFactor => 4,
            _ => -1
        };
    }

    public static bool IsValidPersistedMode(CurrentDungeonMode mode)
    {
        return mode is CurrentDungeonMode.Solo
            or CurrentDungeonMode.Standard
            or CurrentDungeonMode.Avalon
            or CurrentDungeonMode.Corrupted
            or CurrentDungeonMode.HellGate
            or CurrentDungeonMode.Expedition
            or CurrentDungeonMode.Mists
            or CurrentDungeonMode.MistsDungeon
            or CurrentDungeonMode.AbyssalDepths
            or CurrentDungeonMode.DragonArea
            or CurrentDungeonMode.StaticDungeon;
    }

    public static bool IsExpired(
        DateTime enterDungeonFirstTimeUtc,
        DateTime utcNow)
    {
        return enterDungeonFirstTimeUtc < utcNow.AddYears(-RetentionYears);
    }

    public static bool SupportsTierFilter(CurrentDungeonMode mode)
    {
        return mode is CurrentDungeonMode.Unknown
            or CurrentDungeonMode.Solo
            or CurrentDungeonMode.Standard
            or CurrentDungeonMode.Avalon
            or CurrentDungeonMode.Mists
            or CurrentDungeonMode.MistsDungeon
            or CurrentDungeonMode.AbyssalDepths
            or CurrentDungeonMode.StaticDungeon;
    }

    public static bool SupportsEnchantmentFilter(CurrentDungeonMode mode)
    {
        return mode is CurrentDungeonMode.Unknown
            or CurrentDungeonMode.Solo
            or CurrentDungeonMode.Standard
            or CurrentDungeonMode.Avalon;
    }

    public static string GetContentIconPath(CurrentDungeonRunRecord run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Mode switch
        {
            CurrentDungeonMode.Solo => "/Assets/MiniMapMarker/solo_dungeon.png",
            CurrentDungeonMode.Standard =>
                "/Assets/MiniMapMarker/group_dungeon.png",
            CurrentDungeonMode.Avalon =>
                "/Assets/MiniMapMarker/raid_dungeon.png",
            CurrentDungeonMode.Mists => run.MistsRarity switch
            {
                CurrentDungeonMistsRarity.Uncommon =>
                    "/Assets/shiny_uncommon.png",
                CurrentDungeonMistsRarity.Rare => "/Assets/shiny_rare.png",
                CurrentDungeonMistsRarity.Epic => "/Assets/shiny_epic.png",
                CurrentDungeonMistsRarity.Legendary =>
                    "/Assets/shiny_legendary.png",
                _ => "/Assets/shiny_common.png"
            },
            CurrentDungeonMode.MistsDungeon => "/Assets/mists_dungeon.png",
            CurrentDungeonMode.HellGate => "/Assets/hellgate.png",
            CurrentDungeonMode.Corrupted => "/Assets/corrupted_dungeon.png",
            CurrentDungeonMode.AbyssalDepths => "/Assets/abyssal_depths.png",
            CurrentDungeonMode.DragonArea => run.DragonAreaPortalSize switch
            {
                CurrentDungeonDragonAreaPortalSize.Small =>
                    "/Assets/ancient_lands_portal_small.png",
                CurrentDungeonDragonAreaPortalSize.Medium =>
                    "/Assets/ancient_lands_portal_medium.png",
                CurrentDungeonDragonAreaPortalSize.Large =>
                    "/Assets/ancient_lands_portal_big.png",
                _ => "/Assets/dungeon.png"
            },
            CurrentDungeonMode.StaticDungeon =>
                "/Assets/MiniMapMarker/group_dungeon.png",
            _ => "/Assets/dungeon.png"
        };
    }

    private static int GetBlackZoneQuality(string? dungeonType)
    {
        if (string.IsNullOrWhiteSpace(dungeonType))
        {
            return 0;
        }

        const string blackZoneIdentifier = "BLACK_";
        var qualityIndex = dungeonType.LastIndexOf(
            blackZoneIdentifier,
            StringComparison.Ordinal);
        if (qualityIndex < 0)
        {
            return 0;
        }

        var valueIndex = qualityIndex + blackZoneIdentifier.Length;
        return valueIndex < dungeonType.Length
               && int.TryParse(
                   dungeonType.AsSpan(valueIndex, 1),
                   out var quality)
               && quality is >= 1 and <= 6
            ? quality
            : 0;
    }
}
