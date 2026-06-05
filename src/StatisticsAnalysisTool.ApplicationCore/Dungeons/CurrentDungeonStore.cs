namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public enum CurrentDungeonLoadStatus
{
    Missing,
    Loaded,
    RecoveredTemporaryFile,
    Malformed
}

public enum CurrentDungeonSaveStatus
{
    Saved,
    Unchanged,
    BlockedByMalformedHistory,
    Failed
}

public sealed record CurrentDungeonLoadResult(
    IReadOnlyList<CurrentDungeonRunRecord> Runs,
    CurrentDungeonLoadStatus Status,
    int ExpiredCount,
    int InvalidCount);

public sealed class CurrentDungeonStore
{
    private const int BufferSize = 65_536;
    private readonly object _sync = new();
    private byte[]? _lastContent;
    private bool _hasMalformedPrimary;

    public CurrentDungeonStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public CurrentDungeonLoadResult Load(DateTime? retentionUtcNow = null)
    {
        lock (_sync)
        {
            var temporaryPath = FilePath + ".tmp";
            if (File.Exists(temporaryPath))
            {
                if (TryReadAndDecode(
                        temporaryPath,
                        retentionUtcNow,
                        out var recovered,
                        out var recoveredBytes))
                {
                    try
                    {
                        EnsureDirectory();
                        File.Move(temporaryPath, FilePath, overwrite: true);
                        RestrictPermissions(FilePath);
                        _lastContent = recoveredBytes;
                        _hasMalformedPrimary = false;
                        return new CurrentDungeonLoadResult(
                            recovered.Runs,
                            CurrentDungeonLoadStatus.RecoveredTemporaryFile,
                            recovered.ExpiredCount,
                            recovered.InvalidCount);
                    }
                    catch (Exception ex) when (
                        ex is IOException or UnauthorizedAccessException)
                    {
                        _hasMalformedPrimary = true;
                        return new CurrentDungeonLoadResult(
                            [],
                            CurrentDungeonLoadStatus.Malformed,
                            0,
                            0);
                    }
                }

                TryDelete(temporaryPath);
            }

            if (!File.Exists(FilePath))
            {
                _lastContent = null;
                _hasMalformedPrimary = false;
                return new CurrentDungeonLoadResult(
                    [],
                    CurrentDungeonLoadStatus.Missing,
                    0,
                    0);
            }

            if (!TryReadAndDecode(
                    FilePath,
                    retentionUtcNow,
                    out var decoded,
                    out var rawBytes))
            {
                _lastContent = null;
                _hasMalformedPrimary = true;
                return new CurrentDungeonLoadResult(
                    [],
                    CurrentDungeonLoadStatus.Malformed,
                    0,
                    0);
            }

            _lastContent = rawBytes;
            _hasMalformedPrimary = false;
            return new CurrentDungeonLoadResult(
                decoded.Runs,
                CurrentDungeonLoadStatus.Loaded,
                decoded.ExpiredCount,
                decoded.InvalidCount);
        }
    }

    public CurrentDungeonSaveStatus Save(
        IEnumerable<CurrentDungeonRunRecord> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var runArray = runs as CurrentDungeonRunRecord[] ?? runs.ToArray();
        var content = CurrentDungeonCodec.Encode(runArray);

        lock (_sync)
        {
            if (_hasMalformedPrimary && runArray.Length == 0)
            {
                return CurrentDungeonSaveStatus.BlockedByMalformedHistory;
            }

            if (_lastContent is not null
                && content.AsSpan().SequenceEqual(_lastContent))
            {
                return CurrentDungeonSaveStatus.Unchanged;
            }

            var temporaryPath = FilePath + ".tmp";
            try
            {
                EnsureDirectory();
                using (var stream = new FileStream(
                           temporaryPath,
                           FileMode.Create,
                           FileAccess.Write,
                           FileShare.None,
                           BufferSize,
                           FileOptions.SequentialScan))
                {
                    stream.Write(content);
                    stream.Flush(flushToDisk: true);
                }

                RestrictPermissions(temporaryPath);
                File.Move(temporaryPath, FilePath, overwrite: true);
                RestrictPermissions(FilePath);
                _lastContent = content;
                _hasMalformedPrimary = false;
                return CurrentDungeonSaveStatus.Saved;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                return CurrentDungeonSaveStatus.Failed;
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }
    }

    private static bool TryReadAndDecode(
        string path,
        DateTime? retentionUtcNow,
        out CurrentDungeonDecodeResult decoded,
        out byte[] rawBytes)
    {
        decoded = new CurrentDungeonDecodeResult([], 0, 0);
        rawBytes = [];
        try
        {
            rawBytes = File.ReadAllBytes(path);
            return CurrentDungeonCodec.TryDecode(
                rawBytes,
                retentionUtcNow,
                out decoded);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void EnsureDirectory()
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
