namespace StatisticsAnalysisTool.Network.Tracking;

/// <summary>Exact WPF main-character rules. Callers must supply the actual
/// local-entity name/settings at the source phase, not the latest login.</summary>
public static class CharacterTrackingRules
{
    public static bool IsAllowedByMainCharacter(string localEntityName, string configuredName)
        => localEntityName is null || string.IsNullOrEmpty(configuredName)
            || string.Equals(localEntityName, configuredName, StringComparison.Ordinal);

    public static bool IsJoinCharacterTracked(string joinName, string configuredName)
        => string.IsNullOrEmpty(configuredName) || string.Equals(joinName, configuredName, StringComparison.Ordinal);
}
