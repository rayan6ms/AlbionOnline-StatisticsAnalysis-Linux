namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record ItemWindowPreferences(
    IReadOnlyList<ItemWindowLocationFilterState> LocationFilters,
    int MainQualitySelection,
    int HistoryQualitySelection);

public sealed record ItemWindowStartupState(
    IReadOnlyList<ItemWindowLocationFilter> LocationFilters,
    ItemWindowQuality MainQualitySelection,
    ItemWindowQuality HistoryQualitySelection,
    bool IsAutomaticRefreshActiveAfterInitialRefresh);

public static class ItemWindowPreferencesService
{
    public static ItemWindowStartupState CreateStartupState(
        ItemWindowPreferences? preferences,
        IComparer<string>? locationNameComparer = null)
    {
        return new ItemWindowStartupState(
            ItemWindowMarketService.CreateLocationFilters(
                preferences?.LocationFilters,
                locationNameComparer),
            ItemWindowQuality.Normal,
            ItemWindowQuality.Normal,
            true);
    }

    public static ItemWindowPreferences Capture(
        IEnumerable<ItemWindowLocationFilterState>? locationFilters,
        ItemWindowQuality mainQualitySelection,
        ItemWindowQuality historyQualitySelection)
    {
        return new ItemWindowPreferences(
            (locationFilters ?? []).ToArray(),
            (int) mainQualitySelection,
            (int) historyQualitySelection);
    }
}
