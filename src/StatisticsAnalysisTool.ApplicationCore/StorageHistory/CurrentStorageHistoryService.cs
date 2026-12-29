using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;

namespace StatisticsAnalysisTool.ApplicationCore.StorageHistory;

public static class CurrentVaultInfoParser
{
    private const int GuidByteLength = 16;

    public static List<Guid> GetGuids(object? parameter)
    {
        if (parameter is byte[] bytes)
        {
            var guids = new List<Guid>(bytes.Length / GuidByteLength);
            var count = bytes.Length / GuidByteLength;
            for (var i = 0; i < count; i++)
            {
                guids.Add(new Guid(bytes.AsSpan(i * GuidByteLength, GuidByteLength)));
            }

            return guids;
        }

        if (parameter is object[] array)
        {
            var guids = new List<Guid>();
            foreach (var item in array)
            {
                if (TryParseGuid(item, out var guid))
                {
                    guids.Add(guid);
                }
            }

            return guids;
        }

        return [];
    }

    public static List<string> GetStrings(object? parameter)
    {
        if (parameter is string[] stringArray)
        {
            return [.. stringArray];
        }

        if (parameter is object[] objectArray)
        {
            var values = new List<string>(objectArray.Length);
            foreach (var item in objectArray)
            {
                values.Add(item?.ToString() ?? string.Empty);
            }

            return values;
        }

        if (parameter is string single)
        {
            return [single];
        }

        return [];
    }

    public static List<int> GetInts(object? parameter)
    {
        if (parameter is int[] intArray)
        {
            return [.. intArray];
        }

        if (parameter is object[] objectArray)
        {
            var values = new List<int>(objectArray.Length);
            foreach (var item in objectArray)
            {
                values.Add(ToInt(item));
            }

            return values;
        }

        return [];
    }

    public static CurrentVaultInfoEvent ParseBankVaultInfo(
        IReadOnlyDictionary<byte, object>? parameters)
    {
        parameters ??= new Dictionary<byte, object>();
        return new CurrentVaultInfoEvent(
            ObjectId: parameters.TryGetValue(0, out var objId) ? ToNullableLong(objId) : null,
            LocationGuidString: parameters.TryGetValue(1, out var loc) ? loc?.ToString() ?? string.Empty : string.Empty,
            VaultGuidList: parameters.TryGetValue(2, out var guids) ? GetGuids(guids) : [],
            VaultNames: parameters.TryGetValue(3, out var names) ? GetStrings(names) : [],
            IconTags: parameters.TryGetValue(4, out var icons) ? GetStrings(icons) : [],
            VaultColors: parameters.TryGetValue(5, out var colors) ? GetInts(colors) : [],
            IsGuildVault: false);
    }

    public static CurrentVaultInfoEvent ParseGuildVaultInfo(
        IReadOnlyDictionary<byte, object>? parameters)
    {
        parameters ??= new Dictionary<byte, object>();
        return new CurrentVaultInfoEvent(
            ObjectId: parameters.TryGetValue(0, out var objId) ? ToNullableLong(objId) : null,
            LocationGuidString: parameters.TryGetValue(1, out var loc) ? loc?.ToString() ?? string.Empty : string.Empty,
            VaultGuidList: parameters.TryGetValue(2, out var guids) ? GetGuids(guids) : [],
            VaultNames: parameters.TryGetValue(3, out var names) ? GetStrings(names) : [],
            IconTags: parameters.TryGetValue(4, out var icons) ? GetStrings(icons) : [],
            VaultColors: [],
            IsGuildVault: true);
    }

    public static bool CompareLocationGuidStringTails(string? left, string? right)
    {
        var a = GetTails(left ?? string.Empty);
        var b = GetTails(right ?? string.Empty);
        for (var i = 0; i <= 3; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string[] GetTails(string locationGuidString)
    {
        var parts = locationGuidString.Split('@');
        var result = new string[7];
        var index = 0;
        for (var i = parts.Length - 1; i >= 0 && index < 7; i--, index++)
        {
            result[index] = parts[i];
        }

        for (; index < 7; index++)
        {
            result[index] = string.Empty;
        }

        return result;
    }

    private static bool TryParseGuid(object? value, out Guid guid)
    {
        switch (value)
        {
            case Guid g:
                guid = g;
                return true;
            case byte[] bytes when bytes.Length == GuidByteLength:
                guid = new Guid(bytes);
                return true;
            case string s when Guid.TryParse(s, out var parsed):
                guid = parsed;
                return true;
            default:
                guid = Guid.Empty;
                return false;
        }
    }

    private static long? ToNullableLong(object? value)
    {
        return value switch
        {
            null => null,
            long l => l,
            int i => i,
            short s => s,
            byte b => b,
            _ when long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    private static int ToInt(object? value)
    {
        return value switch
        {
            null => 0,
            int i => i,
            byte b => b,
            short s => s,
            long l => (int)l,
            _ when int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }
}

public sealed class CurrentStorageHistoryService
{
    public const double RepairCostModifier = 6.0606d;
    private const string BankBuildingTag = "@BUILDINGS_T1_BANK";

    private sealed class ActiveInternalVault
    {
        public string LocationGuidString { get; set; } = string.Empty;
        public string UniqueClusterName { get; set; } = string.Empty;
        public string MainLocationIndex { get; set; } = string.Empty;
        public CurrentDungeonMapType MapType { get; set; } = CurrentDungeonMapType.Unknown;
        public IReadOnlyList<Guid> ContainerGuids { get; set; } = [];
        public IReadOnlyList<string> ContainerNames { get; set; } = [];
        public IReadOnlyList<string> ContainerIcons { get; set; } = [];
        public IReadOnlyList<Guid> GuildContainerGuids { get; set; } = [];
        public IReadOnlyList<string> GuildContainerNames { get; set; } = [];
        public IReadOnlyList<string> GuildContainerIcons { get; set; } = [];
    }

    private sealed class StoredContainerRecord
    {
        public Guid PrivateContainerGuid { get; init; }
        public DateTime LastUpdateUtc { get; init; }
        public IReadOnlyList<long> SlotItemIds { get; init; } = [];
        public double RepairCosts { get; set; }
    }

    private readonly List<CurrentVaultState> _vaults = [];
    private readonly Dictionary<long, CurrentDiscoveredVaultItem> _discoveredItems = [];
    private readonly List<StoredContainerRecord> _internalContainers = [];
    private ActiveInternalVault? _currentVault;

    public IReadOnlyList<CurrentVaultState> Vaults => _vaults;
    public long PersistenceRevision { get; private set; }

    public void SetOrAddCurrentVault(
        CurrentVaultInfoEvent? info,
        string? uniqueClusterName,
        string? mainLocationIndex,
        CurrentDungeonMapType mapType)
    {
        if (info is null || string.IsNullOrEmpty(uniqueClusterName))
        {
            _currentVault = null;
            return;
        }

        if (_currentVault is not null
            && CurrentVaultInfoParser.CompareLocationGuidStringTails(
                _currentVault.LocationGuidString,
                info.LocationGuidString))
        {
            _currentVault.UniqueClusterName = uniqueClusterName;
            _currentVault.MainLocationIndex = mainLocationIndex ?? string.Empty;
            _currentVault.MapType = mapType;
            if (info.IsGuildVault)
            {
                _currentVault.GuildContainerGuids = info.VaultGuidList;
                _currentVault.GuildContainerNames = info.VaultNames;
                _currentVault.GuildContainerIcons = info.IconTags;
            }
            else
            {
                _currentVault.ContainerGuids = info.VaultGuidList;
                _currentVault.ContainerNames = info.VaultNames;
                _currentVault.ContainerIcons = info.IconTags;
            }
        }
        else
        {
            _currentVault = new ActiveInternalVault
            {
                LocationGuidString = info.LocationGuidString,
                UniqueClusterName = uniqueClusterName,
                MainLocationIndex = mainLocationIndex ?? string.Empty,
                MapType = mapType,
                ContainerGuids = info.IsGuildVault ? [] : info.VaultGuidList,
                ContainerNames = info.IsGuildVault ? [] : info.VaultNames,
                ContainerIcons = info.IsGuildVault ? [] : info.IconTags,
                GuildContainerGuids = info.IsGuildVault ? info.VaultGuidList : [],
                GuildContainerNames = info.IsGuildVault ? info.VaultNames : [],
                GuildContainerIcons = info.IsGuildVault ? info.IconTags : []
            };
        }
    }

    public void AddDiscoveredItem(CurrentDiscoveredVaultItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _discoveredItems[item.ObjectId] = item;
    }

    public void AddContainer(
        CurrentItemContainerSnapshot container,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata = null,
        Func<string, string>? resolveMainLocation = null,
        string bankLabel = "Bank",
        string hideoutLabel = "Hideout",
        string islandLabel = "Island")
    {
        if (container is null || container.PrivateContainerGuid == Guid.Empty)
        {
            return;
        }

        _internalContainers.RemoveAll(x =>
            x.PrivateContainerGuid == container.PrivateContainerGuid);

        var record = new StoredContainerRecord
        {
            PrivateContainerGuid = container.PrivateContainerGuid,
            LastUpdateUtc = container.LastUpdateUtc,
            SlotItemIds = container.SlotItemIds ?? [],
            RepairCosts = ComputeContainerRepairCosts(
                container.SlotItemIds ?? [],
                _discoveredItems,
                resolveItemMetadata)
        };
        _internalContainers.Add(record);

        RebuildCurrentVault(resolveMainLocation, bankLabel, hideoutLabel, islandLabel);
    }

    public bool RemoveVault(string location)
    {
        var existingIndex = _vaults.FindIndex(x =>
            string.Equals(x.Location, location, StringComparison.Ordinal));
        if (existingIndex < 0)
        {
            return false;
        }

        var vault = _vaults[existingIndex];
        var containerGuids = vault.Containers.Select(c => c.Guid).ToHashSet();
        _internalContainers.RemoveAll(x => containerGuids.Contains(x.PrivateContainerGuid));
        _vaults.RemoveAt(existingIndex);
        PersistenceRevision++;
        return true;
    }

    public void ResetInternalVaultContainers() => _internalContainers.Clear();
    public void ResetDiscoveredItems() => _discoveredItems.Clear();
    public void ResetCurrentInternalVault() => _currentVault = null;

    public IReadOnlyList<CurrentVaultContainerState> GetDisplayContainers(string vaultLocation)
    {
        var vault = _vaults.FirstOrDefault(x =>
            string.Equals(x.Location, vaultLocation, StringComparison.Ordinal));
        if (vault is null)
        {
            return [];
        }

        return vault.Containers
            .Where(x => x.LastUpdate.Ticks > 0)
            .OrderBy(x => x.Name, StringComparer.CurrentCulture)
            .ToArray();
    }

    public (double ContainerValue, double VaultValue, double ContainerWeight) ComputeTotals(
        string vaultLocation,
        Guid containerGuid,
        Func<int, CurrentVaultItemMetadata?> resolveItemMetadata)
    {
        ArgumentNullException.ThrowIfNull(resolveItemMetadata);
        var vault = _vaults.FirstOrDefault(x =>
            string.Equals(x.Location, vaultLocation, StringComparison.Ordinal));
        if (vault is null)
        {
            return (0, 0, 0);
        }

        var vaultValue = 0d;
        var containerValue = 0d;
        var containerWeight = 0d;

        foreach (var container in vault.Containers)
        {
            foreach (var item in container.Items)
            {
                if (item.ItemIndex <= 0 || item.Quantity <= 0)
                {
                    continue;
                }

                var meta = resolveItemMetadata(item.ItemIndex);
                if (meta is null)
                {
                    continue;
                }

                var value = meta.EstimatedMarketValue * item.Quantity;
                vaultValue += value;
                if (container.Guid == containerGuid)
                {
                    containerValue += value;
                    containerWeight += meta.Weight * item.Quantity;
                }
            }
        }

        return (containerValue, vaultValue, containerWeight);
    }

    public IReadOnlyList<CurrentVaultSearchEntry> Search(
        string? searchText,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata = null,
        Func<string, string>? resolveMainLocation = null)
    {
        var entries = new List<CurrentVaultSearchEntry>();
        foreach (var vault in _vaults)
        {
            var mainLocation = resolveMainLocation?.Invoke(vault.MainLocationIndex)
                               ?? vault.MainLocationIndex;
            foreach (var container in vault.Containers)
            {
                foreach (var item in container.Items)
                {
                    if (item.Quantity <= 0)
                    {
                        continue;
                    }

                    var meta = resolveItemMetadata?.Invoke(item.ItemIndex);
                    entries.Add(new CurrentVaultSearchEntry(
                        ItemIndex: item.ItemIndex,
                        ItemLocalizedName: meta?.LocalizedName ?? string.Empty,
                        ItemTier: meta?.Tier ?? 0,
                        ItemLevel: meta?.Level ?? 0,
                        Quantity: item.Quantity,
                        VaultContainerName: container.Name,
                        Location: vault.Location,
                        MainLocationIndex: vault.MainLocationIndex,
                        MainLocation: mainLocation,
                        MapType: vault.MapType));
                }
            }
        }

        if (string.IsNullOrEmpty(searchText) || searchText.Length < 2)
        {
            return entries;
        }

        var needle = searchText;
        return entries
            .Where(x =>
                (!string.IsNullOrEmpty(x.Location)
                 && x.Location.Contains(needle, StringComparison.OrdinalIgnoreCase))
                || $"t{x.ItemTier}.{x.ItemLevel}".Contains(needle, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(x.MainLocation)
                    && x.MainLocation.Contains(needle, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(x.ItemLocalizedName)
                    && x.ItemLocalizedName.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    public void LoadFromDtos(IEnumerable<CurrentVaultDto>? dtos)
    {
        _vaults.Clear();
        foreach (var dto in dtos ?? [])
        {
            if (dto is null)
            {
                continue;
            }

            _vaults.Add(new CurrentVaultState(
                Location: dto.Location ?? string.Empty,
                MainLocationIndex: dto.MainLocationIndex ?? string.Empty,
                MapType: dto.MapType,
                Containers: (dto.VaultContainer ?? [])
                    .Where(c => c is not null)
                    .Select(c => new CurrentVaultContainerState(
                        Guid: c.Guid,
                        Name: c.Name ?? string.Empty,
                        Icon: c.Icon ?? string.Empty,
                        LastUpdate: c.LastUpdate,
                        IsGuildContainer: false,
                        RepairCosts: 0,
                        Items: (c.Items ?? [])
                            .Where(i => i is not null)
                            .Select(i => new CurrentContainerItemDto
                            {
                                ItemIndex = i.ItemIndex,
                                Quantity = i.Quantity
                            })
                            .ToArray()))
                    .ToArray()));
        }

        PersistenceRevision++;
    }

    public List<CurrentVaultDto> ToDtos()
    {
        return _vaults
            .Select(v => new CurrentVaultDto
            {
                Location = v.Location,
                MainLocationIndex = v.MainLocationIndex,
                MapType = v.MapType,
                VaultContainer = v.Containers
                    .Select(c => new CurrentVaultContainerDto
                    {
                        LastUpdate = c.LastUpdate,
                        Guid = c.Guid,
                        Name = c.Name,
                        Icon = c.Icon,
                        Items = c.Items
                            .Select(i => new CurrentContainerItemDto
                            {
                                ItemIndex = i.ItemIndex,
                                Quantity = i.Quantity
                            })
                            .ToList()
                    })
                    .ToList()
            })
            .ToList();
    }

    public static double ComputeContainerRepairCosts(
        IReadOnlyList<long> slotItemIds,
        IReadOnlyCollection<CurrentDiscoveredVaultItem> discoveredItems,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata)
    {
        if (resolveItemMetadata is null)
        {
            return 0d;
        }

        var map = new Dictionary<long, CurrentDiscoveredVaultItem>(discoveredItems.Count);
        foreach (var item in discoveredItems)
        {
            map.TryAdd(item.ObjectId, item);
        }

        return ComputeContainerRepairCosts(slotItemIds, map, resolveItemMetadata);
    }

    internal static double ComputeContainerRepairCosts(
        IReadOnlyList<long> slotItemIds,
        IReadOnlyDictionary<long, CurrentDiscoveredVaultItem> discoveredItems,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata)
    {
        if (resolveItemMetadata is null)
        {
            return 0d;
        }

        var totalCosts = 0d;
        foreach (var slotItemId in slotItemIds)
        {
            if (!discoveredItems.TryGetValue(slotItemId, out var discovered))
            {
                continue;
            }

            var meta = resolveItemMetadata(discovered.ItemIndex);
            if (meta is null)
            {
                continue;
            }

            double lostDurability;
            if (discovered.CurrentDurabilityIntegerValue <= 0 || meta.FullDurability <= 0)
            {
                lostDurability = 0;
            }
            else
            {
                lostDurability =
                    (meta.FullDurability - discovered.CurrentDurabilityIntegerValue)
                    / meta.FullDurability
                    * 100d;
            }

            if (lostDurability <= 1d)
            {
                continue;
            }

            var repairCosts = Math.Round(
                meta.ItemValue / RepairCostModifier * lostDurability,
                MidpointRounding.ToPositiveInfinity);
            totalCosts += repairCosts * discovered.Quantity;
        }

        return totalCosts;
    }

    public static string FormatLocationDisplayString(
        CurrentVaultState vault,
        Func<string, string>? resolveMainLocation = null,
        string hideoutLabel = "Hideout",
        string islandLabel = "Island")
    {
        var mainLocation = resolveMainLocation?.Invoke(vault.MainLocationIndex)
                           ?? vault.MainLocationIndex;
        if (vault.MapType == CurrentDungeonMapType.Hideout)
        {
            return $"{vault.Location} ({hideoutLabel}) - {mainLocation}";
        }

        if (vault.MapType == CurrentDungeonMapType.Island)
        {
            return $"{vault.Location} ({islandLabel})";
        }

        return vault.Location;
    }

    private void RebuildCurrentVault(
        Func<string, string>? resolveMainLocation,
        string bankLabel,
        string hideoutLabel,
        string islandLabel)
    {
        if (_currentVault is null)
        {
            return;
        }

        var existingIndex = _vaults.FindIndex(x =>
            string.Equals(x.Location, _currentVault.UniqueClusterName, StringComparison.Ordinal));
        var existingContainersByGuid = existingIndex >= 0
            ? _vaults[existingIndex].Containers
                .GroupBy(c => c.Guid)
                .ToDictionary(g => g.Key, g => g.First())
            : null;
        var containers = BuildContainersForCurrentVault(bankLabel, existingContainersByGuid);
        if (existingIndex >= 0)
        {
            if (containers.Count > 0)
            {
                _vaults[existingIndex] = _vaults[existingIndex] with
                {
                    Containers = containers
                };
                PersistenceRevision++;
            }

            return;
        }

        var newVault = new CurrentVaultState(
            Location: _currentVault.UniqueClusterName,
            MainLocationIndex: _currentVault.MainLocationIndex,
            MapType: _currentVault.MapType,
            Containers: containers);

        var newDisplay = FormatLocationDisplayString(
            newVault,
            resolveMainLocation,
            hideoutLabel,
            islandLabel);
        var insertIndex = _vaults.Count;
        for (var i = 0; i < _vaults.Count; i++)
        {
            var existingDisplay = FormatLocationDisplayString(
                _vaults[i],
                resolveMainLocation,
                hideoutLabel,
                islandLabel);
            if (string.Compare(existingDisplay, newDisplay, StringComparison.Ordinal) > 0)
            {
                insertIndex = i;
                break;
            }
        }

        _vaults.Insert(insertIndex, newVault);
        PersistenceRevision++;
    }

    private List<CurrentVaultContainerState> BuildContainersForCurrentVault(
        string bankLabel,
        IReadOnlyDictionary<Guid, CurrentVaultContainerState>? existingContainersByGuid)
    {
        var list = new List<CurrentVaultContainerState>();
        if (_currentVault is null)
        {
            return list;
        }

        AppendContainers(
            list,
            _currentVault.ContainerGuids,
            _currentVault.ContainerNames,
            _currentVault.ContainerIcons,
            isGuild: false,
            bankLabel,
            existingContainersByGuid);
        AppendContainers(
            list,
            _currentVault.GuildContainerGuids,
            _currentVault.GuildContainerNames,
            _currentVault.GuildContainerIcons,
            isGuild: true,
            bankLabel,
            existingContainersByGuid);

        return list;
    }

    private void AppendContainers(
        List<CurrentVaultContainerState> target,
        IReadOnlyList<Guid> guids,
        IReadOnlyList<string> names,
        IReadOnlyList<string> icons,
        bool isGuild,
        string bankLabel,
        IReadOnlyDictionary<Guid, CurrentVaultContainerState>? existingContainersByGuid)
    {
        for (var i = 0; i < guids.Count; i++)
        {
            var guid = guids[i];
            var rawName = i < names.Count ? names[i] : string.Empty;
            var icon = i < icons.Count ? icons[i] : string.Empty;
            var name = string.Equals(rawName, BankBuildingTag, StringComparison.Ordinal)
                ? bankLabel
                : rawName;

            var matched = _internalContainers.FirstOrDefault(x =>
                x.PrivateContainerGuid == guid);
            var items = new List<CurrentContainerItemDto>();
            var lastUpdate = default(DateTime);
            var repairCosts = 0d;

            if (matched is not null)
            {
                lastUpdate = matched.LastUpdateUtc;
                repairCosts = matched.RepairCosts;
                foreach (var slotItemId in matched.SlotItemIds)
                {
                    if (!_discoveredItems.TryGetValue(slotItemId, out var discovered)
                        || discovered.ItemIndex == 0)
                    {
                        items.Add(new CurrentContainerItemDto { ItemIndex = 0, Quantity = 0 });
                    }
                    else
                    {
                        items.Add(new CurrentContainerItemDto
                        {
                            ItemIndex = discovered.ItemIndex,
                            Quantity = discovered.Quantity
                        });
                    }
                }
            }
            else if (existingContainersByGuid is not null
                && existingContainersByGuid.TryGetValue(guid, out var preserved)
                && (preserved.Items.Count > 0 || preserved.LastUpdate != default))
            {
                lastUpdate = preserved.LastUpdate;
                repairCosts = preserved.RepairCosts;
                items.AddRange(preserved.Items);
            }

            target.Add(new CurrentVaultContainerState(
                Guid: guid,
                Name: name,
                Icon: icon,
                LastUpdate: lastUpdate,
                IsGuildContainer: isGuild,
                RepairCosts: repairCosts,
                Items: items));
        }
    }
}
