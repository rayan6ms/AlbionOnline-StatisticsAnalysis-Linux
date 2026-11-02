using Serilog;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.Common;

public static class FileController
{
    private const int FileBufferSize = 65536;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static async Task<T> LoadAsync<T>(string path, Func<T, bool> validate = null) where T : new()
    {
        if (AppDataPaths.IsDisabledUserDataPath(path))
        {
            Log.Debug("Skipped user data load because no Albion server is active. Server={Server}, File={File}", AppDataPaths.ActiveUserDataServerLocation, path);
            return new T();
        }

        return await StagedFileLoadSequence.LoadAsync(path, GetFileLock, TryLoad<T>, (kind, file) =>
        {
            switch (kind)
            {
                case StagedFileLoadEvent.DeletedIncomplete:
                    Log.Warning("Deleted incomplete temporary file for {file}.", file);
                    break;
                case StagedFileLoadEvent.PromotedReady:
                    Log.Information("Recovered completed temporary file and promoted to {file}.", file);
                    break;
                case StagedFileLoadEvent.DeletedBadReady:
                    Log.Warning("Temporary file recovery failed for {file}, deleted completed temporary file.", file);
                    break;
                case StagedFileLoadEvent.LoadedCurrent:
                    LogUserDataLoaded(file);
                    break;
                case StagedFileLoadEvent.ReturnedDefault:
                    if (AppDataPaths.TryGetUserDataServerLocation(file, out var serverLocation))
                        Log.Debug("User data file was not loaded. Returning default. Server={Server}, File={File}", serverLocation, file);
                    else
                        Log.Warning("Load failed for {file}. Returning default.", file);
                    break;
            }
        }, validate).ConfigureAwait(false);
    }

    public static async Task<bool> SaveAsync<T>(T value, string path, Func<T, bool> validate = null)
    {
        if (AppDataPaths.IsDisabledUserDataPath(path))
        {
            Log.Debug("Skipped user data save because no Albion server is active. File={file}", path);
            return false;
        }

        return await StagedFileSaveSequence.SaveAsync(value, path, GetFileLock, (kind, file, error) =>
        {
            switch (kind)
            {
                case StagedFileSaveEvent.Rejected: Log.Warning("Rejected save for {file} (validation failed).", file); break;
                case StagedFileSaveEvent.Saved: Log.Information("Saved {file} via staged swap.", file); break;
                case StagedFileSaveEvent.Failed: Log.Error(error, "SaveAsync failed for {file}", file); break;
            }
        }, validate).ConfigureAwait(false);
    }

    private static async Task<(bool ok, T value)> TryLoad<T>(string file)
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

    private static SemaphoreSlim GetFileLock(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return FileLocks.GetOrAdd(fullPath, _ => new SemaphoreSlim(1, 1));
    }

    private static FileStream CreateReadStream(string path)
    {
        return new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private static FileStream CreateWriteStream(string path)
    {
        return new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private static string GetTmpPath(string path) => path + ".tmp";

    private static string GetReadyPath(string path) => path + ".ready";

    private static bool PassesValidation<T>(T value, Func<T, bool> validate) => validate == null || validate(value);

    private static void EnsureDirectory(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static void LogUserDataLoaded(string path)
    {
        if (AppDataPaths.TryGetUserDataServerLocation(path, out var serverLocation))
        {
            Log.Information("Loaded user data file. Server={Server}, File={File}", serverLocation, path);
        }
    }

    private static void SafeDelete(string path)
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

    public static void DeleteFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return;
            }

            File.Delete(filePath);
        }
        catch (Exception e)
        {
            Log.Error(e, "{message}", MethodBase.GetCurrentMethod()?.DeclaringType);
        }
    }
}
