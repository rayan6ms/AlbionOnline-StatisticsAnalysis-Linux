using System.Globalization;
using System.Text;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Logging;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class LoggingSessionService
{
    private const int MaximumNotifications = 4_000;
    private const int MaximumExportEntries = 5_000;
    private const int TopListLimit = 5;
    private const double FixPointFactor = 10_000d;
    private const string CsvHeader =
        "timestamp_utc;looted_by__alliance;looted_by__guild;"
        + "looted_by__name;item_id;item_name;quantity;"
        + "looted_from__alliance;looted_from__guild;looted_from__name;"
        + "died;died_player_guild;killed_by;killed_by_guild;"
        + "average_est_market_value;cluster\n";

    private readonly object _sync = new();
    private readonly List<LoggingNotificationSnapshot> _notifications = [];
    private readonly List<LoggingExportEntry> _exportEntries = [];
    private readonly List<MutableTopLooter> _topLooters = [];
    private readonly Dictionary<string, MutableTopLooter> _topLootersByName = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<string, int> _killCounts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _deathCounts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lostLootValueByPlayer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lootedValueByPlayer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lootedItemCountsByPlayer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _killerByDiedPlayer =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BestSingleLoot> _bestSingleLootItems = [];
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private LoggingTrackingOptions _trackingOptions =
        LoggingTrackingOptions.WindowsDefaults;
    private LoggingFilterOptions _filters = LoggingFilterOptions.WindowsDefaults;
    private string _searchText = string.Empty;
    private string _cultureName = "en-US";
    private DateTimeOffset? _captureStartedAt;
    private long? _lastLoggingEventSequence;
    private bool _hasSequenceGap;
    private LootDuplicateIdentity? _lastLoot;
    private DateTimeOffset? _sessionStartedAt;
    private DateTimeOffset? _lastEventAt;
    private SilverTaxContext _silverTaxContext = new();
    private double _totalLootValue;
    private double _totalFame;
    private double _totalSilver;
    private double _totalFactionPoints;
    private double _bestSingleLootValue;
    private string _bestSingleLootName = "-";
    private string _bestSingleLootPlayer = string.Empty;
    private DateTimeOffset? _bestSingleLootAt;

    public LoggingSessionService(DateTimeOffset? startedAt = null)
    {
        Current = LoggingSessionSnapshot.Empty(
            startedAt ?? DateTimeOffset.UtcNow);
    }

    public LoggingSessionSnapshot Current { get; private set; }

    public LoggingSessionSnapshot SetItemCatalog(
        ItemCatalog itemCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(itemCatalog);
        lock (_sync)
        {
            _itemCatalog = itemCatalog;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingSessionSnapshot SetWorldCatalog(
        WorldCatalog worldCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(worldCatalog);
        lock (_sync)
        {
            _worldCatalog = worldCatalog;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingSessionSnapshot SetCulture(
        string? cultureName,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _cultureName = string.IsNullOrWhiteSpace(cultureName)
                ? "en-US"
                : cultureName.Trim();
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingSessionSnapshot SetTrackingOptions(
        LoggingTrackingOptions options,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_sync)
        {
            _trackingOptions = options with
            {
                MainCharacterName =
                    options.MainCharacterName?.Trim() ?? string.Empty
            };
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingSessionSnapshot SetFilters(
        LoggingFilterOptions filters,
        string? searchText = null,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(filters);
        lock (_sync)
        {
            _filters = filters;
            _searchText = searchText?.Trim() ?? string.Empty;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingSessionSnapshot Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var now = observedAt ?? snapshot.CreatedAt;

        lock (_sync)
        {
            var captureChanged =
                _captureStartedAt is { } previousCapture
                && snapshot.CaptureStartedAt is { } nextCapture
                && previousCapture != nextCapture;
            var sequenceRestarted =
                _lastLoggingEventSequence is { } previousSequence
                && snapshot.LatestLoggingEventSequence is { } latestSequence
                && latestSequence < previousSequence;
            if (captureChanged || sequenceRestarted)
            {
                ClearSession(clearDuplicateAndTaxState: true);
                _lastLoggingEventSequence = null;
                _hasSequenceGap = false;
            }

            _captureStartedAt =
                snapshot.CaptureStartedAt ?? _captureStartedAt;

            if (snapshot.LatestLoggingEventSequence is { } latest)
            {
                ApplyRetainedEvents(snapshot.LoggingEvents, latest);
            }

            return UpdateCurrent(now);
        }
    }

    public LoggingSessionSnapshot Record(
        TrackingLoggingEvent loggingEvent,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(loggingEvent);
        lock (_sync)
        {
            if (_lastLoggingEventSequence is { } previous)
            {
                if (loggingEvent.Sequence <= previous)
                {
                    return UpdateCurrent(
                        observedAt ?? loggingEvent.ObservedAt);
                }

                if (loggingEvent.Sequence > previous + 1)
                {
                    _hasSequenceGap = true;
                }
            }
            else if (loggingEvent.Sequence > 1)
            {
                _hasSequenceGap = true;
            }

            ApplyEvent(loggingEvent);
            _lastLoggingEventSequence = loggingEvent.Sequence;
            return UpdateCurrent(observedAt ?? loggingEvent.ObservedAt);
        }
    }

    public LoggingSessionSnapshot Refresh(DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingSessionSnapshot Reset(DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            ClearSession(clearDuplicateAndTaxState: false);
            _hasSequenceGap = false;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public string ExportCsv()
    {
        lock (_sync)
        {
            return CsvHeader + string.Join(
                Environment.NewLine,
                _exportEntries.Select(ToCsvRow));
        }
    }

    public string ExportV10Csv()
    {
        lock (_sync)
        {
            var (lootRows, combatEvents) = PartitionV10Entries(_exportEntries);
            return CurrentLootLogV10Serializer.CreateLootLogCsv(
                lootRows,
                combatEvents);
        }
    }

    public string ExportPlayerV10Csv(string playerName)
    {
        lock (_sync)
        {
            var (lootRows, combatEvents) = PartitionV10Entries(_exportEntries);
            var playerLoot = lootRows.Where(row =>
                string.Equals(row.LootedByName, playerName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row.LootedFromName, playerName, StringComparison.OrdinalIgnoreCase));
            return CurrentLootLogV10Serializer.CreatePlayerLootLogCsv(
                playerName,
                playerLoot,
                combatEvents);
        }
    }

    private static (List<CurrentLootLogV10Row> LootRows, List<CurrentLootLogCombatEvent> CombatEvents)
        PartitionV10Entries(IReadOnlyList<LoggingExportEntry> entries)
    {
        var lootRows = new List<CurrentLootLogV10Row>();
        var combatEvents = new List<CurrentLootLogCombatEvent>();

        foreach (var entry in entries)
        {
            if (entry.Kill is { } kill)
            {
                combatEvents.Add(new CurrentLootLogCombatEvent(
                    UtcTimestamp: entry.ObservedAt.UtcDateTime,
                    DiedName: kill.DiedName,
                    DiedPlayerGuild: kill.DiedGuild,
                    DiedPlayerAlliance: kill.DiedAlliance,
                    KilledByName: kill.KilledBy,
                    KilledByGuild: kill.KilledByGuild,
                    KilledByAlliance: kill.KilledByAlliance,
                    ClusterName: entry.ClusterName));
                continue;
            }

            if (entry.Loot is { } loot)
            {
                lootRows.Add(new CurrentLootLogV10Row(
                    UtcTimestamp: entry.ObservedAt.UtcDateTime,
                    LootedByAlliance: loot.LootedByAlliance,
                    LootedByGuild: loot.LootedByGuild,
                    LootedByName: loot.LootedByName,
                    ItemId: loot.UniqueName,
                    ItemName: loot.DisplayName,
                    Quantity: loot.Quantity,
                    LootedFromAlliance: loot.LootedFromAlliance,
                    LootedFromGuild: loot.LootedFromGuild,
                    LootedFromName: loot.LootedFromName,
                    AverageEstMarketValue: loot.UnitEstimatedMarketValue,
                    ClusterName: entry.ClusterName));
            }
        }

        return (lootRows, combatEvents);
    }

    public string ExportJson(DateTimeOffset? exportedAt = null)
    {
        lock (_sync)
        {
            var entries = _exportEntries.Select(ToJsonEntry).ToArray();
            return JsonSerializer.Serialize(
                new
                {
                    schema_version = 2,
                    exported_at_utc =
                        (exportedAt ?? DateTimeOffset.UtcNow).UtcDateTime,
                    entries
                },
                new JsonSerializerOptions { WriteIndented = true });
        }
    }

    private void ApplyRetainedEvents(
        IReadOnlyList<TrackingLoggingEvent> retainedEvents,
        long latest)
    {
        if (_lastLoggingEventSequence is { } prevSeq && latest <= prevSeq)
        {
            return;
        }

        var ordered = retainedEvents
            .OrderBy(loggingEvent => loggingEvent.Sequence)
            .ToArray();
        if (_lastLoggingEventSequence is null)
        {
            if ((ordered.Length == 0 && latest > 0)
                || (ordered.Length > 0 && ordered[0].Sequence > 1))
            {
                _hasSequenceGap = true;
            }

            foreach (var loggingEvent in ordered)
            {
                ApplyEvent(loggingEvent);
            }
        }
        else
        {
            var newEvents = ordered
                .Where(loggingEvent =>
                    loggingEvent.Sequence
                    > _lastLoggingEventSequence.Value)
                .ToArray();
            if (latest > _lastLoggingEventSequence.Value
                && (newEvents.Length == 0
                    || newEvents[0].Sequence
                    > _lastLoggingEventSequence.Value + 1))
            {
                _hasSequenceGap = true;
            }

            foreach (var loggingEvent in newEvents)
            {
                ApplyEvent(loggingEvent);
            }
        }

        _lastLoggingEventSequence = latest;
    }

    private void ApplyEvent(TrackingLoggingEvent loggingEvent)
    {
        switch (loggingEvent.Kind)
        {
            case TrackingLoggingEventKind.Fame:
                ApplyFame(loggingEvent);
                break;
            case TrackingLoggingEventKind.Silver:
                ApplySilver(loggingEvent);
                break;
            case TrackingLoggingEventKind.FactionStanding:
                ApplyFaction(loggingEvent, isStanding: true);
                break;
            case TrackingLoggingEventKind.FactionPoints:
                ApplyFaction(loggingEvent, isStanding: false);
                break;
            case TrackingLoggingEventKind.Loot:
                ApplyLoot(loggingEvent);
                break;
            case TrackingLoggingEventKind.Kill:
                ApplyKill(loggingEvent);
                break;
        }
    }

    private void ApplyFame(TrackingLoggingEvent loggingEvent)
    {
        if (!_trackingOptions.TrackFame
            || !IsMainCharacterAllowed(loggingEvent.CharacterName))
        {
            return;
        }

        var bonusFactor = loggingEvent.IsBonusFactorActive
            ? 1d
            : 1d + loggingEvent.BonusFactorPercent / 100d;
        var totalGained =
            (ToValue(loggingEvent.GainedValueInternal)
             + ToValue(loggingEvent.PremiumValueInternal)
             + ToValue(loggingEvent.SatchelValueInternal))
            * bonusFactor;
        var details = new LoggingFameDetails(
            ToValue(loggingEvent.TotalValueInternal),
            totalGained,
            ToValue(loggingEvent.ZoneValueInternal),
            ToValue(loggingEvent.PremiumValueInternal),
            ToValue(loggingEvent.SatchelValueInternal),
            loggingEvent.IsBonusFactorActive,
            loggingEvent.BonusFactorPercent);
        AddNotification(CreateNotification(
            loggingEvent,
            LoggingNotificationKind.Fame) with { Fame = details });
        RegisterEventTime(loggingEvent.ObservedAt);
        _totalFame += Math.Max(totalGained, 0d);
    }

    private void ApplySilver(TrackingLoggingEvent loggingEvent)
    {
        if (loggingEvent.SilverContractVersion != SilverYieldCalculator.ContractVersion
            || loggingEvent.SilverPacketTaxes is null)
        {
            _hasSequenceGap = true;
            return;
        }

        var taxes = _silverTaxContext.Resolve(
            loggingEvent.GainedValueInternal,
            loggingEvent.SilverPacketTaxes,
            loggingEvent.IsLocalPlayerAction,
            loggingEvent.IsPartyPlayerAction,
            loggingEvent.ObjectId == loggingEvent.TargetObjectId);
        if (taxes is null)
        {
            return;
        }

        // Helper-frozen estimates survive retention expiry and reconnect without
        // replaying the local event that established the tax rates.
        taxes = loggingEvent.AppliedSilverTaxes ?? taxes;

        if (!_trackingOptions.TrackSilver
            || !IsMainCharacterAllowed(loggingEvent.CharacterName))
        {
            return;
        }

        var yield = SilverYieldCalculator.Calculate(
            loggingEvent.GainedValueInternal, taxes,
            loggingEvent.IsPremium, loggingEvent.MultiplierInternal);
        var details = new LoggingSilverDetails(
            ToValue(yield.YieldAfterTaxInternal),
            ToValue(yield.ClusterYieldAfterTaxInternal),
            ToValue(yield.PremiumAfterTaxInternal),
            ToValue(taxes.ClusterTaxInternal),
            loggingEvent.IsPremium);
        AddNotification(CreateNotification(
            loggingEvent,
            LoggingNotificationKind.Silver) with { Silver = details });
        RegisterEventTime(loggingEvent.ObservedAt);
        _totalSilver += Math.Max(details.TotalGainedSilver, 0d);
    }

    private void ApplyFaction(
        TrackingLoggingEvent loggingEvent,
        bool isStanding)
    {
        if (!IsMainCharacterAllowed(loggingEvent.CharacterName)
            || (!isStanding && loggingEvent.CityFaction == 0))
        {
            return;
        }

        var details = new LoggingFactionDetails(
            loggingEvent.CityFaction,
            ToValue(loggingEvent.GainedValueInternal),
            isStanding
                ? ToValue(loggingEvent.PremiumValueInternal)
                : 0d,
            ToValue(loggingEvent.TotalValueInternal));
        AddNotification(CreateNotification(
            loggingEvent,
            isStanding
                ? LoggingNotificationKind.FactionStanding
                : LoggingNotificationKind.FactionPoints) with
        {
            Faction = details
        });
        RegisterEventTime(loggingEvent.ObservedAt);
        _totalFactionPoints += Math.Max(details.GainedPoints, 0d);
    }

    private void ApplyLoot(TrackingLoggingEvent loggingEvent)
    {
        if (loggingEvent.IsSilverLoot
            || (_trackingOptions.TrackPartyLootOnly
                && !loggingEvent.LootedByParty
                && !loggingEvent.LootedFromParty)
            || (!_trackingOptions.TrackMobLoot
                && loggingEvent.IsLootedFromMob)
            || !_itemCatalog.TryGet(loggingEvent.ItemIndex, out var item)
            || item is null
            || item.UniqueName.Contains("TRASH", StringComparison.Ordinal))
        {
            return;
        }

        var duplicate = new LootDuplicateIdentity(
            loggingEvent.ItemIndex,
            loggingEvent.Quantity,
            CleanName(loggingEvent.LootedFromName),
            loggingEvent.ObservedAt);
        if (_lastLoot is { } previous
            && previous.ItemIndex == duplicate.ItemIndex
            && previous.Quantity == duplicate.Quantity
            && previous.LootedFromName == duplicate.LootedFromName
            && Math.Abs((previous.ObservedAt - duplicate.ObservedAt)
                .TotalSeconds) <= 2d)
        {
            return;
        }

        _lastLoot = duplicate;
        var unitValue = Math.Max(
            loggingEvent.EstimatedMarketValueInternal / 10_000L,
            0L);
        var details = new LoggingLootDetails(
            loggingEvent.ItemIndex,
            item.UniqueName,
            item.GetLocalizedName(_cultureName),
            item.Tier,
            item.EnchantmentLevel,
            ToLoggingCategory(item.ItemType),
            loggingEvent.Quantity,
            unitValue,
            loggingEvent.IsLootedFromMob,
            CleanName(loggingEvent.LootedByName),
            CleanName(loggingEvent.LootedByGuild),
            CleanName(loggingEvent.LootedByAlliance),
            CleanName(loggingEvent.LootedFromName),
            CleanName(loggingEvent.LootedFromGuild),
            CleanName(loggingEvent.LootedFromAlliance));
        AddNotification(CreateNotification(
            loggingEvent,
            LoggingNotificationKind.Loot) with { Loot = details });
        AddExportEntry(new LoggingExportEntry(
            loggingEvent.ObservedAt,
            ResolveClusterName(loggingEvent.Zone))
        {
            Loot = details
        });
        AddTopLooter(details.LootedByName, details.Quantity);
        RecordLootStatistics(loggingEvent.ObservedAt, details);
    }

    private void ApplyKill(TrackingLoggingEvent loggingEvent)
    {
        if (!_trackingOptions.TrackKills)
        {
            return;
        }

        var details = new LoggingKillDetails(
            CleanName(loggingEvent.DiedName),
            CleanName(loggingEvent.DiedGuild),
            CleanName(loggingEvent.KilledBy),
            CleanName(loggingEvent.KilledByGuild));
        AddNotification(CreateNotification(
            loggingEvent,
            LoggingNotificationKind.Kill) with { Kill = details });
        AddExportEntry(new LoggingExportEntry(
            loggingEvent.ObservedAt,
            ResolveClusterName(loggingEvent.Zone))
        {
            Kill = details
        });
        RecordKillStatistics(loggingEvent.ObservedAt, details);
    }

    private LoggingNotificationSnapshot CreateNotification(
        TrackingLoggingEvent loggingEvent,
        LoggingNotificationKind kind)
    {
        return new LoggingNotificationSnapshot(
            loggingEvent.Sequence,
            loggingEvent.ObservedAt,
            kind,
            ResolveClusterName(loggingEvent.Zone))
        {
            Zone = loggingEvent.Zone,
            CharacterGuid = loggingEvent.CharacterGuid,
            CharacterName = loggingEvent.CharacterName,
            Server = loggingEvent.Server
        };
    }

    private void AddNotification(LoggingNotificationSnapshot notification)
    {
        _notifications.Add(notification);
        if (_notifications.Count > MaximumNotifications)
        {
            _notifications.RemoveRange(
                0,
                _notifications.Count - MaximumNotifications);
        }
    }

    private void AddExportEntry(LoggingExportEntry entry)
    {
        _exportEntries.Add(entry);
        while (_exportEntries.Count > MaximumExportEntries)
        {
            var oldestIndex = 0;
            for (var index = 1; index < _exportEntries.Count; index++)
            {
                if (_exportEntries[index].ObservedAt
                    < _exportEntries[oldestIndex].ObservedAt)
                {
                    oldestIndex = index;
                }
            }

            _exportEntries.RemoveAt(oldestIndex);
        }
    }

    private void AddTopLooter(string name, int quantity)
    {
        if (!_topLootersByName.TryGetValue(name, out var existing))
        {
            existing = new MutableTopLooter(name, quantity, 1);
            _topLooters.Add(existing);
            _topLootersByName[name] = existing;
            return;
        }

        existing.Quantity += quantity;
        existing.LootActions++;
    }

    private void RecordLootStatistics(
        DateTimeOffset observedAt,
        LoggingLootDetails loot)
    {
        RegisterEventTime(observedAt);
        var quantity = Math.Max(loot.Quantity, 0);
        var unitValue = Math.Max(loot.UnitEstimatedMarketValue, 0L);
        var totalValue = (double)unitValue * quantity;
        _totalLootValue += totalValue;

        if (!string.IsNullOrWhiteSpace(loot.LootedByName))
        {
            _lootedValueByPlayer[loot.LootedByName] =
                _lootedValueByPlayer.GetValueOrDefault(loot.LootedByName)
                + totalValue;
            if (quantity > 0)
            {
                _lootedItemCountsByPlayer[loot.LootedByName] =
                    _lootedItemCountsByPlayer.GetValueOrDefault(
                        loot.LootedByName) + 1;
            }
        }

        if (!string.IsNullOrWhiteSpace(loot.LootedFromName))
        {
            _lostLootValueByPlayer[loot.LootedFromName] =
                _lostLootValueByPlayer.GetValueOrDefault(
                    loot.LootedFromName) + totalValue;
        }

        if (unitValue > 0
            && (_bestSingleLootItems.Count < 32
                || unitValue > _bestSingleLootItems[^1].UnitValue))
        {
            _bestSingleLootItems.Add(new BestSingleLoot(
                loot.ItemIndex,
                loot.UniqueName,
                loot.DisplayName,
                string.IsNullOrWhiteSpace(loot.LootedByName)
                    ? "-"
                    : loot.LootedByName,
                unitValue,
                observedAt));
            if (_bestSingleLootItems.Count > 32)
            {
                _bestSingleLootItems.Sort(static (a, b) =>
                {
                    var cmp = b.UnitValue.CompareTo(a.UnitValue);
                    return cmp != 0 ? cmp : b.ObservedAt.CompareTo(a.ObservedAt);
                });
                _bestSingleLootItems.RemoveRange(32, _bestSingleLootItems.Count - 32);
            }
        }
        if (unitValue > _bestSingleLootValue)
        {
            _bestSingleLootValue = unitValue;
            _bestSingleLootName = loot.DisplayName;
            _bestSingleLootPlayer = loot.LootedByName;
            _bestSingleLootAt = observedAt;
        }
    }

    private void RecordKillStatistics(
        DateTimeOffset observedAt,
        LoggingKillDetails kill)
    {
        if (string.IsNullOrWhiteSpace(kill.DiedName)
            && string.IsNullOrWhiteSpace(kill.KilledBy))
        {
            return;
        }

        RegisterEventTime(observedAt);
        if (!string.IsNullOrWhiteSpace(kill.DiedName))
        {
            _deathCounts[kill.DiedName] =
                _deathCounts.GetValueOrDefault(kill.DiedName) + 1;
        }

        if (!string.IsNullOrWhiteSpace(kill.KilledBy))
        {
            _killCounts[kill.KilledBy] =
                _killCounts.GetValueOrDefault(kill.KilledBy) + 1;
        }

        if (!string.IsNullOrWhiteSpace(kill.DiedName)
            && !string.IsNullOrWhiteSpace(kill.KilledBy))
        {
            _killerByDiedPlayer[kill.DiedName] = kill.KilledBy;
        }
    }

    private LoggingSessionSnapshot UpdateCurrent(DateTimeOffset observedAt)
    {
        var notifications = _notifications
            .AsEnumerable()
            .Reverse()
            .ToArray();
        var visible = notifications
            .Where(MatchesFilters)
            .Where(MatchesSearch)
            .ToArray();
        var topLooters = _topLooters
            .OrderByDescending(looter => looter.LootActions)
            .ThenByDescending(looter => looter.Quantity)
            .Select(looter => new LoggingTopLooter(
                looter.PlayerName,
                looter.Quantity,
                looter.LootActions))
            .ToArray();
        Current = new LoggingSessionSnapshot(
            notifications,
            visible,
            _exportEntries.ToArray(),
            topLooters,
            CreateStatistics(observedAt),
            _trackingOptions,
            _filters,
            _searchText,
            _hasSequenceGap,
            _lastLoggingEventSequence,
            observedAt);
        return Current;
    }

    private bool MatchesFilters(LoggingNotificationSnapshot notification)
    {
        return notification.Kind switch
        {
            LoggingNotificationKind.Fame => _filters.ShowFame,
            LoggingNotificationKind.Silver => _filters.ShowSilver,
            LoggingNotificationKind.FactionStanding
                or LoggingNotificationKind.FactionPoints =>
                _filters.ShowFaction,
            LoggingNotificationKind.Loot =>
                MatchesLootCategory(notification.Loot)
                && (_filters.ShowLootFromMob
                    || notification.Loot is { IsLootedFromMob: false }),
            LoggingNotificationKind.Kill => _filters.ShowKills,
            _ => false
        };
    }

    private bool MatchesLootCategory(LoggingLootDetails? loot)
    {
        return loot?.Category switch
        {
            LoggingLootCategory.Equipment => _filters.ShowEquipmentLoot,
            LoggingLootCategory.Consumable => _filters.ShowConsumableLoot,
            LoggingLootCategory.Simple => _filters.ShowSimpleLoot,
            LoggingLootCategory.Unknown => _filters.ShowUnknownLoot,
            _ => false
        };
    }

    private bool MatchesSearch(LoggingNotificationSnapshot notification)
    {
        if (string.IsNullOrWhiteSpace(_searchText))
        {
            return true;
        }

        return notification.Kind switch
        {
            LoggingNotificationKind.Loot when notification.Loot is { } loot =>
                ContainsIgnoreCase(loot.LootedByName, _searchText)
                || ContainsIgnoreCase(loot.DisplayName, _searchText)
                || ContainsIgnoreCase(loot.LootedFromName, _searchText),
            LoggingNotificationKind.Kill when notification.Kill is { } kill =>
                ContainsIgnoreCase(kill.DiedName, _searchText)
                || ContainsIgnoreCase(kill.KilledBy, _searchText),
            _ => false
        };
    }

    private LoggingStatisticsSnapshot CreateStatistics(DateTimeOffset now)
    {
        var duration = GetSessionDuration(now);
        var hours = duration.TotalHours;
        var hasData = _totalLootValue > 0d
                      || _totalFame > 0d
                      || _totalSilver > 0d
                      || _totalFactionPoints > 0d
                      || _killCounts.Count > 0
                      || _deathCounts.Count > 0
                      || _lootedItemCountsByPlayer.Count > 0;
        return new LoggingStatisticsSnapshot(
            hasData,
            duration,
            _totalLootValue,
            PerHour(_totalLootValue, hours),
            _totalFame,
            PerHour(_totalFame, hours),
            _totalSilver,
            PerHour(_totalSilver, hours),
            _totalFactionPoints,
            PerHour(_totalFactionPoints, hours),
            _bestSingleLootValue,
            string.IsNullOrWhiteSpace(_bestSingleLootName)
                ? "-"
                : _bestSingleLootName,
            CreateBestLootDetail(),
            CreateBestSingleLootEntries(),
            CreateHighestKillValueEntries(),
            CreateValueEntries(_lootedValueByPlayer),
            CreateCountEntries(_lootedItemCountsByPlayer),
            CreateCountEntries(_killCounts),
            CreateCountEntries(_deathCounts));
    }

    private IReadOnlyList<LoggingStatisticsEntry>
        CreateBestSingleLootEntries()
    {
        return _bestSingleLootItems
            .Where(item => item.UnitValue > 0d)
            .OrderByDescending(item => item.UnitValue)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ObservedAt)
            .Take(TopListLimit)
            .Select((item, index) => new LoggingStatisticsEntry(
                index + 1,
                item.DisplayName,
                item.UnitValue)
            {
                Detail = item.PlayerName,
                ItemIndex = item.ItemIndex,
                UniqueName = item.UniqueName,
                ObservedAt = item.ObservedAt
            })
            .ToArray();
    }

    private IReadOnlyList<LoggingStatisticsEntry>
        CreateHighestKillValueEntries()
    {
        return _lostLootValueByPlayer
            .Where(pair =>
                pair.Value > 0d && _deathCounts.ContainsKey(pair.Key))
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(TopListLimit)
            .Select((pair, index) => new LoggingStatisticsEntry(
                index + 1,
                pair.Key,
                pair.Value)
            {
                Detail =
                    _killerByDiedPlayer.GetValueOrDefault(pair.Key)
                    ?? string.Empty
            })
            .ToArray();
    }

    private static IReadOnlyList<LoggingStatisticsEntry> CreateValueEntries(
        IReadOnlyDictionary<string, double> values)
    {
        return values
            .Where(pair => pair.Value > 0d)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(TopListLimit)
            .Select((pair, index) => new LoggingStatisticsEntry(
                index + 1,
                pair.Key,
                pair.Value))
            .ToArray();
    }

    private static IReadOnlyList<LoggingStatisticsEntry> CreateCountEntries(
        IReadOnlyDictionary<string, int> values)
    {
        return values
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(TopListLimit)
            .Select((pair, index) => new LoggingStatisticsEntry(
                index + 1,
                pair.Key,
                pair.Value))
            .ToArray();
    }

    private TimeSpan GetSessionDuration(DateTimeOffset now)
    {
        if (_sessionStartedAt is null)
        {
            return TimeSpan.Zero;
        }

        var end = _lastEventAt is { } last && last > now ? last : now;
        var duration = end - _sessionStartedAt.Value;
        return duration < TimeSpan.FromSeconds(1)
            ? TimeSpan.FromSeconds(1)
            : duration;
    }

    private string CreateBestLootDetail()
    {
        if (_bestSingleLootAt is null)
        {
            return "-";
        }

        var timeText = _bestSingleLootAt.Value.LocalDateTime.ToString(
            "HH:mm:ss",
            CultureInfo.CurrentCulture);
        return string.IsNullOrWhiteSpace(_bestSingleLootPlayer)
            ? timeText
            : $"{_bestSingleLootPlayer} - {timeText}";
    }

    private void RegisterEventTime(DateTimeOffset observedAt)
    {
        if (_sessionStartedAt is null || observedAt < _sessionStartedAt)
        {
            _sessionStartedAt = observedAt;
        }

        if (_lastEventAt is null || observedAt > _lastEventAt)
        {
            _lastEventAt = observedAt;
        }
    }

    private bool IsMainCharacterAllowed(string? characterName)
    {
        return string.IsNullOrWhiteSpace(characterName)
               || string.IsNullOrEmpty(_trackingOptions.MainCharacterName)
               || characterName == _trackingOptions.MainCharacterName;
    }

    private string ResolveClusterName(TrackingZoneIdentity? zone)
    {
        return zone is null
            ? string.Empty
            : _worldCatalog.ResolveDisplayName(
                zone.MapIndex,
                zone.SourceClusterIndex);
    }

    private void ClearSession(bool clearDuplicateAndTaxState)
    {
        _notifications.Clear();
        _exportEntries.Clear();
        _topLooters.Clear();
        _topLootersByName.Clear();
        _killCounts.Clear();
        _deathCounts.Clear();
        _lostLootValueByPlayer.Clear();
        _lootedValueByPlayer.Clear();
        _lootedItemCountsByPlayer.Clear();
        _killerByDiedPlayer.Clear();
        _bestSingleLootItems.Clear();
        _sessionStartedAt = null;
        _lastEventAt = null;
        _totalLootValue = 0d;
        _totalFame = 0d;
        _totalSilver = 0d;
        _totalFactionPoints = 0d;
        _bestSingleLootValue = 0d;
        _bestSingleLootName = "-";
        _bestSingleLootPlayer = string.Empty;
        _bestSingleLootAt = null;
        if (clearDuplicateAndTaxState)
        {
            _lastLoot = null;
            _silverTaxContext = new SilverTaxContext();
        }
    }

    private string ToCsvRow(LoggingExportEntry entry)
    {
        var timestamp = entry.ObservedAt.UtcDateTime.ToString(
            "O",
            CultureInfo.InvariantCulture);
        if (entry.Kill is { } kill)
        {
            return string.Join(
                ';',
                timestamp,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                kill.DiedName,
                kill.DiedGuild,
                kill.KilledBy,
                kill.KilledByGuild,
                string.Empty,
                entry.ClusterName);
        }

        var loot = entry.Loot!;
        return string.Join(
            ';',
            timestamp,
            loot.LootedByAlliance,
            loot.LootedByGuild,
            loot.LootedByName,
            loot.UniqueName,
            loot.DisplayName,
            loot.Quantity.ToString(CultureInfo.InvariantCulture),
            loot.LootedFromAlliance,
            loot.LootedFromGuild,
            loot.LootedFromName,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            loot.UnitEstimatedMarketValue.ToString(
                CultureInfo.InvariantCulture),
            entry.ClusterName);
    }

    private static object ToJsonEntry(LoggingExportEntry entry)
    {
        var timestamp = entry.ObservedAt.UtcDateTime.ToString(
            "O",
            CultureInfo.InvariantCulture);
        if (entry.Kill is { } kill)
        {
            return new
            {
                timestamp_utc = timestamp,
                cluster = entry.ClusterName,
                type = "kill",
                kill = new
                {
                    died = kill.DiedName,
                    died_player_guild = kill.DiedGuild,
                    killed_by = kill.KilledBy,
                    killed_by_guild = kill.KilledByGuild
                }
            };
        }

        var loot = entry.Loot!;
        return new
        {
            timestamp_utc = timestamp,
            cluster = entry.ClusterName,
            type = "loot",
            loot = new
            {
                looted_by = new
                {
                    alliance = loot.LootedByAlliance,
                    guild = loot.LootedByGuild,
                    name = loot.LootedByName
                },
                item = new
                {
                    id = loot.UniqueName,
                    quantity = loot.Quantity,
                    average_est_market_value =
                        loot.UnitEstimatedMarketValue
                },
                looted_from = new
                {
                    alliance = loot.LootedFromAlliance,
                    guild = loot.LootedFromGuild,
                    name = loot.LootedFromName
                }
            }
        };
    }

    private static LoggingLootCategory ToLoggingCategory(
        ItemCatalogType itemType)
    {
        return itemType switch
        {
            ItemCatalogType.Weapon => LoggingLootCategory.Equipment,
            ItemCatalogType.Consumable => LoggingLootCategory.Consumable,
            ItemCatalogType.Simple => LoggingLootCategory.Simple,
            _ => LoggingLootCategory.Unknown
        };
    }

    private static bool ContainsIgnoreCase(string? source, string value)
    {
        return !string.IsNullOrEmpty(source)
               && source.Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    private static double ToValue(long internalValue)
    {
        return internalValue / FixPointFactor;
    }

    private static double PerHour(double value, double hours)
    {
        return hours > 0d ? value / hours : 0d;
    }

    private static string CleanName(string? name)
    {
        return name?.Trim() ?? string.Empty;
    }

    private sealed record LootDuplicateIdentity(
        int ItemIndex,
        int Quantity,
        string LootedFromName,
        DateTimeOffset ObservedAt);

    private sealed record BestSingleLoot(
        int ItemIndex,
        string UniqueName,
        string DisplayName,
        string PlayerName,
        double UnitValue,
        DateTimeOffset ObservedAt);

    private sealed class MutableTopLooter(
        string playerName,
        int quantity,
        int lootActions)
    {
        public string PlayerName { get; } = playerName;
        public int Quantity { get; set; } = quantity;
        public int LootActions { get; set; } = lootActions;
    }
}
