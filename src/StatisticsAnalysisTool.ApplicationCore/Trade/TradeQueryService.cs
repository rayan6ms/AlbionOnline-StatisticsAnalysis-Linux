using System.Collections.ObjectModel;
using System.Globalization;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public sealed class TradeQueryService
{
    private readonly TradeRecordValueService _valueService = new();
    private readonly TradeProfitTimeSeriesService _timeSeriesService = new();
    private readonly TradeProfitTimeOfDayService _timeOfDayService = new();
    private readonly TradeItemRankingService _rankingService = new();
    private readonly TradeLocationStatisticsService _locationStatisticsService =
        new();

    public TradeQueryResult Build(
        IEnumerable<TradeQuerySource>? sources,
        TradeQueryOptions options,
        DateTime utcNow,
        CultureInfo? culture = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        culture ??= CultureInfo.CurrentCulture;
        var sourceArray = (sources ?? []).ToArray();
        var selectedIds = options.SelectedRecordIds?.ToHashSet() ?? [];
        var searchText = options.SearchText?.Trim() ?? string.Empty;
        var normalizedOptions = options with
        {
            SearchText = options.SearchText ?? string.Empty,
            SelectedRecordIds = Array.AsReadOnly(
                selectedIds.Order().ToArray())
        };
        var hasNumericSearch = long.TryParse(
            searchText,
            NumberStyles.Any,
            culture,
            out var searchNumber);
        var fromTicks = options.From.Ticks;
        var toDate = options.To.Date;
        var toTicks = toDate == DateTime.MaxValue.Date
            ? DateTime.MaxValue.Ticks
            : toDate.AddDays(1).AddTicks(-1).Ticks;

        // Exact WPF BuildPreviousPeriodFilterContext calculation.
        var currentFromDate = options.From.Date;
        var periodDays = Math.Max(1, (toDate - currentFromDate).Days + 1);
        var previousToDate = currentFromDate > DateTime.MinValue.Date
            ? currentFromDate.AddDays(-1)
            : DateTime.MinValue.Date;
        var previousFromDate = currentFromDate.Ticks >= periodDays * TimeSpan.TicksPerDay
            ? currentFromDate.AddDays(-periodDays)
            : DateTime.MinValue.Date;
        var previousFromTicks = previousFromDate.Ticks;
        var previousToTicks = previousToDate == DateTime.MaxValue.Date
            ? DateTime.MaxValue.Ticks
            : previousToDate.AddDays(1).AddTicks(-1).Ticks;

        var rows = new List<TradeQueryRow>(sourceArray.Length);
        var previousRows = new List<TradeQueryRow>();

        foreach (var source in sourceArray)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source.Record);
            var metadata = source.Metadata ?? TradeQueryMetadata.Empty;
            var values = _valueService.GetValues(source.Record);
            var location = TradeQueryMetadataResolver.ResolveLocation(
                source.Record.ClusterIndex);
            if (Matches(
                    source.Record,
                    metadata,
                    values,
                    location,
                    fromTicks,
                    toTicks,
                    searchText,
                    hasNumericSearch ? searchNumber : null,
                    normalizedOptions))
            {
                rows.Add(new TradeQueryRow(
                    source.Record,
                    metadata,
                    location,
                    values.Analytics,
                    selectedIds.Contains(source.Record.Id)));
            }
            else if (currentFromDate > DateTime.MinValue.Date
                     && Matches(
                         source.Record,
                         metadata,
                         values,
                         location,
                         previousFromTicks,
                         previousToTicks,
                         searchText,
                         hasNumericSearch ? searchNumber : null,
                         normalizedOptions))
            {
                previousRows.Add(new TradeQueryRow(
                    source.Record,
                    metadata,
                    location,
                    values.Analytics,
                    false));
            }
        }

        var orderedRows = rows
            .OrderByDescending(row => row.Record.Ticks)
            .ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var analytics = orderedRows.Select(row => row.Analytics).ToArray();
        var rankings = orderedRows.Select(row => new TradeItemRankingRecord(
            row.Metadata.ItemUniqueName,
            row.Metadata.ItemName,
            row.Metadata.TierLevelDisplay,
            row.Analytics)).ToArray();
        var overview = BuildOverview(orderedRows, utcNow);
        var previousTotals = BuildOverviewValue(
            previousRows,
            utcNow,
            TradeOverviewPeriod.Total);
        var selectedLocationFilter = ResolveSelectedLocations(normalizedOptions);
        var locationStatistics = _locationStatisticsService.Build(
            orderedRows.Select(row => new TradeQuerySource(
                row.Record,
                row.Metadata)),
            selectedLocationFilter);
        var result = new TradeQueryResult(
            Array.AsReadOnly(orderedRows),
            orderedRows.Length,
            sourceArray.Length,
            orderedRows.Count(row => row.IsSelected),
            overview,
            _timeSeriesService.BuildTimeSeries(
                analytics,
                normalizedOptions.From.Date,
                normalizedOptions.To.Date,
                normalizedOptions.ProfitTimeAggregation),
            _timeOfDayService.Build(analytics),
            _rankingService.BuildRankings(
                rankings,
                normalizedOptions.RankingLimit),
            normalizedOptions,
            culture.Name,
            utcNow)
        {
            PeriodComparison = new TradeOverviewPeriodComparison(
                overview[TradeOverviewPeriod.Total],
                previousTotals),
            LocationStatistics = locationStatistics
        };
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    public TradeQueryResult WithSelection(
        TradeQueryResult existing,
        IReadOnlyCollection<long>? selectedRecordIds,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var selectedIds = selectedRecordIds?.ToHashSet() ?? [];
        var normalizedIds = Array.AsReadOnly(selectedIds.Order().ToArray());
        var existingRows = existing.Rows;
        var updatedRows = new TradeQueryRow[existingRows.Count];
        var selectedCount = 0;

        for (var i = 0; i < existingRows.Count; i++)
        {
            var row = existingRows[i];
            var isSelected = selectedIds.Contains(row.Record.Id);
            if (isSelected)
            {
                selectedCount++;
            }

            updatedRows[i] = row.IsSelected == isSelected
                ? row
                : row with { IsSelected = isSelected };
        }

        return existing with
        {
            Rows = Array.AsReadOnly(updatedRows),
            SelectedCount = selectedCount,
            Options = existing.Options with
            {
                SelectedRecordIds = normalizedIds
            },
            CalculatedAtUtc = utcNow
        };
    }

    private static bool Matches(
        TradeRecord record,
        TradeQueryMetadata metadata,
        TradeRecordValues values,
        TradeMarketLocation location,
        long fromTicks,
        long toTicks,
        string searchText,
        long? searchNumber,
        TradeQueryOptions options)
    {
        if (record.Ticks < fromTicks || record.Ticks > toTicks)
        {
            return false;
        }

        if (options.SelectedTiers is { Count: > 0 })
        {
            if (metadata.ItemTier is not { } tier
                || !options.SelectedTiers.Contains(tier))
            {
                return false;
            }
        }
        else if (options.Tier > 0 && metadata.ItemTier != options.Tier)
        {
            return false;
        }

        if (options.SelectedEnchantmentLevels is { Count: > 0 })
        {
            if (metadata.ItemEnchantmentLevel is not { } level
                || !options.SelectedEnchantmentLevels.Contains(level))
            {
                return false;
            }
        }
        else if (options.EnchantmentLevel >= 0
                 && metadata.ItemEnchantmentLevel != options.EnchantmentLevel)
        {
            return false;
        }

        if (options.SelectedLocations is { Count: > 0 })
        {
            var resolved = TradeMarketLocationResolver.Resolve(location);
            if (!options.SelectedLocations.Contains(resolved))
            {
                return false;
            }
        }
        else if (options.Location != TradeMarketLocation.Unknown
                 && location != options.Location)
        {
            return false;
        }

        if (string.IsNullOrEmpty(searchText))
        {
            return true;
        }

        if (searchNumber is { } numeric)
        {
            return values.MailUnitPrice == numeric
                   || values.MailTotalPrice == numeric
                   || values.InstantUnitPrice == numeric
                   || values.InstantTotalPrice == numeric
                   || values.PlayerSilver == numeric
                   || record.PlayerTradeContent?.Quantity == numeric;
        }

        var tierLevelSearch = metadata.ItemTier is null
                              && metadata.ItemEnchantmentLevel is null
            ? "T."
            : $"T{metadata.ItemTier}.{metadata.ItemEnchantmentLevel}";
        return Contains(metadata.LocationName, searchText)
               || Contains(tierLevelSearch, searchText)
               || Contains(metadata.MailTypeDescription, searchText)
               || Contains(metadata.ItemName, searchText)
               || Contains(
                   TradeRecordValueService.ToInvariantText(
                       TradeRecordValueService.GetMailUnitInternal(
                           record.MailContent)),
                   searchText)
               || Contains(
                   TradeRecordValueService.ToInvariantText(
                       record.MailContent?.InternalTotalPriceWithoutTax ?? 0),
                   searchText)
               || Contains(
                   TradeRecordValueService.ToInvariantText(
                       record.InstantBuySellContent?.InternalUnitPrice ?? 0),
                   searchText)
               || Contains(
                   TradeRecordValueService.ToInvariantText(
                       TradeRecordValueService.GetInstantTotalInternal(
                           record.InstantBuySellContent)),
                   searchText)
               || Contains(
                   record.PlayerTradeContent?.PartnerName,
                   searchText)
               || Contains(
                   TradeRecordValueService.ToInvariantText(
                       record.PlayerTradeContent?.InternalSilver ?? 0),
                   searchText)
               || Contains(record.Description, searchText);
    }

    private static TradeOverviewSnapshot BuildOverview(
        IReadOnlyList<TradeQueryRow> rows,
        DateTime utcNow)
    {
        var periods = Enum.GetValues<TradeOverviewPeriod>()
            .ToDictionary(
                period => period,
                period => BuildOverviewValue(rows, utcNow, period));
        return new TradeOverviewSnapshot(
            new ReadOnlyDictionary<TradeOverviewPeriod, TradeOverviewValue>(
                periods),
            rows.Where(IsSaleCandidate)
                .MaxBy(GetOverviewTotalPrice),
            rows.Where(IsPurchaseCandidate)
                .MaxBy(GetOverviewTotalPrice));
    }

    private static TradeOverviewValue BuildOverviewValue(
        IEnumerable<TradeQueryRow> rows,
        DateTime utcNow,
        TradeOverviewPeriod period)
    {
        long sold = 0;
        long bought = 0;
        long tax = 0;
        foreach (var row in rows)
        {
            if (!MatchesPeriod(new DateTime(row.Record.Ticks), utcNow, period))
            {
                continue;
            }

            sold = checked(sold + GetOverviewSold(row.Record));
            bought = checked(bought + GetOverviewBought(row.Record));
            tax = checked(tax + GetOverviewTax(row.Record));
        }

        return new TradeOverviewValue(sold, bought, tax);
    }

    private static bool MatchesPeriod(
        DateTime timestamp,
        DateTime utcNow,
        TradeOverviewPeriod period)
    {
        return period switch
        {
            TradeOverviewPeriod.Today =>
                timestamp.Date == utcNow.Date,
            TradeOverviewPeriod.ThisWeek =>
                IsSameWindowsWeek(timestamp.Date, utcNow),
            TradeOverviewPeriod.LastWeek =>
                IsSameWindowsWeek(timestamp.Date, utcNow.AddDays(-7)),
            TradeOverviewPeriod.Month =>
                timestamp.Year == utcNow.Year
                && timestamp.Month == utcNow.Month,
            TradeOverviewPeriod.LastMonth =>
                IsSameMonth(timestamp, utcNow.AddMonths(-1)),
            TradeOverviewPeriod.Year => timestamp.Year == utcNow.Year,
            TradeOverviewPeriod.Total => true,
            _ => false
        };
    }

    private static bool IsSameWindowsWeek(DateTime first, DateTime second)
    {
        return ISOWeek.GetYear(first) == ISOWeek.GetYear(second)
               && ISOWeek.GetWeekOfYear(first)
               == ISOWeek.GetWeekOfYear(second);
    }

    private static bool IsSameMonth(DateTime first, DateTime second)
    {
        return first.Year == second.Year && first.Month == second.Month;
    }

    private static long GetOverviewSold(TradeRecord record)
    {
        var mailType = TradeMailSessionService.ConvertToMailType(
            record.MailTypeText);
        return record.Type switch
        {
            TradeRecordType.Mail when mailType is
                TradeMailType.MarketplaceSellOrderFinished or
                TradeMailType.MarketplaceSellOrderExpired =>
                TradeRecordValueService.ToInteger(
                    record.MailContent?.InternalTotalPriceWithoutTax ?? 0),
            TradeRecordType.InstantSell or TradeRecordType.ManualSell =>
                TradeRecordValueService.ToInteger(
                    TradeRecordValueService.GetInstantTotalInternal(
                        record.InstantBuySellContent)),
            TradeRecordType.PlayerTradeIncoming when
                record.PlayerTradeContent?.IsSilver == true =>
                TradeRecordValueService.ToInteger(
                    record.PlayerTradeContent.InternalSilver),
            _ => 0
        };
    }

    private static long GetOverviewBought(TradeRecord record)
    {
        var mailType = TradeMailSessionService.ConvertToMailType(
            record.MailTypeText);
        return record.Type switch
        {
            TradeRecordType.Mail when mailType is
                TradeMailType.MarketplaceBuyOrderFinished or
                TradeMailType.MarketplaceBuyOrderExpired =>
                TradeRecordValueService.ToInteger(
                    record.MailContent?.InternalTotalPriceWithoutTax ?? 0),
            TradeRecordType.InstantBuy or TradeRecordType.ManualBuy or
                TradeRecordType.Crafting =>
                TradeRecordValueService.ToInteger(
                    TradeRecordValueService.GetInstantTotalInternal(
                        record.InstantBuySellContent)),
            TradeRecordType.PlayerTradeOutgoing when
                record.PlayerTradeContent?.IsSilver == true =>
                TradeRecordValueService.ToInteger(
                    record.PlayerTradeContent.InternalSilver),
            _ => 0
        };
    }

    private static long GetOverviewTax(TradeRecord record)
    {
        var mailType = TradeMailSessionService.ConvertToMailType(
            record.MailTypeText);
        return record.Type switch
        {
            TradeRecordType.Mail when mailType is
                TradeMailType.MarketplaceBuyOrderFinished or
                TradeMailType.MarketplaceBuyOrderExpired or
                TradeMailType.MarketplaceSellOrderFinished or
                TradeMailType.MarketplaceSellOrderExpired =>
                TradeRecordValueService.GetMailTax(record.MailContent)
                + TradeRecordValueService.GetMailSetupTax(record.MailContent),
            TradeRecordType.InstantSell =>
                TradeRecordValueService.GetInstantTax(
                    record.InstantBuySellContent),
            _ => 0
        };
    }

    private static bool IsSaleCandidate(TradeQueryRow row)
    {
        var mailType = TradeMailSessionService.ConvertToMailType(
            row.Record.MailTypeText);
        return row.Record.Type == TradeRecordType.InstantSell
               || row.Record.Type == TradeRecordType.Mail
               && mailType is TradeMailType.MarketplaceSellOrderFinished
                   or TradeMailType.MarketplaceSellOrderExpired;
    }

    private static bool IsPurchaseCandidate(TradeQueryRow row)
    {
        var mailType = TradeMailSessionService.ConvertToMailType(
            row.Record.MailTypeText);
        return row.Record.Type == TradeRecordType.InstantBuy
               || row.Record.Type == TradeRecordType.Mail
               && mailType is TradeMailType.MarketplaceBuyOrderFinished
                   or TradeMailType.MarketplaceBuyOrderExpired;
    }

    private static long GetOverviewTotalPrice(TradeQueryRow row)
    {
        return row.Record.Type switch
        {
            TradeRecordType.Mail => TradeRecordValueService.ToInteger(
                row.Record.MailContent?.InternalTotalPriceWithoutTax ?? 0),
            TradeRecordType.InstantSell or TradeRecordType.InstantBuy =>
                TradeRecordValueService.ToInteger(
                    TradeRecordValueService.GetInstantTotalInternal(
                        row.Record.InstantBuySellContent)),
            _ => 0
        };
    }

    private static IReadOnlySet<TradeMarketLocation>? ResolveSelectedLocations(
        TradeQueryOptions options)
    {
        if (options.SelectedLocations is { Count: > 0 })
        {
            return options.SelectedLocations;
        }

        if (options.Location != TradeMarketLocation.Unknown)
        {
            return new HashSet<TradeMarketLocation>
            {
                TradeMarketLocationResolver.Resolve(options.Location)
            };
        }

        return null;
    }

    private static bool Contains(string? value, string searchText)
    {
        return value?.IndexOf(
            searchText,
            StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
