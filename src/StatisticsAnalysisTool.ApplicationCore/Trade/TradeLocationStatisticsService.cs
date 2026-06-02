namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public static class TradeMarketLocationResolver
{
    public static TradeMarketLocation Resolve(TradeMarketLocation location)
    {
        return location switch
        {
            TradeMarketLocation.ThetfordPortal =>
                TradeMarketLocation.ThetfordMarket,
            TradeMarketLocation.LymhurstPortal =>
                TradeMarketLocation.LymhurstMarket,
            TradeMarketLocation.BridgewatchPortal =>
                TradeMarketLocation.BridgewatchMarket,
            TradeMarketLocation.MartlockPortal =>
                TradeMarketLocation.MartlockMarket,
            TradeMarketLocation.FortSterlingPortal =>
                TradeMarketLocation.FortSterlingMarket,
            _ => location
        };
    }
}

public sealed record TradeLocationStatisticsEntry(
    TradeMarketLocation Location,
    string LocationName,
    int SalesCount,
    double SalesValue,
    int PurchasesCount,
    double PurchasesValue,
    double NetProfit,
    double Margin,
    double TaxPaid,
    string MostTradedCategory);

public sealed class TradeLocationStatisticsService
{
    private readonly TradeRecordValueService _valueService = new();

    public static IReadOnlyList<KeyValuePair<TradeMarketLocation, string>>
        SupportedMarketLocations { get; } =
    [
        new(TradeMarketLocation.BlackMarket, "Black Market"),
        new(TradeMarketLocation.MartlockMarket, "Martlock"),
        new(TradeMarketLocation.ThetfordMarket, "Thetford"),
        new(TradeMarketLocation.FortSterlingMarket, "Fort Sterling"),
        new(TradeMarketLocation.LymhurstMarket, "Lymhurst"),
        new(TradeMarketLocation.BridgewatchMarket, "Bridgewatch"),
        new(TradeMarketLocation.CaerleonMarket, "Caerleon"),
        new(TradeMarketLocation.BrecilienMarket, "Brecilien"),
        new(TradeMarketLocation.ArthursRest, "Arthur's Rest"),
        new(TradeMarketLocation.MerlynsRest, "Merlyn's Rest"),
        new(TradeMarketLocation.MorganasRest, "Morgana's Rest"),
        new(TradeMarketLocation.SmugglersDen, "Smuggler's Den")
    ];

    public IReadOnlyList<TradeLocationStatisticsEntry> Build(
        IEnumerable<TradeQuerySource>? sources,
        IReadOnlySet<TradeMarketLocation>? selectedLocations = null,
        Func<string, string>? translate = null)
    {
        var localize = translate ?? (key => key);
        var filterLocations = selectedLocations;
        var availableLocations = SupportedMarketLocations
            .Where(location =>
                filterLocations is null
                || filterLocations.Count == 0
                || filterLocations.Contains(location.Key))
            .ToArray();
        var accumulators = availableLocations.ToDictionary(
            location => location.Key,
            location => new Accumulator(location.Key, location.Value));

        foreach (var source in sources ?? [])
        {
            if (source?.Record is null)
            {
                continue;
            }

            var resolvedLocation = TradeMarketLocationResolver.Resolve(
                TradeQueryMetadataResolver.ResolveLocation(
                    source.Record.ClusterIndex));
            if (!accumulators.TryGetValue(resolvedLocation, out var accumulator))
            {
                continue;
            }

            var analytics = _valueService.GetValues(source.Record).Analytics;
            var isSale = analytics.Sold > 0d || analytics.SoldQuantity > 0;
            var isPurchase = analytics.Bought > 0d
                             || analytics.BoughtQuantity > 0;
            if (!isSale && !isPurchase)
            {
                continue;
            }

            if (isSale)
            {
                accumulator.SalesCount++;
                accumulator.SalesValue += analytics.Sold;
            }

            if (isPurchase)
            {
                accumulator.PurchasesCount++;
                accumulator.PurchasesValue += analytics.Bought;
            }

            accumulator.TaxPaid += analytics.Tax;
            accumulator.AddCategory(
                source.Metadata?.ShopCategory,
                isSale,
                isPurchase);
        }

        return accumulators.Values
            .Select(acc => CreateEntry(acc, localize))
            .OrderByDescending(entry => entry.SalesCount + entry.PurchasesCount)
            .ThenBy(entry => entry.LocationName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static TradeLocationStatisticsEntry CreateEntry(
        Accumulator accumulator,
        Func<string, string> translate)
    {
        var netProfit = accumulator.SalesValue
                        - accumulator.PurchasesValue
                        - accumulator.TaxPaid;
        var margin = accumulator.SalesValue <= 0d
            ? 0d
            : netProfit / accumulator.SalesValue * 100d;

        return new TradeLocationStatisticsEntry(
            accumulator.Location,
            accumulator.LocationName,
            accumulator.SalesCount,
            accumulator.SalesValue,
            accumulator.PurchasesCount,
            accumulator.PurchasesValue,
            netProfit,
            margin,
            accumulator.TaxPaid,
            GetLocalizedCategoryName(
                accumulator.GetMostTradedCategory(),
                translate));
    }

    private static string GetLocalizedCategoryName(
        string categoryId,
        Func<string, string> translate)
    {
        if (string.IsNullOrWhiteSpace(categoryId))
        {
            return "—";
        }

        var translationKey =
            $"@MARKETPLACEGUI_ROLLOUT_SHOPCATEGORY_{categoryId.ToUpperInvariant()}";
        var translated = translate(translationKey);
        return string.Equals(
            translated,
            translationKey,
            StringComparison.OrdinalIgnoreCase)
            ? categoryId
            : translated;
    }

    private sealed class Accumulator(
        TradeMarketLocation location,
        string locationName)
    {
        private readonly Dictionary<string, int> _categoryCounts =
            new(StringComparer.OrdinalIgnoreCase);

        public TradeMarketLocation Location { get; } = location;
        public string LocationName { get; } = locationName;
        public int SalesCount { get; set; }
        public double SalesValue { get; set; }
        public int PurchasesCount { get; set; }
        public double PurchasesValue { get; set; }
        public double TaxPaid { get; set; }

        public void AddCategory(
            string? categoryId,
            bool isSale,
            bool isPurchase)
        {
            if (string.IsNullOrWhiteSpace(categoryId))
            {
                return;
            }

            var activityCount = (isSale ? 1 : 0) + (isPurchase ? 1 : 0);
            _categoryCounts[categoryId] =
                _categoryCounts.GetValueOrDefault(categoryId) + activityCount;
        }

        public string GetMostTradedCategory()
        {
            return _categoryCounts
                .OrderByDescending(category => category.Value)
                .ThenBy(category => category.Key, StringComparer.OrdinalIgnoreCase)
                .Select(category => category.Key)
                .FirstOrDefault() ?? string.Empty;
        }
    }
}
