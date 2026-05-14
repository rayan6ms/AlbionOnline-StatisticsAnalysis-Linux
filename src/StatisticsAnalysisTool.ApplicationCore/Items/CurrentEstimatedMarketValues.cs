using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

// Current Windows file schema. Null rows/lists, undefined qualities and signed values are deliberately not normalized.
public sealed class CurrentEstimatedMarketValueDto
{
    [JsonPropertyName("Name")]
    public string? UniqueItemName { get; set; }
    [JsonPropertyName("EstValues")]
    public List<CurrentEstimatedQualityValueDto>? EstimatedMarketValueDtos { get; set; }
}
public sealed class CurrentEstimatedQualityValueDto
{
    [JsonPropertyName("TS")]
    public long Ticks { get; set; }
    [JsonPropertyName("MV")]
    public long MarketValueInternal { get; set; }
    [JsonPropertyName("Q")]
    public TrackingItemQuality Quality { get; set; }
}
public sealed class CurrentEstimatedMarketValueObject
{
    public string? UniqueItemName { get; set; }
    public List<CurrentEstimatedQualityValue>? EstimatedMarketValues { get; set; }
}
public sealed class CurrentEstimatedQualityValue
{
    public DateTime Timestamp { get; set; }
    public long MarketValueInternal { get; set; }
    public TrackingItemQuality Quality { get; set; }
    public long IntegerValue => MarketValueInternal / 10_000L;
}

public static class CurrentEstimatedMarketValueMapping
{
    public static CurrentEstimatedMarketValueObject Mapping(CurrentEstimatedMarketValueDto dto) => new()
    {
        UniqueItemName = dto.UniqueItemName,
        EstimatedMarketValues = dto.EstimatedMarketValueDtos!.Select(value => new CurrentEstimatedQualityValue
        {
            Timestamp = new DateTime(value.Ticks), MarketValueInternal = value.MarketValueInternal, Quality = value.Quality
        }).ToList()
    };
    public static CurrentEstimatedMarketValueDto Mapping(CurrentEstimatedMarketValueObject value) => new()
    {
        UniqueItemName = value.UniqueItemName,
        EstimatedMarketValueDtos = value.EstimatedMarketValues!.Select(row => new CurrentEstimatedQualityValueDto
        {
            Ticks = row.Timestamp.Ticks, MarketValueInternal = row.MarketValueInternal, Quality = row.Quality
        }).ToList()
    };
}

/// <summary>Current source ordering, replacement and async iteration. No context suppression, copying of assigned lists or rollback.</summary>
public static class EstimatedMarketValueLoadSequence
{
    public static async Task LoadAsync<TDto, TValue>(Func<Task<List<TDto>>> read, Func<TDto, bool> include,
        Func<TDto, TValue> map, Action<ObservableCollection<TValue>> replace)
    {
        var rows = await read();
        var values = rows.Where(include).Select(map).ToList();
        replace(new ObservableCollection<TValue>(values));
    }
    public static async Task BackfillAsync<TValue>(IEnumerable<TValue> values, Action<TValue> assign)
    {
        await foreach (var value in values.ToAsyncEnumerable()) assign(value);
    }
}

public static class EstimatedMarketValueSelection
{
    public static T CalculateNearestToAverage<T>(List<T>? values, Func<T, long> integerValue, Func<T> empty) where T : class
    {
        if (values is null || values.Count < 1) return empty();
        if (values.Count < 3) return values.OrderBy(integerValue).First();
        var sorted = values.OrderBy(integerValue).ToList();
        sorted.RemoveAt(0); sorted.RemoveAt(sorted.Count - 1);
        double average = sorted.Average(integerValue);
        T? nearest = null; double smallestDifference = double.MaxValue;
        foreach (var value in sorted)
        {
            double difference = Math.Abs(integerValue(value) - average);
            if (difference < smallestDifference) { smallestDifference = difference; nearest = value; }
        }
        return nearest!;
    }
    public static CurrentEstimatedQualityValue CalculateNearestToAverage(List<CurrentEstimatedQualityValue>? values)
        => CalculateNearestToAverage(values, x => x.IntegerValue, () => new CurrentEstimatedQualityValue());
}

public static class EstimatedMarketValueNotifications
{
    public static void Raise(Action<string> notify)
    {
        notify("EstimatedMarketValues"); notify("AverageEstMarketValue");
        notify("LastEstimatedUpdateTimeString"); notify("EstimatedMarketValueStatus");
    }
}

/// <summary>Copy only the outer collection before the file call; mapping and quality-list sampling remain deferred until enumeration.</summary>
public static class EstimatedMarketValueSaveSequence
{
    public static async Task<bool?> SaveAsync<TValue, TDto>(Func<bool> ensureDirectory,
        Func<IEnumerable<TValue>> values, Func<TValue, TDto> map, Func<string> path,
        Func<IEnumerable<TDto>, string, Task<bool>> write, Action saved)
    {
        if (!ensureDirectory()) return null;
        var image = values().ToList().Select(map);
        var result = await write(image, path());
        saved(); return result; // WPF ignores the bool, including false; the isolated adapter can require it.
    }
}

/// <summary>Dormant explicit server/catalog owner. Exposes owned live row references; a successful load replaces the collection.</summary>
public sealed class CurrentEstimatedMarketValueHost(ServerUserDataScope scope, CurrentItemUserDataCatalog catalog)
{
    private ObservableCollection<CurrentEstimatedMarketValueObject> _values = [];
    public ServerUserDataScope Scope { get; } = scope;
    public CurrentItemUserDataCatalog Catalog { get; } = catalog;
    public IReadOnlyList<CurrentEstimatedMarketValueObject> Values => _values;
    /// <summary>Current Add boundary after native handler phases. Timestamp is the supplied processing UTC clock, not packet/discovery time.</summary>
    public void Observe(int itemId, long estimatedMarketValueInternal, Func<DateTime> utcNow,
        TrackingItemQuality quality = TrackingItemQuality.Unknown)
        => ObserveWitnessed(itemId, estimatedMarketValueInternal, utcNow, quality);

    internal (int ValueOrdinal, string? UniqueName, IReadOnlyList<CurrentPriceRecoveryQuality> Values, int? AssignedCatalogOrdinal)?
        ObserveWitnessed(int itemId, long estimatedMarketValueInternal, Func<DateTime> utcNow,
            TrackingItemQuality quality = TrackingItemQuality.Unknown)
    {
        if (itemId <= 0 || estimatedMarketValueInternal <= 0) return null;
        var item = Catalog.ResolveIndex(itemId);
        if (item is null) return null;
        var timestamp = utcNow();
        if (timestamp.Kind != DateTimeKind.Utc) throw new ArgumentException("Supply the current processing UTC clock.", nameof(utcNow));
        var valueOrdinal = -1;
        CurrentEstimatedMarketValueObject? value = null;
        for (var i = 0; i < _values.Count; i++)
        {
            if (_values[i].UniqueItemName == item.Metadata.UniqueName) { value = _values[i]; valueOrdinal = i; break; }
        }
        if (value is null)
        {
            value = new() { UniqueItemName = item.Metadata.UniqueName, EstimatedMarketValues =
                [new() { Timestamp = timestamp, MarketValueInternal = estimatedMarketValueInternal, Quality = quality }] };
            valueOrdinal = _values.Count;
            _values.Add(value);
        }
        else
        {
            var row = value.EstimatedMarketValues!.FirstOrDefault(x => x.Quality == quality);
            if (row is null) value.EstimatedMarketValues!.Add(new() { Timestamp = timestamp, MarketValueInternal = estimatedMarketValueInternal, Quality = quality });
            else { row.Timestamp = timestamp; row.MarketValueInternal = estimatedMarketValueInternal; row.Quality = quality; }
        }
        var targetOrdinal = Catalog.ResolveOrdinal(item.Metadata.UniqueName);
        if (targetOrdinal is { } ordinal) Catalog.Items[ordinal].EstimatedMarketValues = value.EstimatedMarketValues;
        var snapshot = Array.AsReadOnly(value.EstimatedMarketValues!.Select(row =>
            new CurrentPriceRecoveryQuality(row.Timestamp, row.MarketValueInternal, row.Quality)).ToArray());
        return (valueOrdinal, value.UniqueItemName, snapshot, targetOrdinal);
    }
    public Task<bool?> SaveAsync(Func<bool> ensureDirectory, Func<string> path,
        Func<IEnumerable<CurrentEstimatedMarketValueDto>, string, Task<bool>> write, Action saved)
        => EstimatedMarketValueSaveSequence.SaveAsync(ensureDirectory, () => _values,
            CurrentEstimatedMarketValueMapping.Mapping, path, write, saved);
    public Task LoadAsync(Func<Task<List<CurrentEstimatedMarketValueDto>>> read)
        => EstimatedMarketValueLoadSequence.LoadAsync(read, x => x.EstimatedMarketValueDtos is not null,
            CurrentEstimatedMarketValueMapping.Mapping, values => _values = values);
    public Task BackfillAsync() => EstimatedMarketValueLoadSequence.BackfillAsync(_values, value =>
    {
        var item = Catalog.Resolve(value.UniqueItemName);
        if (item is not null) item.EstimatedMarketValues = value.EstimatedMarketValues;
    });
    internal Task RestoreReplayAsync(IEnumerable<CurrentEstimatedMarketValueObject> values,
        IReadOnlyList<CurrentPriceRecoveryAssignment>? assignments = null)
    {
        _values = new(values);
        if (assignments is null) return BackfillAsync();
        foreach (var assignment in assignments)
            if (assignment.ValueOrdinal is { } index)
                Catalog.Items[assignment.CatalogOrdinal].EstimatedMarketValues = _values[index].EstimatedMarketValues;
        return Task.CompletedTask;
    }
}
