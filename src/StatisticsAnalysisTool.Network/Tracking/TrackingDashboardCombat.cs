namespace StatisticsAnalysisTool.Network.Tracking;

// Raw current packet evidence. No new string enum is introduced over IPC v2.
public sealed record TrackingDashboardCombat(int EventCode, long VictimObjectId, string VictimName,
    long KillerObjectId, string KillerName, bool IsLethal)
{
    public long? AfterCombatLifecycleEventSequence { get; init; }
    public long? AfterDashboardCombatEntityEventSequence { get; init; }
}

public static class DashboardCombatRules
{
    public static bool IsPlayerName(string name) => !string.IsNullOrWhiteSpace(name)
        && !name.StartsWith("@MOB_", StringComparison.OrdinalIgnoreCase);
    public static bool Matches(long firstId, string firstName, long secondId, string secondName)
        => firstId > 0 && secondId > 0 ? firstId == secondId
            : !string.IsNullOrWhiteSpace(firstName) && !string.IsNullOrWhiteSpace(secondName)
              && string.Equals(firstName, secondName, StringComparison.OrdinalIgnoreCase);
    public static int ResultType(long victimId, string victimName, long killerId, string killerName, bool lethal,
        long? localId, string localName)
    {
        bool Local(long id, string name) => id > 0 && localId.HasValue ? id == localId
            : !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(localName)
              && string.Equals(name, localName, StringComparison.OrdinalIgnoreCase);
        var victim = Local(victimId, victimName); var killer = Local(killerId, killerName);
        if (!victim && !killer || !IsPlayerName(victim ? killerName : victimName)) return -1;
        return victim ? lethal ? 19 : 22 : lethal ? 18 : 21;
    }
    public static bool IsExpired(DateTime occurredAtUtc, DateTime nowUtc) => nowUtc - occurredAtUtc > TimeSpan.FromSeconds(30);
    public static bool IsEntryType(int type) => type is 18 or 19 or 21 or 22;
    public static double EstimatedValue(double value) => double.IsFinite(value) ? Math.Max(value, 0) : 0;
    public static bool CanAssociateLoot(Guid session, string name, double value)
        => session != Guid.Empty && !string.IsNullOrWhiteSpace(name) && double.IsFinite(value) && value > 0;
    public static bool IsLootTarget(Guid entrySession, int entryType, DateTime occurredAtUtc, string opponentName,
        Guid session, string name, DateTime earliestUtc) => entrySession == session && entryType == 18
            && occurredAtUtc >= earliestUtc && string.Equals(opponentName, name, StringComparison.OrdinalIgnoreCase);

    public static TrackingDashboardCombat Parse(EventPacket packet)
    {
        var p = packet.Parameters; var code = (EventCodes)packet.EventCode;
        long Long(byte key) => p.GetValueOrDefault(key) switch
        { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => 0 };
        string Name(byte key) => p.GetValueOrDefault(key)?.ToString() ?? string.Empty;
        return code switch
        {
            EventCodes.KilledPlayer => new(packet.EventCode, Long(1), Name(2), Long(0), string.Empty, true),
            EventCodes.Died => new(packet.EventCode, Long(1), Name(2), Long(9), Name(10), p.GetValueOrDefault((byte)17) is true),
            EventCodes.KnockedDown => new(packet.EventCode, Long(4) > 0 ? Long(4) : Long(0), Name(5), Long(2), Name(3), false),
            _ => null
        };
    }
}
