using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Enumerations;
using System.Collections.Generic;

namespace StatisticsAnalysisTool.Models;

public static class DashboardContentTypeResolver
{
    public static IReadOnlyList<DashboardContentType> ContentTypes { get; } =
    [
        DashboardContentType.SoloDungeon,
        DashboardContentType.StandardDungeon,
        DashboardContentType.AvalonDungeon,
        DashboardContentType.StaticDungeon,
        DashboardContentType.AvalonianRoads,
        DashboardContentType.HellGate,
        DashboardContentType.CorruptedDungeon,
        DashboardContentType.Expedition,
        DashboardContentType.Mists,
        DashboardContentType.MistsDungeon,
        DashboardContentType.AbyssalDepths,
        DashboardContentType.AncientLands,
        DashboardContentType.OpenWorld,
        DashboardContentType.Arena,
        DashboardContentType.Others
    ];

    public static DashboardContentType Resolve(
        MapType mapType,
        DungeonMode dungeonMode,
        ClusterMode clusterMode)
    {
        return (DashboardContentType) StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentClassifier.Resolve(
            (int) mapType, (int) dungeonMode, (int) clusterMode);
    }

    public static string GetTranslationKey(DashboardContentType contentType)
    {
        return contentType switch
        {
            DashboardContentType.SoloDungeon => "SOLO_DUNGEON",
            DashboardContentType.StandardDungeon => "STANDARD_DUNGEON",
            DashboardContentType.AvalonDungeon => "AVALONIAN_DUNGEON",
            DashboardContentType.HellGate => "HELLGATE",
            DashboardContentType.CorruptedDungeon => "CORRUPTED_DUNGEON",
            DashboardContentType.Expedition => "EXPEDITION",
            DashboardContentType.Mists => "MISTS",
            DashboardContentType.MistsDungeon => "MISTS_DUNGEON",
            DashboardContentType.AbyssalDepths => "ABYSSALDEPTHS",
            DashboardContentType.AncientLands => "DRAGONAREA",
            DashboardContentType.StaticDungeon => "STATIC_DUNGEONS",
            DashboardContentType.AvalonianRoads => "AVALONIAN_ROADS",
            DashboardContentType.OpenWorld => "OPEN_WORLD",
            DashboardContentType.Arena => "ARENA",
            _ => "OTHERS"
        };
    }

    public static string GetBrushResourceKey(DashboardContentType contentType)
    {
        return contentType switch
        {
            DashboardContentType.SoloDungeon => "SolidColorBrush.Dungeon.Mode.Solo.1",
            DashboardContentType.StandardDungeon => "SolidColorBrush.Dungeon.Mode.Standard.1",
            DashboardContentType.AvalonDungeon => "SolidColorBrush.Dungeon.Mode.Avalon.1",
            DashboardContentType.HellGate => "SolidColorBrush.Dungeon.Mode.HellGate.1",
            DashboardContentType.CorruptedDungeon => "SolidColorBrush.Dungeon.Mode.Corrupted.1",
            DashboardContentType.Expedition => "SolidColorBrush.Dungeon.Mode.Expedition.1",
            DashboardContentType.Mists => "SolidColorBrush.Dungeon.Mode.Mists.1",
            DashboardContentType.MistsDungeon => "SolidColorBrush.Dungeon.Mode.MistsDungeon.1",
            DashboardContentType.AbyssalDepths => "SolidColorBrush.Dungeon.Mode.AbyssalDepths.1",
            DashboardContentType.AncientLands => "SolidColorBrush.Dungeon.Mode.DragonArea.1",
            DashboardContentType.StaticDungeon => "SolidColorBrush.Content.StaticDungeon",
            DashboardContentType.AvalonianRoads => "SolidColorBrush.Content.AvalonianRoads",
            DashboardContentType.OpenWorld => "SolidColorBrush.Content.OpenWorld",
            DashboardContentType.Arena => "SolidColorBrush.Content.Arena",
            _ => "SolidColorBrush.Content.Others"
        };
    }
}
