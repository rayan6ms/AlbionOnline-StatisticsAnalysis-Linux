using System.Collections.Concurrent;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.DamageMeter;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Manager;
using DashboardContentType = StatisticsAnalysisTool.Models.DashboardContentType;

namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;

// The alias replaces only the UTC host/type in frozen source; all bodies are unchanged.
public readonly record struct MobCacheReferenceDateTime(DateTime Value)
{
    public static Func<DateTime> ReadUtc { get; set; } = () => Common.Utilities.Clock;
    public static DateTime UtcNow => ReadUtc();
    public static implicit operator DateTime(MobCacheReferenceDateTime value) => value.Value;
    public static implicit operator MobCacheReferenceDateTime(DateTime value) => new(value);
}

public sealed partial class DashboardMobCacheReference
{
    private static readonly TimeSpan RecentlyLeftMobRetention = TimeSpan.FromSeconds(10);
    private readonly object _syncLock = new();
    private readonly ConcurrentDictionary<long, CombatMobCacheEntry> _knownMobs = new(), _recentlyLeftMobs = new();
    private readonly List<object> _combatEvents = [];
    private readonly Dictionary<Guid, object> _mobDamageStatsByInstance = [];
    private readonly Dictionary<DashboardContentType, long> _confirmedMobDamageByContent = [];
    private readonly HashSet<long> _partyPlayersInCombat = [];
    private readonly MobDataResolver _mobDataResolver = new();
    private readonly TrackingController trackingController = new();
    private long _confirmedMobDamage, _mobDamageStatsVersion;
    public long ConfirmedDamage => _confirmedMobDamage;
    private ContributionHost _activeCombatEvent;
    public string ClusterKey { get; set; } = "A";
    public void SetPlayers(long source, bool sourcePlayer, long target, bool targetPlayer)
    {
        trackingController.EntityController.ByObjectId.Clear();
        if (sourcePlayer) trackingController.EntityController.ByObjectId[source] = new(Guid.NewGuid(), new(source) { ObjectType = GameObjectType.Player });
        if (targetPlayer) trackingController.EntityController.ByObjectId[target] = new(Guid.NewGuid(), new(target) { ObjectType = GameObjectType.Player });
    }
    public IReadOnlyList<DashboardMobCacheEntry> Snapshot() => _knownMobs.Values.Select(x => Row(x, false))
        .Concat(_recentlyLeftMobs.Values.Select(x => Row(x, true))).ToArray();
    private static DashboardMobCacheEntry Row(CombatMobCacheEntry x, bool left) => new(x.MobObjectId, x.MobIndex, x.ClusterKey,
        x.MobData?.UniqueName, x.Health, x.MaxHealth, x.FirstSeen, x.LastUpdated, x.IsProvisional, left);
    private string GetCurrentClusterKey() => ClusterKey;
    private string GetCurrentClusterName() => "Fixture cluster";
    private Tier GetCurrentMapTier() => Tier.Unknown;
    private void UpdateMobDamageStats(CombatMobCacheEntry mob) { }
    private void RecordMobDamage(CombatMobCacheEntry mob, DashboardContentType type, PlayerGameObject player, int spell, long value) { }
    private void EndActiveCombatEvent() => _activeCombatEvent = null;
    private void EnsureActiveCombatEvent(bool implicitEvent, DashboardContentType type) => _activeCombatEvent ??= new();
    private void AddKnownParticipant(long id, PlayerGameObject player, CombatMobCacheEntry mob) { }
    private object GetAggregationParticipant(CombatEventValueType type, long source, long target,
        PlayerGameObject sourcePlayer, PlayerGameObject targetPlayer, CombatMobCacheEntry sourceMob, CombatMobCacheEntry targetMob) => null;
    private sealed class ContributionHost
    { public void AddContribution(CombatEventValueType type, long source, long target, Guid? instance, long value, int spell, object participant) { } }
}
