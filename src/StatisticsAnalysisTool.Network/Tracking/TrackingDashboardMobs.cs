namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingDashboardMobObservation(long? ObjectId, long CauserId = 0, double HealthChange = 0,
    bool HasNewHealthValue = false, int MobIndex = 0, double HitPointsMax = 0);
public sealed record TrackingDashboardMobsBatch(int EventCode, IReadOnlyList<TrackingDashboardMobObservation> Observations)
{
    public bool HasIncompleteEvidence { get; init; }
    public long? BeforeCombatLifecycleEventSequence { get; init; }
    public long? AfterDashboardMobCacheEventSequence { get; init; }
}

/// <summary>Current packet inputs, before current Combat damage processing; not inferred from the older party stream.</summary>
public static class TrackingDashboardMobs
{
    public const int MaximumObservations = 32_768;
    public static TrackingDashboardMobsBatch Parse(EventPacket packet) => Parse(packet, false);
    internal static TrackingDashboardMobsBatch Parse(EventPacket packet, bool includeNonNegative)
    {
        var code = (EventCodes)packet.EventCode; var p = packet.Parameters;
        if (code is not (EventCodes.NewMob or EventCodes.HealthUpdate or EventCodes.HealthUpdates)) return null;
        TrackingDashboardMobsBatch Missing() => new(packet.EventCode, []) { HasIncompleteEvidence = true };
        try
        {
            if (code == EventCodes.NewMob)
            {
                var id = Long(p.GetValueOrDefault((byte)0)); if (id is null) return null;
                var hp = Double(p.GetValueOrDefault((byte)14)); if (!double.IsFinite(hp)) return Missing();
                return new(packet.EventCode, Array.AsReadOnly(new[] { new TrackingDashboardMobObservation(id,
                    MobIndex: Int(p.GetValueOrDefault((byte)1)), HitPointsMax: hp) }));
            }
            var affected = p.TryGetValue(0, out var rawId) ? Long(rawId) ?? throw new InvalidDataException() : 0;
            if (code == EventCodes.HealthUpdate)
            {
                var change = Double(p.GetValueOrDefault((byte)2)); if (!double.IsFinite(change)) return Missing();
                var causer = p.TryGetValue(6, out var rawCauser) ? Long(rawCauser) ?? throw new InvalidDataException() : 0;
                return !includeNonNegative && change >= 0 ? null : new(packet.EventCode, Array.AsReadOnly(new[]
                    { new TrackingDashboardMobObservation(affected, causer, change, p.ContainsKey(3)) }));
            }
            var changesArr = ValidateArray(p.GetValueOrDefault((byte)2));
            var healthArr = ValidateArray(p.GetValueOrDefault((byte)3));
            var effectsArr = ValidateArray(p.GetValueOrDefault((byte)4));
            var originsArr = ValidateArray(p.GetValueOrDefault((byte)5));
            var causersArr = ValidateArray(p.GetValueOrDefault((byte)6));
            var spellsArr = ValidateArray(p.GetValueOrDefault((byte)7));

            // Validate every non-null element of causers (preserving strict InvalidDataException check)
            var causersCount = CountNonNullAndValidateCausers(causersArr);
            var changesCount = CountNonNull(changesArr);
            var healthCount = CountNonNull(healthArr);
            var count = Math.Max(
                Math.Max(Math.Max(changesCount, healthCount), CountNonNull(effectsArr)),
                Math.Max(Math.Max(CountNonNull(originsArr), causersCount), CountNonNull(spellsArr)));
            if (count == 0) return null;

            var rows = new List<TrackingDashboardMobObservation>(count);
            for (var i = 0; i < count; i++)
            {
                var change = ReadDoubleAt(changesArr, i);
                if (!double.IsFinite(change)) return Missing();
                if (includeNonNegative || change < 0)
                {
                    rows.Add(new(affected, ReadLongAt(causersArr, i), change, HasNonNullAt(healthArr, i)));
                }
            }
            return rows.Count == 0 ? null : new(packet.EventCode, rows.AsReadOnly());
        }
        catch (InvalidDataException) { return Missing(); }
    }

    private static Array ValidateArray(object value)
    {
        if (value is not Array array) return null;
        if (array.Length > MaximumObservations || array.Rank != 1) throw new InvalidDataException();
        return array;
    }

    private static int CountNonNull(Array array)
    {
        if (array is null) return 0;
        if (array is float[] or double[] or int[] or long[] or short[] or byte[] or ushort[] or uint[])
            return array.Length;
        var count = 0;
        for (var i = 0; i < array.Length; i++)
            if (array.GetValue(i) is not null) count++;
        return count;
    }

    private static int CountNonNullAndValidateCausers(Array array)
    {
        if (array is null) return 0;
        if (array is long[] or int[] or short[] or byte[] or ushort[] or uint[])
            return array.Length;
        var count = 0;
        for (var i = 0; i < array.Length; i++)
        {
            if (array.GetValue(i) is { } value)
            {
                if (Long(value) is null) throw new InvalidDataException();
                count++;
            }
        }
        return count;
    }

    private static bool HasNonNullAt(Array array, int index)
    {
        if (array is null || index >= array.Length) return false;
        if (array is float[] or double[] or int[] or long[] or short[] or byte[] or ushort[] or uint[])
            return true;
        return array.GetValue(index) is not null;
    }

    private static double ReadDoubleAt(Array array, int index)
    {
        if (array is null || index >= array.Length) return 0;
        return array switch
        {
            float[] a => a[index],
            double[] a => a[index],
            int[] a => a[index],
            long[] a => a[index],
            short[] a => a[index],
            byte[] a => a[index],
            ushort[] a => a[index],
            uint[] a => a[index],
            _ => array.GetValue(index) is { } v ? Double(v) : 0
        };
    }

    private static long ReadLongAt(Array array, int index)
    {
        if (array is null || index >= array.Length) return 0;
        return array switch
        {
            long[] a => a[index],
            int[] a => a[index],
            short[] a => a[index],
            byte[] a => a[index],
            ushort[] a => a[index],
            uint[] a => a[index],
            _ => array.GetValue(index) is { } v ? Long(v) ?? throw new InvalidDataException() : 0
        };
    }
    private static long? Long(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null };
    private static int Int(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x when x <= int.MaxValue => (int)x,
        long x when x is >= int.MinValue and <= int.MaxValue => (int)x, _ => 0 };
    private static double Double(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, float x => x, double x => x, _ => 0 };
}
