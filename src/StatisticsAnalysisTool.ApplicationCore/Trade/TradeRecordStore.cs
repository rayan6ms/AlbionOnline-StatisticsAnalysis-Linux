using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum TradeRecordLoadStatus
{
    Missing,
    Loaded,
    RecoveredTemporaryFile,
    CorruptPrimary,
    Failed
}

public enum TradeRecordSaveStatus
{
    Saved,
    Failed
}

public sealed record TradeRecordStoreLoadResult(
    IReadOnlyList<TradeRecord> Records,
    TradeRecordLoadStatus Status,
    int DuplicateCount = 0,
    bool MigratedLegacyProperties = false,
    string? CorruptBackupPath = null,
    string? ErrorMessage = null);

public sealed record TradeRecordStoreSaveResult(
    TradeRecordSaveStatus Status,
    string? ErrorMessage = null);

public sealed class TradeRecordStore
{
    private const int BufferSize = 65_536;
    private static readonly UTF8Encoding Utf8WithoutBom =
        new(encoderShouldEmitUTF8Identifier: false);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim>
        PathGates = new(GetPathComparer());
    private readonly SemaphoreSlim _gate;

    public TradeRecordStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
        _gate = PathGates.GetOrAdd(FilePath, _ => new SemaphoreSlim(1, 1));
    }

    public string FilePath { get; }

    public string TemporaryFilePath => FilePath + ".tmp";

    public async Task<TradeRecordStoreLoadResult> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsurePrivateDirectory();

            if (File.Exists(TemporaryFilePath))
            {
                var temporary = await TryDecodeAsync(
                        TemporaryFilePath,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (temporary.Result is not null)
                {
                    try
                    {
                        File.Move(
                            TemporaryFilePath,
                            FilePath,
                            overwrite: true);
                        RestrictFile(FilePath);
                    }
                    catch (Exception ex) when (IsFileSystemError(ex))
                    {
                        return FailedLoad(ex);
                    }

                    return CreateLoadResult(
                        temporary.Result,
                        TradeRecordLoadStatus.RecoveredTemporaryFile);
                }

                if (temporary.Error is not JsonException)
                {
                    return FailedLoad(temporary.Error!);
                }

                try
                {
                    File.Delete(TemporaryFilePath);
                }
                catch (Exception ex) when (IsFileSystemError(ex))
                {
                    return FailedLoad(ex);
                }
            }

            if (!File.Exists(FilePath))
            {
                return new TradeRecordStoreLoadResult(
                    [],
                    TradeRecordLoadStatus.Missing);
            }

            var primary = await TryDecodeAsync(FilePath, cancellationToken)
                .ConfigureAwait(false);
            if (primary.Result is not null)
            {
                try
                {
                    RestrictFile(FilePath);
                }
                catch (Exception ex) when (IsFileSystemError(ex))
                {
                    return FailedLoad(ex);
                }

                return CreateLoadResult(
                    primary.Result,
                    TradeRecordLoadStatus.Loaded);
            }

            if (primary.Error is not JsonException)
            {
                return FailedLoad(primary.Error!);
            }

            return PreserveCorruptPrimary(primary.Error);
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return FailedLoad(ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TradeRecordStoreSaveResult> SaveAsync(
        IEnumerable<TradeRecord>? records,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var validTemporaryFile = false;
        try
        {
            EnsurePrivateDirectory();
            var primaryProtection = await ProtectMalformedPrimaryAsync(
                    cancellationToken)
                .ConfigureAwait(false);
            if (primaryProtection is not null)
            {
                return primaryProtection;
            }

            var initiallyEncoded = TradeRecordCodec.Serialize(records);
            var canonicalRecords = TradeRecordCodec
                .Deserialize(initiallyEncoded)
                .Records;
            var content = Utf8WithoutBom.GetBytes(
                TradeRecordCodec.Serialize(canonicalRecords));

            await using (var stream = new FileStream(
                             TemporaryFilePath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             FileOptions.Asynchronous
                             | FileOptions.SequentialScan))
            {
                await stream.WriteAsync(content, cancellationToken)
                    .ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            RestrictFile(TemporaryFilePath);
            var validation = await TryDecodeAsync(
                    TemporaryFilePath,
                    cancellationToken)
                .ConfigureAwait(false);
            if (validation.Result is null)
            {
                return FailedSave(validation.Error);
            }

            validTemporaryFile = true;
            File.Move(TemporaryFilePath, FilePath, overwrite: true);
            RestrictFile(FilePath);
            return new TradeRecordStoreSaveResult(
                TradeRecordSaveStatus.Saved);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (
            IsFileSystemError(ex) || ex is JsonException)
        {
            return FailedSave(ex);
        }
        finally
        {
            if (!validTemporaryFile)
            {
                TryDelete(TemporaryFilePath);
            }

            _gate.Release();
        }
    }

    private async Task<TradeRecordStoreSaveResult?>
        ProtectMalformedPrimaryAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        var primary = await TryDecodeAsync(FilePath, cancellationToken)
            .ConfigureAwait(false);
        if (primary.Result is not null)
        {
            return null;
        }

        if (primary.Error is not JsonException)
        {
            return FailedSave(primary.Error);
        }

        var preserved = PreserveCorruptPrimary(primary.Error);
        return preserved.Status == TradeRecordLoadStatus.CorruptPrimary
            ? null
            : new TradeRecordStoreSaveResult(
                TradeRecordSaveStatus.Failed,
                preserved.ErrorMessage);
    }

    private TradeRecordStoreLoadResult PreserveCorruptPrimary(
        Exception? parseError)
    {
        try
        {
            var backupPath = CreateCorruptBackupPath();
            File.Move(FilePath, backupPath, overwrite: false);
            RestrictFile(backupPath);
            return new TradeRecordStoreLoadResult(
                [],
                TradeRecordLoadStatus.CorruptPrimary,
                CorruptBackupPath: backupPath,
                ErrorMessage: parseError?.Message);
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            return FailedLoad(ex);
        }
    }

    private string CreateCorruptBackupPath()
    {
        var basePath = $"{FilePath}.corrupt."
                       + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var path = basePath;
        var suffix = 1;
        while (File.Exists(path) || Directory.Exists(path))
        {
            path = $"{basePath}.{suffix++}";
        }

        return path;
    }

    private static TradeRecordStoreLoadResult CreateLoadResult(
        TradeRecordDecodeResult decoded,
        TradeRecordLoadStatus status)
    {
        return new TradeRecordStoreLoadResult(
            decoded.Records,
            status,
            decoded.DuplicateCount,
            decoded.MigratedLegacyProperties);
    }

    private static async Task<DecodeAttempt> TryDecodeAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            var json = await File.ReadAllTextAsync(
                    path,
                    Utf8WithoutBom,
                    cancellationToken)
                .ConfigureAwait(false);
            return new DecodeAttempt(TradeRecordCodec.Deserialize(json), null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (
            IsFileSystemError(ex) || ex is JsonException)
        {
            return new DecodeAttempt(null, ex);
        }
    }

    private void EnsurePrivateDirectory()
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                directory,
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute);
        }
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static bool IsFileSystemError(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException;
    }

    private static TradeRecordStoreLoadResult FailedLoad(Exception error)
    {
        return new TradeRecordStoreLoadResult(
            [],
            TradeRecordLoadStatus.Failed,
            ErrorMessage: error.Message);
    }

    private static TradeRecordStoreSaveResult FailedSave(Exception? error)
    {
        return new TradeRecordStoreSaveResult(
            TradeRecordSaveStatus.Failed,
            error?.Message ?? "The temporary trade file could not be validated.");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
        }
    }

    private static StringComparer GetPathComparer()
    {
        return OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
    }

    private sealed record DecodeAttempt(
        TradeRecordDecodeResult? Result,
        Exception? Error);
}
