using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

internal static class DashboardStorageFixtures
{
    internal static readonly DateTimeOffset Start = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    internal static readonly TrackingPlayerIdentity Alice = new("Alice", AlbionServerLocation.Europe);
    internal static readonly TrackingPlayerIdentity Bob = new("Bob", AlbionServerLocation.Europe);
    internal static DashboardSessionRecordFile File(Guid? id = null, DateTime? start = null, DateTime? end = null, double value = 10)
    {
        var session = new DashboardSessionRecord { Id = id ?? Guid.NewGuid(), StartedAtUtc = start ?? Start.UtcDateTime,
            EndedAtUtc = end, CharacterName = "Alice", ServerLocation = AlbionServerLocation.Europe };
        return new() { Session = session, Entries = [new() { SessionId = session.Id, OccurredAtUtc = session.StartedAtUtc.AddSeconds(2), Value = value }] };
    }
    internal static DashboardReplayStorageState State(params DashboardSessionRecordFile[] files) => new()
    {
        Revision = Guid.NewGuid(), Server = AlbionServerLocation.Europe,
        Replay = new(Start, 2, files.Select(x => x.Session.ToSession()).ToArray(), [], false, false)
    };
    internal static TrackingSessionEvent Join(long sequence, TrackingPlayerIdentity? player = null)
        => new(sequence, Start.AddSeconds(sequence), TrackingSessionEventKind.MapChanged)
        { Player = player ?? Alice, Server = (player ?? Alice).Server, Zone = new("1001", "1001") };
    internal static TrackingSessionEvent Value(long sequence, TrackingPlayerIdentity? player = null, TrackingSessionValueKind kind = TrackingSessionValueKind.Fame)
        => new(sequence, Start.AddSeconds(sequence), TrackingSessionEventKind.ValueGained, kind, 10)
        { Player = player ?? Alice, Server = (player ?? Alice).Server };
    internal static TrackingPacketSnapshot Snapshot(params TrackingSessionEvent[] events)
        => new(Start.AddMinutes(1), 0, 0, 0, [], [], [], [], [])
        { CaptureStartedAt = Start, CurrentPlayer = events.LastOrDefault()?.Player ?? Alice,
            SessionEvents = events, LatestSessionEventSequence = events.Select(x => x.Sequence).DefaultIfEmpty(0).Max() };
    internal sealed class DirectoryScope : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"albion-dashboard-store-{Guid.NewGuid():N}");
        internal DirectoryScope() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
