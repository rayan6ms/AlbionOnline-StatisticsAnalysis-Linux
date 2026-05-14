using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

/// <summary>Dormant fixed server/catalog owner. Caller supplies acquisition quiescence; the source file write itself has no cancellation or flush-to-disk guarantee.</summary>
public sealed class CurrentEstimatedPriceSaveParticipant
{
    private readonly CurrentEstimatedMarketValueHost _host;
    private readonly Func<bool> _isReady;
    private readonly Func<string> _filename;
    private readonly StagedFileLoadLocks _locks;
    private readonly Action<StagedFileSaveEvent, string, Exception?> _report;
    private readonly Action _saved;
    public CurrentEstimatedPriceSaveParticipant(IsolatedServerUserDataPaths paths, CurrentEstimatedMarketValueHost host,
        Func<bool> isReady, Func<string> filename, StagedFileLoadLocks locks,
        Action<StagedFileSaveEvent, string, Exception?> report, Action saved)
    {
        ArgumentNullException.ThrowIfNull(paths); ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(isReady);
        ArgumentNullException.ThrowIfNull(filename); ArgumentNullException.ThrowIfNull(locks); ArgumentNullException.ThrowIfNull(report); ArgumentNullException.ThrowIfNull(saved);
        if (host.Scope is null || host.Catalog is null || !ServerUserDataSwitchSequence.IsKnown(host.Scope.Server)
            || paths.ForServer(host.Scope.Server) != host.Scope) throw new ArgumentException("Supply the price owner in its isolated server scope.", nameof(host));
        _host = host; _isReady = isReady; _filename = filename; _locks = locks; _report = report; _saved = saved;
    }
    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await _host.SaveAsync(() =>
        {
            if (!_isReady()) return false;
            Directory.CreateDirectory(_host.Scope.Directory); return true;
        }, () =>
        {
            var filename = _filename();
            if (string.IsNullOrWhiteSpace(filename) || filename is "." or ".." || Path.GetFileName(filename) != filename)
                throw new ArgumentException("Supply a price filename inside the isolated server directory.");
            return Path.Combine(_host.Scope.Directory, filename);
        }, (values, path) => StagedFileSaveSequence.SaveAsync(values, path, _locks.Get, _report), _saved);
        return result == true;
    }
    /// <summary>Global Linux durability adaptation: false writes fail, while WPF retains its ignored-bool saved-log behavior.</summary>
    public GlobalSaveParticipant GlobalParticipant(Func<CancellationToken, Task> quiesce)
    {
        ArgumentNullException.ThrowIfNull(quiesce);
        return new(async (_, token) => Require(await SaveAsync(token)), quiesce,
            async (_, token) => Require(await SaveAsync(token)));
    }
    private static void Require(bool saved)
    { if (!saved) throw new SessionSaveIncompleteException("Estimated market value"); }
}
