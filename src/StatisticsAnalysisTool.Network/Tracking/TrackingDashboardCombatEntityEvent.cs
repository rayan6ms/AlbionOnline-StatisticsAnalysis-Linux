namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingDashboardCombatEntityEventKind
{ Join, NewCharacter, EquipmentChanged, Leave, Inspection, UnsupportedMutation }

public sealed record TrackingDashboardCombatPartyMember(Guid CharacterGuid, string Name);

/// <summary>Current EntityController inputs, separate from legacy Damage Meter state.</summary>
public sealed record TrackingDashboardCombatEntityEvent(long Sequence, long CaptureSequence,
    TrackingDashboardCombatEntityEventKind Kind)
{
    public DateTimeOffset? ReceivedAtUtc { get; init; }
    public long? ObjectId { get; init; }
    public Guid? CharacterGuid { get; init; }
    public Guid? InteractGuid { get; init; }
    public string Name { get; init; }
    // All ten slots, including zero/negative values, in current WPF order.
    public IReadOnlyList<int> EquipmentSlots { get; init; }
    // Additive numeric discriminators: older v2 readers keep UnsupportedMutation
    // rather than encountering a new string-enum value in an existing property.
    public int? SourceEventCode { get; init; }
    public int? SourceOperationCode { get; init; }
    public IReadOnlyList<TrackingDashboardCombatPartyMember> PartyMembers { get; init; }
    public bool HasIncompleteEvidence { get; init; }
}

internal sealed class TrackingDashboardCombatEntityAccumulator
{
    public const int MaximumEvents = 8192;
    private readonly Queue<TrackingDashboardCombatEntityEvent> _events = new();
    private long _sequence;
    private int _retainedPartyMembers;
    public long LatestSequence => _sequence;
    public IReadOnlyList<TrackingDashboardCombatEntityEvent> Snapshot() => Array.AsReadOnly(_events.ToArray());

    public void Add(ResponsePacket packet, long capture, DateTimeOffset? receipt)
    {
        var kind = (OperationCodes)packet.OperationCode switch
        {
            OperationCodes.Join => TrackingDashboardCombatEntityEventKind.Join,
            OperationCodes.GetCharacterEquipment => TrackingDashboardCombatEntityEventKind.Inspection,
            OperationCodes.ChangeCluster => TrackingDashboardCombatEntityEventKind.UnsupportedMutation,
            _ => (TrackingDashboardCombatEntityEventKind?)null
        };
        if (kind is null) return;
        var p = packet.Parameters;
        Enqueue(new(++_sequence, capture, kind.Value)
        {
            SourceOperationCode = packet.OperationCode,
            ReceivedAtUtc = receipt, ObjectId = Long(p.GetValueOrDefault((byte)0)),
            CharacterGuid = GuidValue(p.GetValueOrDefault((byte)1)),
            InteractGuid = GuidValue(p.GetValueOrDefault((byte)54)), Name = p.GetValueOrDefault((byte)2)?.ToString(),
            HasIncompleteEvidence = kind == TrackingDashboardCombatEntityEventKind.Join
                && p.Any(x => (x.Key is 0 or 1 or 2 or 54) && x.Value is null)
        });
    }

    public void Add(EventPacket packet, long capture, DateTimeOffset? receipt)
    {
        var kind = (EventCodes)packet.EventCode switch
        {
            EventCodes.NewCharacter => TrackingDashboardCombatEntityEventKind.NewCharacter,
            EventCodes.CharacterEquipmentChanged => TrackingDashboardCombatEntityEventKind.EquipmentChanged,
            EventCodes.Leave => TrackingDashboardCombatEntityEventKind.Leave,
            // New readers use the optional numeric code; old readers retain their gate.
            EventCodes.PartyJoined or EventCodes.PartyPlayerJoined or EventCodes.PartyPlayerLeft
                or EventCodes.PartyDisbanded or EventCodes.NewEquipmentItem
                or EventCodes.ActiveSpellEffectsUpdate => TrackingDashboardCombatEntityEventKind.UnsupportedMutation,
            _ => (TrackingDashboardCombatEntityEventKind?)null
        };
        if (kind is null) return;
        var p = packet.Parameters; var incomplete = false;
        var code = (EventCodes)packet.EventCode;
        var party = code == EventCodes.PartyJoined ? Party(p, out incomplete) : null;
        var slots = kind is TrackingDashboardCombatEntityEventKind.NewCharacter or TrackingDashboardCombatEntityEventKind.EquipmentChanged
            ? Slots(p.GetValueOrDefault(kind == TrackingDashboardCombatEntityEventKind.NewCharacter ? (byte)40 : (byte)2),
                kind == TrackingDashboardCombatEntityEventKind.NewCharacter, out incomplete) : null;
        Enqueue(new(++_sequence, capture, kind.Value)
        {
            SourceEventCode = packet.EventCode, PartyMembers = party,
            ReceivedAtUtc = receipt, ObjectId = Long(p.GetValueOrDefault((byte)0)),
            CharacterGuid = code == EventCodes.PartyPlayerJoined ? GuidValue(p.GetValueOrDefault((byte)1)) ?? Guid.Empty
                : GuidValue(p.GetValueOrDefault(code == EventCodes.PartyPlayerLeft ? (byte)1 : (byte)7)),
            Name = code == EventCodes.PartyPlayerJoined ? p.GetValueOrDefault((byte)2) as string ?? string.Empty
                : p.GetValueOrDefault((byte)1)?.ToString(),
            EquipmentSlots = slots, HasIncompleteEvidence = incomplete
                || kind != TrackingDashboardCombatEntityEventKind.UnsupportedMutation
                    && p.Any(x => (x.Key == 0 || kind == TrackingDashboardCombatEntityEventKind.NewCharacter && (x.Key is 1 or 7)) && x.Value is null)
        });
    }

    private void Enqueue(TrackingDashboardCombatEntityEvent value)
    {
        _events.Enqueue(value);
        _retainedPartyMembers += value.PartyMembers?.Count ?? 0;
        while (_events.Count > MaximumEvents || _retainedPartyMembers > MaximumEvents)
            _retainedPartyMembers -= _events.Dequeue().PartyMembers?.Count ?? 0;
    }
    private static IReadOnlyList<TrackingDashboardCombatPartyMember> Party(Dictionary<byte, object> p, out bool incomplete)
    {
        incomplete = false;
        if (!p.TryGetValue(8, out var guidInput) || !p.TryGetValue(9, out var nameInput)) return [];
        if (guidInput is byte[] bytes && bytes.Length / 16 > MaximumEvents
            || guidInput is object[] objects && objects.Length > MaximumEvents
            || nameInput is object[] names && names.Length > MaximumEvents)
        { incomplete = true; return []; }
        var guids = guidInput switch
        {
            byte[] x => Enumerable.Range(0, x.Length / 16).Select(i => new Guid(x.AsSpan(i * 16, 16))).ToArray(),
            object[] x => x.Select(GuidValue).Where(g => g.HasValue).Select(g => g.GetValueOrDefault()).ToArray(), _ => []
        };
        var usernames = nameInput switch
        { string[] x => x.ToArray(), object[] x => x.Select(n => n?.ToString() ?? string.Empty).ToArray(), _ => [] };
        var members = new Dictionary<Guid, string>();
        for (var i = 0; i < Math.Min(guids.Length, usernames.Length); i++)
            if (guids[i] != Guid.Empty && !string.IsNullOrWhiteSpace(usernames[i])) members[guids[i]] = usernames[i];
        return Array.AsReadOnly(members.Select(x => new TrackingDashboardCombatPartyMember(x.Key, x.Value)).ToArray());
    }
    private static IReadOnlyList<int> Slots(object value, bool discovery, out bool incomplete)
    {
        incomplete = false;
        // Discovery accepts byte/short/int arrays and indexes ten required slots.
        // Equipment changes accept only short/int and default missing slots to zero.
        var ids = value switch
        {
            byte[] x when discovery => x.Select(v => (int)v).ToArray(),
            short[] x => x.Select(v => (int)v).ToArray(), int[] x => x.ToArray(), _ => []
        };
        if (discovery && (value is byte[] or short[] or int[]) && ids.Length < 10) incomplete = true;
        return Array.AsReadOnly(Enumerable.Range(0, 10).Select(i => i < ids.Length ? ids[i] : 0).ToArray());
    }
    private static long? Long(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null };
    private static Guid? GuidValue(object value)
    {
        try { return value is System.Collections.IEnumerable values ? new Guid(values.OfType<byte>().ToArray()) : null; }
        catch (ArgumentException) { return null; }
    }
}
