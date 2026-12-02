using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxProbe;

internal static class SnapshotJsonWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task WriteAsync(
        TrackingPacketSnapshot snapshot,
        string path,
        bool announce = true,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{fullPath}.{Environment.ProcessId}.tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, fullPath, overwrite: true);

        if (announce)
        {
            Console.WriteLine($"Snapshot JSON: {fullPath}");
        }
    }
}
