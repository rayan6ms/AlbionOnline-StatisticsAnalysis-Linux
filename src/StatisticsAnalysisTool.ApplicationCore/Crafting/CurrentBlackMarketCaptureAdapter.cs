using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Crafting;

public sealed record CurrentBlackMarketCaptureReplayResult(
    int ProcessedStatsEventCount,
    int ProcessedMarketEventCount,
    int UpdatedEntryCount,
    bool HasSequenceGap,
    long? LastStatsSequence,
    long? LastMarketSequence);

public sealed class CurrentBlackMarketCaptureAdapter
{
    private static readonly JsonSerializerOptions AuctionJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly CurrentBlackMarketHistoryService _service;
    private readonly Func<int, (string UniqueName, int Tier, int EnchantmentLevel)?> _resolveByIndex;
    private readonly Func<string, (int ItemIndex, int Tier, int EnchantmentLevel)> _resolveByUniqueName;
    private readonly Func<TrackingZoneIdentity?, bool> _isBlackMarketZone;
    private readonly Func<TrackingZoneIdentity?, bool> _isBlackMarketOrUnknownZone;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastStatsSequence;
    private long _lastMarketSequence;
    private bool _hasSequenceGap;

    public CurrentBlackMarketCaptureAdapter(
        CurrentBlackMarketHistoryService service,
        Func<int, (string UniqueName, int Tier, int EnchantmentLevel)?> resolveByIndex,
        Func<string, (int ItemIndex, int Tier, int EnchantmentLevel)> resolveByUniqueName,
        Func<TrackingZoneIdentity?, bool>? isBlackMarketZone = null,
        Func<TrackingZoneIdentity?, bool>? isBlackMarketOrUnknownZone = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _resolveByIndex = resolveByIndex ?? throw new ArgumentNullException(nameof(resolveByIndex));
        _resolveByUniqueName = resolveByUniqueName ?? throw new ArgumentNullException(nameof(resolveByUniqueName));
        _isBlackMarketZone = isBlackMarketZone ?? DefaultIsBlackMarketZone;
        _isBlackMarketOrUnknownZone = isBlackMarketOrUnknownZone ?? DefaultIsBlackMarketOrUnknownZone;
    }

    public long LastStatsSequence => _lastStatsSequence;
    public long LastMarketSequence => _lastMarketSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void Reset()
    {
        _lastCaptureStartedAt = null;
        _lastStatsSequence = 0;
        _lastMarketSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentBlackMarketCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentBlackMarketCaptureReplayResult(
                0,
                0,
                0,
                _hasSequenceGap,
                _lastStatsSequence == 0 ? null : _lastStatsSequence,
                _lastMarketSequence == 0 ? null : _lastMarketSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastStatsSequence = 0;
            _lastMarketSequence = 0;
            _hasSequenceGap = false;
        }

        var processedStats = 0;
        var processedMarket = 0;
        var updatedEntries = 0;

        // 1) Process AuctionGetItemAverageStats stream
        var statsEvents = snapshot.BlackMarketStatsEvents ?? [];
        var latestStatsSeq = snapshot.LatestBlackMarketStatsEventSequence ?? 0;
        if (statsEvents.Count == 0)
        {
            if (latestStatsSeq > _lastStatsSequence)
            {
                _hasSequenceGap = true;
                _lastStatsSequence = latestStatsSeq;
            }
        }
        else
        {
            if (statsEvents[0].Sequence > _lastStatsSequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in statsEvents)
            {
                if (ev.Sequence <= _lastStatsSequence)
                {
                    continue;
                }

                if (ev.Kind == TrackingBlackMarketStatsEventKind.AverageStatsRequest)
                {
                    var resolved = _resolveByIndex(ev.ItemIndex);
                    if (resolved.HasValue)
                    {
                        _service.CacheAverageStatsRequest(new CurrentBlackMarketAverageStatsRequestContext(
                            ev.RequestId,
                            resolved.Value.UniqueName,
                            ev.ItemIndex,
                            ev.QualityLevel,
                            ev.TimeRange,
                            _isBlackMarketOrUnknownZone(ev.Zone),
                            ev.ReceivedAtUtc.UtcDateTime));
                    }
                }
                else if (ev.Kind == TrackingBlackMarketStatsEventKind.AverageStatsResponse)
                {
                    var points = BuildHistoryPoints(ev);
                    var updated = _service.RecordAverageStatsResponse(
                        ev.RequestId,
                        points,
                        uniqueName =>
                        {
                            var meta = _resolveByUniqueName(uniqueName);
                            return (meta.Tier, meta.EnchantmentLevel);
                        },
                        ev.ReceivedAtUtc.UtcDateTime);
                    if (updated is not null)
                    {
                        updatedEntries++;
                    }
                }

                _lastStatsSequence = ev.Sequence;
                processedStats++;
            }

            if (latestStatsSeq > _lastStatsSequence)
            {
                _hasSequenceGap = true;
                _lastStatsSequence = latestStatsSeq;
            }
        }

        // 2) Process MarketEvents BuyOrdersSnapshot for Black Market current buy prices
        var marketEvents = snapshot.MarketEvents ?? [];
        var latestMarketSeq = snapshot.LatestMarketEventSequence ?? 0;
        if (marketEvents.Count == 0)
        {
            if (latestMarketSeq > _lastMarketSequence)
            {
                _hasSequenceGap = true;
                _lastMarketSequence = latestMarketSeq;
            }
        }
        else
        {
            if (marketEvents[0].Sequence > _lastMarketSequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in marketEvents)
            {
                if (ev.Sequence <= _lastMarketSequence)
                {
                    continue;
                }

                if (ev.Kind == TrackingMarketEventKind.BuyOrdersSnapshot
                    && _isBlackMarketZone(ev.Zone)
                    && ev.AuctionEntriesJson.Count > 0)
                {
                    var observations = ParseBuyOrders(ev.AuctionEntriesJson);
                    if (observations.Count > 0)
                    {
                        var changed = _service.RecordCurrentBuyOrders(
                            observations,
                            isBlackMarketLocation: true,
                            _resolveByUniqueName,
                            ev.ObservedAt.UtcDateTime);
                        updatedEntries += changed.Count;
                    }
                }

                _lastMarketSequence = ev.Sequence;
                processedMarket++;
            }

            if (latestMarketSeq > _lastMarketSequence)
            {
                _hasSequenceGap = true;
                _lastMarketSequence = latestMarketSeq;
            }
        }

        return new CurrentBlackMarketCaptureReplayResult(
            processedStats,
            processedMarket,
            updatedEntries,
            _hasSequenceGap,
            _lastStatsSequence == 0 ? null : _lastStatsSequence,
            _lastMarketSequence == 0 ? null : _lastMarketSequence);
    }

    private static IReadOnlyList<CurrentBlackMarketHistoryPoint> BuildHistoryPoints(
        TrackingBlackMarketStatsEvent ev)
    {
        var count = Math.Min(
            ev.Counts.Count,
            Math.Min(ev.SilverTotalsInternal.Count, ev.TimestampTicks.Count));
        if (count <= 0)
        {
            return [];
        }

        var result = new List<CurrentBlackMarketHistoryPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var ticks = ev.TimestampTicks[i];
            if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
            {
                continue;
            }

            var timestamp = new DateTime(ticks, DateTimeKind.Utc);
            result.Add(new CurrentBlackMarketHistoryPoint
            {
                Date = timestamp.Date,
                ItemCount = Math.Max(0, ev.Counts[i]),
                AveragePrice = CurrentBlackMarketAverageStatsParser.ConvertSilverTotalToUnitAveragePrice(
                    ev.SilverTotalsInternal[i],
                    ev.Counts[i]),
                IsEstimatedPrice = false,
                LastUpdatedUtc = ev.ReceivedAtUtc.UtcDateTime
            });
        }

        return result;
    }

    private static IReadOnlyList<CurrentBlackMarketBuyOrderObservation> ParseBuyOrders(
        IReadOnlyList<string> rawJsonEntries)
    {
        var list = new List<CurrentBlackMarketBuyOrderObservation>(rawJsonEntries.Count);
        foreach (var raw in rawJsonEntries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<AuctionOrderPayload>(raw, AuctionJsonOptions);
                if (parsed is not null
                    && !string.IsNullOrWhiteSpace(parsed.ItemTypeId)
                    && parsed.QualityLevel > 0
                    && parsed.UnitPriceSilver > 0)
                {
                    list.Add(new CurrentBlackMarketBuyOrderObservation(
                        parsed.ItemTypeId,
                        parsed.QualityLevel,
                        parsed.UnitPriceSilver));
                }
            }
            catch (JsonException)
            {
                // Skip malformed auction entry payload cleanly.
            }
        }

        return list;
    }

    private static bool DefaultIsBlackMarketZone(TrackingZoneIdentity? zone)
    {
        var index = zone?.MapIndex ?? string.Empty;
        var source = zone?.SourceClusterIndex ?? string.Empty;
        return string.Equals(index, "3003", StringComparison.OrdinalIgnoreCase)
               || string.Equals(source, "3003", StringComparison.OrdinalIgnoreCase)
               || index.Contains("BLACKMARKET", StringComparison.OrdinalIgnoreCase);
    }

    private static bool DefaultIsBlackMarketOrUnknownZone(TrackingZoneIdentity? zone)
    {
        if (zone is null || (string.IsNullOrWhiteSpace(zone.MapIndex) && string.IsNullOrWhiteSpace(zone.SourceClusterIndex)))
        {
            return true;
        }

        return DefaultIsBlackMarketZone(zone);
    }

    private sealed class AuctionOrderPayload
    {
        public string? ItemTypeId { get; init; }
        public int QualityLevel { get; init; }
        public long UnitPriceSilver { get; init; }
    }
}
