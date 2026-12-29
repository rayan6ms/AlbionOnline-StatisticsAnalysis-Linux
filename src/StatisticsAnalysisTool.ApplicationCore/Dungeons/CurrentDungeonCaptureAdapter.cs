using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public sealed record CurrentDungeonCaptureZoneResolution(
    CurrentDungeonMapType MapType,
    Guid? MapGuid,
    string SourceClusterIndex,
    string ClusterSourceClusterIndex,
    string ClusterIndex,
    string ClusterFile,
    string ClusterUniqueName,
    string ClusterUniqueClusterName,
    string WorldMapDataType,
    CurrentDungeonMistsRarity ClusterMistsRarity,
    CurrentDungeonTier ClusterTier,
    CurrentDungeonTier MistsDungeonTier);

public sealed record CurrentDungeonCaptureReplayResult(
    int ProcessedDashboardDungeonEventCount,
    int ProcessedDungeonEventCount,
    int ProcessedSessionValueCount,
    bool HasSequenceGap,
    long? LastDashboardDungeonSequence,
    long? LastDungeonSequence,
    long? LastSessionSequence);

public sealed class CurrentDungeonCaptureAdapter
{
    private readonly CurrentDungeonSessionHost _host;
    private readonly Func<TrackingDashboardDungeonEvent, CurrentDungeonCaptureZoneResolution?> _resolveCluster;
    private MobCatalog _mobCatalog;
    private MistsCatalog? _mistsCatalog;
    private readonly Func<int> _getPartySize;
    private readonly Func<bool> _isTrackingAllowedByMainCharacter;
    private readonly Func<int, string> _resolveUniqueItemName;
    private Guid? _currentClusterGuid;
    private CurrentDungeonMapType _currentMapType = CurrentDungeonMapType.Unknown;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastDashboardDungeonSequence;
    private long _lastDungeonSequence;
    private long _lastSessionSequence;
    private bool _hasSequenceGap;

    public CurrentDungeonCaptureAdapter(
        CurrentDungeonSessionHost host,
        Func<TrackingDashboardDungeonEvent, CurrentDungeonCaptureZoneResolution?> resolveCluster,
        MobCatalog? mobCatalog = null,
        MistsCatalog? mistsCatalog = null,
        Func<int>? getPartySize = null,
        Func<bool>? isTrackingAllowedByMainCharacter = null,
        Func<int, string>? resolveUniqueItemName = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _resolveCluster = resolveCluster ?? throw new ArgumentNullException(nameof(resolveCluster));
        _mobCatalog = mobCatalog ?? MobCatalog.Empty;
        _mistsCatalog = mistsCatalog;
        _getPartySize = getPartySize ?? (() => 1);
        _isTrackingAllowedByMainCharacter = isTrackingAllowedByMainCharacter ?? (() => true);
        _resolveUniqueItemName = resolveUniqueItemName ?? (idx => $"ITEM_{idx}");
    }

    public long LastDashboardDungeonSequence => _lastDashboardDungeonSequence;
    public long LastDungeonSequence => _lastDungeonSequence;
    public long LastSessionSequence => _lastSessionSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void SetCatalogs(MobCatalog? mobCatalog, MistsCatalog? mistsCatalog)
    {
        _mobCatalog = mobCatalog ?? MobCatalog.Empty;
        _mistsCatalog = mistsCatalog;
    }

    public void Reset()
    {
        _currentClusterGuid = null;
        _currentMapType = CurrentDungeonMapType.Unknown;
        _lastCaptureStartedAt = null;
        _lastDashboardDungeonSequence = 0;
        _lastDungeonSequence = 0;
        _lastSessionSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentDungeonCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentDungeonCaptureReplayResult(
                0,
                0,
                0,
                _hasSequenceGap,
                _lastDashboardDungeonSequence == 0 ? null : _lastDashboardDungeonSequence,
                _lastDungeonSequence == 0 ? null : _lastDungeonSequence,
                _lastSessionSequence == 0 ? null : _lastSessionSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastDashboardDungeonSequence = 0;
            _lastDungeonSequence = 0;
            _lastSessionSequence = 0;
            _hasSequenceGap = false;
        }

        var processedDashDungeon = 0;
        var processedDungeon = 0;
        var processedSession = 0;

        var dashDungeonEvents = snapshot.DashboardDungeonEvents ?? [];
        var latestDashDungeonSeq = snapshot.LatestDashboardDungeonEventSequence ?? 0;
        var pendingDashDungeon = new List<TrackingDashboardDungeonEvent>();
        if (dashDungeonEvents.Count == 0)
        {
            if (latestDashDungeonSeq > _lastDashboardDungeonSequence)
            {
                _hasSequenceGap = true;
                _lastDashboardDungeonSequence = latestDashDungeonSeq;
            }
        }
        else
        {
            if (dashDungeonEvents[0].Sequence > _lastDashboardDungeonSequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in dashDungeonEvents)
            {
                if (ev.Sequence > _lastDashboardDungeonSequence)
                {
                    pendingDashDungeon.Add(ev);
                }
            }
        }

        var dungeonEvents = snapshot.DungeonEvents ?? [];
        var latestDungeonSeq = snapshot.LatestDungeonEventSequence ?? 0;
        var pendingDungeon = new List<TrackingDungeonEvent>();
        if (dungeonEvents.Count == 0)
        {
            if (latestDungeonSeq > _lastDungeonSequence)
            {
                _hasSequenceGap = true;
                _lastDungeonSequence = latestDungeonSeq;
            }
        }
        else
        {
            if (dungeonEvents[0].Sequence > _lastDungeonSequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in dungeonEvents)
            {
                if (ev.Sequence > _lastDungeonSequence)
                {
                    pendingDungeon.Add(ev);
                }
            }
        }

        var sessionEvents = snapshot.SessionEvents ?? [];
        var latestSessionSeq = snapshot.LatestSessionEventSequence ?? 0;
        var pendingSession = new List<TrackingSessionEvent>();
        if (sessionEvents.Count == 0)
        {
            if (latestSessionSeq > _lastSessionSequence)
            {
                _hasSequenceGap = true;
                _lastSessionSequence = latestSessionSeq;
            }
        }
        else
        {
            if (sessionEvents[0].Sequence > _lastSessionSequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in sessionEvents)
            {
                if (ev.Sequence > _lastSessionSequence)
                {
                    pendingSession.Add(ev);
                }
            }
        }

        var hasCaptureSequence =
            pendingDashDungeon.All(e => e.CaptureSequence > 0)
            && pendingDungeon.All(e => e.CaptureSequence.HasValue)
            && pendingSession.All(e => e.CaptureSequence.HasValue);

        if (hasCaptureSequence && pendingDashDungeon.Count > 0 && (pendingDungeon.Count > 0 || pendingSession.Count > 0))
        {
            var iDash = 0;
            var iDung = 0;
            var iSess = 0;
            while (iDash < pendingDashDungeon.Count || iDung < pendingDungeon.Count || iSess < pendingSession.Count)
            {
                var dashSeq = iDash < pendingDashDungeon.Count ? pendingDashDungeon[iDash].CaptureSequence : long.MaxValue;
                var dungSeq = iDung < pendingDungeon.Count ? pendingDungeon[iDung].CaptureSequence!.Value : long.MaxValue;
                var sessSeq = iSess < pendingSession.Count ? pendingSession[iSess].CaptureSequence!.Value : long.MaxValue;

                if (dashSeq <= dungSeq && dashSeq <= sessSeq)
                {
                    var ev = pendingDashDungeon[iDash++];
                    ApplyDashboardDungeonEvent(ev, (ev.ObservedAt ?? snapshot.CreatedAt).UtcDateTime);
                    _lastDashboardDungeonSequence = ev.Sequence;
                    processedDashDungeon++;
                }
                else if (dungSeq <= sessSeq)
                {
                    var ev = pendingDungeon[iDung++];
                    ApplyDungeonEvent(ev);
                    _lastDungeonSequence = ev.Sequence;
                    processedDungeon++;
                }
                else
                {
                    var ev = pendingSession[iSess++];
                    if (ApplySessionEvent(ev))
                    {
                        processedSession++;
                    }
                    _lastSessionSequence = ev.Sequence;
                }
            }
        }
        else
        {
            foreach (var ev in pendingDashDungeon)
            {
                ApplyDashboardDungeonEvent(ev, (ev.ObservedAt ?? snapshot.CreatedAt).UtcDateTime);
                _lastDashboardDungeonSequence = ev.Sequence;
                processedDashDungeon++;
            }

            foreach (var ev in pendingDungeon)
            {
                ApplyDungeonEvent(ev);
                _lastDungeonSequence = ev.Sequence;
                processedDungeon++;
            }

            foreach (var ev in pendingSession)
            {
                if (ApplySessionEvent(ev))
                {
                    processedSession++;
                }
                _lastSessionSequence = ev.Sequence;
            }
        }

        if (latestDashDungeonSeq > _lastDashboardDungeonSequence)
        {
            _hasSequenceGap = true;
            _lastDashboardDungeonSequence = latestDashDungeonSeq;
        }

        if (latestDungeonSeq > _lastDungeonSequence)
        {
            _hasSequenceGap = true;
            _lastDungeonSequence = latestDungeonSeq;
        }

        if (latestSessionSeq > _lastSessionSequence)
        {
            _hasSequenceGap = true;
            _lastSessionSequence = latestSessionSeq;
        }

        return new CurrentDungeonCaptureReplayResult(
            processedDashDungeon,
            processedDungeon,
            processedSession,
            _hasSequenceGap,
            _lastDashboardDungeonSequence == 0 ? null : _lastDashboardDungeonSequence,
            _lastDungeonSequence == 0 ? null : _lastDungeonSequence,
            _lastSessionSequence == 0 ? null : _lastSessionSequence);
    }

    private bool ApplySessionEvent(TrackingSessionEvent ev)
    {
        if (ev.Kind != TrackingSessionEventKind.ValueGained || !ev.ValueKind.HasValue)
        {
            return false;
        }

        var mapped = MapValueKind(ev.ValueKind.Value);
        if (!mapped.HasValue)
        {
            return false;
        }

        var faction = ev.CityFaction.HasValue
                      && Enum.IsDefined(typeof(CurrentDungeonCityFaction), ev.CityFaction.Value)
            ? (CurrentDungeonCityFaction)ev.CityFaction.Value
            : CurrentDungeonCityFaction.Unknown;
        _host.AddValue(
            ev.Value,
            mapped.Value,
            (ev.ReceivedAtUtc ?? ev.ObservedAt).UtcDateTime,
            faction);
        return true;
    }

    private void ApplyDashboardDungeonEvent(TrackingDashboardDungeonEvent ev, DateTime fallbackUtc)
    {
        switch (ev.Kind)
        {
            case TrackingDashboardDungeonEventKind.ExitDiscovered:
                _host.AddRandomDungeonExit(new CurrentDungeonExitInfo(
                    ev.ObjectId,
                    ev.Location?.Index ?? string.Empty,
                    ev.Position is { } pos ? new CurrentDungeonWorldPosition(pos.X, pos.Y) : null,
                    ev.UniqueName ?? string.Empty,
                    ev.DungeonType ?? string.Empty,
                    ev.Level,
                    ev.IsAlreadyEntered));
                break;

            case TrackingDashboardDungeonEventKind.ExitSelected:
                _host.SelectRandomDungeonExit(ev.ObjectId);
                break;

            case TrackingDashboardDungeonEventKind.Join:
                _host.ResetLocalPlayerDiscoveredLoot();
                var resolved = _resolveCluster(ev);
                if (resolved is not null)
                {
                    _currentClusterGuid = resolved.MapGuid;
                    _currentMapType = resolved.MapType;
                    _host.EnterCluster(
                        new CurrentDungeonClusterTransition(
                            resolved.MapType,
                            resolved.MapGuid,
                            resolved.SourceClusterIndex,
                            resolved.ClusterSourceClusterIndex,
                            ev.Position is { } joinPos ? new CurrentDungeonWorldPosition(joinPos.X, joinPos.Y) : null,
                            resolved.ClusterIndex,
                            resolved.ClusterFile,
                            resolved.ClusterUniqueName,
                            resolved.ClusterUniqueClusterName,
                            resolved.WorldMapDataType,
                            resolved.ClusterMistsRarity,
                            resolved.ClusterTier,
                            resolved.MistsDungeonTier,
                            Math.Max(1, _getPartySize()),
                            _isTrackingAllowedByMainCharacter(),
                            fallbackUtc),
                        _mistsCatalog);
                }

                break;

            case TrackingDashboardDungeonEventKind.PointOfInterest:
                if (ev.IsLootChest)
                {
                    _host.RegisterDungeonChest(ev.ObjectId, ev.UniqueName, CurrentDungeonTreasureRarity.Unknown);
                    _host.SetLootSource(ev.ObjectId, ev.UniqueName, CurrentDungeonLootSourceType.Chest);
                }
                else
                {
                    _host.RegisterDungeonEvent(ev.ObjectId, ev.UniqueName);
                }

                break;
        }
    }

    private void ApplyDungeonEvent(TrackingDungeonEvent ev)
    {
        switch (ev.Kind)
        {
            case TrackingDungeonEventKind.MobDiscovered:
                _host.ApplyMobObserved(ev.MobIndex, ev.HitPointsMax, _currentClusterGuid, _mobCatalog);
                break;

            case TrackingDungeonEventKind.PointOfInterestDiscovered:
                if (ev.ObjectId is > 0 and <= int.MaxValue
                    && !string.IsNullOrWhiteSpace(ev.UniqueName))
                {
                    var eventType = CurrentDungeonRules.GetDungeonEventType(ev.UniqueName);
                    if (eventType is CurrentDungeonEventType.Chest or CurrentDungeonEventType.BookChest)
                    {
                        var networkRarity = MapTreasureRarity(ev.ChestRarity);
                        _host.RegisterDungeonChest((int)ev.ObjectId, ev.UniqueName, networkRarity);
                        _host.SetLootSource(ev.ObjectId, ev.UniqueName, CurrentDungeonLootSourceType.Chest);
                    }
                    else
                    {
                        _host.RegisterDungeonEvent((int)ev.ObjectId, ev.UniqueName);
                    }
                }
                break;

            case TrackingDungeonEventKind.PointOfInterestOpened:
                _host.UpdateDungeonChest(
                    (int)ev.ObjectId,
                    ev.OpenedByParty,
                    isOpened: ev.IsChestOpened,
                    MapTreasureRarity(ev.ChestRarity),
                    ev.ObservedAt.UtcDateTime);
                if (ev.LootFactor > 0d)
                {
                    _host.ApplyLootChestFactor((int)ev.ObjectId, ev.LootFactor);
                }
                break;

            case TrackingDungeonEventKind.LocalPlayerLootedItem:
                if (ev.ObjectId > 0 && ev.ItemIndex > 0)
                {
                    var containerGuid = ev.ContainerGuid ?? Guid.NewGuid();
                    var userGuid = ev.CharacterGuid ?? Guid.NewGuid();
                    _host.SetCurrentItemContainer(new CurrentDungeonItemContainer(
                        containerGuid,
                        ev.ContainerObjectId > 0 ? ev.ContainerObjectId : null,
                        [ev.ObjectId]));
                    _host.AddDiscoveredItem(new CurrentDungeonDiscoveredItem(
                        ev.ObjectId,
                        ev.ItemIndex,
                        ev.Quantity,
                        ev.EstimatedMarketValueInternal,
                        (ev.ItemDiscoveredAt ?? ev.ObservedAt).UtcDateTime));
                    _host.AddLocalPlayerLootFromObjectIds(
                        [ev.ObjectId],
                        containerGuid,
                        userGuid,
                        userGuid,
                        _resolveUniqueItemName);
                }

                break;

            case TrackingDungeonEventKind.PlayerDied:
                _host.RecordDied(ev.DiedName, ev.KilledBy, ev.LocalPlayerName);
                break;

            case TrackingDungeonEventKind.ExpeditionCheckPointUpdated:
                var status = ev.CheckPointStatus switch
                {
                    TrackingDungeonCheckPointStatus.Active => CurrentDungeonCheckPointStatus.Active,
                    TrackingDungeonCheckPointStatus.Done => CurrentDungeonCheckPointStatus.Done,
                    _ => CurrentDungeonCheckPointStatus.Unknown
                };
                _host.UpdateCheckPoint((int)ev.ObjectId, status, _currentMapType);
                break;

            case TrackingDungeonEventKind.BrecilienStandingGained:
                _host.AddValue(
                    ev.StandingPointsInternal / 10_000d,
                    CurrentDungeonValueType.BrecilianStanding,
                    ev.ObservedAt.UtcDateTime);
                break;
        }
    }

    private static CurrentDungeonTreasureRarity MapTreasureRarity(int rarity) => rarity switch
    {
        1 => CurrentDungeonTreasureRarity.Common,
        2 => CurrentDungeonTreasureRarity.Uncommon,
        3 => CurrentDungeonTreasureRarity.Rare,
        4 => CurrentDungeonTreasureRarity.Legendary,
        _ => CurrentDungeonTreasureRarity.Unknown
    };

    private static CurrentDungeonValueType? MapValueKind(TrackingSessionValueKind kind) => kind switch
    {
        TrackingSessionValueKind.Fame => CurrentDungeonValueType.Fame,
        TrackingSessionValueKind.Silver => CurrentDungeonValueType.Silver,
        TrackingSessionValueKind.ReSpec => CurrentDungeonValueType.ReSpec,
        TrackingSessionValueKind.Might => CurrentDungeonValueType.Might,
        TrackingSessionValueKind.Favor => CurrentDungeonValueType.Favor,
        TrackingSessionValueKind.FactionPoints => CurrentDungeonValueType.FactionCoins,
        TrackingSessionValueKind.FactionFame => CurrentDungeonValueType.FactionStanding,
        _ => null
    };
}
