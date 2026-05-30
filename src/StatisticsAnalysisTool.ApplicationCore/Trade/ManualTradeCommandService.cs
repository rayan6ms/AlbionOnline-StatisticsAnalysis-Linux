namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum ManualTradeCommandStatus
{
    RejectedZeroValue,
    RejectedInvalidType,
    Accepted,
    PersistentDuplicate,
    RecentDuplicate
}

public sealed record ManualTradeCommand(
    TradeRecordType Type,
    long Value,
    string? Description);

public sealed record ManualTradeCommandResult(
    ManualTradeCommandStatus Status,
    TradeRecord? Record,
    TradeSessionSnapshot Snapshot)
{
    public bool WasAccepted => Status == ManualTradeCommandStatus.Accepted;
}

public sealed class ManualTradeCommandService
{
    private const long InternalFactor = 10_000L;
    private readonly TradeSessionService _tradeSession;
    private readonly Func<long> _utcTicksProvider;

    public ManualTradeCommandService(
        TradeSessionService tradeSession,
        Func<long>? utcTicksProvider = null)
    {
        ArgumentNullException.ThrowIfNull(tradeSession);
        _tradeSession = tradeSession;
        _utcTicksProvider = utcTicksProvider
                            ?? (() => DateTime.UtcNow.Ticks);
    }

    public ManualTradeCommandResult Execute(ManualTradeCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.Value == 0)
        {
            return Rejected(ManualTradeCommandStatus.RejectedZeroValue);
        }

        if (command.Type is not TradeRecordType.ManualSell
            and not TradeRecordType.ManualBuy)
        {
            return Rejected(ManualTradeCommandStatus.RejectedInvalidType);
        }

        var ticks = _utcTicksProvider();
        var record = new TradeRecord
        {
            Ticks = ticks,
            Type = command.Type,
            Id = ticks,
            Description = command.Description,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = ToInternalValue(command.Value),
                Quantity = 1,
                TaxRate = 0
            }
        };
        var liveIdentity = new TradeLiveIdentity(
            record.Id,
            record.Ticks,
            record.Type,
            record.ItemIndex,
            Guid.NewGuid(),
            null,
            null);
        var addResult = _tradeSession.Add(record, liveIdentity);
        return new ManualTradeCommandResult(
            ToCommandStatus(addResult.Status),
            record,
            addResult.Snapshot);
    }

    private ManualTradeCommandResult Rejected(
        ManualTradeCommandStatus status)
    {
        return new ManualTradeCommandResult(
            status,
            null,
            _tradeSession.Current);
    }

    private static ManualTradeCommandStatus ToCommandStatus(
        TradeRecordAddStatus status)
    {
        return status switch
        {
            TradeRecordAddStatus.Accepted =>
                ManualTradeCommandStatus.Accepted,
            TradeRecordAddStatus.PersistentDuplicate =>
                ManualTradeCommandStatus.PersistentDuplicate,
            TradeRecordAddStatus.RecentDuplicate =>
                ManualTradeCommandStatus.RecentDuplicate,
            _ => throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                null)
        };
    }

    private static long ToInternalValue(long value)
    {
        return unchecked((long) Math.Round((double) value * InternalFactor));
    }
}
