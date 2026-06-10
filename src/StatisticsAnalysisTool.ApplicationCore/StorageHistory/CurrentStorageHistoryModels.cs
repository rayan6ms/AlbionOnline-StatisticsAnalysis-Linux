using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.StorageHistory;

public sealed class CurrentVaultDto
{
    public string Location { get; set; } = string.Empty;
    public string MainLocationIndex { get; set; } = string.Empty;
    public CurrentDungeonMapType MapType { get; set; } = CurrentDungeonMapType.Unknown;
    public List<CurrentVaultContainerDto> VaultContainer { get; set; } = [];
}

public sealed class CurrentVaultContainerDto
{
    public DateTime LastUpdate { get; set; }
    public Guid Guid { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public List<CurrentContainerItemDto> Items { get; set; } = [];
}

public sealed class CurrentContainerItemDto
{
    [JsonPropertyName("I")]
    public int ItemIndex { get; set; }

    [JsonPropertyName("Q")]
    public int Quantity { get; set; }
}

public sealed record CurrentVaultInfoEvent(
    long? ObjectId,
    string LocationGuidString,
    IReadOnlyList<Guid> VaultGuidList,
    IReadOnlyList<string> VaultNames,
    IReadOnlyList<string> IconTags,
    IReadOnlyList<int> VaultColors,
    bool IsGuildVault);

public sealed record CurrentDiscoveredVaultItem(
    long ObjectId,
    int ItemIndex,
    int Quantity,
    long CurrentDurabilityIntegerValue = 0);

public sealed record CurrentItemContainerSnapshot(
    Guid PrivateContainerGuid,
    DateTime LastUpdateUtc,
    IReadOnlyList<long> SlotItemIds);

public sealed record CurrentVaultItemMetadata(
    string LocalizedName,
    int Tier,
    int Level,
    double ItemValue,
    double FullDurability,
    double Weight,
    double EstimatedMarketValue);

public sealed record CurrentVaultSearchEntry(
    int ItemIndex,
    string ItemLocalizedName,
    int ItemTier,
    int ItemLevel,
    int Quantity,
    string VaultContainerName,
    string Location,
    string MainLocationIndex,
    string MainLocation,
    CurrentDungeonMapType MapType)
{
    public string FormatLocation(
        string hideoutLabel = "Hideout",
        string islandLabel = "Island") =>
        MapType switch
        {
            CurrentDungeonMapType.Hideout => $"{MainLocation} ({hideoutLabel}: {Location})",
            CurrentDungeonMapType.Island => $"{islandLabel}: {Location}",
            _ => Location
        };
}

public sealed record CurrentVaultContainerState(
    Guid Guid,
    string Name,
    string Icon,
    DateTime LastUpdate,
    bool IsGuildContainer,
    double RepairCosts,
    IReadOnlyList<CurrentContainerItemDto> Items);

public sealed record CurrentVaultState(
    string Location,
    string MainLocationIndex,
    CurrentDungeonMapType MapType,
    IReadOnlyList<CurrentVaultContainerState> Containers);
