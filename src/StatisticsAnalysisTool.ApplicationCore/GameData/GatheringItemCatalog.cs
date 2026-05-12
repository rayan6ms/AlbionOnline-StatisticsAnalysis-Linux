using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

/// <summary>Current WPF Gathering lookup; legacy ItemCatalog normalization stays independent.</summary>
public sealed class GatheringItemCatalog
{
    private readonly ItemCatalog _catalog;
    private readonly CultureInfo _culture;
    private readonly Dictionary<string, ItemCatalogEntry> _clean = new(StringComparer.Ordinal);

    public GatheringItemCatalog(ItemCatalog catalog, CultureInfo culture)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _culture = CultureInfo.ReadOnly((CultureInfo) culture.Clone());
        foreach (var item in catalog.Entries) _clean.TryAdd(item.UniqueName.Split('@')[0], item);
    }

    public bool IsReady => _catalog.HasGatheringMetadata;
    public ItemCatalogEntry? Resolve(string? uniqueName)
    {
        if (string.IsNullOrEmpty(uniqueName)) return null;
        return _catalog.TryGet(uniqueName, out var exact) ? exact : _clean.GetValueOrDefault(uniqueName);
    }

    public GatheringItemContext? Resolve(int index)
    {
        if (!_catalog.TryGet(index, out var item) || item?.GatheringMetadata is null) return null;
        var resolved = Resolve(item.UniqueName)!;
        var fame = resolved.ItemType == ItemCatalogType.Simple
            && int.TryParse(resolved.GatheringMetadata?.FameValue, NumberStyles.Any, _culture, out var parsed) ? parsed : 0;
        return new(item.UniqueName, fame);
    }

    public string? Category(string uniqueName) => Resolve(uniqueName)?.GatheringMetadata?.ShopSubCategory2;
}
