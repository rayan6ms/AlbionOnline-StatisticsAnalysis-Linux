using System.Collections;

namespace StatisticsAnalysisTool.Network.Tracking;

/// <summary>Current Loot/Treasure correlation; independent of the older Logging/chest streams.</summary>
internal sealed class TrackingDashboardLootAccumulator
{
    private const int MaximumStates = 32768;
    private readonly Dictionary<long, string> _bodies = [];
    private readonly Dictionary<long, TrackingDashboardLootCandidate> _items = [];
    private readonly HashSet<long> _recorded = [];
    private readonly Dictionary<int, (string Name, int Rarity, bool Scanned)> _chests = [];
    private long? _containerObject;
    private Guid _containerGuid;
    private IReadOnlyList<long> _slots = [];
    private Guid? _interact, _localGuid;
    private string _name;
    private bool _lost;
    private bool _containerLost;

    public void Add(ResponsePacket packet)
    {
        if ((OperationCodes)packet.OperationCode != OperationCodes.Join) return;
        var p = packet.Parameters;
        _name = p.GetValueOrDefault((byte)2)?.ToString();
        _interact = GuidValue(p.GetValueOrDefault((byte)54));
        _localGuid = GuidValue(p.GetValueOrDefault((byte)1));
        // SetAndResetValues runs after the allowed Join. Disallowed epochs are
        // discarded by the host's main-character gate before any candidate resolves.
        _bodies.Clear(); _items.Clear(); _recorded.Clear(); _chests.Clear(); _lost = false;
        // WPF deliberately retains the current container across this reset.
    }

    public TrackingDashboardLootBatch Add(EventPacket packet)
    {
        var p = packet.Parameters;
        switch ((EventCodes)packet.EventCode)
        {
            case EventCodes.NewLoot:
                if (Long(p.GetValueOrDefault((byte)0)) is { } lootId) Body(lootId, p.GetValueOrDefault((byte)3)?.ToString());
                break;
            case EventCodes.NewLootChest:
                var id = Parse(p.GetValueOrDefault((byte)0)); var name = p.GetValueOrDefault((byte)3)?.ToString();
                Body(id, name);
                var rarity = PacketRarity(p.GetValueOrDefault((byte)21));
                if (rarity == 0 && name?.StartsWith("STATIC_", StringComparison.Ordinal) == true)
                    rarity = PacketRarity(p.GetValueOrDefault((byte)23));
                if (_chests.Count >= MaximumStates && !_chests.ContainsKey(id)) _lost = true;
                else _chests.TryAdd(id, (name, rarity, false));
                break;
            case EventCodes.NewSimpleItem: case EventCodes.NewEquipmentItem: case EventCodes.NewFurnitureItem:
            case EventCodes.NewJournalItem: case EventCodes.NewKillTrophyItem: case EventCodes.NewLaborerItem:
                if (Long(p.GetValueOrDefault((byte)0)) is not { } objectId) break;
                if (_items.Count >= MaximumStates && !_items.ContainsKey(objectId)) _lost = true;
                else _items.TryAdd(objectId, new(10, objectId, Int(p.GetValueOrDefault((byte)1)),
                    Int(p.GetValueOrDefault((byte)2)), Long(p.GetValueOrDefault((byte)4)) ?? 0));
                break;
            case EventCodes.AttachItemContainer:
                _containerObject = Long(p.GetValueOrDefault((byte)0));
                _containerGuid = GuidValue(p.GetValueOrDefault((byte)1)) ?? Guid.Empty;
                _containerLost = TooMany(p.GetValueOrDefault((byte)3));
                _slots = _containerLost ? [] : ArrayLongs(p.GetValueOrDefault((byte)3));
                break;
            case EventCodes.UpdateLootChest:
                var chestId = Parse(p.GetValueOrDefault((byte)0));
                if (TooMany(p.GetValueOrDefault((byte)3))) { _lost = true; return Missing(); }
                var openedBy = Guids(p.GetValueOrDefault((byte)3));
                var opened = p.ContainsKey(1) ? Parse(p[1]) == 7 : openedBy.Count > 0;
                if (!opened || openedBy.Count == 0) break;
                if (_lost) return Missing();
                if (!_chests.TryGetValue(chestId, out var chest) || chest.Scanned) break;
                _chests[chestId] = chest with { Scanned = true };
                if (_localGuid is { } guid && openedBy.Contains(guid))
                    return new([new(11, chestId, UpdatedRarity: PacketRarity(p.GetValueOrDefault((byte)13)),
                        RegisteredRarity: chest.Rarity, UniqueName: chest.Name)]);
                break;
        }
        return null;
    }

    public TrackingDashboardLootBatch Add(RequestPacket packet)
    {
        var p = packet.Parameters; var code = (OperationCodes)packet.OperationCode;
        if (code is not (OperationCodes.InventoryMoveItem or OperationCodes.InventoryMoveGivenItems)) return null;
        if (_lost || _containerLost) return Missing();
        var given = code == OperationCodes.InventoryMoveGivenItems;
        var container = GuidValue(p.GetValueOrDefault(given ? (byte)0 : (byte)1));
        var interact = GuidValue(p.GetValueOrDefault(given ? (byte)2 : (byte)4));
        if (container is null || interact is null || interact != _interact || container != _containerGuid
            || _containerObject is not { } bodyId || !_bodies.TryGetValue(bodyId, out var body)
            || string.IsNullOrEmpty(_name) || string.IsNullOrEmpty(body)) return null;
        IReadOnlyList<long> ids;
        if (given)
        {
            if (TooMany(p.GetValueOrDefault((byte)4))) { _lost = true; return Missing(); }
            ids = EnumerableLongs(p.GetValueOrDefault((byte)4));
        }
        else
        {
            var slot = Int(p.GetValueOrDefault((byte)0));
            // A negative WPF slot throws before recording. Do not index it here.
            if (slot < 0 || slot >= _slots.Count) return null;
            ids = [_slots[slot]];
        }
        var members = _slots.ToHashSet(); var candidates = new List<TrackingDashboardLootCandidate>();
        foreach (var id in ids.Distinct())
        {
            if (id <= 0 || given && !members.Contains(id) || !_items.TryGetValue(id, out var item) || _recorded.Contains(id)) continue;
            if (_recorded.Count >= MaximumStates) { _lost = true; return Missing(); }
            _recorded.Add(id); // Before pricing, entry validity, session and main-character gates.
            candidates.Add(item with { LootedFromName = body });
        }
        return candidates.Count > 0 ? new(candidates.AsReadOnly()) : null;
    }

    private void Body(long id, string name)
    {
        if (_bodies.Count >= MaximumStates && !_bodies.ContainsKey(id)) _lost = true;
        else _bodies.TryAdd(id, name);
    }
    private static TrackingDashboardLootBatch Missing() => new([]) { HasIncompleteEvidence = true };
    private static bool TooMany(object value) => value is Array a && a.Length > MaximumStates;
    private static long? Long(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null };
    private static int Int(object value) => Long(value) is { } x && x is >= int.MinValue and <= int.MaxValue ? (int)x : 0;
    private static int Parse(object value) => int.TryParse(value?.ToString(), out var x) ? x : 0;
    private static int PacketRarity(object value) => int.TryParse(value?.ToString(), out var x) && x is >= 0 and <= 3 ? x + 1 : 0;
    private static Guid? GuidValue(object value)
    {
        if (value is not IEnumerable enumerable) return null;
        var bytes = enumerable.OfType<byte>().Take(17).ToArray();
        return bytes.Length == 16 ? new Guid(bytes) : null;
    }
    private static IReadOnlyList<Guid> Guids(object value) => value switch
    {
        byte[] bytes => Enumerable.Range(0, bytes.Length / 16).Select(i => new Guid(bytes.AsSpan(i * 16, 16))).ToArray(),
        object[] values => values.Select(GuidValue).OfType<Guid>().Where(x => x != Guid.Empty).ToArray(), _ => []
    };
    private static IReadOnlyList<long> ArrayLongs(object value) => value switch
    {
        long[] a => a.ToArray(), int[] a => Array.ConvertAll(a, x => (long)x),
        short[] a => Array.ConvertAll(a, x => (long)x), byte[] a => Array.ConvertAll(a, x => (long)x), _ => []
    };
    private static IReadOnlyList<long> EnumerableLongs(object value)
        => value is string || value is not IEnumerable a ? [] : a.Cast<object>().Select(Long).OfType<long>().ToArray();
}
