using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DamageMeterContributionType
{
    Damage,
    Heal
}

public sealed record DamageMeterSpellSnapshot(
    int SpellIndex,
    DamageMeterContributionType Type,
    long Value,
    long Ticks)
{
    public int ItemIndex { get; init; }
    public string UniqueName { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
}

public sealed record DamageMeterPlayerSnapshot(
    Guid CharacterGuid,
    string Name,
    long Damage,
    long Heal,
    long Overheal,
    long TakenDamage,
    DateTimeOffset? CombatStart,
    TimeSpan CombatTime,
    IReadOnlyList<DamageMeterCombatInterval> CombatIntervals,
    IReadOnlyList<DamageMeterSpellSnapshot> Spells)
{
    public TrackingCombatEquipment? Equipment { get; init; }
    public int LastContributionWeaponItemIndex { get; init; }
}

public sealed record DamageMeterCombatInterval(
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime);

public sealed record DamageMeterAutomaticSnapshot(
    DateTimeOffset Timestamp,
    TrackingZoneIdentity? Location,
    IReadOnlyList<DamageMeterPlayerSnapshot> Players)
{
    public DamageMeterTopStatisticsSnapshot TopStatistics { get; init; } =
        DamageMeterTopStatisticsSnapshot.Empty;
    public DamageMeterYourStatsSnapshot YourStats { get; init; } =
        DamageMeterYourStatsSnapshot.Empty;
}

public sealed record DamageMeterSessionSnapshot(
    IReadOnlyList<DamageMeterPlayerSnapshot> Players,
    long? LatestSequence,
    long? LatestLifecycleSequence,
    TrackingZoneIdentity? CurrentZone,
    IReadOnlyList<DamageMeterAutomaticSnapshot> AutomaticSnapshots,
    bool HasSequenceGap)
{
    public DamageMeterTopStatisticsSnapshot TopStatistics { get; init; } =
        DamageMeterTopStatisticsSnapshot.Empty;
    public DamageMeterYourStatsSnapshot YourStats { get; init; } =
        DamageMeterYourStatsSnapshot.Empty;

    public static DamageMeterSessionSnapshot Empty { get; } =
        new([], null, null, null, [], false);
}

public sealed class DamageMeterSessionService
{
    private const int YourStatsTopCount = 3;
    private const double MaximumDps = 9999;
    private const int TopStatisticsCount = 5;
    private static readonly TimeSpan ThreeSecondBurstWindow =
        TimeSpan.FromSeconds(3);
    private static readonly TimeSpan FiveSecondBurstWindow =
        TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TenSecondBurstWindow =
        TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ImplicitFightTimeout =
        TimeSpan.FromSeconds(10);
    private readonly object _sync = new();
    private readonly DamageMeterMetadataResolver _metadataResolver;
    private readonly Dictionary<Guid, PlayerState> _players = [];
    private readonly Dictionary<Guid, double> _lastPlayerHealth = [];
    private readonly Dictionary<long, YourStatsObjectState>
        _yourStatsByObjectId = [];
    private readonly Dictionary<long, FightSummaryState>
        _fightSummariesByObjectId = [];
    private readonly HashSet<long> _partyPlayersInCombat = [];
    private readonly List<DamageMeterAutomaticSnapshot> _automaticSnapshots =
        [];
    private DateTimeOffset? _captureStartedAt;
    private long? _latestSequence;
    private long? _latestLifecycleSequence;
    private TrackingZoneIdentity? _currentZone;
    private bool _hasSequenceGap;
    private bool _combatModeWasCombatOver;
    private Guid? _recoverySynchronizationId;
    private Guid? _localPlayerGuid;
    private long? _localPlayerObjectId;
    private string _localPlayerName = string.Empty;
    private DateTimeOffset _snapshotTime;
    private ActiveFightState? _activeFight;
    private long _stateRevision;

    public DamageMeterSessionService(
        DamageMeterMetadataResolver? metadataResolver = null)
    {
        _metadataResolver =
            metadataResolver ?? new DamageMeterMetadataResolver();
    }

    public DamageMeterSessionSnapshot Current { get; private set; } =
        DamageMeterSessionSnapshot.Empty;

    internal bool HasSequenceGap
    {
        get
        {
            lock (_sync)
            {
                return _hasSequenceGap;
            }
        }
    }

    public bool IsTrackingActive { get; set; } = true;
    public bool OnlyDamageToPlayersCounts { get; set; }
    public bool IsDamageMeterResetByMapChangeActive { get; set; }
    public bool IsDamageMeterResetBeforeCombatActive { get; set; }
    public bool IsSnapshotAfterMapChangeActive { get; set; }

    public DamageMeterSessionSnapshot Apply(TrackingPacketSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_sync)
        {
            ApplyCoreLocked(snapshot);
            return UpdateCurrent();
        }
    }

    internal void ApplyForRecovery(TrackingPacketSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_sync)
        {
            ApplyCoreLocked(snapshot);
        }
    }

    private void ApplyCoreLocked(TrackingPacketSnapshot snapshot)
    {
            if (_captureStartedAt is { } previousCapture
                && snapshot.CaptureStartedAt is { } currentCapture
                && previousCapture != currentCapture)
            {
                ClearSessionValues();
                _latestSequence = null;
                _latestLifecycleSequence = null;
                _hasSequenceGap = false;
                _combatModeWasCombatOver = false;
                ClearLocalPlayer();
            }

            _captureStartedAt = snapshot.CaptureStartedAt ?? _captureStartedAt;
            var hasNewHealth = snapshot.LatestCombatHealthEventSequence is { } latestH
                && latestH > (_latestSequence ?? 0);
            var hasNewLifecycle = snapshot.LatestCombatLifecycleEventSequence is { } latestL
                && latestL > (_latestLifecycleSequence ?? 0);
            if (hasNewHealth || hasNewLifecycle)
            {
                var healthEvents = hasNewHealth
                    ? (snapshot.CombatHealthEvents ?? [])
                        .Where(x => x.Sequence > (_latestSequence ?? 0))
                        .OrderBy(x => x.Sequence)
                        .ToArray()
                    : [];
                var healthIndex = 0;
                if (hasNewLifecycle)
                {
                    foreach (var lifecycleEvent in
                             (snapshot.CombatLifecycleEvents ?? [])
                             .Where(x =>
                                 x.Sequence > (_latestLifecycleSequence ?? 0))
                             .OrderBy(x => x.Sequence))
                    {
                        while (healthIndex < healthEvents.Length
                               && healthEvents[healthIndex].Sequence
                               <= lifecycleEvent.AfterCombatHealthEventSequence)
                        {
                            ApplySequenced(healthEvents[healthIndex++]);
                        }

                        if (lifecycleEvent.AfterCombatHealthEventSequence
                            > (_latestSequence ?? 0))
                        {
                            _hasSequenceGap = true;
                            _latestSequence =
                                lifecycleEvent.AfterCombatHealthEventSequence;
                        }

                        ApplyLifecycleSequenced(lifecycleEvent);
                    }
                }

                while (healthIndex < healthEvents.Length)
                {
                    ApplySequenced(healthEvents[healthIndex++]);
                }

                if (snapshot.LatestCombatHealthEventSequence is { } latest
                    && latest > (_latestSequence ?? 0))
                {
                    _hasSequenceGap = true;
                    _latestSequence = latest;
                }

                if (snapshot.LatestCombatLifecycleEventSequence is
                        { } latestLifecycle
                    && latestLifecycle > (_latestLifecycleSequence ?? 0))
                {
                    _hasSequenceGap = true;
                    _latestLifecycleSequence = latestLifecycle;
                }
            }

            if (_hasSequenceGap)
            {
                TryImportRecoveryCheckpoint(
                    snapshot.DamageMeterRecoveryCheckpoint);
            }

            ObserveLocalPlayer(snapshot.CurrentPlayer);
            AdvanceSnapshotTime(snapshot.CreatedAt);
    }

    public DamageMeterSessionSnapshot Record(
        TrackingCombatHealthEvent combatEvent)
    {
        ArgumentNullException.ThrowIfNull(combatEvent);

        lock (_sync)
        {
            ApplySequenced(combatEvent);
            return UpdateCurrent();
        }
    }

    internal void RecordForRecovery(
        TrackingCombatHealthEvent combatEvent)
    {
        ArgumentNullException.ThrowIfNull(combatEvent);

        lock (_sync)
        {
            ApplySequenced(combatEvent);
        }
    }

    public DamageMeterSessionSnapshot Record(
        TrackingCombatLifecycleEvent lifecycleEvent)
    {
        ArgumentNullException.ThrowIfNull(lifecycleEvent);

        lock (_sync)
        {
            ApplyLifecycleSequenced(lifecycleEvent);
            return UpdateCurrent();
        }
    }

    internal void RecordForRecovery(
        TrackingCombatLifecycleEvent lifecycleEvent)
    {
        ArgumentNullException.ThrowIfNull(lifecycleEvent);

        lock (_sync)
        {
            ApplyLifecycleSequenced(lifecycleEvent);
        }
    }

    public DamageMeterSessionSnapshot SetLocalPlayer(
        Guid characterGuid,
        long objectId,
        string name)
    {
        if (characterGuid == Guid.Empty)
        {
            throw new ArgumentException(
                "The local player GUID cannot be empty.",
                nameof(characterGuid));
        }

        if (objectId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(objectId),
                "The local player object ID must be positive.");
        }

        lock (_sync)
        {
            _localPlayerGuid = characterGuid;
            _localPlayerObjectId = objectId;
            _localPlayerName = name ?? string.Empty;
            return UpdateCurrent();
        }
    }

    public DamageMeterSessionSnapshot Reset()
    {
        lock (_sync)
        {
            ClearSessionValues();
            _hasSequenceGap = false;
            _stateRevision++;
            return UpdateCurrent();
        }
    }

    internal void ResetForRecovery()
    {
        lock (_sync)
        {
            ClearSessionValues();
            _hasSequenceGap = false;
            _stateRevision++;
        }
    }

    public void SetRecoverySynchronization(Guid synchronizationId)
    {
        if (synchronizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "The Damage Meter recovery synchronization ID cannot be empty.",
                nameof(synchronizationId));
        }

        lock (_sync)
        {
            _recoverySynchronizationId = synchronizationId;
        }
    }

    public TrackingDamageMeterRecoveryCheckpoint ExportRecoveryCheckpoint(
        Guid synchronizationId)
    {
        if (synchronizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "The Damage Meter recovery synchronization ID cannot be empty.",
                nameof(synchronizationId));
        }

        lock (_sync)
        {
            if (_recoverySynchronizationId != synchronizationId)
            {
                throw new InvalidOperationException(
                    "Damage Meter recovery is not synchronized with this ID.");
            }

            return new TrackingDamageMeterRecoveryCheckpoint(
                synchronizationId,
                _stateRevision,
                CreatePolicy(),
                _latestSequence,
                _latestLifecycleSequence,
                _currentZone,
                _combatModeWasCombatOver,
                _players.Values
                    .OrderBy(x => x.CharacterGuid)
                    .Select(x => x.ToRecovery())
                    .ToArray(),
                _lastPlayerHealth
                    .OrderBy(x => x.Key)
                    .Select(x => new TrackingDamageMeterRecoveryHealth(
                        x.Key,
                        x.Value))
                    .ToArray(),
                _automaticSnapshots
                    .Select(ToRecovery)
                    .ToArray())
            {
                LocalPlayerGuid = _localPlayerGuid,
                LocalPlayerObjectId = _localPlayerObjectId,
                LocalPlayerName = _localPlayerName,
                SnapshotTime = _snapshotTime,
                YourStatsObjects = _yourStatsByObjectId.Values
                    .OrderBy(x => x.ObjectId)
                    .Select(x => x.ToRecovery())
                    .ToArray(),
                FightSummaries = _fightSummariesByObjectId.Values
                    .OrderBy(x => x.ObjectId)
                    .Select(x => x.ToRecovery())
                    .ToArray(),
                ActiveFight = _activeFight?.ToRecovery(),
                PartyPlayersInCombat =
                    _partyPlayersInCombat.Order().ToArray()
            };
        }
    }

    private void ApplySequenced(TrackingCombatHealthEvent combatEvent)
    {
        if (combatEvent.Sequence <= 0
            || combatEvent.Sequence <= (_latestSequence ?? 0))
        {
            return;
        }

        if (combatEvent.Sequence > (_latestSequence ?? 0) + 1)
        {
            _hasSequenceGap = true;
        }

        _latestSequence = combatEvent.Sequence;
        _stateRevision++;
        AdvanceSnapshotTime(combatEvent.OccurredAt);
        ObserveLocalPlayer(combatEvent.Affected);
        ObserveLocalPlayer(combatEvent.Causer);
        if (!IsTrackingActive)
        {
            return;
        }

        ApplyContribution(combatEvent);
    }

    private void ApplyLifecycleSequenced(
        TrackingCombatLifecycleEvent lifecycleEvent)
    {
        if (lifecycleEvent.Sequence <= 0
            || lifecycleEvent.Sequence <= (_latestLifecycleSequence ?? 0))
        {
            return;
        }

        if (lifecycleEvent.Sequence
            > (_latestLifecycleSequence ?? 0) + 1)
        {
            _hasSequenceGap = true;
        }

        _latestLifecycleSequence = lifecycleEvent.Sequence;
        _stateRevision++;
        AdvanceSnapshotTime(lifecycleEvent.OccurredAt);
        switch (lifecycleEvent.Kind)
        {
            case TrackingCombatLifecycleEventKind.CombatStateChanged:
                ApplyCombatState(lifecycleEvent);
                break;
            case TrackingCombatLifecycleEventKind.ZoneChanged:
                ApplyZoneChange(lifecycleEvent);
                break;
            case TrackingCombatLifecycleEventKind.EquipmentChanged:
                ApplyEquipmentChange(lifecycleEvent);
                break;
        }
    }

    private void ApplyEquipmentChange(
        TrackingCombatLifecycleEvent lifecycleEvent)
    {
        if (lifecycleEvent.Participant is not
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } characterGuid
            }
            || lifecycleEvent.Equipment is null)
        {
            return;
        }

        GetOrAdd(characterGuid, lifecycleEvent.Participant.Name)
            .SetEquipment(lifecycleEvent.Equipment, _metadataResolver);
        ObserveLocalPlayer(lifecycleEvent.Participant);
    }

    public static TimeSpan GetEffectiveCombatTime(
        DamageMeterPlayerSnapshot player,
        DateTimeOffset currentTime)
    {
        ArgumentNullException.ThrowIfNull(player);
        var total = player.CombatTime;
        foreach (var interval in player.CombatIntervals ?? [])
        {
            var end = interval.EndTime ?? currentTime;
            if (end > interval.StartTime)
            {
                total += end - interval.StartTime;
            }
        }

        return total;
    }

    public static double CalculateRate(
        long value,
        DamageMeterPlayerSnapshot player,
        DateTimeOffset currentTime)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (value <= 0)
        {
            return 0;
        }

        var combatTime = GetEffectiveCombatTime(player, currentTime);
        if (combatTime.Ticks <= 1 && player.CombatStart is { } combatStart)
        {
            var fallbackSeconds = (currentTime - combatStart).TotalSeconds;
            if (fallbackSeconds <= 0)
            {
                return MaximumDps;
            }

            return Math.Min(value / fallbackSeconds, MaximumDps);
        }

        return combatTime.TotalSeconds > 0
            ? Math.Min(value / combatTime.TotalSeconds, MaximumDps)
            : 0;
    }

    private void ApplyCombatState(
        TrackingCombatLifecycleEvent lifecycleEvent)
    {
        if (lifecycleEvent.Participant is not
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } characterGuid
            })
        {
            return;
        }

        var isInCombat = lifecycleEvent.InActiveCombat
                         || lifecycleEvent.InPassiveCombat;

        // Match current Windows CombatController callback order:
        // ResetDamageMeterBeforeCombatStart -> AddCombatTime -> SetLastCombatMode.
        if (_combatModeWasCombatOver
            && isInCombat
            && IsDamageMeterResetBeforeCombatActive)
        {
            ClearSessionValues();
            _combatModeWasCombatOver = false;
        }

        var player = GetOrAdd(
            characterGuid,
            lifecycleEvent.Participant.Name);
        ObserveLocalPlayer(lifecycleEvent.Participant);
        player.UpdateCombatTime(isInCombat, lifecycleEvent.OccurredAt);

        TrackCombatState(
            lifecycleEvent.Participant.ObjectId,
            isInCombat,
            lifecycleEvent.OccurredAt);

        if (!isInCombat && _partyPlayersInCombat.Count == 0)
        {
            _combatModeWasCombatOver = true;
        }
    }

    private void ApplyZoneChange(
        TrackingCombatLifecycleEvent lifecycleEvent)
    {
        foreach (var player in _players.Values)
        {
            player.CloseActiveCombatInterval(lifecycleEvent.OccurredAt);
        }

        EndActiveFight(lifecycleEvent.OccurredAt);
        _partyPlayersInCombat.Clear();
        if (IsSnapshotAfterMapChangeActive)
        {
            var players = CreatePlayerSnapshots();
            if (players.Any(x => x.Damage > 0 || x.Heal > 0))
            {
                _automaticSnapshots.Add(new DamageMeterAutomaticSnapshot(
                    lifecycleEvent.OccurredAt,
                    _currentZone,
                    players)
                {
                    TopStatistics = CreateTopStatistics(),
                    YourStats = CreateYourStats()
                });
                const int maxAutomaticSnapshots = 64;
                if (_automaticSnapshots.Count > maxAutomaticSnapshots)
                {
                    _automaticSnapshots.RemoveRange(0, _automaticSnapshots.Count - maxAutomaticSnapshots);
                }
            }
        }

        _currentZone = lifecycleEvent.Zone;
        ObserveLocalPlayer(lifecycleEvent.Participant);
        if (IsDamageMeterResetByMapChangeActive)
        {
            ClearSessionValues();
        }
    }

    private void ApplyContribution(TrackingCombatHealthEvent combatEvent)
    {
        var isDamage = combatEvent.HealthChange <= 0;
        if (isDamage
            && combatEvent.Affected.ObjectId == combatEvent.Causer.ObjectId)
        {
            return;
        }

        if (OnlyDamageToPlayersCounts
            && combatEvent.Affected.Type
            != TrackingCombatParticipantType.Player)
        {
            return;
        }

        if (combatEvent.Causer is
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } causerGuid
            })
        {
            var causer = GetOrAdd(
                causerGuid,
                combatEvent.Causer.Name);
            if (isDamage)
            {
                var damage = RoundPositive(-combatEvent.HealthChange);
                if (damage > 0)
                {
                    causer.RecordContributionWeapon();
                    causer.Damage += damage;
                    causer.CombatStart ??= combatEvent.OccurredAt;
                    causer.RecordDamage(
                        combatEvent.Affected.ObjectId,
                        damage,
                        combatEvent.NewHealthValue,
                        combatEvent.OccurredAt);
                    RecordFightContribution(
                        DamageMeterFightContributionType.Damage,
                        combatEvent.Causer,
                        combatEvent.Affected,
                        damage,
                        combatEvent.CausingSpellIndex,
                        combatEvent.OccurredAt);
                    causer.AddSpell(
                        combatEvent.CausingSpellIndex,
                        DamageMeterContributionType.Damage,
                        damage,
                        _metadataResolver);
                }
            }
            else
            {
                var heal = RoundPositive(combatEvent.HealthChange);
                if (heal > 0)
                {
                    causer.RecordContributionWeapon();
                    if (IsMaxHealthReached(combatEvent))
                    {
                        causer.Overheal += heal;
                        causer.CombatStart ??= combatEvent.OccurredAt;
                    }
                    else
                    {
                        causer.Heal += heal;
                        causer.BiggestHeal =
                            Math.Max(causer.BiggestHeal, heal);
                        RecordFightContribution(
                            DamageMeterFightContributionType.Heal,
                            combatEvent.Causer,
                            combatEvent.Affected,
                            heal,
                            combatEvent.CausingSpellIndex,
                            combatEvent.OccurredAt);
                        causer.CombatStart ??= combatEvent.OccurredAt;
                        causer.AddSpell(
                            combatEvent.CausingSpellIndex,
                            DamageMeterContributionType.Heal,
                            heal,
                            _metadataResolver);
                    }
                }
            }
        }

        if (isDamage
            && combatEvent.Affected.Type == TrackingCombatParticipantType.Player
            && combatEvent.Affected.CharacterGuid is { } damagedPlayerGuid
            && damagedPlayerGuid != Guid.Empty
            && combatEvent.NewHealthValue is { } damagedNewHealth)
        {
            _lastPlayerHealth[damagedPlayerGuid] = damagedNewHealth;
        }

        if (!isDamage
            || combatEvent.Affected is not
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } affectedGuid
            })
        {
            return;
        }

        var takenDamage = RoundPositive(-combatEvent.HealthChange);
        if (takenDamage > 0)
        {
            GetOrAdd(affectedGuid, combatEvent.Affected.Name)
                .TakenDamage += takenDamage;
            RecordFightContribution(
                DamageMeterFightContributionType.TakenDamage,
                combatEvent.Causer,
                combatEvent.Affected,
                takenDamage,
                combatEvent.CausingSpellIndex,
                combatEvent.OccurredAt);
        }
    }

    private bool IsMaxHealthReached(
        TrackingCombatHealthEvent combatEvent)
    {
        if (combatEvent.Affected.CharacterGuid is not { } affectedGuid
            || combatEvent.NewHealthValue is not { } newHealth)
        {
            return false;
        }

        if (_lastPlayerHealth.TryGetValue(affectedGuid, out var previousHealth)
            && previousHealth.CompareTo(newHealth) == 0)
        {
            return true;
        }

        _lastPlayerHealth[affectedGuid] = newHealth;
        return false;
    }

    private PlayerState GetOrAdd(Guid characterGuid, string name)
    {
        if (!_players.TryGetValue(characterGuid, out var player))
        {
            player = new PlayerState(characterGuid, name);
            _players.Add(characterGuid, player);
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            player.Name = name;
        }

        return player;
    }

    private DamageMeterSessionSnapshot UpdateCurrent()
    {
        Current = new DamageMeterSessionSnapshot(
            CreatePlayerSnapshots(),
            _latestSequence,
            _latestLifecycleSequence,
            _currentZone,
            _automaticSnapshots.ToArray(),
            _hasSequenceGap)
        {
            TopStatistics = CreateTopStatistics(),
            YourStats = CreateYourStats()
        };
        return Current;
    }

    private IReadOnlyList<DamageMeterPlayerSnapshot> CreatePlayerSnapshots()
    {
        return _players.Values
            .Where(x => x.Damage > 0
                        || x.Heal > 0
                        || x.Overheal > 0
                        || x.TakenDamage > 0)
            .Select(x => x.ToSnapshot(_metadataResolver))
            .OrderByDescending(x => x.Damage)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private DamageMeterTopStatisticsSnapshot CreateTopStatistics()
    {
        var activePlayers = _players.Values
            .Where(x => x.Damage > 0
                        || x.Heal > 0
                        || x.Overheal > 0
                        || x.TakenDamage > 0)
            .ToArray();
        if (activePlayers.Length == 0)
        {
            return DamageMeterTopStatisticsSnapshot.Empty;
        }

        return new DamageMeterTopStatisticsSnapshot(
            CreateTopEntries(activePlayers, x => x.BiggestHit),
            CreateTopEntries(
                activePlayers.Where(x => x.Heal > 0),
                x => x.BiggestHeal),
            CreateTopEntries(
                activePlayers,
                x => x.LastHitTargetObjectIds.Count),
            CreateTopEntries(activePlayers, x => x.Overheal),
            CreateTopEntries(activePlayers, x => x.TakenDamage),
            CreateTopEntries(
                activePlayers,
                x => x.HighestBurstDamageFiveSeconds),
            CreateTopEntries(
                activePlayers,
                x => x.HighestBurstDamageTenSeconds),
            CreateTopEntries(
                activePlayers,
                x => x.AttackedTargetObjectIds.Count));
    }

    private static IReadOnlyList<DamageMeterTopStatisticsEntry>
        CreateTopEntries(
            IEnumerable<PlayerState> players,
            Func<PlayerState, long> valueSelector)
    {
        var rank = 1;
        return players
            .Select(x => new DamageMeterTopStatisticsEntry(
                0,
                x.Name,
                valueSelector(x)))
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.PlayerName)
            .Take(TopStatisticsCount)
            .Select(x => x with
            {
                Rank = rank++
            })
            .ToArray();
    }

    private DamageMeterYourStatsSnapshot CreateYourStats()
    {
        if (_localPlayerGuid is not { } localGuid
            || _localPlayerObjectId is not { } localObjectId)
        {
            return DamageMeterYourStatsSnapshot.Empty;
        }

        _players.TryGetValue(localGuid, out var player);
        _yourStatsByObjectId.TryGetValue(
            localObjectId,
            out var objectStats);
        _fightSummariesByObjectId.TryGetValue(
            localObjectId,
            out var fightSummary);
        var combatTime = player?.GetEffectiveCombatTime(_snapshotTime) ?? TimeSpan.Zero;
        var totalHealing = (player?.Heal ?? 0) + (player?.Overheal ?? 0);
        var fightCount = fightSummary?.FightCount ?? 0;
        var positiveDurationCount =
            fightSummary?.PositiveDurationCount ?? 0;
        var totalPositiveDurationTicks =
            fightSummary?.TotalPositiveDurationTicks ?? 0;
        if (_activeFight?.PlayerObjectIds.Contains(localObjectId) == true)
        {
            fightCount++;
            var activeDuration =
                _activeFight.LastEventTime - _activeFight.StartTime;
            if (activeDuration > TimeSpan.Zero)
            {
                positiveDurationCount++;
                totalPositiveDurationTicks += activeDuration.Ticks;
            }
        }

        return new DamageMeterYourStatsSnapshot(
            true,
            player?.Damage ?? 0,
            CalculateDps(player),
            (objectStats?.PeakDamageThreeSeconds ?? 0)
            / ThreeSecondBurstWindow.TotalSeconds,
            (objectStats?.PeakDamageFiveSeconds ?? 0)
            / FiveSecondBurstWindow.TotalSeconds,
            (objectStats?.PeakDamageTenSeconds ?? 0)
            / TenSecondBurstWindow.TotalSeconds,
            objectStats?.BiggestHit ?? 0,
            objectStats?.PveDamage ?? 0,
            objectStats?.PvpDamage ?? 0,
            totalHealing,
            player?.Heal ?? 0,
            totalHealing > 0
                ? (player?.Overheal ?? 0) / (double) totalHealing * 100
                : 0,
            CreateHealingTargetEntries(objectStats),
            player?.TakenDamage ?? 0,
            combatTime.TotalSeconds > 0
                ? (player?.TakenDamage ?? 0) / combatTime.TotalSeconds
                : 0,
            CreateTakenDamageEntries(objectStats),
            combatTime,
            fightCount,
            positiveDurationCount > 0
                ? TimeSpan.FromTicks(
                    totalPositiveDurationTicks / positiveDurationCount)
                : TimeSpan.Zero);
    }

    private double CalculateDps(PlayerState? player)
    {
        if (player is null)
        {
            return 0;
        }

        var effectiveCombatTime = player.GetEffectiveCombatTime(_snapshotTime);
        if (effectiveCombatTime.Ticks <= 1
            && player.CombatStart is { } combatStart)
        {
            var seconds = (_snapshotTime - combatStart).TotalSeconds;
            if (seconds <= 0)
            {
                return player.Damage > 0 ? MaximumDps : 0;
            }

            return Math.Min(player.Damage / seconds, MaximumDps);
        }

        return effectiveCombatTime.TotalSeconds > 0
            ? Math.Min(
                player.Damage / effectiveCombatTime.TotalSeconds,
                MaximumDps)
            : 0;
    }

    private IReadOnlyList<DamageMeterYourStatsTopEntry>
        CreateHealingTargetEntries(YourStatsObjectState? state)
    {
        var rank = 1;
        var targets = state is null
            ? Enumerable.Empty<HealingTargetState>()
            : state.HealingTargets.Values;
        return targets
            .Select(x => new DamageMeterYourStatsTopEntry(
                0,
                _metadataResolver.ResolveParticipant(x.Participant),
                x.Value)
            {
                ObjectId = x.Participant.ObjectId,
                ParticipantType = x.Participant.Type,
                MobIndex = x.Participant.MobIndex
            })
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Name)
            .Take(YourStatsTopCount)
            .Select(x => x with
            {
                Rank = rank++
            })
            .ToArray();
    }

    private IReadOnlyList<DamageMeterYourStatsTopEntry>
        CreateTakenDamageEntries(YourStatsObjectState? state)
    {
        var rank = 1;
        return (state?.TakenDamageBySpell ?? [])
            .Select(x => new DamageMeterYourStatsTopEntry(
                0,
                _metadataResolver.ResolveSpell(x.Key),
                x.Value)
            {
                SpellIndex = x.Key
            })
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Name)
            .Take(YourStatsTopCount)
            .Select(x => x with
            {
                Rank = rank++
            })
            .ToArray();
    }

    private void RecordFightContribution(
        DamageMeterFightContributionType type,
        TrackingCombatParticipant source,
        TrackingCombatParticipant target,
        long value,
        int spellIndex,
        DateTimeOffset occurredAt)
    {
        EnsureActiveFight(isImplicit: true, occurredAt);
        AddFightParticipant(source);
        AddFightParticipant(target);
        _activeFight!.LastEventTime = occurredAt;

        switch (type)
        {
            case DamageMeterFightContributionType.Damage:
                GetOrAddYourStats(source.ObjectId).RecordDamage(
                    value,
                    target.Type == TrackingCombatParticipantType.Player
                    && target.ObjectId != source.ObjectId,
                    occurredAt);
                break;
            case DamageMeterFightContributionType.Heal:
                GetOrAddYourStats(source.ObjectId).RecordHeal(target, value);
                break;
            case DamageMeterFightContributionType.TakenDamage:
                GetOrAddYourStats(target.ObjectId)
                    .RecordTakenDamage(spellIndex, value);
                break;
        }
    }

    private void TrackCombatState(
        long playerObjectId,
        bool isInCombat,
        DateTimeOffset occurredAt)
    {
        if (playerObjectId <= 0)
        {
            return;
        }

        if (isInCombat)
        {
            _partyPlayersInCombat.Add(playerObjectId);
            EnsureActiveFight(isImplicit: false, occurredAt);
            _activeFight!.PlayerObjectIds.Add(playerObjectId);
            return;
        }

        _partyPlayersInCombat.Remove(playerObjectId);
        if (_partyPlayersInCombat.Count == 0)
        {
            EndActiveFight(occurredAt);
        }
    }

    private void EnsureActiveFight(
        bool isImplicit,
        DateTimeOffset occurredAt)
    {
        if (_activeFight is not null)
        {
            if (_activeFight.IsImplicit
                && occurredAt - _activeFight.LastEventTime
                > ImplicitFightTimeout)
            {
                EndActiveFight(occurredAt);
            }
            else
            {
                if (!isImplicit)
                {
                    _activeFight.IsImplicit = false;
                }

                return;
            }
        }

        _activeFight = new ActiveFightState(
            occurredAt,
            occurredAt,
            isImplicit);
    }

    private void EndActiveFight(DateTimeOffset occurredAt)
    {
        if (_activeFight is null)
        {
            return;
        }

        var duration = occurredAt - _activeFight.StartTime;
        foreach (var objectId in _activeFight.PlayerObjectIds)
        {
            var summary = GetOrAddFightSummary(objectId);
            summary.FightCount++;
            if (duration > TimeSpan.Zero)
            {
                summary.PositiveDurationCount++;
                summary.TotalPositiveDurationTicks += duration.Ticks;
            }
        }

        _activeFight = null;
    }

    private void AddFightParticipant(TrackingCombatParticipant participant)
    {
        if (participant.Type == TrackingCombatParticipantType.Player
            && participant.ObjectId > 0)
        {
            _activeFight!.PlayerObjectIds.Add(participant.ObjectId);
        }
    }

    private YourStatsObjectState GetOrAddYourStats(long objectId)
    {
        if (!_yourStatsByObjectId.TryGetValue(objectId, out var state))
        {
            state = new YourStatsObjectState(objectId);
            _yourStatsByObjectId.Add(objectId, state);
        }

        return state;
    }

    private FightSummaryState GetOrAddFightSummary(long objectId)
    {
        if (!_fightSummariesByObjectId.TryGetValue(objectId, out var state))
        {
            state = new FightSummaryState(objectId);
            _fightSummariesByObjectId.Add(objectId, state);
        }

        return state;
    }

    private void ObserveLocalPlayer(TrackingPlayerIdentity? player)
    {
        if (player is null)
        {
            return;
        }

        if (player.CharacterGuid is { } characterGuid)
        {
            _localPlayerGuid = characterGuid;
        }

        if (player.ObjectId is > 0)
        {
            _localPlayerObjectId = player.ObjectId;
        }

        if (!string.IsNullOrWhiteSpace(player.CharacterName))
        {
            _localPlayerName = player.CharacterName;
        }
    }

    private void ObserveLocalPlayer(TrackingCombatParticipant? participant)
    {
        if (participant is not
            {
                IsLocalPlayer: true,
                CharacterGuid: { } characterGuid,
                ObjectId: > 0
            })
        {
            return;
        }

        _localPlayerGuid = characterGuid;
        _localPlayerObjectId = participant.ObjectId;
        if (!string.IsNullOrWhiteSpace(participant.Name))
        {
            _localPlayerName = participant.Name;
        }
    }

    private void ClearSessionValues()
    {
        _players.Clear();
        _lastPlayerHealth.Clear();
        _yourStatsByObjectId.Clear();
        _fightSummariesByObjectId.Clear();
        _partyPlayersInCombat.Clear();
        _activeFight = null;
    }

    private void ClearLocalPlayer()
    {
        _localPlayerGuid = null;
        _localPlayerObjectId = null;
        _localPlayerName = string.Empty;
    }

    private void AdvanceSnapshotTime(DateTimeOffset timestamp)
    {
        if (timestamp > _snapshotTime)
        {
            _snapshotTime = timestamp;
        }
    }

    private TrackingDamageMeterPolicy CreatePolicy()
    {
        return new TrackingDamageMeterPolicy(
            IsTrackingActive,
            OnlyDamageToPlayersCounts,
            IsDamageMeterResetByMapChangeActive,
            IsDamageMeterResetBeforeCombatActive,
            IsSnapshotAfterMapChangeActive);
    }

    private bool TryImportRecoveryCheckpoint(
        TrackingDamageMeterRecoveryCheckpoint? checkpoint)
    {
        if (checkpoint is null
            || _recoverySynchronizationId is not { } synchronizationId
            || checkpoint.SynchronizationId != synchronizationId
            || checkpoint.Policy != CreatePolicy()
            || (checkpoint.LatestHealthSequence ?? 0)
            < (_latestSequence ?? 0)
            || (checkpoint.LatestLifecycleSequence ?? 0)
            < (_latestLifecycleSequence ?? 0))
        {
            return false;
        }

        _players.Clear();
        foreach (var recovered in checkpoint.Players ?? [])
        {
            _players[recovered.CharacterGuid] =
                PlayerState.FromRecovery(recovered);
        }

        _lastPlayerHealth.Clear();
        foreach (var health in checkpoint.LastPlayerHealth ?? [])
        {
            _lastPlayerHealth[health.CharacterGuid] = health.Health;
        }

        _automaticSnapshots.Clear();
        _automaticSnapshots.AddRange(
            (checkpoint.AutomaticSnapshots ?? [])
            .Select(FromRecovery));
        _localPlayerGuid = checkpoint.LocalPlayerGuid;
        _localPlayerObjectId = checkpoint.LocalPlayerObjectId;
        _localPlayerName = checkpoint.LocalPlayerName ?? string.Empty;
        _snapshotTime = checkpoint.SnapshotTime;
        _yourStatsByObjectId.Clear();
        foreach (var recovered in checkpoint.YourStatsObjects ?? [])
        {
            _yourStatsByObjectId[recovered.ObjectId] =
                YourStatsObjectState.FromRecovery(recovered);
        }

        _fightSummariesByObjectId.Clear();
        foreach (var recovered in checkpoint.FightSummaries ?? [])
        {
            _fightSummariesByObjectId[recovered.ObjectId] =
                FightSummaryState.FromRecovery(recovered);
        }

        _activeFight = checkpoint.ActiveFight is null
            ? null
            : ActiveFightState.FromRecovery(checkpoint.ActiveFight);
        _partyPlayersInCombat.Clear();
        _partyPlayersInCombat.UnionWith(
            checkpoint.PartyPlayersInCombat ?? []);
        _latestSequence = checkpoint.LatestHealthSequence;
        _latestLifecycleSequence = checkpoint.LatestLifecycleSequence;
        _currentZone = checkpoint.CurrentZone;
        _combatModeWasCombatOver = checkpoint.CombatModeWasCombatOver;
        _stateRevision = Math.Max(_stateRevision, checkpoint.Revision);
        _hasSequenceGap = false;
        return true;
    }

    private static TrackingDamageMeterRecoveryAutomaticSnapshot ToRecovery(
        DamageMeterAutomaticSnapshot snapshot)
    {
        return new TrackingDamageMeterRecoveryAutomaticSnapshot(
            snapshot.Timestamp,
            snapshot.Location,
            snapshot.Players.Select(ToRecovery).ToArray())
        {
            TopStatistics = ToRecovery(snapshot.TopStatistics),
            YourStats = ToRecovery(snapshot.YourStats)
        };
    }

    private static TrackingDamageMeterRecoveryPlayer ToRecovery(
        DamageMeterPlayerSnapshot player)
    {
        return new TrackingDamageMeterRecoveryPlayer(
            player.CharacterGuid,
            player.Name,
            player.Damage,
            player.Heal,
            player.Overheal,
            player.TakenDamage,
            player.CombatStart,
            player.CombatTime,
            player.CombatIntervals
                .Select(x =>
                    new TrackingDamageMeterRecoveryCombatInterval(
                        x.StartTime,
                        x.EndTime))
                .ToArray(),
            player.Spells
                .Select(x => new TrackingDamageMeterRecoverySpell(
                    x.SpellIndex,
                    ToTracking(x.Type),
                    x.Value,
                    x.Ticks)
                {
                    ItemIndex = x.ItemIndex
                })
                .ToArray())
        {
            Equipment = player.Equipment
        };
    }

    private static DamageMeterAutomaticSnapshot FromRecovery(
        TrackingDamageMeterRecoveryAutomaticSnapshot snapshot)
    {
        return new DamageMeterAutomaticSnapshot(
            snapshot.Timestamp,
            snapshot.Location,
            (snapshot.Players ?? []).Select(ToSnapshot).ToArray())
        {
            TopStatistics = FromRecovery(snapshot.TopStatistics),
            YourStats = FromRecovery(snapshot.YourStats)
        };
    }

    private static TrackingDamageMeterRecoveryYourStats ToRecovery(
        DamageMeterYourStatsSnapshot snapshot)
    {
        return new TrackingDamageMeterRecoveryYourStats(
            snapshot.HasData,
            snapshot.TotalDamage,
            snapshot.TotalDps,
            snapshot.PeakDpsThreeSeconds,
            snapshot.PeakDpsFiveSeconds,
            snapshot.PeakDpsTenSeconds,
            snapshot.BiggestHit,
            snapshot.PveDamage,
            snapshot.PvpDamage,
            snapshot.TotalHealing,
            snapshot.EffectiveHealing,
            snapshot.OverhealPercent,
            snapshot.TopHealingTargets.Select(ToRecovery).ToArray(),
            snapshot.DamageTaken,
            snapshot.Dtps,
            snapshot.TopDamageTakenBySpell.Select(ToRecovery).ToArray(),
            snapshot.CombatTime,
            snapshot.FightCount,
            snapshot.AverageFightDuration);
    }

    private static TrackingDamageMeterRecoveryYourStatsTopEntry ToRecovery(
        DamageMeterYourStatsTopEntry entry)
    {
        return new TrackingDamageMeterRecoveryYourStatsTopEntry(
            entry.Rank,
            entry.Name,
            entry.Value,
            entry.ObjectId,
            entry.SpellIndex,
            entry.ParticipantType,
            entry.MobIndex);
    }

    private static DamageMeterYourStatsSnapshot FromRecovery(
        TrackingDamageMeterRecoveryYourStats? snapshot)
    {
        if (snapshot is null)
        {
            return DamageMeterYourStatsSnapshot.Empty;
        }

        return new DamageMeterYourStatsSnapshot(
            snapshot.HasData,
            snapshot.TotalDamage,
            snapshot.TotalDps,
            snapshot.PeakDpsThreeSeconds,
            snapshot.PeakDpsFiveSeconds,
            snapshot.PeakDpsTenSeconds,
            snapshot.BiggestHit,
            snapshot.PveDamage,
            snapshot.PvpDamage,
            snapshot.TotalHealing,
            snapshot.EffectiveHealing,
            snapshot.OverhealPercent,
            ToYourStatsEntries(snapshot.TopHealingTargets),
            snapshot.DamageTaken,
            snapshot.Dtps,
            ToYourStatsEntries(snapshot.TopDamageTakenBySpell),
            snapshot.CombatTime,
            snapshot.FightCount,
            snapshot.AverageFightDuration);
    }

    private static IReadOnlyList<DamageMeterYourStatsTopEntry>
        ToYourStatsEntries(
            IReadOnlyList<TrackingDamageMeterRecoveryYourStatsTopEntry>?
                entries)
    {
        return (entries ?? [])
            .Select(x => new DamageMeterYourStatsTopEntry(
                x.Rank,
                x.Name,
                x.Value)
            {
                ObjectId = x.ObjectId,
                SpellIndex = x.SpellIndex,
                ParticipantType = x.ParticipantType,
                MobIndex = x.MobIndex
            })
            .ToArray();
    }

    private static TrackingDamageMeterRecoveryTopStatistics ToRecovery(
        DamageMeterTopStatisticsSnapshot snapshot)
    {
        return new TrackingDamageMeterRecoveryTopStatistics(
            snapshot.TopSingleHits.Select(ToRecovery).ToArray(),
            snapshot.TopSingleHeals.Select(ToRecovery).ToArray(),
            snapshot.TopLastHits.Select(ToRecovery).ToArray(),
            snapshot.TopOverheals.Select(ToRecovery).ToArray(),
            snapshot.TopTakenDamage.Select(ToRecovery).ToArray(),
            snapshot.TopBurstDamageFiveSeconds
                .Select(ToRecovery)
                .ToArray(),
            snapshot.TopBurstDamageTenSeconds
                .Select(ToRecovery)
                .ToArray(),
            snapshot.TopAttackedTargets.Select(ToRecovery).ToArray());
    }

    private static TrackingDamageMeterRecoveryTopEntry ToRecovery(
        DamageMeterTopStatisticsEntry entry)
    {
        return new TrackingDamageMeterRecoveryTopEntry(
            entry.Rank,
            entry.PlayerName,
            entry.Value);
    }

    private static DamageMeterTopStatisticsSnapshot FromRecovery(
        TrackingDamageMeterRecoveryTopStatistics? snapshot)
    {
        if (snapshot is null)
        {
            return DamageMeterTopStatisticsSnapshot.Empty;
        }

        return new DamageMeterTopStatisticsSnapshot(
            ToTopEntries(snapshot.TopSingleHits),
            ToTopEntries(snapshot.TopSingleHeals),
            ToTopEntries(snapshot.TopLastHits),
            ToTopEntries(snapshot.TopOverheals),
            ToTopEntries(snapshot.TopTakenDamage),
            ToTopEntries(snapshot.TopBurstDamageFiveSeconds),
            ToTopEntries(snapshot.TopBurstDamageTenSeconds),
            ToTopEntries(snapshot.TopAttackedTargets));
    }

    private static IReadOnlyList<DamageMeterTopStatisticsEntry> ToTopEntries(
        IReadOnlyList<TrackingDamageMeterRecoveryTopEntry>? entries)
    {
        return (entries ?? [])
            .Select(x => new DamageMeterTopStatisticsEntry(
                x.Rank,
                x.PlayerName,
                x.Value))
            .ToArray();
    }

    private static DamageMeterPlayerSnapshot ToSnapshot(
        TrackingDamageMeterRecoveryPlayer player)
    {
        return new DamageMeterPlayerSnapshot(
            player.CharacterGuid,
            player.Name,
            player.Damage,
            player.Heal,
            player.Overheal,
            player.TakenDamage,
            player.CombatStart,
            player.CombatTime,
            (player.CombatIntervals ?? [])
                .Select(x => new DamageMeterCombatInterval(
                    x.StartTime,
                    x.EndTime))
                .ToArray(),
            (player.Spells ?? [])
                .Select(x => new DamageMeterSpellSnapshot(
                    x.SpellIndex,
                    FromTracking(x.Type),
                    x.Value,
                    x.Ticks)
                {
                    ItemIndex = x.ItemIndex
                })
                .ToArray())
        {
            Equipment = player.Equipment
        };
    }

    private static TrackingDamageMeterContributionType ToTracking(
        DamageMeterContributionType type)
    {
        return type == DamageMeterContributionType.Heal
            ? TrackingDamageMeterContributionType.Heal
            : TrackingDamageMeterContributionType.Damage;
    }

    private static DamageMeterContributionType FromTracking(
        TrackingDamageMeterContributionType type)
    {
        return type == TrackingDamageMeterContributionType.Heal
            ? DamageMeterContributionType.Heal
            : DamageMeterContributionType.Damage;
    }

    private static long RoundPositive(double value)
    {
        return value <= 0
            ? 0
            : checked((long) Math.Round(
                value,
                MidpointRounding.AwayFromZero));
    }

    private sealed class PlayerState(Guid characterGuid, string name)
    {
        private readonly Dictionary<
            (int SpellIndex, DamageMeterContributionType Type),
            SpellState> _spells = [];

        public Guid CharacterGuid { get; } = characterGuid;
        public string Name { get; set; } = name ?? string.Empty;
        public long Damage { get; set; }
        public long Heal { get; set; }
        public long Overheal { get; set; }
        public long TakenDamage { get; set; }
        public long BiggestHit { get; set; }
        public long BiggestHeal { get; set; }
        public long HighestBurstDamageFiveSeconds { get; set; }
        public long HighestBurstDamageTenSeconds { get; set; }
        public DateTimeOffset? CombatStart { get; set; }
        public TimeSpan CombatTime { get; private set; }
        public List<DamageMeterCombatInterval> CombatIntervals { get; } = [];
        public HashSet<long> LastHitTargetObjectIds { get; } = [];
        public HashSet<long> AttackedTargetObjectIds { get; } = [];
        private readonly Queue<(DateTimeOffset Timestamp, long Value)> _burst5s = new();
        private readonly Queue<(DateTimeOffset Timestamp, long Value)> _burst10s = new();
        private long _burst5sSum;
        private long _burst10sSum;
        public TrackingCombatEquipment? Equipment { get; private set; }
        public int LastContributionWeaponItemIndex { get; set; }

        public void RecordContributionWeapon()
        {
            var mainHand = Equipment?.MainHand ?? 0;
            if (mainHand > 0)
            {
                LastContributionWeaponItemIndex = mainHand;
            }
        }

        public TimeSpan GetEffectiveCombatTime(DateTimeOffset currentTime)
        {
            var total = CombatTime;
            foreach (var interval in CombatIntervals)
            {
                var end = interval.EndTime ?? currentTime;
                if (end > interval.StartTime)
                {
                    total += end - interval.StartTime;
                }
            }

            return total;
        }

        public void CloseActiveCombatInterval(DateTimeOffset endTime)
        {
            var active = CombatIntervals.FirstOrDefault(x => x.EndTime is null);
            if (active is null)
            {
                FoldCompletedCombatIntervals();
                return;
            }

            var index = CombatIntervals.IndexOf(active);
            CombatIntervals[index] = active with
            {
                EndTime = endTime >= active.StartTime ? endTime : active.StartTime
            };
            FoldCompletedCombatIntervals();
        }

        public void UpdateCombatTime(
            bool isInCombat,
            DateTimeOffset occurredAt)
        {
            if (isInCombat
                && CombatIntervals.Any(x => x.EndTime is null))
            {
                return;
            }

            if (isInCombat)
            {
                FoldCompletedCombatIntervals();
                CombatIntervals.Add(new DamageMeterCombatInterval(
                    occurredAt,
                    null));
                return;
            }

            var active = CombatIntervals.FirstOrDefault(x =>
                x.EndTime is null);
            if (active is not null)
            {
                var index = CombatIntervals.IndexOf(active);
                CombatIntervals[index] = active with
                {
                    EndTime = occurredAt >= active.StartTime ? occurredAt : active.StartTime
                };
            }

            FoldCompletedCombatIntervals();
        }

        private void FoldCompletedCombatIntervals()
        {
            for (var i = CombatIntervals.Count - 1; i >= 0; i--)
            {
                var interval = CombatIntervals[i];
                if (interval.EndTime is not { } endTime)
                {
                    continue;
                }

                if (endTime > interval.StartTime)
                {
                    CombatTime += endTime - interval.StartTime;
                }

                CombatIntervals.RemoveAt(i);
            }
        }

        public void AddSpell(
            int spellIndex,
            DamageMeterContributionType type,
            long value,
            DamageMeterMetadataResolver metadataResolver)
        {
            var normalizedSpellIndex = Math.Max(0, spellIndex);
            var key = (normalizedSpellIndex, type);
            if (!_spells.TryGetValue(key, out var spell))
            {
                spell = new SpellState(normalizedSpellIndex, type);
                _spells.Add(key, spell);
            }

            var itemIndex = metadataResolver.ResolveSpellItemIndex(
                normalizedSpellIndex,
                Equipment);
            if (itemIndex > 0)
            {
                spell.ItemIndex = itemIndex;
            }

            spell.Value += value;
            spell.Ticks++;
        }

        public void SetEquipment(
            TrackingCombatEquipment equipment,
            DamageMeterMetadataResolver metadataResolver)
        {
            Equipment = equipment;
            foreach (var spell in _spells.Values)
            {
                var itemIndex = metadataResolver.ResolveSpellItemIndex(
                    spell.SpellIndex,
                    equipment);
                if (itemIndex > 0)
                {
                    spell.ItemIndex = itemIndex;
                }
            }
        }

        public void RecordDamage(
            long targetObjectId,
            long value,
            double? newHealthValue,
            DateTimeOffset occurredAt)
        {
            BiggestHit = Math.Max(BiggestHit, value);
            if (targetObjectId > 0)
            {
                AttackedTargetObjectIds.Add(targetObjectId);
                if (newHealthValue is <= 0)
                {
                    LastHitTargetObjectIds.Add(targetObjectId);
                }
            }

            _burst5s.Enqueue((occurredAt, value));
            _burst5sSum += value;
            while (_burst5s.Count > 0 && occurredAt - _burst5s.Peek().Timestamp > FiveSecondBurstWindow)
            {
                _burst5sSum -= _burst5s.Dequeue().Value;
            }

            _burst10s.Enqueue((occurredAt, value));
            _burst10sSum += value;
            while (_burst10s.Count > 0 && occurredAt - _burst10s.Peek().Timestamp > TenSecondBurstWindow)
            {
                _burst10sSum -= _burst10s.Dequeue().Value;
            }

            HighestBurstDamageFiveSeconds = Math.Max(
                HighestBurstDamageFiveSeconds,
                _burst5sSum);
            HighestBurstDamageTenSeconds = Math.Max(
                HighestBurstDamageTenSeconds,
                _burst10sSum);
        }

        public DamageMeterPlayerSnapshot ToSnapshot(
            DamageMeterMetadataResolver metadataResolver)
        {
            return new DamageMeterPlayerSnapshot(
                CharacterGuid,
                Name,
                Damage,
                Heal,
                Overheal,
                TakenDamage,
                CombatStart,
                CombatTime,
                CombatIntervals.ToArray(),
                _spells.Values
                    .OrderByDescending(x => x.Value)
                    .ThenBy(x => x.SpellIndex)
                    .ThenBy(x => x.Type)
                    .Select(x => new DamageMeterSpellSnapshot(
                        x.SpellIndex,
                        x.Type,
                        x.Value,
                        x.Ticks)
                    {
                        ItemIndex = x.ItemIndex,
                        UniqueName = x.SpellIndex <= 0
                            ? "AUTO_ATTACK"
                            : metadataResolver.GetSpell(x.SpellIndex)?.UniqueName ?? string.Empty
                    })
                    .ToArray())
            {
                Equipment = Equipment,
                LastContributionWeaponItemIndex = LastContributionWeaponItemIndex > 0
                    ? LastContributionWeaponItemIndex
                    : Equipment?.MainHand ?? 0
            };
        }

        public TrackingDamageMeterRecoveryPlayer ToRecovery()
        {
            return new TrackingDamageMeterRecoveryPlayer(
                CharacterGuid,
                Name,
                Damage,
                Heal,
                Overheal,
                TakenDamage,
                CombatStart,
                CombatTime,
                CombatIntervals
                    .Select(x =>
                        new TrackingDamageMeterRecoveryCombatInterval(
                            x.StartTime,
                            x.EndTime))
                    .ToArray(),
                _spells.Values
                    .OrderByDescending(x => x.Value)
                    .ThenBy(x => x.SpellIndex)
                    .ThenBy(x => x.Type)
                    .Select(x => new TrackingDamageMeterRecoverySpell(
                        x.SpellIndex,
                        ToTracking(x.Type),
                        x.Value,
                        x.Ticks)
                    {
                        ItemIndex = x.ItemIndex
                    })
                    .ToArray())
            {
                BiggestHit = BiggestHit,
                BiggestHeal = BiggestHeal,
                LastHitTargetObjectIds =
                    LastHitTargetObjectIds.Order().ToArray(),
                AttackedTargetObjectIds =
                    AttackedTargetObjectIds.Order().ToArray(),
                HighestBurstDamageFiveSeconds =
                    HighestBurstDamageFiveSeconds,
                HighestBurstDamageTenSeconds =
                    HighestBurstDamageTenSeconds,
                RecentDamageEvents = _burst10s
                    .Select(x =>
                        new TrackingDamageMeterRecoveryBurstEvent(
                            x.Timestamp,
                            x.Value))
                    .ToArray(),
                Equipment = Equipment
            };
        }

        public static PlayerState FromRecovery(
            TrackingDamageMeterRecoveryPlayer recovered)
        {
            var player = new PlayerState(
                recovered.CharacterGuid,
                recovered.Name)
            {
                Damage = recovered.Damage,
                Heal = recovered.Heal,
                Overheal = recovered.Overheal,
                TakenDamage = recovered.TakenDamage,
                BiggestHit = recovered.BiggestHit,
                BiggestHeal = recovered.BiggestHeal,
                HighestBurstDamageFiveSeconds =
                    recovered.HighestBurstDamageFiveSeconds,
                HighestBurstDamageTenSeconds =
                    recovered.HighestBurstDamageTenSeconds,
                CombatStart = recovered.CombatStart,
                CombatTime = recovered.CombatTime
            };
            player.LastHitTargetObjectIds.UnionWith(
                recovered.LastHitTargetObjectIds ?? []);
            player.AttackedTargetObjectIds.UnionWith(
                recovered.AttackedTargetObjectIds ?? []);
            foreach (var burstEvent in recovered.RecentDamageEvents ?? [])
            {
                player._burst5s.Enqueue((burstEvent.Timestamp, burstEvent.Value));
                player._burst5sSum += burstEvent.Value;
                player._burst10s.Enqueue((burstEvent.Timestamp, burstEvent.Value));
                player._burst10sSum += burstEvent.Value;
            }
            player.CombatIntervals.AddRange(
                (recovered.CombatIntervals ?? []).Select(x =>
                    new DamageMeterCombatInterval(
                        x.StartTime,
                        x.EndTime)));
            foreach (var recoveredSpell in recovered.Spells ?? [])
            {
                player._spells[
                    (recoveredSpell.SpellIndex,
                        FromTracking(recoveredSpell.Type))] =
                    new SpellState(
                        recoveredSpell.SpellIndex,
                        FromTracking(recoveredSpell.Type))
                    {
                        Value = recoveredSpell.Value,
                        Ticks = recoveredSpell.Ticks,
                        ItemIndex = recoveredSpell.ItemIndex
                    };
            }

            player.Equipment = recovered.Equipment;

            return player;
        }
    }

    private sealed record DamageMeterBurstEvent(
        DateTimeOffset Timestamp,
        long Value);

    private enum DamageMeterFightContributionType
    {
        Damage,
        Heal,
        TakenDamage
    }

    private sealed class YourStatsObjectState(long objectId)
    {
        public long ObjectId { get; } = objectId;
        public long BiggestHit { get; set; }
        public long PveDamage { get; set; }
        public long PvpDamage { get; set; }
        public long PeakDamageThreeSeconds { get; set; }
        public long PeakDamageFiveSeconds { get; set; }
        public long PeakDamageTenSeconds { get; set; }
        private readonly Queue<(DateTimeOffset Timestamp, long Value)> _burst3s = new();
        private readonly Queue<(DateTimeOffset Timestamp, long Value)> _burst5s = new();
        private readonly Queue<(DateTimeOffset Timestamp, long Value)> _burst10s = new();
        private long _burst3sSum;
        private long _burst5sSum;
        private long _burst10sSum;
        public Dictionary<long, HealingTargetState> HealingTargets { get; } =
            [];
        public Dictionary<int, long> TakenDamageBySpell { get; } = [];

        public void RecordDamage(
            long value,
            bool isPvp,
            DateTimeOffset occurredAt)
        {
            BiggestHit = Math.Max(BiggestHit, value);
            if (isPvp)
            {
                PvpDamage += value;
            }
            else
            {
                PveDamage += value;
            }

            _burst3s.Enqueue((occurredAt, value));
            _burst3sSum += value;
            while (_burst3s.Count > 0 && occurredAt - _burst3s.Peek().Timestamp > ThreeSecondBurstWindow)
            {
                _burst3sSum -= _burst3s.Dequeue().Value;
            }

            _burst5s.Enqueue((occurredAt, value));
            _burst5sSum += value;
            while (_burst5s.Count > 0 && occurredAt - _burst5s.Peek().Timestamp > FiveSecondBurstWindow)
            {
                _burst5sSum -= _burst5s.Dequeue().Value;
            }

            _burst10s.Enqueue((occurredAt, value));
            _burst10sSum += value;
            while (_burst10s.Count > 0 && occurredAt - _burst10s.Peek().Timestamp > TenSecondBurstWindow)
            {
                _burst10sSum -= _burst10s.Dequeue().Value;
            }

            PeakDamageThreeSeconds = Math.Max(PeakDamageThreeSeconds, _burst3sSum);
            PeakDamageFiveSeconds = Math.Max(PeakDamageFiveSeconds, _burst5sSum);
            PeakDamageTenSeconds = Math.Max(PeakDamageTenSeconds, _burst10sSum);
        }

        public void RecordHeal(
            TrackingCombatParticipant target,
            long value)
        {
            if (!HealingTargets.TryGetValue(
                    target.ObjectId,
                    out var current))
            {
                current = new HealingTargetState(target);
                HealingTargets.Add(target.ObjectId, current);
            }

            current.Participant = target;
            current.Value += value;
        }

        public void RecordTakenDamage(int spellIndex, long value)
        {
            TakenDamageBySpell[spellIndex] =
                TakenDamageBySpell.GetValueOrDefault(spellIndex) + value;
        }

        public TrackingDamageMeterRecoveryYourStatsObject ToRecovery()
        {
            return new TrackingDamageMeterRecoveryYourStatsObject(
                ObjectId,
                BiggestHit,
                PveDamage,
                PvpDamage,
                PeakDamageThreeSeconds,
                PeakDamageFiveSeconds,
                PeakDamageTenSeconds,
                _burst10s
                    .Select(x =>
                        new TrackingDamageMeterRecoveryBurstEvent(
                            x.Timestamp,
                            x.Value))
                    .ToArray(),
                HealingTargets.Values
                    .OrderBy(x => x.Participant.ObjectId)
                    .Select(x =>
                        new TrackingDamageMeterRecoveryNamedTarget(
                            x.Participant,
                            x.Value))
                    .ToArray(),
                TakenDamageBySpell
                    .OrderBy(x => x.Key)
                    .Select(x =>
                        new TrackingDamageMeterRecoverySpellValue(
                            x.Key,
                            x.Value))
                    .ToArray());
        }

        public static YourStatsObjectState FromRecovery(
            TrackingDamageMeterRecoveryYourStatsObject recovered)
        {
            var state = new YourStatsObjectState(recovered.ObjectId)
            {
                BiggestHit = recovered.BiggestHit,
                PveDamage = recovered.PveDamage,
                PvpDamage = recovered.PvpDamage,
                PeakDamageThreeSeconds =
                    recovered.PeakDamageThreeSeconds,
                PeakDamageFiveSeconds =
                    recovered.PeakDamageFiveSeconds,
                PeakDamageTenSeconds =
                    recovered.PeakDamageTenSeconds
            };
            foreach (var burstEvent in recovered.RecentDamageEvents ?? [])
            {
                state._burst3s.Enqueue((burstEvent.Timestamp, burstEvent.Value));
                state._burst3sSum += burstEvent.Value;
                state._burst5s.Enqueue((burstEvent.Timestamp, burstEvent.Value));
                state._burst5sSum += burstEvent.Value;
                state._burst10s.Enqueue((burstEvent.Timestamp, burstEvent.Value));
                state._burst10sSum += burstEvent.Value;
            }
            foreach (var target in recovered.HealingTargets ?? [])
            {
                state.HealingTargets[target.Participant.ObjectId] =
                    new HealingTargetState(target.Participant)
                    {
                        Value = target.Value
                    };
            }

            foreach (var spell in recovered.TakenDamageBySpell ?? [])
            {
                state.TakenDamageBySpell[spell.SpellIndex] = spell.Value;
            }

            return state;
        }
    }

    private sealed class HealingTargetState(
        TrackingCombatParticipant participant)
    {
        public TrackingCombatParticipant Participant { get; set; } =
            participant;
        public long Value { get; set; }
    }

    private sealed class FightSummaryState(long objectId)
    {
        public long ObjectId { get; } = objectId;
        public int FightCount { get; set; }
        public int PositiveDurationCount { get; set; }
        public long TotalPositiveDurationTicks { get; set; }

        public TrackingDamageMeterRecoveryFightSummary ToRecovery()
        {
            return new TrackingDamageMeterRecoveryFightSummary(
                ObjectId,
                FightCount,
                PositiveDurationCount,
                TotalPositiveDurationTicks);
        }

        public static FightSummaryState FromRecovery(
            TrackingDamageMeterRecoveryFightSummary recovered)
        {
            return new FightSummaryState(recovered.ObjectId)
            {
                FightCount = recovered.FightCount,
                PositiveDurationCount = recovered.PositiveDurationCount,
                TotalPositiveDurationTicks =
                    recovered.TotalPositiveDurationTicks
            };
        }
    }

    private sealed class ActiveFightState(
        DateTimeOffset startTime,
        DateTimeOffset lastEventTime,
        bool isImplicit)
    {
        public DateTimeOffset StartTime { get; } = startTime;
        public DateTimeOffset LastEventTime { get; set; } = lastEventTime;
        public bool IsImplicit { get; set; } = isImplicit;
        public HashSet<long> PlayerObjectIds { get; } = [];

        public TrackingDamageMeterRecoveryActiveFight ToRecovery()
        {
            return new TrackingDamageMeterRecoveryActiveFight(
                StartTime,
                LastEventTime,
                IsImplicit,
                PlayerObjectIds.Order().ToArray());
        }

        public static ActiveFightState FromRecovery(
            TrackingDamageMeterRecoveryActiveFight recovered)
        {
            var state = new ActiveFightState(
                recovered.StartTime,
                recovered.LastEventTime,
                recovered.IsImplicit);
            state.PlayerObjectIds.UnionWith(
                recovered.PlayerObjectIds ?? []);
            return state;
        }
    }

    private sealed class SpellState(
        int spellIndex,
        DamageMeterContributionType type)
    {
        public int SpellIndex { get; } = spellIndex;
        public DamageMeterContributionType Type { get; } = type;
        public long Value { get; set; }
        public long Ticks { get; set; }
        public int ItemIndex { get; set; }
    }
}
