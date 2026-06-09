namespace StatisticsAnalysisTool.ApplicationCore.Guild;

public enum CurrentEnergyOperator
{
    Deposit = 0,
    Withdraw = 1
}

public sealed class CurrentGuildDto
{
    public List<CurrentSiphonedEnergyItemDto> SiphonedEnergies { get; set; } = [];
}

public sealed class CurrentSiphonedEnergyItemDto
{
    public string GuildName { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public long QuantityInternal { get; set; }
    public DateTime Timestamp { get; set; }
    public bool IsDisabled { get; set; }
}

public readonly record struct CurrentSiphonedEnergyKey(
    string CharacterName,
    long QuantityInternal,
    DateTime Timestamp);

public sealed record CurrentSiphonedEnergyEntry(
    string GuildName,
    string CharacterName,
    long QuantityInternal,
    DateTime Timestamp,
    bool IsDisabled = false,
    bool IsSelectedForDeletion = false)
{
    public const long FixPointFactor = 10_000L;

    public long QuantityIntegerValue => QuantityInternal / FixPointFactor;
    public bool IsDeposit => QuantityIntegerValue < 0;

    public CurrentSiphonedEnergyKey Key =>
        new(CharacterName, QuantityInternal, Timestamp);

    public CurrentSiphonedEnergyItemDto ToDto() => new()
    {
        GuildName = GuildName,
        CharacterName = CharacterName,
        QuantityInternal = QuantityInternal,
        Timestamp = Timestamp,
        IsDisabled = IsDisabled
    };

    public static CurrentSiphonedEnergyEntry FromDto(CurrentSiphonedEnergyItemDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return new CurrentSiphonedEnergyEntry(
            GuildName: dto.GuildName ?? string.Empty,
            CharacterName: dto.CharacterName ?? string.Empty,
            QuantityInternal: dto.QuantityInternal,
            Timestamp: dto.Timestamp,
            IsDisabled: dto.IsDisabled);
    }
}

public sealed record CurrentSiphonedEnergyOverviewEntry(
    string CharacterName,
    long QuantityInternal,
    DateTime LatestTimestamp)
{
    public long QuantityIntegerValue =>
        QuantityInternal / CurrentSiphonedEnergyEntry.FixPointFactor;
    public bool IsDeposit => QuantityIntegerValue < 0;
}

public sealed record CurrentGuildSnapshot(
    int CurrentTabId,
    DateTime? LastUpdateUtc,
    long TotalSiphonedEnergyQuantity,
    IReadOnlyList<CurrentSiphonedEnergyEntry> Entries,
    IReadOnlyList<CurrentSiphonedEnergyOverviewEntry> OverviewEntries);

public sealed record CurrentGuildAccountLogsPayload(
    IReadOnlyList<string> Usernames,
    IReadOnlyList<long> QuantitiesInternal,
    IReadOnlyList<long> Timestamps);
