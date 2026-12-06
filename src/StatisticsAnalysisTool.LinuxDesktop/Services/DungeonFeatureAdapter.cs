using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed record DungeonPresentationSettings(
    bool IsDungeonClosedSoundActive,
    double GridSplitterPosition)
{
    public static DungeonPresentationSettings Normalize(
        DungeonPresentationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var splitter = double.IsFinite(settings.GridSplitterPosition)
                       && settings.GridSplitterPosition > 0
            ? settings.GridSplitterPosition
            : 125;
        return settings with { GridSplitterPosition = splitter };
    }
}

internal sealed record DungeonFeatureCommandResult(
    int RemovedRuns,
    DungeonHistorySaveStatus SaveStatus)
{
    public bool IsPersisted =>
        SaveStatus is DungeonHistorySaveStatus.Saved
            or DungeonHistorySaveStatus.Unchanged;
}

internal sealed record DungeonPresentationSettingsUpdateResult(
    DungeonPresentationSettings Settings,
    bool IsPersisted);

internal sealed class DungeonFeatureAdapter
{
    private readonly DungeonSessionService _session;
    private readonly DungeonCloseTimerService _closeTimer = new();
    private readonly HashSet<DungeonRunIdentity> _selectedRuns = [];
    private readonly Func<DungeonPresentationSettings, bool>?
        _savePresentationSettings;
    private DungeonHistoryStore _store;
    private DungeonFeatureFilter _filter = DungeonFeatureFilter.Default;
    private (DateTimeOffset EnteredAt, Guid FirstMapGuid)? _activeTimerRunKey;

    public DungeonFeatureAdapter(
        DungeonHistoryStore store,
        DungeonPresentationSettings presentationSettings,
        DateTimeOffset? observedAt = null,
        Func<DungeonPresentationSettings, bool>? savePresentationSettings =
            null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _session = new DungeonSessionService(observedAt);
        _savePresentationSettings = savePresentationSettings;
        PresentationSettings =
            DungeonPresentationSettings.Normalize(presentationSettings);
        var loaded = _store.Load();
        LoadStatus = loaded.Status;
        var session = _session.RestoreCompletedRuns(
            loaded.Runs,
            observedAt);
        Current = Project(session, observedAt ?? DateTimeOffset.UtcNow);
    }

    public DungeonFeatureProjection Current { get; private set; }
    public bool IsTrackingActive => _session.IsTrackingActive;
    public DungeonHistoryLoadStatus LoadStatus { get; private set; }
    public DungeonHistorySaveStatus SaveStatus { get; private set; } =
        DungeonHistorySaveStatus.Unchanged;
    public DungeonCloseTimerState CloseTimer => _closeTimer.Current;
    public DungeonPresentationSettings PresentationSettings
    {
        get;
        private set;
    }
    public string HistoryPath => _store.FilePath;
    public event EventHandler? DungeonClosedSoundRequested;

    public DungeonFeatureProjection Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var now = observedAt ?? DateTimeOffset.UtcNow;
        var session = _session.Apply(snapshot);
        UpdateTimerVisibility(session, now);
        SaveStatus = _store.Save(session);
        return Current = Project(session, now);
    }

    public DungeonFeatureProjection SetItemCatalog(
        ItemCatalog catalog,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        return Current = Project(
            _session.SetItemCatalog(catalog, now),
            now);
    }

    public DungeonFeatureProjection SetMobCatalog(
        MobCatalog catalog,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        return Current = Project(
            _session.SetMobCatalog(catalog, now),
            now);
    }

    public DungeonFeatureProjection SetWorldCatalog(
        WorldCatalog catalog,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        return Current = Project(
            _session.SetWorldCatalog(catalog, now),
            now);
    }

    public DungeonFeatureProjection SetMistsCatalog(
        MistsCatalog catalog,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        return Current = Project(
            _session.SetMistsCatalog(catalog, now),
            now);
    }

    public DungeonFeatureProjection SetFilter(
        DungeonFeatureFilter filter,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(filter);
        _filter = filter;
        return Current = Project(
            _session.Refresh(observedAt),
            observedAt ?? DateTimeOffset.UtcNow);
    }

    public DungeonFeatureProjection SetTrackingActive(
        bool isTrackingActive,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        var session = _session.SetTrackingActive(isTrackingActive, now);
        UpdateTimerVisibility(session, now);
        SaveStatus = _store.Save(session);
        return Current = Project(session, now);
    }

    public DungeonFeatureProjection SelectRun(
        DungeonRunIdentity run,
        bool isSelected,
        DateTimeOffset? observedAt = null)
    {
        if (isSelected)
        {
            _selectedRuns.Add(run);
        }
        else
        {
            _selectedRuns.Remove(run);
        }

        var now = observedAt ?? DateTimeOffset.UtcNow;
        return Current = Project(_session.Refresh(now), now);
    }

    public DungeonFeatureCommandResult Delete(
        DungeonRunDeleteScope scope,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;
        var previousCount = _session.Current.Runs.Count;
        var session = _session.DeleteRuns(
            scope,
            _selectedRuns,
            now);
        _selectedRuns.IntersectWith(session.Runs.Select(
            DungeonRunIdentity.From));
        UpdateTimerVisibility(session, now);
        SaveStatus = _store.Save(session);
        Current = Project(session, now);
        return new DungeonFeatureCommandResult(
            previousCount - session.Runs.Count,
            SaveStatus);
    }

    public DungeonCloseTimerState ResetCloseTimer(
        DateTimeOffset? observedAt = null)
    {
        return _closeTimer.Reset(
            observedAt ?? DateTimeOffset.UtcNow);
    }

    public DungeonCloseTimerTickResult TickCloseTimer(
        DateTimeOffset? observedAt = null)
    {
        var result = _closeTimer.Tick(
            observedAt ?? DateTimeOffset.UtcNow,
            PresentationSettings.IsDungeonClosedSoundActive);
        if (result.ShouldPlayClosedSound)
        {
            DungeonClosedSoundRequested?.Invoke(this, EventArgs.Empty);
        }

        return result;
    }

    public DungeonPresentationSettingsUpdateResult
        UpdatePresentationSettings(
        DungeonPresentationSettings settings)
    {
        var normalized =
            DungeonPresentationSettings.Normalize(settings);
        if (_savePresentationSettings is not null
            && !_savePresentationSettings(normalized))
        {
            return new DungeonPresentationSettingsUpdateResult(
                PresentationSettings,
                false);
        }

        PresentationSettings = normalized;
        return new DungeonPresentationSettingsUpdateResult(
            PresentationSettings,
            true);
    }

    public void ApplyPersistedPresentationSettings(
        DungeonPresentationSettings settings)
    {
        PresentationSettings =
            DungeonPresentationSettings.Normalize(settings);
    }

    public DungeonFeatureProjection SwitchHistoryStore(
        DungeonHistoryStore store,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        var now = observedAt ?? DateTimeOffset.UtcNow;
        SaveStatus = _store.Save(_session.Current);
        _store = store;
        var loaded = _store.Load();
        LoadStatus = loaded.Status;
        _selectedRuns.Clear();
        _activeTimerRunKey = null;
        var session = _session.Reset(now);
        session = _session.RestoreCompletedRuns(loaded.Runs, now);
        UpdateTimerVisibility(session, now);
        return Current = Project(session, now);
    }

    public DungeonHistorySaveStatus Save()
    {
        return SaveStatus = _store.Save(_session.Current);
    }

    private DungeonFeatureProjection Project(
        DungeonSessionSnapshot session,
        DateTimeOffset now)
    {
        return DungeonFeatureProjection.Create(
            session,
            _filter,
            _selectedRuns,
            now);
    }

    private void UpdateTimerVisibility(
        DungeonSessionSnapshot session,
        DateTimeOffset now)
    {
        var activeRun = session.ActiveRun;
        var isRandomDungeon = activeRun?.MapType
                              == DungeonSessionMapType.RandomDungeon
                              && session.CurrentMapGuid is not null
                              && activeRun.MapGuids.Count > 0;
        if (!isRandomDungeon)
        {
            _closeTimer.SetVisible(false, now);
            _activeTimerRunKey = null;
            return;
        }

        var runKey = (activeRun!.EnteredAt, activeRun.MapGuids[0]);
        var isDifferentRun = _activeTimerRunKey is { } previousRunKey
                             && previousRunKey != runKey;
        _closeTimer.SetVisible(true, now);
        if (isDifferentRun)
        {
            _closeTimer.Reset(now);
        }

        _activeTimerRunKey = runKey;
    }
}
