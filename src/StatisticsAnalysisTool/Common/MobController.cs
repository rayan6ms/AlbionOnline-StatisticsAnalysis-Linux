namespace StatisticsAnalysisTool.Common;

public static class MobController
{
    public static bool IsMob(string uniqueName)
    {
        return StatisticsAnalysisTool.Network.Tracking.DashboardLootRules.IsMobBody(uniqueName);
    }
}
