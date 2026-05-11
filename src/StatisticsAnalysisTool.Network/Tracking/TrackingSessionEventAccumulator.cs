namespace StatisticsAnalysisTool.Network.Tracking;

internal sealed class TrackingSessionEventAccumulator(int maximumRetainedEvents = 65_536)
{
    private static readonly TimeSpan Retention = TimeSpan.FromHours(1);
    private readonly Queue<TrackingSessionEvent> _events = new();
    private TrackingZoneIdentity _currentZone;
    private TrackingZoneTransition _latestZoneTransition;
    private Guid? _characterGuid;
    private AlbionServerLocation _server;
    private TrackingPlayerIdentity _player;
    private string _pendingWorldMapDataType = string.Empty;
    private string _pendingInstanceName = string.Empty;
    private TrackingMistsRarity _pendingMistsRarity;
    private long _sequence;

    public TrackingZoneIdentity CurrentZone => _currentZone;
    public long LatestSequence => _sequence;
    public TrackingZoneTransition LatestZoneTransition => _latestZoneTransition;

    public void Add(
        IEnumerable<TrackingObservation> observations,
        DateTimeOffset observedAt,
        TrackingSessionSummary mapBaseline = null,
        long? captureSequence = null,
        DateTimeOffset? receivedAt = null,
        Func<TrackingDashboardLocation> dashboardLocation = null,
        long? afterDungeonEventSequence = null)
    {
        foreach (var observation in observations)
        {
            if (IsClusterMetadata(observation))
            {
                _pendingWorldMapDataType =
                    GetString(observation, "world_map_data_type")
                    ?? string.Empty;
                _pendingInstanceName =
                    GetString(observation, "instance_name")
                    ?? string.Empty;
                _pendingMistsRarity =
                    GetMistsRarity(observation);
                continue;
            }

            if (!TryMap(observation, out var kind, out var valueKind, out var value, out var zone))
            {
                continue;
            }

            var sessionEvent = new TrackingSessionEvent(
                ++_sequence,
                observedAt,
                kind,
                valueKind,
                value)
            {
                CaptureSequence = captureSequence,
                Zone = kind == TrackingSessionEventKind.MapChanged ? zone : _currentZone,
                ReceivedAtUtc = receivedAt,
                CityFaction = ResolveFaction(observation, valueKind),
                DashboardLocation = dashboardLocation?.Invoke(),
                AfterDungeonEventSequence = afterDungeonEventSequence,
                Player = _player,
                CharacterGuid = _characterGuid,
                Server = _server
            };
            _events.Enqueue(sessionEvent);

            if (kind == TrackingSessionEventKind.MapChanged)
            {
                _currentZone = zone ?? _currentZone;
                _latestZoneTransition = new TrackingZoneTransition(
                    sessionEvent.Sequence,
                    observedAt,
                    zone,
                    mapBaseline)
                {
                    Player = _player
                };
                _pendingWorldMapDataType = string.Empty;
                _pendingInstanceName = string.Empty;
                _pendingMistsRarity = TrackingMistsRarity.Unknown;
            }
        }

        Purge(observedAt);
    }

    public IReadOnlyList<TrackingSessionEvent> Snapshot(DateTimeOffset observedAt)
    {
        Purge(observedAt);
        return _events.ToArray();
    }

    public void AddEconomy(TrackingDashboardEconomyBatch batch, DateTimeOffset observedAt, DateTimeOffset? receivedAt,
        long captureSequence, TrackingDashboardLocation location, long dungeonSequence)
    {
        if (batch is null) return;
        _events.Enqueue(new(++_sequence, observedAt, TrackingSessionEventKind.ValueGained)
        {
            DashboardEconomy = batch with { Entries = Array.AsReadOnly(batch.Entries.ToArray()) },
            ReceivedAtUtc = receivedAt, CaptureSequence = captureSequence, CityFaction = 0,
            DashboardLocation = location, AfterDungeonEventSequence = dungeonSequence,
            Player = _player, CharacterGuid = _characterGuid, Server = _server, Zone = _currentZone
        });
        Purge(observedAt);
    }

    public void SetCurrentPlayer(TrackingPlayerIdentity player, Guid? characterGuid, AlbionServerLocation server)
    {
        _player = player;
        _characterGuid = characterGuid;
        _server = server;
    }

    public void AddLoot(TrackingDashboardLootBatch batch, DateTimeOffset observedAt, DateTimeOffset? receivedAt,
        long captureSequence, TrackingDashboardLocation location, long dungeonSequence)
    {
        if (batch is null) return;
        _events.Enqueue(new(++_sequence, observedAt, TrackingSessionEventKind.ValueGained)
        {
            DashboardLoot = batch with { Candidates = Array.AsReadOnly(batch.Candidates.ToArray()) },
            ReceivedAtUtc = receivedAt, CaptureSequence = captureSequence, CityFaction = 0,
            DashboardLocation = location, AfterDungeonEventSequence = dungeonSequence,
            Player = _player, CharacterGuid = _characterGuid, Server = _server, Zone = _currentZone
        });
        Purge(observedAt);
    }

    public void AddCombat(TrackingDashboardCombat raw, DateTimeOffset observedAt, DateTimeOffset? receivedAt,
        long captureSequence, TrackingDashboardLocation location, long dungeonSequence)
    {
        if (raw is null) return;
        _events.Enqueue(new(++_sequence, observedAt, TrackingSessionEventKind.ValueGained)
        {
            DashboardCombat = raw, ReceivedAtUtc = receivedAt, CaptureSequence = captureSequence,
            CityFaction = 0, DashboardLocation = location, AfterDungeonEventSequence = dungeonSequence,
            Player = _player, CharacterGuid = _characterGuid, Server = _server, Zone = _currentZone
        });
        Purge(observedAt);
    }

    private static int? ResolveFaction(TrackingObservation observation, TrackingSessionValueKind? kind)
    {
        if (kind is not (TrackingSessionValueKind.FactionFame or TrackingSessionValueKind.FactionPoints)) return 0;
        if (observation.Properties?.GetValueOrDefault("city_faction") is not { } source) return null;
        var raw = TrackingPacketValueConverter.ToInt(source);
        return kind == TrackingSessionValueKind.FactionFame
            ? TrackingFactionMapping.Standing(raw) : TrackingFactionMapping.Currency(raw);
    }

    public void AddMobs(TrackingDashboardMobsBatch raw, DateTimeOffset observedAt, DateTimeOffset? receivedAt,
        long captureSequence, TrackingDashboardLocation location, long dungeonSequence)
    {
        if (raw is null) return;
        _events.Enqueue(new(++_sequence, observedAt, TrackingSessionEventKind.ValueGained)
        {
            DashboardMobs = raw, ReceivedAtUtc = receivedAt, CaptureSequence = captureSequence,
            CityFaction = 0, DashboardLocation = location, AfterDungeonEventSequence = dungeonSequence,
            Player = _player, CharacterGuid = _characterGuid, Server = _server, Zone = _currentZone
        });
        Purge(observedAt);
    }

    private void Purge(DateTimeOffset observedAt)
    {
        var cutoff = observedAt - Retention;
        while (_events.Count > 0 && (_events.Count > maximumRetainedEvents || _events.Peek().ObservedAt < cutoff))
        {
            _events.Dequeue();
        }
    }

    private bool TryMap(
        TrackingObservation observation,
        out TrackingSessionEventKind kind,
        out TrackingSessionValueKind? valueKind,
        out double value,
        out TrackingZoneIdentity zone)
    {
        kind = TrackingSessionEventKind.ValueGained;
        valueKind = null;
        value = observation.Value ?? 0;
        zone = null;

        if (observation.Kind == TrackingObservationKind.Cluster
            && observation.Name == "join_response")
        {
            kind = TrackingSessionEventKind.MapChanged;
            zone = ExtractZone(observation);
            return true;
        }

        valueKind = (observation.Kind, observation.Name) switch
        {
            (TrackingObservationKind.Fame, "fame_gained") => TrackingSessionValueKind.Fame,
            (TrackingObservationKind.Silver, "silver_gained") => TrackingSessionValueKind.Silver,
            (TrackingObservationKind.Progression, "respec_gained") => TrackingSessionValueKind.ReSpec,
            (TrackingObservationKind.Progression, "might_gained") => TrackingSessionValueKind.Might,
            (TrackingObservationKind.Progression, "favor_gained") => TrackingSessionValueKind.Favor,
            (TrackingObservationKind.Progression, "respec_silver_paid") => TrackingSessionValueKind.PaidSilverForReSpec,
            (TrackingObservationKind.Progression, "faction_fame_gained") => TrackingSessionValueKind.FactionFame,
            (TrackingObservationKind.Progression, "faction_points_gained") => TrackingSessionValueKind.FactionPoints,
            _ => null
        };
        return valueKind is not null;
    }

    private TrackingZoneIdentity ExtractZone(TrackingObservation observation)
    {
        var mapIndex = GetRawString(observation, "map_index");
        var sourceClusterIndex = GetRawString(observation, "source_cluster_index");
        return string.IsNullOrWhiteSpace(mapIndex) && string.IsNullOrWhiteSpace(sourceClusterIndex)
            ? null
            : new TrackingZoneIdentity(mapIndex, sourceClusterIndex)
            {
                JoinParentClusters = observation.Properties.GetValueOrDefault(
                    "join_parent_clusters") as TrackingJoinParentClusters,
                HomeClusterIndex = GetRawString(observation, "home_cluster_index") ?? string.Empty,
                InstanceName = _pendingInstanceName,
                SourceExitPosition = GetWorldPosition(
                    observation,
                    "source_exit_position"),
                WorldMapDataType = _pendingWorldMapDataType,
                MistsRarity = _pendingMistsRarity
            };
    }

    private static bool IsClusterMetadata(
        TrackingObservation observation)
    {
        return observation.Kind == TrackingObservationKind.Cluster
               && observation.Name == "cluster_response"
               && observation.Properties?.ContainsKey(
                   "world_map_data_type") == true;
    }

    private static TrackingMistsRarity GetMistsRarity(
        TrackingObservation observation)
    {
        if (observation.Properties is null
            || !observation.Properties.TryGetValue(
                "mists_rarity",
                out var value))
        {
            return TrackingMistsRarity.Unknown;
        }

        if (value is TrackingMistsRarity rarity)
        {
            return rarity;
        }

        try
        {
            var number = Convert.ToInt32(value);
            return Enum.IsDefined(typeof(TrackingMistsRarity), number)
                ? (TrackingMistsRarity) number
                : TrackingMistsRarity.Unknown;
        }
        catch (Exception)
        {
            return TrackingMistsRarity.Unknown;
        }
    }

    private static string GetString(TrackingObservation observation, string name)
    {
        return observation.Properties is not null
               && observation.Properties.TryGetValue(name, out var value)
            ? value?.ToString()?.Trim()
            : null;
    }

    private static string GetRawString(TrackingObservation observation, string name)
        => observation.Properties?.GetValueOrDefault(name)?.ToString();

    private static TrackingWorldPosition GetWorldPosition(
        TrackingObservation observation,
        string name)
    {
        if (observation.Properties is null
            || !observation.Properties.TryGetValue(name, out var value))
        {
            return null;
        }

        try
        {
            return value switch
            {
                TrackingWorldPosition position => position,
                float[] { Length: >= 2 } values =>
                    new TrackingWorldPosition(values[0], values[1]),
                double[] { Length: >= 2 } values =>
                    new TrackingWorldPosition(
                        (float) values[0],
                        (float) values[1]),
                object[] { Length: >= 2 } values =>
                    new TrackingWorldPosition(
                        Convert.ToSingle(values[0]),
                        Convert.ToSingle(values[1])),
                _ => null
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

}
