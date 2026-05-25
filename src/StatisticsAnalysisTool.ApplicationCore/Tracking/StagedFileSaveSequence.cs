using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum StagedFileSaveEvent { Rejected, Saved, Failed }

/// <summary>Current FileController save body and write options. File-lock acquisition is outside its catch; failures leave recovery artifacts in place.</summary>
public static class StagedFileSaveSequence
{
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public static async Task<bool> SaveAsync<T>(T value, string path, Func<string, SemaphoreSlim> getFileLock,
        Action<StagedFileSaveEvent, string, Exception?> report, Func<T, bool>? validate = null)
    {
        var fileLock = getFileLock(path);
        await fileLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            if (validate is not null && !validate(value)) { report(StagedFileSaveEvent.Rejected, path, null); return false; }
            var tmp = path + ".tmp"; var ready = path + ".ready";
            await using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await JsonSerializer.SerializeAsync(stream, value, Options).ConfigureAwait(false);
            }
            File.Move(tmp, ready, overwrite: true);
            File.Move(ready, path, overwrite: true);
            report(StagedFileSaveEvent.Saved, path, null); return true;
        }
        catch (Exception ex) { report(StagedFileSaveEvent.Failed, path, ex); return false; }
        finally { fileLock.Release(); }
    }
}
