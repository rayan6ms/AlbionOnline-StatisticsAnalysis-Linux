namespace StatisticsAnalysisTool.Network.Tracking;

/// <summary>Current packet fields over the shared WPF correlator. Legacy repair stream stays independent.</summary>
internal sealed class TrackingDashboardEconomyAccumulator
{
    private const int MaximumEquipmentStates = 32768;
    private readonly DashboardEconomyCorrelator _correlator = new();
    private long _building = -1;
    private long _repairCost;
    private long? _localUser;
    private bool _qualityEvidenceLost;

    public void Add(ResponsePacket packet)
    {
        // WPF changes local identity on Join but does not reset its Economy
        // pending building/action/item state there.
        if ((OperationCodes)packet.OperationCode == OperationCodes.Join)
            _localUser = Integer64(packet.Parameters.GetValueOrDefault((byte)0));
    }

    public void Add(RequestPacket packet)
    {
        var p = packet.Parameters;
        switch ((OperationCodes)packet.OperationCode)
        {
            case OperationCodes.RegisterToObject: _building = Long(p, 0, invalid: -1); break;
            case OperationCodes.UnRegisterFromObject:
                if (_building == Long(p, 0, invalid: -1)) { _building = -1; _repairCost = 0; }
                break;
            case OperationCodes.ActionOnBuildingStart:
                var building = Long(p, 1, invalid: -1);
                if (_building == building) _repairCost = Long(p, 4);
                var action = (int)Long(p, 2, invalid: -1);
                if (action == 8) _correlator.SetUpcomingAwakenedWeaponAction(building, Long(p, 0), Long(p, 17));
                if (action == 6 && !_qualityEvidenceLost)
                {
                    if (new byte[] { 5, 6, 13 }.Any(key => TooMany(p.GetValueOrDefault(key))))
                    { _qualityEvidenceLost = true; break; }
                    var ids = Longs(p.GetValueOrDefault((byte)5));
                    _correlator.SetUpcomingQualityReroll(ids, Ints(p.GetValueOrDefault((byte)6)),
                        Ints(p.GetValueOrDefault((byte)13)).Select(SourceQuality).ToArray(), Long(p, 4));
                }
                break;
        }
    }

    public TrackingDashboardEconomyBatch Add(EventPacket packet)
    {
        var p = packet.Parameters;
        switch ((EventCodes)packet.EventCode)
        {
            case EventCodes.NewEquipmentItem:
                if (_qualityEvidenceLost) break;
                var id = Long(p, 0);
                var qualityKey = p.GetValueOrDefault((byte)6) is string ? (byte)7 : (byte)6;
                var quality = p.ContainsKey(qualityKey) ? Quality(Short(p.GetValueOrDefault(qualityKey))) : 0;
                if (id <= 0 || quality == -1) break;
                if (_correlator.EquipmentStateCount >= MaximumEquipmentStates && !_correlator.HasEquipmentState(id)
                    || _correlator.PendingObservationCount >= MaximumEquipmentStates && !_correlator.HasPendingObservation(id))
                { _qualityEvidenceLost = true; break; }
                _correlator.TrackEquipmentItem(new(id, Int(p.GetValueOrDefault((byte)2)), quality));
                break;
            case EventCodes.InventoryDeleteItem: _correlator.RemoveEquipmentItem(Long(p, 0)); break;
            case EventCodes.RerollItemTraitValueFinished:
                _correlator.RerollItemTraitValueFinished(Long(p, 0, -1, -1), Long(p, 2, -1, -1),
                    p.GetValueOrDefault((byte)6) is true);
                break;
            case EventCodes.ItemRerollQualityFinished:
                _qualityEvidenceLost |= TooMany(p.GetValueOrDefault((byte)3)) || TooMany(p.GetValueOrDefault((byte)4));
                if (_qualityEvidenceLost) return new([]) { HasIncompleteEvidence = true };
                var results = Longs(p.GetValueOrDefault((byte)3)); var sources = Longs(p.GetValueOrDefault((byte)4));
                return _correlator.QualityRerollFinished(results, sources);
            case EventCodes.ActionOnBuildingFinished:
                // The WPF handler invokes neither completion without a parsed user.
                if (Integer64(p.GetValueOrDefault((byte)0)) is not { } user) break;
                var building = Long(p, 2, invalid: -1); var action = (int)Long(p, 4, invalid: -1);
                if (action == 8) return _correlator.AwakenedWeaponActionFinished(user, building);
                if (action == 2 && user == _localUser && _repairCost > 0 && building == _building)
                    return new([new(7, (double)_repairCost / 10_000L)]);
                break;
        }
        return null;
    }

    private static int Quality(int value) => value is >= 1 and <= 5 ? value - 1 : -1;
    // ItemController.GetQuality uses FirstOrDefault on the WPF quality table:
    // an unmatched source value returns the enum default (Normal), not Unknown.
    private static int SourceQuality(int value) => value == -1 ? -1 : value is >= 1 and <= 5 ? value - 1 : 0;
    private static bool TooMany(object value) => value is Array array && array.Length > MaximumEquipmentStates;
    private static long Long(Dictionary<byte, object> p, byte key, long missing = 0, long invalid = 0)
        => p.TryGetValue(key, out var value) ? Integer64(value) ?? invalid : missing;
    private static long? Integer64(object value) => value switch
    {
        byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null
    };
    private static int Int(object value) => Integer64(value) is { } x && x is >= int.MinValue and <= int.MaxValue ? (int)x : 0;
    private static short Short(object value) => value is not uint && Integer64(value) is { } x && x is >= short.MinValue and <= short.MaxValue ? (short)x : (short)0;

    // Match current NetworkParameterParser: no strings/object arrays or floats;
    // out-of-range integers are removed before subsequent index correlation.
    internal static IReadOnlyList<long> Longs(object value) => value switch
    {
        long[] values => values, int[] values => Array.ConvertAll(values, x => (long)x),
        short[] values => Array.ConvertAll(values, x => (long)x), byte[] values => Array.ConvertAll(values, x => (long)x),
        long single => [single], int single => [single], short single => [single], byte single => [single], _ => []
    };
    internal static IReadOnlyList<int> Ints(object value) => Longs(value).Where(x => x is >= int.MinValue and <= int.MaxValue).Select(x => (int)x).ToArray();
}
