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
            Dictionary<int, T> Values<T>(byte key, Func<object, T> convert)
            {
                var result = new Dictionary<int, T>();
                if (p.GetValueOrDefault(key) is not Array array) return result;
                if (array.Length > MaximumObservations || array.Rank != 1) throw new InvalidDataException();
                for (var i = 0; i < array.Length; i++) if (array.GetValue(i) is { } value) result.Add(i, convert(value));
                return result;
            }
            var changes = Values(2, Double); var health = Values(3, Double);
            var effects = Values(4, _ => 0); var origins = Values(5, _ => 0);
            var causers = Values(6, x => Long(x) ?? throw new InvalidDataException()); var spells = Values(7, _ => 0);
            // WPF loops to maximum converted dictionary COUNT, not raw array length/highest index.
            var count = new[] { changes.Count, health.Count, effects.Count, origins.Count, causers.Count, spells.Count }.Max();
            var rows = new List<TrackingDashboardMobObservation>();
            for (var i = 0; i < count; i++)
            {
                var change = changes.GetValueOrDefault(i); if (!double.IsFinite(change)) return Missing();
                if (includeNonNegative || change < 0) rows.Add(new(affected, causers.GetValueOrDefault(i), change, health.ContainsKey(i)));
            }
            return rows.Count == 0 ? null : new(packet.EventCode, rows.AsReadOnly());
        }
        catch (InvalidDataException) { return Missing(); }
    }
    private static long? Long(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null };
    private static int Int(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x when x <= int.MaxValue => (int)x,
        long x when x is >= int.MinValue and <= int.MaxValue => (int)x, _ => 0 };
    private static double Double(object value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, float x => x, double x => x, _ => 0 };
}
