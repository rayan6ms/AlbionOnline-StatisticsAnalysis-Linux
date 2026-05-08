namespace StatisticsAnalysisTool.Network.Tracking;

// Separate additive stream: existing v2 SessionEvents keep their kinds and semantics.
public enum TrackingCharacterLifecycleKind { Joined, LogoutConfirmed }

public sealed record TrackingCharacterLifecycleEvent(
    long Sequence, long CaptureSequence, DateTimeOffset ObservedAt,
    TrackingCharacterLifecycleKind Kind, long? LoginSequence,
    TrackingPlayerIdentity Player, TrackingZoneIdentity Zone)
{
    public DateTimeOffset? ReceivedAtUtc { get; init; }
    // Presence attests the decoded raw Join name, including null/empty/whitespace.
    // Player remains unavailable for blank names; old messages omit this proof.
    public TrackingPlayerIdentity RawJoinPlayer { get; init; }
}

internal sealed class TrackingCharacterLifecycleAccumulator(int maximumRetainedEvents)
{
    private readonly Queue<TrackingCharacterLifecycleEvent> _events = new();
    private DateTimeOffset? _logoutStartedAt;
    private DateTimeOffset? _lastServerPacket;
    private TrackingPlayerIdentity _sessionPlayer;
    private long? _loginSequence;
    public long LatestSequence { get; private set; }
    public TrackingCharacterLifecycleEvent Latest { get; private set; }

    public void Join(TrackingPlayerIdentity player, TrackingPlayerIdentity rawPlayer, TrackingZoneIdentity zone,
        long captureSequence, DateTimeOffset observedAt, DateTimeOffset receivedAt)
    {
        CancelLogout();
        if (player is not null)
        {
            var sameLogin = _sessionPlayer is not null && _sessionPlayer.CharacterName == player.CharacterName
                && _sessionPlayer.Server == player.Server;
            if (!sameLogin) _loginSequence = LatestSequence + 1;
            _sessionPlayer = player;
        }
        // WPF rejects a blank StartSession without replacing the active session/fish.
        Append(new(++LatestSequence, captureSequence, observedAt, TrackingCharacterLifecycleKind.Joined, _loginSequence, player, zone)
        { ReceivedAtUtc = receivedAt, RawJoinPlayer = rawPlayer });
    }

    public void BeginLogout(DateTimeOffset observedAt) => _logoutStartedAt = observedAt;
    public void CancelLogout() => _logoutStartedAt = null;
    public void ObserveServerPacket(DateTimeOffset observedAt)
    {
        if (_lastServerPacket is null || observedAt > _lastServerPacket) _lastServerPacket = observedAt;
    }

    public bool CanConfirm(DateTimeOffset now)
        => _logoutStartedAt is { } start && CharacterLogoutRules.IsConfirmed(
            now.UtcDateTime, start.UtcDateTime, _lastServerPacket?.UtcDateTime ?? DateTime.MinValue);

    public void Confirm(long captureSequence, DateTimeOffset observedAt)
    {
        CancelLogout();
        Append(new(++LatestSequence, captureSequence, observedAt, TrackingCharacterLifecycleKind.LogoutConfirmed,
            Latest?.LoginSequence, _sessionPlayer ?? Latest?.Player, Latest?.Zone));
        _sessionPlayer = null; _loginSequence = null;
    }

    public IReadOnlyList<TrackingCharacterLifecycleEvent> Snapshot() => _events.ToArray();
    private void Append(TrackingCharacterLifecycleEvent value)
    {
        Latest = value;
        _events.Enqueue(value);
        while (_events.Count > maximumRetainedEvents) _events.Dequeue();
    }
}
