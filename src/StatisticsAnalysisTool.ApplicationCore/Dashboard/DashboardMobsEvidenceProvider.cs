using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

// An empty current/recent cache and damaged/recorded/pending baseline at the exact
// capture start, complete serialized handlers, and no unrepresented mutations.
public sealed record DashboardMobsBaseline(DateTimeOffset CaptureStartedAt);
public enum DashboardMobCacheClockPhase
{ Discovery, Leave, LeftCleanup, KillLookup, KillDecision, ContributionSource, ContributionTarget, Provisional }
public sealed record DashboardMobCacheClock(DashboardMobCacheClockPhase Phase, long ObjectId,
    int ObservationIndex = -1, int ContributionIndex = -1);
// These are actual accepted AddHealthContribution calls, including exact player
// lookups at that phase. Type is 0 Damage, 1 Heal, 2 TakenDamage. Never legacy attribution.
public sealed record DashboardMobCacheRead(long ObjectId, DateTime? PredicateUtc);
public sealed record DashboardMobContributionEvidence(int Type, long Value, bool SourceIsPlayer, bool TargetIsPlayer)
{
    public IReadOnlyList<DashboardMobCacheRead> SubsequentReads { get; init; } = [];
}
public sealed record DashboardMobHealthEvidence(bool Allowed, long? LocalUserObjectId,
    long? FallbackLocalObjectId, IReadOnlyList<DashboardMobContributionEvidence> Contributions)
{
    public IReadOnlyList<DashboardMobCacheRead> BeforeContributions { get; init; } = [];
    public IReadOnlyList<DashboardMobCacheRead> AfterContributions { get; init; } = [];
}
public sealed record DashboardMobCacheHandlerEvidence(DateTimeOffset CaptureStartedAt, long CaptureSequence,
    IReadOnlyDictionary<DashboardMobCacheClock, DateTime> Clocks,
    IReadOnlyList<DashboardMobHealthEvidence> Health)
{
    public string? ClusterKey { get; init; }
    // The actual resolver always supplies a name, including UNKNOWN_MOB fallback.
    // Null/blank is missing proof for discovery, not a guessed unknown catalog.
    public string? ResolvedMobUniqueName { get; init; }
    public bool DiscoveryAllowed { get; init; }
    // Exact ClearCombatEvents phases (manual/configured resets) relative to this
    // packet. No unrepresented interleaving or hidden reset is certified.
    public bool ClearRecentlyLeftBefore { get; init; }
    public bool ClearRecentlyLeftAfter { get; init; }
    // GetKnownMobOrDefault is a destructive read when a left entry expires.
    // Include UI/snapshot ResolveObjectName reads and other completed callers.
    public IReadOnlyList<DashboardMobCacheRead> BeforeReads { get; init; } = [];
    public IReadOnlyList<DashboardMobCacheRead> AfterReads { get; init; } = [];
}

/// <summary>One frozen image of current cache/kill proof. Callbacks attest actual
/// source clocks, catalog, entity/policy and completed contribution phases.</summary>
public sealed class DashboardMobsEvidenceProvider
{
    private readonly Dictionary<TrackingSessionEvent, IReadOnlyList<string>> _kills = new(ReferenceEqualityComparer.Instance);

    public DashboardMobsEvidenceProvider(TrackingPacketSnapshot snapshot, DashboardMobsBaseline? baseline,
        Func<TrackingDashboardMobCacheEvent, IReadOnlyList<DashboardMobCacheEntry>, DashboardMobCacheHandlerEvidence?> source)
    {
        ArgumentNullException.ThrowIfNull(snapshot); ArgumentNullException.ThrowIfNull(source);
        var inputs = snapshot.DashboardMobCacheEvents; var rows = snapshot.SessionEvents;
        if (baseline is null || baseline.CaptureStartedAt != snapshot.CaptureStartedAt
            || snapshot.LatestCaptureSequence is null or < 0 || inputs is null || rows is null
            || inputs.Count > 8192 || rows.Count > 65536 || inputs.Any(x => x is null) || rows.Any(x => x is null)
            || snapshot.LatestDashboardMobCacheEventSequence != inputs.Count || snapshot.LatestSessionEventSequence != rows.Count
            || !inputs.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, inputs.Count).Select(x => (long)x))
            || !rows.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, rows.Count).Select(x => (long)x))
            || inputs.Any(x => x.CaptureSequence <= 0 || x.CaptureSequence > snapshot.LatestCaptureSequence)
            || inputs.Zip(inputs.Skip(1)).Any(x => x.First.CaptureSequence >= x.Second.CaptureSequence)
            || rows.Any(x => x.CaptureSequence is null or <= 0 || x.CaptureSequence > snapshot.LatestCaptureSequence)
            || rows.Zip(rows.Skip(1)).Any(x => x.First.CaptureSequence > x.Second.CaptureSequence)
            || inputs.Sum(x => (long)(x.Batch?.Observations?.Count ?? 0)) > 32768) return;
        var batches = rows.Where(x => x.DashboardMobs is not null).GroupBy(x => x.CaptureSequence!.Value).ToArray();
        if (batches.Any(x => x.Count() != 1)) return;
        var byCapture = batches.ToDictionary(x => x.Key, x => x.Single());
        var cache = new DashboardMobCache(); var state = new DashboardMobKillTracker(); var complete = true; long auxiliaryReads = 0;
        void ApplyReads(IReadOnlyList<DashboardMobCacheRead>? reads)
        {
            if (reads is null || reads.Count > 32768 || (auxiliaryReads += reads.Count) > 32768)
                throw new DashboardMobCacheProofMissingException();
            foreach (var read in reads.ToArray())
            {
                if (read is null) throw new DashboardMobCacheProofMissingException();
                cache.Lookup(read.ObjectId, _ => read.PredicateUtc is { Kind: DateTimeKind.Utc } at
                    ? at : throw new DashboardMobCacheProofMissingException());
            }
        }
        foreach (var input in inputs)
        {
            if (!complete) break;
            try
            {
                if (input.HasIncompleteEvidence || input.ReceivedAtUtc is null
                    || input.EventCode.HasValue == input.OperationCode.HasValue) throw new DashboardMobCacheProofMissingException();
                var proof = source(input, cache.Snapshot());
                if (proof is null || proof.CaptureStartedAt != baseline.CaptureStartedAt || proof.CaptureSequence != input.CaptureSequence
                    || proof.Clocks is null || proof.Clocks.Count > 262144 || proof.Clocks.Any(x => x.Key is null)
                    || proof.Health is null || proof.Health.Count > 32768)
                    throw new DashboardMobCacheProofMissingException();
                // Copy source collections before applying; results never consult them during a host retry.
                var clocks = new Dictionary<DashboardMobCacheClock, DateTime>(proof.Clocks);
                var phases = proof.Health.Select(x => x is null || x.Contributions is null || x.Contributions.Count > 2
                    ? throw new DashboardMobCacheProofMissingException() : x with { Contributions = x.Contributions.ToArray() }).ToArray();
                DateTime Clock(DashboardMobCacheClockPhase phase, long id, int row = -1, int contribution = -1)
                {
                    if (!clocks.TryGetValue(new(phase, id, row, contribution), out var at) || at.Kind != DateTimeKind.Utc)
                        throw new DashboardMobCacheProofMissingException();
                    return at;
                }
                string Cluster() => proof.ClusterKey ?? throw new DashboardMobCacheProofMissingException();
                if (proof.ClearRecentlyLeftBefore) cache.ClearRecentlyLeft();
                ApplyReads(proof.BeforeReads);
                var names = new List<string>(); var raw = input.Batch;
                if (input.OperationCode.HasValue)
                {
                    if (phases.Length != 0 || raw is not null || input.OperationCode is not ((int)OperationCodes.Join or (int)OperationCodes.ChangeCluster))
                        throw new DashboardMobCacheProofMissingException();
                    if (input.OperationCode == (int)OperationCodes.ChangeCluster) cache.ChangeCluster();
                }
                else if (input.EventCode == (int)EventCodes.Leave)
                {
                    if (phases.Length != 0 || raw is not null) throw new DashboardMobCacheProofMissingException();
                    if (input.ObjectId is { } id) cache.Leave(id, () => Clock(DashboardMobCacheClockPhase.Leave, id),
                        key => Clock(DashboardMobCacheClockPhase.LeftCleanup, key));
                }
                else if (input.EventCode == (int)EventCodes.InCombatStateUpdate)
                {
                    if (phases.Length != 0 || raw is not null) throw new DashboardMobCacheProofMissingException();
                }
                else if (input.EventCode == (int)EventCodes.NewMob)
                {
                    if (phases.Length != 0 || !double.IsFinite(input.DiscoveryHealth)) throw new DashboardMobCacheProofMissingException();
                    if (input.ObjectId is { } id)
                    {
                        if (string.IsNullOrWhiteSpace(proof.ResolvedMobUniqueName)) throw new DashboardMobCacheProofMissingException();
                        if (raw?.EventCode != input.EventCode || raw.HasIncompleteEvidence || raw.Observations is null
                            || raw.Observations.Count != 1 || raw.Observations[0] is not { } mob || mob.ObjectId != id
                            || mob.HealthChange != 0 || mob.CauserId != 0 || mob.HasNewHealthValue
                            || !double.IsFinite(mob.HitPointsMax)) throw new DashboardMobCacheProofMissingException();
                        cache.Discover(id, mob.MobIndex, input.DiscoveryHealth, mob.HitPointsMax, proof.ResolvedMobUniqueName,
                            Cluster(), Clock(DashboardMobCacheClockPhase.Discovery, id));
                        var known = cache.Lookup(id, _ => throw new DashboardMobCacheProofMissingException());
                        var name = state.Discover(id, new(known is not null, known?.MobDataUniqueName), proof.DiscoveryAllowed,
                            Clock(DashboardMobCacheClockPhase.KillDecision, id));
                        if (name is not null) names.Add(name);
                    }
                    else if (raw is not null) throw new DashboardMobCacheProofMissingException();
                }
                else if (input.EventCode is (int)EventCodes.HealthUpdate or (int)EventCodes.HealthUpdates)
                {
                    if (raw is null)
                    { if (phases.Length != 0 || input.EventCode == (int)EventCodes.HealthUpdate) throw new DashboardMobCacheProofMissingException(); }
                    else
                    {
                        if (raw.EventCode != input.EventCode || raw.HasIncompleteEvidence || raw.Observations is null
                            || raw.Observations.Count != phases.Length || input.EventCode == (int)EventCodes.HealthUpdate && phases.Length != 1)
                            throw new DashboardMobCacheProofMissingException();
                        for (var i = 0; i < phases.Length; i++)
                        {
                            var row = raw.Observations[i]; var phase = phases[i];
                            if (row?.ObjectId is not { } id || !double.IsFinite(row.HealthChange)) throw new DashboardMobCacheProofMissingException();
                            // Handler lookup precedes damage tracking, kill and current combat contributions.
                            var mob = cache.Lookup(id, key => Clock(DashboardMobCacheClockPhase.KillLookup, key, i));
                            state.TrackDamage(id, phase.LocalUserObjectId == row.CauserId || phase.FallbackLocalObjectId == row.CauserId,
                                row.HealthChange, phase.Allowed);
                            if (row.HealthChange < 0 && !row.HasNewHealthValue)
                            {
                                var name = state.TryKill(id, new(mob is not null, mob?.MobDataUniqueName), row.HealthChange, false, phase.Allowed,
                                    Clock(DashboardMobCacheClockPhase.KillDecision, id, i));
                                if (name is not null) names.Add(name);
                            }
                            if (phase.Contributions.Any(x => x is null) || phase.Contributions.Select(x => x.Type).Distinct().Count() != phase.Contributions.Count)
                                throw new DashboardMobCacheProofMissingException();
                            ApplyReads(phase.BeforeContributions);
                            for (var j = 0; j < phase.Contributions.Count; j++)
                            {
                                var call = phase.Contributions[j];
                                var rounded = Math.Round(Math.Abs(row.HealthChange), MidpointRounding.AwayFromZero);
                                if (call.Type is < 0 or > 2 || call.Value <= 0 || call.Value != rounded || rounded > int.MaxValue
                                    || call.Type != 1 && id == row.CauserId
                                    || (call.Type == 2 ? !call.TargetIsPlayer : !call.SourceIsPlayer)
                                    || j > 0 && call.Type <= phase.Contributions[j - 1].Type
                                    || (call.Type == 1 ? row.HealthChange <= 0 : row.HealthChange >= 0)) throw new DashboardMobCacheProofMissingException();
                                if (!call.SourceIsPlayer) cache.Lookup(row.CauserId, key => Clock(DashboardMobCacheClockPhase.ContributionSource, key, i, j));
                                var target = call.TargetIsPlayer ? null : cache.Lookup(id, key => Clock(DashboardMobCacheClockPhase.ContributionTarget, key, i, j));
                                if (call.Type == 0 && call.SourceIsPlayer && !call.TargetIsPlayer && target is null)
                                    cache.CreateProvisional(id, Cluster(), Clock(DashboardMobCacheClockPhase.Provisional, id, i, j));
                                ApplyReads(call.SubsequentReads);
                            }
                            ApplyReads(phase.AfterContributions);
                        }
                    }
                }
                else throw new DashboardMobCacheProofMissingException();
                if (proof.ClearRecentlyLeftAfter) cache.ClearRecentlyLeft();
                ApplyReads(proof.AfterReads);
                if (byCapture.TryGetValue(input.CaptureSequence, out var value))
                {
                    var expected = raw?.Observations.Where(x => input.EventCode == (int)EventCodes.NewMob || x.HealthChange < 0).ToArray();
                    if (raw is null || value.DashboardMobs.HasIncompleteEvidence || value.DashboardMobs.AfterDashboardMobCacheEventSequence != input.Sequence
                        || value.DashboardMobs.EventCode != input.EventCode || value.ReceivedAtUtc != input.ReceivedAtUtc
                        || value.DashboardMobs.Observations is null || !value.DashboardMobs.Observations.SequenceEqual(expected!))
                        throw new DashboardMobCacheProofMissingException();
                    _kills.Add(value, Array.AsReadOnly(names.ToArray()));
                }
                else if (names.Count != 0) throw new DashboardMobCacheProofMissingException();
            }
            catch (DashboardMobCacheProofMissingException) { complete = false; }
        }
    }
    public IReadOnlyList<string>? ResolveKills(TrackingSessionEvent value) => _kills.GetValueOrDefault(value);
}
