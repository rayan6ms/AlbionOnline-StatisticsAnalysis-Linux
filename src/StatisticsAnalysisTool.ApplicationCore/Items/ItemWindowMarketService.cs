using System.Collections.ObjectModel;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public enum ItemWindowMarketLocation
{
    Unknown,
    SwampCross,
    ThetfordMarket,
    ThetfordPortal,
    LymhurstMarket,
    LymhurstPortal,
    ForestCross,
    SteppeCross,
    BridgewatchMarket,
    BridgewatchPortal,
    HighlandCross,
    BlackMarket,
    CaerleonMarket,
    MartlockMarket,
    MartlockPortal,
    FortSterlingMarket,
    FortSterlingPortal,
    MountainCross,
    ArthursRest,
    MerlynsRest,
    MorganasRest,
    BrecilienMarket,
    SmugglersDen
}

public enum ItemWindowQuality
{
    Unknown = -1,
    Normal = 1,
    Good = 2,
    Outstanding = 3,
    Excellent = 4,
    Masterpiece = 5
}

public sealed record ItemWindowLocationFilterState(
    ItemWindowMarketLocation Location,
    bool IsChecked);

public sealed record ItemWindowLocationFilter(
    ItemWindowMarketLocation Location,
    string ParameterName,
    string DisplayName,
    bool IsChecked);

public sealed record ItemWindowMarketPrice(
    string ItemTypeId,
    string City,
    int QualityLevel,
    ulong SellPriceMin,
    DateTime SellPriceMinDate,
    ulong SellPriceMax,
    DateTime SellPriceMaxDate,
    ulong BuyPriceMin,
    DateTime BuyPriceMinDate,
    ulong BuyPriceMax,
    DateTime BuyPriceMaxDate);

public sealed record ItemWindowMainPrice(
    ItemWindowMarketPrice Price,
    ItemWindowMarketLocation Location,
    bool IsVisible,
    bool IsBestSellMinPrice,
    bool IsBestBuyMaxPrice);

public sealed record ItemWindowQualityPricePoint(
    ulong SellPriceMin,
    DateTime SellPriceMinDate);

public sealed record ItemWindowQualityPrice(
    ItemWindowMarketLocation Location,
    string DisplayName,
    bool IsVisible,
    IReadOnlyDictionary<ItemWindowQuality, ItemWindowQualityPricePoint> Prices);

public sealed record ItemWindowPriceSnapshot(
    IReadOnlyList<ItemWindowMarketPrice> MergedSourcePrices,
    IReadOnlyList<ItemWindowMainPrice> MainPrices,
    IReadOnlyList<ItemWindowQualityPrice> QualityPrices);

public static class ItemWindowMarketService
{
    private static readonly ItemWindowMarketLocation[] LocationSeedOrder =
    [
        ItemWindowMarketLocation.CaerleonMarket,
        ItemWindowMarketLocation.ThetfordMarket,
        ItemWindowMarketLocation.FortSterlingMarket,
        ItemWindowMarketLocation.LymhurstMarket,
        ItemWindowMarketLocation.BridgewatchMarket,
        ItemWindowMarketLocation.MartlockMarket,
        ItemWindowMarketLocation.BrecilienMarket,
        ItemWindowMarketLocation.BlackMarket,
        ItemWindowMarketLocation.ForestCross,
        ItemWindowMarketLocation.SwampCross,
        ItemWindowMarketLocation.SteppeCross,
        ItemWindowMarketLocation.HighlandCross,
        ItemWindowMarketLocation.MountainCross,
        ItemWindowMarketLocation.SmugglersDen
    ];

    private static readonly ItemWindowMarketLocation[] PortalMergeOrder =
    [
        ItemWindowMarketLocation.FortSterlingMarket,
        ItemWindowMarketLocation.MartlockMarket,
        ItemWindowMarketLocation.LymhurstMarket,
        ItemWindowMarketLocation.ThetfordMarket,
        ItemWindowMarketLocation.BridgewatchMarket
    ];

    private static readonly ReadOnlyDictionary<
        ItemWindowMarketLocation,
        string> ParameterNames = new(
        new Dictionary<ItemWindowMarketLocation, string>
        {
            [ItemWindowMarketLocation.CaerleonMarket] = "Caerleon",
            [ItemWindowMarketLocation.ThetfordMarket] = "Thetford",
            [ItemWindowMarketLocation.FortSterlingMarket] = "Fort Sterling",
            [ItemWindowMarketLocation.LymhurstMarket] = "Lymhurst",
            [ItemWindowMarketLocation.BridgewatchMarket] = "Bridgewatch",
            [ItemWindowMarketLocation.MartlockMarket] = "Martlock",
            [ItemWindowMarketLocation.BrecilienMarket] = "Brecilien",
            [ItemWindowMarketLocation.BlackMarket] = "Black Market",
            [ItemWindowMarketLocation.ForestCross] = "Forest Cross",
            [ItemWindowMarketLocation.SwampCross] = "Swamp Cross",
            [ItemWindowMarketLocation.SteppeCross] = "Steppe Cross",
            [ItemWindowMarketLocation.HighlandCross] = "Highland Cross",
            [ItemWindowMarketLocation.MountainCross] = "Mountain Cross",
            [ItemWindowMarketLocation.SmugglersDen] = "Smugglers Den"
        });

    private static readonly HashSet<string> SmugglersNetworkNames = new(
        StringComparer.OrdinalIgnoreCase)
    {
        "Arthurs Rest Smugglers Network",
        "Bleachskull Desert Smugglers Network",
        "DeadpineForest Smugglers Network",
        "Deepwood Copse Smugglers Network",
        "Driftwood Hollow Smugglers Network",
        "Dry Basin Riverbed Smugglers Network",
        "Dryvein Confluence Smugglers Network",
        "Everwinter Peak Smugglers Network",
        "Farshore Heath Smugglers Network",
        "Floatshoal Floe Smugglers Network",
        "Frostspring Volcano Smugglers Network",
        "Gravemound Knoll Smugglers Network",
        "Highstone Loch Smugglers Network",
        "Iceburn Firth Smugglers Network",
        "Meltwater Bog Smugglers Network",
        "Merlyns Rest Smugglers Network",
        "Morganas Rest Smugglers Network",
        "Munten Fell Smugglers Network",
        "Murdergulch Cross Smugglers Network",
        "Murdergulch Ravine Smugglers Network",
        "Razorrock Bank Smugglers Network",
        "Razorrock Verge Smugglers Network",
        "River Copse Fount Smugglers Network",
        "Runnelvein Sink Smugglers Network",
        "Scuttle Sink Marsh Smugglers Network",
        "Slakesands Mesa Smugglers Network",
        "Springsump Basin Smugglers Network",
        "Sunfang Ravine Smugglers Network",
        "Sunfang Wasteland Smugglers Network",
        "Sunkenbough Woods Smugglers Network",
        "Sunstrand Quicksands Smugglers Network",
        "Thirstwater Steppe Smugglers Network",
        "Timberscar Copse Smugglers Network",
        "Timberslope Grove Smugglers Network",
        "Westweald Thicket Smugglers Network",
        "White Peak Tundra Smugglers Network",
        "Willowshade Hills Smugglers Network",
        "Willowshade Ice Marsh Smugglers Network",
        "BLACKBANK-2310", "BLACKBANK-0321", "BLACKBANK-0307",
        "BLACKBANK-4322", "BLACKBANK-2336", "BLACKBANK-0320",
        "BLACKBANK-0341", "BLACKBANK-0344", "BLACKBANK-0349",
        "BLACKBANK-0353", "BLACKBANK-1312", "BLACKBANK-1323",
        "BLACKBANK-1339", "BLACKBANK-1342", "BLACKBANK-1343",
        "BLACKBANK-1348", "BLACKBANK-1359", "BLACKBANK-2308",
        "BLACKBANK-2311", "BLACKBANK-2333", "BLACKBANK-2342",
        "BLACKBANK-2344", "BLACKBANK-2347", "BLACKBANK-2348",
        "BLACKBANK-3306", "BLACKBANK-3344", "BLACKBANK-3345",
        "BLACKBANK-3351", "BLACKBANK-3355", "BLACKBANK-3357",
        "BLACKBANK-4313", "BLACKBANK-4318", "BLACKBANK-4345",
        "BLACKBANK-4351", "BLACKBANK-4357", "Smuggler's Den"
    };

    public static IReadOnlyList<ItemWindowLocationFilter>
        CreateLocationFilters(
            IEnumerable<ItemWindowLocationFilterState>? savedFilters = null,
            IComparer<string>? nameComparer = null)
    {
        var saved = new Dictionary<ItemWindowMarketLocation, bool>();
        foreach (var filter in savedFilters ?? [])
        {
            saved[filter.Location] = filter.IsChecked;
        }

        return LocationSeedOrder
            .Select(location => new ItemWindowLocationFilter(
                location,
                GetParameterName(location),
                GetDisplayName(location),
                saved.GetValueOrDefault(location, true)))
            .OrderBy(filter => filter.ParameterName,
                nameComparer ?? StringComparer.CurrentCulture)
            .ToArray();
    }

    public static IReadOnlyList<string> GetApiLocationParameters()
    {
        return
        [
            "Lymhurst", "Martlock", "FortSterling", "Thetford",
            "Bridgewatch", "Caerleon", "BlackMarket", "Brecilien",
            "SwampCross", "ForestCross", "SteppeCross", "HighlandCross",
            "MountainCross", "SmugglersNetwork"
        ];
    }

    public static string GetApiLocationParameter(
        ItemWindowMarketLocation location)
    {
        return location switch
        {
            ItemWindowMarketLocation.MartlockMarket
                or ItemWindowMarketLocation.MartlockPortal => "Martlock",
            ItemWindowMarketLocation.LymhurstMarket
                or ItemWindowMarketLocation.LymhurstPortal => "Lymhurst",
            ItemWindowMarketLocation.BridgewatchMarket
                or ItemWindowMarketLocation.BridgewatchPortal => "Bridgewatch",
            ItemWindowMarketLocation.FortSterlingMarket
                or ItemWindowMarketLocation.FortSterlingPortal =>
                "Fort Sterling",
            ItemWindowMarketLocation.ThetfordMarket
                or ItemWindowMarketLocation.ThetfordPortal => "Thetford",
            ItemWindowMarketLocation.CaerleonMarket => "Caerleon",
            ItemWindowMarketLocation.BrecilienMarket => "Brecilien",
            ItemWindowMarketLocation.BlackMarket => "BlackMarket",
            ItemWindowMarketLocation.SwampCross => "SwampCross",
            ItemWindowMarketLocation.ForestCross => "ForestCross",
            ItemWindowMarketLocation.SteppeCross => "SteppeCross",
            ItemWindowMarketLocation.HighlandCross => "HighlandCross",
            ItemWindowMarketLocation.MountainCross => "MountainCross",
            ItemWindowMarketLocation.SmugglersDen => "SmugglersNetwork",
            _ => string.Empty
        };
    }

    public static string GetParameterName(ItemWindowMarketLocation location)
    {
        return ParameterNames.GetValueOrDefault(location) ?? string.Empty;
    }

    public static string GetDisplayName(ItemWindowMarketLocation location)
    {
        return location == ItemWindowMarketLocation.SmugglersDen
            ? "Smuggler's Den"
            : GetParameterName(location);
    }

    public static ItemWindowMarketLocation ResolveLocation(string? location)
    {
        if (string.IsNullOrEmpty(location))
        {
            return ItemWindowMarketLocation.Unknown;
        }

        var atIndex = location.LastIndexOf('@');
        var relevantPart = atIndex >= 0 ? location[(atIndex + 1)..] : location;
        if (SmugglersNetworkNames.Contains(relevantPart))
        {
            return ItemWindowMarketLocation.SmugglersDen;
        }

        return location switch
        {
            "0007" or "0000-HellDen" or "Thetford" =>
                ItemWindowMarketLocation.ThetfordMarket,
            "1002" or "1000-HellDen" or "Lymhurst" =>
                ItemWindowMarketLocation.LymhurstMarket,
            "2004" or "2000-HellDen" or "Bridgewatch" =>
                ItemWindowMarketLocation.BridgewatchMarket,
            "3008" or "3004-HellDen" or "Martlock" =>
                ItemWindowMarketLocation.MartlockMarket,
            "4002" or "4000-HellDen" or "Fort Sterling" =>
                ItemWindowMarketLocation.FortSterlingMarket,
            "0301" or "Thetford Portal" =>
                ItemWindowMarketLocation.ThetfordPortal,
            "1301" or "Lymhurst Portal" =>
                ItemWindowMarketLocation.LymhurstPortal,
            "2301" or "Bridgewatch Portal" =>
                ItemWindowMarketLocation.BridgewatchPortal,
            "3301" or "Martlock Portal" =>
                ItemWindowMarketLocation.MartlockPortal,
            "4301" or "Fort Sterling Portal" =>
                ItemWindowMarketLocation.FortSterlingPortal,
            "5003" or "Brecilien" =>
                ItemWindowMarketLocation.BrecilienMarket,
            "3005" or "Caerleon" or "3013-Auction2" =>
                ItemWindowMarketLocation.CaerleonMarket,
            "0004" or "Swamp Cross" => ItemWindowMarketLocation.SwampCross,
            "1006" or "Forest Cross" => ItemWindowMarketLocation.ForestCross,
            "2002" or "Steppe Cross" => ItemWindowMarketLocation.SteppeCross,
            "3002" or "Highland Cross" =>
                ItemWindowMarketLocation.HighlandCross,
            "4006" or "Mountain Cross" =>
                ItemWindowMarketLocation.MountainCross,
            "4300" or "Arthurs Rest" => ItemWindowMarketLocation.ArthursRest,
            "1012" or "Merlyns Rest" => ItemWindowMarketLocation.MerlynsRest,
            "0008" or "Morganas Rest" => ItemWindowMarketLocation.MorganasRest,
            "3003" or "Black Market" or "@BLACK_MARKET" =>
                ItemWindowMarketLocation.BlackMarket,
            _ => ItemWindowMarketLocation.Unknown
        };
    }

    public static IReadOnlyList<ItemWindowMarketPrice> NormalizeApiPrices(
        IEnumerable<ItemWindowMarketPrice> prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        var result = prices.ToList();

        foreach (var marketLocation in PortalMergeOrder)
        {
            var portalLocation = GetPortalLocation(marketLocation);
            for (var quality = 1; quality <= 5; quality++)
            {
                var matches = result.Where(price =>
                        price.QualityLevel == quality
                        && ResolveLocation(price.City) is var location
                        && (location == marketLocation
                            || location == portalLocation))
                    .ToList();
                if (matches.Count == 0)
                {
                    continue;
                }

                foreach (var match in matches)
                {
                    result.Remove(match);
                }

                result.Add(MergePriceFields(
                    matches,
                    GetDisplayName(marketLocation)));
            }
        }

        return result.AsReadOnly();
    }

    public static IReadOnlyList<ItemWindowMarketPrice> MergeSources(
        IEnumerable<ItemWindowMarketPrice> localPrices,
        IEnumerable<ItemWindowMarketPrice> apiPrices)
    {
        ArgumentNullException.ThrowIfNull(localPrices);
        ArgumentNullException.ThrowIfNull(apiPrices);
        var result = new Dictionary<(string, string, int), ItemWindowMarketPrice>();

        Add(localPrices);
        Add(apiPrices);
        return result.Values.ToArray();

        void Add(IEnumerable<ItemWindowMarketPrice> source)
        {
            foreach (var price in source)
            {
                var key = (price.ItemTypeId, price.City, price.QualityLevel);
                if (!result.TryGetValue(key, out var existing)
                    || LatestReferenceDate(price) > LatestReferenceDate(existing))
                {
                    result[key] = price;
                }
            }
        }
    }

    public static ItemWindowPriceSnapshot CreateSnapshot(
        IEnumerable<ItemWindowMarketPrice> localPrices,
        IEnumerable<ItemWindowMarketPrice> apiPrices,
        IEnumerable<ItemWindowLocationFilterState>? locationFilters,
        ItemWindowQuality selectedQuality)
    {
        var normalizedApi = NormalizeApiPrices(apiPrices);
        var mergedSources = MergeSources(localPrices, normalizedApi);
        var consolidated = ConsolidateLocations(mergedSources);
        var checkedLocations = CreateLocationFilters(locationFilters)
            .Where(filter => filter.IsChecked)
            .Select(filter => filter.Location)
            .ToHashSet();
        var selectedQualityLevel = (int) selectedQuality;

        var mainRows = consolidated
            .Select(price => new ItemWindowMainPrice(
                price,
                ResolveLocation(price.City),
                checkedLocations.Contains(ResolveLocation(price.City))
                && price.QualityLevel == selectedQualityLevel,
                false,
                false))
            .ToList();

        MarkBestPrices(mainRows, checkedLocations, selectedQualityLevel);

        var qualityValues = new Dictionary<
            ItemWindowMarketLocation,
            Dictionary<ItemWindowQuality, ItemWindowQualityPricePoint>>();
        foreach (var price in mergedSources.Where(price =>
                     price.QualityLevel is >= 1 and <= 5))
        {
            var location = ResolveLocation(price.City);
            if (!qualityValues.TryGetValue(location, out var values))
            {
                values = [];
                qualityValues[location] = values;
            }

            values[(ItemWindowQuality) price.QualityLevel] =
                new ItemWindowQualityPricePoint(
                    price.SellPriceMin,
                    price.SellPriceMinDate);
        }

        var qualityRows = new List<ItemWindowQualityPrice>();
        foreach (var (location, values) in qualityValues)
        {
            qualityRows.Add(new ItemWindowQualityPrice(
                location,
                GetDisplayName(location),
                checkedLocations.Contains(location),
                new ReadOnlyDictionary<
                    ItemWindowQuality,
                    ItemWindowQualityPricePoint>(values)));
        }

        return new ItemWindowPriceSnapshot(
            mergedSources,
            mainRows.AsReadOnly(),
            qualityRows.AsReadOnly());
    }

    private static IReadOnlyList<ItemWindowMarketPrice> ConsolidateLocations(
        IEnumerable<ItemWindowMarketPrice> prices)
    {
        var result = new Dictionary<
            (ItemWindowMarketLocation, int),
            ItemWindowMarketPrice>();
        foreach (var price in prices)
        {
            var key = (ResolveLocation(price.City), price.QualityLevel);
            if (!result.TryGetValue(key, out var existing))
            {
                result[key] = price;
                continue;
            }

            result[key] = existing with
            {
                SellPriceMin = NewerValue(
                    existing.SellPriceMin,
                    existing.SellPriceMinDate,
                    price.SellPriceMin,
                    price.SellPriceMinDate),
                SellPriceMinDate = NewerDate(
                    existing.SellPriceMinDate,
                    price.SellPriceMinDate),
                SellPriceMax = NewerValue(
                    existing.SellPriceMax,
                    existing.SellPriceMaxDate,
                    price.SellPriceMax,
                    price.SellPriceMaxDate),
                SellPriceMaxDate = NewerDate(
                    existing.SellPriceMaxDate,
                    price.SellPriceMaxDate),
                BuyPriceMin = NewerValue(
                    existing.BuyPriceMin,
                    existing.BuyPriceMinDate,
                    price.BuyPriceMin,
                    price.BuyPriceMinDate),
                BuyPriceMinDate = NewerDate(
                    existing.BuyPriceMinDate,
                    price.BuyPriceMinDate),
                BuyPriceMax = NewerValue(
                    existing.BuyPriceMax,
                    existing.BuyPriceMaxDate,
                    price.BuyPriceMax,
                    price.BuyPriceMaxDate),
                BuyPriceMaxDate = NewerDate(
                    existing.BuyPriceMaxDate,
                    price.BuyPriceMaxDate)
            };
        }

        return result.Values.ToArray();
    }

    private static void MarkBestPrices(
        IList<ItemWindowMainPrice> rows,
        IReadOnlySet<ItemWindowMarketLocation> checkedLocations,
        int selectedQuality)
    {
        var candidates = rows
            .Where(row => checkedLocations.Contains(row.Location))
            .ToList();
        var visible = candidates
            .Where(row => row.IsVisible
                          && row.Price.QualityLevel == selectedQuality)
            .ToList();
        if (visible.Count == 0)
        {
            return;
        }

        var maxBuy = 0UL;
        foreach (var row in candidates.Where(row =>
                     row.Price.QualityLevel == selectedQuality))
        {
            if (row.Price.BuyPriceMax > maxBuy)
            {
                maxBuy = row.Price.BuyPriceMax;
            }
        }

        var bestBuy = visible.FirstOrDefault(row =>
            row.Price.BuyPriceMax == maxBuy);

        var minSell = ulong.MaxValue;
        foreach (var row in candidates.Where(row =>
                     row.Price.QualityLevel == selectedQuality))
        {
            if (row.Price.SellPriceMin != 0
                && row.Price.SellPriceMin < minSell)
            {
                minSell = row.Price.SellPriceMin;
            }
        }

        var bestSell = visible.FirstOrDefault(row =>
            row.Price.SellPriceMin == minSell);
        for (var index = 0; index < rows.Count; index++)
        {
            rows[index] = rows[index] with
            {
                IsBestBuyMaxPrice = ReferenceEquals(rows[index], bestBuy),
                IsBestSellMinPrice = ReferenceEquals(rows[index], bestSell)
            };
        }
    }

    private static ItemWindowMarketPrice MergePriceFields(
        IReadOnlyList<ItemWindowMarketPrice> prices,
        string city)
    {
        var first = prices[0];
        var result = new ItemWindowMarketPrice(
            first.ItemTypeId,
            city,
            first.QualityLevel,
            0,
            DateTime.MinValue,
            0,
            DateTime.MinValue,
            0,
            DateTime.MinValue,
            0,
            DateTime.MinValue);
        foreach (var price in prices)
        {
            result = result with
            {
                SellPriceMin = NewerValue(
                    result.SellPriceMin,
                    result.SellPriceMinDate,
                    price.SellPriceMin,
                    price.SellPriceMinDate),
                SellPriceMinDate = NewerDate(
                    result.SellPriceMinDate,
                    price.SellPriceMinDate),
                SellPriceMax = NewerValue(
                    result.SellPriceMax,
                    result.SellPriceMaxDate,
                    price.SellPriceMax,
                    price.SellPriceMaxDate),
                SellPriceMaxDate = NewerDate(
                    result.SellPriceMaxDate,
                    price.SellPriceMaxDate),
                BuyPriceMin = NewerValue(
                    result.BuyPriceMin,
                    result.BuyPriceMinDate,
                    price.BuyPriceMin,
                    price.BuyPriceMinDate),
                BuyPriceMinDate = NewerDate(
                    result.BuyPriceMinDate,
                    price.BuyPriceMinDate),
                BuyPriceMax = NewerValue(
                    result.BuyPriceMax,
                    result.BuyPriceMaxDate,
                    price.BuyPriceMax,
                    price.BuyPriceMaxDate),
                BuyPriceMaxDate = NewerDate(
                    result.BuyPriceMaxDate,
                    price.BuyPriceMaxDate)
            };
        }

        return result;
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

    private static DateTime LatestReferenceDate(ItemWindowMarketPrice price)
    {
        return price.SellPriceMaxDate > price.BuyPriceMaxDate
            ? price.SellPriceMaxDate
            : price.BuyPriceMaxDate;
    }

    private static ulong NewerValue(
        ulong currentValue,
        DateTime currentDate,
        ulong candidateValue,
        DateTime candidateDate)
    {
        return candidateDate > currentDate ? candidateValue : currentValue;
    }

    private static DateTime NewerDate(DateTime current, DateTime candidate)
    {
        return candidate > current ? candidate : current;
    }
}
