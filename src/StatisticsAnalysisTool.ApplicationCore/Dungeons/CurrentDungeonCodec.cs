using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Dungeons;

public sealed record CurrentDungeonDecodeResult(
    IReadOnlyList<CurrentDungeonRunRecord> Runs,
    int ExpiredCount,
    int InvalidCount);

public static class CurrentDungeonCodec
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static byte[] Encode(IEnumerable<CurrentDungeonRunRecord> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var dtos = runs
            .Where(run => run is not null
                          && run.Status == CurrentDungeonStatus.Done
                          && CurrentDungeonRules.IsValidPersistedMode(run.Mode))
            .Select(ToDto)
            .ToList();
        return JsonSerializer.SerializeToUtf8Bytes(dtos, JsonOptions);
    }

    public static bool TryDecode(
        ReadOnlySpan<byte> utf8Json,
        DateTime? retentionUtcNow,
        out CurrentDungeonDecodeResult result)
    {
        result = new CurrentDungeonDecodeResult([], 0, 0);
        try
        {
            var dtos = JsonSerializer.Deserialize<List<CurrentDungeonDto>>(
                utf8Json,
                JsonOptions);
            if (dtos is null)
            {
                return false;
            }

            result = MapDtos(dtos, retentionUtcNow);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return false;
        }
    }

    public static bool TryDecode(
        Stream stream,
        DateTime? retentionUtcNow,
        out CurrentDungeonDecodeResult result)
    {
        ArgumentNullException.ThrowIfNull(stream);
        result = new CurrentDungeonDecodeResult([], 0, 0);
        try
        {
            var dtos = JsonSerializer.Deserialize<List<CurrentDungeonDto>>(
                stream,
                JsonOptions);
            if (dtos is null)
            {
                return false;
            }

            result = MapDtos(dtos, retentionUtcNow);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return false;
        }
    }

    private static CurrentDungeonDecodeResult MapDtos(
        List<CurrentDungeonDto> dtos,
        DateTime? retentionUtcNow)
    {
        var runs = new List<CurrentDungeonRunRecord>(dtos.Count);
        var expiredCount = 0;
        var invalidCount = 0;
        var normalizedNow = retentionUtcNow.HasValue
            ? NormalizeUtc(retentionUtcNow.Value)
            : (DateTime?)null;

        foreach (var dto in dtos)
        {
            if (dto is null)
            {
                invalidCount++;
                continue;
            }

            var enterUtc = NormalizeUtc(dto.EnterDungeonFirstTime);
            if (normalizedNow.HasValue
                && CurrentDungeonRules.IsExpired(enterUtc, normalizedNow.Value))
            {
                expiredCount++;
                continue;
            }

            if (!CurrentDungeonRules.IsValidPersistedMode(dto.Mode)
                || !AreFinite(dto))
            {
                invalidCount++;
                continue;
            }

            runs.Add(FromDto(dto, enterUtc));
        }

        runs.Sort((left, right) =>
            left.EnterDungeonFirstTimeUtc.CompareTo(
                right.EnterDungeonFirstTimeUtc));
        return new CurrentDungeonDecodeResult(runs, expiredCount, invalidCount);
    }

    private static bool AreFinite(CurrentDungeonDto dto)
    {
        return double.IsFinite(dto.Fame)
               && double.IsFinite(dto.ReSpec)
               && double.IsFinite(dto.Silver)
               && double.IsFinite(dto.Might)
               && double.IsFinite(dto.Favor)
               && double.IsFinite(dto.BrecilianStanding)
               && double.IsFinite(dto.FactionCoins)
               && double.IsFinite(dto.FactionStanding);
    }

    private static CurrentDungeonDto ToDto(CurrentDungeonRunRecord run)
    {
        var dto = new CurrentDungeonDto
        {
            Mode = run.Mode,
            MapType = run.MapType,
            MainMapIndex = run.MainMapIndex ?? string.Empty,
            GuidList = (run.GuidList ?? []).ToList(),
            Tier = run.Tier,
            Faction = run.Faction,
            EnterDungeonFirstTime = NormalizeUtc(run.EnterDungeonFirstTimeUtc),
            TotalRunTimeInSeconds = run.EffectiveRunTimeInSeconds,
            PartySize = run.EffectivePartySize,
            Events = (run.Events ?? []).Select(ToDto).ToList(),
            Loot = (run.Loot ?? []).Select(ToDto).ToList(),
            CombatEvents = (run.CombatEvents ?? []).Select(ToDto).ToList(),
            Status = CurrentDungeonStatus.Done,
            Fame = run.Fame,
            ReSpec = run.ReSpec,
            Silver = run.Silver,
            DiedName = run.DiedName ?? string.Empty,
            KilledBy = run.KilledBy ?? string.Empty,
            KillStatus = run.KillStatus
        };

        switch (run.Mode)
        {
            case CurrentDungeonMode.Solo:
            case CurrentDungeonMode.Standard:
            case CurrentDungeonMode.Avalon:
                dto.Level = run.Level;
                dto.CityFaction = run.CityFaction;
                dto.FactionCoins = run.FactionCoins;
                dto.FactionStanding = run.FactionStanding;
                dto.Might = run.Might;
                dto.Favor = run.Favor;
                break;
            case CurrentDungeonMode.Corrupted:
            case CurrentDungeonMode.HellGate:
            case CurrentDungeonMode.MistsDungeon:
            case CurrentDungeonMode.AbyssalDepths:
                dto.Might = run.Might;
                dto.Favor = run.Favor;
                break;
            case CurrentDungeonMode.Expedition:
                dto.CheckPoints = (run.CheckPoints ?? [])
                    .Select(ToDto)
                    .ToList();
                break;
            case CurrentDungeonMode.Mists:
                dto.Might = run.Might;
                dto.Favor = run.Favor;
                dto.MistsRarity = run.MistsRarity;
                dto.MistsType = run.MistsType;
                dto.BrecilianStanding = run.BrecilianStanding;
                break;
            case CurrentDungeonMode.DragonArea:
                dto.Might = run.Might;
                dto.Favor = run.Favor;
                dto.DragonAreaPortalSize = run.DragonAreaPortalSize;
                break;
            case CurrentDungeonMode.StaticDungeon:
                break;
        }

        return dto;
    }

    private static CurrentDungeonRunRecord FromDto(
        CurrentDungeonDto dto,
        DateTime enterUtc)
    {
        var events = (dto.Events ?? [])
            .Where(x => x is not null)
            .Select(FromDto)
            .ToArray();
        var loot = (dto.Loot ?? [])
            .Where(x => x is not null)
            .Select(FromDto)
            .ToArray();
        var combatEvents = CreateCombatEvents(dto);
        var checkPoints = (dto.CheckPoints ?? [])
            .Where(x => x is not null)
            .Select(FromDto)
            .ToArray();
        var faction = dto.Mode == CurrentDungeonMode.DragonArea
            ? CurrentDungeonFaction.DragonArea
            : dto.Faction;
        var portalSize = dto.Mode == CurrentDungeonMode.DragonArea
            ? ResolveDragonAreaPortalSize(dto.DragonAreaPortalSize, events)
            : dto.DragonAreaPortalSize;

        return new CurrentDungeonRunRecord
        {
            Mode = dto.Mode,
            MapType = dto.MapType,
            MainMapIndex = dto.MainMapIndex ?? string.Empty,
            GuidList = (dto.GuidList ?? []).ToArray(),
            Tier = dto.Tier,
            Level = dto.Mode is CurrentDungeonMode.Solo
                or CurrentDungeonMode.Standard
                or CurrentDungeonMode.Avalon
                ? dto.Level
                : -1,
            Faction = faction,
            CityFaction = dto.Mode is CurrentDungeonMode.Solo
                or CurrentDungeonMode.Standard
                or CurrentDungeonMode.Avalon
                ? dto.CityFaction
                : CurrentDungeonCityFaction.Unknown,
            EnterDungeonFirstTimeUtc = enterUtc,
            TotalRunTimeInSeconds = dto.TotalRunTimeInSeconds,
            PartySize = Math.Max(1, dto.PartySize),
            Events = events,
            Loot = loot,
            CombatEvents = combatEvents,
            Status = CurrentDungeonStatus.Done,
            Fame = dto.Fame,
            ReSpec = dto.ReSpec,
            Silver = dto.Silver,
            Might = dto.Mode is CurrentDungeonMode.Expedition
                or CurrentDungeonMode.StaticDungeon
                ? 0d
                : dto.Might,
            Favor = dto.Mode is CurrentDungeonMode.Expedition
                or CurrentDungeonMode.StaticDungeon
                ? 0d
                : dto.Favor,
            BrecilianStanding = dto.Mode == CurrentDungeonMode.Mists
                ? dto.BrecilianStanding
                : 0d,
            FactionCoins = dto.Mode is CurrentDungeonMode.Solo
                or CurrentDungeonMode.Standard
                or CurrentDungeonMode.Avalon
                ? dto.FactionCoins
                : 0d,
            FactionStanding = dto.Mode is CurrentDungeonMode.Solo
                or CurrentDungeonMode.Standard
                or CurrentDungeonMode.Avalon
                ? dto.FactionStanding
                : 0d,
            DiedName = dto.DiedName ?? string.Empty,
            KilledBy = dto.KilledBy ?? string.Empty,
            KillStatus = dto.KillStatus,
            MistsRarity = dto.Mode == CurrentDungeonMode.Mists
                ? dto.MistsRarity
                : CurrentDungeonMistsRarity.Unknown,
            MistsType = dto.Mode == CurrentDungeonMode.Mists
                ? dto.MistsType
                : CurrentDungeonMistsType.Unknown,
            DragonAreaPortalSize = portalSize,
            CheckPoints = dto.Mode == CurrentDungeonMode.Expedition
                ? checkPoints
                : []
        };
    }

    private static CurrentDungeonCombatEventRecord[] CreateCombatEvents(
        CurrentDungeonDto dto)
    {
        if (dto.CombatEvents is { Count: > 0 })
        {
            return dto.CombatEvents
                .Where(x => x is not null)
                .Select(x => new CurrentDungeonCombatEventRecord(
                    x.Status,
                    x.DiedName ?? string.Empty,
                    x.KilledBy ?? string.Empty))
                .ToArray();
        }

        if (dto.KillStatus == CurrentDungeonKillStatus.Unknown)
        {
            return [];
        }

        return
        [
            new CurrentDungeonCombatEventRecord(
                dto.KillStatus,
                dto.DiedName ?? string.Empty,
                dto.KilledBy ?? string.Empty)
        ];
    }

    private static CurrentDungeonDragonAreaPortalSize
        ResolveDragonAreaPortalSize(
            CurrentDungeonDragonAreaPortalSize dtoPortalSize,
            IReadOnlyList<CurrentDungeonEventRecord> events)
    {
        if (dtoPortalSize != CurrentDungeonDragonAreaPortalSize.Unknown)
        {
            return dtoPortalSize;
        }

        foreach (var dungeonEvent in events)
        {
            var portalSize = CurrentDungeonRules.ResolveDragonAreaPortalSize(
                dungeonEvent.UniqueName);
            if (portalSize != CurrentDungeonDragonAreaPortalSize.Unknown)
            {
                return portalSize;
            }
        }

        return CurrentDungeonDragonAreaPortalSize.Unknown;
    }

    private static CurrentDungeonEventDto ToDto(
        CurrentDungeonEventRecord record)
    {
        return new CurrentDungeonEventDto
        {
            Id = record.Id,
            Opened = NormalizeUtc(record.OpenedUtc),
            IsBossChest = record.IsBossChest,
            IsChestOpen = record.IsChestOpen,
            Rarity = record.Rarity,
            Status = record.Status,
            Type = record.Type,
            UniqueName = record.UniqueName ?? string.Empty,
            ShrineType = record.ShrineType,
            ShrineBuff = record.ShrineBuff
        };
    }

    private static CurrentDungeonEventRecord FromDto(
        CurrentDungeonEventDto dto)
    {
        return new CurrentDungeonEventRecord(
            dto.Id,
            NormalizeUtc(dto.Opened),
            dto.IsBossChest,
            dto.IsChestOpen,
            dto.Rarity,
            dto.Status,
            dto.Type,
            dto.UniqueName ?? string.Empty,
            dto.ShrineType,
            dto.ShrineBuff);
    }

    private static CurrentDungeonLootDto ToDto(
        CurrentDungeonLootRecord record)
    {
        return new CurrentDungeonLootDto
        {
            UniqueName = record.UniqueName ?? string.Empty,
            UtcDiscoveryTime = NormalizeUtc(record.UtcDiscoveryTime),
            Quantity = record.Quantity,
            EstimatedMarketValueInternal = record.EstimatedMarketValueInternal,
            SourceObjectId = record.SourceObjectId,
            SourceName = record.SourceName ?? string.Empty,
            SourceType = record.SourceType
        };
    }

    private static CurrentDungeonLootRecord FromDto(CurrentDungeonLootDto dto)
    {
        return new CurrentDungeonLootRecord(
            dto.UniqueName ?? string.Empty,
            NormalizeUtc(dto.UtcDiscoveryTime),
            dto.Quantity,
            dto.EstimatedMarketValueInternal,
            dto.SourceObjectId,
            dto.SourceName ?? string.Empty,
            dto.SourceType);
    }

    private static CurrentDungeonCombatEventDto ToDto(
        CurrentDungeonCombatEventRecord record)
    {
        return new CurrentDungeonCombatEventDto
        {
            Status = record.Status,
            DiedName = record.DiedName ?? string.Empty,
            KilledBy = record.KilledBy ?? string.Empty
        };
    }

    private static CurrentDungeonCheckPointDto ToDto(
        CurrentDungeonCheckPointRecord record)
    {
        return new CurrentDungeonCheckPointDto
        {
            Id = record.Id,
            Status = record.Status
        };
    }

    private static CurrentDungeonCheckPointRecord FromDto(
        CurrentDungeonCheckPointDto dto)
    {
        return new CurrentDungeonCheckPointRecord(dto.Id, dto.Status);
    }

    private static DateTime NormalizeUtc(DateTime value)
    {
        return value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    private sealed class CurrentDungeonDto
    {
        public CurrentDungeonMode Mode { get; set; }
        public CurrentDungeonMapType MapType { get; set; }
        public string? MainMapIndex { get; set; }
        public List<Guid>? GuidList { get; set; } = [];
        public CurrentDungeonTier Tier { get; set; } =
            CurrentDungeonTier.Unknown;
        public int Level { get; set; } = -1;
        public CurrentDungeonFaction Faction { get; set; } =
            CurrentDungeonFaction.Unknown;
        public CurrentDungeonCityFaction CityFaction { get; set; } =
            CurrentDungeonCityFaction.Unknown;
        public DateTime EnterDungeonFirstTime { get; set; }
        public int TotalRunTimeInSeconds { get; set; }
        public int PartySize { get; set; } = 1;
        public List<CurrentDungeonEventDto>? Events { get; set; } = [];
        public List<CurrentDungeonLootDto>? Loot { get; set; } = [];
        public List<CurrentDungeonCombatEventDto>? CombatEvents { get; set; } =
            [];
        public CurrentDungeonStatus Status { get; set; }
        public double Fame { get; set; }
        public double ReSpec { get; set; }
        public double Silver { get; set; }
        public double Might { get; set; }
        public double Favor { get; set; }
        public double BrecilianStanding { get; set; }
        public double FactionCoins { get; set; }
        public double FactionStanding { get; set; }

        [JsonPropertyName("FactionFlags")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double LegacyFactionFlags
        {
            get => 0;
            set
            {
                if (FactionStanding == 0)
                {
                    FactionStanding = value;
                }
            }
        }

        public string? DiedName { get; set; }
        public string? KilledBy { get; set; }
        public CurrentDungeonKillStatus KillStatus { get; set; }
        public CurrentDungeonMistsRarity MistsRarity { get; set; }
        public CurrentDungeonMistsType MistsType { get; set; }
        public CurrentDungeonDragonAreaPortalSize DragonAreaPortalSize
        {
            get;
            set;
        }
        public List<CurrentDungeonCheckPointDto>? CheckPoints { get; set; }
    }

    private sealed class CurrentDungeonEventDto
    {
        public int Id { get; set; }
        public DateTime Opened { get; set; }
        public bool IsBossChest { get; set; }
        public bool IsChestOpen { get; set; }
        public CurrentDungeonTreasureRarity Rarity { get; set; }
        public CurrentDungeonChestStatus Status { get; set; }
        public CurrentDungeonEventType Type { get; set; }
        public string? UniqueName { get; set; }
        public CurrentDungeonShrineType ShrineType { get; set; }
        public CurrentDungeonShrineBuff ShrineBuff { get; set; }
    }

    private sealed class CurrentDungeonLootDto
    {
        public string? UniqueName { get; set; }
        public DateTime UtcDiscoveryTime { get; set; }
        public int Quantity { get; set; }
        public long EstimatedMarketValueInternal { get; set; }
        public long SourceObjectId { get; set; }
        public string? SourceName { get; set; }
        public CurrentDungeonLootSourceType SourceType { get; set; }
    }

    private sealed class CurrentDungeonCombatEventDto
    {
        public CurrentDungeonKillStatus Status { get; set; }
        public string? DiedName { get; set; }
        public string? KilledBy { get; set; }
    }

    private sealed class CurrentDungeonCheckPointDto
    {
        public int Id { get; set; }
        public CurrentDungeonCheckPointStatus Status { get; set; }
    }
}
