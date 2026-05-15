using System.Globalization;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record ItemWindowHistoryRequest(
    string ItemUniqueName,
    IReadOnlyList<ItemWindowMarketLocation> Locations,
    IReadOnlyList<string> ApiLocations,
    DateTime StartDate,
    ItemWindowQuality Quality,
    int TimeScaleHours);

public sealed record ItemWindowMarketHistoryPoint(
    int ItemCount,
    int AveragePrice,
    DateTime Timestamp);

public sealed record ItemWindowMarketHistory(
    string Location,
    string ItemTypeId,
    int QualityLevel,
    IReadOnlyList<ItemWindowMarketHistoryPoint>? Data);

public sealed record ItemWindowHistoryChartPoint(
    int X,
    int AveragePrice,
    DateTime Timestamp);

public sealed record ItemWindowHistorySeries(
    string SourceLocation,
    ItemWindowMarketLocation Location,
    string Name,
    IReadOnlyList<ItemWindowHistoryChartPoint> Points);

public sealed record ItemWindowHistoryProjection(
    IReadOnlyList<ItemWindowHistorySeries> Series,
    IReadOnlyList<string> Labels,
    int LabelsRotation,
    long UnitWidthTicks);

public static class ItemWindowHistoryService
{
    private const int HistoryDays = 30;
    private const int TimeScaleHours = 24;

    private static readonly ItemWindowMarketLocation[] MergeOrder =
    [
        ItemWindowMarketLocation.FortSterlingMarket,
        ItemWindowMarketLocation.MartlockMarket,
        ItemWindowMarketLocation.LymhurstMarket,
        ItemWindowMarketLocation.ThetfordMarket,
        ItemWindowMarketLocation.BridgewatchMarket,
        ItemWindowMarketLocation.SmugglersDen
    ];

    public static ItemWindowHistoryRequest CreateRequest(
        string? itemUniqueName,
        IEnumerable<ItemWindowLocationFilterState>? locationFilters,
        DateTime now,
        ItemWindowQuality quality)
    {
        var locations = ItemWindowMarketService
            .CreateLocationFilters(locationFilters)
            .Where(filter => filter.IsChecked)
            .Select(filter => filter.Location)
            .ToArray();
        return new ItemWindowHistoryRequest(
            itemUniqueName ?? string.Empty,
            locations,
            locations
                .Select(ItemWindowMarketService.GetApiLocationParameter)
                .ToArray(),
            now.AddDays(-HistoryDays),
            quality,
            TimeScaleHours);
    }

    public static IReadOnlyList<ItemWindowMarketHistory> NormalizeApiHistory(
        IEnumerable<ItemWindowMarketHistory> histories)
    {
        ArgumentNullException.ThrowIfNull(histories);
        var result = histories
            .Select(history =>
                ItemWindowMarketService.ResolveLocation(history.Location)
                == ItemWindowMarketLocation.SmugglersDen
                    ? history with
                    {
                        Location = ItemWindowMarketService.GetDisplayName(
                            ItemWindowMarketLocation.SmugglersDen)
                    }
                    : history)
            .ToList();

        foreach (var marketLocation in MergeOrder)
        {
            for (var quality = 1; quality <= 5; quality++)
            {
                var matches = result
                    .Where(history => history.QualityLevel == quality
                        && IsMergeLocation(history.Location, marketLocation))
                    .ToList();
                if (matches.Count == 0)
                {
                    continue;
                }

                var displayName = ItemWindowMarketService.GetDisplayName(
                    marketLocation);
                var normalizedMatches = matches
                    .Select(history => history with { Location = displayName })
                    .ToList();
                var selected = SelectNewestWholeSeries(normalizedMatches);

                if (string.IsNullOrEmpty(selected.ItemTypeId))
                {
                    for (var index = 0; index < matches.Count; index++)
                    {
                        var resultIndex = result.FindIndex(history =>
                            ReferenceEquals(history, matches[index]));
                        if (resultIndex >= 0)
                        {
                            result[resultIndex] = normalizedMatches[index];
                        }
                    }

                    continue;
                }

                foreach (var match in matches)
                {
                    var resultIndex = result.FindIndex(history =>
                        ReferenceEquals(history, match));
                    if (resultIndex >= 0)
                    {
                        result.RemoveAt(resultIndex);
                    }
                }

                result.Add(selected);
            }
        }

        return result.AsReadOnly();
    }

    public static ItemWindowHistoryProjection CreateProjection(
        IEnumerable<ItemWindowMarketHistory> histories,
        string? cultureName,
        Func<string, string>? locationNameResolver = null)
    {
        ArgumentNullException.ThrowIfNull(histories);
        var culture = ResolveCulture(cultureName);
        var labels = new List<string>();
        var series = new List<ItemWindowHistorySeries>();

        foreach (var history in histories)
        {
            var points = new List<ItemWindowHistoryChartPoint>();
            var counter = 0;
            var orderedPoints = history.Data is null
                ? Enumerable.Empty<ItemWindowMarketHistoryPoint>()
                : history.Data.OrderBy(point => point.Timestamp);
            foreach (var point in orderedPoints)
            {
                var label = point.Timestamp.ToString("g", culture);
                if (!labels.Exists(existing =>
                        existing.Contains(label, StringComparison.Ordinal)))
                {
                    labels.Add(label);
                }

                points.Add(new ItemWindowHistoryChartPoint(
                    counter++,
                    point.AveragePrice,
                    point.Timestamp));
            }

            series.Add(new ItemWindowHistorySeries(
                history.Location,
                ItemWindowMarketService.ResolveLocation(history.Location),
                locationNameResolver?.Invoke(history.Location)
                ?? history.Location,
                points.AsReadOnly()));
        }

        return new ItemWindowHistoryProjection(
            series.AsReadOnly(),
            labels.AsReadOnly(),
            15,
            TimeSpan.FromDays(1).Ticks);
    }

    private static ItemWindowMarketHistory SelectNewestWholeSeries(
        IReadOnlyList<ItemWindowMarketHistory> histories)
    {
        var selected = histories[0];
        foreach (var history in histories)
        {
            var candidate = LatestTimestamp(history.Data);
            var current = LatestTimestamp(selected.Data);
            if (candidate.HasValue
                && current.HasValue
                && candidate.Value > current.Value)
            {
                selected = history;
            }
        }

        return selected;
    }

    private static DateTime? LatestTimestamp(
        IReadOnlyList<ItemWindowMarketHistoryPoint>? points)
    {
        return points is null || points.Count == 0
            ? null
            : points.Max(point => point.Timestamp);
    }

    private static bool IsMergeLocation(
        string location,
        ItemWindowMarketLocation marketLocation)
    {
        var resolved = ItemWindowMarketService.ResolveLocation(location);
        if (marketLocation == ItemWindowMarketLocation.SmugglersDen)
        {
            return resolved == marketLocation;
        }

        return resolved == marketLocation
               || resolved == GetPortalLocation(marketLocation);
    }

    private static ItemWindowMarketLocation GetPortalLocation(
        ItemWindowMarketLocation marketLocation)
    {
        return marketLocation switch
        {
            ItemWindowMarketLocation.FortSterlingMarket =>
                ItemWindowMarketLocation.FortSterlingPortal,
            ItemWindowMarketLocation.MartlockMarket =>
                ItemWindowMarketLocation.MartlockPortal,
            ItemWindowMarketLocation.LymhurstMarket =>
                ItemWindowMarketLocation.LymhurstPortal,
            ItemWindowMarketLocation.ThetfordMarket =>
                ItemWindowMarketLocation.ThetfordPortal,
            ItemWindowMarketLocation.BridgewatchMarket =>
                ItemWindowMarketLocation.BridgewatchPortal,
            _ => ItemWindowMarketLocation.Unknown
        };
    }

    private static CultureInfo ResolveCulture(string? cultureName)
    {
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            try
            {
                return CultureInfo.GetCultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return CultureInfo.CurrentCulture;
    }
}
