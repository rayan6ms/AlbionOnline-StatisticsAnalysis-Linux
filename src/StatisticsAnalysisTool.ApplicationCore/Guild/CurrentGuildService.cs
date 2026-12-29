using System.Globalization;
using System.Text;

namespace StatisticsAnalysisTool.ApplicationCore.Guild;

public sealed class CurrentGuildService
{
    public const int SiphonedEnergyTabId = 2;
    public const string CsvHeader = "timestamp_utc;guild_name;character_name;quantity\n";

    private readonly List<CurrentSiphonedEnergyEntry> _entries = [];
    private int _currentTabId;
    private DateTime? _lastUpdateUtc;

    public int CurrentTabId => _currentTabId;
    public DateTime? LastUpdateUtc => _lastUpdateUtc;
    public long PersistenceRevision { get; private set; }

    public void SetTabId(int tabId)
    {
        _currentTabId = tabId;
    }

    public int AddSiphonedEnergyEntries(
        string? guildName,
        IReadOnlyList<string> usernames,
        IReadOnlyList<long> quantitiesInternal,
        IReadOnlyList<long> timestamps,
        bool isTrackingActive,
        bool isManualEntry = false,
        DateTime? observedUtc = null)
    {
        if (usernames is null
            || quantitiesInternal is null
            || timestamps is null
            || usernames.Count != quantitiesInternal.Count
            || usernames.Count != timestamps.Count)
        {
            return 0;
        }

        if (!isManualEntry && (!isTrackingActive || _currentTabId != SiphonedEnergyTabId))
        {
            return 0;
        }

        var existingKeys = _entries.Select(x => x.Key).ToHashSet();
        var added = 0;
        var normalizedGuild = guildName ?? string.Empty;

        for (var i = 0; i < quantitiesInternal.Count; i++)
        {
            var entry = new CurrentSiphonedEnergyEntry(
                GuildName: normalizedGuild,
                CharacterName: usernames[i] ?? string.Empty,
                QuantityInternal: quantitiesInternal[i],
                Timestamp: new DateTime(timestamps[i]));

            if (existingKeys.Add(entry.Key))
            {
                _entries.Add(entry);
                added++;
            }
        }

        _lastUpdateUtc = observedUtc ?? DateTime.UtcNow;
        if (added > 0)
        {
            PersistenceRevision++;
        }

        return added;
    }

    public bool AddManualEntry(
        string? guildName,
        string? characterName,
        long quantity,
        CurrentEnergyOperator energyOperator,
        DateTime? observedUtc = null)
    {
        if (quantity == 0)
        {
            return false;
        }

        var now = observedUtc ?? DateTime.UtcNow;
        var signedQuantity = energyOperator == CurrentEnergyOperator.Deposit
            ? quantity
            : -quantity;
        var internalValue = checked(signedQuantity * CurrentSiphonedEnergyEntry.FixPointFactor);

        var added = AddSiphonedEnergyEntries(
            guildName,
            [characterName ?? string.Empty],
            [internalValue],
            [now.Ticks],
            isTrackingActive: true,
            isManualEntry: true,
            observedUtc: now);
        return added > 0;
    }

    public bool SetDisabled(CurrentSiphonedEnergyKey key, bool isDisabled)
    {
        var index = _entries.FindIndex(x => x.Key == key);
        if (index < 0)
        {
            return false;
        }

        _entries[index] = _entries[index] with { IsDisabled = isDisabled };
        PersistenceRevision++;
        return true;
    }

    public bool SetSelectedForDeletion(CurrentSiphonedEnergyKey key, bool isSelected)
    {
        var index = _entries.FindIndex(x => x.Key == key);
        if (index < 0)
        {
            return false;
        }

        _entries[index] = _entries[index] with { IsSelectedForDeletion = isSelected };
        return true;
    }

    public void SelectAllForDeletion(bool isSelected)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            _entries[i] = _entries[i] with { IsSelectedForDeletion = isSelected };
        }
    }

    public int RemoveEntries(IEnumerable<CurrentSiphonedEnergyKey> keys)
    {
        var removeSet = (keys ?? []).ToHashSet();
        if (removeSet.Count == 0)
        {
            return 0;
        }

        var removed = _entries.RemoveAll(x => removeSet.Contains(x.Key));
        if (removed > 0)
        {
            PersistenceRevision++;
        }

        return removed;
    }

    public int RemoveSelectedForDeletion()
    {
        var removed = _entries.RemoveAll(x => x.IsSelectedForDeletion);
        if (removed > 0)
        {
            PersistenceRevision++;
        }

        return removed;
    }

    public void LoadFromDto(CurrentGuildDto? dto)
    {
        _entries.Clear();
        PersistenceRevision++;
        if (dto?.SiphonedEnergies is null)
        {
            return;
        }

        foreach (var item in dto.SiphonedEnergies)
        {
            if (item is not null)
            {
                _entries.Add(CurrentSiphonedEnergyEntry.FromDto(item));
            }
        }
    }

    public CurrentGuildDto ToDto()
    {
        return new CurrentGuildDto
        {
            SiphonedEnergies = _entries.Select(x => x.ToDto()).ToList()
        };
    }

    public CurrentGuildSnapshot CreateSnapshot(
        string? overviewNameFilter = null,
        string? detailsNameFilter = null)
    {
        var orderedEntries = _entries
            .OrderByDescending(x => x.Timestamp)
            .Where(x => MatchesCharacterName(x.CharacterName, detailsNameFilter))
            .ToArray();

        var grouped = _entries
            .Where(x => !x.IsDisabled)
            .GroupBy(x => x.CharacterName)
            .Select(group => new CurrentSiphonedEnergyOverviewEntry(
                CharacterName: group.Key,
                QuantityInternal: group.Sum(x => x.QuantityInternal),
                LatestTimestamp: group.Max(x => x.Timestamp)))
            .OrderByDescending(x => x.QuantityIntegerValue)
            .ToList();

        var totalQuantity = grouped.Sum(x => x.QuantityIntegerValue);
        var filteredOverview = grouped
            .Where(x => MatchesCharacterName(x.CharacterName, overviewNameFilter))
            .ToArray();

        return new CurrentGuildSnapshot(
            CurrentTabId: _currentTabId,
            LastUpdateUtc: _lastUpdateUtc,
            TotalSiphonedEnergyQuantity: totalQuantity,
            Entries: orderedEntries,
            OverviewEntries: filteredOverview);
    }

    public string ExportAsCsv()
    {
        var rows = _entries
            .Where(x => !x.IsDisabled && !x.IsSelectedForDeletion)
            .Select(item =>
                $"{NormalizeUtc(item.Timestamp):yyyy-MM-dd HH:mm:ss};"
                + $"{item.GuildName};"
                + $"{item.CharacterName};"
                + $"{item.QuantityIntegerValue.ToString(CultureInfo.InvariantCulture)}");

        return CsvHeader + string.Join(Environment.NewLine, rows);
    }

    public static bool MatchesCharacterName(string? characterName, string? filter)
    {
        return string.IsNullOrWhiteSpace(filter)
               || (characterName?.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static int ParseGuildAccountLogsRequestTabId(
        IReadOnlyDictionary<byte, object>? parameters)
    {
        if (parameters is null || !parameters.TryGetValue(1, out var raw) || raw is null)
        {
            return 0;
        }

        return raw switch
        {
            int i => i,
            byte b => b,
            short s => s,
            long l => (int)l,
            _ when int.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    public static CurrentGuildAccountLogsPayload ParseGuildAccountLogsResponse(
        IReadOnlyDictionary<byte, object>? parameters)
    {
        var usernames = new List<string>();
        var quantities = new List<long>();
        var timestamps = new List<long>();

        if (parameters is null)
        {
            return new CurrentGuildAccountLogsPayload(usernames, quantities, timestamps);
        }

        if (parameters.TryGetValue(0, out var rawUsernames)
            && rawUsernames is IEnumerable<string> nameSeq)
        {
            foreach (var name in nameSeq)
            {
                usernames.Insert(0, name ?? string.Empty);
            }
        }

        if (parameters.TryGetValue(3, out var rawQuantities) && rawQuantities is not null)
        {
            switch (rawQuantities)
            {
                case byte[] bytes:
                    foreach (var v in bytes) quantities.Insert(0, v);
                    break;
                case short[] shorts:
                    foreach (var v in shorts) quantities.Insert(0, v);
                    break;
                case int[] ints:
                    foreach (var v in ints) quantities.Insert(0, v);
                    break;
                case long[] longs:
                    foreach (var v in longs) quantities.Insert(0, v);
                    break;
            }
        }

        if (parameters.TryGetValue(4, out var rawTimestamps)
            && rawTimestamps is IEnumerable<long> tsSeq)
        {
            foreach (var ts in tsSeq)
            {
                timestamps.Insert(0, ts);
            }
        }

        return new CurrentGuildAccountLogsPayload(usernames, quantities, timestamps);
    }

    private static DateTime NormalizeUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }
}
