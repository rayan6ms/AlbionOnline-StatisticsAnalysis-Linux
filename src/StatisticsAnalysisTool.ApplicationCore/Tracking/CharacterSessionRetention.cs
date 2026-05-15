namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public static class CharacterSessionRetention
{
    // WPF Dashboard expires entries strictly before a UTC-date cutoff. Its
    // configured default is -365; signed values are normalized to positive days.
    public static DateTime DashboardCutoff(DateTime nowUtc, int configuredDays)
        => nowUtc.Date.AddDays(-Math.Max(1, Math.Abs(configuredDays)));

    // Gathering uses calendar years, including DateTime's leap-day adjustment,
    // and preserves entries exactly on the cutoff instant.
    public static DateTime GatheringCutoff(DateTime nowUtc) => nowUtc.AddYears(-3);
}
