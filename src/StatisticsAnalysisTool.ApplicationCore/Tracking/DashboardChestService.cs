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

        var today = now.UtcDateTime.Date;
        var cutoff7 = today.AddDays(-7);
        var cutoff30 = today.AddDays(-30);
        var cutoff365 = today.AddDays(-365);
        var counts = new Dictionary<(DashboardChestType Type, DashboardChestRarity Rarity), (int D7, int D30, int D365)>();

        for (var i = 0; i < _records.Count; i++)
        {
            var record = _records[i];
            if (record.Server != player.Server)
            {
                continue;
            }

            var openedDate = record.OpenedAt.UtcDateTime.Date;
            if (openedDate <= cutoff365)
            {
                continue;
            }

            if (!record.OpenedBy.Contains(characterGuid))
            {
                continue;
            }

            var key = (record.Type, record.Rarity);
            counts.TryGetValue(key, out var current);
            current.D365++;
            if (openedDate > cutoff30)
            {
                current.D30++;
                if (openedDate > cutoff7)
                {
                    current.D7++;
                }
            }

            counts[key] = current;
        }

        return new DashboardChestSnapshot(
            DashboardChestClassifier.DisplayTypes
                .Select(type => DashboardChestSnapshot.CreateCategory(
                    type,
                    rarity =>
                    {
                        counts.TryGetValue((type, rarity), out var c);
                        return new DashboardChestPeriodCounts(c.D7, c.D30, c.D365);
                    }))
                .ToArray());
    }
}
