using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record GatheringPendingResume(string CharacterName, long LoginSequence);
public enum GatheringSaveReason { Cadence, Manual, MapCallback, Shutdown }
public sealed record GatheringSaveImage(GatheringSaveReason Reason, DateTime SavedAtUtc, long CompletedCalls, string RowsJson);
public sealed record GatheringReplayStorageState
{
    public int Version { get; init; } = 1;
    public Guid Revision { get; init; }
    public AlbionServerLocation Server { get; init; }
    public GatheringSessionReplayCheckpoint Replay { get; init; } = new(null, 0, 0, 0, [], null, 0, 0, false, false);
    public IReadOnlyList<GatheringRowProof> RowProofs { get; init; } = [];
    public string RowsHash { get; init; } = string.Empty;
    public bool NeedsReplayBaseline { get; init; }
    public bool HasIncompleteContext { get; init; }
    public GatheringPendingResume? ResumeAfterRecovery { get; init; }
    public GatheringPriceCheckpoint Prices { get; init; } = new();
    public long CompletedMutationCalls { get; init; }
    public int PendingSaveCalls { get; init; }
    public GatheringSaveImage? LastSaveImage { get; init; }
}
public sealed record GatheringStoreLoadResult(IReadOnlyList<GatheringSessionRow> Rows,
    GatheringReplayStorageState? State, string? Error = null);
public sealed record GatheringStoreWriteResult(bool Succeeded, string? Error = null);
public interface IGatheringSessionRecordStore
{
    AlbionServerLocation Server { get; }
    Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default);
    Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows,
        GatheringReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default);
}

/// <summary>Explicit isolated directory; never enumerates or migrates old Linux gathering.json.</summary>
public sealed class GatheringSessionRecordStore : IGatheringSessionRecordStore
{
    internal const string RowsName = "Gathering.json";
    internal const string StateName = "gathering-replay-v1.json";
    internal const string JournalName = "gathering-transaction-v1.json";
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate;
    private readonly Action<string>? _beforeWrite;
    public string DirectoryPath { get; }
    public AlbionServerLocation Server { get; }
    public GatheringSessionRecordStore(string directory, AlbionServerLocation server) : this(directory, server, null) { }
    internal GatheringSessionRecordStore(string directory, AlbionServerLocation server, Action<string>? beforeWrite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!AlbionServerDetectionStateMachine.IsKnown(server)) throw new ArgumentOutOfRangeException(nameof(server));
        DirectoryPath = Path.GetFullPath(directory); Server = server; _beforeWrite = beforeWrite;
        _gate = Gates.GetOrAdd(DirectoryPath, _ => new(1, 1));
    }
    public async Task<GatheringStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { EnsureDirectory(); using var held = Lock(); Recover(); return LoadCore(); }
        catch (Exception ex) when (StorageError(ex)) { return new([], null, ex.Message); }
        finally { _gate.Release(); }
    }
    public async Task<GatheringStoreWriteResult> CommitAsync(IReadOnlyList<GatheringSessionRow> rows,
        GatheringReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Journal? journal = null;
        FileStream? held = null;
        try
        {
            EnsureDirectory(); held = Lock(); Recover();
            var loaded = LoadCore();
            if ((loaded.State?.Revision ?? Guid.Empty) != expectedRevision)
                return new(false, "Gathering storage changed; reload before saving.");
            Validate(state, rows);
            if (state.Revision == expectedRevision) return new(false, "A save must use a new Gathering revision.");
            var bytes = Encoding.UTF8.GetBytes(GatheringSessionRecordCodec.Serialize(rows));
            state = state with { RowsHash = Hash(rows) };
            journal = new(state.Revision, Read(RowsName), Read(StateName));
            Write(JournalName, JsonSerializer.SerializeToUtf8Bytes(journal));
            cancellationToken.ThrowIfCancellationRequested(); _beforeWrite?.Invoke(RowsName); Write(RowsName, bytes);
            cancellationToken.ThrowIfCancellationRequested(); _beforeWrite?.Invoke(StateName);
            cancellationToken.ThrowIfCancellationRequested();
            Write(StateName, JsonSerializer.SerializeToUtf8Bytes(state, GatheringSessionRecordCodec.JsonOptions));
            journal = null;
            try { File.Delete(PathFor(JournalName)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return new(true);
        }
        catch (Exception ex) when (StorageError(ex) || ex is OperationCanceledException)
        {
            if (journal is not null)
            {
                try { Recover(); }
                catch (Exception recovery) when (StorageError(recovery)) { return new(false, $"{ex.Message} Recovery pending: {recovery.Message}"); }
            }
            if (ex is OperationCanceledException) throw;
            return new(false, ex.Message);
        }
        finally { held?.Dispose(); _gate.Release(); }
    }
    private GatheringStoreLoadResult LoadCore()
    {
        var ready = Read(RowsName + ".ready");
        var bytes = ready ?? Read(RowsName);
        var rows = bytes is null ? [] : GatheringSessionRecordCodec.Deserialize(Encoding.UTF8.GetString(bytes));
        var stateBytes = Read(StateName);
        var state = stateBytes is null ? null : JsonSerializer.Deserialize<GatheringReplayStorageState>(stateBytes,
            GatheringSessionRecordCodec.JsonOptions) ?? throw new JsonException("Missing Gathering state.");
        if (state is not null)
        {
            Validate(state, rows);
            if (bytes is null || state.RowsHash != Hash(rows)) throw new JsonException("Gathering rows disagree with replay metadata.");
        }
        if (ready is not null) { Write(RowsName, ready); File.Delete(PathFor(RowsName + ".ready")); }
        return new(rows, state);
    }
    private void Validate(GatheringReplayStorageState state, IReadOnlyList<GatheringSessionRow> rows)
    {
        GatheringSessionRecordCodec.Validate(rows);
        if (state.Version != 1 || state.Server != Server || state.Revision == Guid.Empty || state.Replay is null || state.RowProofs is null
            || state.RowProofs.Count != rows.Count || state.RowProofs.Any(x => x is null || x.RowId == Guid.Empty
                || x.ResourceBoundarySequence < 0 || !x.IsClosed && !x.ObjectId.HasValue
                || x.CaptureStartedAt is null && (!x.IsClosed || x.ObjectId.HasValue))
            || state.RowProofs.Select(x => x.RowId).Distinct().Count() != rows.Count
            || state.NeedsReplayBaseline && state.Replay.CaptureStartedAt is not null
            || state.ResumeAfterRecovery is { } resume && (string.IsNullOrWhiteSpace(resume.CharacterName)
                || resume.LoginSequence <= 0 || resume.LoginSequence > state.Replay.LastLifecycleSequence
                || state.Replay.LastLifecycleWasLogout)) throw new JsonException("Invalid Gathering replay metadata.");
        try { new GatheringSessionReplayService(Server).Restore(state.Replay); }
        catch (ArgumentException ex) { throw new JsonException("Invalid Gathering checkpoint.", ex); }
        if (state.CompletedMutationCalls < 0 || state.Prices is null || state.Prices.LastSequence < 0
            || state.Prices.IsIncomplete && !state.HasIncompleteContext
            || state.Prices.LastCaptureSequence < 0 || state.Prices.Values is null
            || state.Prices.CaptureStartedAt is null && (state.Prices.LastSequence != 0 || state.Prices.LastCaptureSequence != 0)
            || state.Prices.CaptureStartedAt is { } priceCapture && (priceCapture != state.Replay.CaptureStartedAt
                || state.Prices.LastCaptureSequence > state.Replay.LastCaptureSequence)
            || state.Prices.BaselineCaptureStartedAt is { } baseline && (state.Prices.CaptureStartedAt is { } current && baseline > current
                || state.Prices.CaptureStartedAt is null && (state.Replay.CaptureStartedAt is not null
                    || state.Prices.Values.Any(x => x is not null && x.ObservedAt > baseline)))
            || state.Prices.Values.Any(x => x is null || string.IsNullOrWhiteSpace(x.UniqueName)
                || x.MarketValueInternal <= 0 || !Enum.IsDefined(x.Quality))
            || state.Prices.Values.Select(x => (x.UniqueName, x.Quality)).Distinct().Count() != state.Prices.Values.Count)
            throw new JsonException("Invalid Gathering event-time price metadata.");
        if (state.PendingSaveCalls is < 0 or >= Gathering.GatheringSavePolicy.CallLimit
            || state.PendingSaveCalls > state.CompletedMutationCalls
            || state.LastSaveImage is { } image && (!Enum.IsDefined(image.Reason) || image.SavedAtUtc.Kind != DateTimeKind.Utc
                || image.CompletedCalls < 0 || image.CompletedCalls > state.CompletedMutationCalls))
            throw new JsonException("Invalid Gathering save policy metadata.");
        if (state.LastSaveImage is { } saved) GatheringSessionRecordCodec.Deserialize(saved.RowsJson);
        for (var i = 0; i < rows.Count; i++)
        {
            if (state.RowProofs[i].CaptureStartedAt is null) continue; // imported, closed rows have no live proof
            var owner = state.Replay.Sessions.FirstOrDefault(x => x.Id == rows[i].SessionId);
            if (owner is null || owner.CharacterName != rows[i].CharacterName)
                throw new JsonException("Gathering row proof does not match its session owner.");
        }
    }
    private void Recover()
    {
        var bytes = Read(JournalName); if (bytes is null) return;
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty(nameof(Journal.RowsBefore), out _)
            || !document.RootElement.TryGetProperty(nameof(Journal.StateBefore), out _))
            throw new JsonException("Incomplete Gathering transaction journal.");
        var journal = JsonSerializer.Deserialize<Journal>(bytes) ?? throw new JsonException("Invalid Gathering journal.");
        if (journal.Revision == Guid.Empty) throw new JsonException("Invalid Gathering journal revision.");
        var originalRows = journal.RowsBefore is null ? [] : GatheringSessionRecordCodec.Deserialize(Encoding.UTF8.GetString(journal.RowsBefore));
        if (journal.StateBefore is not null)
        {
            var originalState = JsonSerializer.Deserialize<GatheringReplayStorageState>(journal.StateBefore,
                GatheringSessionRecordCodec.JsonOptions) ?? throw new JsonException("Invalid Gathering journal checkpoint.");
            Validate(originalState, originalRows);
            if (journal.RowsBefore is null || originalState.RowsHash != Hash(originalRows) || originalState.Revision == journal.Revision)
                throw new JsonException("Inconsistent Gathering transaction originals.");
        }
        var state = Read(StateName);
        var revision = state is null ? Guid.Empty : JsonSerializer.Deserialize<GatheringReplayStorageState>(state,
            GatheringSessionRecordCodec.JsonOptions)?.Revision ?? Guid.Empty;
        if (revision != journal.Revision)
        { Install(RowsName, journal.RowsBefore); Install(StateName, journal.StateBefore); }
        File.Delete(PathFor(JournalName));
    }
    private void EnsureDirectory()
    {
        for (var parent = new DirectoryInfo(DirectoryPath); parent is not null; parent = parent.Parent)
            if (parent.Exists) RejectLink(parent.FullName);
        Directory.CreateDirectory(DirectoryPath); RejectLink(DirectoryPath);
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    private string PathFor(string name) => Path.Combine(DirectoryPath, name);
    private byte[]? Read(string name)
    {
        var path = PathFor(name); RejectLink(path);
        if (Directory.Exists(path)) throw new IOException($"Expected a Gathering file at {name}.");
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }
    private void Install(string name, byte[]? bytes)
    { if (bytes is not null) Write(name, bytes); else { RejectLink(PathFor(name)); File.Delete(PathFor(name)); } }
    private void Write(string name, byte[] bytes)
    {
        var path = PathFor(name); RejectLink(path);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, Options(FileMode.CreateNew))) { stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private FileStream Lock() { var path = PathFor("gathering-storage.lock"); RejectLink(path); return new(path, Options(FileMode.OpenOrCreate)); }
    private static FileStreamOptions Options(FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }
    private static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null || (File.Exists(path) || Directory.Exists(path))
            && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Gathering storage must not follow symbolic links.");
    }
    internal static string Hash(IReadOnlyList<GatheringSessionRow> rows) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(GatheringSessionRecordCodec.Serialize(rows))));
    private static bool StorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    internal sealed record Journal(Guid Revision, byte[]? RowsBefore, byte[]? StateBefore);
}
