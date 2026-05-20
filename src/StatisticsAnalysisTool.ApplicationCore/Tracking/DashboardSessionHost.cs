using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DashboardStatisticContext(int MapType, int DungeonMode, int ClusterMode, int CityFaction = 0);
public sealed record DashboardSessionChoice(Guid? SessionId, CharacterTrackingSession? Session, bool CanDelete);
public sealed record DashboardSessionHostSnapshot(
    IReadOnlyList<DashboardSessionRecordFile> Files,
    IReadOnlyList<DashboardSessionChoice> Choices,
    Guid? SelectedSessionId,
    CharacterTrackingSession? ActiveSession,
    IReadOnlyList<Guid> DirtySessionIds,
    bool HasSequenceGap,
    bool HasIncompleteIdentity,
    bool HasIncompleteContext,
    string? Error)
{
    // Null is the historical fallback for manually constructed older images.
    // Loaded/rebuilt prefixes are historical; later append rows remain live.
    public IReadOnlyDictionary<Guid, int>? HistoricalEntryCounts { get; init; }
    public long FullRefreshVersion { get; init; }
    public HashSet<DashboardStatisticEntry> HistoricalEntries()
    {
        var rows = new HashSet<DashboardStatisticEntry>(ReferenceEqualityComparer.Instance);
        foreach (var file in Files)
            foreach (var row in file.Entries.Take(HistoricalEntryCounts?.GetValueOrDefault(file.Session.Id) ?? file.Entries.Count)) rows.Add(row);
        return rows;
    }
}

/// <summary>
/// Dormant, explicit-path Dashboard host. Ingestion, selection and commands
/// serialize; a save snapshots versions and permits ingestion during I/O.
/// The caller supplies audited classification; missing metadata is never guessed.
/// </summary>
public sealed class DashboardSessionHost
{
    private readonly IDashboardSessionRecordStore _store;
    private readonly Func<TrackingSessionEvent, DashboardStatisticContext?> _context;
    private readonly Dashboard.DashboardLootEntryProvider? _loot;
    private readonly Dashboard.DashboardCombatEntryProvider? _combat;
    private readonly Dashboard.DashboardMobsEntryProvider? _mobs;
    private readonly Func<TrackingSessionEvent, bool?>? _trackingAllowed;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly SemaphoreSlim _persistence = new(1, 1);
    private CharacterSessionReplayService _replay = new();
    private Dictionary<Guid, DashboardSessionRecordFile> _files = [];
    private Dictionary<Guid, int> _historicalCounts = [];
    private long _fullRefreshVersion;
    private readonly Dictionary<Guid, long> _dirtyVersions = [];
    private long _version;
    private long _metadataVersion;
    private long _savedMetadataVersion;
    private volatile CharacterSessionReplayCheckpoint _publishedReplay = new(null, 0, [], [], false, false);
    private Guid _revision;
    private Guid? _selected;
    private bool _initialized;
    private bool _missingBaseline;
    private bool _incompleteContext;
    private CharacterTrackingSession? _resumeAfterLoad;
    private DateTime _nextCleanupUtc;
    private int _retentionDays = 365;
    private string? _error;
    private volatile DashboardSessionHostSnapshot _current = new([], [], null, null, [], false, false, false, null);

    public DashboardSessionHost(IDashboardSessionRecordStore store,
        Func<TrackingSessionEvent, DashboardStatisticContext?> context, Dashboard.DashboardLootEntryProvider? loot = null,
        Dashboard.DashboardCombatEntryProvider? combat = null, Dashboard.DashboardMobsEntryProvider? mobs = null,
        Func<TrackingSessionEvent, bool?>? trackingAllowed = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _loot = loot;
        _combat = combat;
        _mobs = mobs;
        _trackingAllowed = trackingAllowed;
    }

    public DashboardSessionHostSnapshot Current
    {
        get
        {
            var current = _current;
            return current with
            {
                Files = current.Files.Select(DashboardSessionRecordCodec.CloneInMemory).ToArray(),
                Choices = current.Choices.ToArray(), DirtySessionIds = current.DirtySessionIds.ToArray(),
                HistoricalEntryCounts = current.HistoricalEntryCounts?.ToDictionary()
            };
        }
    }

    public async Task<bool> LoadAsync(DateTime nowUtc, int retentionDays = 365, CancellationToken cancellationToken = default)
    {
        await _persistence.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_initialized) throw new InvalidOperationException("Use another host to reload; unsaved data must not be replaced.");
                var loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
                if (loaded.Error is not null) { _error = loaded.Error; Publish(); return false; }
                _dirtyVersions.Clear();
                _files = loaded.Files.ToDictionary(x => x.Session.Id, DashboardSessionRecordCodec.CloneInMemory);
                _historicalCounts = _files.ToDictionary(x => x.Key, x => x.Value.Entries.Count);
                _revision = loaded.State?.Revision ?? Guid.Empty;
                _selected = loaded.State?.SelectedSessionId;
                _incompleteContext = loaded.State?.HasIncompleteContext ?? false;
                _retentionDays = retentionDays;
                _missingBaseline = loaded.State?.NeedsReplayBaseline ?? _files.Count > 0;
                var checkpoint = loaded.State?.Replay ?? new(null, 0,
                    _files.Values.Select(x => x.Session.ToSession()).ToArray(), [], false, false);
                _resumeAfterLoad = loaded.State?.ResumeAfterRecovery
                    ?? checkpoint.DashboardSessions.LastOrDefault(x => x.EndedAtUtc is null);
                var recovered = checkpoint.DashboardSessions.Select(session =>
                    CharacterSessionLifecycle.RecoverDashboard(session, _files[session.Id].Entries.Select(x => x.OccurredAtUtc))).ToArray();
                _replay.Restore(checkpoint with { DashboardSessions = recovered,
                    GatheringSessions = checkpoint.GatheringSessions.Select(x => CharacterSessionLifecycle.End(x, nowUtc)!).ToArray() });
                SynchronizeFiles(_files.ToDictionary());
                Prune(nowUtc);
                _metadataVersion = ++_version;
                _error = null;
                Publish();
                // Recovery is durable before accepting further packets.
                _initialized = await CommitLocked(cancellationToken).ConfigureAwait(false);
                return _initialized;
            }
            finally { _operations.Release(); }
        }
        finally { _persistence.Release(); }
    }

    /// <summary>Explicit current loader identity, sampled after recovery. This is not a synthesized packet or login.</summary>
    public async Task<bool> StartAfterUserDataLoadAsync(DashboardUserDataLoadIdentity identity, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard load identity needs UTC.", nameof(nowUtc));
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            if (!identity.IsInGame || string.IsNullOrWhiteSpace(identity.LocalUsername)) return false;
            var previous = _replay.ActiveDashboard?.Id;
            var before = _files.ToDictionary();
            _replay.StartDashboard(new(identity.LocalUsername, _store.Server), nowUtc);
            _resumeAfterLoad = null;
            SynchronizeFiles(before);
            if (previous != _replay.ActiveDashboard?.Id) _metadataVersion = ++_version;
            Publish(); return previous != _replay.ActiveDashboard?.Id;
        }
        finally { _operations.Release(); }
    }

    public async Task<DashboardSessionHostSnapshot> ApplyAsync(
        TrackingPacketSnapshot snapshot, DateTime nowUtc, bool resetOnMapChange = false,
        string? mainTrackingCharacterName = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        // Logout and automatic map resets share the durable command boundary.
        // Sequence numbers restart with each capture, so compare the capture too.
        var published = _publishedReplay;
        var changedCapture = snapshot.CaptureStartedAt != published.CaptureStartedAt;
        var durableLifecycle = resetOnMapChange || snapshot.CharacterLifecycleEvents.Any(x =>
            x.Kind == TrackingCharacterLifecycleKind.LogoutConfirmed && (changedCapture || x.Sequence > published.LastCharacterLifecycleSequence))
            || snapshot.LatestCharacterLifecycleEvent is { Kind: TrackingCharacterLifecycleKind.LogoutConfirmed } latestLogout
                && (changedCapture || latestLogout.Sequence > published.LastCharacterLifecycleSequence);
        if (durableLifecycle) await _persistence.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                RequireInitialized();
                var before = _files.ToDictionary();
                var beforeCheckpoint = JsonSerializer.Serialize(_replay.CreateCheckpoint(), DashboardSessionRecordCodec.JsonOptions);
                var replay = new CharacterSessionReplayService { ResetDashboardOnJoin = resetOnMapChange };
                replay.Restore(_replay.CreateCheckpoint());
                var files = _files.ToDictionary();
                var incompleteContext = _incompleteContext;
                var missingBaseline = _missingBaseline;
                var resume = _resumeAfterLoad;
                if (_missingBaseline && snapshot.CaptureStartedAt is not null && snapshot.LatestSessionEventSequence is { } sequence)
                {
                    replay.Restore(replay.CreateCheckpoint() with
                    {
                        CaptureStartedAt = snapshot.CaptureStartedAt, LastSequence = sequence,
                        HasSequenceGap = true, HasIncompleteIdentity = true,
                        LastCharacterLifecycleSequence = snapshot.LatestCharacterLifecycleSequence ?? 0,
                        LastCaptureSequence = snapshot.LatestCaptureSequence ?? 0,
                        LatestCharacterLifecycleEvent = snapshot.LatestCharacterLifecycleEvent
                    });
                    missingBaseline = false;
                }
                var checkpoint = replay.CreateCheckpoint();
                var usable = snapshot.CaptureStartedAt is { } currentCapture
                    && snapshot.LatestSessionEventSequence is { } latest
                    && (checkpoint.CaptureStartedAt is null || currentCapture >= checkpoint.CaptureStartedAt)
                    && (currentCapture != checkpoint.CaptureStartedAt || latest >= checkpoint.LastSequence);
                if (usable && resume is { } previous)
                {
                    var pending = snapshot.SessionEvents.Where(x => x.Sequence <= snapshot.LatestSessionEventSequence
                        && (snapshot.CaptureStartedAt != checkpoint.CaptureStartedAt || x.Sequence > checkpoint.LastSequence))
                        .OrderBy(x => x.Sequence).ToArray();
                    var first = pending.FirstOrDefault();
                    var player = first?.Player ?? (first is null ? snapshot.CurrentPlayer : null);
                    var firstLifecycle = snapshot.CharacterLifecycleEvents
                        .Append(snapshot.LatestCharacterLifecycleEvent).OfType<TrackingCharacterLifecycleEvent>()
                        .Where(x => snapshot.CaptureStartedAt != checkpoint.CaptureStartedAt
                            || x.Sequence > checkpoint.LastCharacterLifecycleSequence)
                        .OrderBy(x => x.CaptureSequence).FirstOrDefault();
                    var loggedOut = snapshot.LatestCharacterLifecycleEvent is { Kind: TrackingCharacterLifecycleKind.LogoutConfirmed }
                        && snapshot.LatestCharacterLifecycleEvent.Sequence <= checkpoint.LastCharacterLifecycleSequence;
                    if (loggedOut || firstLifecycle is not null && (first is null
                        || first.CaptureSequence is null || firstLifecycle.CaptureSequence <= first.CaptureSequence)) player = null;
                    if (loggedOut) resume = null;
                    // An unseen Join owns the new session. A value before that Join
                    // resumes from its frozen identity, never the snapshot's later login.
                    if (player is not null && !string.IsNullOrWhiteSpace(player.CharacterName)
                        && player.Server is AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe)
                    {
                        if (player.Server == _store.Server && player.CharacterName == previous.CharacterName
                            && (first is null || first.Kind == TrackingSessionEventKind.ValueGained))
                            replay.StartDashboard(player, first?.ObservedAt.UtcDateTime ?? nowUtc);
                        resume = null;
                    }
                }
                var applied = replay.Apply(snapshot, _store.Server);
                var rebuild = applied.LastDashboardRebuildSessionSequence.HasValue || applied.LastDashboardRebuildCaptureSequence.HasValue;
                var historical = rebuild ? files.ToDictionary(x => x.Key, x => x.Value.Entries.Count) : _historicalCounts.ToDictionary();
                if (replay.ActiveDashboard is not null || applied.ConfirmedLogoutApplied) resume = null;
                var entries = applied.NewValues.GroupBy(x => x.DashboardSessionId).ToDictionary(x => x.Key, x => x.ToArray());
                foreach (var session in replay.DashboardSessions)
                {
                    if (!files.TryGetValue(session.Id, out var file))
                        file = new() { Session = DashboardSessionRecord.FromSession(session) };
                    var additions = new List<DashboardStatisticEntry>();
                    var historicalAdditions = 0;
                    var combatChanged = false;
                    foreach (var value in entries.GetValueOrDefault(session.Id) ?? [])
                    {
                        var evt = value.Event;
                        try
                        {
                            var allowed = _trackingAllowed is not null ? _trackingAllowed(evt)
                                : string.IsNullOrEmpty(mainTrackingCharacterName) ? true : (bool?)null;
                            if (allowed is null) { incompleteContext = true; continue; }
                            if (!allowed.Value) continue;
                            if (evt.DashboardMobs is not null)
                            {
                                var names = _mobs?.ResolveKills(evt);
                                if (names is null) { incompleteContext = true; continue; }
                                if (names.Count == 0) continue; // a proven no-kill transition needs no area context
                                var mobContext = _context(evt);
                                if (mobContext is null) { incompleteContext = true; continue; }
                                additions.AddRange(names.Select(name => Dashboard.DashboardMobsEntryProvider.Entry(name,
                                    evt.ReceivedAtUtc!.Value.UtcDateTime, mobContext) with { SessionId = session.Id }));
                                continue;
                            }
                            if (evt.DashboardCombat?.EventCode == (int)Network.EventCodes.KilledPlayer)
                            {
                                if (evt.ReceivedAtUtc is null || evt.ValueKind is not null || evt.Value != 0
                                    || evt.DashboardLoot is not null || evt.DashboardEconomy is not null)
                                    incompleteContext = true;
                                continue; // valid candidate-only evidence requires no area/equipment provider
                            }
                            var context = _context(evt);
                            if (context is null)
                            { incompleteContext = true; continue; }
                            if (evt.DashboardCombat is not null)
                            {
                                var rows = _combat?.Resolve(evt, context);
                                if (rows is null) { incompleteContext = true; continue; }
                                additions.AddRange(rows.Select(row => row with { SessionId = session.Id }));
                                continue;
                            }
                            if (evt.DashboardLoot is not null)
                            {
                                var resolved = _loot?.ResolveBatch(evt, context, includeCombat: _combat is not null);
                                if (resolved is null) { incompleteContext = true; continue; }
                                additions.AddRange(resolved.Entries.Select(row => row with { SessionId = session.Id }));
                                if (resolved.HasIncompleteCombatEvidence) incompleteContext = true;
                                if (resolved.CombatLoot.Count > 0)
                                {
                                    var combined = file.Entries.Concat(additions).ToList(); var priorCount = file.Entries.Count;
                                    foreach (var action in resolved.CombatLoot)
                                        combatChanged |= Dashboard.DashboardCombatEntries.AddLoot(combined, session.Id, action.OpponentName,
                                            action.Value, evt.ReceivedAtUtc!.Value.UtcDateTime);
                                    file = file with { Entries = combined.Take(priorCount).ToArray() };
                                    additions.Clear(); additions.AddRange(combined.Skip(priorCount));
                                }
                                continue;
                            }
                            if (evt.DashboardEconomy is { } economy)
                            {
                                if (evt.ValueKind is not null || economy.HasIncompleteEvidence || economy.Entries is null
                                    || economy.Entries.Count == 0 || economy.Entries.Any(x => x is null || !TrackingDashboardEconomy.IsValueType(x.ValueType)))
                                { incompleteContext = true; continue; }
                                additions.AddRange(economy.Entries.Select(row => new DashboardStatisticEntry
                                {
                                    SessionId = session.Id, OccurredAtUtc = (evt.ReceivedAtUtc ?? evt.ObservedAt).UtcDateTime,
                                    ValueType = row.ValueType, Value = row.Value, ItemQuality = row.ItemQuality, ItemQuantity = row.ItemQuantity,
                                    MapType = context.MapType, DungeonMode = context.DungeonMode, ClusterMode = context.ClusterMode,
                                    CityFaction = context.CityFaction
                                }));
                                if (evt.ReceivedAtUtc is null) incompleteContext = true;
                                continue;
                            }
                            if (evt.ValueKind is null || !Enum.IsDefined(evt.ValueKind.Value))
                            { incompleteContext = true; continue; }
                            additions.Add(new()
                            {
                                SessionId = session.Id, OccurredAtUtc = (evt.ReceivedAtUtc ?? evt.ObservedAt).UtcDateTime,
                                ValueType = DashboardSessionRecordCodec.ValueTypeFor(evt.ValueKind.Value), Value = evt.Value,
                                MapType = context.MapType, DungeonMode = context.DungeonMode,
                                ClusterMode = context.ClusterMode, CityFaction = context.CityFaction
                            });
                            if (evt.ReceivedAtUtc is null) incompleteContext = true;
                        }
                        finally
                        {
                            if (applied.LastDashboardRebuildCaptureSequence is { } order && evt.CaptureSequence < order
                                || applied.LastDashboardRebuildSessionSequence is { } rebuildOrder && evt.Sequence < rebuildOrder)
                                historicalAdditions = additions.Count;
                        }
                    }
                    historical[session.Id] = historical.GetValueOrDefault(session.Id) + historicalAdditions;
                    if (additions.Count > 0 || combatChanged || file.Session.ToSession() != session)
                        files[session.Id] = file with
                        {
                            Session = file.Session with { EndedAtUtc = session.EndedAtUtc },
                            Entries = additions.Count > 0 ? file.Entries.Concat(additions).ToArray() : file.Entries
                        };
                    else files.TryAdd(session.Id, file);
                }
                var sessionIds = replay.DashboardSessions.Select(x => x.Id).ToHashSet();
                foreach (var id in files.Keys.Where(x => !sessionIds.Contains(x)).ToArray()) files.Remove(id);
                var metadataChanged = beforeCheckpoint != JsonSerializer.Serialize(replay.CreateCheckpoint(), DashboardSessionRecordCodec.JsonOptions)
                    || incompleteContext != _incompleteContext || missingBaseline != _missingBaseline || resume != _resumeAfterLoad;
                DashboardReplayStorageState? committed = null;
                if (applied.DiscardedDashboardSessionIds.Count > 0 || applied.ConfirmedLogoutApplied)
                {
                    committed = CreateStorageState() with
                    {
                        Replay = replay.CreateCheckpoint(), HasIncompleteContext = incompleteContext,
                        NeedsReplayBaseline = missingBaseline, ResumeAfterRecovery = resume,
                        SelectedSessionId = _selected.HasValue && files.ContainsKey(_selected.Value) ? _selected : null
                    };
                    var result = await _store.CommitAsync(files.Values.ToArray(), committed, _revision, cancellationToken).ConfigureAwait(false);
                    if (!result.Succeeded) { _error = result.Error; Publish(); return Current; }
                }
                _replay = replay;
                _files = files;
                _historicalCounts = historical.Where(x => files.ContainsKey(x.Key)).ToDictionary();
                _missingBaseline = missingBaseline;
                _resumeAfterLoad = resume;
                _incompleteContext = incompleteContext;
                SynchronizeFiles(before);
                if (committed is not null)
                {
                    _fullRefreshVersion++;
                    _metadataVersion = ++_version;
                    Acknowledge(committed.Revision, _dirtyVersions.ToDictionary(), _metadataVersion);
                    _error = null;
                }
                Prune(nowUtc);
                if (committed is null && metadataChanged || _dirtyVersions.Count > 0)
                    _metadataVersion = ++_version;
                Publish();
                return Current;
            }
            finally { _operations.Release(); }
        }
        finally { if (durableLifecycle) _persistence.Release(); }
    }

    public async Task<bool> SelectAsync(Guid? sessionId, CancellationToken cancellationToken = default)
    {
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            if (sessionId.HasValue && !_files.ContainsKey(sessionId.Value)) return false;
            if (_selected != sessionId) { _selected = sessionId; _metadataVersion = ++_version; }
            Publish();
            return true;
        }
        finally { _operations.Release(); }
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        await _persistence.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<DashboardSessionRecordFile> files;
            DashboardReplayStorageState state;
            Dictionary<Guid, long> versions;
            long metadataVersion;
            Guid expected;
            await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                RequireInitialized();
                if (_dirtyVersions.Count == 0 && _metadataVersion == _savedMetadataVersion) return true;
                files = _files.Values.Select(DashboardSessionRecordCodec.CloneInMemory).ToArray();
                expected = _revision;
                state = CreateStorageState();
                versions = _dirtyVersions.ToDictionary();
                metadataVersion = _metadataVersion;
            }
            finally { _operations.Release(); }
            var result = await _store.CommitAsync(files, state, expected, cancellationToken).ConfigureAwait(false);
            // Cancellation after durable commit cannot prevent acknowledgement.
            await _operations.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                if (result.Succeeded) Acknowledge(state.Revision, versions, metadataVersion);
                _error = result.Error;
                Publish();
                return result.Succeeded;
            }
            finally { _operations.Release(); }
        }
        finally { _persistence.Release(); }
    }

    public Task<bool> ResetAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => MutateDurablyAsync(replay => replay.ResetDashboard(nowUtc), cancellationToken, rebuildIndex: true);

    public Task<bool> DeleteAsync(Guid sessionId, CancellationToken cancellationToken = default)
        => MutateDurablyAsync(replay => replay.DeleteDashboard(sessionId), cancellationToken, sessionId, rebuildIndex: true);

    public Task<bool> EndAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        => MutateDurablyAsync(replay =>
        {
            if (replay.ActiveDashboard is null) return false;
            replay.EndSessions(nowUtc); return true;
        }, cancellationToken);

    private async Task<bool> MutateDurablyAsync(Func<CharacterSessionReplayService, bool> mutate,
        CancellationToken cancellationToken, Guid? deletedSessionId = null, bool rebuildIndex = false)
    {
        await _persistence.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                RequireInitialized();
                var candidate = new CharacterSessionReplayService();
                candidate.Restore(_replay.CreateCheckpoint());
                if (!mutate(candidate)) return false;
                var files = candidate.DashboardSessions.Select(session => _files.TryGetValue(session.Id, out var file)
                    ? file with { Session = file.Session with { EndedAtUtc = session.EndedAtUtc } }
                    : new DashboardSessionRecordFile { Session = DashboardSessionRecord.FromSession(session) }).ToArray();
                var selected = _selected.HasValue && files.Any(x => x.Session.Id == _selected) ? _selected : null;
                var state = CreateStorageState() with
                {
                    Replay = candidate.CreateCheckpoint(), SelectedSessionId = selected,
                    ResumeAfterRecovery = deletedSessionId.HasValue && deletedSessionId != _resumeAfterLoad?.Id ? _resumeAfterLoad : null
                };
                var result = await _store.CommitAsync(files, state, _revision, cancellationToken).ConfigureAwait(false);
                if (result.Succeeded)
                {
                    _fullRefreshVersion++;
                    _replay = candidate;
                    _files = files.ToDictionary(x => x.Session.Id);
                    _historicalCounts = files.ToDictionary(x => x.Session.Id,
                        x => rebuildIndex ? x.Entries.Count : _historicalCounts.GetValueOrDefault(x.Session.Id));
                    _selected = selected;
                    _resumeAfterLoad = state.ResumeAfterRecovery;
                    _metadataVersion = ++_version;
                    Acknowledge(state.Revision, _dirtyVersions.ToDictionary(), _metadataVersion);
                }
                _error = result.Error;
                Publish(); return result.Succeeded;
            }
            finally { _operations.Release(); }
        }
        finally { _persistence.Release(); }
    }

    private async Task<bool> CommitLocked(CancellationToken cancellationToken)
    {
        var state = CreateStorageState();
        var result = await _store.CommitAsync(_files.Values.ToArray(), state, _revision, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded) Acknowledge(state.Revision, _dirtyVersions.ToDictionary(), _metadataVersion);
        _error = result.Error; Publish(); return result.Succeeded;
    }

    private DashboardReplayStorageState CreateStorageState() => new()
    {
        Revision = Guid.NewGuid(), Server = _store.Server, Replay = _replay.CreateCheckpoint(),
        SelectedSessionId = _selected, HasIncompleteContext = _incompleteContext,
        NeedsReplayBaseline = _missingBaseline, ResumeAfterRecovery = _resumeAfterLoad
    };

    private void Acknowledge(Guid revision, Dictionary<Guid, long> versions, long metadataVersion)
    {
        _revision = revision;
        foreach (var (id, version) in versions)
            if (_dirtyVersions.GetValueOrDefault(id) == version) _dirtyVersions.Remove(id);
        _savedMetadataVersion = metadataVersion;
    }

    private void SynchronizeFiles(Dictionary<Guid, DashboardSessionRecordFile> before)
    {
        var sessions = _replay.DashboardSessions.ToDictionary(x => x.Id);
        foreach (var id in _files.Keys.Where(x => !sessions.ContainsKey(x)).ToArray()) _files.Remove(id);
        foreach (var session in sessions.Values)
        {
            if (!_files.TryGetValue(session.Id, out var file))
                _files[session.Id] = new() { Session = DashboardSessionRecord.FromSession(session) };
            else if (file.Session.ToSession() != session)
                _files[session.Id] = file with { Session = file.Session with { EndedAtUtc = session.EndedAtUtc } };
        }
        foreach (var id in before.Keys.Concat(_files.Keys).Distinct())
            if (!ReferenceEquals(before.GetValueOrDefault(id), _files.GetValueOrDefault(id))) _dirtyVersions[id] = ++_version;
        if (_selected.HasValue && !_files.ContainsKey(_selected.Value)) _selected = null;
    }

    private void Prune(DateTime nowUtc)
    {
        if (nowUtc < _nextCleanupUtc) return;
        var cutoff = CharacterSessionRetention.DashboardCutoff(nowUtc, _retentionDays);
        foreach (var (id, file) in _files.ToArray())
        {
            var entries = file.Entries.Where(x => x.OccurredAtUtc >= cutoff).ToArray();
            _historicalCounts[id] = file.Entries.Take(_historicalCounts.GetValueOrDefault(id)).Count(x => x.OccurredAtUtc >= cutoff);
            if (entries.Length != file.Entries.Count) { _files[id] = file with { Entries = entries }; _dirtyVersions[id] = ++_version; }
            if (entries.Length == 0 && file.Session.EndedAtUtc < cutoff)
            { _files.Remove(id); _historicalCounts.Remove(id); _replay.DeleteDashboard(id); _dirtyVersions[id] = ++_version; }
        }
        if (_selected.HasValue && !_files.ContainsKey(_selected.Value)) _selected = null;
        _nextCleanupUtc = nowUtc.Date.AddDays(1);
    }

    private void RequireInitialized() { if (!_initialized) throw new InvalidOperationException("Load Dashboard storage before using this host."); }
    private void Publish()
    {
        _publishedReplay = _replay.CreateCheckpoint();
        // Owned records stay private; Current deep-clones the published generation.
        _current = new(_files.Values.ToArray(),
            new[] { new DashboardSessionChoice(null, null, false) }.Concat(_replay.DashboardSessions
                .OrderByDescending(x => x.StartedAtUtc).Select(x => new DashboardSessionChoice(x.Id, x, x.EndedAtUtc.HasValue))).ToArray(),
            _selected, _replay.ActiveDashboard, _dirtyVersions.Keys.ToArray(),
            _replay.HasSequenceGap, _replay.HasIncompleteIdentity, _incompleteContext, _error)
        { HistoricalEntryCounts = _historicalCounts.ToDictionary(), FullRefreshVersion = _fullRefreshVersion };
    }
}
