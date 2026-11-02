using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Dungeon.Models;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.Properties;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.Dungeon;

public sealed class MistsData
{
    private static MistsCatalog _catalog = MistsCatalog.Empty;

    public static int GetTier(string worldMapDataType)
    {
        return _catalog.GetTier(worldMapDataType);
    }

    public static MistsJsonObject Get(string worldMapDataType)
    {
        return ToWindowsModel(
            _catalog.GetByIdOrDefault(worldMapDataType));
    }

    public static async Task<bool> LoadDataAsync()
    {
        var mists = await GameData.LoadDataAsync<MistsJsonObject, MistsJsonRootObject>(
            Settings.Default.MistsDataFileName,
            Settings.Default.ModifiedMistsDataFileName,
            new JsonSerializerOptions()
            {
                NumberHandling = JsonNumberHandling.AllowReadingFromString,
                ReadCommentHandling = JsonCommentHandling.Skip
            }).ConfigureAwait(false);

        _catalog = new MistsCatalog(
            mists.Select(ToCatalogEntry));
        return mists.Count >= 0;
    }

    private static MistsCatalogEntry ToCatalogEntry(
        MistsJsonObject mist)
    {
        return new MistsCatalogEntry(
            mist?.Id ?? string.Empty,
            mist?.TemplatePool ?? string.Empty,
            mist?.ClusterTier ?? string.Empty,
            mist?.SubBiome ?? string.Empty);
    }

    private static MistsJsonObject ToWindowsModel(
        MistsCatalogEntry entry)
    {
        return entry is null
            ? new MistsJsonObject()
            : new MistsJsonObject
            {
                Id = entry.Id,
                TemplatePool = entry.TemplatePool,
                ClusterTier = entry.ClusterTier,
                SubBiome = entry.SubBiome
            };
    }
}
