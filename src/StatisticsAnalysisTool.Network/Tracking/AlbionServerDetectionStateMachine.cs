#nullable enable

namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record AlbionServerTransition(
    AlbionServerLocation Previous,
    AlbionServerLocation Current,
    DateTimeOffset ObservedAt);

public sealed class AlbionServerDetectionStateMachine
{
    public static readonly TimeSpan DefaultStabilityDuration =
        TimeSpan.FromSeconds(5);

    private readonly object _sync = new();
    private readonly TimeSpan _stabilityDuration;
    private AlbionServerLocation _candidate;
    private DateTimeOffset? _candidateFirstSeenAt;

    public AlbionServerDetectionStateMachine(
        TimeSpan? stabilityDuration = null)
    {
        _stabilityDuration =
            stabilityDuration ?? DefaultStabilityDuration;
        if (_stabilityDuration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stabilityDuration));
        }
    }

    public AlbionServerLocation Current { get; private set; }

    public AlbionServerLocation Candidate
    {
        get
        {
            lock (_sync)
            {
                return _candidate;
            }
        }
    }

    public DateTimeOffset? LastServerPacketObservedAt { get; private set; }

    public AlbionServerTransition? Observe(
        AlbionServerLocation detected,
        DateTimeOffset observedAt)
    {
        if (!IsKnown(detected))
        {
            return null;
        }

        lock (_sync)
        {
            LastServerPacketObservedAt = observedAt;
            if (Current == detected)
            {
                ClearCandidate();
                return null;
            }

            if (IsKnown(Current))
            {
                var previous = Current;
                Current = AlbionServerLocation.Unknown;
                _candidate = detected;
                _candidateFirstSeenAt = observedAt;
                return new AlbionServerTransition(
                    previous,
                    Current,
                    observedAt);
            }

            if (_candidate != detected)
            {
                _candidate = detected;
                _candidateFirstSeenAt = observedAt;
                return null;
            }

            if (observedAt - _candidateFirstSeenAt
                < _stabilityDuration)
            {
                return null;
            }

            var prior = Current;
            Current = detected;
            ClearCandidate();
            return new AlbionServerTransition(
                prior,
                Current,
                observedAt);
        }
    }

    private void ClearCandidate()
    {
        _candidate = AlbionServerLocation.Unknown;
        _candidateFirstSeenAt = null;
    }

    public static bool IsKnown(AlbionServerLocation server)
    {
        return server is AlbionServerLocation.America
            or AlbionServerLocation.Asia
            or AlbionServerLocation.Europe;
    }
}
