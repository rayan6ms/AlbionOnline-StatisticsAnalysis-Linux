using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Localization;
using PortableEntry = StatisticsAnalysisTool.ApplicationCore.Trade.TradeItemRankingEntry;
using PortableRecord = StatisticsAnalysisTool.ApplicationCore.Trade.TradeItemRankingRecord;
using PortableResult = StatisticsAnalysisTool.ApplicationCore.Trade.TradeItemRankingResult;
using PortableService = StatisticsAnalysisTool.ApplicationCore.Trade.TradeItemRankingService;
using PortableValues = StatisticsAnalysisTool.ApplicationCore.Trade.TradeProfitRecord;

namespace StatisticsAnalysisTool.Trade;

public sealed class TradeItemRankingService
{
    private enum HighlightDisplayKind
    {
        NetProfit,
        Roi,
        SoldQuantity,
        BoughtQuantity
    }

    private readonly TradeAnalyticsValueService _valueService = new();
    private readonly PortableService _portableService = new();

    public TradeItemRankingResult BuildRankings(
        IEnumerable<Trade> trades,
        int maxEntries)
    {
        var records = (trades ?? [])
            .Where(trade => trade is not null)
            .Select(ToPortableRecord)
            .ToList();
        var result = _portableService.BuildRankings(records, maxEntries);

        return ToWindowsResult(result);
    }

    private PortableRecord ToPortableRecord(Trade trade)
    {
        var itemKey = ResolveItemKey(trade);
        var metadata = ResolveItemMetadata(trade, itemKey);
        var breakdown = _valueService.GetBreakdown(trade);

        return new PortableRecord(
            itemKey,
            metadata.ItemName,
            metadata.TierLevelDisplay,
            new PortableValues(
                trade.Timestamp,
                breakdown.Sold,
                breakdown.Bought,
                breakdown.Tax,
                breakdown.SoldQuantity,
                breakdown.BoughtQuantity));
    }

    private static TradeItemRankingResult ToWindowsResult(
        PortableResult result)
    {
        return new TradeItemRankingResult
        {
            TopItemsByProfit = MapEntries(
                result.TopItemsByProfit,
                HighlightDisplayKind.NetProfit),
            TopItemsByLoss = MapEntries(
                result.TopItemsByLoss,
                HighlightDisplayKind.NetProfit),
            TopItemsByRoi = MapEntries(
                result.TopItemsByRoi,
                HighlightDisplayKind.Roi),
            TopSoldItemsByVolume = MapEntries(
                result.TopSoldItemsByVolume,
                HighlightDisplayKind.SoldQuantity),
            TopBoughtItemsByVolume = MapEntries(
                result.TopBoughtItemsByVolume,
                HighlightDisplayKind.BoughtQuantity)
        };
    }

    private static IReadOnlyList<TradeItemRankingEntry> MapEntries(
        IEnumerable<PortableEntry> entries,
        HighlightDisplayKind displayKind)
    {
        return entries
            .Select(entry => new TradeItemRankingEntry
            {
                Rank = entry.Rank,
                ItemUniqueName = entry.ItemUniqueName,
                ItemName = entry.ItemName,
                TierLevelDisplay = entry.TierLevelDisplay,
                NetProfit = entry.NetProfit,
                Roi = entry.Roi,
                InvestedCapital = entry.InvestedCapital,
                SoldQuantity = entry.SoldQuantity,
                BoughtQuantity = entry.BoughtQuantity,
                TradeCount = entry.TradeCount,
                HighlightValue = entry.HighlightValue,
                HighlightValueDisplay = CreateHighlightDisplay(
                    entry,
                    displayKind)
            })
            .ToList();
    }

    private static string CreateHighlightDisplay(
        PortableEntry entry,
        HighlightDisplayKind displayKind)
    {
        return displayKind switch
        {
            HighlightDisplayKind.NetProfit =>
                entry.NetProfit.ToChartTooltipNumberString(),
            HighlightDisplayKind.Roi => CreateRoiHighlightDisplay(entry),
            HighlightDisplayKind.SoldQuantity =>
                entry.SoldQuantity.ToString("N0", CultureInfo.CurrentCulture),
            HighlightDisplayKind.BoughtQuantity =>
                entry.BoughtQuantity.ToString("N0", CultureInfo.CurrentCulture),
            _ => string.Empty
        };
    }

    private static string CreateRoiHighlightDisplay(PortableEntry entry)
    {
        var soldText = LocalizationController
            .Translation("SOLD")
            .ToLower(CultureInfo.CurrentCulture);
        var boughtText = LocalizationController
            .Translation("BOUGHT")
            .ToLower(CultureInfo.CurrentCulture);
        var roiDisplay =
            $"{entry.Roi.ToString("N2", CultureInfo.CurrentCulture)} %";
        var soldQuantityDisplay = entry.SoldQuantity.ToString(
            "N0",
            CultureInfo.CurrentCulture);
        var boughtQuantityDisplay = entry.BoughtQuantity.ToString(
            "N0",
            CultureInfo.CurrentCulture);

        return $"{roiDisplay} ({soldQuantityDisplay} {soldText} | "
               + $"{boughtQuantityDisplay} {boughtText})";
    }

    private static string ResolveItemKey(Trade trade)
    {
        return trade.Item?.UniqueName
               ?? trade.MailContent?.UniqueItemName
               ?? trade.AuctionEntry?.ItemTypeId
               ?? string.Empty;
    }

    private static TradeItemMetadata ResolveItemMetadata(
        Trade trade,
        string itemKey)
    {
        if (trade.Item != null)
        {
            return new TradeItemMetadata(
                trade.Item.LocalizedName,
                trade.Item.TierLevelString);
        }

        var itemName = string.IsNullOrWhiteSpace(trade.DisplayItemName) ? itemKey : trade.DisplayItemName;
        return new TradeItemMetadata(itemName, string.Empty);
    }

    private readonly record struct TradeItemMetadata(
        string ItemName,
        string TierLevelDisplay);
}
