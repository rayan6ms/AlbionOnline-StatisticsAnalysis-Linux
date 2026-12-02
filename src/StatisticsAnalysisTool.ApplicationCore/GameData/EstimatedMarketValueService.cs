using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record EstimatedMarketValuePoint(
    DateTime TimestampUtc,
    long MarketValueInternal,
    TrackingItemQuality Quality)
{
    public long IntegerValue => MarketValueInternal / 10_000;
}

public sealed record EstimatedMarketValueEntry(
    string UniqueItemName,
    IReadOnlyList<EstimatedMarketValuePoint> Values);

public sealed class EstimatedMarketValueStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public EstimatedMarketValueStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public IReadOnlyList<EstimatedMarketValueEntry> Load()
    {
        if (!File.Exists(Path))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(Path);
            var values = JsonSerializer.Deserialize<List<EntryDto>>(
                             stream,
                             JsonOptions)
                         ?? [];
            return values
                .Where(x => !string.IsNullOrWhiteSpace(x.UniqueItemName))
                .Select(x => new EstimatedMarketValueEntry(
                    x.UniqueItemName!,
                    (x.Values ?? [])
                    .Where(value =>
                        value.MarketValueInternal > 0
                        && value.Ticks >= DateTime.MinValue.Ticks
                        && value.Ticks <= DateTime.MaxValue.Ticks)
                    .Select(value => new EstimatedMarketValuePoint(
                        new DateTime(
                            value.Ticks,
                            DateTimeKind.Utc),
                        value.MarketValueInternal,
                        value.Quality))
                    .ToArray()))
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or JsonException
                                       or ArgumentOutOfRangeException)
        {
            return [];
        }
    }

    public bool Save(IReadOnlyCollection<EstimatedMarketValueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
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

                JsonSerializer.Serialize(
                    stream,
                    entries.Select(x => new EntryDto
                    {
                        UniqueItemName = x.UniqueItemName,
                        Values = x.Values.Select(value => new ValueDto
                        {
                            Ticks = value.TimestampUtc.Ticks,
                            MarketValueInternal =
                                value.MarketValueInternal,
                            Quality = value.Quality
                        }).ToList()
                    }),
                    JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed record EntryDto
    {
        [JsonPropertyName("Name")]
        public string? UniqueItemName { get; init; }

        [JsonPropertyName("EstValues")]
        public List<ValueDto>? Values { get; init; }
    }

    private sealed record ValueDto
    {
        [JsonPropertyName("TS")]
        public long Ticks { get; init; }

        [JsonPropertyName("MV")]
        public long MarketValueInternal { get; init; }

        [JsonPropertyName("Q")]
        public TrackingItemQuality Quality { get; init; }
    }
}

public sealed class EstimatedMarketValueService
{
    private readonly EstimatedMarketValueStore _store;
    private readonly HashSet<(DateTimeOffset CaptureStartedAt, long Sequence)>
        _seenEventIds = [];
    private Dictionary<
        string,
        Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>> _values;

    public EstimatedMarketValueService(EstimatedMarketValueStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _values = ToDictionary(_store.Load());
    }

    public long Version { get; private set; }

    public IReadOnlyList<EstimatedMarketValueEntry> Entries =>
        ToEntries(_values);

    public bool Apply(
        TrackingPacketSnapshot snapshot,
        ItemCatalog catalog,
        AlbionServerLocation? requiredServer = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(catalog);
        if (snapshot.CaptureStartedAt is not { } captureStartedAt)
        {
            return true;
        }

        // The desktop replays the current snapshot when its catalog finishes
        // loading. Do not consume events before their item indexes can be
        // resolved to the Windows-compatible unique-name persistence key.
        if (catalog.Count == 0)
        {
            return true;
        }

        var events = snapshot.EstimatedMarketValueEvents;
        if (events is null || events.Count == 0)
        {
            return true;
        }

        var hasCandidate = false;
        for (var i = 0; i < events.Count; i++)
        {
            var marketEvent = events[i];
            if (requiredServer is { } server && marketEvent.Server != server)
            {
                continue;
            }

            if (!_seenEventIds.Contains((captureStartedAt, marketEvent.Sequence)))
            {
                hasCandidate = true;
                break;
            }
        }

        if (!hasCandidate)
        {
            return true;
        }

        var next = Clone(_values);
        var pendingIds =
            new HashSet<(DateTimeOffset CaptureStartedAt, long Sequence)>();
        var changed = false;
        foreach (var marketEvent in events)
        {
            if (requiredServer is { } server
                && marketEvent.Server != server)
            {
                continue;
            }

            var id = (captureStartedAt, marketEvent.Sequence);
            if (_seenEventIds.Contains(id) || !pendingIds.Add(id))
            {
                continue;
            }

            if (marketEvent.ItemIndex <= 0
                || marketEvent.MarketValueInternal <= 0
                || !catalog.TryGet(marketEvent.ItemIndex, out var item)
                || item is null)
            {
                continue;
            }

            if (!next.TryGetValue(item.UniqueName, out var qualityValues))
            {
                qualityValues = [];
                next[item.UniqueName] = qualityValues;
            }

            var point = new EstimatedMarketValuePoint(
                marketEvent.ObservedAt.UtcDateTime,
                marketEvent.MarketValueInternal,
                marketEvent.Quality);
            changed |= !qualityValues.TryGetValue(
                           marketEvent.Quality,
                           out var current)
                       || current != point;
            qualityValues[marketEvent.Quality] = point;
        }

        if (changed && !_store.Save(ToEntries(next)))
        {
            return false;
        }

        _values = next;
        _seenEventIds.UnionWith(pendingIds);
        if (changed)
        {
            Version++;
        }

        return true;
    }

    public long GetNearestToAverageInternal(string? uniqueItemName)
    {
        return GetNearestToAverage(uniqueItemName)?.MarketValueInternal ?? 0;
    }

    public EstimatedMarketValuePoint? GetNearestToAverage(
        string? uniqueItemName)
    {
        return string.IsNullOrWhiteSpace(uniqueItemName)
               || !_values.TryGetValue(uniqueItemName, out var values)
            ? null
            : CalculateNearestToAverage(values.Values);
    }

    public long GetNearestToAverageInternal(
        int itemIndex,
        ItemCatalog catalog)
    {
        return catalog.TryGet(itemIndex, out var item)
            ? GetNearestToAverageInternal(item?.UniqueName)
            : 0;
    }

    public static EstimatedMarketValuePoint? CalculateNearestToAverage(
        IEnumerable<EstimatedMarketValuePoint>? values)
    {
        var sorted = values?
            .OrderBy(x => x.IntegerValue)
            .ToList() ?? [];
        if (sorted.Count == 0)
        {
            return null;
        }

        if (sorted.Count < 3)
        {
            return sorted[0];
        }

        sorted.RemoveAt(0);
        sorted.RemoveAt(sorted.Count - 1);
        var average = sorted.Average(x => x.IntegerValue);
        return sorted
            .OrderBy(x => Math.Abs(x.IntegerValue - average))
            .First();
    }

    private static Dictionary<
        string,
        Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>>
        ToDictionary(IEnumerable<EstimatedMarketValueEntry> entries)
    {
        var result = new Dictionary<
            string,
            Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>>(
            StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.UniqueItemName))
            {
                continue;
            }

            var qualityValues =
                new Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>();
            foreach (var value in entry.Values)
            {
                if (value.MarketValueInternal > 0)
                {
                    qualityValues[value.Quality] = value;
                }
            }

            result[entry.UniqueItemName] = qualityValues;
        }

        return result;
    }

    private static Dictionary<
        string,
        Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>>
        Clone(Dictionary<
            string,
            Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>> source)
    {
        return source.ToDictionary(
            x => x.Key,
            x => new Dictionary<
                TrackingItemQuality,
                EstimatedMarketValuePoint>(x.Value),
            StringComparer.Ordinal);
    }

    private static IReadOnlyList<EstimatedMarketValueEntry> ToEntries(
        Dictionary<
            string,
            Dictionary<TrackingItemQuality, EstimatedMarketValuePoint>> values)
    {
        return values
            .Select(x => new EstimatedMarketValueEntry(
                x.Key,
                x.Value.Values.ToArray()))
            .ToArray();
    }
}
