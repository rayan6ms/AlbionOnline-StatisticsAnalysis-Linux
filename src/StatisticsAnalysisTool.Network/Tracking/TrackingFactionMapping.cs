namespace StatisticsAnalysisTool.Network.Tracking;

// Current WPF CityFaction numbers. Standing and currency use different wire mappings.
public static class TrackingFactionMapping
{
    public static int Standing(int id) => id switch { 1 => 1, 2 => 2, 3 => 4, 4 => 3, 5 => 5, 6 => 6, _ => 0 };
    public static int Currency(int id) => id switch { 1 => 2, 2 => 1, 3 => 3, 4 => 4, 5 => 5, 6 => 6, _ => 0 };
}
