using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

/// <summary>
/// Adapts an in-process packet-handler host to the same sequenced Logging
/// session contract used by capture IPC.
/// </summary>
public sealed class LoggingHostSession
{
    private readonly object _sync = new();
    private readonly LoggingSessionService _service;
    private long _latestSequence;

    public LoggingHostSession(DateTimeOffset? startedAt = null)
    {
        _service = new LoggingSessionService(startedAt);
    }

    public LoggingSessionSnapshot Current
    {
        get
        {
            lock (_sync)
            {
                return _service.Current;
            }
        }
    }

    public LoggingSessionSnapshot SetItemCatalog(
        ItemCatalog itemCatalog,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.SetItemCatalog(itemCatalog, observedAt);
        }
    }

    public LoggingSessionSnapshot SetWorldCatalog(
        WorldCatalog worldCatalog,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.SetWorldCatalog(worldCatalog, observedAt);
        }
    }

    public LoggingSessionSnapshot SetCulture(
        string? cultureName,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.SetCulture(cultureName, observedAt);
        }
    }

    public LoggingSessionSnapshot SetTrackingOptions(
        LoggingTrackingOptions options,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.SetTrackingOptions(options, observedAt);
        }
    }

    public LoggingSessionSnapshot SetFilters(
        LoggingFilterOptions filters,
        string? searchText = null,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.SetFilters(filters, searchText, observedAt);
        }
    }

    public LoggingSessionSnapshot Record(TrackingLoggingEvent loggingEvent)
    {
        ArgumentNullException.ThrowIfNull(loggingEvent);
        lock (_sync)
        {
            return _service.Record(loggingEvent with
            {
                Sequence = ++_latestSequence
            });
        }
    }

    public LoggingSessionSnapshot Refresh(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.Refresh(observedAt);
        }
    }

    public LoggingSessionSnapshot Reset(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return _service.Reset(observedAt);
        }
    }

    public string ExportCsv()
    {
        lock (_sync)
        {
            return _service.ExportCsv();
        }
    }

    public string ExportJson(DateTimeOffset? exportedAt = null)
    {
        lock (_sync)
        {
            return _service.ExportJson(exportedAt);
        }
    }
}
