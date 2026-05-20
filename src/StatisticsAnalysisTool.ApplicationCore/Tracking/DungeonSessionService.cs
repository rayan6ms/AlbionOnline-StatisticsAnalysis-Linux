using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class DungeonSessionService
{
    private const int MaxRuns = 9_999;
    private const int MaxRichEvents = 8_192;
    private readonly object _sync = new();
    private readonly List<DungeonRun> _runs = [];
    private readonly List<RandomDungeonExit> _randomDungeonExits = [];
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private MobCatalog _mobCatalog = MobCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private MistsCatalog _mistsCatalog = MistsCatalog.Empty;
    private Guid? _currentMapGuid;
    private Guid? _lastMapGuid;
    private DateTimeOffset? _captureStartedAt;
    private long? _lastSessionEventSequence;
    private long? _lastDungeonEventSequence;
    private bool _hasSessionSequenceGap;
    private bool _hasDungeonEventSequenceGap;
    private DateTimeOffset? _historyReplayCutoff;

    public DungeonSessionService(DateTimeOffset? startedAt = null)
    {
        Current = DungeonSessionSnapshot.Empty(
            startedAt ?? DateTimeOffset.UtcNow);
    }

    public DungeonSessionSnapshot Current { get; private set; }

    public DungeonSessionSnapshot SetMobCatalog(
        MobCatalog mobCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(mobCatalog);

        lock (_sync)
        {
            _mobCatalog = mobCatalog;
            foreach (var run in _runs.Where(run =>
                         !run.IsRestoredHistory))
            {
                ReapplyMobs(run);
            }
            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DungeonSessionSnapshot SetItemCatalog(
        ItemCatalog itemCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(itemCatalog);

        lock (_sync)
        {
            _itemCatalog = itemCatalog;
            foreach (var run in _runs.Where(run =>
                         !run.IsRestoredHistory))
            {
                run.ReapplyLoot(_itemCatalog);
            }

            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DungeonSessionSnapshot SetWorldCatalog(
        WorldCatalog worldCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(worldCatalog);

        lock (_sync)
        {
            _worldCatalog = worldCatalog;
            foreach (var run in _runs)
            {
                ReapplyClusterType(run);
            }

            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DungeonSessionSnapshot SetMistsCatalog(
        MistsCatalog mistsCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(mistsCatalog);

        lock (_sync)
        {
            _mistsCatalog = mistsCatalog;
            foreach (var run in _runs)
            {
                ReapplyMobs(run);
            }

            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DungeonSessionSnapshot Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var now = observedAt ?? snapshot.CreatedAt;
        lock (_sync)
        {
            var captureChanged = _captureStartedAt is { } priorCapture
                                 && snapshot.CaptureStartedAt is { } capture
                                 && capture != priorCapture;
            var sequenceRestarted =
                _lastSessionEventSequence is { } priorSequence
                && snapshot.LatestSessionEventSequence is { } latestSequence
                && latestSequence < priorSequence;
            var dungeonSequenceRestarted =
                _lastDungeonEventSequence is { } priorDungeonSequence
                && snapshot.LatestDungeonEventSequence is
                { } latestDungeonSequence
                && latestDungeonSequence < priorDungeonSequence;
            if (captureChanged
                || sequenceRestarted
                || dungeonSequenceRestarted)
            {
                Clear();
            }

            _captureStartedAt =
                snapshot.CaptureStartedAt ?? _captureStartedAt;
            if (snapshot.LatestSessionEventSequence is { } latest)
            {
                ApplySessionSnapshot(snapshot, latest);
            }

            if (snapshot.LatestDungeonEventSequence is
                { } latestDungeonEvent)
            {
                ApplyDungeonSnapshot(snapshot, latestDungeonEvent);
            }
            return UpdateCurrent(now);
        }
    }

    private void ApplySessionSnapshot(
        TrackingPacketSnapshot snapshot,
        long latest)
    {
        var retainedEvents = snapshot.SessionEvents
            .OrderBy(sessionEvent => sessionEvent.Sequence)
            .ToArray();
        SeedSessionHistoryPosition(retainedEvents);
        if (_lastSessionEventSequence is null)
        {
            ReplayInitialSnapshot(snapshot, retainedEvents);
        }
        else
        {
            var newEvents = retainedEvents
                .Where(sessionEvent =>
                    sessionEvent.Sequence
                    > _lastSessionEventSequence.Value)
                .ToArray();
            if (latest > _lastSessionEventSequence.Value
                && (newEvents.Length == 0
                    || newEvents[0].Sequence
                    > _lastSessionEventSequence.Value + 1))
            {
                _hasSessionSequenceGap = true;
            }

            foreach (var sessionEvent in newEvents)
            {
                ApplyEvent(sessionEvent);
            }
        }

        _lastSessionEventSequence = latest;
    }

    private void ApplyDungeonSnapshot(
        TrackingPacketSnapshot snapshot,
        long latest)
    {
        var retainedEvents = snapshot.DungeonEvents
            .OrderBy(dungeonEvent => dungeonEvent.Sequence)
            .ToArray();
        SeedDungeonHistoryPosition(retainedEvents);
        if (_lastDungeonEventSequence is null)
        {
            if (retainedEvents.Length > 0
                && retainedEvents[0].Sequence > 1)
            {
                _hasDungeonEventSequenceGap = true;
            }

            foreach (var dungeonEvent in retainedEvents)
            {
                ApplyEvent(dungeonEvent);
            }
        }
        else
        {
            var newEvents = retainedEvents
                .Where(dungeonEvent =>
                    dungeonEvent.Sequence
                    > _lastDungeonEventSequence.Value)
                .ToArray();
            if (latest > _lastDungeonEventSequence.Value
                && (newEvents.Length == 0
                    || newEvents[0].Sequence
                    > _lastDungeonEventSequence.Value + 1))
            {
                _hasDungeonEventSequenceGap = true;
            }

            foreach (var dungeonEvent in newEvents)
            {
                ApplyEvent(dungeonEvent);
            }
        }

        _lastDungeonEventSequence = latest;
    }

    public DungeonSessionSnapshot Record(
        TrackingSessionEvent sessionEvent,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(sessionEvent);

        lock (_sync)
        {
            if (_lastSessionEventSequence is { } priorSequence)
            {
                if (sessionEvent.Sequence <= priorSequence)
                {
                    return UpdateCurrent(
                        observedAt ?? sessionEvent.ObservedAt);
                }

                if (sessionEvent.Sequence > priorSequence + 1)
                {
                    _hasSessionSequenceGap = true;
                }
            }

            ApplyEvent(sessionEvent);
            _lastSessionEventSequence = sessionEvent.Sequence;
            return UpdateCurrent(observedAt ?? sessionEvent.ObservedAt);
        }
    }

    public DungeonSessionSnapshot Record(
        TrackingDungeonEvent dungeonEvent,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(dungeonEvent);

        lock (_sync)
        {
            if (_lastDungeonEventSequence is { } priorSequence)
            {
                if (dungeonEvent.Sequence <= priorSequence)
                {
                    return UpdateCurrent(
                        observedAt ?? dungeonEvent.ObservedAt);
                }

                if (dungeonEvent.Sequence > priorSequence + 1)
                {
                    _hasDungeonEventSequenceGap = true;
                }
            }

            ApplyEvent(dungeonEvent);
            _lastDungeonEventSequence = dungeonEvent.Sequence;
            return UpdateCurrent(
                observedAt ?? dungeonEvent.ObservedAt);
        }
    }

    public DungeonSessionSnapshot Refresh(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DungeonSessionSnapshot Reset(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _runs.Clear();
            _randomDungeonExits.Clear();
            _hasSessionSequenceGap = false;
            _hasDungeonEventSequenceGap = false;
            _historyReplayCutoff = null;
            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DungeonSessionSnapshot DeleteRuns(
        DungeonRunDeleteScope scope,
        IReadOnlySet<DungeonRunIdentity>? selectedRuns = null,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            var today = now.UtcDateTime.Date;
            var selected = selectedRuns ?? new HashSet<DungeonRunIdentity>();
            var removedCurrentRun = false;
            _runs.RemoveAll(run =>
            {
                var snapshot = run.Snapshot(now);
                var remove = scope switch
                {
                    DungeonRunDeleteScope.Selected =>
                        selected.Contains(DungeonRunIdentity.From(snapshot)),
                    DungeonRunDeleteScope.CompletedWithZeroFame =>
                        snapshot.Status == DungeonSessionRunStatus.Done
                        && snapshot.Values.Fame <= 0,
                    DungeonRunDeleteScope.All => true,
                    DungeonRunDeleteScope.Today =>
                        snapshot.EnteredAt.UtcDateTime >= today,
                    _ => false
                };
                removedCurrentRun |= remove
                                     && snapshot.Status
                                     == DungeonSessionRunStatus.Active;
                return remove;
            });

            if (removedCurrentRun)
            {
                _currentMapGuid = null;
                _lastMapGuid = null;
                _randomDungeonExits.Clear();
            }

            _historyReplayCutoff = GetLatestCompletedAt();
            return UpdateCurrent(now);
        }
    }

    public DungeonSessionSnapshot RestoreCompletedRuns(
        IEnumerable<DungeonSessionRunSnapshot> runs,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(runs);

        lock (_sync)
        {
            var known = _runs
                .Select(GetHistoryKey)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var run in runs
                         .Where(run =>
                             run is not null
                             && run.Status
                             == DungeonSessionRunStatus.Done)
                         .OrderByDescending(run => run.EnteredAt))
            {
                var key = GetHistoryKey(run);
                if (!known.Add(key))
                {
                    continue;
                }

                _runs.Add(new DungeonRun(run));
            }

            _runs.Sort((left, right) =>
                right.EnteredAt.CompareTo(left.EnteredAt));
            if (_runs.Count > MaxRuns)
            {
                _runs.RemoveRange(
                    MaxRuns,
                    _runs.Count - MaxRuns);
            }

            _historyReplayCutoff = GetLatestCompletedAt();
            return UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    private void SeedSessionHistoryPosition(
        IReadOnlyList<TrackingSessionEvent> retainedEvents)
    {
        if (_lastSessionEventSequence is not null
            || _historyReplayCutoff is not { } cutoff)
        {
            return;
        }

        _lastSessionEventSequence = retainedEvents
            .Where(sessionEvent =>
                sessionEvent.ObservedAt <= cutoff)
            .Select(sessionEvent => (long?) sessionEvent.Sequence)
            .LastOrDefault();
    }

    private void SeedDungeonHistoryPosition(
        IReadOnlyList<TrackingDungeonEvent> retainedEvents)
    {
        if (_lastDungeonEventSequence is not null
            || _historyReplayCutoff is not { } cutoff)
        {
            return;
        }

        _lastDungeonEventSequence = retainedEvents
            .Where(dungeonEvent =>
                dungeonEvent.ObservedAt <= cutoff)
            .Select(dungeonEvent => (long?) dungeonEvent.Sequence)
            .LastOrDefault();
    }

    private void ReplayInitialSnapshot(
        TrackingPacketSnapshot snapshot,
        IReadOnlyList<TrackingSessionEvent> retainedEvents)
    {
        if (retainedEvents.Count > 0
            && retainedEvents[0].Sequence > 1)
        {
            _hasSessionSequenceGap = true;
        }

        var firstMapChange = retainedEvents.FirstOrDefault(sessionEvent =>
            sessionEvent.Kind == TrackingSessionEventKind.MapChanged);
        if (firstMapChange is null
            && snapshot.CurrentZone is { } currentZone
            && DungeonSessionClassifier.IsDungeon(
                DungeonSessionClassifier.GetMapType(
                    currentZone.MapIndex)))
        {
            _hasSessionSequenceGap = true;
            var enteredAt = retainedEvents.FirstOrDefault()?.ObservedAt
                            ?? snapshot.CaptureStartedAt
                            ?? snapshot.CreatedAt;
            ApplyMapChange(currentZone, enteredAt, null);
        }

        foreach (var sessionEvent in retainedEvents)
        {
            ApplyEvent(sessionEvent);
        }
    }

    private void ApplyEvent(TrackingDungeonEvent dungeonEvent)
    {
        if (_lastSessionEventSequence is { } sessionSequence
            && dungeonEvent.AfterSessionEventSequence > sessionSequence)
        {
            _hasDungeonEventSequenceGap = true;
            return;
        }

        if (dungeonEvent.Kind
            == TrackingDungeonEventKind.RandomDungeonExitDiscovered)
        {
            AddRandomDungeonExit(dungeonEvent);
            return;
        }

        var mapGuid =
            DungeonSessionClassifier.GetMapGuid(dungeonEvent.Zone?.MapIndex);
        var run = FindRun(mapGuid);
        if (run is null
            || run.CharacterGuid is { } runCharacter
            && dungeonEvent.CharacterGuid is { } eventCharacter
            && runCharacter != eventCharacter)
        {
            return;
        }

        switch (dungeonEvent.Kind)
        {
            case TrackingDungeonEventKind.MobDiscovered:
                ApplyMob(run, dungeonEvent);
                return;
            case TrackingDungeonEventKind.PointOfInterestDiscovered:
                run.AddPointOfInterest(dungeonEvent);
                return;
            case TrackingDungeonEventKind.PointOfInterestOpened:
                if (dungeonEvent.OpenedByParty)
                {
                    run.OpenPointOfInterest(
                        dungeonEvent.ObjectId,
                        dungeonEvent.ObservedAt);
                }
                return;
            case TrackingDungeonEventKind.LocalPlayerLootedItem:
                run.AddLoot(dungeonEvent, _itemCatalog);
                return;
            case TrackingDungeonEventKind.PlayerDied:
                run.SetDeath(dungeonEvent);
                return;
            case TrackingDungeonEventKind.ExpeditionCheckPointUpdated:
                if (run.WasActiveAt(dungeonEvent.ObservedAt)
                    && run.MapType == DungeonSessionMapType.Expedition)
                {
                    run.UpdateCheckPoint(dungeonEvent);
                }
                return;
            case TrackingDungeonEventKind.BrecilienStandingGained:
                if (run.WasActiveAt(dungeonEvent.ObservedAt)
                    && run.MapType == DungeonSessionMapType.Mists)
                {
                    run.AddBrecilienStanding(
                        dungeonEvent.StandingPointsInternal);
                }
                return;
        }
    }

    private void AddRandomDungeonExit(TrackingDungeonEvent dungeonEvent)
    {
        if (dungeonEvent.ObjectId <= 0
            || dungeonEvent.SourceExitPosition is null
            || string.IsNullOrWhiteSpace(dungeonEvent.Zone?.MapIndex)
            || _randomDungeonExits.Any(exit =>
                exit.ObjectId == dungeonEvent.ObjectId))
        {
            return;
        }

        _randomDungeonExits.Add(new RandomDungeonExit(
            dungeonEvent.ObjectId,
            dungeonEvent.Zone.MapIndex,
            dungeonEvent.SourceExitPosition,
            dungeonEvent.Level,
            dungeonEvent.IsAlreadyEntered));
        if (_randomDungeonExits.Count > MaxRichEvents)
        {
            _randomDungeonExits.RemoveAt(0);
        }

        if (!dungeonEvent.IsAlreadyEntered
            && dungeonEvent.Level is >= 0 and <= 4)
        {
            var enteredRun = _runs
                .Where(run =>
                    run.MapType == DungeonSessionMapType.RandomDungeon
                    && !run.IsLevelLockedFromEntrance
                    && run.MainMapIndex == dungeonEvent.Zone.MapIndex
                    && run.SourceExitPosition
                    == dungeonEvent.SourceExitPosition
                    && run.EnteredAt >= dungeonEvent.ObservedAt)
                .OrderBy(run => run.EnteredAt)
                .FirstOrDefault();
            if (enteredRun is not null)
            {
                enteredRun.Level = dungeonEvent.Level;
                enteredRun.IsLevelLockedFromEntrance = true;
            }
        }
    }

    private void ApplyMob(
        DungeonRun run,
        TrackingDungeonEvent dungeonEvent)
    {
        run.AddMob(dungeonEvent);
        ReapplyMobs(run);
    }

    private void ReapplyMobs(DungeonRun run)
    {
        run.Tier = run.MapType == DungeonSessionMapType.Mists
            ? _mistsCatalog.GetTier(run.WorldMapDataType)
            : 0;
        if (!run.IsLevelLockedFromEntrance)
        {
            run.Level = -1;
        }

        foreach (var dungeonEvent in run.MobEvents)
        {
            if (run.MapType == DungeonSessionMapType.RandomDungeon)
            {
                var tier = _mobCatalog.GetRandomDungeonTierByInGameIndex(
                    dungeonEvent.MobIndex);
                if (tier > 0 && (run.Tier == 0 || run.Tier > tier))
                {
                    run.Tier = tier;
                }

                var level = _mobCatalog.GetRandomDungeonLevelByInGameIndex(
                    dungeonEvent.MobIndex,
                    dungeonEvent.HitPointsMax);
                if (!run.IsLevelLockedFromEntrance
                    && level is >= 0 and <= 4
                    && level > run.Level)
                {
                    run.Level = level;
                }

                continue;
            }

            var mobTier =
                _mobCatalog.GetTierByInGameIndex(dungeonEvent.MobIndex);
            if (mobTier > run.Tier)
            {
                run.Tier = mobTier;
            }
        }
    }

    private void ApplyEvent(TrackingSessionEvent sessionEvent)
    {
        if (sessionEvent.Kind == TrackingSessionEventKind.MapChanged)
        {
            ApplyMapChange(
                sessionEvent.Zone,
                sessionEvent.ObservedAt,
                sessionEvent.CharacterGuid);
            return;
        }

        if (sessionEvent.Kind != TrackingSessionEventKind.ValueGained)
        {
            return;
        }

        var run = FindRun(_currentMapGuid);
        if (run is null
            || run.Status != DungeonSessionRunStatus.Active
            || run.CharacterGuid is { } runCharacter
            && sessionEvent.CharacterGuid is { } eventCharacter
            && runCharacter != eventCharacter)
        {
            return;
        }

        run.Add(sessionEvent.ValueKind, sessionEvent.Value);
    }

    private void ApplyMapChange(
        TrackingZoneIdentity? zone,
        DateTimeOffset observedAt,
        Guid? characterGuid)
    {
        if (zone is null)
        {
            return;
        }

        var mapType = DungeonSessionClassifier.GetMapType(zone.MapIndex);
        var mapGuid = DungeonSessionClassifier.GetMapGuid(zone.MapIndex);
        _currentMapGuid = mapGuid;

        var lastRun = FindRun(_lastMapGuid);
        var currentRun = FindRun(mapGuid);
        if (DungeonSessionClassifier.IsDungeon(mapType)
            && lastRun is not null
            && !AlwaysStartsNewRun(mapType))
        {
            if (mapGuid is { } guid
                && currentRun is null)
            {
                lastRun.MapGuids.Add(guid);
                lastRun.StartInterval(observedAt);
            }
        }
        else if (DungeonSessionClassifier.IsDungeon(mapType)
                 && (lastRun is null && currentRun is null
                     || AlwaysStartsNewRun(mapType)))
        {
            if (AlwaysStartsNewRun(mapType))
            {
                lastRun?.EndInterval(observedAt);
            }

            foreach (var run in _runs.Where(run =>
                         run.Status != DungeonSessionRunStatus.Done))
            {
                run.EndInterval(observedAt);
                run.Status = DungeonSessionRunStatus.Done;
            }

            if (mapGuid is { } guid)
            {
                var mainMapIndex =
                    zone.SourceClusterIndex ?? string.Empty;
                var run = new DungeonRun(
                        guid,
                        mapType,
                        DungeonSessionClassifier.GetMode(
                            mapType,
                            mainMapIndex),
                        mainMapIndex,
                        observedAt,
                        characterGuid,
                        zone.SourceExitPosition,
                        zone.WorldMapDataType,
                        zone.MistsRarity);
                ReapplyClusterType(run);
                ReapplyMobs(run);
                ApplyEntranceLevel(run, zone);
                _runs.Insert(0, run);
            }
        }
        else if (DungeonSessionClassifier.IsDungeon(mapType)
                 && lastRun is null
                 && currentRun is not null)
        {
            currentRun.Status = DungeonSessionRunStatus.Active;
            currentRun.StartInterval(observedAt);
        }
        else if (mapGuid is null && lastRun is not null)
        {
            _randomDungeonExits.Clear();
            lastRun.EndInterval(observedAt);
            lastRun.Status = DungeonSessionRunStatus.Done;
        }

        _lastMapGuid = mapGuid;
        if (_runs.Count > MaxRuns)
        {
            _runs.RemoveRange(MaxRuns, _runs.Count - MaxRuns);
        }
    }

    private void ApplyEntranceLevel(
        DungeonRun run,
        TrackingZoneIdentity zone)
    {
        if (run.MapType != DungeonSessionMapType.RandomDungeon
            || string.IsNullOrWhiteSpace(zone.SourceClusterIndex)
            || zone.SourceExitPosition is null)
        {
            return;
        }

        var entrance = _randomDungeonExits.FirstOrDefault(exit =>
            exit.SourceClusterIndex == zone.SourceClusterIndex
            && exit.Position == zone.SourceExitPosition);
        if (entrance is not
            {
                IsAlreadyEntered: false,
                Level: >= 0 and <= 4
            })
        {
            return;
        }

        run.Level = entrance.Level;
        run.IsLevelLockedFromEntrance = true;
    }

    private void ReapplyClusterType(DungeonRun run)
    {
        run.ClusterType = DungeonSessionClassifier.GetClusterType(
            _worldCatalog,
            run.MainMapIndex);
    }

    private DungeonRun? FindRun(Guid? mapGuid)
    {
        return mapGuid is { } guid
            ? _runs.FirstOrDefault(run => run.MapGuids.Contains(guid))
            : null;
    }

    private DungeonSessionSnapshot UpdateCurrent(DateTimeOffset now)
    {
        Current = new DungeonSessionSnapshot(
            _runs.Select(run => run.Snapshot(now)).ToArray(),
            _currentMapGuid,
            _hasSessionSequenceGap || _hasDungeonEventSequenceGap,
            _lastSessionEventSequence,
            now)
        {
            HasDungeonEventSequenceGap =
                _hasDungeonEventSequenceGap,
            LastDungeonEventSequence =
                _lastDungeonEventSequence
        };
        return Current;
    }

    private void Clear()
    {
        _runs.RemoveAll(run =>
            run.Status != DungeonSessionRunStatus.Done);
        _historyReplayCutoff = GetLatestCompletedAt();
        _currentMapGuid = null;
        _lastMapGuid = null;
        _lastSessionEventSequence = null;
        _lastDungeonEventSequence = null;
        _randomDungeonExits.Clear();
        _hasSessionSequenceGap = false;
        _hasDungeonEventSequenceGap = false;
    }

    private DateTimeOffset? GetLatestCompletedAt()
    {
        return _runs
            .Where(run => run.Status == DungeonSessionRunStatus.Done)
            .SelectMany(run => run.Intervals)
            .Where(interval => interval.EndedAt is not null)
            .Select(interval => interval.EndedAt)
            .Max();
    }

    private static string GetHistoryKey(DungeonRun run)
    {
        return $"{run.EnteredAt.UtcTicks}:"
               + string.Join(',', run.MapGuids);
    }

    private static string GetHistoryKey(
        DungeonSessionRunSnapshot run)
    {
        return $"{run.EnteredAt.UtcTicks}:"
               + string.Join(',', run.MapGuids);
    }

    private static bool AlwaysStartsNewRun(
        DungeonSessionMapType mapType)
    {
        return mapType is
            DungeonSessionMapType.CorruptedDungeon
            or DungeonSessionMapType.HellGate
            or DungeonSessionMapType.Mists
            or DungeonSessionMapType.MistsDungeon
            or DungeonSessionMapType.AbyssalDepths;
    }

    private sealed class DungeonRun
    {
        private readonly List<DungeonSessionInterval> _intervals = [];
        private double _fame;
        private double _reSpec;
        private double _silver;
        private double _might;
        private double _favor;
        private double _brecilienStanding;
        private string _diedName = string.Empty;
        private string _killedBy = string.Empty;
        private DungeonSessionKillStatus _killStatus;
        private readonly List<DungeonSessionPointOfInterest> _events = [];
        private readonly List<DungeonSessionCheckPoint> _checkPoints = [];
        private readonly List<TrackingDungeonEvent> _lootEvents = [];
        private readonly List<DungeonSessionLootItem> _loot = [];

        public DungeonRun(
            Guid mapGuid,
            DungeonSessionMapType mapType,
            DungeonSessionMode mode,
            string mainMapIndex,
            DateTimeOffset enteredAt,
            Guid? characterGuid,
            TrackingWorldPosition sourceExitPosition,
            string worldMapDataType,
            TrackingMistsRarity mistsRarity)
        {
            MapGuids = [mapGuid];
            MapType = mapType;
            Mode = mode;
            MainMapIndex = mainMapIndex;
            EnteredAt = enteredAt;
            CharacterGuid = characterGuid;
            SourceExitPosition = sourceExitPosition;
            WorldMapDataType = worldMapDataType ?? string.Empty;
            MistsRarity = mapType == DungeonSessionMapType.Mists
                ? mistsRarity switch
                {
                    TrackingMistsRarity.Common =>
                        DungeonSessionMistsRarity.Common,
                    TrackingMistsRarity.Uncommon =>
                        DungeonSessionMistsRarity.Uncommon,
                    TrackingMistsRarity.Rare =>
                        DungeonSessionMistsRarity.Rare,
                    TrackingMistsRarity.Epic =>
                        DungeonSessionMistsRarity.Epic,
                    TrackingMistsRarity.Legendary =>
                        DungeonSessionMistsRarity.Legendary,
                    _ => DungeonSessionMistsRarity.Unknown
                }
                : DungeonSessionMistsRarity.Unknown;
            Status = DungeonSessionRunStatus.Active;
            _intervals.Add(new DungeonSessionInterval(enteredAt, null));
        }

        public DungeonRun(DungeonSessionRunSnapshot snapshot)
        {
            MapGuids = snapshot.MapGuids.ToList();
            MapType = snapshot.MapType;
            Mode = snapshot.Mode;
            MainMapIndex = snapshot.MainMapIndex ?? string.Empty;
            EnteredAt = snapshot.EnteredAt;
            SourceExitPosition = null!;
            WorldMapDataType = string.Empty;
            Status = DungeonSessionRunStatus.Done;
            Tier = snapshot.Tier;
            Level = snapshot.Level;
            IsLevelLockedFromEntrance =
                snapshot.IsLevelLockedFromEntrance;
            Faction = snapshot.Faction;
            ClusterType = snapshot.ClusterType;
            MistsRarity = snapshot.MistsRarity;
            _fame = snapshot.Values.Fame;
            _reSpec = snapshot.Values.ReSpec;
            _silver = snapshot.Values.Silver;
            _might = snapshot.Values.Might;
            _favor = snapshot.Values.Favor;
            _brecilienStanding = snapshot.BrecilienStanding;
            _diedName = snapshot.DiedName ?? string.Empty;
            _killedBy = snapshot.KilledBy ?? string.Empty;
            _killStatus = snapshot.KillStatus;
            _events.AddRange(snapshot.Events ?? []);
            _loot.AddRange(snapshot.Loot ?? []);
            _checkPoints.AddRange(snapshot.CheckPoints ?? []);
            _intervals.AddRange((snapshot.RunningIntervals ?? [])
                .Where(interval => interval.EndedAt is not null));
            if (_intervals.Count == 0)
            {
                _intervals.Add(new DungeonSessionInterval(
                    snapshot.EnteredAt,
                    snapshot.EnteredAt.AddSeconds(
                        snapshot.TotalRunTimeInSeconds)));
            }

            IsRestoredHistory = true;
        }

        public List<Guid> MapGuids { get; }
        public DungeonSessionMapType MapType { get; }
        public DungeonSessionMode Mode { get; set; }
        public string MainMapIndex { get; }
        public DateTimeOffset EnteredAt { get; }
        public Guid? CharacterGuid { get; }
        public TrackingWorldPosition SourceExitPosition { get; }
        public string WorldMapDataType { get; }
        public DungeonSessionRunStatus Status { get; set; }
        public int Tier { get; set; }
        public int Level { get; set; } = -1;
        public bool IsLevelLockedFromEntrance { get; set; }
        public DungeonSessionFaction Faction { get; set; }
        public DungeonSessionClusterType ClusterType { get; set; }
        public DungeonSessionMistsRarity MistsRarity { get; }
        public bool IsRestoredHistory { get; }
        public IReadOnlyList<TrackingDungeonEvent> MobEvents =>
            _mobEvents;
        public IReadOnlyList<DungeonSessionInterval> Intervals =>
            _intervals;

        private readonly List<TrackingDungeonEvent> _mobEvents = [];

        public void AddMob(TrackingDungeonEvent dungeonEvent)
        {
            _mobEvents.Add(dungeonEvent);
            if (_mobEvents.Count > MaxRichEvents)
            {
                _mobEvents.RemoveAt(0);
            }
        }

        public void AddPointOfInterest(
            TrackingDungeonEvent dungeonEvent)
        {
            if (dungeonEvent.ObjectId <= 0
                || string.IsNullOrWhiteSpace(dungeonEvent.UniqueName)
                || _events.Any(point =>
                    point.ObjectId == dungeonEvent.ObjectId))
            {
                return;
            }

            var uniqueName = dungeonEvent.UniqueName;
            _events.Add(new DungeonSessionPointOfInterest(
                dungeonEvent.ObjectId,
                uniqueName,
                DungeonSessionClassifier.GetPointOfInterestType(
                    uniqueName),
                DungeonSessionClassifier.GetChestRarity(uniqueName),
                DungeonSessionClassifier.GetShrineType(uniqueName),
                DungeonSessionClassifier.GetShrineBuff(uniqueName),
                DungeonSessionClassifier.IsBossChest(uniqueName),
                DungeonSessionPointOfInterestStatus.Closed,
                null));

            if (Faction == DungeonSessionFaction.Unknown)
            {
                Faction = DungeonSessionClassifier.GetFaction(uniqueName);
            }

            if (Mode == DungeonSessionMode.Unknown)
            {
                Mode =
                    DungeonSessionClassifier.GetRandomDungeonMode(
                        uniqueName);
            }
        }

        public void OpenPointOfInterest(
            long objectId,
            DateTimeOffset openedAt)
        {
            var index = _events.FindIndex(point =>
                point.ObjectId == objectId);
            if (index < 0)
            {
                return;
            }

            _events[index] = _events[index] with
            {
                Status = DungeonSessionPointOfInterestStatus.Open,
                OpenedAt = openedAt
            };
        }

        public void AddLoot(
            TrackingDungeonEvent dungeonEvent,
            ItemCatalog itemCatalog)
        {
            if (dungeonEvent.ObjectId <= 0
                || dungeonEvent.ItemIndex <= 0
                || dungeonEvent.ItemDiscoveredAt is null)
            {
                return;
            }

            _lootEvents.Add(dungeonEvent);
            if (_lootEvents.Count > MaxRichEvents)
            {
                _lootEvents.RemoveAt(0);
                ReapplyLoot(itemCatalog);
                return;
            }

            AddResolvedLoot(dungeonEvent, itemCatalog);
        }

        public void SetDeath(TrackingDungeonEvent dungeonEvent)
        {
            if (string.IsNullOrWhiteSpace(
                    dungeonEvent.LocalPlayerName))
            {
                return;
            }

            if (dungeonEvent.DiedName.Equals(
                    dungeonEvent.LocalPlayerName,
                    StringComparison.Ordinal))
            {
                _killStatus = DungeonSessionKillStatus.LocalPlayerDead;
            }
            else if (dungeonEvent.KilledBy.Equals(
                         dungeonEvent.LocalPlayerName,
                         StringComparison.Ordinal))
            {
                _killStatus = DungeonSessionKillStatus.OpponentDead;
            }

            _diedName = dungeonEvent.DiedName;
            _killedBy = dungeonEvent.KilledBy;
        }

        public void UpdateCheckPoint(
            TrackingDungeonEvent dungeonEvent)
        {
            if (dungeonEvent.ObjectId <= 0)
            {
                return;
            }

            var status = dungeonEvent.CheckPointStatus switch
            {
                TrackingDungeonCheckPointStatus.Active =>
                    DungeonSessionCheckPointStatus.Active,
                TrackingDungeonCheckPointStatus.Done =>
                    DungeonSessionCheckPointStatus.Done,
                _ => DungeonSessionCheckPointStatus.Unknown
            };
            var index = _checkPoints.FindIndex(checkPoint =>
                checkPoint.ObjectId == dungeonEvent.ObjectId);
            var checkPoint = new DungeonSessionCheckPoint(
                dungeonEvent.ObjectId,
                status);
            if (index < 0)
            {
                _checkPoints.Add(checkPoint);
            }
            else
            {
                _checkPoints[index] = checkPoint;
            }
        }

        public void AddBrecilienStanding(long standingPointsInternal)
        {
            _brecilienStanding += standingPointsInternal / 10_000d;
        }

        public void ReapplyLoot(ItemCatalog itemCatalog)
        {
            _loot.Clear();
            foreach (var dungeonEvent in _lootEvents)
            {
                AddResolvedLoot(dungeonEvent, itemCatalog);
            }
        }

        private void AddResolvedLoot(
            TrackingDungeonEvent dungeonEvent,
            ItemCatalog itemCatalog)
        {
            if (!itemCatalog.TryGet(
                    dungeonEvent.ItemIndex,
                    out var item)
                || item is null
                || item.UniqueName.Contains(
                    "SILVERBAG",
                    StringComparison.Ordinal))
            {
                return;
            }

            _loot.Add(new DungeonSessionLootItem(
                dungeonEvent.ObjectId,
                dungeonEvent.ItemIndex,
                item.UniqueName,
                dungeonEvent.Quantity,
                dungeonEvent.ItemDiscoveredAt!.Value,
                dungeonEvent.EstimatedMarketValueInternal));
        }

        public void Add(
            TrackingSessionValueKind? valueKind,
            double value)
        {
            switch (valueKind)
            {
                case TrackingSessionValueKind.Fame:
                    _fame += value;
                    return;
                case TrackingSessionValueKind.ReSpec:
                    _reSpec += value;
                    return;
                case TrackingSessionValueKind.Silver:
                    _silver += value;
                    return;
                case TrackingSessionValueKind.Might
                    when MapType != DungeonSessionMapType.Expedition:
                    _might += value;
                    return;
                case TrackingSessionValueKind.Favor
                    when MapType != DungeonSessionMapType.Expedition:
                    _favor += value;
                    return;
            }
        }

        public void StartInterval(DateTimeOffset startedAt)
        {
            EndInterval(startedAt);
            _intervals.Add(
                new DungeonSessionInterval(startedAt, null));
        }

        public void EndInterval(DateTimeOffset endedAt)
        {
            var openIndex = _intervals.FindIndex(interval =>
                interval.EndedAt is null);
            if (openIndex < 0
                || endedAt <= _intervals[openIndex].StartedAt)
            {
                return;
            }

            _intervals[openIndex] =
                _intervals[openIndex] with { EndedAt = endedAt };
        }

        public bool WasActiveAt(DateTimeOffset observedAt)
        {
            return _intervals.Any(interval =>
                observedAt >= interval.StartedAt
                && (interval.EndedAt is null
                    || observedAt <= interval.EndedAt));
        }

        public DungeonSessionRunSnapshot Snapshot(
            DateTimeOffset observedAt)
        {
            var elapsedSeconds = _intervals.Sum(interval =>
            {
                var end = interval.EndedAt
                          ?? (observedAt > interval.StartedAt
                              ? observedAt
                              : interval.StartedAt);
                return Math.Max(
                    0,
                    (int) (end - interval.StartedAt).TotalSeconds);
            });
            var loot = _loot.ToArray();
            return new DungeonSessionRunSnapshot(
                MapGuids.ToArray(),
                MapType,
                Mode,
                MainMapIndex,
                EnteredAt,
                Status,
                _intervals.ToArray(),
                elapsedSeconds,
                new DungeonSessionValues(
                    _fame,
                    _reSpec,
                    _silver,
                    _might,
                    _favor),
                Tier,
                Level,
                IsLevelLockedFromEntrance,
                Faction,
                _events.ToArray())
            {
                Loot = loot,
                TotalLootValue = loot.Sum(item =>
                    item.TotalEstimatedMarketValue),
                MostValuableLoot = loot.MaxBy(item =>
                    item.EstimatedMarketValueInternal),
                DiedName = _diedName,
                KilledBy = _killedBy,
                KillStatus = _killStatus,
                CheckPoints = _checkPoints.ToArray(),
                BrecilienStanding = _brecilienStanding,
                ClusterType = ClusterType,
                MistsRarity = MistsRarity
            };
        }
    }

    private sealed record RandomDungeonExit(
        long ObjectId,
        string SourceClusterIndex,
        TrackingWorldPosition Position,
        int Level,
        bool IsAlreadyEntered);
}
