using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DungeonSessionMapType
{
    Unknown,
    RandomDungeon,
    HellGate,
    CorruptedDungeon,
    Island,
    Hideout,
    Expedition,
    Arena,
    Mists,
    MistsDungeon,
    AbyssalDepths
}

public enum DungeonSessionMode
{
    Unknown,
    Solo,
    Standard,
    Avalon,
    HellGate,
    Corrupted,
    Expedition,
    Mists,
    MistsDungeon,
    AbyssalDepths
}

public enum DungeonSessionFaction
{
    Unknown,
    Keeper,
    Undead,
    Morgana,
    Heretic,
    Avalon,
    HellGate,
    Corrupted,
    Mists,
    MistsDungeon,
    AbyssalDepths
}

public enum DungeonSessionClusterType
{
    Unknown,
    PlayerIsland,
    GuildIsland,
    Expedition,
    SafeArea,
    Yellow,
    Red,
    Black,
    Corrupted
}

public enum DungeonSessionMistsRarity
{
    Unknown,
    Common,
    Uncommon,
    Rare,
    Epic,
    Legendary
}

public enum DungeonSessionPointOfInterestType
{
    Unknown,
    Chest,
    BookChest,
    CombatShrine,
    SilverShrine,
    FameShrine,
    HellDungeonShrine
}

public enum DungeonSessionTreasureRarity
{
    Unknown,
    Common,
    Uncommon,
    Rare,
    Legendary
}

public enum DungeonSessionShrineBuff
{
    Unknown,
    Fame,
    Silver,
    Combat
}

public enum DungeonSessionShrineType
{
    Unknown,
    Combat,
    Standard
}

public static class DungeonSessionClassifier
{
    public static DungeonSessionClusterType GetClusterType(
        WorldCatalog worldCatalog,
        string? index)
    {
        ArgumentNullException.ThrowIfNull(worldCatalog);

        var type = worldCatalog.Entries.FirstOrDefault(entry =>
            entry.Index == index)?.Type;
        if (type is null)
        {
            return DungeonSessionClusterType.Unknown;
        }

        if (type.Contains("SAFEAREA", StringComparison.Ordinal))
        {
            return DungeonSessionClusterType.SafeArea;
        }

        if (type.Contains("YELLOW", StringComparison.Ordinal))
        {
            return DungeonSessionClusterType.Yellow;
        }

        if (type.Contains("RED", StringComparison.Ordinal))
        {
            return DungeonSessionClusterType.Red;
        }

        if (type.Contains("BLACK", StringComparison.Ordinal)
            || type.Contains("TUNNEL", StringComparison.Ordinal))
        {
            return DungeonSessionClusterType.Black;
        }

        if (type.Contains("EXPEDITION", StringComparison.Ordinal))
        {
            return DungeonSessionClusterType.Expedition;
        }

        return type.Contains("CORRUPTED", StringComparison.Ordinal)
            ? DungeonSessionClusterType.Corrupted
            : DungeonSessionClusterType.Unknown;
    }

    public static DungeonSessionMapType GetMapType(string? mapIndex)
    {
        return WorldCatalog.GetSpecialDisplayNameKey(mapIndex) switch
        {
            "HELLGATE" => DungeonSessionMapType.HellGate,
            "DUNGEON" => DungeonSessionMapType.RandomDungeon,
            "CORRUPTED_LAIR" => DungeonSessionMapType.CorruptedDungeon,
            "ISLAND" => DungeonSessionMapType.Island,
            "HIDEOUT" => DungeonSessionMapType.Hideout,
            "EXPEDITION" => DungeonSessionMapType.Expedition,
            "ARENA" => DungeonSessionMapType.Arena,
            "MISTS_DUNGEON" => DungeonSessionMapType.MistsDungeon,
            "MISTS" => DungeonSessionMapType.Mists,
            "ABYSSALDEPTHS" => DungeonSessionMapType.AbyssalDepths,
            _ => DungeonSessionMapType.Unknown
        };
    }

    public static Guid? GetMapGuid(string? mapIndex)
    {
        if (string.IsNullOrWhiteSpace(mapIndex)
            || !mapIndex.Contains('@', StringComparison.Ordinal))
        {
            return null;
        }

        var segments = mapIndex.Split(
            '@',
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        var mapTypeIndex = Array.FindIndex(
            segments,
            segment => segment is "ISLAND" or "HIDEOUT");
        if (mapTypeIndex >= 0)
        {
            var guidIndex = mapTypeIndex
                            + (segments[mapTypeIndex] == "HIDEOUT" ? 2 : 1);
            return guidIndex < segments.Length
                   && Guid.TryParse(segments[guidIndex], out var specialGuid)
                ? specialGuid
                : null;
        }

        return segments.Length > 1
               && IsDungeon(GetMapType(segments[0]))
               && Guid.TryParse(segments[1], out var dungeonGuid)
            ? dungeonGuid
            : null;
    }

    public static DungeonSessionMode GetMode(
        DungeonSessionMapType mapType,
        string? mainMapIndex)
    {
        return mapType switch
        {
            DungeonSessionMapType.CorruptedDungeon =>
                DungeonSessionMode.Corrupted,
            DungeonSessionMapType.HellGate =>
                DungeonSessionMode.HellGate,
            DungeonSessionMapType.Expedition =>
                DungeonSessionMode.Expedition,
            DungeonSessionMapType.Mists =>
                DungeonSessionMode.Mists,
            DungeonSessionMapType.MistsDungeon =>
                DungeonSessionMode.MistsDungeon,
            DungeonSessionMapType.AbyssalDepths =>
                DungeonSessionMode.AbyssalDepths,
            DungeonSessionMapType.RandomDungeon =>
                GetRandomDungeonMode(mainMapIndex),
            _ => DungeonSessionMode.Unknown
        };
    }

    public static DungeonSessionMode GetRandomDungeonMode(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return DungeonSessionMode.Unknown;
        }

        if (value.Contains(
                "HD_SHRINE_WRATH_BUFF",
                StringComparison.Ordinal))
        {
            return DungeonSessionMode.AbyssalDepths;
        }

        if (value.Contains("CORRUPTED", StringComparison.Ordinal))
        {
            return DungeonSessionMode.Corrupted;
        }

        if (value.Contains("HELL_", StringComparison.Ordinal)
            || value.Contains("HELLGATE", StringComparison.Ordinal))
        {
            return DungeonSessionMode.HellGate;
        }

        if (value.Contains("_SOLO_", StringComparison.Ordinal)
            || value.Contains(
                "GENERAL_SHRINE_COMBAT_BUFF",
                StringComparison.Ordinal))
        {
            return DungeonSessionMode.Solo;
        }

        if (value.Contains("_VETERAN_", StringComparison.Ordinal)
            || value.Contains("_HALLOWEEN", StringComparison.Ordinal))
        {
            return DungeonSessionMode.Standard;
        }

        return value.Contains("AVALON", StringComparison.Ordinal)
            ? DungeonSessionMode.Avalon
            : DungeonSessionMode.Unknown;
    }

    public static bool IsDungeon(DungeonSessionMapType mapType)
    {
        return mapType is
            DungeonSessionMapType.RandomDungeon
            or DungeonSessionMapType.HellGate
            or DungeonSessionMapType.CorruptedDungeon
            or DungeonSessionMapType.Expedition
            or DungeonSessionMapType.Mists
            or DungeonSessionMapType.MistsDungeon
            or DungeonSessionMapType.AbyssalDepths;
    }

    public static DungeonSessionFaction GetFaction(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return DungeonSessionFaction.Unknown;
        }

        if (value.Contains(
                "HIGHLAND_DEAD_DNG_HELL_BUFFSHRINE",
                StringComparison.Ordinal))
        {
            return DungeonSessionFaction.AbyssalDepths;
        }

        if (value.Contains("HELLGATE", StringComparison.Ordinal))
        {
            return DungeonSessionFaction.HellGate;
        }

        if (value.Contains("CORRUPTED", StringComparison.Ordinal))
        {
            return DungeonSessionFaction.Corrupted;
        }

        if (value.Contains("KEEPER", StringComparison.Ordinal))
        {
            return DungeonSessionFaction.Keeper;
        }

        if (value.Contains("HERETIC", StringComparison.Ordinal))
        {
            return DungeonSessionFaction.Heretic;
        }

        if (value.Contains("MORGANA", StringComparison.Ordinal))
        {
            return DungeonSessionFaction.Morgana;
        }

        if (value.Contains("UNDEAD", StringComparison.Ordinal))
        {
            return DungeonSessionFaction.Undead;
        }

        return value.Contains("AVALON", StringComparison.Ordinal)
            ? DungeonSessionFaction.Avalon
            : DungeonSessionFaction.Unknown;
    }

    public static DungeonSessionPointOfInterestType GetPointOfInterestType(
        string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return DungeonSessionPointOfInterestType.Unknown;
        }

        if (value.Contains("SHRINE_COMBAT", StringComparison.Ordinal))
        {
            return DungeonSessionPointOfInterestType.CombatShrine;
        }

        if (value.Contains("SHRINE_SILVER", StringComparison.Ordinal))
        {
            return DungeonSessionPointOfInterestType.SilverShrine;
        }

        if (value.Contains("SHRINE_FAME", StringComparison.Ordinal))
        {
            return DungeonSessionPointOfInterestType.FameShrine;
        }

        if (value.Contains("BOOKCHEST", StringComparison.Ordinal))
        {
            return DungeonSessionPointOfInterestType.BookChest;
        }

        return value.Contains("CHEST", StringComparison.Ordinal)
               || value.Contains("AVALON", StringComparison.Ordinal)
               || value.Contains("HELL_STD_PVP", StringComparison.Ordinal)
               || value.Contains("HELL_HRD_PVP", StringComparison.Ordinal)
               || value.Contains("HELL_STD_PVE", StringComparison.Ordinal)
               || value.Contains("HELL_HRD_PVE", StringComparison.Ordinal)
               || value.Contains("HD_DEMON_", StringComparison.Ordinal)
               || value.Contains(
                   "HD_DEMON_CHEST_",
                   StringComparison.Ordinal)
               || value.Contains("TREASURE_", StringComparison.Ordinal)
            ? DungeonSessionPointOfInterestType.Chest
            : DungeonSessionPointOfInterestType.Unknown;
    }

    public static DungeonSessionTreasureRarity GetChestRarity(
        string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return DungeonSessionTreasureRarity.Unknown;
        }

        if (value.Contains("_STANDARD", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("STANDARD", StringComparison.Ordinal))
        {
            return DungeonSessionTreasureRarity.Common;
        }

        if (value.Contains("_UNCOMMON", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("UNCOMMON", StringComparison.Ordinal))
        {
            return DungeonSessionTreasureRarity.Uncommon;
        }

        if (value.Contains("_RARE", StringComparison.Ordinal)
            || value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("RARE", StringComparison.Ordinal))
        {
            return DungeonSessionTreasureRarity.Rare;
        }

        return value.Contains("LEGENDARY", StringComparison.Ordinal)
               || value.Contains("AVALON", StringComparison.Ordinal)
               && value.Contains("LEGENDARY", StringComparison.Ordinal)
            ? DungeonSessionTreasureRarity.Legendary
            : DungeonSessionTreasureRarity.Unknown;
    }

    public static bool IsBossChest(string? value)
    {
        return !string.IsNullOrEmpty(value)
               && (!value.Contains("BOSS_BUFF", StringComparison.Ordinal)
                   && value.Contains("BOSS", StringComparison.Ordinal)
                   || value.Contains("BOSSLAIR", StringComparison.Ordinal));
    }

    public static DungeonSessionShrineBuff GetShrineBuff(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return DungeonSessionShrineBuff.Unknown;
        }

        if (value.Contains("SILVER", StringComparison.Ordinal))
        {
            return DungeonSessionShrineBuff.Silver;
        }

        if (value.Contains("FAME", StringComparison.Ordinal))
        {
            return DungeonSessionShrineBuff.Fame;
        }

        return value.Contains("COMBAT", StringComparison.Ordinal)
            ? DungeonSessionShrineBuff.Combat
            : DungeonSessionShrineBuff.Unknown;
    }

    public static DungeonSessionShrineType GetShrineType(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return DungeonSessionShrineType.Unknown;
        }

        if (!value.Contains("AVALON", StringComparison.Ordinal)
            && value.Contains("STANDARD", StringComparison.Ordinal))
        {
            return DungeonSessionShrineType.Standard;
        }

        return value.Contains("COMBAT", StringComparison.Ordinal)
            ? DungeonSessionShrineType.Combat
            : DungeonSessionShrineType.Unknown;
    }
}
