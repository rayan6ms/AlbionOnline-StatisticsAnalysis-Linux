namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed class TradeItemRankingService
{
    public TradeItemRankingResult BuildRankings(
        IEnumerable<TradeItemRankingRecord>? trades,
        int maxEntries)
    {
        var tradeEntries = new List<TradeItemRankingEntry>();
        var aggregatedItemRankings = new Dictionary<string,
            TradeItemRankingAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var trade in trades ?? [])
        {
            if (string.IsNullOrWhiteSpace(trade.ItemUniqueName))
            {
                continue;
            }

            AggregateTrade(aggregatedItemRankings, trade);
            tradeEntries.Add(CreateSingleTradeEntry(trade));
        }

        var itemRankings = aggregatedItemRankings
            .Values
            .Select(CreateEntryBase)
            .ToList();

        return new TradeItemRankingResult(
            BuildRanking(
                tradeEntries
                    .Where(entry => entry.NetProfit > 0d)
                    .OrderByDescending(entry => entry.NetProfit)
                    .ThenByDescending(entry => entry.SoldQuantity)
                    .ThenBy(
                        entry => entry.ItemName,
                        StringComparer.CurrentCultureIgnoreCase),
                maxEntries,
                entry => entry.NetProfit),
            BuildRanking(
                tradeEntries
                    .Where(entry => entry.NetProfit < 0d)
                    .OrderBy(entry => entry.NetProfit)
                    .ThenByDescending(entry => entry.BoughtQuantity)
                    .ThenBy(
                        entry => entry.ItemName,
                        StringComparer.CurrentCultureIgnoreCase),
                maxEntries,
                entry => entry.NetProfit),
            BuildRanking(
                itemRankings
                    .Where(entry =>
                        entry.BoughtQuantity > 0
                        && entry.InvestedCapital > 0d)
                    .OrderByDescending(entry => entry.Roi)
                    .ThenByDescending(entry => entry.NetProfit)
                    .ThenBy(
                        entry => entry.ItemName,
                        StringComparer.CurrentCultureIgnoreCase),
                maxEntries,
                entry => entry.Roi),
            BuildRanking(
                itemRankings
                    .Where(entry => entry.SoldQuantity > 0)
                    .OrderByDescending(entry => entry.SoldQuantity)
                    .ThenByDescending(entry => entry.NetProfit)
                    .ThenBy(
                        entry => entry.ItemName,
                        StringComparer.CurrentCultureIgnoreCase),
                maxEntries,
                entry => entry.SoldQuantity),
            BuildRanking(
                itemRankings
                    .Where(entry => entry.BoughtQuantity > 0)
                    .OrderByDescending(entry => entry.BoughtQuantity)
                    .ThenByDescending(entry => entry.NetProfit)
                    .ThenBy(
                        entry => entry.ItemName,
                        StringComparer.CurrentCultureIgnoreCase),
                maxEntries,
                entry => entry.BoughtQuantity));
    }

    private static void AggregateTrade(
        Dictionary<string, TradeItemRankingAccumulator> rankings,
        TradeItemRankingRecord trade)
    {
        if (!rankings.TryGetValue(
                trade.ItemUniqueName,
                out var accumulator))
        {
            accumulator = new TradeItemRankingAccumulator(
                trade.ItemUniqueName,
                trade.ItemName,
                trade.TierLevelDisplay);
            rankings[trade.ItemUniqueName] = accumulator;
        }

        accumulator.Sold += trade.Values.Sold;
        accumulator.Bought += trade.Values.Bought;
        accumulator.Tax += trade.Values.Tax;
        accumulator.SoldQuantity += trade.Values.SoldQuantity;
        accumulator.BoughtQuantity += trade.Values.BoughtQuantity;
        accumulator.TradeCount++;

        if (string.IsNullOrWhiteSpace(accumulator.ItemName))
        {
            accumulator.ItemName = trade.ItemName;
        }

        if (string.IsNullOrWhiteSpace(accumulator.TierLevelDisplay))
        {
            accumulator.TierLevelDisplay = trade.TierLevelDisplay;
        }

        if (string.IsNullOrWhiteSpace(accumulator.ItemUniqueName))
        {
            accumulator.ItemUniqueName = trade.ItemUniqueName;
        }
    }

    private static TradeItemRankingEntry CreateSingleTradeEntry(
        TradeItemRankingRecord trade)
    {
        var netProfit = trade.Values.Sold
                        - trade.Values.Bought
                        - trade.Values.Tax;
        var investedCapital = trade.Values.Bought + trade.Values.Tax;

        return new TradeItemRankingEntry
        {
            ItemUniqueName = trade.ItemUniqueName,
            ItemName = trade.ItemName,
            TierLevelDisplay = trade.TierLevelDisplay,
            NetProfit = netProfit,
            Roi = investedCapital > 0d
                ? netProfit / investedCapital * 100d
                : 0d,
            InvestedCapital = investedCapital,
            SoldQuantity = trade.Values.SoldQuantity,
            BoughtQuantity = trade.Values.BoughtQuantity,
            TradeCount = 1
        };
    }

    private static IReadOnlyList<TradeItemRankingEntry> BuildRanking(
        IEnumerable<TradeItemRankingEntry> entries,
        int maxEntries,
        Func<TradeItemRankingEntry, double> highlightValueSelector)
    {
        return entries
            .Take(Math.Max(1, maxEntries))
            .Select((entry, index) => entry with
            {
                Rank = index + 1,
                HighlightValue = highlightValueSelector(entry)
            })
            .ToList();
    }

    private static TradeItemRankingEntry CreateEntryBase(
        TradeItemRankingAccumulator accumulator)
    {
        var netProfit = accumulator.Sold
                        - accumulator.Bought
                        - accumulator.Tax;
        var investedCapital = accumulator.Bought + accumulator.Tax;

        return new TradeItemRankingEntry
        {
            ItemUniqueName = accumulator.ItemUniqueName,
            ItemName = accumulator.ItemName,
            TierLevelDisplay = accumulator.TierLevelDisplay,
            NetProfit = netProfit,
            Roi = investedCapital > 0d
                ? netProfit / investedCapital * 100d
                : 0d,
            InvestedCapital = investedCapital,
            SoldQuantity = accumulator.SoldQuantity,
            BoughtQuantity = accumulator.BoughtQuantity,
            TradeCount = accumulator.TradeCount
        };
    }

    private sealed class TradeItemRankingAccumulator(
        string itemUniqueName,
        string itemName,
        string tierLevelDisplay)
    {
        public string ItemUniqueName { get; set; } = itemUniqueName;

        public string ItemName { get; set; } = itemName;

        public string TierLevelDisplay { get; set; } = tierLevelDisplay;

        public double Sold { get; set; }

        public double Bought { get; set; }

        public double Tax { get; set; }

        public long SoldQuantity { get; set; }

        public long BoughtQuantity { get; set; }

        public int TradeCount { get; set; }
    }
}
