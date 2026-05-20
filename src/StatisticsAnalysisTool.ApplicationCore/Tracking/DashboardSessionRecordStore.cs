using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DashboardReplayStorageState
{
    public int Version { get; init; } = 1;
    public Guid Revision { get; init; }
    public AlbionServerLocation Server { get; init; }
    public Guid? SelectedSessionId { get; init; }
    public CharacterSessionReplayCheckpoint Replay { get; init; } = new(null, 0, [], [], false, false);
    public Dictionary<Guid, string> RecordHashes { get; init; } = [];
    public bool HasIncompleteContext { get; init; }
    public bool NeedsReplayBaseline { get; init; }
    public CharacterTrackingSession? ResumeAfterRecovery { get; init; }
}

public sealed record DashboardSessionStoreLoadResult(
    IReadOnlyList<DashboardSessionRecordFile> Files,
    DashboardReplayStorageState? State,
    string? Error = null);

public sealed record DashboardSessionStoreWriteResult(bool Succeeded, string? Error = null);

public interface IDashboardSessionRecordStore
{
    AlbionServerLocation Server { get; }
    Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default);
    Task<DashboardSessionStoreWriteResult> CommitAsync(
        IReadOnlyList<DashboardSessionRecordFile> files, DashboardReplayStorageState state,
        Guid expectedRevision, CancellationToken cancellationToken = default);
}

/// <summary>Explicit-path, server-scoped Windows session files plus a portable replay checkpoint.</summary>
public sealed class DashboardSessionRecordStore : IDashboardSessionRecordStore
{
    internal const string StateName = "dashboard-replay-v1.json";
    internal const string JournalName = "dashboard-transaction-v1.json";
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate;
    private readonly Action<string>? _beforeCommitFile;

    public DashboardSessionRecordStore(string directory, AlbionServerLocation server)
        : this(directory, server, null) { }

    // Deterministic I/O-failure/cancellation seam for transaction verification.
    internal DashboardSessionRecordStore(string directory, AlbionServerLocation server, Action<string>? beforeCommitFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (server is not (AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe))
            throw new ArgumentOutOfRangeException(nameof(server));
        DirectoryPath = Path.GetFullPath(directory);
        Server = server;
        _gate = Gates.GetOrAdd(DirectoryPath, _ => new(1, 1));
        _beforeCommitFile = beforeCommitFile;
    }

    public string DirectoryPath { get; }
    public AlbionServerLocation Server { get; }

    public async Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureDirectory();
            using var processLock = AcquireProcessLock();
            RecoverJournal();
            return LoadCore();
        }
        catch (Exception ex) when (IsStorageError(ex)) { return new([], null, ex.Message); }
        finally { _gate.Release(); }
    }

    public async Task<DashboardSessionStoreWriteResult> CommitAsync(
        IReadOnlyList<DashboardSessionRecordFile> files, DashboardReplayStorageState state,
        Guid expectedRevision, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        StoreJournal? journal = null;
        FileStream? processLock = null;
        try
        {
            EnsureDirectory();
            processLock = AcquireProcessLock();
            RecoverJournal();
            var loaded = LoadCore();
            if (loaded.Error is not null) return new(false, loaded.Error);
            if ((loaded.State?.Revision ?? Guid.Empty) != expectedRevision)
                return new(false, "Dashboard storage changed; reload before saving.");
            ValidateState(state);
            if (state.Revision == expectedRevision) return new(false, "A save must use a new Dashboard revision.");
            if (files is null || files.Any(x => !DashboardSessionRecordCodec.IsValid(x))
                || files.Select(x => x.Session.Id).Distinct().Count() != files.Count)
                return new(false, "Invalid or duplicate Dashboard session files.");
            var desired = files.ToDictionary(x => x.Session.Id, DashboardSessionRecordCodec.Clone);
            if (desired.Values.Any(x => x.Session.ServerLocation != Server)
                || !desired.Keys.ToHashSet().SetEquals(state.Replay.DashboardSessions.Select(x => x.Id)))
                return new(false, "Dashboard files do not match the server/session checkpoint.");

            foreach (var session in state.Replay.DashboardSessions)
            {
                if (desired[session.Id].Session.ToSession() != session)
                    return new(false, "Dashboard file metadata does not match the replay checkpoint.");
            }

            var changes = new Dictionary<string, byte[]?>();
            foreach (var file in desired.Values)
                changes[DashboardSessionRecordCodec.GetFileName(file.Session.Id, file.Session.StartedAtUtc)] =
                    Encoding.UTF8.GetBytes(DashboardSessionRecordCodec.Serialize(file));
            // Collapse duplicate-ID files and remove expired/deleted sessions.
            // Legacy Stats.json and the preserved Linux histories are never enumerated.
            foreach (var name in SessionNames())
                if (!changes.ContainsKey(name)) changes[name] = null;

            state = state with { RecordHashes = desired.ToDictionary(x => x.Key, x => Hash(x.Value)) };
            changes[StateName] = JsonSerializer.SerializeToUtf8Bytes(state, DashboardSessionRecordCodec.JsonOptions);
            var originals = new Dictionary<string, byte[]?>();
            foreach (var (name, content) in changes.ToArray())
            {
                var before = ReadBytesIfPresent(name);
                if (Equal(before, content)) { changes.Remove(name); continue; }
                originals[name] = before;
            }

            if (changes.Count == 0) return new(true);
            journal = new(state.Revision, originals);
            WriteAtomic(JournalName, JsonSerializer.SerializeToUtf8Bytes(journal));
            // The checkpoint is the commit marker and must be installed last.
            foreach (var (name, content) in changes.Where(x => x.Key != StateName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                _beforeCommitFile?.Invoke(name);
                Install(name, content);
            }
            cancellationToken.ThrowIfCancellationRequested();
            Install(StateName, changes[StateName]);
            journal = null; // committed; a leftover journal is cleanup, never rollback
            TryRemoveJournal();
            return new(true);
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is OperationCanceledException)
        {
            string? rollbackError = null;
            if (journal is not null)
            {
                try { RecoverJournal(); }
                catch (Exception rollback) when (IsStorageError(rollback)) { rollbackError = rollback.Message; }
            }
            if (ex is OperationCanceledException && rollbackError is null) throw;
            return new(false, ex.Message + (rollbackError is null ? "" : $" Recovery pending: {rollbackError}"));
        }
        finally { processLock?.Dispose(); _gate.Release(); }
    }

    private DashboardSessionStoreLoadResult LoadCore()
    {
        var files = new Dictionary<Guid, DashboardSessionRecordFile>();
        var recoveries = new List<(string Name, string Ready, DashboardSessionRecordFile File)>();
        foreach (var name in SessionNames())
        {
            // .ready is a completed Windows write; .tmp alone is uncommitted.
            var ready = name + ".ready";
            var source = File.Exists(FullPath(ready)) ? ready : name;
            var file = DashboardSessionRecordCodec.Deserialize(ReadText(source));
            if (file.Session.ServerLocation != Server) throw new JsonException("Dashboard file belongs to another server.");
            if (!name.StartsWith($"statistics-{file.Session.Id:N}-", StringComparison.OrdinalIgnoreCase))
                throw new JsonException("Dashboard file name does not match its session ID.");
            if (source == ready)
                recoveries.Add((name, ready, file));
            files[file.Session.Id] = file;
        }

        var stateBytes = ReadBytesIfPresent(StateName);
        DashboardReplayStorageState? state = null;
        if (stateBytes is not null)
        {
            state = JsonSerializer.Deserialize<DashboardReplayStorageState>(stateBytes, DashboardSessionRecordCodec.JsonOptions)
                ?? throw new JsonException("Missing Dashboard replay state.");
            ValidateState(state);
            if (!files.Keys.ToHashSet().SetEquals(state.RecordHashes.Keys)
                || files.Any(x => Hash(x.Value) != state.RecordHashes[x.Key]))
                throw new JsonException("Dashboard files and replay checkpoint differ; refusing to guess a baseline.");
            if (!files.Keys.ToHashSet().SetEquals(state.Replay.DashboardSessions.Select(x => x.Id))
                || state.Replay.DashboardSessions.Any(x => files[x.Id].Session.ToSession() != x))
                throw new JsonException("Dashboard session metadata and replay checkpoint differ.");
        }
        // Validate the complete generation before promoting a completed write.
        foreach (var (name, ready, file) in recoveries)
        {
            WriteAtomic(name, Encoding.UTF8.GetBytes(DashboardSessionRecordCodec.Serialize(file)));
            File.Delete(FullPath(ready));
        }
        return new(files.Values.ToArray(), state);
    }

    private void ValidateState(DashboardReplayStorageState state)
    {
        if (state is null || state.Version != 1 || state.Revision == Guid.Empty || state.Server != Server
            || !CharacterSessionReplayService.IsValidCheckpoint(state.Replay)
            || state.RecordHashes is null
            || state.Replay.DashboardSessions.Any(x => x.Server != Server)
            || state.Replay.GatheringSessions.Any(x => x.Server != Server)
            || state.ResumeAfterRecovery is { } resume && (resume.Server != Server
                || !DashboardSessionRecordCodec.IsValidIdentity(resume.Id, resume.StartedAtUtc, resume.Server))
            || state.NeedsReplayBaseline && state.Replay.CaptureStartedAt is not null)
            throw new JsonException("Invalid or incompatible Dashboard replay state.");
    }

    private IEnumerable<string> SessionNames() => Directory.EnumerateFiles(DirectoryPath, "statistics-*.json*")
        .Select(Path.GetFileName).OfType<string>()
        .Where(x => x.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || x.EndsWith(".json.ready", StringComparison.OrdinalIgnoreCase))
        .Select(x => x.EndsWith(".ready", StringComparison.OrdinalIgnoreCase) ? x[..^6] : x)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

    private void RecoverJournal()
    {
        var bytes = ReadBytesIfPresent(JournalName);
        if (bytes is null) return;
        var journal = JsonSerializer.Deserialize<StoreJournal>(bytes)
            ?? throw new JsonException("Invalid Dashboard transaction journal.");
        if (journal.Revision == Guid.Empty || journal.Originals is null || !journal.Originals.ContainsKey(StateName))
            throw new JsonException("Invalid Dashboard transaction journal.");
        foreach (var name in journal.Originals.Keys)
            if (name != StateName && (!name.StartsWith("statistics-", StringComparison.Ordinal)
                || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(name) != name)) throw new JsonException("Invalid journal file name.");

        var committed = ReadBytesIfPresent(StateName);
        if (committed is null || JsonSerializer.Deserialize<DashboardReplayStorageState>(committed, DashboardSessionRecordCodec.JsonOptions)?.Revision != journal.Revision)
        {
            // No commit marker: restore the complete previous generation.
            foreach (var (name, content) in journal.Originals.Where(x => x.Key != StateName)) Install(name, content);
            Install(StateName, journal.Originals[StateName]);
        }
        File.Delete(FullPath(JournalName));
    }

    private void EnsureDirectory()
    {
        for (var parent = new DirectoryInfo(DirectoryPath); parent is not null; parent = parent.Parent)
            if (parent.Exists) RejectLink(parent.FullName);
        Directory.CreateDirectory(DirectoryPath);
        RejectLink(DirectoryPath);
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(DirectoryPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string FullPath(string name) => Path.Combine(DirectoryPath, name);
    private byte[]? ReadBytesIfPresent(string name)
    {
        var path = FullPath(name);
        if (Directory.Exists(path)) throw new IOException($"Expected a file at {name}.");
        if (!File.Exists(path)) return null;
        RejectLink(path);
        return File.ReadAllBytes(path);
    }
    private string ReadText(string name) => Encoding.UTF8.GetString(ReadBytesIfPresent(name)
        ?? throw new IOException($"Missing Dashboard file {name}."));

    private void Install(string name, byte[]? bytes)
    {
        if (bytes is not null) WriteAtomic(name, bytes);
        else { RejectLinkIfPresent(FullPath(name)); File.Delete(FullPath(name)); }
    }

    private void WriteAtomic(string name, byte[] bytes)
    {
        var path = FullPath(name);
        RejectLinkIfPresent(path);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, PrivateWriteOptions(FileMode.CreateNew)))
            { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private FileStream AcquireProcessLock()
    {
        var path = FullPath("dashboard-storage.lock");
        RejectLinkIfPresent(path);
        return new FileStream(path, PrivateWriteOptions(FileMode.OpenOrCreate));
    }

    private static FileStreamOptions PrivateWriteOptions(FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }

    private void TryRemoveJournal()
    {
        try { File.Delete(FullPath(JournalName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    private static void RejectLinkIfPresent(string path) { if (File.Exists(path) || Directory.Exists(path)) RejectLink(path); }
    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Dashboard storage must not follow symbolic links.");
    }
    private static bool Equal(byte[]? first, byte[]? second) => first is null ? second is null : second is not null && first.AsSpan().SequenceEqual(second);
    internal static string Hash(DashboardSessionRecordFile file) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(DashboardSessionRecordCodec.Serialize(file))));
    private static bool IsStorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    internal sealed record StoreJournal(Guid Revision, Dictionary<string, byte[]?> Originals);
}
