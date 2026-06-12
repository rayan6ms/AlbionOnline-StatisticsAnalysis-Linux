using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxGameDataState
{
    Missing,
    Cached,
    Current,
    Refreshed,
    Faulted
}

internal sealed record LinuxGameDataResult(
    ItemCatalog ItemCatalog,
    WorldCatalog WorldCatalog,
    MobCatalog MobCatalog,
    SpellCatalog SpellCatalog,
    MistsCatalog MistsCatalog,
    CraftingModifierCatalog CraftingModifierCatalog,
    HideoutPowerLevelCatalog HideoutPowerLevelCatalog,
    LinuxGameDataState State,
    string Message,
    string? GameFolder,
    ItemsMetadataCatalog? ItemsMetadataCatalog = null,
    DashboardMobCatalog? DashboardMobCatalog = null)
{
    public bool IsUsable =>
        (State is LinuxGameDataState.Current
            or LinuxGameDataState.Refreshed)
        || (State == LinuxGameDataState.Cached
            && !string.IsNullOrWhiteSpace(GameFolder));
}
