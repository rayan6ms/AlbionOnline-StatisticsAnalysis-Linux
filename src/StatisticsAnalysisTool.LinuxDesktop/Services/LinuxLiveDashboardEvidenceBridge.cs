using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

/// <summary>
/// Live incremental evidence bridge for the Linux Desktop Dashboard host.
/// Keeps location/world/mob/price catalogs dynamic across async startup loads,
/// supplies active Random Dungeon modes, handles initial-login Open World joins
/// before the first ChangeCluster, and feeds live Loot, Combat, Mobs, and
/// main-character filtering into <see cref="DashboardSessionHost"/>.
/// </summary>
internal sealed class LinuxLiveDashboardEvidenceBridge
{
    private readonly CultureInfo _culture;
    private readonly Func<string, string> _translate;
    private Func<int, long> _resolveUnitPrice;
    private DashboardWorldCatalog _worldCatalog;
    private MobCatalog _mobCatalog;
    private string? _mainTrackingCharacterName;

    private DateTimeOffset? _captureStartedAt;
    private long _lastSessionSequence;
    private LiveDungeonState _dungeonState = new();
    private LiveCombatState _combatState = new();
    private LiveMobsState _mobsState = new();

    private readonly Dictionary<TrackingSessionEvent, int> _batchDungeonModes =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TrackingSessionEvent, (int Type, DashboardCombatParticipantsEvidence Evidence)> _batchCombatEvidence =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TrackingSessionEvent, IReadOnlyList<string>> _batchMobKills =
        new(ReferenceEqualityComparer.Instance);

    public LinuxLiveDashboardEvidenceBridge(
        DashboardWorldCatalog worldCatalog,
        MobCatalog mobCatalog,
        CultureInfo culture,
        Func<string, string> translate,
        Func<int, long>? resolveUnitPrice = null)
    {
        _worldCatalog = worldCatalog ?? new DashboardWorldCatalog([]);
        _mobCatalog = mobCatalog ?? MobCatalog.Empty;
        ArgumentNullException.ThrowIfNull(culture);
        _culture = CultureInfo.ReadOnly((CultureInfo)culture.Clone());
        _translate = translate ?? throw new ArgumentNullException(nameof(translate));
        _resolveUnitPrice = resolveUnitPrice ?? (_ => 0L);
    }

    public void UpdateCatalogs(
        DashboardWorldCatalog? worldCatalog = null,
        MobCatalog? mobCatalog = null,
        Func<int, long>? resolveUnitPrice = null)
    {
        if (worldCatalog is not null)
        {
            _worldCatalog = worldCatalog;
        }

        if (mobCatalog is not null)
        {
            _mobCatalog = mobCatalog;
        }

        if (resolveUnitPrice is not null)
        {
            _resolveUnitPrice = resolveUnitPrice;
        }
    }

    public void PrepareForSnapshot(
        TrackingPacketSnapshot snapshot,
        string? mainTrackingCharacterName)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _mainTrackingCharacterName = mainTrackingCharacterName;
        ClearBatch();

        if (snapshot.CaptureStartedAt != _captureStartedAt)
        {
            _captureStartedAt = snapshot.CaptureStartedAt;
            _lastSessionSequence = 0;
            _dungeonState = new LiveDungeonState();
            _combatState = new LiveCombatState();
            _mobsState = new LiveMobsState();
        }

        var worldCatalog = _worldCatalog;
        var mobCatalog = _mobCatalog;
        var dungeonEvents = snapshot.DashboardDungeonEvents ?? [];
        var combatEntityEvents = snapshot.DashboardCombatEntityEvents ?? [];
        var mobCacheEvents = snapshot.DashboardMobCacheEvents ?? [];
        var sessionEvents = snapshot.SessionEvents ?? [];

        var newSessionEvents = sessionEvents
            .Where(x => x is not null && x.Sequence > _lastSessionSequence)
            .OrderBy(x => x.CaptureSequence ?? 0)
            .ThenBy(x => x.Sequence)
            .ToArray();

        var newDungeonEvents = dungeonEvents
            .Where(x => x is not null && x.Sequence > _dungeonState.LastSequence)
            .OrderBy(x => x.CaptureSequence)
            .ThenBy(x => x.Sequence)
            .ToArray();

        var newCombatEntities = combatEntityEvents
            .Where(x => x is not null && x.Sequence > _combatState.LastSequence)
            .OrderBy(x => x.CaptureSequence)
            .ThenBy(x => x.Sequence)
            .ToArray();

        var newMobCacheEvents = mobCacheEvents
            .Where(x => x is not null && x.Sequence > _mobsState.LastSequence)
            .OrderBy(x => x.CaptureSequence)
            .ThenBy(x => x.Sequence)
            .ToArray();

        var dungeonIdx = 0;
        var combatIdx = 0;
        var mobIdx = 0;

        foreach (var evt in newSessionEvents)
        {
            var captureSeq = evt.CaptureSequence ?? long.MaxValue;

            while (dungeonIdx < newDungeonEvents.Length
                   && newDungeonEvents[dungeonIdx].CaptureSequence <= captureSeq)
            {
                _dungeonState.Apply(newDungeonEvents[dungeonIdx++], worldCatalog, _culture, _translate);
            }

            _batchDungeonModes[evt] = _dungeonState.CurrentMode;

            while (combatIdx < newCombatEntities.Length
                   && newCombatEntities[combatIdx].CaptureSequence <= captureSeq)
            {
                _combatState.Apply(newCombatEntities[combatIdx++]);
            }

            if (evt.DashboardCombat is not null)
            {
                var resolvedCombat = _combatState.ResolveCombatEvent(
                    evt,
                    ResolveTrackingAllowed(evt) == true,
                    _resolveUnitPrice);
                if (resolvedCombat is { } resolved)
                {
                    _batchCombatEvidence[evt] = resolved;
                }
            }

            while (mobIdx < newMobCacheEvents.Length
                   && newMobCacheEvents[mobIdx].CaptureSequence <= captureSeq)
            {
                var mobEvent = newMobCacheEvents[mobIdx++];
                var mobPlayerName = evt.Player?.CharacterName ?? snapshot.CurrentPlayer?.CharacterName;
                var mobLocalObjectId = evt.Player?.ObjectId
                    ?? _combatState.LocalObjectId
                    ?? snapshot.CurrentPlayer?.ObjectId;
                var kills = _mobsState.Apply(
                    mobEvent,
                    mobCatalog,
                    evt.DashboardLocation?.Index ?? snapshot.CurrentZone?.MapIndex,
                    mobLocalObjectId,
                    IsTrackingAllowedForPlayer(mobPlayerName));
                if (evt.DashboardMobs is not null && mobEvent.CaptureSequence == captureSeq)
                {
                    _batchMobKills[evt] = kills;
                }
            }

            if (evt.DashboardMobs is not null && !_batchMobKills.ContainsKey(evt))
            {
                _batchMobKills[evt] = [];
            }

            if (evt.Sequence > _lastSessionSequence)
            {
                _lastSessionSequence = evt.Sequence;
            }
        }

        // Advance any trailing auxiliary events beyond the latest session event.
        while (dungeonIdx < newDungeonEvents.Length)
        {
            _dungeonState.Apply(newDungeonEvents[dungeonIdx++], worldCatalog, _culture, _translate);
        }

        while (combatIdx < newCombatEntities.Length)
        {
            _combatState.Apply(newCombatEntities[combatIdx++]);
        }

        while (mobIdx < newMobCacheEvents.Length)
        {
            _mobsState.Apply(
                newMobCacheEvents[mobIdx++],
                mobCatalog,
                snapshot.CurrentZone?.MapIndex,
                _combatState.LocalObjectId ?? snapshot.CurrentPlayer?.ObjectId,
                IsTrackingAllowedForPlayer(snapshot.CurrentPlayer?.CharacterName));
        }
    }

    public void ClearBatch()
    {
        _batchDungeonModes.Clear();
        _batchCombatEvidence.Clear();
        _batchMobKills.Clear();
    }

    public bool? ResolveTrackingAllowed(TrackingSessionEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return IsTrackingAllowedForPlayer(evt.Player?.CharacterName);
    }

    public DashboardLocationEvidence? ResolveLocation(TrackingSessionEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var catalog = _worldCatalog;
        var location = value.DashboardLocation;
        if (location?.JoinedMapIndexes is null || location.JoinedMapIndexes.Count > 256
            || location.ClusterModeSource?.Parents is null)
        {
            return null;
        }

        var strictProvider = new DashboardLocationEvidenceProvider(
            catalog,
            _culture,
            _translate,
            ResolveActiveDungeonMode);
        var strict = strictProvider.Resolve(value);
        if (strict is not null)
        {
            return strict;
        }

        // Live-session fallback:
        // On initial login from character select (into a city or open-world zone), Albion
        // sends OperationCodes.Join without a preceding OperationCodes.ChangeCluster.
        // Windows WPF's ClusterInfo initializes MapType to Unknown (0), so values are
        // recorded immediately rather than being dropped until the first zone change.
        if ((!location.HasChangeCluster || location.LostEarlierJoinContext)
            && location.JoinedMapIndexes.Count > 0)
        {
            var map = 0;
            foreach (var index in location.JoinedMapIndexes)
            {
                var next = (int)catalog.MapType(index, _culture);
                if (next != 0)
                {
                    map = next;
                }
            }

            var priorJoin = location.ClusterModeSource;
            var clusterSource = ResolveJoinSource(catalog, priorJoin);
            var cluster = DashboardWorldRules.ClusterMode(
                catalog.WorldType(priorJoin.Index)
                ?? catalog.WorldType(clusterSource)
                ?? string.Empty,
                _culture);
            if (map != 1)
            {
                return new DashboardLocationEvidence(map, cluster);
            }

            var active = ResolveActiveDungeonMode(value) ?? 0;
            if (active is 1 or 2 or 3)
            {
                return new DashboardLocationEvidence(map, cluster, active);
            }

            var source = location.SourceFromJoin
                ? clusterSource
                : ResolveChangeSource(catalog, location.ChangeClusterMapIndex);
            var detected = DashboardWorldRules.DungeonMode(
                source,
                location.Index,
                catalog.Find(location.Index)?.UniqueName,
                catalog.UniqueNameOrDefault(location.Index, _culture, _translate)
                ?? location.InstanceName
                ?? string.Empty);
            return new DashboardLocationEvidence(map, cluster, active, detected);
        }

        return null;
    }

    public DashboardLootAreaEvidence? ResolveLootArea(
        TrackingSessionEvent value,
        DashboardStatisticContext context)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(context);
        var catalog = _worldCatalog;
        var provider = new DashboardLocationEvidenceProvider(
            catalog,
            _culture,
            _translate,
            ResolveActiveDungeonMode);
        var strict = provider.ResolveLootArea(value, context);
        if (strict is not null)
        {
            return strict;
        }

        var location = value.DashboardLocation;
        if (location is null || location.SourceFromJoin && location.ClusterModeSource?.Parents is null)
        {
            return null;
        }

        var source = location.SourceFromJoin
            ? ResolveJoinSource(catalog, location.ClusterModeSource)
            : ResolveChangeSource(catalog, location.ChangeClusterMapIndex);
        var index = DashboardLootRules.AreaIndex(context.MapType, context.DungeonMode, location.Index, source);
        return new DashboardLootAreaEvidence(
            index,
            string.IsNullOrWhiteSpace(index) ? 0 : catalog.ClusterType(index),
            location.EnteredAtUtc?.UtcDateTime ?? value.ReceivedAtUtc?.UtcDateTime);
    }

    public long? ResolveFallbackLootUnitPrice(
        TrackingSessionEvent value,
        TrackingDashboardLootCandidate candidate)
    {
        return Math.Max(0L, _resolveUnitPrice(candidate.ItemIndex));
    }

    public int? ResolveTrackedChestRarity(
        TrackingSessionEvent value,
        TrackingDashboardLootCandidate candidate)
    {
        // Explicit 0 permits DashboardLootRules.Rarity to fall back to
        // RegisteredRarity and chest UniqueName instead of treating chest proof as missing.
        return 0;
    }

    public DashboardCombatParticipantsEvidence? ResolveCombatParticipants(
        TrackingSessionEvent value,
        int resultType)
    {
        if (_batchCombatEvidence.TryGetValue(value, out var resolved)
            && resolved.Type == resultType)
        {
            return resolved.Evidence;
        }

        // Fallback if participant entity history rotated out of window: still record the
        // combat kill/death event with empty equipment snapshots instead of dropping it.
        var raw = value.DashboardCombat;
        if (raw is null)
        {
            return null;
        }

        var localName = value.Player?.CharacterName ?? string.Empty;
        var killerName = resultType is 18 or 21 ? localName : raw.KillerName ?? string.Empty;
        var victimName = resultType is 18 or 21 ? raw.VictimName ?? string.Empty : localName;
        return new DashboardCombatParticipantsEvidence(
            DashboardCombatEntries.Snapshot(killerName, [], _ => 0L),
            DashboardCombatEntries.Snapshot(victimName, [], _ => 0L));
    }

    public IReadOnlyList<string>? ResolveMobKills(TrackingSessionEvent value)
    {
        if (_batchMobKills.TryGetValue(value, out var kills))
        {
            return kills;
        }

        return [];
    }

    private int? ResolveActiveDungeonMode(TrackingSessionEvent value)
    {
        return _batchDungeonModes.TryGetValue(value, out var mode)
            ? mode
            : _dungeonState.CurrentMode;
    }

    private bool IsTrackingAllowedForPlayer(string? playerName)
    {
        return CharacterTrackingRules.IsAllowedByMainCharacter(
            playerName,
            _mainTrackingCharacterName);
    }

    private string? ResolveJoinSource(
        DashboardWorldCatalog catalog,
        TrackingDashboardClusterSource join)
    {
        var source = JoinClusterResolver.ResolveSourceClusterIndex(
            join.Parents.Primary,
            join.Parents.Secondary,
            catalog.MapType(join.JoinMapIndex, _culture) == GatheringMapType.StaticDungeon);
        return string.IsNullOrWhiteSpace(source) ? join.Index : source;
    }

    private string? ResolveChangeSource(DashboardWorldCatalog catalog, string? raw)
    {
        if (raw?.Contains('@') != true)
        {
            return null;
        }

        var parts = raw.Split('@', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return null;
        }

        return catalog.MapType(raw, _culture) == GatheringMapType.Hideout ? parts[1] : null;
    }

    private sealed class LiveDungeonState
    {
        private const int MaximumRuns = 256;
        private const int MaximumExits = 256;
        private readonly List<Run> _runs = [];
        private readonly List<TrackingDashboardDungeonEvent> _exits = [];
        private Guid? _currentGuid;
        private Guid? _lastGuid;
        private int? _selectedExitId;

        public long LastSequence { get; private set; }

        public int CurrentMode
        {
            get
            {
                if (_currentGuid is not { } current)
                {
                    return 0;
                }

                return _runs.FirstOrDefault(x => x.Active && x.Guids.Contains(current))?.Mode ?? 0;
            }
        }

        public void Apply(
            TrackingDashboardDungeonEvent value,
            DashboardWorldCatalog catalog,
            CultureInfo culture,
            Func<string, string> translate)
        {
            if (value.Sequence <= LastSequence)
            {
                return;
            }

            LastSequence = value.Sequence;
            if (value.Location is null)
            {
                return;
            }

            switch (value.Kind)
            {
                case TrackingDashboardDungeonEventKind.ExitDiscovered:
                    if (value.ObjectId > 0
                        && value.Location.Index is not null
                        && _exits.All(x => x.ObjectId != value.ObjectId))
                    {
                        if (_exits.Count >= MaximumExits)
                        {
                            _exits.RemoveAt(0);
                        }

                        _exits.Add(value);
                    }

                    break;

                case TrackingDashboardDungeonEventKind.ExitSelected:
                    _selectedExitId = _exits.Any(x => x.ObjectId == value.ObjectId)
                        ? value.ObjectId
                        : null;
                    break;

                case TrackingDashboardDungeonEventKind.Join:
                    ApplyJoin(value, catalog, culture, translate);
                    break;

                case TrackingDashboardDungeonEventKind.PointOfInterest:
                    var run = Find(_currentGuid);
                    if (run is null
                        || value.UniqueName is null
                        || (value.IsLootChest && CurrentMode == 9))
                    {
                        break;
                    }

                    if (run.Pois.Add(value.ObjectId) && run.Mode == 0)
                    {
                        var detected = DashboardWorldRules.DungeonMode(value.UniqueName);
                        if (detected != 0)
                        {
                            run.Mode = detected;
                        }
                    }

                    break;
            }
        }

        private void ApplyJoin(
            TrackingDashboardDungeonEvent value,
            DashboardWorldCatalog catalog,
            CultureInfo culture,
            Func<string, string> translate)
        {
            if (value.JoinParents is null)
            {
                return;
            }

            var type = (int)catalog.MapType(value.JoinMapIndex, culture);
            var guid = type == 12 ? Guid.NewGuid() : TryParseMapGuid(value.JoinMapIndex, catalog, culture);
            _currentGuid = guid;

            if (guid is not null && type is 1 or 2 or 3 or 6 or 8 or 9 or 10 or 11 or 12)
            {
                var isolated = type is 2 or 3 or 8 or 9 or 11 or 12;
                var last = Find(_lastGuid);
                if (!isolated && last?.MapType == type && Find(guid) is null)
                {
                    last.Guids.Add(guid.Value);
                }
                else if (isolated || Find(_currentGuid) is null)
                {
                    CompleteActiveRuns();
                    var rawSource = JoinClusterResolver.ResolveSourceClusterIndex(
                        value.JoinParents.Primary,
                        value.JoinParents.Secondary,
                        type == 12);
                    var source = string.IsNullOrWhiteSpace(rawSource) ? value.Location.Index : rawSource;
                    var mode = type == 1
                        ? DashboardWorldRules.DungeonMode(
                            source,
                            source,
                            value.Location.Index,
                            catalog.Find(value.Location.Index)?.UniqueName,
                            catalog.UniqueNameOrDefault(value.Location.Index, culture, translate)
                            ?? value.Location.InstanceName
                            ?? string.Empty)
                        : type switch
                        {
                            2 => 4,
                            3 => 5,
                            6 => 6,
                            8 => 7,
                            9 => 8,
                            10 => 9,
                            11 => 10,
                            12 => 11,
                            _ => 0
                        };

                    var run = new Run(type, mode, guid.Value);
                    if (type is 1 or 8 or 11 && !string.IsNullOrWhiteSpace(rawSource))
                    {
                        var exit = FindEntrance(rawSource, value.Position, type);
                        if (type == 1 && exit is not null)
                        {
                            var entranceMode = DashboardWorldRules.RandomDungeonExitMode(exit.UniqueName);
                            if (entranceMode != 0)
                            {
                                run.Mode = entranceMode;
                            }
                        }
                    }

                    ClearExits();
                    _runs.Insert(0, run);
                    while (_runs.Count > MaximumRuns)
                    {
                        _runs.RemoveAt(_runs.Count - 1);
                    }
                }
                else if (Find(_currentGuid) is { Active: false } existing)
                {
                    existing.Active = true;
                }
            }
            else if (Find(_lastGuid) is not null)
            {
                ClearExits();
                CompleteActiveRuns();
            }

            _lastGuid = guid;
        }

        private TrackingDashboardDungeonEvent? FindEntrance(
            string source,
            TrackingWorldPosition? position,
            int type)
        {
            bool Compatible(TrackingDashboardDungeonEvent exit)
            {
                var mists = exit.UniqueName?.StartsWith("MISTS_", StringComparison.Ordinal) == true;
                var dragon = DashboardWorldRules.IsDragonAreaExit(exit.UniqueName)
                             || DashboardWorldRules.IsDragonAreaExit(exit.DungeonType);
                return type switch
                {
                    8 => mists,
                    11 => dragon,
                    1 => !mists && !dragon,
                    _ => false
                };
            }

            var selected = _exits.FirstOrDefault(x =>
                x.ObjectId == _selectedExitId
                && x.Location.Index == source
                && Compatible(x));
            if (selected is not null)
            {
                return selected;
            }

            if (position is null)
            {
                return null;
            }

            float closest = 25;
            TrackingDashboardDungeonEvent? result = null;
            foreach (var exit in _exits)
            {
                if (exit.Location.Index != source || exit.Position is not { } target || !Compatible(exit))
                {
                    continue;
                }

                var dx = position.X - target.X;
                var dy = position.Y - target.Y;
                var distance = dx * dx + dy * dy;
                if (distance > closest)
                {
                    continue;
                }

                closest = distance;
                result = exit;
            }

            return result;
        }

        private static Guid? TryParseMapGuid(
            string? index,
            DashboardWorldCatalog catalog,
            CultureInfo culture)
        {
            if (index is null)
            {
                return null;
            }

            var parts = index.Split('@', StringSplitOptions.RemoveEmptyEntries);
            var special = Array.FindIndex(parts, x => x is "ISLAND" or "HIDEOUT");
            var slot = index.Contains("ISLAND", StringComparison.Ordinal) && special >= 0
                ? special + 1
                : index.Contains("HIDEOUT", StringComparison.Ordinal) && special >= 0
                    ? special + 2
                    : 1;
            if (special < 0
                && (parts.Length < 2
                    || !index.Contains('@')
                    || (int)catalog.MapType(parts[0], culture) is not (1 or 2 or 3 or 6 or 8 or 9 or 10 or 11)))
            {
                return null;
            }

            return parts.Length > slot && Guid.TryParse(parts[slot], out var guid)
                ? guid
                : null;
        }

        private Run? Find(Guid? guid) => guid is null
            ? null
            : _runs.FirstOrDefault(x => x.Guids.Contains(guid.Value));

        private void CompleteActiveRuns()
        {
            foreach (var run in _runs)
            {
                run.Active = false;
            }
        }

        private void ClearExits()
        {
            _exits.Clear();
            _selectedExitId = null;
        }

        private sealed class Run(int mapType, int mode, Guid initialGuid)
        {
            public int MapType { get; } = mapType;
            public int Mode { get; set; } = mode;
            public bool Active { get; set; } = true;
            public List<Guid> Guids { get; } = [initialGuid];
            public HashSet<int> Pois { get; } = [];
        }
    }

    private sealed class LiveCombatState
    {
        private const int MaximumEntities = 4096;
        private readonly Dictionary<Guid, Entity> _entities = [];
        private readonly Dictionary<long, Guid> _index = [];
        private readonly Dictionary<Guid, IReadOnlyList<int>> _remembered = [];
        private readonly Dictionary<long, (IReadOnlyList<int> Slots, DateTimeOffset At)> _provisional = [];
        private IReadOnlyList<DashboardPendingCombatKill> _pendingKills = [];

        public long LastSequence { get; private set; }
        public long? LocalObjectId { get; private set; }
        public Guid? LocalGuid { get; private set; }
        public string? LocalName { get; private set; }

        public void Apply(TrackingDashboardCombatEntityEvent input)
        {
            if (input.Sequence <= LastSequence)
            {
                return;
            }

            LastSequence = input.Sequence;
            if (input.HasIncompleteEvidence)
            {
                return;
            }

            var at = input.ReceivedAtUtc ?? DateTimeOffset.UtcNow;
            switch (input.Kind)
            {
                case TrackingDashboardCombatEntityEventKind.Join:
                    LocalObjectId = input.ObjectId;
                    LocalGuid = input.CharacterGuid;
                    LocalName = input.Name;
                    if (input.InteractGuid.HasValue && input.ObjectId.HasValue)
                    {
                        var guid = input.CharacterGuid ?? Guid.Empty;
                        UpsertEntity(guid, input.ObjectId, input.Name, local: true, slots: null, at);
                    }

                    break;

                case TrackingDashboardCombatEntityEventKind.NewCharacter:
                    if (input.CharacterGuid.HasValue
                        && input.ObjectId.HasValue
                        && input.EquipmentSlots is { Count: 10 })
                    {
                        UpsertEntity(
                            input.CharacterGuid.Value,
                            input.ObjectId,
                            input.Name,
                            local: false,
                            slots: Array.AsReadOnly(input.EquipmentSlots.ToArray()),
                            at);
                    }

                    break;

                case TrackingDashboardCombatEntityEventKind.EquipmentChanged:
                    if (input.ObjectId.HasValue && input.EquipmentSlots is { Count: 10 })
                    {
                        var slots = Array.AsReadOnly(input.EquipmentSlots.ToArray());
                        var entity = Find(input.ObjectId.Value);
                        if (entity is not null)
                        {
                            entity.Slots = slots;
                            Remember(entity);
                        }
                        else
                        {
                            if (_provisional.Count >= MaximumEntities)
                            {
                                _provisional.Clear();
                            }

                            _provisional[input.ObjectId.Value] = (slots, at);
                        }
                    }

                    break;

                case TrackingDashboardCombatEntityEventKind.UnsupportedMutation:
                    if (input.SourceOperationCode == (int)OperationCodes.ChangeCluster)
                    {
                        foreach (var entity in _entities.Values.Where(x => !x.Local))
                        {
                            RemoveIndex(entity);
                            entity.Id = null;
                        }
                    }

                    break;
            }
        }

        public (int Type, DashboardCombatParticipantsEvidence Evidence)? ResolveCombatEvent(
            TrackingSessionEvent value,
            bool allowed,
            Func<int, long> resolveUnitPrice)
        {
            var raw = value.DashboardCombat;
            if (raw is null || value.ReceivedAtUtc is null)
            {
                return null;
            }

            var now = value.ReceivedAtUtc.Value.UtcDateTime;
            var localId = LocalObjectId ?? value.Player?.ObjectId;
            var localName = LocalName ?? value.Player?.CharacterName;

            if (raw.EventCode == (int)EventCodes.KilledPlayer)
            {
                if (!allowed
                    || !localId.HasValue
                    || localId != raw.KillerObjectId
                    || string.IsNullOrWhiteSpace(raw.VictimName))
                {
                    return null;
                }

                var proof = FreezeParticipants(
                    localName,
                    GetLocalEquipment(),
                    raw.VictimName,
                    GetEquipment(raw.VictimObjectId),
                    resolveUnitPrice);
                _pendingKills = DashboardCombatEntries.Track(
                    _pendingKills,
                    new DashboardPendingCombatKill(
                        raw.VictimObjectId,
                        raw.VictimName,
                        proof.Killer,
                        proof.Victim,
                        now));
                return null;
            }

            if (raw.EventCode != (int)EventCodes.Died && raw.EventCode != (int)EventCodes.KnockedDown)
            {
                return null;
            }

            var take = DashboardCombatEntries.Take(_pendingKills, raw.VictimObjectId, raw.VictimName, now);
            _pendingKills = take.Remaining;

            var type = DashboardCombatRules.ResultType(
                raw.VictimObjectId,
                raw.VictimName,
                raw.KillerObjectId,
                raw.KillerName,
                raw.IsLethal,
                localId,
                localName);
            if (type < 0)
            {
                return null;
            }

            DashboardCombatParticipantsEvidence evidence;
            if (type is 18 or 21)
            {
                evidence = take.Taken is { } candidate
                    ? new DashboardCombatParticipantsEvidence(candidate.Killer, candidate.Victim)
                    : FreezeParticipants(
                        localName,
                        GetLocalEquipment(),
                        raw.VictimName,
                        GetEquipment(raw.VictimObjectId),
                        resolveUnitPrice);
            }
            else
            {
                evidence = FreezeParticipants(
                    raw.KillerName,
                    raw.KillerObjectId > 0
                        ? GetEquipment(raw.KillerObjectId)
                        : GetEquipment(raw.KillerName),
                    localName,
                    GetLocalEquipment(),
                    resolveUnitPrice);
            }

            return (type, evidence);
        }

        private static DashboardCombatParticipantsEvidence FreezeParticipants(
            string? killer,
            IReadOnlyList<int> killerIds,
            string? victim,
            IReadOnlyList<int> victimIds,
            Func<int, long> resolveUnitPrice)
        {
            long Average(int id) => Math.Max(0L, resolveUnitPrice(id));
            return new DashboardCombatParticipantsEvidence(
                DashboardCombatEntries.Snapshot(killer, killerIds, Average),
                DashboardCombatEntries.Snapshot(victim, victimIds, Average));
        }

        private void UpsertEntity(
            Guid guid,
            long? id,
            string? name,
            bool local,
            IReadOnlyList<int>? slots,
            DateTimeOffset at)
        {
            if (!_entities.ContainsKey(guid) && _entities.Count >= MaximumEntities)
            {
                var removable = _entities.Values.Where(x => !x.Local && x.Id is null).Take(512).ToArray();
                foreach (var oldItem in removable)
                {
                    _entities.Remove(oldItem.Guid);
                }

                if (_entities.Count >= MaximumEntities)
                {
                    foreach (var oldItem in _entities.Values.Where(x => !x.Local).Take(512).ToArray())
                    {
                        RemoveIndex(oldItem);
                        _entities.Remove(oldItem.Guid);
                    }
                }
            }

            var incomingId = id;
            if (_entities.Remove(guid, out var old))
            {
                RemoveIndex(old);
                id ??= old.Id;
                slots ??= old.Slots;
                if (name == "PA" && old.Name is not null)
                {
                    name = old.Name;
                }
            }
            else if (local)
            {
                foreach (var stale in _entities.Values.Where(x => x.Local && x.Guid != guid).ToArray())
                {
                    RemoveIndex(stale);
                    _entities.Remove(stale.Guid);
                }
            }

            if (incomingId.HasValue && _provisional.TryGetValue(incomingId.Value, out var provisional))
            {
                slots = provisional.Slots;
                _provisional.Remove(incomingId.Value);
            }

            var next = new Entity(guid, id, name, local, slots);
            Remember(next);
            _entities[guid] = next;
            if (id.HasValue)
            {
                _index[id.Value] = guid;
            }
        }

        private void RemoveIndex(Entity entity)
        {
            if (entity.Id.HasValue && _index.GetValueOrDefault(entity.Id.Value) == entity.Guid)
            {
                _index.Remove(entity.Id.Value);
            }
        }

        private void Remember(Entity entity)
        {
            if (entity.Guid != Guid.Empty && entity.Slots?.Any(x => x > 0) == true)
            {
                if (_remembered.Count >= MaximumEntities && !_remembered.ContainsKey(entity.Guid))
                {
                    _remembered.Clear();
                }

                _remembered[entity.Guid] = entity.Slots;
            }
        }

        private Entity? Find(long id) =>
            _index.TryGetValue(id, out var guid)
            && _entities.TryGetValue(guid, out var entity)
            && entity.Id == id
                ? entity
                : null;

        private IReadOnlyList<int> GetEquipment(long id) => GetEquipment(Find(id));

        private IReadOnlyList<int> GetEquipment(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return [];
            }

            var match = _entities.Values.FirstOrDefault(x =>
                string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            return GetEquipment(match);
        }

        private IReadOnlyList<int> GetLocalEquipment()
        {
            var local = _entities.Values.FirstOrDefault(x => x.Local);
            if (local is not null)
            {
                return GetEquipment(local);
            }

            return LocalGuid.HasValue ? _remembered.GetValueOrDefault(LocalGuid.Value) ?? [] : [];
        }

        private IReadOnlyList<int> GetEquipment(Entity? entity)
        {
            if (entity is null)
            {
                return [];
            }

            if (entity.Slots?.Any(x => x > 0) == true)
            {
                Remember(entity);
                return entity.Slots;
            }

            return _remembered.GetValueOrDefault(entity.Guid) ?? [];
        }

        private sealed class Entity(Guid guid, long? id, string? name, bool local, IReadOnlyList<int>? slots)
        {
            public Guid Guid { get; } = guid;
            public long? Id { get; set; } = id;
            public string? Name { get; } = name;
            public bool Local { get; } = local;
            public IReadOnlyList<int>? Slots { get; set; } = slots;
        }
    }

    private sealed class LiveMobsState
    {
        private DashboardMobCache _cache = new();
        private readonly DashboardMobKillTracker _killTracker = new();

        public long LastSequence { get; private set; }

        public IReadOnlyList<string> Apply(
            TrackingDashboardMobCacheEvent input,
            MobCatalog mobCatalog,
            string? clusterKey,
            long? localObjectId,
            bool allowed)
        {
            if (input.Sequence <= LastSequence)
            {
                return [];
            }

            LastSequence = input.Sequence;
            if (input.HasIncompleteEvidence)
            {
                return [];
            }

            var nowUtc = (input.ReceivedAtUtc ?? DateTimeOffset.UtcNow).UtcDateTime;
            var cluster = clusterKey ?? string.Empty;
            var kills = new List<string>();

            try
            {
                if (input.OperationCode.HasValue)
                {
                    if (input.OperationCode == (int)OperationCodes.ChangeCluster)
                    {
                        _cache.ChangeCluster();
                    }

                    return [];
                }

                if (input.EventCode == (int)EventCodes.Leave)
                {
                    if (input.ObjectId is { } leaveId)
                    {
                        _cache.Leave(leaveId, () => nowUtc, _ => nowUtc);
                    }

                    return [];
                }

                if (input.EventCode == (int)EventCodes.NewMob)
                {
                    if (input.ObjectId is { } id
                        && input.Batch?.Observations is { Count: 1 } obs
                        && obs[0] is { } mob)
                    {
                        var resolvedName = mobCatalog.GetByInGameIndexOrDefault(mob.MobIndex)?.UniqueName
                            ?? mobCatalog.GetByHitPointsMaxOrDefault(mob.HitPointsMax)?.UniqueName
                            ?? "UNKNOWN_MOB";
                        _cache.Discover(
                            id,
                            mob.MobIndex,
                            input.DiscoveryHealth,
                            mob.HitPointsMax,
                            resolvedName,
                            cluster,
                            nowUtc);
                        var known = _cache.Lookup(id, _ => nowUtc);
                        var killed = _killTracker.Discover(
                            id,
                            new DashboardKnownMob(known is not null, known?.MobDataUniqueName),
                            allowed,
                            nowUtc);
                        if (!string.IsNullOrWhiteSpace(killed))
                        {
                            kills.Add(killed);
                        }
                    }

                    return kills;
                }

                if (input.EventCode is (int)EventCodes.HealthUpdate or (int)EventCodes.HealthUpdates
                    && input.Batch?.Observations is { Count: > 0 } observations)
                {
                    foreach (var row in observations)
                    {
                        if (row?.ObjectId is not { } id || !double.IsFinite(row.HealthChange))
                        {
                            continue;
                        }

                        var mob = _cache.Lookup(id, _ => nowUtc);
                        var isLocalCauser = localObjectId.HasValue && localObjectId.Value == row.CauserId;
                        _killTracker.TrackDamage(id, isLocalCauser, row.HealthChange, allowed);
                        if (row.HealthChange < 0 && !row.HasNewHealthValue)
                        {
                            var killed = _killTracker.TryKill(
                                id,
                                new DashboardKnownMob(mob is not null, mob?.MobDataUniqueName),
                                row.HealthChange,
                                hasNewHealthValue: false,
                                allowed,
                                nowUtc);
                            if (!string.IsNullOrWhiteSpace(killed))
                            {
                                kills.Add(killed);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (string.Equals(
                ex.GetType().Name,
                "DashboardMobCacheProofMissingException",
                StringComparison.Ordinal))
            {
                // Bounded cache exceeded capacity during a very long stay in one cluster;
                // reset cache cleanly so subsequent kills continue tracking.
                _cache = new DashboardMobCache();
            }

            return kills;
        }
    }
}
