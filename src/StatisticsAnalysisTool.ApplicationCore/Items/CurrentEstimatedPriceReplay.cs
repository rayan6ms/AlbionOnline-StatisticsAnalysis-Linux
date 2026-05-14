using System.Security.Cryptography;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

[Flags]
public enum CurrentPriceReplayGap
{
    None = 0, MissingStream = 1, LostEvents = 2, HandlerPhase = 4, ProcessingClock = 8,
    UnknownServer = 16, Contract = 32, CaptureRestart = 64, InitialPricesUncertified = 128,
    PartialMutation = 256, AssignmentProvenance = 512
}
public enum CurrentPriceReplayDisposition { Applied, NotReady, Stale, Invalid, RequiresRecovery }
public sealed record CurrentPriceReplayCheckpoint
{
    public DateTimeOffset? CaptureStartedAt { get; init; }
    public long LastSequence { get; init; }
    public long LastEventCaptureSequence { get; init; }
    public long LastSnapshotCaptureSequence { get; init; }
    public CurrentPriceReplayGap Gaps { get; init; }
    public bool RequiresRecovery { get; init; }
}
public sealed record CurrentPriceReplayResult(CurrentPriceReplayDisposition Disposition, int Consumed,
    int Observed, int NoItem, int Blocked, int Rejected, CurrentPriceReplayCheckpoint Checkpoint);
public sealed record CurrentPriceRecoveryQuality(DateTime Timestamp, long MarketValueInternal, TrackingItemQuality Quality);
public sealed record CurrentPriceRecoveryValue(string? UniqueName, IReadOnlyList<CurrentPriceRecoveryQuality> Values);
public sealed record CurrentPriceRecoveryAssignment(int CatalogOrdinal, int? ValueOrdinal);
public sealed record CurrentPriceReplayRecovery(ServerUserDataScope Scope, string CatalogFingerprint,
    CurrentPriceReplayCheckpoint Checkpoint, IReadOnlyList<CurrentPriceRecoveryValue> Values)
{
    public int? ContractVersion { get; init; }
    public IReadOnlyList<CurrentPriceRecoveryAssignment>? ItemAssignments { get; init; }
}

internal interface ICurrentPriceReplayObserver
{
    void OnCaptureTransition(DateTimeOffset captureStartedAt, bool isRestart);
    void OnGap(CurrentPriceReplayGap reason, long atCaptureSequence);
    void OnObserved(long sequence, long captureSequence, int valueOrdinal, string? uniqueName,
        IReadOnlyList<CurrentPriceRecoveryQuality> values, int? assignedCatalogOrdinal);
}

/// <summary>Dormant serialized server/catalog owner. Current evidence only; does not import legacy prices or certify a pre-capture baseline.</summary>
public sealed class CurrentEstimatedPriceReplay
{
    private readonly CurrentEstimatedMarketValueHost _host;
    private readonly Func<bool> _isReady;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CurrentPriceReplayCheckpoint _checkpoint;
    private DateTimeOffset? _seedCaptureStartedAt;
    public CurrentPriceReplayCheckpoint Checkpoint => _checkpoint;
    public string CatalogFingerprint { get; }
    internal DateTimeOffset? SeedCaptureStartedAt => _seedCaptureStartedAt;

    public CurrentEstimatedPriceReplay(IsolatedServerUserDataPaths paths, CurrentEstimatedMarketValueHost host, Func<bool> isReady)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(isReady);
        if (host.Scope is null || host.Catalog is null || !ServerUserDataSwitchSequence.IsKnown(host.Scope.Server)
            || paths.ForServer(host.Scope.Server) != host.Scope)
            throw new ArgumentException("Supply the current price owner in its isolated server scope.", nameof(host));
        _host = host; _isReady = isReady;
        CatalogFingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            host.Catalog.Items.Select(x => new { x.Metadata.Index, x.Metadata.UniqueName }))));
        _checkpoint = new() { Gaps = host.Values.Count == 0 ? CurrentPriceReplayGap.None : CurrentPriceReplayGap.InitialPricesUncertified };
    }

    public Task<CurrentPriceReplayResult> ApplyAsync(TrackingPacketSnapshot snapshot, CancellationToken cancellationToken = default)
        => ApplyCoreAsync(snapshot, null, null, cancellationToken);

    internal Task<CurrentPriceReplayResult> AcquireAsync(TrackingPacketSnapshot snapshot, CurrentPriceAcquisitionWitness witness,
        CancellationToken cancellationToken, ICurrentPriceReplayObserver? observer = null)
        => ApplyCoreAsync(snapshot, witness, observer, cancellationToken);

    private async Task<CurrentPriceReplayResult> ApplyCoreAsync(TrackingPacketSnapshot snapshot, CurrentPriceAcquisitionWitness? witness,
        ICurrentPriceReplayObserver? observer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        int consumed = 0, observed = 0, noItem = 0, blocked = 0, rejected = 0;
        CurrentPriceReplayResult Result(CurrentPriceReplayDisposition disposition)
            => new(disposition, consumed, observed, noItem, blocked, rejected, _checkpoint);
        void RecordGap(CurrentPriceReplayGap reason, long atCaptureSequence)
        {
            Gap(reason);
            observer?.OnGap(reason, atCaptureSequence);
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_isReady()) return Result(CurrentPriceReplayDisposition.NotReady);
            cancellationToken.ThrowIfCancellationRequested();
            if (_checkpoint.RequiresRecovery) return Result(CurrentPriceReplayDisposition.RequiresRecovery);
            if (snapshot.CaptureStartedAt is not { } capture || snapshot.LatestCaptureSequence is not { } captureOrder || captureOrder < 0)
                return Result(CurrentPriceReplayDisposition.Invalid);
            if (_checkpoint.CaptureStartedAt is null && _seedCaptureStartedAt > capture)
                return Result(CurrentPriceReplayDisposition.Stale);
            if (_checkpoint.CaptureStartedAt > capture || _checkpoint.CaptureStartedAt == capture
                && (captureOrder < _checkpoint.LastSnapshotCaptureSequence || captureOrder < _checkpoint.LastEventCaptureSequence))
                return Result(CurrentPriceReplayDisposition.Stale);
            var sameCapture = _checkpoint.CaptureStartedAt == capture;
            var cleanThrough = sameCapture
                ? Math.Max(_checkpoint.LastSnapshotCaptureSequence, _checkpoint.LastEventCaptureSequence)
                : 0L;
            if (snapshot.CurrentEstimatedPriceContractVersion != CurrentEstimatedPriceIngress.ContractVersion
                || snapshot.LatestCurrentEstimatedPriceSequence is not { } latest)
            {
                RecordGap(CurrentPriceReplayGap.MissingStream, sameCapture ? cleanThrough + 1 : 0);
                return Result(CurrentPriceReplayDisposition.Invalid);
            }
            if (sameCapture && latest < _checkpoint.LastSequence) return Result(CurrentPriceReplayDisposition.Stale);
            if (latest < 0 || latest > captureOrder || snapshot.CurrentEstimatedPriceEvents is null
                || snapshot.CurrentEstimatedPriceEvents.Count > CurrentEstimatedPriceIngress.MaximumRetainedEvents)
                return Result(CurrentPriceReplayDisposition.Invalid);
            var events = snapshot.CurrentEstimatedPriceEvents.ToArray();
            // Reject malformed ordering before touching live source-shaped rows or acknowledging a new capture.
            long previousSequence = 0, previousCapture = 0;
            foreach (var entry in events)
            {
                if (entry is null || entry.Sequence <= previousSequence || entry.Sequence > latest
                    || entry.CaptureSequence <= previousCapture || entry.CaptureSequence > captureOrder
                    || entry.Sequence > entry.CaptureSequence || entry.Input is null)
                    return Result(CurrentPriceReplayDisposition.Invalid);
                if (sameCapture && entry.Sequence > _checkpoint.LastSequence && entry.CaptureSequence <= _checkpoint.LastEventCaptureSequence)
                    return Result(CurrentPriceReplayDisposition.Invalid);
                previousSequence = entry.Sequence; previousCapture = entry.CaptureSequence;
            }
            if (!sameCapture)
            {
                var isRestart = _checkpoint.CaptureStartedAt is not null
                    || _seedCaptureStartedAt is { } seed && seed != capture;
                _checkpoint = _checkpoint with { CaptureStartedAt = capture, LastSequence = 0, LastEventCaptureSequence = 0,
                    LastSnapshotCaptureSequence = 0, Gaps = _checkpoint.Gaps
                        | (isRestart ? CurrentPriceReplayGap.CaptureRestart : CurrentPriceReplayGap.None) };
                observer?.OnCaptureTransition(capture, isRestart);
                if (isRestart) observer?.OnGap(CurrentPriceReplayGap.CaptureRestart, 0);
            }
            foreach (var entry in events.Where(x => x.Sequence > _checkpoint.LastSequence))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Sequence != _checkpoint.LastSequence + 1) RecordGap(CurrentPriceReplayGap.LostEvents, cleanThrough + 1);
                // An attempted native mutation can publish before throwing. Never retry it automatically.
                _checkpoint = _checkpoint with { LastSequence = entry.Sequence, LastEventCaptureSequence = entry.CaptureSequence };
                consumed++;
                if (entry.ContractVersion != CurrentEstimatedPriceIngress.ContractVersion || !ValidInput(entry.Input))
                { RecordGap(CurrentPriceReplayGap.Contract, entry.CaptureSequence); cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                if (entry.Server == AlbionServerLocation.Unknown) { RecordGap(CurrentPriceReplayGap.UnknownServer, entry.CaptureSequence); cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                if (!ServerUserDataSwitchSequence.IsKnown(entry.Server)) { RecordGap(CurrentPriceReplayGap.Contract, entry.CaptureSequence); cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                if (entry.Server != _host.Scope.Server) { cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; } // Event-time ownership, never snapshot.DetectedServer.
                if (witness is not null)
                {
                    // Witness the synchronous native prefix and read the Add clock inside Observe itself.
                    witness.Begin(entry);
                    try
                    {
                        witness.RunPrerequisites();
                        if (entry.Input.Item is not { } acquired) { noItem++; cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                        var accepts = acquired.ItemIndex > 0 && acquired.MarketValueInternal > 0 && _host.Catalog.ResolveIndex(acquired.ItemIndex) is not null;
                        (int ValueOrdinal, string? UniqueName, IReadOnlyList<CurrentPriceRecoveryQuality> Values, int? AssignedCatalogOrdinal)? mutation;
                        try { mutation = _host.ObserveWitnessed(acquired.ItemIndex, acquired.MarketValueInternal, witness.ReadUtcNow, acquired.Quality); }
                        catch
                        {
                            _checkpoint = _checkpoint with { RequiresRecovery = true, Gaps = _checkpoint.Gaps | CurrentPriceReplayGap.PartialMutation };
                            observer?.OnGap(CurrentPriceReplayGap.PartialMutation, entry.CaptureSequence);
                            throw;
                        }
                        witness.Complete(accepts);
                        if (accepts)
                        {
                            observed++;
                            if (mutation is { } delta)
                                observer?.OnObserved(entry.Sequence, entry.CaptureSequence, delta.ValueOrdinal, delta.UniqueName, delta.Values, delta.AssignedCatalogOrdinal);
                        }
                        else rejected++;
                        cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence);
                    }
                    finally { witness.Record(); }
                    continue;
                }
                if (entry.Input.Outcome != CurrentPriceDiscoveryOutcome.Discovered) { noItem++; cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                var eligibility = CurrentEstimatedPriceIngress.Eligibility(entry.Input.Family, entry.HandlerEvidence);
                if (eligibility == CurrentPriceHandlerEligibility.Blocked) { blocked++; cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                if (eligibility != CurrentPriceHandlerEligibility.Reached)
                { RecordGap(CurrentPriceReplayGap.HandlerPhase, entry.CaptureSequence); cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                var item = entry.Input.Item!;
                if (item.ItemIndex <= 0 || item.MarketValueInternal <= 0 || _host.Catalog.ResolveIndex(item.ItemIndex) is null)
                { rejected++; cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                // Capture receipt and replay wall clock cannot stand in for the source Add clock.
                if (entry.HandlerEvidence?.PriceAddUtc is not { Offset: var offset } clock || offset != TimeSpan.Zero)
                { RecordGap(CurrentPriceReplayGap.ProcessingClock, entry.CaptureSequence); cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence); continue; }
                try
                {
                    var mutation = _host.ObserveWitnessed(item.ItemIndex, item.MarketValueInternal, () => clock.UtcDateTime, item.Quality);
                    observed++;
                    if (mutation is { } delta)
                        observer?.OnObserved(entry.Sequence, entry.CaptureSequence, delta.ValueOrdinal, delta.UniqueName, delta.Values, delta.AssignedCatalogOrdinal);
                    cleanThrough = Math.Max(cleanThrough, entry.CaptureSequence);
                }
                catch
                {
                    _checkpoint = _checkpoint with { RequiresRecovery = true, Gaps = _checkpoint.Gaps | CurrentPriceReplayGap.PartialMutation };
                    observer?.OnGap(CurrentPriceReplayGap.PartialMutation, entry.CaptureSequence);
                    throw;
                }
            }
            if (_checkpoint.LastSequence < latest) RecordGap(CurrentPriceReplayGap.LostEvents, cleanThrough + 1);
            _checkpoint = _checkpoint with { LastSequence = latest, LastSnapshotCaptureSequence = captureOrder };
            return Result(CurrentPriceReplayDisposition.Applied);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Take prices and cursors together. The native price DTO alone cannot recover replay lineage or DateTime.Kind.</summary>
    public async Task<CurrentPriceReplayRecovery> CaptureRecoveryAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var listOrdinals = new Dictionary<List<CurrentEstimatedQualityValue>, int>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < _host.Values.Count; i++)
                if (_host.Values[i].EstimatedMarketValues is { } list) listOrdinals.TryAdd(list, i);
            var assignments = _host.Catalog.Items.Select((item, ordinal) =>
            {
                if (item.EstimatedMarketValues is null) return new CurrentPriceRecoveryAssignment(ordinal, null);
                if (!listOrdinals.TryGetValue(item.EstimatedMarketValues, out var valueOrdinal))
                    throw new InvalidOperationException("Recovery cannot attest an item list outside its price owner.");
                return new CurrentPriceRecoveryAssignment(ordinal, valueOrdinal);
            }).ToArray();
            return new(_host.Scope, CatalogFingerprint, _checkpoint, Array.AsReadOnly(_host.Values.Select(value =>
                new CurrentPriceRecoveryValue(value.UniqueItemName, Array.AsReadOnly(value.EstimatedMarketValues!.Select(row =>
                    new CurrentPriceRecoveryQuality(row.Timestamp, row.MarketValueInternal, row.Quality)).ToArray()))).ToArray()))
                { ContractVersion = CurrentEstimatedPriceIngress.ContractVersion, ItemAssignments = Array.AsReadOnly(assignments) };
        }
        finally { _gate.Release(); }
    }

    /// <summary>Restore into a fresh ready owner. Side-effect failures keep a terminal fault, with partial source mutation retained.</summary>
    public Task RestoreRecoveryAsync(CurrentPriceReplayRecovery recovery, CancellationToken cancellationToken = default)
        => RestoreCoreAsync(recovery, null, resetCheckpointForSeed: false, cancellationToken);

    internal Task RestoreSeedAsync(CurrentPriceReplayRecovery recovery, DateTimeOffset targetCaptureStartedAt,
        CancellationToken cancellationToken = default)
        => RestoreCoreAsync(recovery, targetCaptureStartedAt, resetCheckpointForSeed: true, cancellationToken);

    internal Task RestoreTimelineRecoveryAsync(CurrentPriceReplayRecovery recovery, DateTimeOffset? seedCaptureStartedAt,
        CancellationToken cancellationToken = default)
        => RestoreCoreAsync(recovery, seedCaptureStartedAt, resetCheckpointForSeed: false, cancellationToken);

    private async Task RestoreCoreAsync(CurrentPriceReplayRecovery recovery, DateTimeOffset? seedCaptureStartedAt,
        bool resetCheckpointForSeed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recovery);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_isReady() || _host.Values.Count != 0 || _checkpoint.CaptureStartedAt is not null
                || _seedCaptureStartedAt is not null
                || _host.Catalog.Items.Any(item => item.EstimatedMarketValues is not null))
                throw new InvalidOperationException("Recovery requires a fresh ready price owner.");
            if (recovery.ContractVersion != CurrentEstimatedPriceIngress.ContractVersion || recovery.Scope != _host.Scope
                || recovery.CatalogFingerprint != CatalogFingerprint || recovery.Checkpoint is not { } checkpoint
                || checkpoint.LastSequence < 0 || checkpoint.LastEventCaptureSequence < 0
                || checkpoint.LastSnapshotCaptureSequence < 0
                || checkpoint.LastSequence > Math.Max(checkpoint.LastEventCaptureSequence, checkpoint.LastSnapshotCaptureSequence)
                || checkpoint.CaptureStartedAt is null && (checkpoint.LastSequence != 0 || checkpoint.LastSnapshotCaptureSequence != 0 || checkpoint.LastEventCaptureSequence != 0)
                || recovery.Values is null)
                throw new ArgumentException("Recovery must retain this server, ordered catalog and valid replay lineage.", nameof(recovery));
            // Materialize the whole candidate first. Preserve loaded Unspecified and observed Utc timestamps separately.
            var values = recovery.Values.Select(value => new CurrentEstimatedMarketValueObject
            {
                UniqueItemName = value.UniqueName, EstimatedMarketValues = value.Values.Select(row => new CurrentEstimatedQualityValue
                { Timestamp = row.Timestamp, MarketValueInternal = row.MarketValueInternal, Quality = row.Quality }).ToList()
            }).ToArray();
            var assignments = recovery.ItemAssignments?.ToArray();
            if (assignments is not null && (assignments.Length != _host.Catalog.Items.Count
                || assignments.Where((x, i) => x is null || x.CatalogOrdinal != i || x.ValueOrdinal < 0 || x.ValueOrdinal >= values.Length).Any()))
                throw new ArgumentException("Recovery must preserve every ordered item assignment.", nameof(recovery));
            cancellationToken.ThrowIfCancellationRequested();
            if (resetCheckpointForSeed && seedCaptureStartedAt is { } seedTarget)
            {
                if (assignments is null)
                    throw new ArgumentException("A timeline seed must preserve every ordered item assignment.", nameof(recovery));
                _seedCaptureStartedAt = seedTarget;
                _checkpoint = new() { Gaps = CurrentPriceReplayGap.None };
            }
            else
            {
                _seedCaptureStartedAt = seedCaptureStartedAt;
                _checkpoint = assignments is null ? checkpoint with { Gaps = checkpoint.Gaps | CurrentPriceReplayGap.AssignmentProvenance } : checkpoint;
            }
            try { await _host.RestoreReplayAsync(values, assignments).ConfigureAwait(false); }
            catch
            {
                _checkpoint = _checkpoint with { RequiresRecovery = true, Gaps = _checkpoint.Gaps | CurrentPriceReplayGap.PartialMutation };
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    private void Gap(CurrentPriceReplayGap reason) => _checkpoint = _checkpoint with { Gaps = _checkpoint.Gaps | reason };
    private static bool ValidInput(CurrentPriceDiscoveryInput input)
        => CurrentEstimatedPriceIngress.IsFamily(input.Family) && Enum.IsDefined(input.Outcome)
            && (input.Outcome == CurrentPriceDiscoveryOutcome.Discovered ? input.Item is not null : input.Item is null)
            && (!input.ShiftedEquipment || input.Family == EventCodes.NewEquipmentItem)
            && (input.Item is not { } item || Enum.IsDefined(item.Quality)
                && (input.Family == EventCodes.NewEquipmentItem || item.Quality == TrackingItemQuality.Unknown));
}
