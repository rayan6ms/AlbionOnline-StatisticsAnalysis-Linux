using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed class TradeQueryMetadataResolver
{
    private const string EncodedIslandPrefix = "PLAYER_TRADE_ISLAND|";
    private const string EncodedHideoutPrefix = "PLAYER_TRADE_HIDEOUT|";
    private const string LegacyIslandPrefix = "ISLAND_";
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

    private readonly ItemCatalog _itemCatalog;
    private readonly WorldCatalog _worldCatalog;
    private readonly string _cultureName;
    private readonly Func<string, string> _translate;

    public TradeQueryMetadataResolver(
        ItemCatalog itemCatalog,
        WorldCatalog worldCatalog,
        string cultureName,
        Func<string, string> translate)
    {
        _itemCatalog = itemCatalog ?? ItemCatalog.Empty;
        _worldCatalog = worldCatalog ?? WorldCatalog.Empty;
        _cultureName = cultureName ?? string.Empty;
        _translate = translate ?? (key => key);
    }

    public string CultureName => _cultureName;

    public TradeQuerySource Resolve(TradeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var isGoldMarketTrade =
            record.Type is TradeRecordType.InstantBuy
                or TradeRecordType.InstantSell
            && record.ItemIndex <= 0
            && string.Equals(
                record.AuctionEntry?.ItemTypeId,
                GoldMarketTradeRequest.ItemTypeId,
                StringComparison.Ordinal);
        var item = isGoldMarketTrade ? null : ResolveItem(record);
        var itemUniqueName = isGoldMarketTrade
            ? GoldMarketTradeRequest.ItemTypeId
            : item?.UniqueName
              ?? record.MailContent?.UniqueItemName
              ?? record.AuctionEntry?.ItemTypeId
              ?? string.Empty;
        var itemName = isGoldMarketTrade
            ? _translate("GOLD")
            : item?.GetLocalizedName(_cultureName)
              ?? itemUniqueName;
        return new TradeQuerySource(
            record,
            new TradeQueryMetadata
            {
                ItemUniqueName = itemUniqueName,
                ItemName = itemName,
                TierLevelDisplay = item?.TierLevel ?? string.Empty,
                ItemTier = item?.Tier,
                ItemEnchantmentLevel = item?.EnchantmentLevel,
                LocationName = ResolveLocationName(record.ClusterIndex),
                MailTypeDescription = ResolveMailTypeDescription(
                    record.MailTypeText)
            });
    }

    public static TradeMarketLocation ResolveLocation(string? location)
    {
        if (string.IsNullOrEmpty(location))
        {
            return TradeMarketLocation.Unknown;
        }

        var atIndex = location.LastIndexOf('@');
        var relevantPart = atIndex >= 0
            ? location[(atIndex + 1)..]
            : location;
        if (SmugglersNetworkNames.Contains(relevantPart))
        {
            return TradeMarketLocation.SmugglersDen;
        }

        return location switch
        {
            "0007" or "0000-HellDen" or "Thetford" =>
                TradeMarketLocation.ThetfordMarket,
            "1002" or "1000-HellDen" or "Lymhurst" =>
                TradeMarketLocation.LymhurstMarket,
            "2004" or "2000-HellDen" or "Bridgewatch" =>
                TradeMarketLocation.BridgewatchMarket,
            "3008" or "3004-HellDen" or "Martlock" =>
                TradeMarketLocation.MartlockMarket,
            "4002" or "4000-HellDen" or "Fort Sterling" =>
                TradeMarketLocation.FortSterlingMarket,
            "0301" or "Thetford Portal" =>
                TradeMarketLocation.ThetfordPortal,
            "1301" or "Lymhurst Portal" =>
                TradeMarketLocation.LymhurstPortal,
            "2301" or "Bridgewatch Portal" =>
                TradeMarketLocation.BridgewatchPortal,
            "3301" or "Martlock Portal" =>
                TradeMarketLocation.MartlockPortal,
            "4301" or "Fort Sterling Portal" =>
                TradeMarketLocation.FortSterlingPortal,
            "5003" or "Brecilien" =>
                TradeMarketLocation.BrecilienMarket,
            "3005" or "Caerleon" or "3013-Auction2" =>
                TradeMarketLocation.CaerleonMarket,
            "0004" or "Swamp Cross" => TradeMarketLocation.SwampCross,
            "1006" or "Forest Cross" => TradeMarketLocation.ForestCross,
            "2002" or "Steppe Cross" => TradeMarketLocation.SteppeCross,
            "3002" or "Highland Cross" =>
                TradeMarketLocation.HighlandCross,
            "4006" or "Mountain Cross" =>
                TradeMarketLocation.MountainCross,
            "4300" or "Arthurs Rest" => TradeMarketLocation.ArthursRest,
            "1012" or "Merlyns Rest" => TradeMarketLocation.MerlynsRest,
            "0008" or "Morganas Rest" => TradeMarketLocation.MorganasRest,
            "3003" or "Black Market" or "@BLACK_MARKET" =>
                TradeMarketLocation.BlackMarket,
            _ => TradeMarketLocation.Unknown
        };
    }

    private ItemCatalogEntry? ResolveItem(TradeRecord record)
    {
        if (_itemCatalog.TryGet(record.ItemIndex, out var indexed))
        {
            return indexed;
        }

        if (_itemCatalog.TryGet(
                record.MailContent?.UniqueItemName ?? string.Empty,
                out var mailed))
        {
            return mailed;
        }

        return _itemCatalog.TryGet(
            record.AuctionEntry?.ItemTypeId ?? string.Empty,
            out var auctioned)
            ? auctioned
            : null;
    }

    private string ResolveLocationName(string? clusterIndex)
    {
        if (TryGetEncodedLocation(
                clusterIndex,
                EncodedHideoutPrefix,
                "HIDEOUT",
                out var encodedHideout))
        {
            return encodedHideout;
        }

        if (TryGetEncodedLocation(
                clusterIndex,
                EncodedIslandPrefix,
                "ISLAND",
                out var encodedIsland))
        {
            return encodedIsland;
        }

        if (TryGetLegacyIslandName(clusterIndex, out var islandName))
        {
            return $"{_translate("ISLAND")} - {islandName.Trim()}";
        }

        var location = ResolveDisplayLocation(clusterIndex);
        if (location == TradeMarketLocation.Unknown
            && !string.IsNullOrEmpty(clusterIndex)
            && clusterIndex.Contains("HIDEOUT"))
        {
            var parts = clusterIndex.Split('_');
            var hideoutName = parts.Length > 1 ? parts[1] : clusterIndex;
            return $"{hideoutName} ({_translate("HIDEOUT")})";
        }

        if (location == TradeMarketLocation.BlackMarket)
        {
            return "Black Market";
        }

        if (location == TradeMarketLocation.SmugglersDen)
        {
            return "Smuggler's Den";
        }

        return _worldCatalog.ResolveDisplayName(
            clusterIndex,
            null,
            _translate);
    }

    private static TradeMarketLocation ResolveDisplayLocation(
        string? clusterIndex)
    {
        if (string.IsNullOrEmpty(clusterIndex))
        {
            return TradeMarketLocation.Unknown;
        }

        if (clusterIndex.Equals("@BLACK_MARKET"))
        {
            return TradeMarketLocation.BlackMarket;
        }

        if (clusterIndex.Equals("3013-Auction2"))
        {
            return TradeMarketLocation.CaerleonMarket;
        }

        if (clusterIndex.Contains("BLACKBANK")
            || clusterIndex.Contains("SMUGGLER"))
        {
            return TradeMarketLocation.SmugglersDen;
        }

        return Enum.TryParse<TradeMarketLocation>(
            clusterIndex,
            ignoreCase: true,
            out var location)
            ? location
            : TradeMarketLocation.Unknown;
    }

    private bool TryGetEncodedLocation(
        string? clusterIndex,
        string prefix,
        string translationKey,
        out string locationName)
    {
        locationName = string.Empty;
        if (string.IsNullOrWhiteSpace(clusterIndex)
            || !clusterIndex.StartsWith(
                prefix,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = clusterIndex[prefix.Length..].Split(['|'], 2);
        var instanceName = Unescape(parts.ElementAtOrDefault(0));
        var mainClusterIndex = Unescape(parts.ElementAtOrDefault(1));
        if (string.IsNullOrWhiteSpace(instanceName)
            && string.IsNullOrWhiteSpace(mainClusterIndex))
        {
            return false;
        }

        var locationType = _translate(translationKey);
        var mainClusterName = string.IsNullOrWhiteSpace(mainClusterIndex)
            ? string.Empty
            : _worldCatalog.ResolveDisplayName(
                mainClusterIndex,
                null,
                _translate);
        locationName = string.IsNullOrWhiteSpace(instanceName)
            ? string.IsNullOrWhiteSpace(mainClusterName)
                ? locationType
                : $"{locationType} ({mainClusterName})"
            : string.IsNullOrWhiteSpace(mainClusterName)
                ? $"{locationType} - {instanceName.Trim()}"
                : $"{locationType} - {instanceName.Trim()} "
                  + $"({mainClusterName})";
        return true;
    }

    private string ResolveMailTypeDescription(string? mailTypeText)
    {
        return TradeMailSessionService.ConvertToMailType(mailTypeText) switch
        {
            TradeMailType.MarketplaceBuyOrderFinished => _translate("BOUGHT"),
            TradeMailType.MarketplaceSellOrderFinished => _translate("SOLD"),
            TradeMailType.MarketplaceSellOrderExpired =>
                _translate("SELL_EXPIRED"),
            TradeMailType.MarketplaceBuyOrderExpired =>
                _translate("BUY_EXPIRED"),
            _ => _translate("MAIL")
        };
    }

    private static bool TryGetLegacyIslandName(
        string? clusterIndex,
        out string islandName)
    {
        islandName = string.Empty;
        if (string.IsNullOrWhiteSpace(clusterIndex)
            || !clusterIndex.StartsWith(
                LegacyIslandPrefix,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        islandName = clusterIndex[LegacyIslandPrefix.Length..];
        return !string.IsNullOrWhiteSpace(islandName);
    }

    private static string Unescape(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : Uri.UnescapeDataString(value);
    }
}
