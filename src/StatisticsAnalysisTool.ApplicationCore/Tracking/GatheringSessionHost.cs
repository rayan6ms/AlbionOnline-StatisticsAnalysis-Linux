using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record GatheringSessionChoice(Guid? SessionId, string CharacterName, DateTime? StartedAtUtc,
    DateTime? EndedAtUtc, bool IsActive, bool CanDelete);
public sealed record GatheringSessionHostSnapshot(IReadOnlyList<GatheringSessionRow> Rows,
    IReadOnlyList<GatheringSessionChoice> Choices, Guid? SelectedSessionId, CharacterTrackingSession? ActiveSession,
    bool HasSequenceGap, bool HasIncompleteIdentity, bool HasIncompleteContext, string? Error);

internal sealed record GatheringProjectionCommit(GatheringSessionHostSnapshot Host, Guid Revision, Guid PreviousRevision,
    bool RequiresRebuild, IReadOnlyList<GatheringOwnedRow> Rows, IReadOnlyList<Guid> ChangedRows);

/// <summary>
/// Dormant explicit-path host. Each changed snapshot/command atomically commits
/// its rows and replay proof before publication. Catalog/price providers must
/// supply audited event-time metadata; this does not bind the production UI.
/// </summary>
public sealed class GatheringSessionHost
{
    private readonly IGatheringSessionRecordStore _store;
    private readonly Func<int, GatheringItemContext?> _item;
    private readonly Func<string, string?> _worldType;
    private readonly Func<string, TrackingGatheringEvent, long?>? _priceAtEvent;
    private readonly IGatheringEventPriceProvider? _currentPriceProvider;
    private readonly Func<string, string?>? _resolveOriginalItemName;
    private readonly Func<TrackingCharacterLifecycleEvent, bool?>? _mapTrackingAllowed;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private GatheringSessionReplayService _replay;
    private GatheringReplayStorageState _state;
    private List<GatheringOwnedRow> _rows = [];
    private Guid? _selected;
    private bool _loaded;
    private string? _error;
    private Guid _previousRevision;
    private bool _requiresRebuild = true;
    private IReadOnlyList<Guid> _changedRows = [];
    private volatile GatheringProjectionCommit _projectionCommit = new(new([], [], null, null, false, false, false, null), Guid.Empty,
        Guid.Empty, true, [], []);
    private volatile GatheringSessionHostSnapshot _current = new([], [], null, null, false, false, false, null);

    public GatheringSessionHost(IGatheringSessionRecordStore store, Func<int, GatheringItemContext?> item,
        Func<string, string?> worldType, Func<string, TrackingGatheringEvent, long?>? priceAtEvent = null,
        Func<string, string?>? resolveOriginalItemName = null,
        Func<TrackingCharacterLifecycleEvent, bool?>? mapTrackingAllowed = null,
        IGatheringEventPriceProvider? currentPriceProvider = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _item = item ?? throw new ArgumentNullException(nameof(item));
        _worldType = worldType ?? throw new ArgumentNullException(nameof(worldType));
        if (currentPriceProvider is not null)
        {
            if (priceAtEvent is not null)
                throw new ArgumentException("Do not combine a current witnessed price provider with a legacy backfill callback.", nameof(currentPriceProvider));
            if (currentPriceProvider.Server != store.Server)
                throw new ArgumentException("The current Gathering price provider must belong to this server.", nameof(currentPriceProvider));
        }
        _priceAtEvent = priceAtEvent;
        _currentPriceProvider = currentPriceProvider;
        _resolveOriginalItemName = resolveOriginalItemName;
        _mapTrackingAllowed = mapTrackingAllowed;
        _replay = new(store.Server); _state = new() { Server = store.Server };
    }
    public GatheringSessionHost(IGatheringSessionRecordStore store, GatheringItemCatalog catalog,
        Func<string, string?> worldType, Func<TrackingCharacterLifecycleEvent, bool?>? mapTrackingAllowed = null,
        IGatheringEventPriceProvider? currentPriceProvider = null)
        : this(store, (catalog ?? throw new ArgumentNullException(nameof(catalog))).Resolve, worldType,
            resolveOriginalItemName: name => catalog.Resolve(name)?.UniqueName, mapTrackingAllowed: mapTrackingAllowed,
            currentPriceProvider: currentPriceProvider) { }
    public GatheringSessionHostSnapshot Current
    {
        get { var current = _current; return current with { Rows = current.Rows.Select(GatheringSessionRecordCodec.Clone).ToArray(), Choices = current.Choices.ToArray() }; }
    }
    internal GatheringProjectionCommit ProjectionCommit => _projectionCommit;
    internal GatheringReplayStorageState ReplayState => _state;
    public async Task<bool> LoadAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_loaded) throw new InvalidOperationException("Load Gathering storage only once.");
            var loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (loaded.Error is not null) { _error = loaded.Error; Publish(); return false; }
            var rows = loaded.Rows.Select((row, i) => new GatheringOwnedRow(GatheringSessionRecordCodec.Clone(row),
                loaded.State?.RowProofs[i] is { } proof ? proof with { IsClosed = true }
                    : new(Guid.NewGuid(), null, true, null, 0))).ToList();
            var state = loaded.State ?? new() { Server = _store.Server, NeedsReplayBaseline = rows.Count > 0 };
            var checkpoint = state.Replay;
            var active = checkpoint.Sessions.LastOrDefault(x => x.EndedAtUtc is null);
            var resume = state.ResumeAfterRecovery ?? (active is not null && checkpoint.ActiveLoginSequence is { } login
                ? new GatheringPendingResume(active.CharacterName, login) : null);
            checkpoint = checkpoint with
            {
                Sessions = checkpoint.Sessions.Select(x => CharacterSessionLifecycle.End(x,
                    rows.Where(r => r.Row.SessionId == x.Id).Select(r => new DateTime(r.Row.Timestamp, DateTimeKind.Utc))
                        .DefaultIfEmpty(x.StartedAtUtc).Max())!).ToArray(),
                ActiveLoginSequence = null, FishingResetCaptureSequence = checkpoint.LastCaptureSequence
            };
            Prune(rows, nowUtc);
            state = state with { Replay = checkpoint, ResumeAfterRecovery = resume, PendingSaveCalls = 0 };
            _state = state; // expected revision only; nothing is published until recovery is durable
            _loaded = await Commit(rows, state, cancellationToken).ConfigureAwait(false);
            return _loaded;
        }
        finally { _gate.Release(); }
    }
    public async Task<GatheringSessionHostSnapshot> ApplyAsync(TrackingPacketSnapshot snapshot,
        bool isGatheringActive = true, string? mainTrackingCharacterName = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireLoaded();
            if (!_state.NeedsReplayBaseline
                && _state.ResumeAfterRecovery is null
                && snapshot.CaptureStartedAt is not null
                && snapshot.CaptureStartedAt == _state.Replay.CaptureStartedAt
                && snapshot.LatestCaptureSequence == _state.Replay.LastCaptureSequence
                && (snapshot.LatestGatheringEventSequence ?? 0) <= _state.Replay.LastGatheringSequence
                && (snapshot.LatestFishingCompletionSequence ?? 0) <= _state.Replay.LastFishingCompletionSequence
                && (snapshot.LatestCharacterLifecycleSequence ?? 0) <= _state.Replay.LastLifecycleSequence)
            {
                return Current;
            }

            var replay = new GatheringSessionReplayService(_store.Server); replay.Restore(_replay.CreateCheckpoint());
            var rows = _rows.Select(x => new GatheringOwnedRow(GatheringSessionRecordCodec.Clone(x.Row), x.Proof)).ToList();
            var state = _state;
            var before = replay.CreateCheckpoint();
            if (state.NeedsReplayBaseline && snapshot.CaptureStartedAt is not null && snapshot.LatestCaptureSequence is { } order
                && snapshot.LatestCharacterLifecycleSequence is { } lifecycle)
            {
                replay.Restore(before with { CaptureStartedAt = snapshot.CaptureStartedAt, LastCaptureSequence = order,
                    LastLifecycleSequence = lifecycle, LastGatheringSequence = snapshot.LatestGatheringEventSequence ?? 0,
                    LastFishingCompletionSequence = snapshot.LatestFishingCompletionSequence ?? 0,
                    ResourceBoundarySequence = 0, HasSequenceGap = true, HasIncompleteIdentity = true,
                    LastLifecycleWasLogout = snapshot.LatestCharacterLifecycleEvent?.Kind == TrackingCharacterLifecycleKind.LogoutConfirmed });
                state = state with { NeedsReplayBaseline = false, ResumeAfterRecovery = null };
                before = replay.CreateCheckpoint();
            }
            if (state.ResumeAfterRecovery is { } resume && snapshot.CaptureStartedAt == before.CaptureStartedAt)
            {
                var fishByCompletion = snapshot.GatheringEvents.ToLookup(x => x.FishingCompletionSequence);
                var first = snapshot.GatheringEvents.Where(x => x.Sequence > before.LastGatheringSequence
                        && x.FishingCompletionSequence is null)
                    .Concat(snapshot.FishingCompletions.Where(x => x.Sequence > before.LastFishingCompletionSequence
                            && x.FirstGatheringSequence == before.LastGatheringSequence + 1
                            && GatheringSessionReplayService.IsCompleteBatch(x, fishByCompletion[x.Sequence].OrderBy(row => row.Sequence).ToArray()))
                        .Select(x => x.Context))
                    .OrderBy(x => x.CaptureSequence).FirstOrDefault();
                var earlierLifecycle = snapshot.CharacterLifecycleEvents.Append(snapshot.LatestCharacterLifecycleEvent)
                    .OfType<TrackingCharacterLifecycleEvent>().Any(x => x.Sequence > before.LastLifecycleSequence
                        && (first is null || x.CaptureSequence <= first.CaptureSequence));
                if (!earlierLifecycle && first is { Player: not null, RowTimestampUtc: not null }
                    && first.CharacterLifecycleSequence == before.LastLifecycleSequence && first.LoginSequence == resume.LoginSequence
                    && first.Player.CharacterName == resume.CharacterName && first.Player.Server == _store.Server
                    && (!first.HasBeenFished || first.FishingStartedCaptureSequence > before.FishingResetCaptureSequence)
                    && first.CaptureSequence > before.LastCaptureSequence)
                {
                    replay.ResumeForHost(resume.CharacterName, first.RowTimestampUtc.Value.UtcDateTime, resume.LoginSequence);
                    state = state with { ResumeAfterRecovery = null };
                }
            }
            var attributed = replay.Apply(snapshot, mainTrackingCharacterName, _mapTrackingAllowed);
            var changes = new HashSet<Guid>();
            var after = replay.CreateCheckpoint();
            var prices = _currentPriceProvider is null
                && after.CaptureStartedAt == snapshot.CaptureStartedAt && after.CaptureStartedAt is not null
                && after.LastCaptureSequence == snapshot.LatestCaptureSequence
                ? new GatheringEventPriceReplay(state.Prices, before, snapshot, _store.Server, _item) : null;
            var boundaryCapture = before.CaptureStartedAt;
            var boundary = before.ResourceBoundarySequence;
            foreach (var value in attributed)
            {
                CloseAtBoundary(rows, value.CaptureStartedAt, value.ResourceBoundarySequence, ref boundaryCapture, ref boundary);
                // WPF's Gathering toggle gates harvesting, not successful fishing finishes.
                if (!value.Event.HasBeenFished && !isGatheringActive) continue;
                prices?.Advance(value.Event.CaptureSequence ?? 0);
                if (value.Completion is { } completion)
                {
                    var completed = completion.Context.CompletedAtUtc is not null
                        && completion.Context.RowTimestampUtc is not null
                        && GatheringLocationClassifier.Resolve(completion.Context.Location, _worldType) is not null;
                    if (!completed) state = state with { HasIncompleteContext = true };
                    foreach (var fish in value.FishingItems)
                    {
                        if (!completed || !Materialize(rows, value with { Event = fish }, prices, ref state, changes, prune: false))
                        { completed = false; break; }
                    }
                    if (completed)
                    {
                        Prune(rows, completion.Context.CompletedAtUtc!.Value.UtcDateTime);
                        state = CompleteCall(rows, state, completion.Context.CompletedAtUtc.Value.UtcDateTime);
                    }
                }
                else if (value.Event.HasBeenFished)
                {
                    // Old v2 evidence has no batch outcome; append it without inferring trailing completion work.
                    Materialize(rows, value, prices, ref state, changes, prune: false);
                    state = state with { HasIncompleteContext = true };
                }
                else if (Materialize(rows, value, prices, ref state, changes))
                    state = value.Event.CompletedAtUtc is { } completed
                        ? CompleteCall(rows, state, completed.UtcDateTime) : state with { HasIncompleteContext = true };
            }
            if (prices is not null)
            {
                var priceCheckpoint = prices.Finish();
                state = state with { Prices = priceCheckpoint,
                    HasIncompleteContext = state.HasIncompleteContext || priceCheckpoint.IsIncomplete };
            }
            else if (_currentPriceProvider is not null && after.CaptureStartedAt is { } currentCapture
                && after.CaptureStartedAt == snapshot.CaptureStartedAt && after.LastCaptureSequence == snapshot.LatestCaptureSequence
                && _currentPriceProvider.IsIncompleteFor(currentCapture, after.LastCaptureSequence))
            {
                state = state with { HasIncompleteContext = true };
            }
            if (after.CaptureStartedAt is { } capture)
                CloseAtBoundary(rows, capture, after.ResourceBoundarySequence, ref boundaryCapture, ref boundary);
            if (replay.ActiveSession is not null || after.LastLifecycleWasLogout || after.CaptureStartedAt != before.CaptureStartedAt)
                state = state with { ResumeAfterRecovery = null };
            state = state with { Replay = after };
            if (Unchanged(rows, state, attributed.Count == 0 && changes.Count == 0)) return Current;
            await Commit(rows, state, cancellationToken, changes.ToArray(), requiresRebuild: false).ConfigureAwait(false);
            return Current;
        }
        finally { _gate.Release(); }
    }
    private bool Materialize(List<GatheringOwnedRow> rows, GatheringSessionAttribution value, GatheringEventPriceReplay? prices,
        ref GatheringReplayStorageState state, HashSet<Guid> changes, bool prune = true)
    {
        var evt = value.Event;
        var existing = evt.HasBeenFished ? -1 : rows.FindIndex(x => x.Row.SessionId == value.SessionId
            && !x.Proof.IsClosed && x.Proof.ObjectId == evt.ObjectId);
        if (existing >= 0)
        {
            var owned = rows[existing]; var row = owned.Row;
            var price = row.EstimatedMarketValueInternal;
            if (price / 10_000 <= 0)
            {
                long? resolved;
                if (_currentPriceProvider is not null)
                {
                    resolved = evt.CaptureSequence is > 0 && !string.IsNullOrWhiteSpace(row.UniqueItemName)
                        ? _currentPriceProvider.ResolveForBackfill(value.CaptureStartedAt, evt.CaptureSequence.Value, row.UniqueItemName)
                        : null;
                }
                else
                {
                    resolved = _priceAtEvent?.Invoke(row.UniqueItemName!, evt)
                        ?? OriginalPrice(prices, row.UniqueItemName!)
                        ?? (_item(evt.ItemIndex)?.UniqueName == row.UniqueItemName ? evt.EstimatedMarketValueInternal : (long?) null);
                }
                if (resolved.HasValue) price = resolved.Value;
                else state = state with { HasIncompleteContext = true };
            }
            rows[existing] = owned with { Row = row with { EstimatedMarketValueInternal = price,
                GainedStandardAmount = unchecked(row.GainedStandardAmount + evt.StandardAmount),
                GainedBonusAmount = unchecked(row.GainedBonusAmount + evt.CollectorBonusAmount),
                GainedPremiumBonusAmount = unchecked(row.GainedPremiumBonusAmount + evt.PremiumBonusAmount),
                MiningProcesses = unchecked(row.MiningProcesses + 1) } };
            changes.Add(owned.Proof.RowId);
            return true;
        }
        var item = _item(evt.ItemIndex);
        var mapType = GatheringLocationClassifier.Resolve(evt.Location, _worldType);
        if (item is null || string.IsNullOrWhiteSpace(item.UniqueName) || mapType is null
            || evt.RowTimestampUtc is null || evt.CompletedAtUtc is null)
        { state = state with { HasIncompleteContext = true }; return false; }
        long resolvedPrice;
        if (_currentPriceProvider is not null)
        {
            var currentPrice = evt.CaptureSequence is > 0
                ? _currentPriceProvider.ResolveForNewItem(value.CaptureStartedAt, evt.CaptureSequence.Value, evt.ItemIndex)
                : null;
            if (currentPrice.HasValue) resolvedPrice = currentPrice.Value;
            else { resolvedPrice = 0; state = state with { HasIncompleteContext = true }; }
        }
        else
        {
            resolvedPrice = prices?.Resolve(item.UniqueName) ?? evt.EstimatedMarketValueInternal;
        }
        var newRow = new GatheringSessionRow
        {
            Timestamp = evt.RowTimestampUtc.Value.UtcTicks, SessionId = value.SessionId, CharacterName = value.CharacterName,
            UniqueItemName = item.UniqueName, GainedFame = item.GainedFame,
            GainedStandardAmount = evt.StandardAmount, GainedBonusAmount = evt.HasBeenFished ? 0 : evt.CollectorBonusAmount,
            GainedPremiumBonusAmount = evt.HasBeenFished ? 0 : evt.PremiumBonusAmount, MiningProcesses = evt.HasBeenFished ? 0 : 1,
            ClusterIndex = evt.Location!.ClusterIndex, InstanceName = evt.Location.InstanceName, MapType = mapType.Value,
            HasBeenFished = evt.HasBeenFished,
            EstimatedMarketValueInternal = resolvedPrice
        };
        rows.Add(new(newRow, new(Guid.NewGuid(), evt.ObjectId, false, value.CaptureStartedAt, value.ResourceBoundarySequence)));
        changes.Add(rows[^1].Proof.RowId);
        if (prune) Prune(rows, evt.CompletedAtUtc.Value.UtcDateTime);
        return true;
    }
    private static GatheringReplayStorageState CompleteCall(List<GatheringOwnedRow> rows, GatheringReplayStorageState state, DateTime nowUtc)
    {
        state = state with { CompletedMutationCalls = checked(state.CompletedMutationCalls + 1),
            PendingSaveCalls = GatheringSavePolicy.NextCall(state.PendingSaveCalls) };
        return GatheringSavePolicy.IsDue(state.PendingSaveCalls)
            ? state with { PendingSaveCalls = 0, LastSaveImage = new(GatheringSaveReason.Cadence, nowUtc,
                state.CompletedMutationCalls, GatheringSessionRecordCodec.Serialize(rows.Select(x => x.Row).ToArray())) } : state;
    }
    public async Task<bool> SaveImageAsync(DateTime nowUtc, GatheringSaveReason reason, CancellationToken cancellationToken = default)
    {
        if (nowUtc.Kind != DateTimeKind.Utc || !Enum.IsDefined(reason) || reason == GatheringSaveReason.Cadence)
            throw new ArgumentException("Explicit saves need UTC and a manual/map/shutdown reason.");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireLoaded();
            var saved = _rows.Where(x => x.Row.Timestamp >= CharacterSessionRetention.GatheringCutoff(nowUtc).Ticks).Select(x => x.Row).ToArray();
            return await Commit(_rows.ToList(), _state with { LastSaveImage = new(reason, nowUtc, _state.CompletedMutationCalls,
                GatheringSessionRecordCodec.Serialize(saved)) }, cancellationToken, [], requiresRebuild: false).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    public async Task<bool> SeedPricesAsync(GatheringPriceBaseline baseline, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireLoaded();
            if (_currentPriceProvider is not null)
                throw new InvalidOperationException("Legacy price baselines cannot seed a host bound to a current witnessed price timeline.");
            if (baseline.Server != _store.Server || _state.Replay.CaptureStartedAt is not null
                || _state.Prices.CaptureStartedAt is not null || _state.Prices.BaselineCaptureStartedAt is not null)
                throw new InvalidOperationException("Price baselines must belong to this server and precede capture consumption.");
            var values = baseline.Values.ToArray();
            return await Commit(_rows.ToList(), _state with { Prices = new() { BaselineCaptureStartedAt = baseline.CaptureStartedAt,
                Values = values } }, cancellationToken, [], requiresRebuild: false).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    private long? OriginalPrice(GatheringEventPriceReplay? prices, string name)
    {
        var resolved = _resolveOriginalItemName is null ? name : _resolveOriginalItemName(name);
        return resolved is null ? null : prices?.Resolve(resolved);
    }
    public async Task<bool> SaveAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { RequireLoaded(); var rows = _rows.ToList(); Prune(rows, nowUtc); return await Commit(rows, _state, cancellationToken).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }
    public async Task<bool> ResetAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireLoaded(); var replay = new GatheringSessionReplayService(_store.Server); replay.Restore(_replay.CreateCheckpoint());
            var old = replay.ActiveSession?.Id; if (!replay.Reset(nowUtc)) return false;
            var rows = _rows.Where(x => x.Row.SessionId != old).ToList(); Prune(rows, nowUtc);
            var state = _state with { Replay = replay.CreateCheckpoint(), ResumeAfterRecovery = null };
            if (_rows.Any(x => x.Row.SessionId == old)) state = WithManualImage(rows, state, nowUtc);
            return await Commit(rows, state, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    public async Task<bool> DeleteAsync(Guid sessionId, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireLoaded(); if (_replay.ActiveSession?.Id == sessionId || !_rows.Any(x => x.Row.SessionId == sessionId)) return false;
            var rows = _rows.Where(x => x.Row.SessionId != sessionId).ToList(); Prune(rows, nowUtc);
            var replay = new GatheringSessionReplayService(_store.Server); replay.Restore(_replay.CreateCheckpoint()); replay.Delete(sessionId);
            return await Commit(rows, WithManualImage(rows, _state with { Replay = replay.CreateCheckpoint() }, nowUtc), cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }
    private static GatheringReplayStorageState WithManualImage(List<GatheringOwnedRow> rows, GatheringReplayStorageState state, DateTime nowUtc)
        => state with { LastSaveImage = new(GatheringSaveReason.Manual, nowUtc, state.CompletedMutationCalls,
            GatheringSessionRecordCodec.Serialize(rows.Where(x => x.Row.Timestamp >= CharacterSessionRetention.GatheringCutoff(nowUtc).Ticks)
                .Select(x => x.Row).ToArray())) };
    public async Task<bool> SelectAsync(Guid? sessionId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireLoaded(); if (sessionId.HasValue && !_current.Choices.Any(x => x.SessionId == sessionId)) return false;
            _selected = sessionId; Publish(); return true;
        }
        finally { _gate.Release(); }
    }
    private bool Unchanged(List<GatheringOwnedRow> rows, GatheringReplayStorageState state, bool rowsUntouched)
    {
        if (!rowsUntouched
            && JsonSerializer.Serialize(rows, GatheringSessionRecordCodec.JsonOptions)
               != JsonSerializer.Serialize(_rows, GatheringSessionRecordCodec.JsonOptions))
        {
            return false;
        }

        if (rowsUntouched && rows.Count == _rows.Count)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Proof != _rows[i].Proof)
                {
                    return false;
                }
            }
        }

        return JsonSerializer.Serialize(state, GatheringSessionRecordCodec.JsonOptions)
               == JsonSerializer.Serialize(_state, GatheringSessionRecordCodec.JsonOptions);
    }
    private async Task<bool> Commit(List<GatheringOwnedRow> rows, GatheringReplayStorageState state, CancellationToken cancellationToken,
        IReadOnlyList<Guid>? changedRows = null, bool requiresRebuild = true)
    {
        var candidate = state with { Revision = Guid.NewGuid(), RowProofs = rows.Select(x => x.Proof).ToArray() };
        var result = await _store.CommitAsync(rows.Select(x => x.Row).ToArray(), candidate, _state.Revision, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded)
        {
            _previousRevision = _state.Revision;
            _requiresRebuild = requiresRebuild; _changedRows = changedRows?.ToArray() ?? [];
            _rows = rows; _state = candidate;
            _replay = new(_store.Server); _replay.Restore(candidate.Replay);
        }
        _error = result.Error; Publish(); return result.Succeeded;
    }
    private static void Prune(List<GatheringOwnedRow> rows, DateTime nowUtc)
        => rows.RemoveAll(x => x.Row.Timestamp < CharacterSessionRetention.GatheringCutoff(nowUtc).Ticks);
    private static void CloseAtBoundary(List<GatheringOwnedRow> rows, DateTimeOffset capture, long boundary,
        ref DateTimeOffset? previousCapture, ref long previousBoundary)
    {
        if (boundary > 0 && (capture != previousCapture || boundary != previousBoundary))
            for (var i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Proof = rows[i].Proof with { IsClosed = true } };
        previousCapture = capture; previousBoundary = boundary;
    }
    private void Publish()
    {
        var active = _replay.ActiveSession;
        var choices = new List<GatheringSessionChoice> { new(null, string.Empty, null, null, false, false) };
        if (active is not null) choices.Add(new(active.Id, active.CharacterName, active.StartedAtUtc, null, true, false));
        choices.AddRange(_rows.Select(x => x.Row).Where(x => x.SessionId != active?.Id).GroupBy(x => x.SessionId)
            .Select(g => new GatheringSessionChoice(g.Key, g.Select(x => x.CharacterName).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? string.Empty,
                new DateTime(g.Min(x => x.Timestamp), DateTimeKind.Utc), new DateTime(g.Max(x => x.Timestamp), DateTimeKind.Utc), false, true))
            .OrderByDescending(x => x.StartedAtUtc));
        if (_selected.HasValue && choices.All(x => x.SessionId != _selected)) _selected = null;
        _current = new(_rows.Select(x => x.Row).ToArray(), choices.ToArray(), _selected, active,
            _replay.HasSequenceGap, _replay.HasIncompleteIdentity, _state.HasIncompleteContext, _error);
        _projectionCommit = new(_current, _state.Revision, _previousRevision, _requiresRebuild, _rows.ToArray(), _changedRows);
    }
    private void RequireLoaded() { if (!_loaded) throw new InvalidOperationException("Load Gathering storage before use."); }
}
