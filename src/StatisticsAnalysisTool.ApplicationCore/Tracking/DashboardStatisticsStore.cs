using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DashboardStatisticValueType
{
    RepairCosts = 1,
    Fame = 2,
    Silver = 3,
    ReSpec = 4,
    FactionFame = 5,
    FactionPoints = 6,
    Might = 7,
    Favor = 8
}

public sealed record DashboardStatisticRecord(
    DateTimeOffset CaptureStartedAt,
    long Sequence,
    DateTimeOffset ObservedAt,
    Guid CharacterGuid,
    AlbionServerLocation Server,
    DashboardStatisticValueType ValueType,
    double Value);

public sealed class DashboardStatisticsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public DashboardStatisticsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public IReadOnlyList<DashboardStatisticRecord> Load()
    {
        if (!File.Exists(Path))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(Path);
            return JsonSerializer.Deserialize<List<DashboardStatisticRecord>>(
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

    public bool Save(IReadOnlyCollection<DashboardStatisticRecord> records)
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

public sealed class DashboardStatisticsRepository
{
    private readonly object _sync = new();
    private readonly DashboardStatisticsStore _store;
    private List<DashboardStatisticRecord> _records;

    public DashboardStatisticsRepository(DashboardStatisticsStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _records = _store.Load().ToList();
    }

    public IReadOnlyList<DashboardStatisticRecord> Snapshot()
    {
        lock (_sync)
        {
            return _records.ToArray();
        }
    }

    public bool Mutate(Func<List<DashboardStatisticRecord>, bool> mutation)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        lock (_sync)
        {
            var next = _records.ToList();
            if (!mutation(next))
            {
                return true;
            }

            if (!_store.Save(next))
            {
                return false;
            }

            _records = next;
            return true;
        }
    }
}
