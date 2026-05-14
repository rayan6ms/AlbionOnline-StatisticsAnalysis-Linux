using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using System.Collections.ObjectModel;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

/// <summary>Required actual synchronous native-prefix hosts. Equipment must return after dispatcher and pruning finish.</summary>
public sealed class CurrentPriceAcquisitionPhases
{
    public CurrentPriceAcquisitionPhases(Func<TrackingCurrentEstimatedPriceEvent, bool> policy,
        Action<TrackingCurrentEstimatedPriceEvent, CurrentPriceDiscoveredItem?> vault,
        Action<TrackingCurrentEstimatedPriceEvent, int, IReadOnlyDictionary<int, int>?> equipment, Func<DateTime> utcNow)
    {
        ArgumentNullException.ThrowIfNull(policy); ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(equipment); ArgumentNullException.ThrowIfNull(utcNow);
        Policy = policy; Vault = vault; Equipment = equipment; UtcNow = utcNow;
    }
    internal Func<TrackingCurrentEstimatedPriceEvent, bool> Policy { get; }
    internal Action<TrackingCurrentEstimatedPriceEvent, CurrentPriceDiscoveredItem?> Vault { get; }
    internal Action<TrackingCurrentEstimatedPriceEvent, int, IReadOnlyDictionary<int, int>?> Equipment { get; }
    internal Func<DateTime> UtcNow { get; }
}
public enum CurrentPriceAcquiredOutcome { NotCalled, Rejected, Succeeded, Failed }
public sealed record CurrentPriceAcquiredAttempt(TrackingCurrentEstimatedPriceEvent Event, CurrentPriceAcquiredOutcome Outcome,
    string? FailedPhase);

internal sealed class CurrentPriceAcquisitionWitness(CurrentPriceAcquisitionPhases phases)
{
    private readonly Queue<CurrentPriceAcquiredAttempt> _attempts = new();
    private readonly object _sync = new();
    private TrackingCurrentEstimatedPriceEvent _event = null!;
    private CurrentPriceHandlerEvidence _proof = null!;
    private CurrentPriceAcquiredOutcome _outcome;
    private string? _phase;
    internal IReadOnlyList<CurrentPriceAcquiredAttempt> Attempts { get { lock (_sync) return _attempts.ToArray(); } }
    internal void Begin(TrackingCurrentEstimatedPriceEvent entry)
    {
        _event = entry with { HandlerEvidence = null, Input = entry.Input with
            { Item = entry.Input.Item is not { } item ? null : item with
                { Spells = item.Spells is null ? null : new ReadOnlyDictionary<int, int>(item.Spells.ToDictionary()) } } };
        _proof = new(CurrentPricePhaseOutcome.NotRequired, null, CurrentPricePhaseOutcome.NotRequired, CurrentPricePhaseOutcome.NotRequired, null);
        _outcome = CurrentPriceAcquiredOutcome.NotCalled; _phase = null;
    }
    internal void RunPrerequisites()
    {
        if (_event.Input.Family == EventCodes.NewSiegeBannerItem) return;
        bool allowed;
        _phase = "policy";
        try { allowed = phases.Policy(_event); _proof = _proof with { CharacterPolicy = CurrentPricePhaseOutcome.Succeeded, MainCharacterAllowed = allowed }; }
        catch { _proof = _proof with { CharacterPolicy = CurrentPricePhaseOutcome.Failed }; throw; }
        if (allowed)
        {
            _phase = "vault";
            try { phases.Vault(_event, _event.Input.Item); _proof = _proof with { Vault = CurrentPricePhaseOutcome.Succeeded }; }
            catch { _proof = _proof with { Vault = CurrentPricePhaseOutcome.Failed }; throw; }
        }
        _phase = "item-dereference";
        var item = _event.Input.Item ?? throw new NullReferenceException("The native price handler dereferences the discovered Item.");
        if (_event.Input.Family == EventCodes.NewEquipmentItem)
        {
            _phase = "equipment";
            try { phases.Equipment(_event, item.ItemIndex, item.Spells); _proof = _proof with { Equipment = CurrentPricePhaseOutcome.Succeeded }; }
            catch { _proof = _proof with { Equipment = CurrentPricePhaseOutcome.Failed }; throw; }
        }
        _phase = null;
    }
    internal DateTime ReadUtcNow()
    {
        _phase = "price"; _outcome = CurrentPriceAcquiredOutcome.Failed;
        var clock = phases.UtcNow();
        if (clock.Kind != DateTimeKind.Utc) throw new ArgumentException("The witnessed price processing clock must be UTC.");
        _proof = _proof with { PriceAddUtc = new DateTimeOffset(clock) }; return clock;
    }
    internal void Complete(bool accepted)
    { _phase = null; _outcome = accepted ? CurrentPriceAcquiredOutcome.Succeeded : CurrentPriceAcquiredOutcome.Rejected; }
    internal void Record()
    {
        lock (_sync)
        {
            _attempts.Enqueue(new(_event with { HandlerEvidence = _proof }, _outcome, _phase));
            while (_attempts.Count > CurrentEstimatedPriceIngress.MaximumRetainedEvents) _attempts.Dequeue();
        }
    }
}

/// <summary>Dormant single owner: witnessed source phases, prices, replay/recovery and irreversible local capture sealing.</summary>
public sealed class CurrentEstimatedPriceAcquisition
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CurrentEstimatedPriceReplay _replay;
    private readonly CurrentPriceAcquisitionWitness _witness;
    private readonly CurrentItemUserDataCatalog _catalog;
    private readonly Func<bool> _isReady;
    private bool _sealed;
    public CurrentEstimatedPriceAcquisition(IsolatedServerUserDataPaths paths, AlbionServerLocation server,
        IEnumerable<ItemCatalogEntry> entries, Func<bool> isReady, CurrentPriceAcquisitionPhases phases)
    {
        ArgumentNullException.ThrowIfNull(phases);
        _catalog = new(entries);
        _replay = new(paths, new(paths.ForServer(server), _catalog), isReady);
        _isReady = isReady;
        _witness = new(phases);
    }
    public CurrentPriceReplayCheckpoint Checkpoint => _replay.Checkpoint;
    public IReadOnlyList<CurrentPriceAcquiredAttempt> Attempts => _witness.Attempts;
    // For observers/reference fixtures only. The caller must not mutate owned item price lists.
    public IReadOnlyList<CurrentItemUserDataItem> Items => _catalog.Items;
    public async Task<CurrentPriceReplayResult> AcquireAsync(TrackingPacketSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sealed) throw new InvalidOperationException("The pre-capture price owner has been sealed.");
            return await _replay.AcquireAsync(snapshot, _witness, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    public async Task<CurrentPriceReplayRecovery> CaptureRecoveryAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await _replay.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }
    public async Task RestoreRecoveryAsync(CurrentPriceReplayRecovery recovery, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sealed) throw new InvalidOperationException("The pre-capture price owner has been sealed.");
            await _replay.RestoreRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    /// <summary>Drain this owner and freeze its completed prefix before a distinct new capture. Failed certification leaves it open.</summary>
    public async Task<CurrentGatheringPriceBaselineCertificate> SealForCaptureAsync(DateTimeOffset captureStartedAt,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sealed) throw new InvalidOperationException("The price owner is already sealed.");
            if (!_isReady()) throw new InvalidOperationException("The current price catalog owner is not ready.");
            var recovery = await _replay.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false);
            var certificate = CurrentGatheringPriceBaselineAdapter.Certify(recovery, _catalog, captureStartedAt);
            cancellationToken.ThrowIfCancellationRequested(); _sealed = true; return certificate;
        }
        finally { _gate.Release(); }
    }
    /// <summary>Drain and freeze this completed prefix with full per-ordinal assignments for a distinct later timeline capture.</summary>
    public async Task<CurrentGatheringPriceTimelineSeed> SealForTimelineAsync(DateTimeOffset captureStartedAt,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sealed) throw new InvalidOperationException("The price owner is already sealed.");
            if (!_isReady()) throw new InvalidOperationException("The current price catalog owner is not ready.");
            var recovery = await _replay.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false);
            var seed = CurrentGatheringPriceTimeline.CertifySeed(recovery, _catalog, captureStartedAt);
            cancellationToken.ThrowIfCancellationRequested(); _sealed = true; return seed;
        }
        finally { _gate.Release(); }
    }
}
