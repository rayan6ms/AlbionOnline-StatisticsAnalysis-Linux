using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class SnapshotFileReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<TrackingPacketSnapshot?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = ResolvePath(path);
        if (!File.Exists(fullPath))
        {
            return null;
        }

        await using var stream = File.OpenRead(fullPath);
        var snapshot = await JsonSerializer.DeserializeAsync<TrackingPacketSnapshot>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return snapshot is null || snapshot.Session is not null
            ? snapshot
            : snapshot with { Session = TrackingSessionSummary.FromObservations(snapshot.Observations ?? []) };
    }

    public static string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return Path.GetFullPath(path);
        }

        var currentDirectoryPath = Path.GetFullPath(path);
        if (File.Exists(currentDirectoryPath))
        {
            return currentDirectoryPath;
        }

        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var candidate = Path.GetFullPath(Path.Combine(directory.FullName, path));
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return currentDirectoryPath;
    }
}
