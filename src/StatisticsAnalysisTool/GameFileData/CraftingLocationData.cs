using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.ItemsJsonModel;
using StatisticsAnalysisTool.GameFileData.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.GameFileData;

public static class CraftingLocationData
{
    public const string SourceFileName = "craftingmodifiers.json";
    public const string ModifiedFileName = "craftingmodifiers-modified.json";
    public const decimal FocusProductionBonusPercent =
        CraftingModifierCatalog.FocusProductionBonusPercent;
    private static CraftingModifierCatalog _catalog =
        CraftingModifierCatalog.Empty;

    public static List<CraftingModifierLocationObject> Locations
    {
        get;
        private set;
    }
    = [];

    public static async Task<bool> LoadDataAsync()
    {
        var data = await GameData.LoadDataAsync<CraftingModifierLocationObject, CraftingModifiersRootObject>(
            SourceFileName,
            ModifiedFileName,
            new JsonSerializerOptions()
            {
                ReadCommentHandling = JsonCommentHandling.Skip
            }
        ).ConfigureAwait(false);

        Locations = data;
        _catalog = CreateCatalog(data);
        return data.Count >= 0;
    }

    public static List<CraftingLocationOption> GetCraftingLocations(Item item)
    {
        return _catalog.GetCraftingLocations(
                GetModifierKeys(item),
                CreateWorldCatalog())
            .Select(option => new CraftingLocationOption
            {
                ClusterId = option.ClusterId,
                DisplayName = option.DisplayName,
                ClusterType = option.ClusterType,
                BaseCraftingBonusPercent =
                    option.BaseCraftingBonusPercent,
                MatchingModifierPercent =
                    option.MatchingModifierPercent
            })
            .ToList();
    }

    public static decimal GetExpectedReturnRatePercent(decimal productionBonusPercent)
    {
        return CraftingModifierCatalog.GetExpectedReturnRatePercent(
            productionBonusPercent);
    }

    public static decimal GetExpectedReturnRatePercent(decimal productionBonusPercent, bool usesFocus)
    {
        return CraftingModifierCatalog.GetExpectedReturnRatePercent(
            productionBonusPercent,
            usesFocus);
    }

    internal static IDisposable UseLocationsForTests(List<CraftingModifierLocationObject> locations)
    {
        var previousLocations = Locations;
        var previousCatalog = _catalog;
        Locations = locations ?? [];
        _catalog = CreateCatalog(Locations);
        return new CraftingLocationDataScope(
            previousLocations,
            previousCatalog);
    }

    private static CraftingModifierCatalog CreateCatalog(
        IEnumerable<CraftingModifierLocationObject> locations)
    {
        return new CraftingModifierCatalog(locations.Select(location =>
            new CraftingModifierLocation(
                location.ClusterId ?? string.Empty,
                location.Continent ?? string.Empty,
                location.Biome ?? string.Empty,
                location.ClusterQuality ?? string.Empty,
                CreateBonus(location.CraftingBonus),
                CreateBonus(location.RefiningBonus),
                location.CraftingModifier?
                    .Select(modifier => new CraftingModifier(
                        modifier.Name ?? string.Empty,
                        modifier.Value ?? string.Empty))
                    .ToArray()
                ?? [])));
    }

    private static CraftingModifierBonus CreateBonus(
        CraftingModifierBonusObject bonus)
    {
        return bonus is null
            ? null
            : new CraftingModifierBonus(
                bonus.Value ?? string.Empty,
                bonus.IslandValue ?? string.Empty);
    }

    private static WorldCatalog CreateWorldCatalog()
    {
        return new WorldCatalog((WorldData.MapData ?? []).Select(cluster =>
            new WorldCatalogEntry(
                cluster.Index ?? string.Empty,
                cluster.UniqueName ?? string.Empty,
                cluster.Type ?? string.Empty,
                cluster.File ?? string.Empty,
                cluster.Enabled ?? string.Empty,
                cluster.RareResourceDistribution ?? string.Empty,
                cluster.MiniMapMarkers?.Marker?
                    .Select(marker => marker.Type)
                    .Where(type => !string.IsNullOrWhiteSpace(type))
                    .ToArray()
                ?? [])));
    }

    private static HashSet<string> GetModifierKeys(Item item)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (item?.FullItemInformation == null)
        {
            return keys;
        }

        AddKey(keys, item.FullItemInformation.ShopCategory);
        AddKey(keys, item.FullItemInformation.ShopSubCategory1);
        AddKey(keys, item.FullItemInformation.ShopSubCategory2);
        AddKey(keys, item.FullItemInformation.ShopSubCategory3);

        switch (item.FullItemInformation)
        {
            case Weapon weapon:
                AddKey(keys, weapon.CraftingCategory);
                break;
            case EquipmentItem equipmentItem:
                AddKey(keys, equipmentItem.CraftingCategory);
                break;
            case ConsumableItem consumableItem:
                AddKey(keys, consumableItem.CraftingCategory);
                break;
            case TransformationWeapon transformationWeapon:
                AddKey(keys, transformationWeapon.CraftingCategory);
                break;
            case TrackingItem trackingItem:
                AddKey(keys, trackingItem.CraftingCategory);
                break;
            case SimpleItem simpleItem:
                AddKey(keys, simpleItem.FoodCategory);
                AddKey(keys, simpleItem.ResourceType);
                break;
        }

        var uniqueName = item.UniqueName ?? string.Empty;
        if (uniqueName.Contains("TOOL", StringComparison.OrdinalIgnoreCase))
        {
            AddKey(keys, "tools");
        }

        return keys;
    }

    private static void AddKey(HashSet<string> keys, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        keys.Add(value.Trim().ToLowerInvariant());
    }

    private sealed class CraftingLocationDataScope : IDisposable
    {
        private readonly List<CraftingModifierLocationObject> _previousLocations;
        private readonly CraftingModifierCatalog _previousCatalog;
        private bool _isDisposed;

        public CraftingLocationDataScope(
            List<CraftingModifierLocationObject> previousLocations,
            CraftingModifierCatalog previousCatalog)
        {
            _previousLocations = previousLocations;
            _previousCatalog = previousCatalog;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            Locations = _previousLocations;
            _catalog = _previousCatalog;
            _isDisposed = true;
        }
    }
}
