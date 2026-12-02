using System.Globalization;
using System.Text;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class LootComparatorService
{
    private const double LootLogResidualTimeToleranceSeconds = 1;
    private const double LootLogOffsetGroupingToleranceSeconds = 1;
    private const double LootLogSingleMatchOffsetLimitSeconds = 10;
    private const double LootLogOffsetSearchLimitSeconds = 300;
    private static readonly string[] SupportedTimestampFormats =
    [
        "MM/dd/yyyy HH:mm:ss",
        "dd/MM/yyyy HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "dd.MM.yyyy HH:mm:ss"
    ];

    private static readonly string[] LootLogHeaderColumns =
    [
        "timestamp_utc",
        "looted_by__alliance",
        "looted_by__guild",
        "looted_by__name",
        "item_id",
        "item_name",
        "quantity",
        "looted_from__alliance",
        "looted_from__guild",
        "looted_from__name"
    ];

    private readonly object _sync = new();
    private readonly List<MutableLootItem> _lootLogItems = [];
    private readonly List<MutableLootItem> _comparedChestItems = [];
    private readonly List<LootComparatorChestLogEntry> _chestLogItems = [];
    private readonly HashSet<LootComparatorChestLogEntry> _chestLogItemSet =
        new(ChestLogItemEqualityComparer.Instance);
    private readonly Dictionary<string, bool> _guildSelections =
        new(StringComparer.OrdinalIgnoreCase);
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private LootComparatorFilterOptions _filters =
        LootComparatorFilterOptions.WindowsDefaults;
    private LootComparatorChestHeaderAliases _chestHeaderAliases =
        LootComparatorChestHeaderAliases.WindowsFallbacks;
    private string _cultureName = "en-US";
    private int _lootLogFileCount;
    private int _chestLogSourceCount;
    private bool _hasCompared;

    public LootComparatorService(DateTimeOffset? startedAt = null)
    {
        Current = LootComparatorSnapshot.Empty(
            startedAt ?? DateTimeOffset.UtcNow);
    }

    public LootComparatorSnapshot Current { get; private set; }

    public LootComparatorSnapshot SetItemCatalog(
        ItemCatalog itemCatalog,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(itemCatalog);
        lock (_sync)
        {
            _itemCatalog = itemCatalog;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot SetCulture(
        string? cultureName,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _cultureName = string.IsNullOrWhiteSpace(cultureName)
                ? "en-US"
                : cultureName.Trim();
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot SetChestHeaderAliases(
        LootComparatorChestHeaderAliases aliases,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        lock (_sync)
        {
            _chestHeaderAliases = MergeHeaderAliases(
                LootComparatorChestHeaderAliases.WindowsFallbacks,
                aliases);
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot SetFilters(
        LootComparatorFilterOptions filters,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(filters);
        lock (_sync)
        {
            _filters = filters;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot SetGuildSelected(
        string guildName,
        bool isSelected,
        DateTimeOffset? observedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(guildName);
        lock (_sync)
        {
            var existingGuild = _guildSelections.Keys.FirstOrDefault(name =>
                string.Equals(
                    name,
                    guildName,
                    StringComparison.OrdinalIgnoreCase));
            if (existingGuild is not null)
            {
                _guildSelections[existingGuild] = isSelected;
            }

            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot SetAllGuildsSelected(
        bool isSelected,
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            foreach (var guildName in _guildSelections.Keys.ToArray())
            {
                _guildSelections[guildName] = isSelected;
            }

            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorImportResult ImportChestText(
        string content,
        DateTimeOffset? observedAt = null)
    {
        return ImportChestSources(
            [new LootComparatorTextSource("pasted text", content)],
            observedAt);
    }

    public LootComparatorImportResult ImportChestSources(
        IEnumerable<LootComparatorTextSource> sources,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        lock (_sync)
        {
            var addedItems = 0;
            var addedSources = 0;
            var errors = new List<LootComparatorImportError>();
            foreach (var source in sources)
            {
                if (!TryReadChestLog(source.Content, out var parsedItems))
                {
                    errors.Add(new LootComparatorImportError(
                        source.Name,
                        LootComparatorImportErrorKind.InvalidChestLog));
                    continue;
                }

                var sourceAddedItems = 0;
                foreach (var item in parsedItems)
                {
                    if (item.Quantity <= 0 || !_chestLogItemSet.Add(item))
                    {
                        continue;
                    }

                    _chestLogItems.Add(item);
                    sourceAddedItems++;
                }

                if (sourceAddedItems <= 0)
                {
                    continue;
                }

                addedItems += sourceAddedItems;
                addedSources++;
            }

            _chestLogSourceCount += addedSources;
            UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
            return new LootComparatorImportResult(
                addedItems,
                addedSources,
                errors);
        }
    }

    public LootComparatorImportResult ImportLootLogSources(
        IEnumerable<LootComparatorTextSource> sources,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        lock (_sync)
        {
            var addedItems = 0;
            var addedSources = 0;
            var errors = new List<LootComparatorImportError>();
            foreach (var source in sources)
            {
                if (!TryReadLootLog(source.Content, out var parsedItems))
                {
                    errors.Add(new LootComparatorImportError(
                        source.Name,
                        LootComparatorImportErrorKind.InvalidLootLog));
                    continue;
                }

                var sourceAddedItems = AddLootLogItems(parsedItems);

                if (sourceAddedItems <= 0)
                {
                    continue;
                }

                addedItems += sourceAddedItems;
                addedSources++;
            }

            _lootLogFileCount += addedSources;
            UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
            return new LootComparatorImportResult(
                addedItems,
                addedSources,
                errors);
        }
    }

    public LootComparatorSnapshot Compare(DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _comparedChestItems.Clear();
            foreach (var item in _lootLogItems)
            {
                item.Status = LootComparatorItemStatus.Unknown;
            }

            var lastLootLogTime = _lootLogItems.Count > 0
                ? _lootLogItems.Max(item => item.PickupTime)
                : (DateTimeOffset?) null;
            var candidates = _lootLogItems
                .GroupBy(
                    item => new LootItemKey(
                        item.LootedByName,
                        item.ItemIndex,
                        item.Quantity),
                    LootItemKeyComparer.Instance)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderByDescending(item => item.PickupTime)
                        .ToList(),
                    LootItemKeyComparer.Instance);
            var matchedItems = new HashSet<MutableLootItem>();

            foreach (var chestEntry in _chestLogItems
                         .OrderBy(item => item.Timestamp))
            {
                if (!_itemCatalog.TryGetByLocalizedName(
                        chestEntry.LocalizedName,
                        chestEntry.Enchantment,
                        out var catalogItem)
                    || catalogItem is null)
                {
                    continue;
                }

                var status = lastLootLogTime is null
                             || chestEntry.Timestamp > lastLootLogTime
                    ? LootComparatorItemStatus.Donated
                    : LootComparatorItemStatus.Ignored;
                var key = new LootItemKey(
                    chestEntry.PlayerName,
                    catalogItem.Index,
                    chestEntry.Quantity);
                MutableLootItem? matchedItem = null;
                if (candidates.TryGetValue(key, out var matchingCandidates))
                {
                    matchedItem = matchingCandidates.FirstOrDefault(item =>
                        !matchedItems.Contains(item)
                        && item.PickupTime < chestEntry.Timestamp);
                }

                if (matchedItem is not null)
                {
                    matchedItems.Add(matchedItem);
                    matchedItem.Status = LootComparatorItemStatus.Resolved;
                    continue;
                }

                _comparedChestItems.Add(new MutableLootItem(
                    chestEntry.Timestamp,
                    string.Empty,
                    string.Empty,
                    chestEntry.PlayerName,
                    catalogItem.Index,
                    chestEntry.Quantity,
                    string.Empty,
                    string.Empty,
                    string.Empty)
                {
                    IsFromChestLog = true,
                    IsTrash = IsTrash(catalogItem),
                    Status = status
                });
            }

            MarkLostItems();
            _hasCompared = true;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot ClearChestLogs(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _chestLogItems.Clear();
            _chestLogItemSet.Clear();
            _comparedChestItems.Clear();
            _chestLogSourceCount = 0;
            foreach (var item in _lootLogItems)
            {
                item.Status = LootComparatorItemStatus.Unknown;
            }

            _hasCompared = false;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorStateLoadResult LoadState(
        LootComparatorStateSources sources,
        DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentOutOfRangeException.ThrowIfNegative(
            sources.ExpectedChestLogEntryCount);
        ArgumentOutOfRangeException.ThrowIfNegative(
            sources.ExpectedLootLogEntryCount);

        lock (_sync)
        {
            List<LootComparatorChestLogEntry> chestItems = [];
            List<MutableLootItem> lootItems = [];
            if (sources.ExpectedChestLogEntryCount > 0)
            {
                if (!TryReadChestLog(
                        sources.ChestLogContent,
                        out chestItems))
                {
                    return FailedStateLoad(
                        LootComparatorStateLoadErrorKind.InvalidChestLog);
                }

                if (chestItems.Count
                    != sources.ExpectedChestLogEntryCount)
                {
                    return FailedStateLoad(
                        LootComparatorStateLoadErrorKind
                            .ChestEntryCountMismatch);
                }
            }

            if (sources.ExpectedLootLogEntryCount > 0)
            {
                if (!TryReadLootLog(
                        sources.LootLogContent,
                        out lootItems))
                {
                    return FailedStateLoad(
                        LootComparatorStateLoadErrorKind.InvalidLootLog);
                }

                if (lootItems.Count != sources.ExpectedLootLogEntryCount)
                {
                    return FailedStateLoad(
                        LootComparatorStateLoadErrorKind
                            .LootEntryCountMismatch);
                }
            }

            _chestLogItems.Clear();
            _chestLogItemSet.Clear();
            _lootLogItems.Clear();
            _comparedChestItems.Clear();
            foreach (var item in chestItems)
            {
                if (item.Quantity > 0 && _chestLogItemSet.Add(item))
                {
                    _chestLogItems.Add(item);
                }
            }

            AddLootLogItems(lootItems);

            _chestLogSourceCount = _chestLogItems.Count > 0 ? 1 : 0;
            _lootLogFileCount = _lootLogItems.Count > 0 ? 1 : 0;
            _hasCompared = false;
            var snapshot = UpdateCurrent(
                observedAt ?? DateTimeOffset.UtcNow);
            return new LootComparatorStateLoadResult(
                true,
                null,
                snapshot);
        }
    }

    public LootComparatorSnapshot ClearLootLogs(
        DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            _lootLogItems.Clear();
            _comparedChestItems.Clear();
            _lootLogFileCount = 0;
            _hasCompared = false;
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public LootComparatorSnapshot RemovePlayer(
        string playerName,
        DateTimeOffset? observedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerName);
        lock (_sync)
        {
            _lootLogItems.RemoveAll(item => string.Equals(
                item.LootedByName,
                playerName,
                StringComparison.OrdinalIgnoreCase));
            _comparedChestItems.RemoveAll(item => string.Equals(
                item.LootedByName,
                playerName,
                StringComparison.OrdinalIgnoreCase));
            var removedChest = _chestLogItems.RemoveAll(item => string.Equals(
                item.PlayerName,
                playerName,
                StringComparison.OrdinalIgnoreCase));
            if (removedChest > 0)
            {
                _chestLogItemSet.Clear();
                foreach (var remaining in _chestLogItems)
                {
                    _chestLogItemSet.Add(remaining);
                }
            }
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    private void MarkLostItems()
    {
        var itemsBySource = _lootLogItems
            .Where(item => !string.IsNullOrWhiteSpace(item.LootedFromName))
            .GroupBy(
                item => new LootItemKey(
                    item.LootedFromName,
                    item.ItemIndex,
                    item.Quantity),
                LootItemKeyComparer.Instance)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(item => item.PickupTime).ToList(),
                LootItemKeyComparer.Instance);

        foreach (var item in _lootLogItems)
        {
            if (item.Status != LootComparatorItemStatus.Unknown)
            {
                continue;
            }

            var key = new LootItemKey(
                item.LootedByName,
                item.ItemIndex,
                item.Quantity);
            if (itemsBySource.TryGetValue(key, out var laterLoots)
                && laterLoots.Any(laterLoot =>
                    !ReferenceEquals(laterLoot, item)
                    && laterLoot.PickupTime > item.PickupTime))
            {
                item.Status = LootComparatorItemStatus.Lost;
            }
        }
    }

    private LootComparatorStateLoadResult FailedStateLoad(
        LootComparatorStateLoadErrorKind error)
    {
        return new LootComparatorStateLoadResult(
            false,
            error,
            Current);
    }

    private LootComparatorSnapshot UpdateCurrent(DateTimeOffset observedAt)
    {
        var mutablePlayers = BuildPlayers();
        RefreshGuildFilters(mutablePlayers);
        var guildFilters = _guildSelections
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new LootComparatorGuildFilter(
                pair.Key,
                pair.Value))
            .ToArray();
        var selectedGuilds = guildFilters
            .Where(filter => filter.IsSelected)
            .Select(filter => filter.GuildName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var isGuildRestricted = guildFilters.Length > 0
                                && selectedGuilds.Count < guildFilters.Length;

        var players = mutablePlayers
            .OrderBy(player => player.PlayerName, StringComparer.Ordinal)
            .Select(player => CreatePlayerSnapshot(
                player,
                isGuildRestricted,
                selectedGuilds))
            .ToArray();
        Current = new LootComparatorSnapshot(
            players,
            guildFilters,
            _chestLogItems.ToArray(),
            _filters,
            _lootLogFileCount,
            _chestLogSourceCount,
            _hasCompared,
            observedAt);
        return Current;
    }

    private List<MutablePlayer> BuildPlayers()
    {
        var players = new List<MutablePlayer>();
        var playersByName = new Dictionary<string, MutablePlayer>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var item in _lootLogItems.Concat(_comparedChestItems))
        {
            if (!playersByName.TryGetValue(item.LootedByName, out var player))
            {
                player = new MutablePlayer(item.LootedByName);
                players.Add(player);
                playersByName[item.LootedByName] = player;
            }

            if (!item.IsFromChestLog)
            {
                if (string.IsNullOrWhiteSpace(player.PlayerGuild)
                    && !string.IsNullOrWhiteSpace(item.LootedByGuild))
                {
                    player.PlayerGuild = item.LootedByGuild;
                }

                if (string.IsNullOrWhiteSpace(player.PlayerAlliance)
                    && !string.IsNullOrWhiteSpace(item.LootedByAlliance))
                {
                    player.PlayerAlliance = item.LootedByAlliance;
                }
            }

            player.Items.Add(item);
        }

        return players;
    }

    private void RefreshGuildFilters(IReadOnlyCollection<MutablePlayer> players)
    {
        var guilds = players
            .Select(player => player.PlayerGuild)
            .Where(guild => !string.IsNullOrWhiteSpace(guild))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(guild => guild, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var activeGuilds = guilds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var staleGuild in _guildSelections.Keys
                     .Where(guild => !activeGuilds.Contains(guild))
                     .ToArray())
        {
            _guildSelections.Remove(staleGuild);
        }

        foreach (var guild in guilds)
        {
            _guildSelections.TryAdd(guild, true);
        }
    }

    private LootComparatorPlayerSnapshot CreatePlayerSnapshot(
        MutablePlayer player,
        bool isGuildRestricted,
        IReadOnlySet<string> selectedGuilds)
    {
        var guildIsVisible = !isGuildRestricted
                             || (!string.IsNullOrWhiteSpace(player.PlayerGuild)
                                 && selectedGuilds.Contains(
                                     player.PlayerGuild));
        var items = player.Items
            .Select(item => CreateItemSnapshot(item, guildIsVisible))
            .ToArray();
        return new LootComparatorPlayerSnapshot(
            player.PlayerName,
            player.PlayerGuild,
            player.PlayerAlliance,
            items,
            items.Any(item => item.IsVisible));
    }

    private LootComparatorItemSnapshot CreateItemSnapshot(
        MutableLootItem item,
        bool guildIsVisible)
    {
        _itemCatalog.TryGet(item.ItemIndex, out var catalogItem);
        var itemType = ClassifyItemType(catalogItem);
        var isVisible = guildIsVisible
                        && IsStatusVisible(item)
                        && IsTierVisible(catalogItem)
                        && IsTypeVisible(catalogItem, itemType);
        return new LootComparatorItemSnapshot(
            item.PickupTime,
            item.ItemIndex,
            item.Quantity,
            item.LootedByName,
            item.LootedFromName,
            item.LootedFromGuild,
            item.IsTrash,
            item.Status,
            item.IsFromChestLog,
            isVisible,
            catalogItem?.UniqueName ?? string.Empty,
            catalogItem?.GetLocalizedName(_cultureName) ?? string.Empty,
            catalogItem?.Tier ?? 0,
            catalogItem?.EnchantmentLevel ?? 0,
            itemType)
        {
            Item = catalogItem,
            ItemIdentifier = item.ItemIdentifier,
            ClusterName = item.ClusterName
        };
    }

    private bool IsStatusVisible(MutableLootItem item)
    {
        if (item.IsTrash && !_filters.ShowTrash)
        {
            return false;
        }

        return item.Status switch
        {
            LootComparatorItemStatus.Lost => _filters.ShowLost,
            LootComparatorItemStatus.Resolved => _filters.ShowResolved,
            LootComparatorItemStatus.Donated => _filters.ShowDonated,
            _ => true
        };
    }

    private bool IsTierVisible(ItemCatalogEntry? item)
    {
        if (item is null)
        {
            return _filters.ShowOthers;
        }

        return item.Tier switch
        {
            >= 1 and <= 3 => _filters.ShowTier1To3,
            4 => _filters.ShowTier4,
            5 => _filters.ShowTier5,
            6 => _filters.ShowTier6,
            7 => _filters.ShowTier7,
            8 => _filters.ShowTier8,
            _ => false
        };
    }

    private bool IsTypeVisible(
        ItemCatalogEntry? item,
        LootComparatorItemType itemType)
    {
        if (item is null)
        {
            return _filters.ShowOthers;
        }

        return itemType switch
        {
            LootComparatorItemType.Food => _filters.ShowFood,
            LootComparatorItemType.Potion => _filters.ShowPotion,
            LootComparatorItemType.Mount => _filters.ShowMount,
            LootComparatorItemType.Weapon => _filters.ShowWeapon,
            LootComparatorItemType.Armor => _filters.ShowArmor,
            LootComparatorItemType.Other => _filters.ShowOthers,
            LootComparatorItemType.Bag => _filters.ShowBag,
            LootComparatorItemType.Cape => _filters.ShowCape,
            _ => false
        };
    }

    private bool TryReadChestLog(
        string? content,
        out List<LootComparatorChestLogEntry> items)
    {
        items = [];
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        using var reader = new StringReader(content);
        var hasDataLine = false;
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (IsChestHeader(line))
            {
                continue;
            }

            hasDataLine = true;
            if (!TryParseChestLogLine(line, out var item))
            {
                return false;
            }

            items.Add(item);
        }

        return hasDataLine;
    }

    private bool IsChestHeader(string line)
    {
        var values = SplitChestLine(line);
        return values.Length >= 6
               && IsAlias(values[0], _chestHeaderAliases.Date)
               && IsAlias(values[1], _chestHeaderAliases.Player)
               && IsAlias(values[2], _chestHeaderAliases.Item)
               && IsAlias(values[3], _chestHeaderAliases.Enchantment)
               && IsAlias(values[4], _chestHeaderAliases.Quality)
               && IsAlias(values[5], _chestHeaderAliases.Quantity);
    }

    private static bool TryParseChestLogLine(
        string line,
        out LootComparatorChestLogEntry item)
    {
        item = default!;
        var values = SplitChestLine(line);
        if (values.Length != 6
            || values[5].Length <= 0
            || !TryParseChestTimestamp(values[0], out var timestamp)
            || !int.TryParse(
                values[3],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var enchantment)
            || !int.TryParse(
                values[4],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var quality)
            || !int.TryParse(
                values[5],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var quantity)
            || string.IsNullOrWhiteSpace(values[1])
            || string.IsNullOrWhiteSpace(values[2]))
        {
            return false;
        }

        item = new LootComparatorChestLogEntry(
            timestamp,
            values[1],
            values[2],
            enchantment,
            quality,
            quantity);
        return true;
    }

    private bool TryReadLootLog(
        string? content,
        out List<MutableLootItem> items)
    {
        items = [];
        var isHeaderLine = true;
        using var reader = new StringReader(content ?? string.Empty);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (!TrySplitDelimitedLine(line, ';', out var values))
            {
                return false;
            }

            TrimDelimitedValues(values);
            if (isHeaderLine)
            {
                if (!IsLootLogHeader(values))
                {
                    return false;
                }

                isHeaderLine = false;
                continue;
            }

            if (IsNonLootEventRow(values))
            {
                continue;
            }

            if (!TryParseLootLogFields(values, out var item))
            {
                return false;
            }

            items.Add(item);
        }

        return !isHeaderLine && items.Count > 0;
    }

    private bool TryParseLootLogFields(
        string[] values,
        out MutableLootItem item)
    {
        item = default!;
        if (values.Length < 10
            || !TryParseLootTimestamp(values[0], out var pickupTime)
            || !int.TryParse(
                values[6],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var quantity)
            || quantity <= 0
            || string.IsNullOrWhiteSpace(values[3])
            || !TryResolveLootLogItem(
                values[4],
                values[5],
                out var catalogItem)
            || catalogItem is null)
        {
            return false;
        }

        item = new MutableLootItem(
            pickupTime,
            values[1],
            values[2],
            values[3],
            catalogItem.Index,
            quantity,
            values[7],
            values[8],
            values[9])
        {
            IsTrash = IsTrash(catalogItem),
            ItemIdentifier = string.IsNullOrWhiteSpace(values[4])
                ? catalogItem.UniqueName
                : values[4],
            ClusterName = values.Length > 15 ? values[15] : string.Empty
        };
        return true;
    }

    private bool TryResolveLootLogItem(
        string itemIdentifier,
        string localizedName,
        out ItemCatalogEntry? item)
    {
        if (int.TryParse(
                itemIdentifier,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var itemIndex))
        {
            return _itemCatalog.TryGet(itemIndex, out item);
        }

        if (_itemCatalog.TryGet(itemIdentifier, out item))
        {
            return true;
        }

        var cleanIdentifier = GetCleanUniqueName(itemIdentifier);
        if (!string.Equals(
                cleanIdentifier,
                itemIdentifier,
                StringComparison.Ordinal)
            && _itemCatalog.TryGet(cleanIdentifier, out item))
        {
            return true;
        }

        return _itemCatalog.TryGetByLocalizedName(
            localizedName,
            GetEnchantmentLevel(itemIdentifier),
            out item);
    }

    private static bool TryParseLootTimestamp(
        string value,
        out DateTimeOffset timestamp)
    {
        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsedOffset))
        {
            timestamp = parsedOffset.ToUniversalTime();
            return true;
        }

        if (DateTime.TryParseExact(
                value,
                SupportedTimestampFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                | DateTimeStyles.AdjustToUniversal,
                out var parsedExact)
            || DateTime.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                | DateTimeStyles.AdjustToUniversal,
                out parsedExact))
        {
            timestamp = new DateTimeOffset(parsedExact, TimeSpan.Zero);
            return true;
        }

        timestamp = default;
        return false;
    }

    private static bool TryParseChestTimestamp(
        string value,
        out DateTimeOffset timestamp)
    {
        if (DateTime.TryParseExact(
                value,
                SupportedTimestampFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal
                | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            timestamp = new DateTimeOffset(parsed, TimeSpan.Zero);
            return true;
        }

        timestamp = default;
        return false;
    }

    private static bool IsLootLogHeader(string[] values)
    {
        return values.Length >= LootLogHeaderColumns.Length
               && LootLogHeaderColumns
                   .Select((column, index) => string.Equals(
                       values[index],
                       column,
                       StringComparison.OrdinalIgnoreCase))
                   .All(matches => matches);
    }

    private static bool IsNonLootEventRow(string[] values)
    {
        return values.Length >= LootLogHeaderColumns.Length
               && string.IsNullOrWhiteSpace(values[3])
               && string.IsNullOrWhiteSpace(values[4])
               && string.IsNullOrWhiteSpace(values[5])
               && string.IsNullOrWhiteSpace(values[6]);
    }

    private static string[] SplitChestLine(string line)
    {
        var delimiter = line.Contains('\t') ? '\t' : ',';
        if (!TrySplitDelimitedLine(line, delimiter, out var values))
        {
            return [];
        }

        TrimDelimitedValues(values);
        return values;
    }

    private static bool TrySplitDelimitedLine(
        string line,
        char delimiter,
        out string[] values)
    {
        values = [];
        var fields = new List<string>();
        var currentField = new StringBuilder();
        var isInsideQuotes = false;
        for (var index = 0; index < line.Length; index++)
        {
            var current = line[index];
            if (current == '"')
            {
                if (isInsideQuotes
                    && index + 1 < line.Length
                    && line[index + 1] == '"')
                {
                    currentField.Append('"');
                    index++;
                    continue;
                }

                isInsideQuotes = !isInsideQuotes;
                continue;
            }

            if (current == delimiter && !isInsideQuotes)
            {
                fields.Add(currentField.ToString());
                currentField.Clear();
                continue;
            }

            currentField.Append(current);
        }

        if (isInsideQuotes)
        {
            return false;
        }

        fields.Add(currentField.ToString());
        values = fields.ToArray();
        return true;
    }

    private static void TrimDelimitedValues(string[] values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = values[index].Trim().TrimStart('\uFEFF');
        }
    }

    private static bool IsAlias(
        string value,
        IReadOnlyCollection<string> aliases)
    {
        return aliases.Any(alias => string.Equals(
            value,
            alias,
            StringComparison.OrdinalIgnoreCase));
    }

    private static LootComparatorChestHeaderAliases MergeHeaderAliases(
        LootComparatorChestHeaderAliases first,
        LootComparatorChestHeaderAliases second)
    {
        static IReadOnlyCollection<string> Merge(
            IEnumerable<string> left,
            IEnumerable<string> right)
        {
            return left.Concat(right)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        return new LootComparatorChestHeaderAliases(
            Merge(first.Date, second.Date),
            Merge(first.Player, second.Player),
            Merge(first.Item, second.Item),
            Merge(first.Enchantment, second.Enchantment),
            Merge(first.Quality, second.Quality),
            Merge(first.Quantity, second.Quantity));
    }

    private sealed class ChestLogItemEqualityComparer
        : IEqualityComparer<LootComparatorChestLogEntry>
    {
        public static ChestLogItemEqualityComparer Instance { get; } = new();

        public bool Equals(
            LootComparatorChestLogEntry? x,
            LootComparatorChestLogEntry? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            if (x is null || y is null)
            {
                return false;
            }

            return IsSameChestLogItem(x, y);
        }

        public int GetHashCode(LootComparatorChestLogEntry obj)
        {
            var hash = new HashCode();
            hash.Add(obj.Timestamp);
            hash.Add(obj.PlayerName, StringComparer.OrdinalIgnoreCase);
            hash.Add(obj.LocalizedName, StringComparer.OrdinalIgnoreCase);
            hash.Add(obj.Enchantment);
            hash.Add(obj.Quality);
            hash.Add(obj.Quantity);
            return hash.ToHashCode();
        }
    }

    private static bool IsSameChestLogItem(
        LootComparatorChestLogEntry first,
        LootComparatorChestLogEntry second)
    {
        return first.Timestamp == second.Timestamp
               && string.Equals(
                   first.PlayerName,
                   second.PlayerName,
                   StringComparison.OrdinalIgnoreCase)
               && string.Equals(
                   first.LocalizedName,
                   second.LocalizedName,
                   StringComparison.OrdinalIgnoreCase)
               && first.Enchantment == second.Enchantment
               && first.Quality == second.Quality
               && first.Quantity == second.Quantity;
    }

    private int AddLootLogItems(IReadOnlyCollection<MutableLootItem> items)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        var comparer = LootLogDuplicateKeyComparer.Instance;
        var existingByKey = _lootLogItems
            .Where(item => !item.IsFromChestLog)
            .GroupBy(CreateLootLogDuplicateKey, comparer)
            .ToDictionary(
                group => group.Key,
                group => group.ToList(),
                comparer);
        var timeOffset = EstimateLootLogTimeOffset(
            items,
            existingByKey,
            comparer);
        var matchedExisting = new HashSet<MutableLootItem>();
        var added = 0;
        foreach (var item in items)
        {
            if (TryFindDuplicateLootLogItem(
                    item,
                    timeOffset,
                    existingByKey,
                    matchedExisting))
            {
                continue;
            }

            item.PickupTime = item.PickupTime.Add(timeOffset);
            _lootLogItems.Add(item);
            added++;
        }

        return added;
    }

    private static TimeSpan EstimateLootLogTimeOffset(
        IReadOnlyCollection<MutableLootItem> importedItems,
        IReadOnlyDictionary<LootLogDuplicateKey, List<MutableLootItem>>
            existingByKey,
        IEqualityComparer<LootLogDuplicateKey> comparer)
    {
        if (existingByKey.Count == 0)
        {
            return TimeSpan.Zero;
        }

        var candidates = new List<double>();
        foreach (var importedGroup in importedItems
                     .GroupBy(CreateLootLogDuplicateKey, comparer))
        {
            var groupItems = importedGroup.ToList();
            if (groupItems.Count != 1
                || !existingByKey.TryGetValue(
                    importedGroup.Key,
                    out var existingItems))
            {
                continue;
            }

            var matchingExisting = existingItems.Where(item =>
                    AreLootLogClustersMatching(
                        item.ClusterName,
                        groupItems[0].ClusterName))
                .ToList();
            if (matchingExisting.Count == 1)
            {
                AddOffsetCandidate(
                    candidates,
                    matchingExisting[0],
                    groupItems[0]);
            }
        }

        if (candidates.Count == 0)
        {
            foreach (var imported in importedItems)
            {
                if (!existingByKey.TryGetValue(
                        CreateLootLogDuplicateKey(imported),
                        out var existingItems))
                {
                    continue;
                }

                var nearestOffset = existingItems
                    .Where(item => AreLootLogClustersMatching(
                        item.ClusterName,
                        imported.ClusterName))
                    .Select(item => (double?)(item.PickupTime
                                              - imported.PickupTime)
                        .TotalSeconds)
                    .Where(offset => Math.Abs(offset.GetValueOrDefault())
                                     <= LootLogOffsetSearchLimitSeconds)
                    .OrderBy(offset => Math.Abs(offset.GetValueOrDefault()))
                    .FirstOrDefault();
                if (nearestOffset.HasValue)
                {
                    candidates.Add(nearestOffset.Value);
                }
            }
        }

        if (candidates.Count == 0)
        {
            return TimeSpan.Zero;
        }

        var count = candidates.Count;
        var sortedValues = new double[count];
        var originalIndices = new int[count];
        for (var i = 0; i < count; i++)
        {
            sortedValues[i] = candidates[i];
            originalIndices[i] = i;
        }

        Array.Sort(sortedValues, originalIndices);

        var bestLeft = 0;
        var bestCount = 0;
        var bestSpan = double.PositiveInfinity;
        var bestOriginalIndex = int.MaxValue;
        var left = 0;
        var right = 0;

        for (var i = 0; i < count; i++)
        {
            var center = sortedValues[i];
            var minAllowed = center - LootLogOffsetGroupingToleranceSeconds;
            var maxAllowed = center + LootLogOffsetGroupingToleranceSeconds;
            while (left < count && sortedValues[left] < minAllowed)
            {
                left++;
            }

            while (right + 1 < count && sortedValues[right + 1] <= maxAllowed)
            {
                right++;
            }

            var windowCount = right - left + 1;
            var span = sortedValues[right] - sortedValues[left];
            var originalIndex = originalIndices[i];
            if (windowCount > bestCount
                || (windowCount == bestCount && span < bestSpan)
                || (windowCount == bestCount
                    && span == bestSpan
                    && originalIndex < bestOriginalIndex))
            {
                bestLeft = left;
                bestCount = windowCount;
                bestSpan = span;
                bestOriginalIndex = originalIndex;
            }
        }

        var middle = bestLeft + (bestCount / 2);
        var seconds = bestCount % 2 == 0
            ? (sortedValues[middle - 1] + sortedValues[middle]) / 2.0
            : sortedValues[middle];
        if (bestCount == 1
            && Math.Abs(seconds) > LootLogSingleMatchOffsetLimitSeconds)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromSeconds(seconds);
    }

    private static void AddOffsetCandidate(
        ICollection<double> candidates,
        MutableLootItem existing,
        MutableLootItem imported)
    {
        var seconds = (existing.PickupTime - imported.PickupTime)
            .TotalSeconds;
        if (Math.Abs(seconds) <= LootLogOffsetSearchLimitSeconds)
        {
            candidates.Add(seconds);
        }
    }

    private static bool TryFindDuplicateLootLogItem(
        MutableLootItem imported,
        TimeSpan timeOffset,
        IReadOnlyDictionary<LootLogDuplicateKey, List<MutableLootItem>>
            existingByKey,
        ISet<MutableLootItem> matchedExisting)
    {
        if (!existingByKey.TryGetValue(
                CreateLootLogDuplicateKey(imported),
                out var existingItems))
        {
            return false;
        }

        var adjustedPickupTime = imported.PickupTime.Add(timeOffset);
        var match = existingItems
            .Where(item => !matchedExisting.Contains(item)
                           && AreLootLogClustersMatching(
                               item.ClusterName,
                               imported.ClusterName))
            .Select(item => new
            {
                Item = item,
                TimeDifference = Math.Abs(
                    (item.PickupTime - adjustedPickupTime).TotalSeconds)
            })
            .Where(candidate => candidate.TimeDifference
                                <= LootLogResidualTimeToleranceSeconds)
            .OrderBy(candidate => candidate.TimeDifference)
            .FirstOrDefault();
        if (match is null)
        {
            return false;
        }

        matchedExisting.Add(match.Item);
        return true;
    }

    private static LootLogDuplicateKey CreateLootLogDuplicateKey(
        MutableLootItem item) => new(
        string.IsNullOrWhiteSpace(item.ItemIdentifier)
            ? item.ItemIndex.ToString(CultureInfo.InvariantCulture)
            : item.ItemIdentifier,
        item.Quantity,
        item.LootedByName,
        item.LootedFromName);

    private static bool AreLootLogClustersMatching(
        string first,
        string second) => IsUnknownLootLogCluster(first)
                          || IsUnknownLootLogCluster(second)
                          || string.Equals(
                              first.Trim(),
                              second.Trim(),
                              StringComparison.OrdinalIgnoreCase);

    private static bool IsUnknownLootLogCluster(string value) =>
        string.IsNullOrWhiteSpace(value)
        || string.Equals(
            value.Trim(),
            "Unknown",
            StringComparison.OrdinalIgnoreCase);

    private static bool IsTrash(ItemCatalogEntry? item)
    {
        return item is null
               || item.UniqueName.Contains(
                   "TRASH",
                   StringComparison.OrdinalIgnoreCase)
               || string.Equals(
                   item.ShopSubCategory1,
                   "trash",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static LootComparatorItemType ClassifyItemType(
        ItemCatalogEntry? item)
    {
        if (item is null)
        {
            return LootComparatorItemType.Other;
        }

        var category = item.ShopCategory;
        var subCategory = item.ShopSubCategory1;
        if (category == "consumables" && subCategory is "food" or "tomes")
        {
            return LootComparatorItemType.Food;
        }

        if (category == "consumables" && subCategory == "potions")
        {
            return LootComparatorItemType.Potion;
        }

        if (category is "mounts" or "raremounts" or "battle_mount")
        {
            return LootComparatorItemType.Mount;
        }

        if (category is "weapons" or "offhands")
        {
            return LootComparatorItemType.Weapon;
        }

        if (category is "armors" or "head" or "shoes" or "gathering")
        {
            return LootComparatorItemType.Armor;
        }

        if (category is "other" or "artefacts" or "cityresources"
            or "furniture" or "vanity" or "materials" or "resources"
            or "labourers" or "crafting" or "token" or "trophies"
            or "farming" or "unknown")
        {
            return LootComparatorItemType.Other;
        }

        if (category == "accessoires" && subCategory == "bag")
        {
            return LootComparatorItemType.Bag;
        }

        if (category == "accessoires" && subCategory == "cape")
        {
            return LootComparatorItemType.Cape;
        }

        return LootComparatorItemType.Unrecognized;
    }

    private static string GetCleanUniqueName(string uniqueName)
    {
        return uniqueName.Split('@')[0];
    }

    private static int GetEnchantmentLevel(string? uniqueName)
    {
        if (uniqueName is null || !uniqueName.Contains('@'))
        {
            return 0;
        }

        return int.TryParse(
            uniqueName.Split('@')[1],
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var level)
            ? level
            : 0;
    }

    private sealed class MutablePlayer(string playerName)
    {
        public string PlayerName { get; } = playerName;
        public string PlayerGuild { get; set; } = string.Empty;
        public string PlayerAlliance { get; set; } = string.Empty;
        public List<MutableLootItem> Items { get; } = [];
    }

    private sealed class MutableLootItem(
        DateTimeOffset pickupTime,
        string lootedByAlliance,
        string lootedByGuild,
        string lootedByName,
        int itemIndex,
        int quantity,
        string lootedFromAlliance,
        string lootedFromGuild,
        string lootedFromName)
    {
        public DateTimeOffset PickupTime { get; set; } = pickupTime;
        public string LootedByAlliance { get; } = lootedByAlliance;
        public string LootedByGuild { get; } = lootedByGuild;
        public string LootedByName { get; } = lootedByName;
        public int ItemIndex { get; } = itemIndex;
        public int Quantity { get; } = quantity;
        public string LootedFromAlliance { get; } = lootedFromAlliance;
        public string LootedFromGuild { get; } = lootedFromGuild;
        public string LootedFromName { get; } = lootedFromName;
        public bool IsTrash { get; init; }
        public bool IsFromChestLog { get; init; }
        public LootComparatorItemStatus Status { get; set; }
        public string ItemIdentifier { get; init; } = string.Empty;
        public string ClusterName { get; init; } = string.Empty;
    }

    private readonly record struct LootLogDuplicateKey(
        string ItemIdentifier,
        int Quantity,
        string LootedByName,
        string LootedFromName);

    private sealed class LootLogDuplicateKeyComparer :
        IEqualityComparer<LootLogDuplicateKey>
    {
        public static LootLogDuplicateKeyComparer Instance { get; } = new();

        public bool Equals(LootLogDuplicateKey x, LootLogDuplicateKey y) =>
            x.Quantity == y.Quantity
            && Equal(x.ItemIdentifier, y.ItemIdentifier)
            && Equal(x.LootedByName, y.LootedByName)
            && Equal(x.LootedFromName, y.LootedFromName);

        public int GetHashCode(LootLogDuplicateKey value) => HashCode.Combine(
            Hash(value.ItemIdentifier),
            value.Quantity,
            Hash(value.LootedByName),
            Hash(value.LootedFromName));

        private static bool Equal(string first, string second) =>
            string.Equals(
                first?.Trim(),
                second?.Trim(),
                StringComparison.OrdinalIgnoreCase);

        private static int Hash(string value) =>
            StringComparer.OrdinalIgnoreCase.GetHashCode(
                value?.Trim() ?? string.Empty);
    }

    private sealed record LootItemKey(
        string PlayerName,
        int ItemIndex,
        int Quantity);

    private sealed class LootItemKeyComparer : IEqualityComparer<LootItemKey>
    {
        public static LootItemKeyComparer Instance { get; } = new();

        public bool Equals(LootItemKey? x, LootItemKey? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            return x is not null
                   && y is not null
                   && x.ItemIndex == y.ItemIndex
                   && x.Quantity == y.Quantity
                   && string.Equals(
                       x.PlayerName,
                       y.PlayerName,
                       StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode(LootItemKey key)
        {
            return HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(
                    key.PlayerName ?? string.Empty),
                key.ItemIndex,
                key.Quantity);
        }
    }
}
