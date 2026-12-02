using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public enum ItemWindowLocalMarketLoadStatus
{
    Missing,
    Loaded,
    Failed
}

public enum ItemWindowLocalMarketSaveStatus
{
    Saved,
    Failed
}

public sealed record ItemWindowLocalMarketLoadResult(
    IReadOnlyList<ItemWindowMarketPrice> Prices,
    ItemWindowLocalMarketLoadStatus Status,
    int IgnoredDuplicateCount = 0,
    string? ErrorMessage = null);

public sealed record ItemWindowLocalMarketSaveResult(
    ItemWindowLocalMarketSaveStatus Status,
    int SavedCount,
    string? ErrorMessage = null);

public sealed record ItemWindowLocalMarketSnapshot(
    IReadOnlyList<ItemWindowMarketPrice> Prices,
    DateTimeOffset? CaptureStartedAt,
    long? LatestEventSequence,
    bool HasSequenceGap,
    ItemWindowLocalMarketLoadStatus LoadStatus,
    ItemWindowLocalMarketSaveStatus? SaveStatus,
    string? ErrorMessage);

public sealed class ItemWindowLocalMarketStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly ConcurrentDictionary<string, SemaphoreSlim>
        PathGates = new(GetPathComparer());

    private readonly SemaphoreSlim _gate;

    public ItemWindowLocalMarketStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
        _gate = PathGates.GetOrAdd(FilePath, _ => new SemaphoreSlim(1, 1));
    }

    public string FilePath { get; }
    public string TemporaryFilePath => FilePath + ".tmp";

    public async Task<ItemWindowLocalMarketLoadResult> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(FilePath))
            {
                return new ItemWindowLocalMarketLoadResult(
                    [],
                    ItemWindowLocalMarketLoadStatus.Missing);
            }

            await using var stream = new FileStream(
                FilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65_536,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var values = await JsonSerializer.DeserializeAsync<
                    List<MarketPriceDto>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false) ?? [];
            var normalized = NormalizeLoaded(values.Select(ToPrice));
            RestrictFile(FilePath);
            return new ItemWindowLocalMarketLoadResult(
                normalized.Prices,
                ItemWindowLocalMarketLoadStatus.Loaded,
                normalized.IgnoredDuplicateCount);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsStoreError(exception))
        {
            return new ItemWindowLocalMarketLoadResult(
                [],
                ItemWindowLocalMarketLoadStatus.Failed,
                ErrorMessage: exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowLocalMarketSaveResult> SaveAsync(
        IEnumerable<ItemWindowMarketPrice> prices,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prices);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var retained = prices
                .Where(price => IsRetained(price, utcNow))
                .Select(ToDto)
                .ToArray();
            var directory = Path.GetDirectoryName(FilePath)
                            ?? throw new IOException(
                                "The local market path has no parent directory.");
            Directory.CreateDirectory(directory);
            RestrictDirectory(directory);
            await using (var stream = new FileStream(
                             TemporaryFilePath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             65_536,
                             FileOptions.Asynchronous
                             | FileOptions.SequentialScan))
            {
                await JsonSerializer.SerializeAsync(
                        stream,
                        retained,
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            RestrictFile(TemporaryFilePath);
            File.Move(TemporaryFilePath, FilePath, overwrite: true);
            RestrictFile(FilePath);
            return new ItemWindowLocalMarketSaveResult(
                ItemWindowLocalMarketSaveStatus.Saved,
                retained.Length);
        }
        catch (OperationCanceledException)
        {
            TryDeleteTemporary();
            throw;
        }
        catch (Exception exception) when (IsStoreError(exception))
        {
            TryDeleteTemporary();
            return new ItemWindowLocalMarketSaveResult(
                ItemWindowLocalMarketSaveStatus.Failed,
                0,
                exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static LoadedNormalization NormalizeLoaded(
        IEnumerable<ItemWindowMarketPrice> prices)
    {
        var values = new Dictionary<
            (string Item, ItemWindowMarketLocation Location, int Quality),
            ItemWindowMarketPrice>();
        var ignored = 0;
        foreach (var price in prices.Where(IsValid))
        {
            var key = (
                price.ItemTypeId,
                ItemWindowMarketService.ResolveLocation(price.City),
                price.QualityLevel);
            if (!values.TryGetValue(key, out var existing))
            {
                values[key] = price;
                continue;
            }

            if (AreEquivalentExceptCity(existing, price))
            {
                ignored++;
                continue;
            }

            values[key] = Merge(existing, price);
        }

        return new LoadedNormalization(values.Values.ToArray(), ignored);
    }

    private static bool IsRetained(
        ItemWindowMarketPrice price,
        DateTime utcNow) =>
        price.SellPriceMinDate.AddDays(30) > utcNow
        || price.SellPriceMaxDate.AddDays(30) > utcNow
        || price.BuyPriceMinDate.AddDays(30) > utcNow
        || price.BuyPriceMaxDate.AddDays(30) > utcNow;

    private static bool IsValid(ItemWindowMarketPrice price) =>
        !string.IsNullOrWhiteSpace(price.ItemTypeId)
        && price.QualityLevel is >= 1 and <= 5;

    private static bool AreEquivalentExceptCity(
        ItemWindowMarketPrice left,
        ItemWindowMarketPrice right) =>
        left.ItemTypeId == right.ItemTypeId
        && left.QualityLevel == right.QualityLevel
        && left.SellPriceMin == right.SellPriceMin
        && left.SellPriceMinDate == right.SellPriceMinDate
        && left.SellPriceMax == right.SellPriceMax
        && left.SellPriceMaxDate == right.SellPriceMaxDate
        && left.BuyPriceMin == right.BuyPriceMin
        && left.BuyPriceMinDate == right.BuyPriceMinDate
        && left.BuyPriceMax == right.BuyPriceMax
        && left.BuyPriceMaxDate == right.BuyPriceMaxDate;

    private static ItemWindowMarketPrice Merge(
        ItemWindowMarketPrice target,
        ItemWindowMarketPrice source)
    {
        target = UpdateSell(target, source.SellPriceMin,
            source.SellPriceMinDate);
        target = UpdateSell(target, source.SellPriceMax,
            source.SellPriceMaxDate);
        target = UpdateBuy(target, source.BuyPriceMin,
            source.BuyPriceMinDate);
        return UpdateBuy(target, source.BuyPriceMax,
            source.BuyPriceMaxDate);
    }

    internal static ItemWindowMarketPrice UpdateSell(
        ItemWindowMarketPrice response,
        ulong price,
        DateTime created)
    {
        if (price == 0)
        {
            return response;
        }

        var minimum = response.SellPriceMin;
        var minimumDate = response.SellPriceMinDate;
        var maximum = response.SellPriceMax;
        var maximumDate = response.SellPriceMaxDate;
        if (minimum == 0 || price < minimum || created > minimumDate)
        {
            minimum = price;
            minimumDate = created;
        }

        if (price > maximum || created > maximumDate)
        {
            maximum = price;
            maximumDate = created;
        }

        return response with
        {
            SellPriceMin = minimum,
            SellPriceMinDate = minimumDate,
            SellPriceMax = maximum,
            SellPriceMaxDate = maximumDate
        };
    }

    internal static ItemWindowMarketPrice UpdateBuy(
        ItemWindowMarketPrice response,
        ulong price,
        DateTime created)
    {
        if (price == 0)
        {
            return response;
        }

        var minimum = response.BuyPriceMin;
        var minimumDate = response.BuyPriceMinDate;
        var maximum = response.BuyPriceMax;
        var maximumDate = response.BuyPriceMaxDate;
        if (minimum == 0 || price < minimum || created > minimumDate)
        {
            minimum = price;
            minimumDate = created;
        }

        if (price > maximum || created > maximumDate)
        {
            maximum = price;
            maximumDate = created;
        }

        return response with
        {
            BuyPriceMin = minimum,
            BuyPriceMinDate = minimumDate,
            BuyPriceMax = maximum,
            BuyPriceMaxDate = maximumDate
        };
    }

    private void TryDeleteTemporary()
    {
        try
        {
            File.Delete(TemporaryFilePath);
        }
        catch (Exception exception) when (IsStoreError(exception))
        {
        }
    }

    private static void RestrictDirectory(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute);
        }
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static bool IsStoreError(Exception exception) =>
        exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or ArgumentException
            or NotSupportedException;

    private static IEqualityComparer<string> GetPathComparer() =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private static MarketPriceDto ToDto(ItemWindowMarketPrice price) => new()
    {
        UniqueName = price.ItemTypeId,
        City = price.City,
        QualityLevel = price.QualityLevel,
        SellPriceMin = price.SellPriceMin,
        SellPriceMinDate = price.SellPriceMinDate,
        SellPriceMax = price.SellPriceMax,
        SellPriceMaxDate = price.SellPriceMaxDate,
        BuyPriceMin = price.BuyPriceMin,
        BuyPriceMinDate = price.BuyPriceMinDate,
        BuyPriceMax = price.BuyPriceMax,
        BuyPriceMaxDate = price.BuyPriceMaxDate
    };

    private static ItemWindowMarketPrice ToPrice(MarketPriceDto price) => new(
        price.UniqueName ?? string.Empty,
        price.City ?? string.Empty,
        price.QualityLevel,
        price.SellPriceMin,
        price.SellPriceMinDate,
        price.SellPriceMax,
        price.SellPriceMaxDate,
        price.BuyPriceMin,
        price.BuyPriceMinDate,
        price.BuyPriceMax,
        price.BuyPriceMaxDate);

    private sealed record LoadedNormalization(
        IReadOnlyList<ItemWindowMarketPrice> Prices,
        int IgnoredDuplicateCount);

    private sealed record MarketPriceDto
    {
        public string? UniqueName { get; init; }
        public string? City { get; init; }
        public int QualityLevel { get; init; }
        public ulong SellPriceMin { get; init; }
        public DateTime SellPriceMinDate { get; init; }
        public ulong SellPriceMax { get; init; }
        public DateTime SellPriceMaxDate { get; init; }
        public ulong BuyPriceMin { get; init; }
        public DateTime BuyPriceMinDate { get; init; }
        public ulong BuyPriceMax { get; init; }
        public DateTime BuyPriceMaxDate { get; init; }
    }
}

public sealed class ItemWindowLocalMarketService
{
    private const long FixPointFactor = 10_000;
    private static readonly JsonSerializerOptions AuctionJsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ItemWindowLocalMarketStore _store;
    private Dictionary<
        (string Item, ItemWindowMarketLocation Location, int Quality),
        ItemWindowMarketPrice> _prices;
    private DateTimeOffset? _captureStartedAt;
    private long? _latestEventSequence;
    private bool _hasSequenceGap;
    private ItemWindowLocalMarketLoadStatus _loadStatus;
    private ItemWindowLocalMarketSaveStatus? _saveStatus;
    private string? _errorMessage;

    private ItemWindowLocalMarketService(
        ItemWindowLocalMarketStore store,
        ItemWindowLocalMarketLoadResult load)
    {
        _store = store;
        _prices = load.Prices.ToDictionary(CreateKey);
        _loadStatus = load.Status;
        _errorMessage = load.ErrorMessage;
        Current = CreateSnapshot();
    }

    public ItemWindowLocalMarketSnapshot Current { get; private set; }
    public string StorePath => _store.FilePath;

    public static async Task<ItemWindowLocalMarketService> CreateAsync(
        ItemWindowLocalMarketStore store,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        var load = await store.LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        return new ItemWindowLocalMarketService(store, load);
    }

    public async Task<ItemWindowLocalMarketSnapshot> ApplyAsync(
        TrackingPacketSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (snapshot.CaptureStartedAt != _captureStartedAt)
            {
                _captureStartedAt = snapshot.CaptureStartedAt;
                _latestEventSequence = null;
                _hasSequenceGap = false;
            }

            var latest = snapshot.LatestMarketEventSequence;
            if (!latest.HasValue
                || (_latestEventSequence.HasValue && latest.Value <= _latestEventSequence.Value))
            {
                return Current;
            }

            var events = (snapshot.MarketEvents ?? [])
                .Where(marketEvent =>
                    !_latestEventSequence.HasValue
                    || marketEvent.Sequence > _latestEventSequence.Value)
                .OrderBy(marketEvent => marketEvent.Sequence)
                .ToArray();
            DetectGap(latest, events);
            foreach (var marketEvent in events)
            {
                Apply(marketEvent);
                _latestEventSequence = marketEvent.Sequence;
            }

            if (latest.HasValue
                && (!_latestEventSequence.HasValue
                    || latest.Value > _latestEventSequence.Value))
            {
                _latestEventSequence = latest;
            }

            return Current = CreateSnapshot();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<ItemWindowMarketPrice>> GetPricesAsync(
        string itemUniqueName,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _prices
                .Where(pair => pair.Key.Item == itemUniqueName)
                .Select(pair => pair.Value)
                .ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ItemWindowLocalMarketSaveResult> SaveAsync(
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await _store.SaveAsync(
                    _prices.Values,
                    utcNow ?? DateTime.UtcNow,
                    cancellationToken)
                .ConfigureAwait(false);
            _saveStatus = result.Status;
            _errorMessage = result.ErrorMessage;
            Current = CreateSnapshot();
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Apply(TrackingMarketEvent marketEvent)
    {
        var location = ItemWindowMarketService.ResolveLocation(
            marketEvent.ClusterIndex);
        if (location == ItemWindowMarketLocation.Unknown
            || marketEvent.Kind is not (
                TrackingMarketEventKind.OffersSnapshot
                or TrackingMarketEventKind.LoadoutOffersSnapshot
                or TrackingMarketEventKind.BuyOrdersSnapshot))
        {
            return;
        }

        foreach (var entry in ParseEntries(marketEvent.AuctionEntriesJson))
        {
            if (string.IsNullOrWhiteSpace(entry.ItemTypeId)
                || entry.QualityLevel is < 1 or > 5
                || entry.UnitPriceSilver <= 0)
            {
                continue;
            }

            var key = (entry.ItemTypeId, location, entry.QualityLevel);
            var created = entry.Expires - TimeSpan.FromDays(30);
            var price = checked((ulong) (entry.UnitPriceSilver
                                          / FixPointFactor));
            if (!_prices.TryGetValue(key, out var current))
            {
                current = EmptyPrice(
                    entry.ItemTypeId,
                    marketEvent.Kind == TrackingMarketEventKind.BuyOrdersSnapshot
                        ? location.ToString()
                        : marketEvent.ClusterIndex,
                    entry.QualityLevel);
            }

            _prices[key] = marketEvent.Kind
                == TrackingMarketEventKind.BuyOrdersSnapshot
                ? ItemWindowLocalMarketStore.UpdateBuy(
                    current,
                    price,
                    created)
                : ItemWindowLocalMarketStore.UpdateSell(
                    current,
                    price,
                    created);
        }
    }

    private static IReadOnlyList<TradeAuctionEntry> ParseEntries(
        IEnumerable<string> entries)
    {
        var result = new List<TradeAuctionEntry>();
        foreach (var json in entries)
        {
            try
            {
                var entry = JsonSerializer.Deserialize<TradeAuctionEntry>(
                    json ?? string.Empty,
                    AuctionJsonOptions);
                if (entry is not null)
                {
                    result.Add(entry);
                }
            }
            catch (JsonException)
            {
                break;
            }
        }

        return result;
    }

    private void DetectGap(
        long? latest,
        IReadOnlyList<TrackingMarketEvent> events)
    {
        if (!latest.HasValue)
        {
            return;
        }

        if (_latestEventSequence is { } previous)
        {
            if (latest > previous
                && (events.Count == 0
                    || events[0].Sequence > previous + 1))
            {
                _hasSequenceGap = true;
            }
        }
        else if ((events.Count == 0 && latest > 0)
                 || (events.Count > 0 && events[0].Sequence > 1))
        {
            _hasSequenceGap = true;
        }
    }

    private ItemWindowLocalMarketSnapshot CreateSnapshot() => new(
        _prices.Values.ToArray(),
        _captureStartedAt,
        _latestEventSequence,
        _hasSequenceGap,
        _loadStatus,
        _saveStatus,
        _errorMessage);

    private static (
        string Item,
        ItemWindowMarketLocation Location,
        int Quality) CreateKey(ItemWindowMarketPrice price) =>
        (
            price.ItemTypeId,
            ItemWindowMarketService.ResolveLocation(price.City),
            price.QualityLevel);

    private static ItemWindowMarketPrice EmptyPrice(
        string item,
        string city,
        int quality) => new(
        item,
        city,
        quality,
        0,
        DateTime.MinValue,
        0,
        DateTime.MinValue,
        0,
        DateTime.MinValue,
        0,
        DateTime.MinValue);
}
