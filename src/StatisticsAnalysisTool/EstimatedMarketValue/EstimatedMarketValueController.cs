using Serilog;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Properties;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.EstimatedMarketValue;

public static class EstimatedMarketValueController
{
    private static ObservableCollection<EstimatedMarketValueObject> _estimatedMarketValueObjects = new();

    public static void Add(int itemId, long estimatedMarketValueInternal, ItemQuality quality = ItemQuality.Unknown)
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

    public static async Task SetAllEstimatedMarketValuesToItemsAsync()
    {
        await EstimatedMarketValueLoadSequence.BackfillAsync(_estimatedMarketValueObjects,
            value => ItemController.SetEstimatedMarketValue(value.UniqueItemName, value.EstimatedMarketValues));
    }

    public static EstQualityValue CalculateNearestToAverage(List<EstQualityValue> estQualityValue)
    {
        return EstimatedMarketValueSelection.CalculateNearestToAverage(estQualityValue,
            value => value.MarketValue.IntegerValue, () => new EstQualityValue());
    }

    #region Load / Save local file data

    public static async Task LoadFromFileAsync()
    {
        await EstimatedMarketValueLoadSequence.LoadAsync(
            () => FileController.LoadAsync<List<EstimatedMarketValueDto>>(
                AppDataPaths.UserDataFile(Settings.Default.EstimatedMarketValueFileName)),
            row => row.EstimatedMarketValueDtos != null, EstimatesMarketValueMapping.Mapping,
            values => _estimatedMarketValueObjects = values);
    }

    public static async Task SaveInFileAsync()
    {
        await EstimatedMarketValueSaveSequence.SaveAsync(AppDataPaths.TryEnsureUserDataDirectory,
            () => _estimatedMarketValueObjects, EstimatesMarketValueMapping.Mapping,
            () => AppDataPaths.UserDataFile(Settings.Default.EstimatedMarketValueFileName),
            (values, path) => FileController.SaveAsync(values, path), () => Log.Information("Estimated market values saved"));
    }

    #endregion
}
