using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record GatheringRecordId(
    DateTimeOffset CaptureStartedAt,
    long Sequence);

public sealed record GatheringRecord(
    GatheringRecordId Id,
    DateTimeOffset GatheredAt,
    Guid CharacterGuid,
    AlbionServerLocation Server,
    long ObjectId,
    int ItemIndex,
    int StandardAmount,
    int CollectorBonusAmount,
    int PremiumBonusAmount,
    int CurrentPossibleDegradationProcesses,
    string MapIndex,
    string SourceClusterIndex,
    bool HasBeenFished = false,
    long EstimatedMarketValueInternal = 0);

public sealed class GatheringStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public GatheringStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public IReadOnlyList<GatheringRecord> Load()
    {
        if (!File.Exists(Path))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(Path);
            return JsonSerializer.Deserialize<List<GatheringRecord>>(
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

    public bool Save(IReadOnlyCollection<GatheringRecord> records)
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
