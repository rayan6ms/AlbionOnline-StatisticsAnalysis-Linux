using System;
using StatisticsAnalysisTool.Trade.Mails;
using StatisticsAnalysisTool.Trade.Market;
using StatisticsAnalysisTool.Trade.PlayerTrades;
using PortableAuctionEntry = StatisticsAnalysisTool.ApplicationCore.Trade.TradeAuctionEntry;
using PortableInstantContent = StatisticsAnalysisTool.ApplicationCore.Trade.TradeInstantBuySellContent;
using PortableMailContent = StatisticsAnalysisTool.ApplicationCore.Trade.TradeMailContent;
using PortablePlayerContent = StatisticsAnalysisTool.ApplicationCore.Trade.TradePlayerContent;
using PortablePlayerDirection = StatisticsAnalysisTool.ApplicationCore.Trade.TradePlayerDirection;
using PortableRecord = StatisticsAnalysisTool.ApplicationCore.Trade.TradeRecord;
using PortableType = StatisticsAnalysisTool.ApplicationCore.Trade.TradeRecordType;

namespace StatisticsAnalysisTool.Trade;

public static class TradeRecordMapping
{
    public static PortableRecord ToPortable(Trade trade)
    {
        return trade.Type switch
        {
            TradeType.Mail => new PortableRecord
            {
                Type = PortableType.Mail,
                Id = trade.Id,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                MailTypeText = trade.MailTypeText,
                Guid = trade.Guid,
                MailContent = ToPortable(trade.MailContent),
                Description = trade.Description
            },
            TradeType.InstantBuy => new PortableRecord
            {
                Type = PortableType.InstantBuy,
                Id = trade.Id,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                InstantBuySellContent = ToPortable(
                    trade.InstantBuySellContent),
                AuctionEntry = ToPortable(trade.AuctionEntry),
                Description = trade.Description,
                ItemIndex = trade.ItemIndex
            },
            TradeType.InstantSell => new PortableRecord
            {
                Type = PortableType.InstantSell,
                Id = trade.Id,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                InstantBuySellContent = ToPortable(
                    trade.InstantBuySellContent),
                AuctionEntry = ToPortable(trade.AuctionEntry),
                Description = trade.Description
            },
            TradeType.ManualBuy => new PortableRecord
            {
                Type = PortableType.ManualBuy,
                Id = trade.Id,
                Ticks = trade.Ticks,
                InstantBuySellContent = ToPortable(
                    trade.InstantBuySellContent),
                Description = trade.Description
            },
            TradeType.ManualSell => new PortableRecord
            {
                Type = PortableType.ManualSell,
                Id = trade.Id,
                Ticks = trade.Ticks,
                InstantBuySellContent = ToPortable(
                    trade.InstantBuySellContent),
                Description = trade.Description
            },
            TradeType.Crafting => new PortableRecord
            {
                Type = PortableType.Crafting,
                Id = trade.Id,
                Ticks = trade.Ticks,
                InstantBuySellContent = ToPortable(
                    trade.InstantBuySellContent),
                Description = trade.Description,
                ItemIndex = trade.ItemIndex
            },
            TradeType.PlayerTradeIncoming or TradeType.PlayerTradeOutgoing =>
                new PortableRecord
                {
                    Type = ToPortable(trade.Type),
                    Id = trade.Id,
                    Ticks = trade.Ticks,
                    ClusterIndex = trade.ClusterIndex,
                    Description = trade.Description,
                    ItemIndex = trade.ItemIndex,
                    Guid = trade.Guid,
                    PlayerTradeContent = ToPortable(trade.PlayerTradeContent)
                },
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    public static Trade ToWindows(PortableRecord trade)
    {
        return trade.Type switch
        {
            PortableType.Mail => new Trade
            {
                Id = trade.Id,
                Type = TradeType.Mail,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                MailTypeText = trade.MailTypeText,
                Guid = trade.Guid,
                MailContent = ToWindows(trade.MailContent),
                Description = trade.Description
            },
            PortableType.InstantBuy => new Trade
            {
                Id = trade.Id,
                Type = TradeType.InstantBuy,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                AuctionEntry = ToWindows(trade.AuctionEntry),
                InstantBuySellContent = ToWindows(
                    trade.InstantBuySellContent),
                Description = trade.Description,
                ItemIndex = trade.ItemIndex
            },
            PortableType.InstantSell => new Trade
            {
                Id = trade.Id,
                Type = TradeType.InstantSell,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                AuctionEntry = ToWindows(trade.AuctionEntry),
                InstantBuySellContent = ToWindows(
                    trade.InstantBuySellContent),
                Description = trade.Description
            },
            PortableType.ManualBuy => new Trade
            {
                Type = TradeType.ManualBuy,
                Id = trade.Id,
                Ticks = trade.Ticks,
                InstantBuySellContent = ToWindows(
                    trade.InstantBuySellContent),
                Description = trade.Description
            },
            PortableType.ManualSell => new Trade
            {
                Type = TradeType.ManualSell,
                Id = trade.Id,
                Ticks = trade.Ticks,
                InstantBuySellContent = ToWindows(
                    trade.InstantBuySellContent),
                Description = trade.Description
            },
            PortableType.Crafting => new Trade
            {
                Type = TradeType.Crafting,
                Id = trade.Id,
                Ticks = trade.Ticks,
                ClusterIndex = trade.ClusterIndex,
                InstantBuySellContent = ToWindows(
                    trade.InstantBuySellContent),
                Description = trade.Description,
                ItemIndex = trade.ItemIndex
            },
            PortableType.PlayerTradeIncoming
                or PortableType.PlayerTradeOutgoing => new Trade
                {
                    Type = ToWindows(trade.Type),
                    Id = trade.Id,
                    Ticks = trade.Ticks,
                    ClusterIndex = trade.ClusterIndex,
                    Description = trade.Description,
                    ItemIndex = trade.ItemIndex,
                    Guid = trade.Guid,
                    PlayerTradeContent = ToWindows(trade.PlayerTradeContent)
                },
            _ => null
        };
    }

    private static PortableType ToPortable(TradeType type)
    {
        return type switch
        {
            TradeType.PlayerTradeIncoming => PortableType.PlayerTradeIncoming,
            TradeType.PlayerTradeOutgoing => PortableType.PlayerTradeOutgoing,
            _ => PortableType.Unknown
        };
    }

    private static TradeType ToWindows(PortableType type)
    {
        return type switch
        {
            PortableType.PlayerTradeIncoming => TradeType.PlayerTradeIncoming,
            PortableType.PlayerTradeOutgoing => TradeType.PlayerTradeOutgoing,
            _ => TradeType.Unknown
        };
    }

    private static PortableMailContent ToPortable(MailContent content)
    {
        return content is null
            ? null
            : new PortableMailContent
            {
                UsedQuantity = content.UsedQuantity,
                Quantity = content.Quantity,
                UniqueItemName = content.UniqueItemName,
                InternalTotalPriceWithoutTax =
                    content.InternalTotalPriceWithoutTax,
                InternalUnitPricePaidWithOverpayment =
                    content.InternalUnitPricePaidWithOverpayment,
                InternalTotalDistanceFee = content.InternalTotalDistanceFee,
                TaxRate = content.TaxRate,
                TaxSetupRate = content.TaxSetupRate
            };
    }

    private static MailContent ToWindows(PortableMailContent content)
    {
        return content is null
            ? new MailContent()
            : new MailContent
            {
                UsedQuantity = content.UsedQuantity,
                Quantity = content.Quantity,
                UniqueItemName = content.UniqueItemName,
                InternalTotalPriceWithoutTax =
                    content.InternalTotalPriceWithoutTax,
                InternalUnitPricePaidWithOverpayment =
                    content.InternalUnitPricePaidWithOverpayment,
                InternalTotalDistanceFee = content.InternalTotalDistanceFee,
                TaxRate = content.TaxRate,
                TaxSetupRate = content.TaxSetupRate
            };
    }

    private static PortableInstantContent ToPortable(
        InstantBuySellContent content)
    {
        return content is null
            ? null
            : new PortableInstantContent
            {
                InternalUnitPrice = content.InternalUnitPrice,
                InternalDistanceFee = content.InternalDistanceFee,
                Quantity = content.Quantity,
                TaxRate = content.TaxRate
            };
    }

    private static InstantBuySellContent ToWindows(
        PortableInstantContent content)
    {
        return content is null
            ? new InstantBuySellContent()
            : new InstantBuySellContent
            {
                InternalUnitPrice = content.InternalUnitPrice,
                InternalDistanceFee = content.InternalDistanceFee,
                Quantity = content.Quantity,
                TaxRate = content.TaxRate
            };
    }

    private static PortablePlayerContent ToPortable(
        PlayerTradeContent content)
    {
        return content is null
            ? null
            : new PortablePlayerContent
            {
                PartnerName = content.PartnerName,
                Direction = (PortablePlayerDirection)(int)content.Direction,
                IsSilver = content.IsSilver,
                Quantity = content.Quantity,
                InternalSilver = content.InternalSilver
            };
    }

    private static PlayerTradeContent ToWindows(
        PortablePlayerContent content)
    {
        return content is null
            ? new PlayerTradeContent()
            : new PlayerTradeContent
            {
                PartnerName = content.PartnerName,
                Direction = (PlayerTradeDirection)(int)content.Direction,
                IsSilver = content.IsSilver,
                Quantity = content.Quantity,
                InternalSilver = content.InternalSilver
            };
    }

    private static PortableAuctionEntry ToPortable(AuctionEntry entry)
    {
        return entry is null
            ? null
            : new PortableAuctionEntry
            {
                Id = entry.Id,
                UnitPriceSilver = entry.UnitPriceSilver,
                TotalDistanceFee = entry.TotalDistanceFee,
                TotalPriceSilver = entry.TotalPriceSilver,
                Amount = entry.Amount,
                Tier = entry.Tier,
                IsFinished = entry.IsFinished,
                AuctionType = entry.AuctionType,
                HasBuyerFetched = entry.HasBuyerFetched,
                HasSellerFetched = entry.HasSellerFetched,
                SellerCharacterId = entry.SellerCharacterId,
                SellerName = entry.SellerName,
                BuyerCharacterId = entry.BuyerCharacterId,
                BuyerName = entry.BuyerName,
                ItemTypeId = entry.ItemTypeId,
                ItemGroupTypeId = entry.ItemGroupTypeId,
                EnchantmentLevel = entry.EnchantmentLevel,
                QualityLevel = entry.QualityLevel,
                Expires = entry.Expires,
                ReferenceId = entry.ReferenceId
            };
    }

    private static AuctionEntry ToWindows(PortableAuctionEntry entry)
    {
        return entry is null
            ? null
            : new AuctionEntry
            {
                Id = entry.Id,
                UnitPriceSilver = entry.UnitPriceSilver,
                TotalDistanceFee = entry.TotalDistanceFee,
                TotalPriceSilver = entry.TotalPriceSilver,
                Amount = entry.Amount,
                Tier = entry.Tier,
                IsFinished = entry.IsFinished,
                AuctionType = entry.AuctionType,
                HasBuyerFetched = entry.HasBuyerFetched,
                HasSellerFetched = entry.HasSellerFetched,
                SellerCharacterId = entry.SellerCharacterId,
                SellerName = entry.SellerName,
                BuyerCharacterId = entry.BuyerCharacterId,
                BuyerName = entry.BuyerName,
                ItemTypeId = entry.ItemTypeId,
                ItemGroupTypeId = entry.ItemGroupTypeId,
                EnchantmentLevel = entry.EnchantmentLevel,
                QualityLevel = entry.QualityLevel,
                Expires = entry.Expires,
                ReferenceId = entry.ReferenceId
            };
    }
}
