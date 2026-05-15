using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record CharacterTrackingSession(
    Guid Id,
    DateTime StartedAtUtc,
    string CharacterName,
    AlbionServerLocation Server,
    DateTime? EndedAtUtc = null);

public sealed record CharacterSessionTransition(
    CharacterTrackingSession? Previous,
    CharacterTrackingSession? Current,
    bool Changed);

/// <summary>Current WPF session rules; persistence and login validation belong to the host.</summary>
public static class CharacterSessionLifecycle
{
    public static CharacterSessionTransition StartDashboard(
        CharacterTrackingSession? active,
        string? characterName,
        AlbionServerLocation server,
        DateTime startedAtUtc,
        Guid? newSessionId = null)
    {
        characterName ??= string.Empty;
        if (active is not null
            && string.Equals(active.CharacterName, characterName, StringComparison.Ordinal)
            && active.Server == server)
        {
            return new(active, active, false);
        }

        // WPF StartSession uses the new login time verbatim when switching;
        // only an explicit EndSession clamps the end to the session start.
        return new(
            active is null ? null : active with { EndedAtUtc = startedAtUtc },
            Create(characterName, server, startedAtUtc, newSessionId),
            true);
    }

    public static CharacterSessionTransition StartGathering(
        CharacterTrackingSession? active,
        string? characterName,
        DateTime startedAtUtc,
        Guid? newSessionId = null,
        AlbionServerLocation server = AlbionServerLocation.Unknown)
    {
        // Gathering compares only the exact character name. Its host owns the
        // server-scoped collection, unlike Dashboard's explicit server key.
        if (string.IsNullOrWhiteSpace(characterName)
            || active is not null
            && string.Equals(active.CharacterName, characterName, StringComparison.Ordinal))
        {
            return new(active, active, false);
        }

        return new(
            End(active, startedAtUtc),
            Create(characterName, server, startedAtUtc, newSessionId),
            true);
    }

    public static CharacterTrackingSession? End(CharacterTrackingSession? active, DateTime endedAtUtc)
        => active is null ? null : active with
        {
            EndedAtUtc = endedAtUtc < active.StartedAtUtc ? active.StartedAtUtc : endedAtUtc
        };

    public static CharacterTrackingSession RecoverDashboard(
        CharacterTrackingSession session,
        IEnumerable<DateTime> entryTimesUtc)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(entryTimesUtc);
        return session.EndedAtUtc.HasValue
            ? session
            : End(session, entryTimesUtc.DefaultIfEmpty(session.StartedAtUtc).Max())!;
    }

    public static CharacterTrackingSession? ResetGathering(
        CharacterTrackingSession? active,
        DateTime startedAtUtc,
        Guid? newSessionId = null)
        => active is null ? null : Create(active.CharacterName, active.Server, startedAtUtc, newSessionId);

    private static CharacterTrackingSession Create(
        string characterName,
        AlbionServerLocation server,
        DateTime startedAtUtc,
        Guid? newSessionId)
    {
        var id = newSessionId ?? Guid.NewGuid();
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A new session must have a nonempty ID.", nameof(newSessionId));
        }

        return new(id, startedAtUtc, characterName, server);
    }
}
