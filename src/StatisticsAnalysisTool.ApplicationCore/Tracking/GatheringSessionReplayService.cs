using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record GatheringSessionAttribution(Guid SessionId, string CharacterName,
    DateTimeOffset CaptureStartedAt, long ResourceBoundarySequence, TrackingGatheringEvent Event)
{
    public TrackingFishingCompletion? Completion { get; init; }
    public IReadOnlyList<TrackingGatheringEvent> FishingItems { get; init; } = [];
}

public sealed record GatheringSessionReplayCheckpoint(DateTimeOffset? CaptureStartedAt,
    long LastLifecycleSequence, long LastGatheringSequence, long LastCaptureSequence,
    IReadOnlyList<CharacterTrackingSession> Sessions, long? ActiveLoginSequence,
    long ResourceBoundarySequence, long FishingResetCaptureSequence, bool HasSequenceGap, bool HasIncompleteIdentity)
{
    public bool LastLifecycleWasLogout { get; init; }
    public long LastFishingCompletionSequence { get; init; }
}

/// <summary>
/// Dormant ordering/ownership boundary. Grouped rows, persistence, commands and
/// statistics belong to the following host slice. Call through a serialized host.
/// </summary>
public sealed class GatheringSessionReplayService
{
    private readonly AlbionServerLocation _server;
    private readonly List<CharacterTrackingSession> _sessions = [];
    private DateTimeOffset? _capture;
    private long _lastLifecycle;
    private long _lastGathering;
    private long _lastCompletion;
    private long _lastCapture;
    private long? _activeLogin;
    private long _resourceBoundary;
    private long _fishingResetBoundary;
    private bool _loggedOut;

    public GatheringSessionReplayService(AlbionServerLocation server)
    {
        if (!AlbionServerDetectionStateMachine.IsKnown(server)) throw new ArgumentOutOfRangeException(nameof(server));
        _server = server;
    }

    public bool HasSequenceGap { get; private set; }
    public bool HasIncompleteIdentity { get; private set; }
    public CharacterTrackingSession? ActiveSession => _sessions.LastOrDefault(x => x.EndedAtUtc is null);
    public IReadOnlyList<CharacterTrackingSession> Sessions => _sessions.ToArray();
    public GatheringSessionReplayCheckpoint CreateCheckpoint() => new(_capture, _lastLifecycle, _lastGathering,
        _lastCapture, Sessions, _activeLogin, _resourceBoundary, _fishingResetBoundary, HasSequenceGap, HasIncompleteIdentity)
    { LastLifecycleWasLogout = _loggedOut, LastFishingCompletionSequence = _lastCompletion };

    public void Restore(GatheringSessionReplayCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        var sessionCheckpoint = new CharacterSessionReplayCheckpoint(checkpoint.CaptureStartedAt, 0, [], checkpoint.Sessions,
            checkpoint.HasSequenceGap, checkpoint.HasIncompleteIdentity);
        if (!CharacterSessionReplayService.IsValidCheckpoint(sessionCheckpoint)
            || checkpoint.Sessions.Any(x => x.Server != _server)
            || checkpoint.LastLifecycleSequence < 0 || checkpoint.LastGatheringSequence < 0 || checkpoint.LastCaptureSequence < 0
            || checkpoint.LastFishingCompletionSequence < 0
            || checkpoint.ResourceBoundarySequence < 0 || checkpoint.ResourceBoundarySequence > checkpoint.LastLifecycleSequence
            || checkpoint.FishingResetCaptureSequence < 0 || checkpoint.FishingResetCaptureSequence > checkpoint.LastCaptureSequence
            || checkpoint.ActiveLoginSequence is <= 0 || checkpoint.ActiveLoginSequence > checkpoint.LastLifecycleSequence
            || checkpoint.ActiveLoginSequence.HasValue && !checkpoint.Sessions.Any(x => x.EndedAtUtc is null)
            || checkpoint.LastLifecycleWasLogout && checkpoint.Sessions.Any(x => x.EndedAtUtc is null)
            || checkpoint.CaptureStartedAt is null && (checkpoint.LastLifecycleSequence != 0 || checkpoint.LastGatheringSequence != 0
                || checkpoint.LastCaptureSequence != 0 || checkpoint.LastFishingCompletionSequence != 0))
            throw new ArgumentException("Invalid Gathering replay checkpoint.", nameof(checkpoint));
        _sessions.Clear(); _sessions.AddRange(checkpoint.Sessions);
        _capture = checkpoint.CaptureStartedAt; _lastLifecycle = checkpoint.LastLifecycleSequence;
        _lastGathering = checkpoint.LastGatheringSequence; _lastCapture = checkpoint.LastCaptureSequence;
        _lastCompletion = checkpoint.LastFishingCompletionSequence;
        _activeLogin = checkpoint.ActiveLoginSequence; _resourceBoundary = checkpoint.ResourceBoundarySequence;
        _fishingResetBoundary = checkpoint.FishingResetCaptureSequence;
        HasSequenceGap = checkpoint.HasSequenceGap; HasIncompleteIdentity = checkpoint.HasIncompleteIdentity;
        _loggedOut = checkpoint.LastLifecycleWasLogout;
    }

    public IReadOnlyList<GatheringSessionAttribution> Apply(TrackingPacketSnapshot snapshot, string? mainTrackingCharacterName = null,
        Func<TrackingCharacterLifecycleEvent, bool?>? mapTrackingAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var result = new List<GatheringSessionAttribution>();
        if (snapshot.CaptureStartedAt is not { } capture || snapshot.LatestCaptureSequence is not { } latestCapture
            || snapshot.LatestCharacterLifecycleSequence is not { } latestLifecycle)
        { HasIncompleteIdentity = true; return result; }
        if (_capture is { } prior && capture < prior) return result;
        if (_capture != capture)
        {
            // Helper restart alone is not a game logout. Fresh Join must reestablish ownership.
            _capture = capture; _lastLifecycle = _lastGathering = _lastCompletion = _lastCapture = _resourceBoundary = _fishingResetBoundary = 0;
            _activeLogin = null;
            _loggedOut = false;
        }
        if (latestCapture < _lastCapture || latestLifecycle < _lastLifecycle) return result;
        var latestGathering = snapshot.LatestGatheringEventSequence ?? 0;
        var latestCompletion = snapshot.LatestFishingCompletionSequence ?? 0;
        if (latestGathering < _lastGathering || latestCompletion < _lastCompletion) return result;
        if (latestCapture < 0 || latestLifecycle < 0 || latestGathering < 0 || latestCompletion < 0)
        { HasIncompleteIdentity = true; return result; }
        var lifecycles = snapshot.CharacterLifecycleEvents.ToList();
        if (snapshot.LatestCharacterLifecycleEvent is { } retained && lifecycles.All(x => x.Sequence != retained.Sequence))
            lifecycles.Add(retained);
        var fishByCompletion = snapshot.GatheringEvents.Where(x => x.FishingCompletionSequence is not null)
            .ToLookup(x => x.FishingCompletionSequence!.Value);
        var ordered = lifecycles.Where(x => x.Sequence > _lastLifecycle && x.Sequence <= latestLifecycle)
            .Select(x => (Order: x.CaptureSequence, Lifecycle: (TrackingCharacterLifecycleEvent?) x,
                Gathering: (TrackingGatheringEvent?) null, Completion: (TrackingFishingCompletion?) null))
            .Concat(snapshot.GatheringEvents.Where(x => x.Sequence > _lastGathering && x.Sequence <= latestGathering
                    && x.FishingCompletionSequence is null)
                .Select(x => (Order: x.CaptureSequence ?? 0, Lifecycle: (TrackingCharacterLifecycleEvent?) null,
                    Gathering: (TrackingGatheringEvent?) x, Completion: (TrackingFishingCompletion?) null)))
            .Concat(snapshot.FishingCompletions.Where(x => x.Sequence > _lastCompletion && x.Sequence <= latestCompletion)
                .Select(x => (Order: x.Context?.CaptureSequence ?? 0, Lifecycle: (TrackingCharacterLifecycleEvent?) null,
                    Gathering: (TrackingGatheringEvent?) null, Completion: (TrackingFishingCompletion?) x)))
            .OrderBy(x => x.Order).ThenBy(x => x.Lifecycle is null ? 1 : 0).ToArray();
        foreach (var item in ordered)
        {
            if (item.Lifecycle is { } lifecycle)
            {
                if (lifecycle.Sequence <= _lastLifecycle) continue;
                var previousLogin = _activeLogin;
                if (lifecycle.Sequence != _lastLifecycle + 1) { HasSequenceGap = true; _activeLogin = null; }
                _lastLifecycle = lifecycle.Sequence;
                if (item.Order <= _lastCapture || item.Order <= 0 || item.Order > latestCapture || !Enum.IsDefined(lifecycle.Kind)
                    || lifecycle.LoginSequence is <= 0 || lifecycle.LoginSequence > lifecycle.Sequence)
                { HasIncompleteIdentity = true; _activeLogin = null; continue; }
                var player = lifecycle.Player;
                if (lifecycle.Kind == TrackingCharacterLifecycleKind.LogoutConfirmed)
                {
                    if (player is null || !AlbionServerDetectionStateMachine.IsKnown(player.Server) || player.Server == _server)
                    {
                        if (player is null || !AlbionServerDetectionStateMachine.IsKnown(player.Server)) HasIncompleteIdentity = true;
                        End(lifecycle.ObservedAt.UtcDateTime); _loggedOut = true;
                    }
                    continue;
                }
                _loggedOut = false;
                var raw = lifecycle.RawJoinPlayer;
                if (raw is not null && (string.IsNullOrWhiteSpace(raw.CharacterName) ? player is not null : raw != player))
                { HasIncompleteIdentity = true; _activeLogin = null; continue; }
                var joinServer = raw?.Server ?? player?.Server;
                var mapEvidenceComplete = true;
                if (AlbionServerDetectionStateMachine.IsKnown(joinServer ?? AlbionServerLocation.Unknown) && joinServer == _server)
                {
                    // An empty configured filter is a caller assertion; a restricted
                    // filter requires the actual local-entity policy at this phase.
                    var allowed = mapTrackingAllowed is not null ? mapTrackingAllowed(lifecycle)
                        : string.IsNullOrEmpty(mainTrackingCharacterName) ? true : (bool?)null;
                    if (allowed is null) { HasIncompleteIdentity = true; mapEvidenceComplete = false; }
                    else if (allowed.Value) _resourceBoundary = lifecycle.Sequence;
                }
                if (raw is not null && string.IsNullOrWhiteSpace(raw.CharacterName)
                    && AlbionServerDetectionStateMachine.IsKnown(raw.Server))
                {
                    if (raw.Server != _server) End(lifecycle.ObservedAt.UtcDateTime);
                    if (!mapEvidenceComplete) _activeLogin = null;
                    // Rejected StartSession does not clear the existing session/fish.
                    // Retain ownership for the next proven valid Join; blank payloads
                    // themselves remain unavailable to materialization.
                    continue;
                }
                if (player is null || string.IsNullOrWhiteSpace(player.CharacterName)
                    || !AlbionServerDetectionStateMachine.IsKnown(player.Server) || lifecycle.LoginSequence is not > 0
                    || lifecycle.LoginSequence > lifecycle.Sequence)
                { HasIncompleteIdentity = true; _activeLogin = null; continue; }
                if (player.Server != _server) { End(lifecycle.ObservedAt.UtcDateTime); continue; }
                if (previousLogin.HasValue && previousLogin != lifecycle.LoginSequence)
                    End((lifecycle.ReceivedAtUtc ?? lifecycle.ObservedAt).UtcDateTime);
                var transition = CharacterSessionLifecycle.StartGathering(ActiveSession, player.CharacterName,
                    (lifecycle.ReceivedAtUtc ?? lifecycle.ObservedAt).UtcDateTime, server: _server);
                if (transition.Changed)
                {
                    if (transition.Previous is { } previous) Replace(previous);
                    _sessions.Add(transition.Current!);
                }
                _activeLogin = mapEvidenceComplete ? lifecycle.LoginSequence : null;
            }
            else
            {
                var gathering = item.Gathering;
                IReadOnlyList<TrackingGatheringEvent> fish = [];
                if (item.Completion is { } completion)
                {
                    if (completion.Sequence <= _lastCompletion) continue;
                    HasSequenceGap |= completion.Sequence != _lastCompletion + 1;
                    _lastCompletion = completion.Sequence;
                    if (completion.Context is null || completion.ItemCount is < 0 or > 8192
                        || completion.FirstGatheringSequence <= 0
                        || completion.FirstGatheringSequence > long.MaxValue - completion.ItemCount)
                    { HasIncompleteIdentity = true; continue; }
                    var last = completion.FirstGatheringSequence + completion.ItemCount - 1;
                    if (last > latestGathering || completion.FirstGatheringSequence != _lastGathering + 1)
                    { HasSequenceGap = true; _lastGathering = Math.Max(_lastGathering, Math.Min(last, latestGathering)); continue; }
                    _lastGathering = last;
                    fish = fishByCompletion[completion.Sequence].OrderBy(x => x.Sequence).ToArray();
                    if (!IsCompleteBatch(completion, fish))
                    { HasSequenceGap = true; continue; }
                    gathering = completion.Context;
                }
                else if (gathering is not null)
                {
                    if (gathering.Sequence <= _lastGathering) continue;
                    HasSequenceGap |= gathering.Sequence != _lastGathering + 1;
                    _lastGathering = gathering.Sequence;
                }
                if (gathering is null) continue;
                if (gathering.Player is { } foreign && foreign.Server != _server
                    && AlbionServerDetectionStateMachine.IsKnown(foreign.Server)) continue;
                if (_loggedOut && gathering.CharacterLifecycleSequence == _lastLifecycle) continue;
                if (gathering.HasBeenFished && gathering.FishingStartedCaptureSequence is > 0
                    && gathering.FishingStartedCaptureSequence <= _fishingResetBoundary) continue;
                if (item.Order <= _lastCapture || item.Order <= 0 || item.Order > latestCapture
                    || gathering.CharacterLifecycleSequence != _lastLifecycle
                    || gathering.LoginSequence != _activeLogin || _activeLogin is null
                    || gathering.Player is not { } player || ActiveSession is not { } active
                    || player.CharacterName != active.CharacterName || player.Server != _server
                    || gathering.CompletedAt is null || gathering.SessionZone is null)
                { HasIncompleteIdentity = true; continue; }
                if (gathering.HasBeenFished && (gathering.FishingStartedCaptureSequence is not > 0
                    || gathering.FishingStartedCaptureSequence > gathering.CaptureSequence
                    || gathering.FishingStartedLoginSequence is not > 0))
                { HasIncompleteIdentity = true; continue; }
                if (gathering.HasBeenFished && gathering.FishingStartedLoginSequence != _activeLogin)
                    continue; // cast belonged to a replaced/ended login; WPF clears that pending fish
                if (gathering.HasBeenFished && gathering.FishingStartedCaptureSequence <= _fishingResetBoundary) continue;
                result.Add(new(active.Id, active.CharacterName, capture, _resourceBoundary, gathering)
                    { Completion = item.Completion, FishingItems = fish });
            }
        }
        if (latestLifecycle > _lastLifecycle) { HasSequenceGap = true; _activeLogin = null; }
        HasSequenceGap |= latestGathering > _lastGathering;
        HasSequenceGap |= latestCompletion > _lastCompletion;
        _lastCompletion = Math.Max(_lastCompletion, latestCompletion);
        _lastLifecycle = Math.Max(_lastLifecycle, latestLifecycle);
        _lastGathering = Math.Max(_lastGathering, latestGathering);
        _lastCapture = latestCapture;
        return result;
    }

    internal static bool IsCompleteBatch(TrackingFishingCompletion completion, IReadOnlyList<TrackingGatheringEvent> fish)
        => completion.Sequence > 0 && completion.ItemCount is >= 0 and <= 8192
            && completion.FirstGatheringSequence > 0 && completion.FirstGatheringSequence <= long.MaxValue - completion.ItemCount
            && completion.Context is { Sequence: 0, ItemIndex: 0, HasBeenFished: true } context
            && context.FishingCompletionSequence == completion.Sequence && fish.Count == completion.ItemCount
            && !fish.Where((row, ordinal) => row.Sequence != completion.FirstGatheringSequence + ordinal
                || !Matches(completion, row, ordinal)).Any();

    private static bool Matches(TrackingFishingCompletion completion, TrackingGatheringEvent row, int ordinal)
    {
        var context = completion.Context;
        return row.HasBeenFished && row.FishingCompletionSequence == completion.Sequence && row.FishingItemOrdinal == ordinal
            && row.CaptureSequence == context.CaptureSequence && row.CharacterLifecycleSequence == context.CharacterLifecycleSequence
            && row.LoginSequence == context.LoginSequence && row.Player == context.Player && row.Server == context.Server
            && row.CharacterGuid == context.CharacterGuid && row.Zone == context.Zone && row.SessionZone == context.SessionZone
            && row.FishingStartedCaptureSequence == context.FishingStartedCaptureSequence
            && row.FishingStartedLoginSequence == context.FishingStartedLoginSequence && row.GatheredAt == context.GatheredAt
            && row.RowTimestampUtc == context.RowTimestampUtc && row.CompletedAt == context.CompletedAt
            && row.CompletedAtUtc == context.CompletedAtUtc && SameLocation(row.Location, context.Location)
            && row.ObjectId == unchecked(context.ObjectId + ordinal) && row.UserObjectId == -1
            && row.CollectorBonusAmount == 0 && row.PremiumBonusAmount == 0 && row.CurrentPossibleDegradationProcesses == 0;
    }

    private static bool SameLocation(TrackingGatheringLocation? left, TrackingGatheringLocation? right)
        => left is null ? right is null : right is not null && left.ClusterIndex == right.ClusterIndex
            && left.InstanceName == right.InstanceName && left.ChangeClusterMapIndex == right.ChangeClusterMapIndex
            && left.LostEarlierJoinContext == right.LostEarlierJoinContext
            && left.JoinedMapIndexes is not null && right.JoinedMapIndexes is not null
            && left.JoinedMapIndexes.SequenceEqual(right.JoinedMapIndexes, StringComparer.Ordinal);

    // Candidate mutations only. A future host must durably store rows/checkpoint before publishing these.
    public bool Reset(DateTime nowUtc)
    {
        if (ActiveSession is not { } active) return false;
        _sessions.Remove(active);
        _sessions.Add(CharacterSessionLifecycle.ResetGathering(active, nowUtc)!);
        _fishingResetBoundary = _lastCapture;
        return true;
    }

    public bool Delete(Guid sessionId) => ActiveSession?.Id != sessionId && _sessions.RemoveAll(x => x.Id == sessionId) > 0;

    internal void ResumeForHost(string characterName, DateTime nowUtc, long loginSequence)
    {
        if (_capture is null || _loggedOut || loginSequence <= 0 || loginSequence > _lastLifecycle || ActiveSession is not null)
            throw new InvalidOperationException("Gathering resume needs matching consumed login proof.");
        _sessions.Add(CharacterSessionLifecycle.StartGathering(null, characterName, nowUtc, server: _server).Current!);
        _activeLogin = loginSequence;
    }
    private void End(DateTime nowUtc)
    {
        if (ActiveSession is { } active) Replace(CharacterSessionLifecycle.End(active, nowUtc)!);
        _activeLogin = null;
    }
    private void Replace(CharacterTrackingSession session) => _sessions[_sessions.FindIndex(x => x.Id == session.Id)] = session;
}
