using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record CharacterSessionValueAttribution(
    Guid DashboardSessionId,
    TrackingSessionEvent Event);

public sealed record CharacterSessionReplayUpdate(
    IReadOnlyList<CharacterSessionValueAttribution> NewValues,
    IReadOnlyList<Guid> DiscardedDashboardSessionIds)
{
    public bool ConfirmedLogoutApplied { get; init; }
    // Ephemeral index-rebuild boundaries, never persisted or sent over IPC.
    public long? LastDashboardRebuildSessionSequence { get; init; }
    public long? LastDashboardRebuildCaptureSequence { get; init; }
}

public sealed record CharacterSessionReplayCheckpoint(
    DateTimeOffset? CaptureStartedAt,
    long LastSequence,
    IReadOnlyList<CharacterTrackingSession> DashboardSessions,
    IReadOnlyList<CharacterTrackingSession> GatheringSessions,
    bool HasSequenceGap,
    bool HasIncompleteIdentity)
{
    public long LastCharacterLifecycleSequence { get; init; }
    public long LastCaptureSequence { get; init; }
    public TrackingCharacterLifecycleEvent? LatestCharacterLifecycleEvent { get; init; }
}

/// <summary>
/// Nonvisual session boundary for the v10 host continuation. Call from a
/// serialized host, after transactional file operations have succeeded.
/// This does not replace the preserved production counters or stores.
/// </summary>
public sealed class CharacterSessionReplayService
{
    private readonly List<CharacterTrackingSession> _dashboard = [];
    private readonly List<CharacterTrackingSession> _gathering = [];
    private DateTimeOffset? _captureStartedAt;
    private long _lastSequence;
    private long _lastCharacterLifecycleSequence;
    private long _lastCaptureSequence;
    private TrackingCharacterLifecycleEvent? _latestCharacterLifecycleEvent;

    public bool ResetDashboardOnJoin { get; set; }
    public bool HasSequenceGap { get; private set; }
    public bool HasIncompleteIdentity { get; private set; }
    public CharacterTrackingSession? ActiveDashboard => _dashboard.LastOrDefault(x => x.EndedAtUtc is null);
    public CharacterTrackingSession? ActiveGathering => _gathering.LastOrDefault(x => x.EndedAtUtc is null);
    public IReadOnlyList<CharacterTrackingSession> DashboardSessions => _dashboard.ToArray();
    public IReadOnlyList<CharacterTrackingSession> GatheringSessions => _gathering.ToArray();

    public CharacterSessionReplayCheckpoint CreateCheckpoint() => new(
        _captureStartedAt, _lastSequence, DashboardSessions, GatheringSessions, HasSequenceGap, HasIncompleteIdentity)
    {
        LastCharacterLifecycleSequence = _lastCharacterLifecycleSequence, LastCaptureSequence = _lastCaptureSequence,
        LatestCharacterLifecycleEvent = _latestCharacterLifecycleEvent
    };

    public void Restore(CharacterSessionReplayCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (!IsValidCheckpoint(checkpoint)) throw new ArgumentException("Invalid character-session checkpoint.", nameof(checkpoint));
        _dashboard.Clear();
        _dashboard.AddRange(checkpoint.DashboardSessions);
        _gathering.Clear();
        _gathering.AddRange(checkpoint.GatheringSessions);
        _captureStartedAt = checkpoint.CaptureStartedAt;
        _lastSequence = checkpoint.LastSequence;
        _lastCharacterLifecycleSequence = checkpoint.LastCharacterLifecycleSequence;
        _lastCaptureSequence = checkpoint.LastCaptureSequence;
        _latestCharacterLifecycleEvent = checkpoint.LatestCharacterLifecycleEvent;
        HasSequenceGap = checkpoint.HasSequenceGap;
        HasIncompleteIdentity = checkpoint.HasIncompleteIdentity;
    }

    public static bool IsValidCheckpoint(CharacterSessionReplayCheckpoint? checkpoint)
        => checkpoint is not null && checkpoint.LastSequence >= 0
           && checkpoint.LastCharacterLifecycleSequence >= 0 && checkpoint.LastCaptureSequence >= 0
           && (checkpoint.CaptureStartedAt is not null || checkpoint.LastSequence == 0
               && checkpoint.LastCharacterLifecycleSequence == 0 && checkpoint.LastCaptureSequence == 0)
           && (checkpoint.LatestCharacterLifecycleEvent is null || checkpoint.LatestCharacterLifecycleEvent.Sequence > 0
               && checkpoint.LatestCharacterLifecycleEvent.Sequence <= checkpoint.LastCharacterLifecycleSequence
               && checkpoint.LatestCharacterLifecycleEvent.CaptureSequence > 0
               && checkpoint.LatestCharacterLifecycleEvent.CaptureSequence <= checkpoint.LastCaptureSequence
               && (checkpoint.LatestCharacterLifecycleEvent.LoginSequence is null
                   || checkpoint.LatestCharacterLifecycleEvent.LoginSequence > 0
                   && checkpoint.LatestCharacterLifecycleEvent.LoginSequence <= checkpoint.LatestCharacterLifecycleEvent.Sequence)
               && Enum.IsDefined(checkpoint.LatestCharacterLifecycleEvent.Kind))
           && ValidSessions(checkpoint.DashboardSessions) && ValidSessions(checkpoint.GatheringSessions);

    private static bool ValidSessions(IReadOnlyList<CharacterTrackingSession>? sessions)
        => sessions is not null
           && sessions.All(x => x is not null && DashboardSessionRecordCodec.IsValidIdentity(x.Id, x.StartedAtUtc, x.Server))
           && sessions.Select(x => x.Id).Distinct().Count() == sessions.Count
           && sessions.Count(x => x.EndedAtUtc is null) <= 1;

    public void StartDashboard(TrackingPlayerIdentity player, DateTime startedAtUtc)
        => ApplyDashboardTransition(CharacterSessionLifecycle.StartDashboard(
            ActiveDashboard, player.CharacterName, player.Server, startedAtUtc));

    public CharacterSessionReplayUpdate Apply(TrackingPacketSnapshot snapshot, AlbionServerLocation? serverScope = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var values = new List<CharacterSessionValueAttribution>();
        var discarded = new List<Guid>();
        long? rebuildSequence = null;
        if (snapshot.CaptureStartedAt is not { } captureStartedAt
            || snapshot.LatestSessionEventSequence is not { } latestSequence)
        {
            HasIncompleteIdentity = true;
            return new(values, discarded);
        }

        if (_captureStartedAt is { } previousCapture && captureStartedAt < previousCapture)
        {
            return new(values, discarded);
        }

        if (_captureStartedAt != captureStartedAt)
        {
            // A helper restart is not a confirmed game logout.
            _captureStartedAt = captureStartedAt;
            _lastSequence = 0;
            _lastCharacterLifecycleSequence = 0;
            _lastCaptureSequence = 0;
            _latestCharacterLifecycleEvent = null;
            // Missing evidence remains missing even after a helper restart.
            // Only a future authoritative recovery host may certify it again.
        }

        if (snapshot.LatestCharacterLifecycleSequence is not null)
            return ApplyOrdered(snapshot, latestSequence, serverScope);

        foreach (var sessionEvent in snapshot.SessionEvents
                     .Where(x => x.Sequence > _lastSequence && x.Sequence <= latestSequence)
                     .OrderBy(x => x.Sequence))
        {
            // The cursor changes while replaying; duplicate sequences in one
            // snapshot must be suppressed as well as periodic repetition.
            if (sessionEvent.Sequence <= _lastSequence)
            {
                continue;
            }

            HasSequenceGap |= sessionEvent.Sequence != _lastSequence + 1;
            _lastSequence = sessionEvent.Sequence;
            var player = sessionEvent.Player;
            if (player is null || string.IsNullOrWhiteSpace(player.CharacterName)
                || player.Server is not (AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe))
            {
                // CurrentPlayer cannot identify retained events from an older
                // login. Never assign those values to the latest character.
                HasIncompleteIdentity = true;
                continue;
            }

            if (serverScope is { } scope && player.Server != scope)
            {
                if (sessionEvent.Kind == TrackingSessionEventKind.MapChanged)
                {
                    EndSessions(sessionEvent.ObservedAt.UtcDateTime);
                }
                continue;
            }

            if (sessionEvent.Kind == TrackingSessionEventKind.MapChanged)
            {
                var hadActiveDashboard = ActiveDashboard is not null;
                ApplyDashboardTransition(CharacterSessionLifecycle.StartDashboard(
                    ActiveDashboard, player.CharacterName, player.Server, sessionEvent.ObservedAt.UtcDateTime));
                if (ActiveGathering is { } gathering && gathering.Server != player.Server)
                {
                    Replace(_gathering, CharacterSessionLifecycle.End(gathering, sessionEvent.ObservedAt.UtcDateTime)!);
                }

                ApplyGatheringTransition(CharacterSessionLifecycle.StartGathering(
                    ActiveGathering, player.CharacterName, sessionEvent.ObservedAt.UtcDateTime, server: player.Server));
                // WPF checks whether a session existed BEFORE Join, including
                // a Join that switched the character. Gathering is independent.
                if (ResetDashboardOnJoin && hadActiveDashboard && ActiveDashboard is { } active)
                {
                    discarded.Add(active.Id);
                    values.RemoveAll(x => x.DashboardSessionId == active.Id);
                    ResetDashboard(sessionEvent.ObservedAt.UtcDateTime);
                    rebuildSequence = sessionEvent.Sequence;
                }
            }
            else if (sessionEvent.Kind == TrackingSessionEventKind.ValueGained)
            {
                if (ActiveDashboard is { } active
                    && active.Server == player.Server
                    && string.Equals(active.CharacterName, player.CharacterName, StringComparison.Ordinal))
                {
                    values.Add(new(active.Id, sessionEvent));
                }
                else
                {
                    HasIncompleteIdentity = true;
                }
            }
        }

        if (latestSequence > _lastSequence)
        {
            HasSequenceGap = true;
            _lastSequence = latestSequence;
        }

        return new(values, discarded) { LastDashboardRebuildSessionSequence = rebuildSequence };
    }

    private CharacterSessionReplayUpdate ApplyOrdered(TrackingPacketSnapshot snapshot, long latestSequence, AlbionServerLocation? scope)
    {
        var values = new List<CharacterSessionValueAttribution>();
        var discarded = new List<Guid>();
        var confirmed = false;
        long? rebuildSequence = null;
        if (snapshot.LatestCaptureSequence is not { } latestCapture
            || snapshot.LatestCharacterLifecycleSequence is not { } latestLifecycle
            || latestCapture < 0 || latestLifecycle < 0 || latestSequence < 0)
        { HasIncompleteIdentity = true; return new(values, discarded); }
        if (latestCapture < _lastCaptureSequence || latestLifecycle < _lastCharacterLifecycleSequence || latestSequence < _lastSequence)
            return new(values, discarded);
        var priorSessionSequence = _lastSequence;
        var adoptingOrderedStream = _lastCharacterLifecycleSequence == 0 && _lastCaptureSequence == 0 && _lastSequence > 0;
        if (adoptingOrderedStream) HasIncompleteIdentity = true; // a legacy checkpoint cannot certify logout history
        var lifecycles = snapshot.CharacterLifecycleEvents.ToList();
        if (snapshot.LatestCharacterLifecycleEvent is { } retained && lifecycles.All(x => x.Sequence != retained.Sequence))
            lifecycles.Add(retained);
        var knownLifecycleSequences = lifecycles.Select(x => x.Sequence).ToHashSet();
        var ordered = lifecycles.Where(x => x.Sequence > _lastCharacterLifecycleSequence && x.Sequence <= latestLifecycle)
            .Select(x => (Order: x.CaptureSequence, Lifecycle: (TrackingCharacterLifecycleEvent?) x, Session: (TrackingSessionEvent?) null))
            .Concat(snapshot.SessionEvents.Where(x => x.Sequence > _lastSequence && x.Sequence <= latestSequence)
                .Select(x => (Order: x.CaptureSequence ?? 0, Lifecycle: (TrackingCharacterLifecycleEvent?) null, Session: (TrackingSessionEvent?) x)))
            .OrderBy(x => x.Order).ThenBy(x => x.Lifecycle is null ? 1 : 0).ToArray();
        foreach (var item in ordered)
        {
            if (item.Lifecycle is { } lifecycle)
            {
                if (lifecycle.Sequence <= _lastCharacterLifecycleSequence) continue;
                HasSequenceGap |= lifecycle.Sequence != _lastCharacterLifecycleSequence + 1;
                _lastCharacterLifecycleSequence = lifecycle.Sequence;
                if (item.Order <= _lastCaptureSequence || item.Order <= 0 || item.Order > latestCapture || !Enum.IsDefined(lifecycle.Kind)
                    || lifecycle.LoginSequence is <= 0 || lifecycle.LoginSequence > lifecycle.Sequence)
                { HasIncompleteIdentity = true; _latestCharacterLifecycleEvent = null; continue; }
                var previousLifecycle = _latestCharacterLifecycleEvent;
                _latestCharacterLifecycleEvent = lifecycle;
                var player = lifecycle.Player;
                if (lifecycle.Kind == TrackingCharacterLifecycleKind.Joined && lifecycle.RawJoinPlayer is { } raw)
                {
                    if (string.IsNullOrWhiteSpace(raw.CharacterName))
                    {
                        if (player is not null || !AlbionServerDetectionStateMachine.IsKnown(raw.Server))
                        { HasIncompleteIdentity = true; _latestCharacterLifecycleEvent = null; continue; }
                        // A proven rejected StartSession preserves both active sessions.
                        // WPF's later map reset still runs when a Dashboard existed.
                        if (scope.HasValue && raw.Server != scope) { EndSessions(lifecycle.ObservedAt.UtcDateTime); continue; }
                        if (ResetDashboardOnJoin && ActiveDashboard is { } retainedActive)
                        {
                            discarded.Add(retainedActive.Id); values.RemoveAll(x => x.DashboardSessionId == retainedActive.Id);
                            ResetDashboard(lifecycle.ObservedAt.UtcDateTime);
                            rebuildSequence = lifecycle.CaptureSequence;
                        }
                        continue;
                    }
                    if (raw != player)
                    { HasIncompleteIdentity = true; _latestCharacterLifecycleEvent = null; continue; }
                }
                if (lifecycle.Kind == TrackingCharacterLifecycleKind.LogoutConfirmed)
                {
                    if (ValidPlayer(player) && scope.HasValue && player.Server != scope) continue;
                    if (!ValidPlayer(player)) HasIncompleteIdentity = true;
                    EndSessions(lifecycle.ObservedAt.UtcDateTime);
                    confirmed = true;
                    continue;
                }
                if (!ValidPlayer(player) || lifecycle.LoginSequence is not > 0 || lifecycle.LoginSequence > lifecycle.Sequence)
                { HasIncompleteIdentity = true; _latestCharacterLifecycleEvent = null; continue; }
                // A mixed old/new checkpoint can already have consumed this Join
                // through SessionEvents. Establish proof without repeating its reset.
                if (adoptingOrderedStream && snapshot.SessionEvents.Any(x => x.Sequence <= priorSessionSequence
                    && x.Kind == TrackingSessionEventKind.MapChanged && x.CaptureSequence == lifecycle.CaptureSequence
                    && x.Player == lifecycle.Player)) continue;
                if (scope.HasValue && player.Server != scope) { EndSessions(lifecycle.ObservedAt.UtcDateTime); continue; }
                var hadActive = ActiveDashboard is not null;
                if (previousLifecycle is { Kind: TrackingCharacterLifecycleKind.Joined, LoginSequence: not null }
                    && previousLifecycle.LoginSequence != lifecycle.LoginSequence)
                    EndSessions(lifecycle.ObservedAt.UtcDateTime); // new generation proves a boundary even if its logout marker was lost
                StartDashboard(player, lifecycle.ObservedAt.UtcDateTime);
                if (ActiveGathering is { } gathering && gathering.Server != player.Server)
                    Replace(_gathering, CharacterSessionLifecycle.End(gathering, lifecycle.ObservedAt.UtcDateTime)!);
                ApplyGatheringTransition(CharacterSessionLifecycle.StartGathering(
                    ActiveGathering, player.CharacterName, lifecycle.ObservedAt.UtcDateTime, server: player.Server));
                if (ResetDashboardOnJoin && hadActive && ActiveDashboard is { } active)
                {
                    discarded.Add(active.Id); values.RemoveAll(x => x.DashboardSessionId == active.Id);
                    ResetDashboard(lifecycle.ObservedAt.UtcDateTime);
                    rebuildSequence = lifecycle.CaptureSequence;
                }
            }
            else if (item.Session is { } session)
            {
                if (session.Sequence <= _lastSequence) continue;
                HasSequenceGap |= session.Sequence != _lastSequence + 1;
                _lastSequence = session.Sequence;
                if (item.Order <= _lastCaptureSequence || item.Order <= 0 || item.Order > latestCapture)
                { HasIncompleteIdentity = true; continue; }
                if (session.Kind == TrackingSessionEventKind.MapChanged) continue; // lifecycle stream owns Join
                if (_latestCharacterLifecycleEvent is { Kind: TrackingCharacterLifecycleKind.LogoutConfirmed }) continue;
                // A missing next marker could be a logout before this value.
                // Resume attribution only after another retained Join proves ownership.
                if (_lastCharacterLifecycleSequence < latestLifecycle
                    && !knownLifecycleSequences.Contains(_lastCharacterLifecycleSequence + 1))
                { HasSequenceGap = true; HasIncompleteIdentity = true; continue; }
                if (session.Kind != TrackingSessionEventKind.ValueGained || !ValidPlayer(session.Player)
                    || _latestCharacterLifecycleEvent is not { Kind: TrackingCharacterLifecycleKind.Joined, Player: not null } login
                    || login.Sequence != _lastCharacterLifecycleSequence
                    || login.LoginSequence is not > 0 || login.LoginSequence > login.Sequence
                    || login.Player.CharacterName != session.Player.CharacterName || login.Player.Server != session.Player.Server)
                { HasIncompleteIdentity = true; continue; }
                if (scope.HasValue && session.Player.Server != scope) continue;
                if (ActiveDashboard is { } active && active.CharacterName == session.Player.CharacterName && active.Server == session.Player.Server)
                    values.Add(new(active.Id, session));
                else HasIncompleteIdentity = true;
            }
        }
        HasSequenceGap |= latestSequence > _lastSequence || latestLifecycle > _lastCharacterLifecycleSequence;
        _lastSequence = Math.Max(_lastSequence, latestSequence);
        _lastCharacterLifecycleSequence = Math.Max(_lastCharacterLifecycleSequence, latestLifecycle);
        _lastCaptureSequence = latestCapture;
        return new(values, discarded) { ConfirmedLogoutApplied = confirmed, LastDashboardRebuildCaptureSequence = rebuildSequence };
    }

    private static bool ValidPlayer(TrackingPlayerIdentity? player) => player is not null
        && !string.IsNullOrWhiteSpace(player.CharacterName) && AlbionServerDetectionStateMachine.IsKnown(player.Server);

    public void EndSessions(DateTime endedAtUtc)
    {
        if (ActiveDashboard is { } dashboard)
        {
            Replace(_dashboard, CharacterSessionLifecycle.End(dashboard, endedAtUtc)!);
        }

        if (ActiveGathering is { } gathering)
        {
            Replace(_gathering, CharacterSessionLifecycle.End(gathering, endedAtUtc)!);
        }
    }

    public bool ResetDashboard(DateTime startedAtUtc)
    {
        if (ActiveDashboard is not { } active)
        {
            return false;
        }

        _dashboard.Remove(active);
        ApplyDashboardTransition(CharacterSessionLifecycle.StartDashboard(
            null, active.CharacterName, active.Server, startedAtUtc));
        return true;
    }

    public bool ResetGathering(DateTime startedAtUtc)
    {
        if (ActiveGathering is not { } active)
        {
            return false;
        }

        _gathering.Remove(active);
        _gathering.Add(CharacterSessionLifecycle.ResetGathering(active, startedAtUtc)!);
        return true;
    }

    public bool DeleteDashboard(Guid sessionId)
        => sessionId != Guid.Empty && ActiveDashboard?.Id != sessionId
           && _dashboard.RemoveAll(x => x.Id == sessionId) > 0;

    public bool DeleteGathering(Guid sessionId)
        => ActiveGathering?.Id != sessionId && _gathering.RemoveAll(x => x.Id == sessionId) > 0;

    private void ApplyDashboardTransition(CharacterSessionTransition transition)
        => ApplyTransition(_dashboard, transition);

    private void ApplyGatheringTransition(CharacterSessionTransition transition)
        => ApplyTransition(_gathering, transition);

    private static void ApplyTransition(List<CharacterTrackingSession> sessions, CharacterSessionTransition transition)
    {
        if (!transition.Changed)
        {
            return;
        }

        if (transition.Previous is { } previous)
        {
            Replace(sessions, previous);
        }

        if (transition.Current is { } current)
        {
            sessions.Add(current);
        }
    }

    private static void Replace(List<CharacterTrackingSession> sessions, CharacterTrackingSession session)
        => sessions[sessions.FindIndex(x => x.Id == session.Id)] = session;
}
