using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum LootComparatorItemStatus
{
    Unknown,
    Lost,
    Resolved,
    Donated,
    Ignored
}

public enum LootComparatorItemType
{
    Unrecognized,
    Food,
    Potion,
    Mount,
    Weapon,
    Armor,
    Other,
    Bag,
    Cape
}

public enum LootComparatorImportErrorKind
{
    InvalidChestLog,
    InvalidLootLog
}

public sealed record LootComparatorTextSource(string Name, string Content);

public sealed record LootComparatorImportError(
    string SourceName,
    LootComparatorImportErrorKind Kind);

public sealed record LootComparatorImportResult(
    int AddedItems,
    int AddedSources,
    IReadOnlyList<LootComparatorImportError> Errors)
{
    public bool HasErrors => Errors.Count > 0;
}

public enum LootComparatorStateLoadErrorKind
{
    InvalidChestLog,
    InvalidLootLog,
    ChestEntryCountMismatch,
    LootEntryCountMismatch
}

public sealed record LootComparatorStateSources(
    string ChestLogContent,
    int ExpectedChestLogEntryCount,
    string LootLogContent,
    int ExpectedLootLogEntryCount);

public sealed record LootComparatorStateLoadResult(
    bool Succeeded,
    LootComparatorStateLoadErrorKind? Error,
    LootComparatorSnapshot Snapshot);

public sealed record LootComparatorChestLogEntry(
    DateTimeOffset Timestamp,
    string PlayerName,
    string LocalizedName,
    int Enchantment,
    int Quality,
    int Quantity);

public sealed record LootComparatorFilterOptions(
    bool ShowLost,
    bool ShowResolved,
    bool ShowDonated,
    bool ShowTrash,
    bool ShowTier1To3,
    bool ShowTier4,
    bool ShowTier5,
    bool ShowTier6,
    bool ShowTier7,
    bool ShowTier8,
    bool ShowBag,
    bool ShowCape,
    bool ShowWeapon,
    bool ShowArmor,
    bool ShowFood,
    bool ShowPotion,
    bool ShowMount,
    bool ShowOthers)
{
    public static LootComparatorFilterOptions WindowsDefaults { get; } = new(
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true);
}

public sealed record LootComparatorGuildFilter(
    string GuildName,
    bool IsSelected);

public sealed record LootComparatorItemSnapshot(
    DateTimeOffset PickupTime,
    int ItemIndex,
    int Quantity,
    string LootedByName,
    string LootedFromName,
    string LootedFromGuild,
    bool IsTrash,
    LootComparatorItemStatus Status,
    bool IsFromChestLog,
    bool IsVisible,
    string UniqueName,
    string DisplayName,
    int Tier,
    int EnchantmentLevel,
    LootComparatorItemType ItemType)
{
    public ItemCatalogEntry? Item { get; init; }
    public string ItemIdentifier { get; init; } = string.Empty;
    public string ClusterName { get; init; } = string.Empty;
}

public sealed record LootComparatorPlayerSnapshot(
    string PlayerName,
    string PlayerGuild,
    string PlayerAlliance,
    IReadOnlyList<LootComparatorItemSnapshot> Items,
    bool IsVisible)
{
    public string DisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(PlayerName))
            {
                return string.Empty;
            }

            var affiliations = new[] { PlayerGuild, PlayerAlliance }
                .Where(value => !string.IsNullOrWhiteSpace(value));
            var suffix = string.Join(", ", affiliations);
            return suffix.Length > 0
                ? $"{PlayerName} ({suffix})"
                : PlayerName;
        }
    }

    public IReadOnlyList<LootComparatorItemSnapshot> VisibleItems =>
        Items.Where(item => item.IsVisible).ToArray();
}

public sealed record LootComparatorSnapshot(
    IReadOnlyList<LootComparatorPlayerSnapshot> Players,
    IReadOnlyList<LootComparatorGuildFilter> GuildFilters,
    IReadOnlyList<LootComparatorChestLogEntry> ChestLogEntries,
    LootComparatorFilterOptions Filters,
    int LootLogFileCount,
    int ChestLogSourceCount,
    bool HasCompared,
    DateTimeOffset UpdatedAt)
{
    public IReadOnlyList<LootComparatorPlayerSnapshot> VisiblePlayers =>
        Players.Where(player => player.IsVisible).ToArray();

    public int LootLogItemCount => Players
        .SelectMany(player => player.Items)
        .Count(item => !item.IsFromChestLog);

    public static LootComparatorSnapshot Empty(DateTimeOffset updatedAt) =>
        new(
            [],
            [],
            [],
            LootComparatorFilterOptions.WindowsDefaults,
            0,
            0,
            false,
            updatedAt);
}

public sealed record LootComparatorChestHeaderAliases(
    IReadOnlyCollection<string> Date,
    IReadOnlyCollection<string> Player,
    IReadOnlyCollection<string> Item,
    IReadOnlyCollection<string> Enchantment,
    IReadOnlyCollection<string> Quality,
    IReadOnlyCollection<string> Quantity)
{
    public static LootComparatorChestHeaderAliases WindowsFallbacks { get; } =
        new(
            ["Datum", "Date"],
            ["Spieler", "Player"],
            ["Gegenstand", "Item"],
            ["Verzauberung", "Enchantment"],
            ["Qualität", "Qualitat", "Quality"],
            ["Anzahl", "Amount"]);
}
