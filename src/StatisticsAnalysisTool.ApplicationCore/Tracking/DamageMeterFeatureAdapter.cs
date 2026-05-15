using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DamageMeterRecoveryState
{
    Disconnected,
    Unavailable,
    Configuring,
    Synchronized,
    Rejected
}

public sealed class DamageMeterFeatureAdapter
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DamageMeterMetadataResolver _metadataResolver;
    private readonly DamageMeterSessionService _session;
    private readonly DamageMeterSnapshotFactory _snapshotFactory;
    private readonly DamageMeterRecoveryClient _recoveryClient;
    private TrackingDamageMeterPolicy _policy;
    private readonly Func<TrackingZoneIdentity?, string> _locationResolver;
    private readonly HashSet<AutomaticSnapshotIdentity>
        _processedAutomaticSnapshots = [];
    private DamageMeterSnapshotStore _snapshotStore;
    private IReadOnlyList<DamageMeterStoredSnapshot> _storedSnapshots = [];
    private TrackingPacketSnapshot? _latestPacketSnapshot;
    private bool _configurationAttempted;
    private bool _metadataReady;
    private bool _storeLoaded;

    public DamageMeterFeatureAdapter(
        ICaptureSessionCommandClient commandClient,
        string snapshotPath,
        TrackingDamageMeterPolicy policy,
        DamageMeterMetadataResolver? metadataResolver = null,
        Func<TrackingZoneIdentity?, string>? locationResolver = null,
        Guid? synchronizationId = null)
    {
        ArgumentNullException.ThrowIfNull(commandClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);
        _policy = policy
                  ?? throw new ArgumentNullException(nameof(policy));
        _metadataResolver =
            metadataResolver ?? new DamageMeterMetadataResolver();
        _session = new DamageMeterSessionService(_metadataResolver)
        {
            IsTrackingActive = policy.IsTrackingActive,
            OnlyDamageToPlayersCounts =
                policy.OnlyDamageToPlayersCounts,
            IsDamageMeterResetByMapChangeActive =
                policy.IsDamageMeterResetByMapChangeActive,
            IsDamageMeterResetBeforeCombatActive =
                policy.IsDamageMeterResetBeforeCombatActive,
            IsSnapshotAfterMapChangeActive =
                policy.IsSnapshotAfterMapChangeActive
        };
        _snapshotFactory =
            new DamageMeterSnapshotFactory(_metadataResolver);
        _snapshotStore = new DamageMeterSnapshotStore(snapshotPath);
        _locationResolver = locationResolver ?? ResolveDefaultLocation;
        _recoveryClient = new DamageMeterRecoveryClient(
            commandClient,
            _session,
            synchronizationId);
    }

    public DamageMeterSessionSnapshot Current => _session.Current;
    public IReadOnlyList<DamageMeterStoredSnapshot> StoredSnapshots =>
        _storedSnapshots;
    public DamageMeterRecoveryState RecoveryState { get; private set; } =
        DamageMeterRecoveryState.Disconnected;
    public string RecoveryMessage { get; private set; } =
        "Damage Meter recovery is disconnected.";
    public string? PersistenceError { get; private set; }
    public string SnapshotPath => _snapshotStore.FilePath;
    public Guid SynchronizationId => _recoveryClient.SynchronizationId;
    public bool IsMetadataReady => _metadataReady;
    public TrackingDamageMeterPolicy Policy => _policy;

    public async Task InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetMetadataAsync(
        MobCatalog mobCatalog,
        SpellCatalog spellCatalog,
        ItemCatalog itemCatalog,
        Func<string, string> translate,
        Func<string, string>? mobTranslate = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mobCatalog);
        ArgumentNullException.ThrowIfNull(spellCatalog);
        ArgumentNullException.ThrowIfNull(itemCatalog);
        ArgumentNullException.ThrowIfNull(translate);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _metadataResolver.Update(
                mobCatalog,
                spellCatalog,
                translate,
                itemCatalog,
                mobTranslate);
            _metadataReady = true;
            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);
            if (_latestPacketSnapshot is not null)
            {
                _session.Apply(_latestPacketSnapshot);
                await PersistAutomaticSnapshotsAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task HandleSessionUpdateAsync(
        TrackingSessionUpdate update,
        string? snapshotPath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(snapshotPath))
            {
                SelectSnapshotStore(snapshotPath);
            }

            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);

            if (update.Snapshot is not null)
            {
                _latestPacketSnapshot = update.Snapshot;
            }

            if (!IsConnected(update.Status))
            {
                _recoveryClient.MarkDisconnected();
                _configurationAttempted = false;
                RecoveryState = DamageMeterRecoveryState.Disconnected;
                RecoveryMessage = update.Message
                                  ?? "Damage Meter recovery is disconnected.";
            }
            else if (!update.SupportsDamageMeterRecoveryCommands)
            {
                _recoveryClient.MarkDisconnected();
                _configurationAttempted = false;
                RecoveryState = DamageMeterRecoveryState.Unavailable;
                RecoveryMessage =
                    "The connected helper does not support Damage Meter recovery.";
            }
            else if (!_recoveryClient.IsSynchronized
                     && !_configurationAttempted)
            {
                _configurationAttempted = true;
                RecoveryState = DamageMeterRecoveryState.Configuring;
                RecoveryMessage =
                    "Configuring authoritative Damage Meter recovery.";
                var result = await _recoveryClient
                    .ConfigureAsync(_policy, cancellationToken)
                    .ConfigureAwait(false);
                if (result.Succeeded)
                {
                    RecoveryState =
                        DamageMeterRecoveryState.Synchronized;
                }
                else if (result.Status is
                         CaptureSessionCommandStatus.Disconnected
                         or CaptureSessionCommandStatus.TimedOut)
                {
                    _configurationAttempted = false;
                    RecoveryState =
                        DamageMeterRecoveryState.Disconnected;
                }
                else
                {
                    RecoveryState = DamageMeterRecoveryState.Rejected;
                }

                RecoveryMessage = result.Message;
            }

            if (_metadataReady && update.Snapshot is not null)
            {
                _session.Apply(update.Snapshot);
                await PersistAutomaticSnapshotsAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SwitchSnapshotStoreAsync(
        string snapshotPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);
        var normalized = Path.GetFullPath(snapshotPath);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (string.Equals(
                    normalized,
                    _snapshotStore.FilePath,
                    StringComparison.Ordinal))
            {
                return;
            }

            SelectSnapshotStore(normalized);
            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);
            await PersistAutomaticSnapshotsAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CaptureSessionCommandResult> UpdatePolicyAsync(
        TrackingDamageMeterPolicy policy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_policy == policy)
            {
                return new CaptureSessionCommandResult(
                    Guid.NewGuid(),
                    CaptureSessionCommandStatus.Completed,
                    "Damage Meter recovery policy is unchanged.");
            }

            if (_recoveryClient.IsSynchronized)
            {
                RecoveryState = DamageMeterRecoveryState.Configuring;
                RecoveryMessage =
                    "Updating authoritative Damage Meter recovery.";
                var result = await _recoveryClient
                    .ConfigureAsync(policy, cancellationToken)
                    .ConfigureAwait(false);
                if (!result.Succeeded)
                {
                    RecoveryState = result.Status is
                        CaptureSessionCommandStatus.Disconnected
                        or CaptureSessionCommandStatus.TimedOut
                            ? DamageMeterRecoveryState.Disconnected
                            : DamageMeterRecoveryState.Rejected;
                    RecoveryMessage = result.Message;
                    _configurationAttempted =
                        RecoveryState == DamageMeterRecoveryState.Rejected;
                    return result;
                }

                _policy = policy;
                RecoveryState = DamageMeterRecoveryState.Synchronized;
                RecoveryMessage = result.Message;
                return result;
            }

            if (RecoveryState == DamageMeterRecoveryState.Unavailable)
            {
                _policy = policy;
                ApplyPolicyLocally(policy);
                return new CaptureSessionCommandResult(
                    Guid.NewGuid(),
                    CaptureSessionCommandStatus.Completed,
                    "Damage Meter policy updated locally; recovery is unavailable.");
            }

            return new CaptureSessionCommandResult(
                Guid.NewGuid(),
                CaptureSessionCommandStatus.Rejected,
                "Damage Meter recovery must be synchronized before changing policy.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DamageMeterStoredSnapshot?> SaveManualSnapshotAsync(
        DateTimeOffset timestamp,
        string? location = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);
            var snapshot = _snapshotFactory.Create(
                _session.Current,
                timestamp,
                location
                ?? _locationResolver(_session.Current.CurrentZone),
                false);
            if (snapshot is null)
            {
                return null;
            }

            return await AddStoredSnapshotAsync(
                    snapshot,
                    cancellationToken)
                .ConfigureAwait(false)
                ? snapshot
                : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteStoredSnapshotAsync(
        DamageMeterStoredSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);
            var snapshots = _storedSnapshots
                .Where(existing => !ReferenceEquals(existing, snapshot))
                .ToArray();
            if (snapshots.Length == _storedSnapshots.Count)
            {
                return false;
            }

            return await ReplaceStoredSnapshotsAsync(
                    snapshots,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAllStoredSnapshotsAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureStoreLoadedAsync(cancellationToken)
                .ConfigureAwait(false);
            if (_storedSnapshots.Count == 0)
            {
                return false;
            }

            return await ReplaceStoredSnapshotsAsync(
                    [],
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CaptureSessionCommandResult> ResetAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_recoveryClient.IsSynchronized)
            {
                var result = await _recoveryClient
                    .ResetAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (!_recoveryClient.IsSynchronized)
                {
                    RecoveryState = DamageMeterRecoveryState.Disconnected;
                    RecoveryMessage = result.Message;
                    _configurationAttempted = false;
                }

                return result;
            }

            if (RecoveryState != DamageMeterRecoveryState.Unavailable)
            {
                return new CaptureSessionCommandResult(
                    Guid.NewGuid(),
                    CaptureSessionCommandStatus.Rejected,
                    "Damage Meter recovery is not synchronized.");
            }

            _session.Reset();
            return new CaptureSessionCommandResult(
                Guid.NewGuid(),
                CaptureSessionCommandStatus.Completed,
                "Damage Meter reset locally; recovery is unavailable.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsConnected(TrackingSessionStatus status)
    {
        return status is TrackingSessionStatus.Ready
            or TrackingSessionStatus.Capturing
            or TrackingSessionStatus.Stopped
            or TrackingSessionStatus.PermissionDenied
            or TrackingSessionStatus.Faulted;
    }

    private void ApplyPolicyLocally(TrackingDamageMeterPolicy policy)
    {
        _session.IsTrackingActive = policy.IsTrackingActive;
        _session.OnlyDamageToPlayersCounts =
            policy.OnlyDamageToPlayersCounts;
        _session.IsDamageMeterResetByMapChangeActive =
            policy.IsDamageMeterResetByMapChangeActive;
        _session.IsDamageMeterResetBeforeCombatActive =
            policy.IsDamageMeterResetBeforeCombatActive;
        _session.IsSnapshotAfterMapChangeActive =
            policy.IsSnapshotAfterMapChangeActive;
    }

    private void SelectSnapshotStore(string snapshotPath)
    {
        var normalized = Path.GetFullPath(snapshotPath);
        if (string.Equals(
                normalized,
                _snapshotStore.FilePath,
                StringComparison.Ordinal))
        {
            return;
        }

        _snapshotStore = new DamageMeterSnapshotStore(normalized);
        _storedSnapshots = [];
        _storeLoaded = false;
        PersistenceError = null;
    }

    private static string ResolveDefaultLocation(
        TrackingZoneIdentity? zone)
    {
        if (!string.IsNullOrWhiteSpace(zone?.MapIndex))
        {
            return zone.MapIndex;
        }

        return zone?.SourceClusterIndex ?? string.Empty;
    }

    private async Task EnsureStoreLoadedAsync(
        CancellationToken cancellationToken)
    {
        if (_storeLoaded)
        {
            return;
        }

        try
        {
            _storedSnapshots = (await _snapshotStore
                    .LoadAsync(cancellationToken)
                    .ConfigureAwait(false))
                .OrderByDescending(x => x.Timestamp)
                .ToArray();
            _storeLoaded = true;
            PersistenceError = null;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            _storedSnapshots = [];
            _storeLoaded = true;
            PersistenceError = ex.Message;
        }
    }

    private async Task PersistAutomaticSnapshotsAsync(
        CancellationToken cancellationToken)
    {
        var additions = new List<(
            AutomaticSnapshotIdentity Identity,
            DamageMeterStoredSnapshot Snapshot)>();
        foreach (var automatic in _session.Current.AutomaticSnapshots)
        {
            var identity = new AutomaticSnapshotIdentity(
                automatic.Timestamp.UtcTicks,
                automatic.Location?.MapIndex ?? string.Empty,
                automatic.Location?.SourceClusterIndex ?? string.Empty);
            if (_processedAutomaticSnapshots.Contains(identity))
            {
                continue;
            }

            var automaticSession = new DamageMeterSessionSnapshot(
                automatic.Players,
                _session.Current.LatestSequence,
                _session.Current.LatestLifecycleSequence,
                automatic.Location,
                [],
                _session.Current.HasSequenceGap)
            {
                TopStatistics = automatic.TopStatistics,
                YourStats = automatic.YourStats
            };
            var stored = _snapshotFactory.Create(
                automaticSession,
                automatic.Timestamp,
                _locationResolver(automatic.Location),
                true);
            if (stored is null
                || _storedSnapshots.Any(existing =>
                    existing.IsAutoSave
                    && existing.Timestamp == stored.Timestamp
                    && string.Equals(
                        existing.Location,
                        stored.Location,
                        StringComparison.Ordinal)))
            {
                _processedAutomaticSnapshots.Add(identity);
                continue;
            }

            additions.Add((identity, stored));
        }

        if (additions.Count == 0)
        {
            return;
        }

        var snapshots = additions
            .Select(x => x.Snapshot)
            .Concat(_storedSnapshots)
            .OrderByDescending(x => x.Timestamp)
            .ToArray();
        try
        {
            await _snapshotStore
                .SaveAsync(snapshots, cancellationToken)
                .ConfigureAwait(false);
            _storedSnapshots = snapshots;
            foreach (var addition in additions)
            {
                _processedAutomaticSnapshots.Add(addition.Identity);
            }

            PersistenceError = null;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            PersistenceError = ex.Message;
        }
    }

    private async Task<bool> AddStoredSnapshotAsync(
        DamageMeterStoredSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var snapshots = _storedSnapshots
            .Append(snapshot)
            .OrderByDescending(x => x.Timestamp)
            .ToArray();
        try
        {
            await _snapshotStore
                .SaveAsync(snapshots, cancellationToken)
                .ConfigureAwait(false);
            _storedSnapshots = snapshots;
            PersistenceError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            PersistenceError = ex.Message;
            return false;
        }
    }

    private async Task<bool> ReplaceStoredSnapshotsAsync(
        IReadOnlyList<DamageMeterStoredSnapshot> snapshots,
        CancellationToken cancellationToken)
    {
        try
        {
            await _snapshotStore
                .SaveAsync(snapshots, cancellationToken)
                .ConfigureAwait(false);
            _storedSnapshots = snapshots;
            PersistenceError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            PersistenceError = ex.Message;
            return false;
        }
    }

    private sealed record AutomaticSnapshotIdentity(
        long TimestampTicks,
        string MapIndex,
        string SourceCluster);
}
