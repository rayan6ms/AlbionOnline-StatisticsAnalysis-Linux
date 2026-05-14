using System.Collections.Concurrent;
using System.Text.Json;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record CurrentGatheringPriceTimelineStoreLoadResult(
    CurrentGatheringPriceTimelineRecovery? Recovery,
    string? Error = null);

public sealed record CurrentGatheringPriceTimelineStoreWriteResult(
    bool Succeeded,
    string? Error = null);

public interface ICurrentGatheringPriceTimelineStore
{
    ServerUserDataScope Scope { get; }
    Task<CurrentGatheringPriceTimelineStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default);
    Task<CurrentGatheringPriceTimelineStoreWriteResult> SaveAsync(
        CurrentGatheringPriceTimelineRecovery recovery,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Private atomic paired-recovery store for CurrentGatheringPriceTimeline inside an explicit server scope.
/// Never enumerates, overwrites malformed primaries, follows symlinks or migrates legacy EstimatedMarketValues.json.
/// </summary>
public sealed class CurrentGatheringPriceTimelineStore : ICurrentGatheringPriceTimelineStore
{
    internal const string StateName = "gathering-price-timeline-v1.json";
    internal const string LockName = "gathering-price-timeline.lock";
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static readonly JsonSerializerOptions JsonOptions = new();

    private readonly SemaphoreSlim _gate;
    private readonly Action<string>? _beforeWrite;

    public ServerUserDataScope Scope { get; }

    public CurrentGatheringPriceTimelineStore(IsolatedServerUserDataPaths paths, AlbionServerLocation server)
        : this(paths, server, null) { }

    internal CurrentGatheringPriceTimelineStore(
        IsolatedServerUserDataPaths paths,
        AlbionServerLocation server,
        Action<string>? beforeWrite)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (!ServerUserDataSwitchSequence.IsKnown(server)) throw new ArgumentOutOfRangeException(nameof(server));
        Scope = paths.ForServer(server);
        _beforeWrite = beforeWrite;
        _gate = Gates.GetOrAdd(Scope.Directory, _ => new(1, 1));
    }

    public async Task<CurrentGatheringPriceTimelineStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(Scope.Directory))
            {
                RejectExistingAncestors(Scope.Directory);
                return new(null);
            }
            EnsureDirectory();
            using var held = Lock();
            var bytes = Read(StateName);
            if (bytes is null) return new(null);
            var recovery = JsonSerializer.Deserialize<CurrentGatheringPriceTimelineRecovery>(bytes, JsonOptions)
                ?? throw new JsonException("Missing Gathering price timeline recovery.");
            ValidateEnvelope(recovery);
            return new(recovery);
        }
        catch (Exception ex) when (StorageError(ex)) { return new(null, ex.Message); }
        finally { _gate.Release(); }
    }

    public async Task<CurrentGatheringPriceTimelineStoreWriteResult> SaveAsync(
        CurrentGatheringPriceTimelineRecovery recovery,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recovery);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateEnvelope(recovery);
            EnsureDirectory();
            using var held = Lock();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(recovery, JsonOptions);
            cancellationToken.ThrowIfCancellationRequested();
            _beforeWrite?.Invoke(StateName);
            WriteAtomic(StateName, bytes);
            return new(true);
        }
        catch (Exception ex) when (StorageError(ex)) { return new(false, ex.Message); }
        finally { _gate.Release(); }
    }

    private void ValidateEnvelope(CurrentGatheringPriceTimelineRecovery recovery)
    {
        if (recovery.ContractVersion != CurrentEstimatedPriceIngress.ContractVersion
            || recovery.Scope != Scope
            || string.IsNullOrWhiteSpace(recovery.CatalogFingerprint)
            || recovery.Checkpoint is not { } cp
            || cp.LastSequence < 0 || cp.LastEventCaptureSequence < 0 || cp.LastSnapshotCaptureSequence < 0
            || cp.LastSequence > Math.Max(cp.LastEventCaptureSequence, cp.LastSnapshotCaptureSequence)
            || cp.CaptureStartedAt is null && (cp.LastSequence != 0 || cp.LastEventCaptureSequence != 0 || cp.LastSnapshotCaptureSequence != 0)
            || recovery.RetainedHistoryFromCaptureSequence < 0
            || recovery.FirstGapCaptureSequence is < 0
            || recovery.FirstGapCaptureSequence is not null && cp.Gaps == CurrentPriceReplayGap.None
            || recovery.BaseValues is null || recovery.BaseItemAssignments is null || recovery.Mutations is null
            || recovery.BaseValues.Any(v => v is null || v.Values is null || v.Values.Any(r => r is null))
            || recovery.BaseItemAssignments.Any(a => a is null)
            || recovery.Mutations.Any(m => m is null || m.Values is null || m.Values.Any(r => r is null)))
            throw new JsonException("Invalid Gathering price timeline recovery metadata.");
    }

    private void EnsureDirectory()
    {
        RejectExistingAncestors(Scope.Directory);
        Directory.CreateDirectory(Scope.Directory);
        RejectLink(Scope.Directory);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(Scope.Directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void RejectExistingAncestors(string directoryPath)
    {
        for (var parent = new DirectoryInfo(directoryPath); parent is not null; parent = parent.Parent)
            if (parent.Exists) RejectLink(parent.FullName);
    }

    private string PathFor(string name) => Path.Combine(Scope.Directory, name);

    private byte[]? Read(string name)
    {
        var path = PathFor(name);
        RejectLink(path);
        if (Directory.Exists(path)) throw new IOException($"Expected a Gathering price timeline file at {name}.");
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private void WriteAtomic(string name, byte[] bytes)
    {
        var path = PathFor(name);
        RejectLink(path);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, Options(FileMode.CreateNew)))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private FileStream Lock()
    {
        var path = PathFor(LockName);
        RejectLink(path);
        return new(path, Options(FileMode.OpenOrCreate));
    }

    private static FileStreamOptions Options(FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }

    private static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null || (File.Exists(path) || Directory.Exists(path))
            && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Gathering price timeline storage must not follow symbolic links.");
    }

    private static bool StorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
}
