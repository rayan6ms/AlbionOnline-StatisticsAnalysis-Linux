// Frozen complete load/read/helper bodies from upstream v10.0.3/main 3c90f930; explicit neutral path/log hosts.
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;

public sealed class StagedFileLoadReference
{
    private readonly PathHost AppDataPaths = new();
    private readonly LogHost Log;
    public bool Disabled { get => AppDataPaths.Disabled; set => AppDataPaths.Disabled = value; }
    public bool UserData { get => AppDataPaths.UserData; set => AppDataPaths.UserData = value; }
    public StagedFileLoadReference(Action<string> report) { Log = new(report); }
    private sealed class PathHost
    {
        public bool Disabled, UserData = true;
        public string ActiveUserDataServerLocation => "fixture";
        public bool IsDisabledUserDataPath(string path) => Disabled;
        public bool TryGetUserDataServerLocation(string path, out string server) { server = "fixture"; return UserData; }
    }
    private sealed class LogHost(Action<string> report)
    {
        public void Error(Exception error, string message, params object[] values) => report(message);
        public void Debug(string message, params object[] values) => report(message);
        public void Warning(string message, params object[] values) => report(message);
        public void Information(string message, params object[] values) => report(message);
    }
    private const int FileBufferSize = 65536;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public async Task<T> LoadAsync<T>(string path, Func<T, bool> validate = null) where T : new()
    {
        if (AppDataPaths.IsDisabledUserDataPath(path))
        {
            Log.Debug("Skipped user data load because no Albion server is active. Server={Server}, File={File}", AppDataPaths.ActiveUserDataServerLocation, path);
            return new T();
        }

        var fileLock = GetFileLock(path);
        await fileLock.WaitAsync().ConfigureAwait(false);

        try
        {
            EnsureDirectory(path);
            var tmp = GetTmpPath(path);
            var ready = GetReadyPath(path);

            if (File.Exists(tmp))
            {
                SafeDelete(tmp);
                Log.Warning("Deleted incomplete temporary file for {file}.", path);
            }

            if (File.Exists(ready))
            {
                var (ok, value) = await TryLoad<T>(ready).ConfigureAwait(false);
                if (ok && PassesValidation(value, validate))
                {
                    File.Move(ready, path, overwrite: true);
                    Log.Information("Recovered completed temporary file and promoted to {file}.", path);
                    return value!;
                }
                else
                {
                    SafeDelete(ready);
                    Log.Warning("Temporary file recovery failed for {file}, deleted completed temporary file.", path);
                }
            }

            if (File.Exists(path))
            {
                var (ok, value) = await TryLoad<T>(path).ConfigureAwait(false);
                if (ok && PassesValidation(value, validate))
                {
                    LogUserDataLoaded(path);
                    return value!;
                }
            }

            if (AppDataPaths.TryGetUserDataServerLocation(path, out var serverLocation))
            {
                Log.Debug("User data file was not loaded. Returning default. Server={Server}, File={File}", serverLocation, path);
                return new T();
            }

            Log.Warning("Load failed for {file}. Returning default.", path);
            return new T();
        }
        finally
        {
            fileLock.Release();
        }
    }



    public async Task<bool> SaveAsync<T>(T value, string path, Func<T, bool> validate = null)
    {
        if (AppDataPaths.IsDisabledUserDataPath(path))
        {
            Log.Debug("Skipped user data save because no Albion server is active. File={file}", path);
            return false;
        }

        var fileLock = GetFileLock(path);
        await fileLock.WaitAsync().ConfigureAwait(false);

        try
        {
            EnsureDirectory(path);
            if (!PassesValidation(value, validate))
            {
                Log.Warning("Rejected save for {file} (validation failed).", path);
                return false;
            }

            var tmp = GetTmpPath(path);
            var ready = GetReadyPath(path);

            await using (var stream = CreateWriteStream(tmp))
            {
                await JsonSerializer.SerializeAsync(stream, value, JsonOptions).ConfigureAwait(false);
            }

            File.Move(tmp, ready, overwrite: true);
            File.Move(ready, path, overwrite: true);

            Log.Information("Saved {file} via staged swap.", path);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SaveAsync failed for {file}", path);
            return false;
        }
        finally
        {
            fileLock.Release();
        }
    }

    private FileStream CreateWriteStream(string path)
    {
        return new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private async Task<(bool ok, T value)> TryLoad<T>(string file)
    {
        try
        {
            await using var stream = CreateReadStream(file);
            var obj = await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions).ConfigureAwait(false);
            return (obj is not null, obj);
        }
        catch
        {
            return (false, default);
        }
    }

    private SemaphoreSlim GetFileLock(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return FileLocks.GetOrAdd(fullPath, _ => new SemaphoreSlim(1, 1));
    }

    private FileStream CreateReadStream(string path)
    {
        return new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }



    private string GetTmpPath(string path) => path + ".tmp";

    private string GetReadyPath(string path) => path + ".ready";

    private bool PassesValidation<T>(T value, Func<T, bool> validate) => validate == null || validate(value);

    private void EnsureDirectory(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private void LogUserDataLoaded(string path)
    {
        if (AppDataPaths.TryGetUserDataServerLocation(path, out var serverLocation))
        {
            Log.Information("Loaded user data file. Server={Server}, File={File}", serverLocation, path);
        }
    }

    private void SafeDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // ignored
        }
    }


}
