namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingDashboardDungeonEventKind { Join, ExitDiscovered, ExitSelected, PointOfInterest }
public sealed record TrackingDashboardDungeonLocation(string Index, string InstanceName);

/// <summary>Current v10 packet inputs. Independent of the preserved v9 Dungeon stream.</summary>
public sealed record TrackingDashboardDungeonEvent(long Sequence, long CaptureSequence,
    TrackingDashboardDungeonEventKind Kind, TrackingDashboardDungeonLocation Location)
{
    public string JoinMapIndex { get; init; }
    public TrackingJoinParentClusters JoinParents { get; init; }
    public TrackingWorldPosition Position { get; init; }
    public int ObjectId { get; init; }
    public string UniqueName { get; init; }
    public string DungeonType { get; init; }
    public int Level { get; init; } = -1;
    public bool IsAlreadyEntered { get; init; }
    public bool IsLootChest { get; init; }
    public bool HasIncompleteEvidence { get; init; }
    public DateTimeOffset? ObservedAt { get; init; }
}

internal sealed class TrackingDashboardDungeonAccumulator
{
    public const int MaximumEvents = 8192;
    private readonly Queue<TrackingDashboardDungeonEvent> _events = new();
    private long _sequence;
    public long LatestSequence => _sequence;
    public IReadOnlyList<TrackingDashboardDungeonEvent> Snapshot() => Array.AsReadOnly(_events.ToArray());

    public void Add(ResponsePacket packet, long capture, TrackingDashboardLocation location, DateTimeOffset? observedAt = null)
    {
        if ((OperationCodes) packet.OperationCode != OperationCodes.Join) return;
        var p = packet.Parameters;
        Enqueue(new(++_sequence, capture, TrackingDashboardDungeonEventKind.Join, Location(location))
        {
            JoinMapIndex = String(p, 8),
            JoinParents = new(JoinClusterResolver.GetClusterIndex(p, 65), JoinClusterResolver.GetClusterIndex(p, 66)),
            Position = Position(p.GetValueOrDefault((byte)64), out var incomplete),
            HasIncompleteEvidence = incomplete || HasNull(p, 2, 8, 58),
            ObservedAt = observedAt
        });
    }

    public void Add(RequestPacket packet, long capture, TrackingDashboardLocation location, DateTimeOffset? observedAt = null)
    {
        var key = (OperationCodes) packet.OperationCode switch
        { OperationCodes.ExitEnterStart => 1, OperationCodes.ChangeCluster => 0, _ => -1 };
        if (key < 0) return;
        Enqueue(new(++_sequence, capture, TrackingDashboardDungeonEventKind.ExitSelected, Location(location))
        { ObjectId = Int(packet.Parameters.GetValueOrDefault((byte)key)), ObservedAt = observedAt });
    }

    public void Add(EventPacket packet, long capture, TrackingDashboardLocation location, DateTimeOffset? observedAt = null)
    {
        var code = (EventCodes) packet.EventCode; var p = packet.Parameters;
        if (code == EventCodes.NewRandomDungeonExit)
        {
            Enqueue(new(++_sequence, capture, TrackingDashboardDungeonEventKind.ExitDiscovered, Location(location))
            {
                ObjectId = Int(p.GetValueOrDefault((byte)0)),
                Position = Position(p.GetValueOrDefault((byte)1), out var incomplete),
                UniqueName = String(p, 3) ?? string.Empty, DungeonType = String(p, 4) ?? string.Empty,
                Level = p.ContainsKey(9) ? Int(p[9]) : -1,
                IsAlreadyEntered = TrackingPacketValueConverter.ToBool(p.GetValueOrDefault((byte)10)),
                HasIncompleteEvidence = incomplete || HasNull(p, 3, 4),
                ObservedAt = observedAt
            });
        }
        else if (code is EventCodes.NewLootChest or EventCodes.NewShrine or EventCodes.NewHellDungeonRoomShrineObject)
        {
            var name = String(p, code == EventCodes.NewHellDungeonRoomShrineObject ? (byte)4 : (byte)3);
            if (code == EventCodes.NewLootChest && !string.IsNullOrWhiteSpace(name)
                && name.StartsWith("HD_DEMON_", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(String(p, 4))) name = String(p, 4);
            // These WPF POI constructors use int.TryParse(ToString), unlike exit/selection ObjectToInt.
            int.TryParse(String(p, 0), out var id);
            Enqueue(new(++_sequence, capture, TrackingDashboardDungeonEventKind.PointOfInterest, Location(location))
            { ObjectId = id, UniqueName = name, IsLootChest = code == EventCodes.NewLootChest,
                HasIncompleteEvidence = HasNull(p, 0, 3, 4), ObservedAt = observedAt });
        }
    }

    private void Enqueue(TrackingDashboardDungeonEvent value)
    {
        _events.Enqueue(value);
        while (_events.Count > MaximumEvents) _events.Dequeue();
    }
    private static string String(Dictionary<byte, object> p, byte key) => p.GetValueOrDefault(key)?.ToString();
    private static TrackingDashboardDungeonLocation Location(TrackingDashboardLocation source)
        => new(source.Index, source.InstanceName);
    private static bool HasNull(Dictionary<byte, object> p, params byte[] keys)
        => keys.Any(key => p.TryGetValue(key, out var value) && value is null);
    private static int Int(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x when x <= int.MaxValue => (int)x,
        long x when x is >= int.MinValue and <= int.MaxValue => (int)x, _ => 0 };
    private static TrackingWorldPosition Position(object value, out bool incomplete)
    {
        incomplete = false;
        try
        {
            return value switch
            {
                float[] { Length: >= 2 } x => new(x[0], x[1]),
                double[] { Length: >= 2 } x => new((float)x[0], (float)x[1]),
                object[] { Length: >= 2 } x => new(Convert.ToSingle(x[0]), Convert.ToSingle(x[1])),
                _ => null
            };
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
        { incomplete = true; return null; }
    }
}
