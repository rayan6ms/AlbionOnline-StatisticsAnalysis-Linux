using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

/// <summary>Frozen pre-capture seed retaining exact per-ordinal item assignments for a distinct later timeline capture.</summary>
public sealed class CurrentGatheringPriceTimelineSeed
{
    internal CurrentGatheringPriceTimelineSeed(CurrentPriceReplayRecovery source, DateTimeOffset targetCaptureStartedAt,
        IReadOnlyList<CurrentPriceCatalogKey> catalog)
    { Source = source; TargetCaptureStartedAt = targetCaptureStartedAt; Catalog = catalog; }
    public CurrentPriceReplayRecovery Source { get; }
    public DateTimeOffset TargetCaptureStartedAt { get; }
    public IReadOnlyList<CurrentPriceCatalogKey> Catalog { get; }
}

public sealed record CurrentGatheringPriceMutation(long Sequence, long CaptureSequence, int ValueOrdinal,
    string? UniqueName, IReadOnlyList<CurrentPriceRecoveryQuality> Values, int? AssignedCatalogOrdinal);

public sealed record CurrentGatheringPriceTimelineRecovery(
    int ContractVersion,
    ServerUserDataScope Scope,
    string CatalogFingerprint,
    DateTimeOffset? SeedCaptureStartedAt,
    CurrentPriceReplayCheckpoint Checkpoint,
    long? FirstGapCaptureSequence,
    long RetainedHistoryFromCaptureSequence,
    IReadOnlyList<CurrentPriceRecoveryValue> BaseValues,
    IReadOnlyList<CurrentPriceRecoveryAssignment> BaseItemAssignments,
    IReadOnlyList<CurrentGatheringPriceMutation> Mutations);

/// <summary>
/// Dormant witnessed within-capture current-price timeline for Gathering.
/// Preserves exact per-ordinal catalog assignments, harvest/fishing CaptureSequence barriers,
/// gap/restart boundaries, bounded mutation eviction and paired recovery without touching legacy streams.
/// </summary>
public sealed class CurrentGatheringPriceTimeline : IGatheringEventPriceProvider
{
    public const int DefaultMaximumRetainedMutations = 65_536;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly CurrentItemUserDataCatalog _catalog;
    private readonly CurrentEstimatedMarketValueHost _host;
    private readonly CurrentEstimatedPriceReplay _replay;
    private readonly CurrentPriceAcquisitionWitness _witness;
    private readonly Func<bool> _isReady;
    private readonly IReadOnlyList<CurrentPriceCatalogKey> _catalogKeys;
    private readonly int _maxRetainedMutations;
    private readonly List<CurrentPriceRecoveryValue> _baseValues = [];
    private readonly List<CurrentPriceRecoveryAssignment> _baseAssignments = [];
    private readonly List<CurrentGatheringPriceMutation> _mutations = [];
    private readonly TimelineObserver _observer;
    private long? _firstGapCaptureSequence;
    private long _retainedHistoryFromCaptureSequence;
    private bool _sealed;
    private bool _quiesced;

    public CurrentGatheringPriceTimeline(IsolatedServerUserDataPaths paths, AlbionServerLocation server,
        IEnumerable<ItemCatalogEntry> entries, Func<bool> isReady, CurrentPriceAcquisitionPhases phases)
        : this(paths, server, entries, isReady, phases, DefaultMaximumRetainedMutations) { }

    internal CurrentGatheringPriceTimeline(IsolatedServerUserDataPaths paths, AlbionServerLocation server,
        IEnumerable<ItemCatalogEntry> entries, Func<bool> isReady, CurrentPriceAcquisitionPhases phases,
        int maxRetainedMutations)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(isReady);
        ArgumentNullException.ThrowIfNull(phases);
        if (maxRetainedMutations < 1) throw new ArgumentOutOfRangeException(nameof(maxRetainedMutations));
        _catalog = new(entries);
        _catalogKeys = Array.AsReadOnly(_catalog.Items.Select(x => new CurrentPriceCatalogKey(x.Metadata.Index, x.Metadata.UniqueName)).ToArray());
        _host = new(paths.ForServer(server), _catalog);
        _replay = new(paths, _host, isReady);
        _witness = new(phases);
        _isReady = isReady;
        _maxRetainedMutations = maxRetainedMutations;
        for (var i = 0; i < _catalog.Items.Count; i++) _baseAssignments.Add(new(i, null));
        _observer = new(this);
    }

    public static async Task<CurrentGatheringPriceTimeline> FromSeedAsync(IsolatedServerUserDataPaths paths,
        IEnumerable<ItemCatalogEntry> entries, Func<bool> isReady, CurrentPriceAcquisitionPhases phases,
        CurrentGatheringPriceTimelineSeed seed, CancellationToken cancellationToken = default)
        => await FromSeedCoreAsync(paths, entries, isReady, phases, seed, DefaultMaximumRetainedMutations, cancellationToken).ConfigureAwait(false);

    internal static async Task<CurrentGatheringPriceTimeline> FromSeedCoreAsync(IsolatedServerUserDataPaths paths,
        IEnumerable<ItemCatalogEntry> entries, Func<bool> isReady, CurrentPriceAcquisitionPhases phases,
        CurrentGatheringPriceTimelineSeed seed, int maxRetainedMutations, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seed);
        var timeline = new CurrentGatheringPriceTimeline(paths, seed.Source.Scope.Server, entries, isReady, phases, maxRetainedMutations);
        timeline.ValidateCatalog(seed.Catalog);
        await timeline.ApplySeedAsync(seed, cancellationToken).ConfigureAwait(false);
        return timeline;
    }

    public static Task<CurrentGatheringPriceTimeline> FromBaselineAsync(IsolatedServerUserDataPaths paths,
        IEnumerable<ItemCatalogEntry> entries, Func<bool> isReady, CurrentPriceAcquisitionPhases phases,
        CurrentGatheringPriceBaselineCertificate certificate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var seed = new CurrentGatheringPriceTimelineSeed(certificate.Source, certificate.Baseline.CaptureStartedAt, certificate.Catalog);
        return FromSeedAsync(paths, entries, isReady, phases, seed, cancellationToken);
    }

    public AlbionServerLocation Server => _host.Scope.Server;
    public ServerUserDataScope Scope => _host.Scope;
    public string CatalogFingerprint => _replay.CatalogFingerprint;
    public IReadOnlyList<CurrentPriceCatalogKey> Catalog => _catalogKeys;
    public CurrentPriceReplayCheckpoint Checkpoint { get { lock (_sync) return _replay.Checkpoint; } }
    public DateTimeOffset? SeedCaptureStartedAt { get { lock (_sync) return _replay.SeedCaptureStartedAt; } }
    public long? FirstGapCaptureSequence { get { lock (_sync) return _firstGapCaptureSequence; } }
    public long RetainedHistoryFromCaptureSequence { get { lock (_sync) return _retainedHistoryFromCaptureSequence; } }
    public bool IsQuiesced { get { lock (_sync) return _quiesced; } }
    internal bool IsFresh
    {
        get
        {
            lock (_sync)
                return _host.Values.Count == 0 && _replay.Checkpoint.CaptureStartedAt is null
                    && _replay.SeedCaptureStartedAt is null && _mutations.Count == 0 && _baseValues.Count == 0
                    && _catalog.Items.All(item => item.EstimatedMarketValues is null);
        }
    }
    public long WitnessedThroughCaptureSequence
    {
        get
        {
            lock (_sync)
            {
                var cp = _replay.Checkpoint;
                return cp.CaptureStartedAt is null ? 0 : Math.Max(cp.LastSnapshotCaptureSequence, cp.LastEventCaptureSequence);
            }
        }
    }
    public IReadOnlyList<CurrentPriceAcquiredAttempt> Attempts => _witness.Attempts;
    // For observers/reference fixtures only. Callers must not mutate owned item price lists.
    public IReadOnlyList<CurrentItemUserDataItem> Items => _catalog.Items;

    public void ValidateCatalog(IReadOnlyList<CurrentPriceCatalogKey> gatheringCatalog)
    {
        ArgumentNullException.ThrowIfNull(gatheringCatalog);
        if (!_catalogKeys.SequenceEqual(gatheringCatalog)
            || CurrentGatheringPriceBaselineAdapter.Fingerprint(gatheringCatalog) != _replay.CatalogFingerprint)
            throw new ArgumentException("The Gathering price timeline must use the exact certified ordered raw catalog.", nameof(gatheringCatalog));
    }

    public async Task<CurrentPriceReplayResult> AcquireAsync(TrackingPacketSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sealed) throw new InvalidOperationException("The Gathering price timeline has been sealed.");
            if (_quiesced) throw new InvalidOperationException("The Gathering price timeline has been quiesced.");
            return await _replay.AcquireAsync(snapshot, _witness, cancellationToken, _observer).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task QuiesceAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { lock (_sync) _quiesced = true; }
        finally { _gate.Release(); }
    }

    public bool IsIncompleteFor(DateTimeOffset captureStartedAt, long captureSequence)
    {
        if (captureSequence < 0 || !_isReady()) return true;
        lock (_sync)
        {
            var cp = _replay.Checkpoint;
            if (cp.RequiresRecovery || cp.CaptureStartedAt != captureStartedAt) return true;
            var witnessed = Math.Max(cp.LastSnapshotCaptureSequence, cp.LastEventCaptureSequence);
            if (captureSequence > witnessed) return true;
            if (_firstGapCaptureSequence is { } gap && captureSequence >= gap) return true;
            if (cp.Gaps != CurrentPriceReplayGap.None && _firstGapCaptureSequence is null) return true;
            return false;
        }
    }

    /// <summary>Exact WPF ItemController.GetItemByIndex(itemIndex).EstimatedMarketValues selection at a CaptureSequence barrier.</summary>
    public long? ResolveForNewItem(DateTimeOffset captureStartedAt, long captureSequence, int itemIndex)
    {
        if (itemIndex <= 0 || captureSequence <= 0) return null;
        var ordinal = _catalog.ResolveIndexOrdinal(itemIndex);
        return ordinal is { } target ? ResolveOrdinal(captureStartedAt, captureSequence, target) : null;
    }

    /// <summary>Exact WPF ItemController.GetItemByUniqueName(uniqueItemName).EstimatedMarketValues selection at a CaptureSequence barrier.</summary>
    public long? ResolveForBackfill(DateTimeOffset captureStartedAt, long captureSequence, string uniqueItemName)
    {
        if (string.IsNullOrEmpty(uniqueItemName) || captureSequence <= 0) return null;
        var ordinal = _catalog.ResolveOrdinal(uniqueItemName);
        return ordinal is { } target ? ResolveOrdinal(captureStartedAt, captureSequence, target) : null;
    }

    public async Task<CurrentGatheringPriceTimelineRecovery> CaptureRecoveryAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Verify live host integrity before capturing timeline recovery.
            var live = await _replay.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false);
            lock (_sync)
            {
                return new(
                    CurrentEstimatedPriceIngress.ContractVersion,
                    live.Scope,
                    live.CatalogFingerprint,
                    _replay.SeedCaptureStartedAt,
                    live.Checkpoint,
                    _firstGapCaptureSequence,
                    _retainedHistoryFromCaptureSequence,
                    CloneValues(_baseValues),
                    Array.AsReadOnly(_baseAssignments.ToArray()),
                    Array.AsReadOnly(_mutations.Select(CloneMutation).ToArray()));
            }
        }
        finally { _gate.Release(); }
    }

    public async Task RestoreRecoveryAsync(CurrentGatheringPriceTimelineRecovery recovery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recovery);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_sealed) throw new InvalidOperationException("The Gathering price timeline has been sealed.");
            if (_quiesced) throw new InvalidOperationException("The Gathering price timeline has been quiesced.");
            if (!_isReady() || _host.Values.Count != 0 || _replay.Checkpoint.CaptureStartedAt is not null
                || _replay.SeedCaptureStartedAt is not null || _mutations.Count != 0 || _baseValues.Count != 0
                || _catalog.Items.Any(item => item.EstimatedMarketValues is not null))
                throw new InvalidOperationException("Timeline recovery requires a fresh ready owner.");
            var rebuilt = ValidateAndMaterializeRecovery(recovery);
            var replayRecovery = new CurrentPriceReplayRecovery(recovery.Scope, recovery.CatalogFingerprint,
                recovery.Checkpoint, rebuilt.Values)
            { ContractVersion = CurrentEstimatedPriceIngress.ContractVersion, ItemAssignments = rebuilt.Assignments };
            if (recovery.SeedCaptureStartedAt is { } seed && recovery.Checkpoint.CaptureStartedAt is null)
                await _replay.RestoreSeedAsync(replayRecovery, seed, cancellationToken).ConfigureAwait(false);
            else
                await _replay.RestoreTimelineRecoveryAsync(replayRecovery, recovery.SeedCaptureStartedAt, cancellationToken).ConfigureAwait(false);
            lock (_sync)
            {
                _baseValues.Clear(); _baseValues.AddRange(CloneValues(recovery.BaseValues));
                _baseAssignments.Clear(); _baseAssignments.AddRange(recovery.BaseItemAssignments);
                _mutations.Clear(); _mutations.AddRange(recovery.Mutations.Select(CloneMutation));
                _firstGapCaptureSequence = recovery.FirstGapCaptureSequence;
                _retainedHistoryFromCaptureSequence = recovery.RetainedHistoryFromCaptureSequence;
                if (recovery.Checkpoint.Gaps != CurrentPriceReplayGap.None && _firstGapCaptureSequence is null)
                    _firstGapCaptureSequence = 0;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<CurrentGatheringPriceTimelineSeed> SealForTimelineAsync(DateTimeOffset captureStartedAt,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sealed) throw new InvalidOperationException("The Gathering price timeline is already sealed.");
            if (!_isReady()) throw new InvalidOperationException("The current price catalog owner is not ready.");
            var recovery = await _replay.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false);
            var seed = CertifySeed(recovery, _catalog, captureStartedAt);
            cancellationToken.ThrowIfCancellationRequested();
            _sealed = true;
            return seed;
        }
        finally { _gate.Release(); }
    }

    internal static CurrentGatheringPriceTimelineSeed CertifySeed(CurrentPriceReplayRecovery source,
        CurrentItemUserDataCatalog catalog, DateTimeOffset captureStartedAt)
    {
        var keys = Array.AsReadOnly(catalog.Items.Select(x => new CurrentPriceCatalogKey(x.Metadata.Index, x.Metadata.UniqueName)).ToArray());
        if (source.ContractVersion != CurrentEstimatedPriceIngress.ContractVersion || !ServerUserDataSwitchSequence.IsKnown(source.Scope.Server)
            || source.CatalogFingerprint != CurrentGatheringPriceBaselineAdapter.Fingerprint(keys)
            || source.Checkpoint.Gaps != CurrentPriceReplayGap.None || source.Checkpoint.RequiresRecovery
            || source.Checkpoint.CaptureStartedAt is not { } prefixCapture || prefixCapture >= captureStartedAt
            || source.Checkpoint.LastSnapshotCaptureSequence < source.Checkpoint.LastEventCaptureSequence
            || source.ItemAssignments is null || source.ItemAssignments.Count != keys.Count)
            throw new InvalidOperationException("A timeline seed requires a complete gap-free owned prefix sealed before a distinct capture.");
        for (var ordinal = 0; ordinal < keys.Count; ordinal++)
        {
            var assignment = source.ItemAssignments[ordinal];
            if (assignment is null || assignment.CatalogOrdinal != ordinal
                || assignment.ValueOrdinal < 0 || assignment.ValueOrdinal >= source.Values.Count)
                throw new InvalidOperationException("The timeline seed must retain every exact item assignment.");
        }
        foreach (var value in source.Values)
        {
            if (value is null || value.Values is null
                || value.Values.Any(x => x is null || x.Timestamp.Kind != DateTimeKind.Utc
                    || new DateTimeOffset(x.Timestamp) > captureStartedAt
                    || x.MarketValueInternal <= 0 || !Enum.IsDefined(x.Quality))
                || value.Values.Select(x => x.Quality).Distinct().Count() != value.Values.Count)
                throw new InvalidOperationException("The timeline seed cannot normalize unknown time, nonpositive values or duplicate/undefined qualities.");
        }
        return new(source, captureStartedAt, keys);
    }

    private async Task ApplySeedAsync(CurrentGatheringPriceTimelineSeed seed, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var certified = CertifySeed(seed.Source, _catalog, seed.TargetCaptureStartedAt);
            await _replay.RestoreSeedAsync(certified.Source, certified.TargetCaptureStartedAt, cancellationToken).ConfigureAwait(false);
            lock (_sync)
            {
                _baseValues.Clear(); _baseValues.AddRange(CloneValues(certified.Source.Values));
                _baseAssignments.Clear(); _baseAssignments.AddRange(certified.Source.ItemAssignments!);
                _mutations.Clear();
                _firstGapCaptureSequence = null;
                _retainedHistoryFromCaptureSequence = 0;
            }
        }
        finally { _gate.Release(); }
    }

    private long? ResolveOrdinal(DateTimeOffset captureStartedAt, long captureSequence, int catalogOrdinal)
    {
        if (!_isReady()) return null;
        lock (_sync)
        {
            var cp = _replay.Checkpoint;
            if (cp.CaptureStartedAt != captureStartedAt) return null;
            var witnessed = Math.Max(cp.LastSnapshotCaptureSequence, cp.LastEventCaptureSequence);
            if (captureSequence > witnessed) return null;
            if (_firstGapCaptureSequence is { } gap && captureSequence >= gap) return null;
            if (cp.Gaps != CurrentPriceReplayGap.None && _firstGapCaptureSequence is null) return null;
            if (captureSequence < _retainedHistoryFromCaptureSequence) return null;
            int? valueOrdinal = _baseAssignments[catalogOrdinal].ValueOrdinal;
            for (var i = _mutations.Count - 1; i >= 0; i--)
            {
                var m = _mutations[i];
                if (m.CaptureSequence <= captureSequence && m.AssignedCatalogOrdinal == catalogOrdinal)
                { valueOrdinal = m.ValueOrdinal; break; }
            }
            if (valueOrdinal is not { } targetValue) return 0L;
            IReadOnlyList<CurrentPriceRecoveryQuality>? list = null;
            for (var i = _mutations.Count - 1; i >= 0; i--)
            {
                var m = _mutations[i];
                if (m.CaptureSequence <= captureSequence && m.ValueOrdinal == targetValue)
                { list = m.Values; break; }
            }
            list ??= _baseValues[targetValue].Values;
            if (list.Count == 0) return 0L;
            var points = list.Select(row => new CurrentEstimatedQualityValue
            { Timestamp = row.Timestamp, MarketValueInternal = row.MarketValueInternal, Quality = row.Quality }).ToList();
            return EstimatedMarketValueSelection.CalculateNearestToAverage(points).MarketValueInternal;
        }
    }

    private (IReadOnlyList<CurrentPriceRecoveryValue> Values, IReadOnlyList<CurrentPriceRecoveryAssignment> Assignments)
        ValidateAndMaterializeRecovery(CurrentGatheringPriceTimelineRecovery recovery)
    {
        if (recovery.ContractVersion != CurrentEstimatedPriceIngress.ContractVersion
            || recovery.Scope != _host.Scope || recovery.CatalogFingerprint != _replay.CatalogFingerprint
            || recovery.Checkpoint is not { } cp || recovery.BaseValues is null || recovery.BaseItemAssignments is null
            || recovery.Mutations is null || recovery.RetainedHistoryFromCaptureSequence < 0
            || recovery.FirstGapCaptureSequence is < 0)
            throw new ArgumentException("Timeline recovery must retain valid scope, catalog and checkpoint lineage.", nameof(recovery));
        if (recovery.BaseItemAssignments.Count != _catalog.Items.Count)
            throw new ArgumentException("Timeline recovery must preserve every ordered base item assignment.", nameof(recovery));
        if (recovery.BaseValues.Any(v => v is null || v.Values is null || v.Values.Any(r => r is null)))
            throw new ArgumentException("Timeline recovery base values cannot contain nulls.", nameof(recovery));
        var workingValues = recovery.BaseValues.Select(v => new CurrentPriceRecoveryValue(v.UniqueName, Array.AsReadOnly(v.Values.ToArray()))).ToList();
        var workingAssignments = new CurrentPriceRecoveryAssignment[_catalog.Items.Count];
        for (var i = 0; i < workingAssignments.Length; i++)
        {
            var a = recovery.BaseItemAssignments[i];
            if (a is null || a.CatalogOrdinal != i || a.ValueOrdinal < 0 || a.ValueOrdinal >= workingValues.Count)
                throw new ArgumentException("Timeline recovery base item assignments are invalid.", nameof(recovery));
            workingAssignments[i] = a;
        }
        if (cp.CaptureStartedAt is null && (recovery.Mutations.Count > 0 || recovery.RetainedHistoryFromCaptureSequence != 0))
            throw new ArgumentException("Unstarted timeline recovery cannot carry within-capture mutations.", nameof(recovery));
        if (recovery.FirstGapCaptureSequence is not null && cp.Gaps == CurrentPriceReplayGap.None)
            throw new ArgumentException("Timeline recovery cannot record a gap boundary without a checkpoint gap.", nameof(recovery));
        if (recovery.RetainedHistoryFromCaptureSequence > Math.Max(cp.LastEventCaptureSequence, cp.LastSnapshotCaptureSequence) + 1)
            throw new ArgumentException("Timeline recovery retained-history watermark exceeds the checkpoint.", nameof(recovery));
        if (recovery.Mutations.Count > _maxRetainedMutations)
            throw new ArgumentException("Timeline recovery exceeds maximum retained mutation count.", nameof(recovery));
        long prevSeq = 0, prevCap = recovery.RetainedHistoryFromCaptureSequence - 1;
        foreach (var m in recovery.Mutations)
        {
            if (m is null || m.Sequence <= prevSeq || m.Sequence > cp.LastSequence
                || m.CaptureSequence <= prevCap || m.CaptureSequence > cp.LastEventCaptureSequence
                || m.Sequence > m.CaptureSequence || m.Values is null || m.Values.Any(r => r is null)
                || m.ValueOrdinal < 0 || m.ValueOrdinal > workingValues.Count
                || m.AssignedCatalogOrdinal < 0 || m.AssignedCatalogOrdinal >= workingAssignments.Length)
                throw new ArgumentException("Timeline recovery contains malformed mutation ordering or ordinals.", nameof(recovery));
            if (m.ValueOrdinal == workingValues.Count)
                workingValues.Add(new(m.UniqueName, Array.AsReadOnly(m.Values.ToArray())));
            else
                workingValues[m.ValueOrdinal] = new(m.UniqueName, Array.AsReadOnly(m.Values.ToArray()));
            if (m.AssignedCatalogOrdinal is { } assigned)
                workingAssignments[assigned] = new(assigned, m.ValueOrdinal);
            prevSeq = m.Sequence;
            prevCap = m.CaptureSequence;
        }
        return (Array.AsReadOnly(workingValues.ToArray()), Array.AsReadOnly(workingAssignments));
    }

    private void OnCaptureTransition(bool isRestart)
    {
        lock (_sync)
        {
            if (!isRestart) return;
            // Fold all prior mutations into the new capture's base so the restarted capture starts from live state.
            FoldAllMutationsIntoBaseLocked();
            _retainedHistoryFromCaptureSequence = 0;
            _firstGapCaptureSequence = 0;
        }
    }

    private void OnGap(long atCaptureSequence)
    {
        lock (_sync)
        {
            var normalized = Math.Max(0, atCaptureSequence);
            _firstGapCaptureSequence = _firstGapCaptureSequence is { } existing
                ? Math.Min(existing, normalized)
                : normalized;
        }
    }

    private void OnObserved(long sequence, long captureSequence, int valueOrdinal, string? uniqueName,
        IReadOnlyList<CurrentPriceRecoveryQuality> values, int? assignedCatalogOrdinal)
    {
        lock (_sync)
        {
            _mutations.Add(new(sequence, captureSequence, valueOrdinal, uniqueName, values, assignedCatalogOrdinal));
            while (_mutations.Count > _maxRetainedMutations)
            {
                var evicted = _mutations[0];
                _mutations.RemoveAt(0);
                ApplyMutationToBaseLocked(evicted);
                _retainedHistoryFromCaptureSequence = Math.Max(_retainedHistoryFromCaptureSequence, evicted.CaptureSequence + 1);
            }
        }
    }

    private void FoldAllMutationsIntoBaseLocked()
    {
        foreach (var mutation in _mutations) ApplyMutationToBaseLocked(mutation);
        _mutations.Clear();
    }

    private void ApplyMutationToBaseLocked(CurrentGatheringPriceMutation mutation)
    {
        var copy = new CurrentPriceRecoveryValue(mutation.UniqueName, Array.AsReadOnly(mutation.Values.ToArray()));
        if (mutation.ValueOrdinal == _baseValues.Count) _baseValues.Add(copy);
        else _baseValues[mutation.ValueOrdinal] = copy;
        if (mutation.AssignedCatalogOrdinal is { } assigned)
            _baseAssignments[assigned] = new(assigned, mutation.ValueOrdinal);
    }

    private static IReadOnlyList<CurrentPriceRecoveryValue> CloneValues(IReadOnlyList<CurrentPriceRecoveryValue> values)
        => Array.AsReadOnly(values.Select(v => new CurrentPriceRecoveryValue(v.UniqueName, Array.AsReadOnly(v.Values.ToArray()))).ToArray());

    private static CurrentGatheringPriceMutation CloneMutation(CurrentGatheringPriceMutation m)
        => m with { Values = Array.AsReadOnly(m.Values.ToArray()) };

    private sealed class TimelineObserver(CurrentGatheringPriceTimeline owner) : ICurrentPriceReplayObserver
    {
        public void OnCaptureTransition(DateTimeOffset captureStartedAt, bool isRestart) => owner.OnCaptureTransition(isRestart);
        public void OnGap(CurrentPriceReplayGap reason, long atCaptureSequence) => owner.OnGap(atCaptureSequence);
        public void OnObserved(long sequence, long captureSequence, int valueOrdinal, string? uniqueName,
            IReadOnlyList<CurrentPriceRecoveryQuality> values, int? assignedCatalogOrdinal)
            => owner.OnObserved(sequence, captureSequence, valueOrdinal, uniqueName, values, assignedCatalogOrdinal);
    }
}
