namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public enum DashboardContentType
{
    SoloDungeon, StandardDungeon, AvalonDungeon, HellGate, CorruptedDungeon, Expedition,
    Mists, MistsDungeon, AbyssalDepths, OpenWorld, Arena, Others, StaticDungeon, AvalonianRoads, AncientLands
}

public static class DashboardContentClassifier
{
    public static IReadOnlyList<DashboardContentType> ContentTypes { get; } = Array.AsReadOnly(new[]
    {
        DashboardContentType.SoloDungeon, DashboardContentType.StandardDungeon, DashboardContentType.AvalonDungeon,
        DashboardContentType.StaticDungeon, DashboardContentType.AvalonianRoads, DashboardContentType.HellGate,
        DashboardContentType.CorruptedDungeon, DashboardContentType.Expedition, DashboardContentType.Mists,
        DashboardContentType.MistsDungeon, DashboardContentType.AbyssalDepths, DashboardContentType.AncientLands,
        DashboardContentType.OpenWorld, DashboardContentType.Arena, DashboardContentType.Others
    });
    // Numeric context is the current Windows DTO contract; future historical enum values remain loadable.
    public static DashboardContentType Resolve(int mapType, int dungeonMode, int clusterMode) => mapType switch
    {
        1 when dungeonMode == 1 => DashboardContentType.SoloDungeon,
        1 when dungeonMode == 2 => DashboardContentType.StandardDungeon,
        1 when dungeonMode == 3 => DashboardContentType.AvalonDungeon,
        2 => DashboardContentType.HellGate, 3 => DashboardContentType.CorruptedDungeon,
        6 => DashboardContentType.Expedition, 7 => DashboardContentType.Arena,
        8 => DashboardContentType.Mists, 9 => DashboardContentType.MistsDungeon,
        10 => DashboardContentType.AbyssalDepths, 11 => DashboardContentType.AncientLands,
        12 => DashboardContentType.StaticDungeon,
        0 when clusterMode == 5 => DashboardContentType.AvalonianRoads,
        0 when clusterMode is 1 or 2 or 3 or 4 => DashboardContentType.OpenWorld,
        _ => DashboardContentType.Others
    };
    public static string TranslationKey(DashboardContentType type) => type switch
    {
        DashboardContentType.SoloDungeon => "SOLO_DUNGEON", DashboardContentType.StandardDungeon => "STANDARD_DUNGEON",
        DashboardContentType.AvalonDungeon => "AVALONIAN_DUNGEON", DashboardContentType.HellGate => "HELLGATE",
        DashboardContentType.CorruptedDungeon => "CORRUPTED_DUNGEON", DashboardContentType.Expedition => "EXPEDITION",
        DashboardContentType.Mists => "MISTS", DashboardContentType.MistsDungeon => "MISTS_DUNGEON",
        DashboardContentType.AbyssalDepths => "ABYSSALDEPTHS", DashboardContentType.AncientLands => "DRAGONAREA",
        DashboardContentType.StaticDungeon => "STATIC_DUNGEONS", DashboardContentType.AvalonianRoads => "AVALONIAN_ROADS",
        DashboardContentType.OpenWorld => "OPEN_WORLD", DashboardContentType.Arena => "ARENA", _ => "OTHERS"
    };
    public static string BrushKey(DashboardContentType type) => type switch
    {
        DashboardContentType.StaticDungeon => "SolidColorBrush.Content.StaticDungeon",
        DashboardContentType.AvalonianRoads => "SolidColorBrush.Content.AvalonianRoads",
        DashboardContentType.OpenWorld => "SolidColorBrush.Content.OpenWorld",
        DashboardContentType.Arena => "SolidColorBrush.Content.Arena", DashboardContentType.Others => "SolidColorBrush.Content.Others",
        _ when !Enum.IsDefined(type) => "SolidColorBrush.Content.Others",
        _ => $"SolidColorBrush.Dungeon.Mode.{type switch
        {
            DashboardContentType.SoloDungeon => "Solo", DashboardContentType.StandardDungeon => "Standard",
            DashboardContentType.AvalonDungeon => "Avalon", DashboardContentType.HellGate => "HellGate",
            DashboardContentType.CorruptedDungeon => "Corrupted", DashboardContentType.Expedition => "Expedition",
            DashboardContentType.Mists => "Mists", DashboardContentType.MistsDungeon => "MistsDungeon",
            DashboardContentType.AbyssalDepths => "AbyssalDepths", DashboardContentType.AncientLands => "DragonArea",
            _ => "Others"
        }}.1"
    };
}
