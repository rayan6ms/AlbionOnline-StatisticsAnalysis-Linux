using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed record TradeFeatureOptions(
    bool IsTradeMonitoringActive,
    bool IsPlayerTradeMonitoringActive,
    bool IgnoreMailsWithZeroValues,
    int DeleteTradesOlderThanSpecifiedDays,
    double MarketTaxRate,
    double MarketTaxSetupRate)
{
    public static TradeFeatureOptions Default { get; } = new(
        true,
        true,
        false,
        0,
        4,
        2.5);
}

internal sealed record TradeFeatureSnapshot(
    AlbionServerLocation ActiveServer,
    string StorePath,
    TradeFeatureOptions Options,
    TradeSessionSnapshot Session,
    TradeQueryResult Projection,
    PlayerTradeCorrelationSnapshot PlayerTrades,
    TradeMailCorrelationSnapshot TradeMails,
    MarketTradeCorrelationSnapshot MarketTrades,
    BuildingTradeCorrelationSnapshot BuildingTrades,
    TradeRecordLoadStatus LoadStatus,
    TradeRecordSaveStatus? SaveStatus,
    TrackingSessionStatus TrackingStatus,
    string? CorruptBackupPath,
    string? ErrorMessage,
    TradeCommandSnapshot Commands,
    DateTimeOffset UpdatedAt)
{
    public bool IsAvailable => LoadStatus != TradeRecordLoadStatus.Failed;

    public bool HasGoldMarketSequenceGap { get; init; }

    public bool HasSequenceGap =>
        PlayerTrades.HasSequenceGap
        || TradeMails.HasSequenceGap
        || MarketTrades.HasSequenceGap
        || BuildingTrades.HasSequenceGap
        || HasGoldMarketSequenceGap;

    public DateTimeOffset? CaptureStartedAt =>
        PlayerTrades.CaptureStartedAt
        ?? TradeMails.CaptureStartedAt
        ?? MarketTrades.CaptureStartedAt
        ?? BuildingTrades.CaptureStartedAt;
}

internal sealed record TradeFeatureApplyResult(
    TradeFeatureSnapshot Snapshot,
    IReadOnlyList<TradeRecord> AcceptedRecords,
    bool ShouldShowEncryptedDataNotice,
    bool PersistenceAttempted);

internal sealed record TradeFeatureSwitchResult(
    bool WasSwitched,
    TradeRecordLoadStatus? TargetLoadStatus,
    TradeRecordSaveStatus? SourceSaveStatus,
    TradeFeatureSnapshot Snapshot);

internal sealed record TradeFeatureManualCommandResult(
    ManualTradeCommandResult? CommandResult,
    TradeFeatureSnapshot Snapshot)
{
    public bool WasAccepted => CommandResult?.WasAccepted == true;
}

internal sealed record TradeFeatureMutationResult(
    int RemovedRecordCount,
    TradeFeatureSnapshot Snapshot)
{
    public bool Changed => RemovedRecordCount > 0;
}

internal sealed record TradeCommandSnapshot(
    bool IsBusy,
    bool IsSelectAllActive,
    string? ErrorMessage,
    string? LastExportPath,
    int LastExportRecordCount,
    DateTimeOffset? LastExportedAt)
{
    public static TradeCommandSnapshot Empty { get; } = new(
        false,
        false,
        null,
        null,
        0,
        null);
}

internal sealed record TradeFeatureSelectionResult(
    bool SelectedVisibleRows,
    TradeFeatureSnapshot Snapshot);

internal sealed record TradeFeatureDeleteResult(
    bool WasConfirmed,
    int RemovedRecordCount,
    TradeFeatureSnapshot Snapshot);

internal enum TradeFeatureExportStatus
{
    Cancelled,
    Exported,
    Failed
}

internal sealed record TradeFeatureExportResult(
    TradeFeatureExportStatus Status,
    string? Path,
    int RecordCount,
    TradeFeatureSnapshot Snapshot);

internal sealed class TradeFeatureAdapter
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _projectionRequestSync = new();
    private readonly Func<AlbionServerLocation, TradeRecordStore> _storeFactory;
    private readonly TradeQueryService _queryService = new();
    private readonly TradeCsvExportService _csvExportService = new();
    private TradeFeatureOptions _options;
    private AlbionServerLocation _activeServer;
    private TradeRecordStore _store;
    private TradeFeatureHost _host;
    private TradeRecordStoreLoadResult _loadResult;
    private TradeRecordStoreSaveResult? _saveResult;
    private TrackingSessionStatus _trackingStatus =
        TrackingSessionStatus.Connecting;
    private string? _errorMessage;
    private TradeQueryOptions _queryOptions;
    private TradeQueryMetadataResolver _metadataResolver;
    private TradeQueryResult _projection = TradeQueryResult.Empty;
    private ProjectionCacheKey? _projectionCacheKey;
    private long _queryRevision;
    private long _metadataRevision;
    private long _projectionRequestSequence;
    private CancellationTokenSource? _activeProjectionRequest;
    private TradeHostServices _hostServices =
        TradeHostServices.CreateDormant(key => key);
    private Func<string, string> _translate = key => key;
    private TradeCommandSnapshot _commands = TradeCommandSnapshot.Empty;

    private TradeFeatureAdapter(
        AlbionServerLocation activeServer,
        Func<AlbionServerLocation, TradeRecordStore> storeFactory,
        TradeFeatureOptions options,
        TradeRecordStore store,
        TradeRecordStoreLoadResult loadResult,
        DateTimeOffset observedAt)
    {
        _activeServer = activeServer;
        _storeFactory = storeFactory;
        _options = options;
        _store = store;
        _loadResult = loadResult;
        _errorMessage = loadResult.ErrorMessage;
        _host = TradeFeatureHost.Create(
            loadResult,
            () => new MarketTradeCorrelationContext(
                _options.IsTradeMonitoringActive,
                _options.MarketTaxRate));
        _queryOptions = TradeQueryOptions.CreateWindowsReset(
            observedAt.UtcDateTime);
        _metadataResolver = new TradeQueryMetadataResolver(
            ItemCatalog.Empty,
            WorldCatalog.Empty,
            CultureInfo.CurrentCulture.Name,
            key => key);
        Current = CreateSnapshot(observedAt);
    }

    public static async Task<TradeFeatureAdapter> CreateAsync(
        AlbionServerLocation activeServer,
        Func<AlbionServerLocation, TradeRecordStore> storeFactory,
        TradeFeatureOptions? options = null,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        EnsureKnownServer(activeServer);
        ArgumentNullException.ThrowIfNull(storeFactory);
        var store = storeFactory(activeServer)
                    ?? throw new InvalidOperationException(
                        "The Trade store factory returned null.");
        var loadResult = await store.LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        return new TradeFeatureAdapter(
            activeServer,
            storeFactory,
            options ?? TradeFeatureOptions.Default,
            store,
            loadResult,
            observedAt ?? DateTimeOffset.UtcNow);
    }

    public TradeFeatureSnapshot Current { get; private set; }

    public void AttachHost(TradeHostServices hostServices)
    {
        _hostServices = hostServices
                        ?? throw new ArgumentNullException(
                            nameof(hostServices));
    }

    public async Task<TradeFeatureApplyResult> HandleSessionUpdateAsync(
        TrackingSessionUpdate update,
        AlbionServerLocation activeServer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        EnsureKnownServer(activeServer);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _trackingStatus = update.Status;
            if (activeServer != _activeServer)
            {
                var switchResult = await SwitchServerCoreAsync(
                        activeServer,
                        update.ObservedAt,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!switchResult.WasSwitched)
                {
                    return EmptyApply(update.ObservedAt);
                }
            }

            return update.Snapshot is null
                ? EmptyApply(update.ObservedAt)
                : await ApplyCoreAsync(
                        update.Snapshot,
                        update.ObservedAt,
                        cancellationToken)
                    .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureApplyResult> ApplySnapshotAsync(
        TrackingPacketSnapshot snapshot,
        AlbionServerLocation activeServer,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        EnsureKnownServer(activeServer);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = observedAt ?? snapshot.CreatedAt;
            if (activeServer != _activeServer)
            {
                var switchResult = await SwitchServerCoreAsync(
                        activeServer,
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!switchResult.WasSwitched)
                {
                    return EmptyApply(now);
                }
            }

            return await ApplyCoreAsync(snapshot, now, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureSwitchResult> SwitchServerAsync(
        AlbionServerLocation activeServer,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        EnsureKnownServer(activeServer);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await SwitchServerCoreAsync(
                    activeServer,
                    observedAt ?? DateTimeOffset.UtcNow,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureSnapshot> UpdateOptionsAsync(
        TradeFeatureOptions options,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _options = options;
            return Publish(observedAt ?? DateTimeOffset.UtcNow);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureSnapshot> UpdateProjectionAsync(
        TradeQueryOptions options,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var requestCancellation = CancellationTokenSource
            .CreateLinkedTokenSource(cancellationToken);
        long requestSequence;
        lock (_projectionRequestSync)
        {
            requestSequence = ++_projectionRequestSequence;
            _activeProjectionRequest?.Cancel();
            _activeProjectionRequest = requestCancellation;
        }

        var gateEntered = false;
        try
        {
            await Task.Yield();
            await _gate.WaitAsync(requestCancellation.Token)
                .ConfigureAwait(false);
            gateEntered = true;
            EnsureCurrentProjectionRequest(
                requestSequence,
                requestCancellation);
            var now = observedAt ?? DateTimeOffset.UtcNow;
            var session = _host.Session.Current;
            var candidate = CanReuseProjectionForSelectionOnly(
                session,
                _metadataResolver,
                options,
                now.UtcDateTime)
                ? _queryService.WithSelection(
                    _projection,
                    options.SelectedRecordIds,
                    now.UtcDateTime)
                : BuildProjection(
                    session,
                    _metadataResolver,
                    options,
                    now.UtcDateTime,
                    requestCancellation.Token);
            EnsureCurrentProjectionRequest(
                requestSequence,
                requestCancellation);

            _queryOptions = candidate.Options;
            _queryRevision++;
            _projection = candidate;
            _projectionCacheKey = CreateProjectionCacheKey(
                session,
                now.UtcDateTime);
            return Current = CreateSnapshot(now);
        }
        finally
        {
            if (gateEntered)
            {
                _gate.Release();
            }

            lock (_projectionRequestSync)
            {
                if (ReferenceEquals(
                        _activeProjectionRequest,
                        requestCancellation))
                {
                    _activeProjectionRequest = null;
                }
            }

            requestCancellation.Dispose();
        }
    }

    public async Task<TradeFeatureSnapshot> SetProjectionMetadataAsync(
        ItemCatalog itemCatalog,
        WorldCatalog worldCatalog,
        string cultureName,
        Func<string, string> translate,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(itemCatalog);
        ArgumentNullException.ThrowIfNull(worldCatalog);
        ArgumentNullException.ThrowIfNull(translate);
        var resolver = new TradeQueryMetadataResolver(
            itemCatalog,
            worldCatalog,
            cultureName,
            translate);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            var session = _host.Session.Current;
            var candidate = BuildProjection(
                session,
                resolver,
                _queryOptions,
                now.UtcDateTime,
                cancellationToken);

            _metadataResolver = resolver;
            _translate = translate;
            _metadataRevision++;
            _projection = candidate;
            _projectionCacheKey = CreateProjectionCacheKey(
                session,
                now.UtcDateTime);
            return Current = CreateSnapshot(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureManualCommandResult> AddManualAsync(
        ManualTradeCommand command,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Current.IsAvailable)
            {
                return new TradeFeatureManualCommandResult(
                    null,
                    Publish(observedAt ?? DateTimeOffset.UtcNow));
            }

            var result = _host.ManualTrades.Execute(command);
            return new TradeFeatureManualCommandResult(
                result,
                Publish(observedAt ?? DateTimeOffset.UtcNow));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureSelectionResult> ToggleVisibleSelectionAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            var selectVisible = !_commands.IsSelectAllActive;
            var selectedIds = _queryOptions.SelectedRecordIds.ToHashSet();
            foreach (var row in _projection.Rows)
            {
                if (selectVisible)
                {
                    selectedIds.Add(row.Record.Id);
                }
                else
                {
                    selectedIds.Remove(row.Record.Id);
                }
            }

            _commands = _commands with
            {
                IsSelectAllActive = selectVisible,
                ErrorMessage = null
            };
            RebuildProjectionCore(
                _queryOptions with
                {
                    SelectedRecordIds = Array.AsReadOnly(
                        selectedIds.Order().ToArray())
                },
                now.UtcDateTime,
                cancellationToken);
            return new TradeFeatureSelectionResult(
                selectVisible,
                Current = CreateSnapshot(now));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureSnapshot> ResetFiltersAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            var reset = TradeQueryOptions.CreateWindowsReset(now.UtcDateTime)
                with
                {
                    SelectedRecordIds = _queryOptions.SelectedRecordIds,
                    ProfitTimeAggregation =
                        _queryOptions.ProfitTimeAggregation,
                    RankingLimit = _queryOptions.RankingLimit
                };
            RebuildProjectionCore(
                reset,
                now.UtcDateTime,
                cancellationToken);
            return Current = CreateSnapshot(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureDeleteResult> DeleteSelectedVisibleAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _commands = _commands with
            {
                IsBusy = true,
                ErrorMessage = null
            };
            Current = CreateSnapshot(now);
            bool confirmed;
            try
            {
                confirmed = await _hostServices.Confirmation.ConfirmAsync(
                    new TradeConfirmationRequest(
                        TradeConfirmationKind.DeleteSelectedTrades,
                        TranslateOrFallback(
                            "DELETE_SELECTED_TRADES",
                            "Delete selected trades"),
                        TranslateOrFallback(
                            "SURE_YOU_WANT_TO_DELETE_SELECTED_TRADES",
                            "Are you sure you want to delete the selected trades?")),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                _commands = _commands with { IsBusy = false };
                Current = CreateSnapshot(now);
                throw;
            }
            catch (Exception exception)
            {
                _commands = _commands with
                {
                    IsBusy = false,
                    ErrorMessage = _hostServices.Text.Format(
                        new TradeHostMessage(
                            TradeHostMessageKind.HostOperationFailed,
                            Detail: exception.Message))
                };
                return new TradeFeatureDeleteResult(
                    false,
                    0,
                    Current = CreateSnapshot(now));
            }

            var removedCount = 0;
            if (confirmed)
            {
                var selectedVisibleIds = _projection.Rows
                    .Where(row => row.IsSelected)
                    .Select(row => row.Record.Id)
                    .ToArray();
                var mutation = _host.Session.RemoveByIds(selectedVisibleIds);
                removedCount = mutation.RemovedRecords.Count;
                var remainingSelections = _queryOptions.SelectedRecordIds
                    .Except(selectedVisibleIds)
                    .Order()
                    .ToArray();
                _queryOptions = _queryOptions with
                {
                    SelectedRecordIds = Array.AsReadOnly(
                        remainingSelections)
                };
                _queryRevision++;
                _projectionCacheKey = null;
            }

            // The current WPF click handler flips this state after every
            // completed confirmation attempt, including a declined dialog.
            _commands = _commands with
            {
                IsBusy = false,
                IsSelectAllActive = !_commands.IsSelectAllActive,
                ErrorMessage = null
            };
            return new TradeFeatureDeleteResult(
                confirmed,
                removedCount,
                Publish(now));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeFeatureExportResult> ExportCsvAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _commands = _commands with
            {
                IsBusy = true,
                ErrorMessage = null
            };
            Current = CreateSnapshot(now);
            string? selectedPath = null;
            try
            {
                var suggestedFileName =
                    $"trades-{now.UtcDateTime:yyyy-MM-dd-hh-mm-ss}utc";
                selectedPath = await _hostServices.FilePicker
                    .PickCsvExportFileAsync(
                        suggestedFileName,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(selectedPath))
                {
                    _commands = _commands with { IsBusy = false };
                    return new TradeFeatureExportResult(
                        TradeFeatureExportStatus.Cancelled,
                        null,
                        0,
                        Current = CreateSnapshot(now));
                }

                var sources = _host.Session.Current.Records
                    .Select(_metadataResolver.Resolve)
                    .ToArray();
                var export = _csvExportService.Build(
                    sources,
                    GetProjectionCulture(),
                    _translate,
                    cancellationToken);
                await _hostServices.TextFileStore.WriteUtf8Async(
                        selectedPath,
                        export.Content,
                        cancellationToken)
                    .ConfigureAwait(false);
                _commands = _commands with
                {
                    IsBusy = false,
                    ErrorMessage = null,
                    LastExportPath = selectedPath,
                    LastExportRecordCount = export.RecordCount,
                    LastExportedAt = now
                };
                return new TradeFeatureExportResult(
                    TradeFeatureExportStatus.Exported,
                    selectedPath,
                    export.RecordCount,
                    Current = CreateSnapshot(now));
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                _commands = _commands with { IsBusy = false };
                Current = CreateSnapshot(now);
                throw;
            }
            catch (Exception exception)
            {
                _commands = _commands with
                {
                    IsBusy = false,
                    ErrorMessage = _hostServices.Text.Format(
                        new TradeHostMessage(
                            TradeHostMessageKind.ExportWriteFailed,
                            selectedPath ?? string.Empty,
                            exception.Message))
                };
                return new TradeFeatureExportResult(
                    TradeFeatureExportStatus.Failed,
                    null,
                    0,
                    Current = CreateSnapshot(now));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<TradeFeatureMutationResult> RemoveByIdsAsync(
        IEnumerable<long> ids,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selectedIds = ids.ToArray();
        return MutateAsync(
            () => _host.Session.RemoveByIds(selectedIds),
            observedAt,
            cancellationToken);
    }

    public Task<TradeFeatureMutationResult> RemoveOlderThanAsync(
        int deleteAfterDays,
        DateTime utcNow,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        return MutateAsync(
            () => _host.Session.RemoveOlderThan(deleteAfterDays, utcNow),
            observedAt,
            cancellationToken);
    }

    public Task<TradeFeatureMutationResult> ClearAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        return MutateAsync(
            _host.Session.Clear,
            observedAt,
            cancellationToken);
    }

    public async Task<TradeRecordStoreSaveResult> SaveAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await SaveCoreAsync(
                    acknowledgeThroughActivitySequence:
                        _host.Session.Current.PersistenceActivitySequence,
                    cancellationToken)
                .ConfigureAwait(false);
            Publish(observedAt ?? DateTimeOffset.UtcNow);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<TradeFeatureApplyResult> ApplyCoreAsync(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        if (_loadResult.Status == TradeRecordLoadStatus.Failed)
        {
            return EmptyApply(observedAt);
        }

        var zone = snapshot.CurrentZone;
        var mapType = DungeonSessionClassifier.GetMapType(zone?.MapIndex);
        var locationKind = mapType switch
        {
            DungeonSessionMapType.Hideout => PlayerTradeLocationKind.Hideout,
            DungeonSessionMapType.Island => PlayerTradeLocationKind.Island,
            _ => PlayerTradeLocationKind.Normal
        };
        var mainClusterIndex = !string.IsNullOrWhiteSpace(
            zone?.SourceClusterIndex)
            ? zone.SourceClusterIndex
            : zone?.MapIndex ?? string.Empty;
        var playerResult = _host.PlayerTrades.Apply(
            snapshot,
            new PlayerTradeCorrelationContext(
                _options.IsTradeMonitoringActive,
                _options.IsPlayerTradeMonitoringActive,
                snapshot.CurrentPlayer?.CharacterName ?? string.Empty,
                mainClusterIndex,
                locationKind,
                zone?.InstanceName ?? string.Empty));
        var mailResult = _host.TradeMails.Apply(
            snapshot,
            new TradeMailCorrelationContext(
                _options.IsTradeMonitoringActive,
                _options.IgnoreMailsWithZeroValues,
                _options.MarketTaxRate,
                _options.MarketTaxSetupRate));
        var marketResult = _host.MarketTrades.Apply(
            snapshot,
            new MarketTradeCorrelationContext(
                _options.IsTradeMonitoringActive,
                _options.MarketTaxRate));
        var beforeGoldRecordIds = _host.Session.Current.Records
            .Select(r => r.Id)
            .ToHashSet();
        var goldResult = _host.GoldMarketTrades.Apply(snapshot);
        var acceptedGoldRecords = goldResult.AcceptedTradeCount > 0
            ? _host.Session.Current.Records
                .Where(r => !beforeGoldRecordIds.Contains(r.Id))
                .ToArray()
            : [];
        var buildingResult = _host.BuildingTrades.Apply(snapshot);

        if (snapshot.LatestZoneTransition is { } transition
            && (transition.Sequence
                    != _host.LastRetentionTransitionSequence
                || snapshot.CaptureStartedAt
                    != _host.LastRetentionCaptureStartedAt))
        {
            _host.LastRetentionCaptureStartedAt =
                snapshot.CaptureStartedAt;
            _host.LastRetentionTransitionSequence = transition.Sequence;
            _host.Session.RemoveOlderThan(
                _options.DeleteTradesOlderThanSpecifiedDays,
                observedAt.UtcDateTime);
        }

        var persistenceRequests = new List<TradePersistenceRequest>();
        if (playerResult.PersistenceRequest is not null)
        {
            persistenceRequests.Add(playerResult.PersistenceRequest);
        }

        if (mailResult.PersistenceRequest is not null)
        {
            persistenceRequests.Add(mailResult.PersistenceRequest);
        }

        persistenceRequests.AddRange(marketResult.PersistenceRequests);
        var saveThrough = persistenceRequests
            .Where(request => request.ShouldSave)
            .Select(request => (long?) request.ThroughActivitySequence)
            .Max();
        if (acceptedGoldRecords.Length > 0)
        {
            var goldSeq = _host.Session.Current.PersistenceActivitySequence;
            saveThrough = saveThrough.HasValue
                ? Math.Max(saveThrough.Value, goldSeq)
                : goldSeq;
        }

        var persistenceAttempted = saveThrough is not null;
        if (saveThrough is { } throughActivitySequence)
        {
            await SaveCoreAsync(
                    throughActivitySequence,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var accepted = playerResult.AcceptedRecords
            .Concat(mailResult.AcceptedRecords)
            .Concat(marketResult.AcceptedRecords)
            .Concat(acceptedGoldRecords)
            .Concat(buildingResult.AcceptedRecords)
            .ToArray();
        return new TradeFeatureApplyResult(
            Publish(observedAt),
            Array.AsReadOnly(accepted),
            marketResult.ShouldShowEncryptedDataNotice,
            persistenceAttempted);
    }

    private async Task<TradeFeatureSwitchResult> SwitchServerCoreAsync(
        AlbionServerLocation activeServer,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        if (activeServer == _activeServer)
        {
            return new TradeFeatureSwitchResult(
                false,
                _loadResult.Status,
                _saveResult?.Status,
                Publish(observedAt));
        }

        var sourceSave = await SaveCoreAsync(
                _host.Session.Current.PersistenceActivitySequence,
                cancellationToken)
            .ConfigureAwait(false);
        if (sourceSave.Status != TradeRecordSaveStatus.Saved)
        {
            return new TradeFeatureSwitchResult(
                false,
                null,
                sourceSave.Status,
                Publish(observedAt));
        }

        var targetStore = _storeFactory(activeServer)
                          ?? throw new InvalidOperationException(
                              "The Trade store factory returned null.");
        var targetLoad = await targetStore.LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        if (targetLoad.Status == TradeRecordLoadStatus.Failed)
        {
            _errorMessage = targetLoad.ErrorMessage;
            return new TradeFeatureSwitchResult(
                false,
                targetLoad.Status,
                sourceSave.Status,
                Publish(observedAt));
        }

        var boundary = _host.CreateReplayBoundary();
        _activeServer = activeServer;
        _store = targetStore;
        _loadResult = targetLoad;
        _saveResult = null;
        _errorMessage = targetLoad.ErrorMessage;
        _host = TradeFeatureHost.Create(
            targetLoad,
            () => new MarketTradeCorrelationContext(
                _options.IsTradeMonitoringActive,
                _options.MarketTaxRate),
            boundary);
        _queryOptions = _queryOptions with
        {
            SelectedRecordIds = Array.AsReadOnly(Array.Empty<long>())
        };
        _queryRevision++;
        _projectionCacheKey = null;
        _commands = TradeCommandSnapshot.Empty;
        return new TradeFeatureSwitchResult(
            true,
            targetLoad.Status,
            sourceSave.Status,
            Publish(observedAt));
    }

    private async Task<TradeRecordStoreSaveResult> SaveCoreAsync(
        long acknowledgeThroughActivitySequence,
        CancellationToken cancellationToken)
    {
        if (_loadResult.Status == TradeRecordLoadStatus.Failed)
        {
            _saveResult = new TradeRecordStoreSaveResult(
                TradeRecordSaveStatus.Failed,
                _loadResult.ErrorMessage
                ?? "Trade records were not loaded safely.");
            _errorMessage = _saveResult.ErrorMessage;
            return _saveResult;
        }

        _saveResult = await _store.SaveAsync(
                _host.Session.Current.Records,
                cancellationToken)
            .ConfigureAwait(false);
        if (_saveResult.Status == TradeRecordSaveStatus.Saved)
        {
            _host.Session.AcknowledgePersistence(
                acknowledgeThroughActivitySequence);
            _errorMessage = _loadResult.ErrorMessage;
        }
        else
        {
            _errorMessage = _saveResult.ErrorMessage;
        }

        return _saveResult;
    }

    private async Task<TradeFeatureMutationResult> MutateAsync(
        Func<TradeSessionMutationResult> mutation,
        DateTimeOffset? observedAt,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Current.IsAvailable)
            {
                return new TradeFeatureMutationResult(
                    0,
                    Publish(observedAt ?? DateTimeOffset.UtcNow));
            }

            var result = mutation();
            return new TradeFeatureMutationResult(
                result.RemovedRecords.Count,
                Publish(observedAt ?? DateTimeOffset.UtcNow));
        }
        finally
        {
            _gate.Release();
        }
    }

    private TradeFeatureApplyResult EmptyApply(DateTimeOffset observedAt)
    {
        return new TradeFeatureApplyResult(
            Publish(observedAt),
            Array.AsReadOnly(Array.Empty<TradeRecord>()),
            false,
            false);
    }

    private TradeFeatureSnapshot Publish(DateTimeOffset observedAt)
    {
        return Current = CreateSnapshot(observedAt);
    }

    private TradeFeatureSnapshot CreateSnapshot(DateTimeOffset observedAt)
    {
        var session = _host.Session.Current;
        var projectionKey = CreateProjectionCacheKey(
            session,
            observedAt.UtcDateTime);
        if (_projectionCacheKey != projectionKey)
        {
            _projection = BuildProjection(
                session,
                _metadataResolver,
                _queryOptions,
                observedAt.UtcDateTime,
                CancellationToken.None);
            _projectionCacheKey = projectionKey;
        }

        return new TradeFeatureSnapshot(
            _activeServer,
            _store.FilePath,
            _options,
            session,
            _projection,
            _host.PlayerTrades.Current,
            _host.TradeMails.Current,
            _host.MarketTrades.Current,
            _host.BuildingTrades.Current,
            _loadResult.Status,
            _saveResult?.Status,
            _trackingStatus,
            _loadResult.CorruptBackupPath,
            _errorMessage,
            _commands,
            observedAt)
        {
            HasGoldMarketSequenceGap = _host.GoldMarketTrades.HasSequenceGap
        };
    }

    private void RebuildProjectionCore(
        TradeQueryOptions options,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var session = _host.Session.Current;
        _projection = CanReuseProjectionForSelectionOnly(
            session,
            _metadataResolver,
            options,
            utcNow)
            ? _queryService.WithSelection(
                _projection,
                options.SelectedRecordIds,
                utcNow)
            : BuildProjection(
                session,
                _metadataResolver,
                options,
                utcNow,
                cancellationToken);
        _queryOptions = _projection.Options;
        _queryRevision++;
        _projectionCacheKey = CreateProjectionCacheKey(session, utcNow);
    }

    private bool CanReuseProjectionForSelectionOnly(
        TradeSessionSnapshot session,
        TradeQueryMetadataResolver resolver,
        TradeQueryOptions options,
        DateTime utcNow)
    {
        if (_projectionCacheKey is not { } cachedKey
            || cachedKey != CreateProjectionCacheKey(session, utcNow))
        {
            return false;
        }

        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(resolver.CultureName);
        }
        catch (CultureNotFoundException)
        {
            culture = CultureInfo.InvariantCulture;
        }

        return string.Equals(_projection.CultureName, culture.Name, StringComparison.Ordinal)
               && AreNonSelectionOptionsEqual(_projection.Options, options);
    }

    private static bool AreNonSelectionOptionsEqual(
        TradeQueryOptions current,
        TradeQueryOptions candidate)
    {
        return current.From == candidate.From
               && current.To == candidate.To
               && string.Equals(
                   current.SearchText ?? string.Empty,
                   candidate.SearchText ?? string.Empty,
                   StringComparison.Ordinal)
               && current.Tier == candidate.Tier
               && current.EnchantmentLevel == candidate.EnchantmentLevel
               && current.Location == candidate.Location
               && current.ProfitTimeAggregation == candidate.ProfitTimeAggregation
               && current.RankingLimit == candidate.RankingLimit
               && SetsEqual(current.SelectedTiers, candidate.SelectedTiers)
               && SetsEqual(current.SelectedEnchantmentLevels, candidate.SelectedEnchantmentLevels)
               && SetsEqual(current.SelectedLocations, candidate.SelectedLocations);
    }

    private static bool SetsEqual<T>(IReadOnlySet<T>? left, IReadOnlySet<T>? right)
    {
        var leftCount = left?.Count ?? 0;
        var rightCount = right?.Count ?? 0;
        if (leftCount != rightCount)
        {
            return false;
        }

        if (leftCount == 0)
        {
            return true;
        }

        foreach (var item in left!)
        {
            if (!right!.Contains(item))
            {
                return false;
            }
        }

        return true;
    }

    private CultureInfo GetProjectionCulture()
    {
        try
        {
            return CultureInfo.GetCultureInfo(_metadataResolver.CultureName);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private string TranslateOrFallback(string key, string fallback)
    {
        var translated = _translate(key);
        return string.IsNullOrWhiteSpace(translated)
               || translated.Equals(key, StringComparison.Ordinal)
            ? fallback
            : translated;
    }

    private TradeQueryResult BuildProjection(
        TradeSessionSnapshot session,
        TradeQueryMetadataResolver resolver,
        TradeQueryOptions options,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var sources = new TradeQuerySource[session.Records.Count];
        for (var index = 0; index < session.Records.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sources[index] = resolver.Resolve(session.Records[index]);
        }
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(resolver.CultureName);
        }
        catch (CultureNotFoundException)
        {
            culture = CultureInfo.InvariantCulture;
        }

        return _queryService.Build(
            sources,
            options,
            utcNow,
            culture,
            cancellationToken);
    }

    private ProjectionCacheKey CreateProjectionCacheKey(
        TradeSessionSnapshot session,
        DateTime utcNow)
    {
        return new ProjectionCacheKey(
            _activeServer,
            session.Revision,
            _queryRevision,
            _metadataRevision,
            utcNow.Date.Ticks);
    }

    private void EnsureCurrentProjectionRequest(
        long requestSequence,
        CancellationTokenSource requestCancellation)
    {
        requestCancellation.Token.ThrowIfCancellationRequested();
        lock (_projectionRequestSync)
        {
            if (requestSequence != _projectionRequestSequence
                || !ReferenceEquals(
                    _activeProjectionRequest,
                    requestCancellation))
            {
                throw new OperationCanceledException(
                    requestCancellation.Token);
            }
        }
    }

    private static void EnsureKnownServer(AlbionServerLocation server)
    {
        if (!AlbionServerDetectionStateMachine.IsKnown(server))
        {
            throw new ArgumentOutOfRangeException(
                nameof(server),
                server,
                "Trade records require a known Albion server.");
        }
    }

    private sealed class TradeFeatureHost
    {
        private TradeFeatureHost(
            TradeSessionService session,
            Func<MarketTradeCorrelationContext> getMarketContext)
        {
            Session = session;
            PlayerTrades = new PlayerTradeSessionService(session);
            TradeMails = new TradeMailSessionService(session);
            MarketTrades = new MarketTradeSessionService(session);
            GoldMarketTrades = new CurrentGoldMarketTradeCaptureAdapter(
                MarketTrades,
                getMarketContext);
            BuildingTrades = new BuildingTradeSessionService(session);
            ManualTrades = new ManualTradeCommandService(session);
        }

        public TradeSessionService Session { get; }
        public PlayerTradeSessionService PlayerTrades { get; }
        public TradeMailSessionService TradeMails { get; }
        public MarketTradeSessionService MarketTrades { get; }
        public CurrentGoldMarketTradeCaptureAdapter GoldMarketTrades { get; }
        public BuildingTradeSessionService BuildingTrades { get; }
        public ManualTradeCommandService ManualTrades { get; }
        public DateTimeOffset? LastRetentionCaptureStartedAt { get; set; }
        public long? LastRetentionTransitionSequence { get; set; }

        public static TradeFeatureHost Create(
            TradeRecordStoreLoadResult loadResult,
            Func<MarketTradeCorrelationContext> getMarketContext,
            TradeReplayBoundary? boundary = null)
        {
            var session = new TradeSessionService();
            session.Seed(loadResult);
            var host = new TradeFeatureHost(session, getMarketContext);
            if (boundary is not null)
            {
                host.PlayerTrades.SetReplayBaseline(
                    boundary.CaptureStartedAt,
                    boundary.PlayerTradeSequence);
                host.TradeMails.SetReplayBaseline(
                    boundary.CaptureStartedAt,
                    boundary.TradeMailSequence);
                host.MarketTrades.SetReplayBaseline(
                    boundary.CaptureStartedAt,
                    boundary.MarketSequence);
                host.BuildingTrades.SetReplayBaseline(
                    boundary.CaptureStartedAt,
                    boundary.BuildingSequence);
            }

            return host;
        }

        public TradeReplayBoundary CreateReplayBoundary()
        {
            return new TradeReplayBoundary(
                PlayerTrades.Current.CaptureStartedAt
                ?? TradeMails.Current.CaptureStartedAt
                ?? MarketTrades.Current.CaptureStartedAt
                ?? BuildingTrades.Current.CaptureStartedAt,
                PlayerTrades.Current.LatestEventSequence,
                TradeMails.Current.LatestEventSequence,
                MarketTrades.Current.LatestEventSequence,
                BuildingTrades.Current.LatestEventSequence);
        }
    }

    private sealed record TradeReplayBoundary(
        DateTimeOffset? CaptureStartedAt,
        long? PlayerTradeSequence,
        long? TradeMailSequence,
        long? MarketSequence,
        long? BuildingSequence);

    private readonly record struct ProjectionCacheKey(
        AlbionServerLocation Server,
        long SessionRevision,
        long QueryRevision,
        long MetadataRevision,
        long CalendarDateTicks);
}
