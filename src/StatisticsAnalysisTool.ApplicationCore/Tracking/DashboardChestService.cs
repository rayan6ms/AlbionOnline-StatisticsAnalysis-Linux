using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class DashboardChestService
{
    private readonly DashboardChestStore _store;
    private readonly List<DashboardChestRecord> _records;
    private readonly HashSet<(DateTimeOffset CaptureStartedAt, long Sequence)> _eventIds;

    public DashboardChestService(DashboardChestStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _records = _store.Load().ToList();
        _eventIds = _records
            .Select(x => (x.CaptureStartedAt, x.Sequence))
            .ToHashSet();
    }

    public DashboardChestSnapshot Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var captureStartedAt = snapshot.CaptureStartedAt;
        var player = snapshot.CurrentPlayer;
        var addedRecords = new List<DashboardChestRecord>();
        if (captureStartedAt is not null
            && player is not null
            && player.Server != AlbionServerLocation.Unknown)
        {
            foreach (var chestEvent in snapshot.ChestEvents ?? [])
            {
                var eventId = (captureStartedAt.Value, chestEvent.Sequence);
                if (!_eventIds.Add(eventId))
                {
                    continue;
                }

                var record = new DashboardChestRecord(
                    captureStartedAt.Value,
                    chestEvent.Sequence,
                    chestEvent.OpenedAt,
                    chestEvent.Server == AlbionServerLocation.Unknown
                        ? player.Server
                        : chestEvent.Server,
                    DashboardChestClassifier.GetRarity(chestEvent.UniqueName),
                    DashboardChestClassifier.GetType(chestEvent.UniqueName),
                    chestEvent.OpenedBy);
                _records.Add(record);
                addedRecords.Add(record);
            }
        }

        if (addedRecords.Count > 0 && !_store.Save(_records))
        {
            foreach (var record in addedRecords)
            {
                _records.Remove(record);
                _eventIds.Remove((record.CaptureStartedAt, record.Sequence));
            }
        }

        return CreateSnapshot(player, now ?? DateTimeOffset.UtcNow);
    }

    public DashboardChestSnapshot CreateSnapshot(
        TrackingPlayerIdentity? player,
        DateTimeOffset now)
    {
        if (player?.CharacterGuid is not { } characterGuid)
        {
            return DashboardChestSnapshot.Empty;
        }

        return new DashboardChestSnapshot(
            DashboardChestClassifier.DisplayTypes
                .Select(type => DashboardChestSnapshot.CreateCategory(
                    type,
                    rarity => CreateCounts(
                        player.Server,
                        characterGuid,
                        type,
                        rarity,
                        now)))
                .ToArray());
    }

    private DashboardChestPeriodCounts CreateCounts(
        AlbionServerLocation server,
        Guid characterGuid,
        DashboardChestType type,
        DashboardChestRarity rarity,
        DateTimeOffset now)
    {
        var matching = _records.Where(x =>
            x.Server == server
            && x.Type == type
            && x.Rarity == rarity
            && x.OpenedBy.Contains(characterGuid));
        var today = now.UtcDateTime.Date;

        return new DashboardChestPeriodCounts(
            matching.Count(x => x.OpenedAt.UtcDateTime.Date > today.AddDays(-7)),
            matching.Count(x => x.OpenedAt.UtcDateTime.Date > today.AddDays(-30)),
            matching.Count(x => x.OpenedAt.UtcDateTime.Date > today.AddDays(-365)));
    }
}
