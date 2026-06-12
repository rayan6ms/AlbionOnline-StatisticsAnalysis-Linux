using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LoggingSessionPresentationState
{
    Empty,
    Populated,
    Gap
}

internal enum LootComparatorPresentationState
{
    Empty,
    Imported,
    Compared,
    Filtered,
    Error
}

internal enum LoggingFeatureErrorKind
{
    InvalidChestLog,
    InvalidLootLog,
    FileRead,
    ExportWrite,
    ClipboardWrite,
    HostOperation,
    StateSave,
    StateLoad,
    StateDelete
}

internal sealed record LoggingFeatureError(
    LoggingFeatureErrorKind Kind,
    string SourceName,
    string Message);

internal sealed record LoggingFeaturePresentation(
    LoggingSessionSnapshot Session,
    LootComparatorSnapshot Comparator,
    LoggingSessionPresentationState SessionState,
    LootComparatorPresentationState ComparatorState,
    TrackingSessionStatus TrackingStatus,
    string TrackingMessage,
    bool IsBusy,
    IReadOnlyList<LoggingFeatureError> Errors,
    IReadOnlyList<LootComparatorStoredState> StoredStates,
    LootComparatorStoredState? SelectedStoredState,
    DateTimeOffset UpdatedAt,
    bool IsLoggingTrackingActive = true,
    bool IsLootComparatorTrackingActive = true)
{
    public bool IsTrackingConnected => TrackingStatus is
        TrackingSessionStatus.Ready
        or TrackingSessionStatus.Capturing
        or TrackingSessionStatus.Stopped
        or TrackingSessionStatus.PermissionDenied
        or TrackingSessionStatus.Faulted;

    public bool CanExport => Session.ExportEntries.Count > 0 && !IsBusy;

    public bool CanCompare =>
        Comparator.LootLogFileCount > 0
        && Comparator.ChestLogSourceCount > 0
        && !IsBusy;

    public bool CanSaveState =>
        (Comparator.LootLogItemCount > 0
         || Comparator.ChestLogEntries.Count > 0)
        && !IsBusy;

    public bool CanLoadState => SelectedStoredState is not null && !IsBusy;
    public bool CanDeleteState => SelectedStoredState is not null && !IsBusy;
}

internal sealed class LoggingFeatureAdapter
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly LoggingSessionService _session;
    private readonly LootComparatorService _comparator;
    private LoggingHostServices _host;
    private LootComparatorStateStore? _stateStore;
    private TrackingSessionStatus _trackingStatus =
        TrackingSessionStatus.Connecting;
    private string _trackingMessage = string.Empty;
    private bool _isBusy;
    private bool _isLoggingTrackingActive = true;
    private bool _isLootComparatorTrackingActive = true;
    private IReadOnlyList<LoggingFeatureError> _errors = [];
    private IReadOnlyList<LootComparatorStoredState> _storedStates = [];
    private string? _selectedStoredStateDirectory;

    public LoggingFeatureAdapter(
        LoggingHostServices host,
        DateTimeOffset? startedAt = null,
        LootComparatorStateStore? stateStore = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        var now = startedAt ?? DateTimeOffset.UtcNow;
        _session = new LoggingSessionService(now);
        _comparator = new LootComparatorService(now);
        _stateStore = stateStore;
        TryRefreshStoredStates();
        Current = CreatePresentation(now);
    }

    public LoggingFeaturePresentation Current { get; private set; }
    public string? StateStorePath => _stateStore?.RootDirectory;

    public void AttachHost(LoggingHostServices host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (_sync)
        {
            if (_isBusy)
            {
                throw new InvalidOperationException(
                    "Cannot replace the Logging host during an operation.");
            }

            _host = host;
        }
    }

    public LoggingFeaturePresentation SwitchStateStore(
        LootComparatorStateStore stateStore,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        lock (_sync)
        {
            if (_isBusy)
            {
                throw new InvalidOperationException(
                    "Cannot switch the Loot Comparator state store during "
                    + "an operation.");
            }

            _stateStore = stateStore;
            _selectedStoredStateDirectory = null;
            TryRefreshStoredStates();
            return Publish(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingFeaturePresentation SetMetadata(
        ItemCatalog itemCatalog,
        WorldCatalog worldCatalog,
        string? cultureName,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(itemCatalog);
        ArgumentNullException.ThrowIfNull(worldCatalog);
        var now = observedAt ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            _session.SetItemCatalog(itemCatalog, now);
            _session.SetWorldCatalog(worldCatalog, now);
            _session.SetCulture(cultureName, now);
            _comparator.SetItemCatalog(itemCatalog, now);
            _comparator.SetCulture(cultureName, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetChestHeaderAliases(
        LootComparatorChestHeaderAliases aliases,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _comparator.SetChestHeaderAliases(aliases, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetTrackingStatus(
        TrackingSessionStatus status,
        string? message,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _trackingStatus = status;
            _trackingMessage = message?.Trim() ?? string.Empty;
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_sync)
        {
            var now = observedAt ?? snapshot.CreatedAt;
            if (_isLoggingTrackingActive)
            {
                _session.Apply(snapshot, now);
            }

            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetLoggingTrackingActive(
        bool isActive,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _isLoggingTrackingActive = isActive;
            return Publish(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LoggingFeaturePresentation SetLootComparatorTrackingActive(
        bool isActive,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _isLootComparatorTrackingActive = isActive;
            return Publish(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public string ExportPlayerV10Csv(string playerName)
    {
        lock (_sync)
        {
            return _session.ExportPlayerV10Csv(playerName);
        }
    }

    public LoggingFeaturePresentation SetTrackingOptions(
        LoggingTrackingOptions options,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _session.SetTrackingOptions(options, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetLoggingFilters(
        LoggingFilterOptions filters,
        string? searchText,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(filters);
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _session.SetFilters(filters, searchText, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetComparatorFilters(
        LootComparatorFilterOptions filters,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(filters);
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _comparator.SetFilters(filters, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetGuildSelected(
        string guildName,
        bool isSelected,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _comparator.SetGuildSelected(guildName, isSelected, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SetAllGuildsSelected(
        bool isSelected,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _comparator.SetAllGuildsSelected(isSelected, now);
            return Publish(now);
        }
    }

    internal LoggingFeaturePresentation ApplyComparatorFixtureSources(
        IReadOnlyList<LootComparatorTextSource> lootSources,
        IReadOnlyList<LootComparatorTextSource> chestSources,
        DateTimeOffset observedAt)
    {
        ArgumentNullException.ThrowIfNull(lootSources);
        ArgumentNullException.ThrowIfNull(chestSources);
        lock (_sync)
        {
            var loot = _comparator.ImportLootLogSources(
                lootSources,
                observedAt);
            var chest = _comparator.ImportChestSources(
                chestSources,
                observedAt);
            _errors = MapImportErrors(
                loot.Errors.Concat(chest.Errors).ToArray());
            return Publish(observedAt);
        }
    }

    internal LoggingFeaturePresentation SaveComparatorFixtureState(
        string name,
        DateTimeOffset observedAt)
    {
        lock (_sync)
        {
            var store = _stateStore
                        ?? throw new InvalidOperationException(
                            "No Loot Comparator state store is active.");
            var saved = store.Save(name, _comparator.Current, observedAt);
            TryRefreshStoredStates();
            _selectedStoredStateDirectory = saved.DirectoryPath;
            _errors = [];
            return Publish(observedAt);
        }
    }

    public async Task<LoggingFeaturePresentation> ResetAsync(
        LoggingConfirmationRequest request,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await RunHostOperationAsync(
            async () =>
            {
                if (await _host.Confirmation
                        .ConfirmAsync(request, cancellationToken)
                        .ConfigureAwait(false))
                {
                    lock (_sync)
                    {
                        _session.Reset(
                            observedAt ?? DateTimeOffset.UtcNow);
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    public Task<LoggingFeaturePresentation> ImportChestFilesAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default) =>
        ImportFilesAsync(
            LoggingImportKind.ChestLog,
            observedAt,
            cancellationToken);

    public Task<LoggingFeaturePresentation> ImportLootLogFilesAsync(
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default) =>
        ImportFilesAsync(
            LoggingImportKind.LootLog,
            observedAt,
            cancellationToken);

    public async Task<LoggingFeaturePresentation> ImportChestTextAsync(
        string content,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        return await RunHostOperationAsync(
            () =>
            {
                LootComparatorImportResult result;
                lock (_sync)
                {
                    result = _comparator.ImportChestText(
                        content ?? string.Empty,
                        observedAt ?? DateTimeOffset.UtcNow);
                    _errors = MapImportErrors(result.Errors, pastedText: true);
                }

                return Task.CompletedTask;
            },
            cancellationToken).ConfigureAwait(false);
    }

    public LoggingFeaturePresentation Compare(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _errors = [];
            _comparator.Compare(now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation ClearChestLogs(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _errors = [];
            _comparator.ClearChestLogs(now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation ClearLootLogs(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _errors = [];
            _comparator.ClearLootLogs(now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation ClearAllComparatorLogs(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _errors = [];
            _comparator.ClearChestLogs(now);
            _comparator.ClearLootLogs(now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation RemovePlayer(
        string playerName,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            var now = observedAt ?? DateTimeOffset.UtcNow;
            _errors = [];
            _comparator.RemovePlayer(playerName, now);
            return Publish(now);
        }
    }

    public LoggingFeaturePresentation SelectStoredState(
        string? directoryPath,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _selectedStoredStateDirectory = _storedStates
                .FirstOrDefault(state => string.Equals(
                    state.DirectoryPath,
                    directoryPath,
                    PathComparison))
                ?.DirectoryPath;
            return Publish(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public Task<LoggingFeaturePresentation> SaveStateAsync(
        string name,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        return RunHostOperationAsync(
            () =>
            {
                LootComparatorStateStore store;
                LootComparatorSnapshot snapshot;
                lock (_sync)
                {
                    store = _stateStore
                            ?? throw new InvalidOperationException(
                                "No Loot Comparator state store is active.");
                    snapshot = _comparator.Current;
                }

                try
                {
                    var saved = store.Save(
                        name,
                        snapshot,
                        observedAt ?? DateTimeOffset.Now);
                    lock (_sync)
                    {
                        var refreshed = TryRefreshStoredStates();
                        _selectedStoredStateDirectory = saved.DirectoryPath;
                        if (refreshed)
                        {
                            _errors = [];
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (_sync)
                    {
                        _errors =
                        [
                            CreateHostError(
                                LoggingFeatureErrorKind.StateSave,
                                LoggingHostMessageKind.StateSaveFailed,
                                string.Empty,
                                ex.Message)
                        ];
                    }
                }

                return Task.CompletedTask;
            },
            cancellationToken);
    }

    public Task<LoggingFeaturePresentation> LoadSelectedStateAsync(
        LoggingConfirmationRequest replaceRequest,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(replaceRequest);
        return RunHostOperationAsync(
            async () =>
            {
                LootComparatorStateStore store;
                LootComparatorStoredState? selected;
                bool hasCurrentLogs;
                lock (_sync)
                {
                    store = _stateStore
                            ?? throw new InvalidOperationException(
                                "No Loot Comparator state store is active.");
                    selected = FindSelectedStoredState();
                    hasCurrentLogs = HasComparatorLogs(
                        _comparator.Current);
                }

                if (selected is null)
                {
                    return;
                }

                if (hasCurrentLogs
                    && !await _host.Confirmation
                        .ConfirmAsync(replaceRequest, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }

                try
                {
                    var stored = store.Read(selected);
                    lock (_sync)
                    {
                        var result = _comparator.LoadState(
                            stored.Sources,
                            observedAt ?? DateTimeOffset.UtcNow);
                        _errors = result.Succeeded
                            ? []
                            :
                            [
                                CreateHostError(
                                    LoggingFeatureErrorKind.StateLoad,
                                    LoggingHostMessageKind.StateLoadFailed,
                                    selected.Name,
                                    result.Error?.ToString() ?? string.Empty)
                            ];
                    }
                }
                catch (Exception ex) when (
                    ex is not OperationCanceledException)
                {
                    lock (_sync)
                    {
                        _errors =
                        [
                            CreateHostError(
                                LoggingFeatureErrorKind.StateLoad,
                                LoggingHostMessageKind.StateLoadFailed,
                                selected.Name,
                                ex.Message)
                        ];
                    }
                }
            },
            cancellationToken);
    }

    public Task<LoggingFeaturePresentation> DeleteSelectedStateAsync(
        LoggingConfirmationRequest request,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunHostOperationAsync(
            async () =>
            {
                LootComparatorStateStore store;
                LootComparatorStoredState? selected;
                lock (_sync)
                {
                    store = _stateStore
                            ?? throw new InvalidOperationException(
                                "No Loot Comparator state store is active.");
                    selected = FindSelectedStoredState();
                }

                if (selected is null
                    || !await _host.Confirmation
                        .ConfirmAsync(request, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }

                try
                {
                    if (!store.Delete(selected))
                    {
                        throw new IOException(
                            "The selected state directory does not exist.");
                    }

                    lock (_sync)
                    {
                        _selectedStoredStateDirectory = null;
                        if (TryRefreshStoredStates())
                        {
                            _errors = [];
                        }
                    }
                }
                catch (Exception ex) when (
                    ex is not OperationCanceledException)
                {
                    lock (_sync)
                    {
                        _errors =
                        [
                            CreateHostError(
                                LoggingFeatureErrorKind.StateDelete,
                                LoggingHostMessageKind.StateDeleteFailed,
                                selected.Name,
                                ex.Message)
                        ];
                    }
                }
            },
            cancellationToken);
    }

    public Task<LoggingFeaturePresentation> ExportAsync(
        LoggingExportFormat format,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        return RunHostOperationAsync(
            async () =>
            {
                var now = observedAt ?? DateTimeOffset.UtcNow;
                var path = await _host.FilePicker
                    .PickExportFileAsync(
                        format,
                        SuggestedExportFileName(format, now),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(path))
                {
                    return;
                }

                string content;
                lock (_sync)
                {
                    content = format == LoggingExportFormat.Csv
                        ? _session.ExportV10Csv()
                        : _session.ExportJson(now);
                }

                try
                {
                    await _host.TextFileStore
                        .WriteUtf8Async(path, content, cancellationToken)
                        .ConfigureAwait(false);
                    lock (_sync)
                    {
                        _errors = [];
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lock (_sync)
                    {
                        _errors =
                        [
                            CreateHostError(
                                LoggingFeatureErrorKind.ExportWrite,
                                LoggingHostMessageKind.ExportWriteFailed,
                                path,
                                ex.Message)
                        ];
                    }
                }
            },
            cancellationToken);
    }

    public Task<LoggingFeaturePresentation> CopyExportAsync(
        LoggingExportFormat format,
        DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        return RunHostOperationAsync(
            async () =>
            {
                var now = observedAt ?? DateTimeOffset.UtcNow;
                string content;
                lock (_sync)
                {
                    content = format == LoggingExportFormat.Csv
                        ? _session.ExportV10Csv()
                        : _session.ExportJson(now);
                }

                try
                {
                    await _host.Clipboard
                        .SetTextAsync(content, cancellationToken)
                        .ConfigureAwait(false);
                    lock (_sync)
                    {
                        _errors = [];
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lock (_sync)
                    {
                        _errors =
                        [
                            CreateHostError(
                                LoggingFeatureErrorKind.ClipboardWrite,
                                LoggingHostMessageKind.ClipboardWriteFailed,
                                string.Empty,
                                ex.Message)
                        ];
                    }
                }
            },
            cancellationToken);
    }

    private Task<LoggingFeaturePresentation> ImportFilesAsync(
        LoggingImportKind kind,
        DateTimeOffset? observedAt,
        CancellationToken cancellationToken)
    {
        return RunHostOperationAsync(
            async () =>
            {
                var paths = await _host.FilePicker
                    .PickImportFilesAsync(kind, cancellationToken)
                    .ConfigureAwait(false);
                if (paths.Count == 0)
                {
                    return;
                }

                var sources = new List<LootComparatorTextSource>();
                var errors = new List<LoggingFeatureError>();
                foreach (var path in paths)
                {
                    try
                    {
                        var content = await _host.TextFileStore
                            .ReadUtf8Async(path, cancellationToken)
                            .ConfigureAwait(false);
                        sources.Add(new LootComparatorTextSource(
                            Path.GetFileName(path),
                            content));
                    }
                    catch (Exception ex) when (
                        ex is not OperationCanceledException)
                    {
                        errors.Add(CreateHostError(
                            LoggingFeatureErrorKind.FileRead,
                            LoggingHostMessageKind.FileReadFailed,
                            path,
                            ex.Message));
                    }
                }

                lock (_sync)
                {
                    var result = kind == LoggingImportKind.ChestLog
                        ? _comparator.ImportChestSources(
                            sources,
                            observedAt ?? DateTimeOffset.UtcNow)
                        : _comparator.ImportLootLogSources(
                            sources,
                            observedAt ?? DateTimeOffset.UtcNow);
                    errors.AddRange(MapImportErrors(result.Errors));
                    _errors = errors.ToArray();
                }
            },
            cancellationToken);
    }

    private async Task<LoggingFeaturePresentation> RunHostOperationAsync(
        Func<Task> operation,
        CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken)
            .ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                _isBusy = true;
                Publish(DateTimeOffset.UtcNow);
            }

            await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lock (_sync)
            {
                _errors =
                [
                    CreateHostError(
                        LoggingFeatureErrorKind.HostOperation,
                        LoggingHostMessageKind.HostOperationFailed,
                        string.Empty,
                        ex.Message)
                ];
            }
        }
        finally
        {
            lock (_sync)
            {
                _isBusy = false;
                Publish(DateTimeOffset.UtcNow);
            }

            _operationGate.Release();
        }

        return Current;
    }

    private IReadOnlyList<LoggingFeatureError> MapImportErrors(
        IReadOnlyList<LootComparatorImportError> errors,
        bool pastedText = false)
    {
        return errors.Select(error =>
        {
            var isChest = error.Kind
                == LootComparatorImportErrorKind.InvalidChestLog;
            var messageKind = isChest
                ? pastedText
                    ? LoggingHostMessageKind.InvalidChestLogText
                    : LoggingHostMessageKind.InvalidChestLogFile
                : LoggingHostMessageKind.InvalidLootLogFile;
            return CreateHostError(
                isChest
                    ? LoggingFeatureErrorKind.InvalidChestLog
                    : LoggingFeatureErrorKind.InvalidLootLog,
                messageKind,
                error.SourceName,
                string.Empty);
        }).ToArray();
    }

    private LoggingFeatureError CreateHostError(
        LoggingFeatureErrorKind kind,
        LoggingHostMessageKind messageKind,
        string sourceName,
        string detail)
    {
        return new LoggingFeatureError(
            kind,
            Path.GetFileName(sourceName),
            _host.Text.Format(new LoggingHostMessage(
                messageKind,
                sourceName,
                detail)));
    }

    private LoggingFeaturePresentation Publish(DateTimeOffset observedAt)
    {
        Current = CreatePresentation(observedAt);
        return Current;
    }

    private LoggingFeaturePresentation CreatePresentation(
        DateTimeOffset observedAt)
    {
        var session = _session.Current;
        var comparator = _comparator.Current;
        var sessionState = session.HasSequenceGap
            ? LoggingSessionPresentationState.Gap
            : session.Notifications.Count == 0
                ? LoggingSessionPresentationState.Empty
                : LoggingSessionPresentationState.Populated;
        var hasImports = comparator.LootLogFileCount > 0
                         || comparator.ChestLogSourceCount > 0
                         || comparator.ChestLogEntries.Count > 0
                         || comparator.Players.Count > 0;
        var isFiltered = !Equals(
                             comparator.Filters,
                             LootComparatorFilterOptions.WindowsDefaults)
                         || comparator.GuildFilters.Any(filter =>
                             !filter.IsSelected);
        var comparatorState = _errors.Count > 0
            ? LootComparatorPresentationState.Error
            : !hasImports
                ? LootComparatorPresentationState.Empty
                : isFiltered
                    ? LootComparatorPresentationState.Filtered
                    : comparator.HasCompared
                        ? LootComparatorPresentationState.Compared
                        : LootComparatorPresentationState.Imported;
        return new LoggingFeaturePresentation(
            session,
            comparator,
            sessionState,
            comparatorState,
            _trackingStatus,
            _trackingMessage,
            _isBusy,
            _errors.ToArray(),
            _storedStates.ToArray(),
            FindSelectedStoredState(),
            observedAt,
            _isLoggingTrackingActive,
            _isLootComparatorTrackingActive);
    }

    private bool TryRefreshStoredStates()
    {
        try
        {
            _storedStates = _stateStore?.GetAll() ?? [];
            if (FindSelectedStoredState() is null)
            {
                _selectedStoredStateDirectory = null;
            }

            return true;
        }
        catch (Exception ex)
        {
            _storedStates = [];
            _selectedStoredStateDirectory = null;
            _errors =
            [
                CreateHostError(
                    LoggingFeatureErrorKind.StateLoad,
                    LoggingHostMessageKind.StateLoadFailed,
                    string.Empty,
                    ex.Message)
            ];
            return false;
        }
    }

    private LootComparatorStoredState? FindSelectedStoredState()
    {
        return _storedStates.FirstOrDefault(state => string.Equals(
            state.DirectoryPath,
            _selectedStoredStateDirectory,
            PathComparison));
    }

    private static bool HasComparatorLogs(LootComparatorSnapshot snapshot) =>
        snapshot.LootLogItemCount > 0
        || snapshot.ChestLogEntries.Count > 0;

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private static string SuggestedExportFileName(
        LoggingExportFormat format,
        DateTimeOffset observedAt)
    {
        var extension = format == LoggingExportFormat.Csv
            ? ".csv"
            : ".json";
        return $"log-{observedAt.UtcDateTime.ToString(
            "yyyy-MM-dd-hh-mm-ss",
            CultureInfo.InvariantCulture)}utc{extension}";
    }
}
