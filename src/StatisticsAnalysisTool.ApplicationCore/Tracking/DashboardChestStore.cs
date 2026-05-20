using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DashboardChestRecord(
    DateTimeOffset CaptureStartedAt,
    long Sequence,
    DateTimeOffset OpenedAt,
    AlbionServerLocation Server,
    DashboardChestRarity Rarity,
    DashboardChestType Type,
    IReadOnlyList<Guid> OpenedBy);

public sealed class DashboardChestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public DashboardChestStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public IReadOnlyList<DashboardChestRecord> Load()
    {
        if (!File.Exists(Path))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(Path);
            return JsonSerializer.Deserialize<List<DashboardChestRecord>>(
                       stream,
                       JsonOptions)
                   ?? [];
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or JsonException)
        {
            return [];
        }
    }

    public bool Save(IReadOnlyCollection<DashboardChestRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var tempPath = $"{Path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        tempPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                JsonSerializer.Serialize(stream, records, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
