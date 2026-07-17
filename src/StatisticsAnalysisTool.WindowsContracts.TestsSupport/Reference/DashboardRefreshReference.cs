// Unmodified scope switch from upstream 3c90f930 StatisticController.
using StatisticsAnalysisTool.Enumerations;
using ValueType = StatisticsAnalysisTool.Enumerations.ValueType;
namespace StatisticsAnalysisTool.Network.Manager;
public static class DashboardRefreshReference
{
    internal static DashboardUpdateScope ResolveDashboardUpdateScope(ValueType valueType)
    {
        return valueType switch
        {
            ValueType.Fame or ValueType.Silver => DashboardUpdateScope.Chart
                                                 | DashboardUpdateScope.Summary
                                                 | DashboardUpdateScope.ContentRankings,
            ValueType.ReSpec => DashboardUpdateScope.Chart
                                | DashboardUpdateScope.Summary
                                | DashboardUpdateScope.Economy,
            ValueType.FactionStanding
                or ValueType.FactionPoints
                or ValueType.Might
                or ValueType.Favor => DashboardUpdateScope.Chart | DashboardUpdateScope.Summary,
            ValueType.PaidSilverForReSpec
                or ValueType.RepairCosts
                or ValueType.ItemQualityRerollCosts
                or ValueType.ItemQualityRerollResult
                or ValueType.ItemQualityRerollAttempt
                or ValueType.AwakenedWeaponCosts
                or ValueType.AwakenedWeaponTraitUpgrade
                or ValueType.AwakenedWeaponTraitUpgradeProc => DashboardUpdateScope.Economy,
            ValueType.LootValue => DashboardUpdateScope.Loot,
            ValueType.PlayerKill
                or ValueType.PlayerDeath
                or ValueType.PlayerKnockout
                or ValueType.PlayerKnockedOut => DashboardUpdateScope.Combat,
            ValueType.MobKill => DashboardUpdateScope.Mobs,
            ValueType.LootedChest => DashboardUpdateScope.LootedChests,
            _ => DashboardUpdateScope.None
        };
    }

}
