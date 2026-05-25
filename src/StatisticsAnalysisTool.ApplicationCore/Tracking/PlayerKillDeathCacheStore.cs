using System.Text.Json;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record PlayerKillDeathCache(
    TrackingPlayerIdentity Player,
    DateTimeOffset LastUpdate,
    IReadOnlyList<PlayerKillDeathEvent> Events);

public sealed record PlayerKillDeathCacheDocument(
    IReadOnlyList<PlayerKillDeathCache> Players);

public sealed class PlayerKillDeathCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public PlayerKillDeathCacheStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public PlayerKillDeathCache? Load(TrackingPlayerIdentity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return LoadDocument().Players.FirstOrDefault(x => x.Player == player);
    }

    public IReadOnlyList<PlayerKillDeathCache> LoadAll()
    {
        return LoadDocument().Players;
    }

    private PlayerKillDeathCacheDocument LoadDocument()
    {
        if (!File.Exists(Path))
        {
            return new PlayerKillDeathCacheDocument([]);
        }

        try
        {
            using var stream = File.OpenRead(Path);
            return JsonSerializer.Deserialize<PlayerKillDeathCacheDocument>(stream, JsonOptions)
                   ?? new PlayerKillDeathCacheDocument([]);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or JsonException)
        {
            return new PlayerKillDeathCacheDocument([]);
        }
    }

    public bool Save(PlayerKillDeathCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);

        var players = LoadDocument().Players
            .Where(x => x.Player != cache.Player)
            .Append(cache)
            .OrderBy(x => x.Player.Server)
            .ThenBy(x => x.Player.CharacterName, StringComparer.Ordinal)
            .ToArray();
        var document = new PlayerKillDeathCacheDocument(players);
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

                JsonSerializer.Serialize(stream, document, JsonOptions);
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
