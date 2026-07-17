// Frozen upstream entrance setters; the neutral host carries only their scalar state.
using StatisticsAnalysisTool.Enumerations;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed partial class DashboardDungeonReference
{
    private sealed partial class RandomDungeonFragment
    {
    public bool TrySetLevelFromEntrance(int level)
    {
        if (level is < 0 or > 4)
        {
            return false;
        }

        IsLevelLockedFromEntrance = true;
        if (Level == level)
        {
            return false;
        }

        Level = level;
        return true;
    }
    public bool TrySetTierFromEntrance(Tier tier)
    {
        if (tier == Tier.Unknown)
        {
            return false;
        }

        IsTierLockedFromEntrance = true;
        if (Tier == tier)
        {
            return false;
        }

        Tier = tier;
        return true;
    }
    }
}
