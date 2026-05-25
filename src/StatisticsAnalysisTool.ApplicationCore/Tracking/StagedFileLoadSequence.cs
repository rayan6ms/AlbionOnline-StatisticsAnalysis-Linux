using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum StagedFileLoadEvent { DeletedIncomplete, PromotedReady, DeletedBadReady, LoadedCurrent, ReturnedDefault }

/// <summary>Current FileController load/recovery body. Callers share their source file lock and own paths/read/logging.</summary>
public static class StagedFileLoadSequence
{
    public static async Task<T> LoadAsync<T>(string path, Func<string, SemaphoreSlim> getFileLock,
        Func<string, Task<(bool Ok, T Value)>> tryLoad, Action<StagedFileLoadEvent, string> report,
        Func<T, bool>? validate = null) where T : new()
    {
        var fileLock = getFileLock(path);
        await fileLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var tmp = path + ".tmp"; var ready = path + ".ready";
            if (File.Exists(tmp)) { SafeDelete(tmp); report(StagedFileLoadEvent.DeletedIncomplete, path); }
            if (File.Exists(ready))
            {
                var (ok, value) = await tryLoad(ready).ConfigureAwait(false);
                if (ok && (validate is null || validate(value)))
                {
                    File.Move(ready, path, overwrite: true); report(StagedFileLoadEvent.PromotedReady, path); return value;
                }
                SafeDelete(ready); report(StagedFileLoadEvent.DeletedBadReady, path);
            }
            if (File.Exists(path))
            {
                var (ok, value) = await tryLoad(path).ConfigureAwait(false);
                if (ok && (validate is null || validate(value))) { report(StagedFileLoadEvent.LoadedCurrent, path); return value; }
            }
            report(StagedFileLoadEvent.ReturnedDefault, path); return new T();
        }
        finally { fileLock.Release(); }
    }
    private static void SafeDelete(string path) { try { File.Delete(path); } catch { /* Current source ignores cleanup failures. */ } }
}

/// <summary>Caller-shared instance; preserve source full-path/OrdinalIgnoreCase lock keys without changing filesystem path spelling.</summary>
public sealed class StagedFileLoadLocks
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    public SemaphoreSlim Get(string path) => _locks.GetOrAdd(Path.GetFullPath(path), _ => new(1, 1));
}

public static class StagedFileRead
{
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public static async Task<(bool Ok, T Value)> TryLoadAsync<T>(string path)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var value = await JsonSerializer.DeserializeAsync<T>(stream, Options).ConfigureAwait(false);
            return (value is not null, value!);
        }
        catch { return (false, default!); } // Source read/deserialize failures return defaults; directory/promotion errors still propagate.
    }
}
