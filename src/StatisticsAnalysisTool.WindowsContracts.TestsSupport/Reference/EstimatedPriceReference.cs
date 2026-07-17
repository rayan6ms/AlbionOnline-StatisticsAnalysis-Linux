// Frozen complete bodies from upstream v10.0.3/main e7fb96ed (price sources unchanged since 3c90f930).
using System.Collections.ObjectModel;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.EstimatedMarketValue;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class EstimatedPriceReference
{
    private ObservableCollection<EstimatedMarketValueObject> _estimatedMarketValueObjects = new();
    public ObservableCollection<EstimatedMarketValueObject> Values { get => _estimatedMarketValueObjects; set => _estimatedMarketValueObjects = value; }
    private readonly ItemFavoritesReference ItemController;
    private readonly ReaderHost FileController;
    private readonly SettingsHost Settings;
    private readonly PathHost AppDataPaths = new();
    private readonly ClockHost DateTime = new();
    private readonly LogHost Log = new();
    public Func<System.DateTime> UtcNow { get => DateTime.Now; set => DateTime.Now = value; }
    public Func<bool> EnsureDirectory { get => AppDataPaths.Ensure; set => AppDataPaths.Ensure = value; }
    public Func<IEnumerable<EstimatedMarketValueDto>, string, Task<bool>> Write { get => FileController.Write; set => FileController.Write = value; }
    public Action Saved { get => Log.Saved; set => Log.Saved = value; }
    private sealed class ClockHost { public Func<System.DateTime> Now = () => System.DateTime.UtcNow; public System.DateTime UtcNow => Now(); }
    private sealed class LogHost { public Action Saved = () => { }; public void Information(string message) => Saved(); }
    public EstimatedPriceReference(ItemFavoritesReference items, Func<string> filename, Func<string, Task<List<EstimatedMarketValueDto>>> read)
    { ItemController = items; Settings = new(filename); FileController = new(read); }
    private sealed class PathHost { public Func<bool> Ensure = () => true; public bool TryEnsureUserDataDirectory() => Ensure(); public string UserDataFile(string filename) => filename; }
    private sealed class SettingsHost(Func<string> filename)
    { public SettingsHost Default => this; public string EstimatedMarketValueFileName => filename(); }
    private sealed class ReaderHost(Func<string, Task<List<EstimatedMarketValueDto>>> read)
    {
        public Func<IEnumerable<EstimatedMarketValueDto>, string, Task<bool>> Write;
        public async Task<T> LoadAsync<T>(string path) => (T)(object)await read(path);
        public Task<bool> SaveAsync<T>(T value, string path) => Write((IEnumerable<EstimatedMarketValueDto>)(object)value, path);
    }
    public void Add(int itemId, long estimatedMarketValueInternal, ItemQuality quality = ItemQuality.Unknown)
    {
        if (itemId <= 0 || estimatedMarketValueInternal <= 0)
        {
            return;
        }

        var item = ItemController.GetItemByIndex(itemId);

        if (item == null)
        {
            return;
        }

        var timestamp = DateTime.UtcNow;
        var estMarketValueObject = _estimatedMarketValueObjects?.FirstOrDefault(x => x.UniqueItemName == item.UniqueName);

        if (estMarketValueObject == null)
        {
            var newEstimatedMarketValueObject = new EstimatedMarketValueObject()
            {
                UniqueItemName = item.UniqueName,
                EstimatedMarketValues = new List<EstQualityValue>()
                {
                    new()
                    {
                        Timestamp = timestamp,
                        MarketValue = FixPoint.FromInternalValue(estimatedMarketValueInternal),
                        Quality = quality
                    }
                }
            };

            _estimatedMarketValueObjects?.Add(newEstimatedMarketValueObject);
            estMarketValueObject = newEstimatedMarketValueObject;
        }
        else
        {
            var estMarketValue = estMarketValueObject.EstimatedMarketValues.FirstOrDefault(x => x.Quality == quality);
            if (estMarketValue == null)
            {
                estMarketValueObject.EstimatedMarketValues.Add(new EstQualityValue
                {
                    Timestamp = timestamp,
                    MarketValue = FixPoint.FromInternalValue(estimatedMarketValueInternal),
                    Quality = quality
                });
            }
            else
            {
                estMarketValue.Timestamp = timestamp;
                estMarketValue.MarketValue = FixPoint.FromInternalValue(estimatedMarketValueInternal);
                estMarketValue.Quality = quality;
            }
        }

        ItemController.SetEstimatedMarketValue(item.UniqueName, estMarketValueObject.EstimatedMarketValues);
    }

    public async Task SaveInFileAsync()
    {
        if (!AppDataPaths.TryEnsureUserDataDirectory())
        {
            return;
        }

        await FileController.SaveAsync(_estimatedMarketValueObjects.ToList().Select(EstimatesMarketValueMapping.Mapping),
            AppDataPaths.UserDataFile(Settings.Default.EstimatedMarketValueFileName));
        Log.Information("Estimated market values saved");
    }

    public async Task SetAllEstimatedMarketValuesToItemsAsync()
    {
        await foreach (var estMarketValue in _estimatedMarketValueObjects.ToAsyncEnumerable())
        {
            ItemController.SetEstimatedMarketValue(estMarketValue.UniqueItemName, estMarketValue.EstimatedMarketValues);
        }
    }

    public static EstQualityValue CalculateNearestToAverage(List<EstQualityValue> estQualityValue)
    {
        if (estQualityValue == null)
        {
            return new EstQualityValue();
        }

        switch (estQualityValue.Count)
        {
            case < 1:
                return new EstQualityValue();
            case < 3:
                return estQualityValue.OrderBy(x => x.MarketValue.IntegerValue).First();
        }

        var sortedList = estQualityValue.OrderBy(x => x.MarketValue.IntegerValue).ToList();
        sortedList.RemoveAt(0);
        sortedList.RemoveAt(sortedList.Count - 1);

        double average = sortedList.Average(x => x.MarketValue.IntegerValue);

        EstQualityValue nearestValue = null;
        double smallestDifference = double.MaxValue;

        foreach (EstQualityValue value in sortedList)
        {
            double difference = Math.Abs(value.MarketValue.IntegerValue - average);

            if (difference < smallestDifference)
            {
                smallestDifference = difference;
                nearestValue = value;
            }
        }

        return nearestValue;
    }

    public async Task LoadFromFileAsync()
    {
        var estimatedMarketValueDtos = await FileController.LoadAsync<List<EstimatedMarketValueDto>>(
            AppDataPaths.UserDataFile(Settings.Default.EstimatedMarketValueFileName));

        var estimatedMarketValueObjects = estimatedMarketValueDtos.Where(x => x.EstimatedMarketValueDtos != null).Select(EstimatesMarketValueMapping.Mapping).ToList();
        _estimatedMarketValueObjects = new ObservableCollection<EstimatedMarketValueObject>(estimatedMarketValueObjects);
    }
}
