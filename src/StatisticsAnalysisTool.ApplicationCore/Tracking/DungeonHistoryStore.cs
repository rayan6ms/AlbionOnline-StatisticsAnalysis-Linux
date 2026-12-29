using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DungeonHistoryLoadStatus
{
    Missing,
    Loaded,
    RecoveredTemporaryFile,
    Malformed
}

public enum DungeonHistorySaveStatus
{
    Saved,
    Unchanged,
    SkippedIncompleteSession,
    BlockedByMalformedHistory,
    Failed
}

public sealed record DungeonHistoryLoadResult(
    IReadOnlyList<DungeonSessionRunSnapshot> Runs,
    DungeonHistoryLoadStatus Status);

public sealed class DungeonHistoryStore
{
    public const int MaximumRuns = 9_999;
    private const int BufferSize = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling =
            JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private readonly object _sync = new();
    private byte[]? _lastContent;
    private bool _hasMalformedPrimary;

    public DungeonHistoryStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
    }

    public string FilePath { get; }

    public DungeonHistoryLoadResult Load()
    {
        lock (_sync)
        {
            var temporaryPath = FilePath + ".tmp";
            if (File.Exists(temporaryPath))
            {
                var recovered = TryLoad(temporaryPath);
                if (recovered is not null)
                {
                    try
                    {
                        EnsureDirectory();
                        File.Move(
                            temporaryPath,
                            FilePath,
                            overwrite: true);
                        RestrictPermissions(FilePath);
                        _lastContent = Serialize(recovered);
                        _hasMalformedPrimary = false;
                        return new DungeonHistoryLoadResult(
                            MapValidCompletedRuns(recovered),
                            DungeonHistoryLoadStatus
                                .RecoveredTemporaryFile);
                    }
                    catch (Exception ex) when (
                        ex is IOException
                            or UnauthorizedAccessException)
                    {
                        _hasMalformedPrimary = true;
                        return new DungeonHistoryLoadResult(
                            [],
                            DungeonHistoryLoadStatus.Malformed);
                    }
                }

                TryDelete(temporaryPath);
            }

            if (!File.Exists(FilePath))
            {
                _lastContent = null;
                _hasMalformedPrimary = false;
                return new DungeonHistoryLoadResult(
                    [],
                    DungeonHistoryLoadStatus.Missing);
            }

            var stored = TryLoad(FilePath);
            if (stored is null)
            {
                _lastContent = null;
                _hasMalformedPrimary = true;
                return new DungeonHistoryLoadResult(
                    [],
                    DungeonHistoryLoadStatus.Malformed);
            }

            _lastContent = Serialize(stored);
            _hasMalformedPrimary = false;
            return new DungeonHistoryLoadResult(
                MapValidCompletedRuns(stored),
                DungeonHistoryLoadStatus.Loaded);
        }
    }

    public DungeonHistorySaveStatus Save(
        DungeonSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.HasSequenceGap)
        {
            return DungeonHistorySaveStatus.SkippedIncompleteSession;
        }

        var stored = snapshot.Runs
            .Where(run => run.Status == DungeonSessionRunStatus.Done)
            .OrderByDescending(run => run.EnteredAt)
            .Take(MaximumRuns)
            .Select(Map)
            .ToArray();
        var content = Serialize(stored);

        lock (_sync)
        {
            if (_hasMalformedPrimary && stored.Length == 0)
            {
                return DungeonHistorySaveStatus
                    .BlockedByMalformedHistory;
            }

            if (_lastContent is not null
                && content.AsSpan().SequenceEqual(_lastContent))
            {
                return DungeonHistorySaveStatus.Unchanged;
            }

            var temporaryPath = FilePath + ".tmp";
            try
            {
                EnsureDirectory();
                using (var stream = new FileStream(
                           temporaryPath,
                           FileMode.Create,
                           FileAccess.Write,
                           FileShare.None,
                           BufferSize,
                           FileOptions.SequentialScan))
                {
                    stream.Write(content);
                    stream.Flush(flushToDisk: true);
                }

                RestrictPermissions(temporaryPath);
                File.Move(temporaryPath, FilePath, overwrite: true);
                RestrictPermissions(FilePath);
                _lastContent = content;
                _hasMalformedPrimary = false;
                return DungeonHistorySaveStatus.Saved;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                return DungeonHistorySaveStatus.Failed;
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }
    }

    private static IReadOnlyList<DungeonSessionRunSnapshot>
        MapValidCompletedRuns(IEnumerable<DungeonHistoryRunDto> stored)
    {
        var result = new List<DungeonSessionRunSnapshot>();
        foreach (var dto in stored)
        {
            if (dto is null
                || dto.Status != DungeonSessionRunStatus.Done
                || !DungeonSessionClassifier.IsDungeon(dto.MapType)
                || dto.Mode == DungeonSessionMode.Unknown
                || dto.EnterDungeonFirstTime == default
                || dto.GuidList is not { Count: > 0 }
                || dto.TotalRunTimeInSeconds < 0
                || !AreFinite(dto))
            {
                continue;
            }

            result.Add(Map(dto));
            if (result.Count == MaximumRuns)
            {
                break;
            }
        }

        return result
            .OrderByDescending(run => run.EnteredAt)
            .ToArray();
    }

    private static bool AreFinite(DungeonHistoryRunDto dto)
    {
        return double.IsFinite(dto.Fame)
               && double.IsFinite(dto.ReSpec)
               && double.IsFinite(dto.Silver)
               && double.IsFinite(dto.Might)
               && double.IsFinite(dto.Favor)
               && double.IsFinite(dto.BrecilianStanding)
               && double.IsFinite(dto.FactionCoins)
               && double.IsFinite(dto.FactionFlags);
    }

    private static DungeonHistoryRunDto Map(
        DungeonSessionRunSnapshot run)
    {
        return new DungeonHistoryRunDto
        {
            Mode = run.Mode,
            MapType = run.MapType,
            MainMapIndex = run.MainMapIndex ?? string.Empty,
            GuidList = run.MapGuids.ToList(),
            Tier = run.Tier > 0 ? run.Tier : -1,
            Level = run.Level,
            Faction = run.Faction,
            EnterDungeonFirstTime = run.EnteredAt.UtcDateTime,
            TotalRunTimeInSeconds = Math.Max(
                0,
                run.TotalRunTimeInSeconds),
            Events = (run.Events ?? []).Select(Map).ToList(),
            Loot = (run.Loot ?? []).Select(Map).ToList(),
            Status = DungeonSessionRunStatus.Done,
            Fame = run.Values.Fame,
            ReSpec = run.Values.ReSpec,
            Silver = run.Values.Silver,
            Might = run.Values.Might,
            Favor = run.Values.Favor,
            BrecilianStanding = run.BrecilienStanding,
            DiedName = run.DiedName ?? string.Empty,
            KilledBy = run.KilledBy ?? string.Empty,
            KillStatus = run.KillStatus,
            MistsRarity = run.MistsRarity,
            CheckPoints = (run.CheckPoints ?? []).Select(Map).ToList(),
            RunningIntervals = (run.RunningIntervals ?? [])
                .Where(interval => interval.EndedAt is not null)
                .ToList(),
            IsLevelLockedFromEntrance =
                run.IsLevelLockedFromEntrance,
            ClusterType = run.ClusterType
        };
    }

    private static DungeonHistoryPointOfInterestDto Map(
        DungeonSessionPointOfInterest point)
    {
        return new DungeonHistoryPointOfInterestDto
        {
            Id = point.ObjectId is >= int.MinValue and <= int.MaxValue
                ? (int) point.ObjectId
                : 0,
            ObjectId = point.ObjectId,
            Opened = point.OpenedAt?.UtcDateTime ?? default,
            IsBossChest = point.IsBossChest,
            IsChestOpen =
                point.Status == DungeonSessionPointOfInterestStatus.Open,
            Rarity = point.Rarity,
            Status = point.Status
                     == DungeonSessionPointOfInterestStatus.Open
                ? 2
                : 1,
            Type = point.Type,
            UniqueName = point.UniqueName ?? string.Empty,
            ShrineType = point.ShrineType,
            ShrineBuff = point.ShrineBuff
        };
    }

    private static DungeonHistoryLootDto Map(
        DungeonSessionLootItem loot)
    {
        return new DungeonHistoryLootDto
        {
            UniqueName = loot.UniqueName ?? string.Empty,
            UtcDiscoveryTime = loot.DiscoveredAt.UtcDateTime,
            Quantity = loot.Quantity,
            EstimatedMarketValueInternal =
                loot.EstimatedMarketValueInternal,
            SourceObjectId = loot.SourceObjectId,
            SourceName = loot.SourceName ?? string.Empty,
            SourceType = loot.SourceType,
            ObjectId = loot.ObjectId,
            ItemIndex = loot.ItemIndex
        };
    }

    private static DungeonHistoryCheckPointDto Map(
        DungeonSessionCheckPoint checkPoint)
    {
        return new DungeonHistoryCheckPointDto
        {
            Id = checkPoint.ObjectId is >= int.MinValue and <= int.MaxValue
                ? (int) checkPoint.ObjectId
                : 0,
            ObjectId = checkPoint.ObjectId,
            Status = checkPoint.Status
        };
    }

    private static DungeonSessionRunSnapshot Map(
        DungeonHistoryRunDto dto)
    {
        var enteredAt = AsUtc(dto.EnterDungeonFirstTime);
        var intervals = (dto.RunningIntervals ?? [])
            .Where(interval =>
                interval.EndedAt is not null
                && interval.EndedAt >= interval.StartedAt)
            .ToArray();
        if (intervals.Length == 0)
        {
            intervals =
            [
                new DungeonSessionInterval(
                    enteredAt,
                    enteredAt.AddSeconds(
                        dto.TotalRunTimeInSeconds))
            ];
        }

        var events = (dto.Events ?? [])
            .Where(point => point is not null)
            .Select(point => new DungeonSessionPointOfInterest(
                point.ObjectId != 0 ? point.ObjectId : point.Id,
                point.UniqueName ?? string.Empty,
                point.Type,
                point.Rarity,
                point.ShrineType,
                point.ShrineBuff,
                point.IsBossChest,
                point.Status == 2
                    ? DungeonSessionPointOfInterestStatus.Open
                    : DungeonSessionPointOfInterestStatus.Closed,
                point.Opened == default
                    ? null
                    : AsUtc(point.Opened)))
            .ToArray();
        var loot = (dto.Loot ?? [])
            .Where(item =>
                item is not null
                && !string.IsNullOrWhiteSpace(item.UniqueName)
                && item.Quantity > 0)
            .Select(item => new DungeonSessionLootItem(
                item.ObjectId,
                item.ItemIndex,
                item.UniqueName!,
                item.Quantity,
                AsUtc(item.UtcDiscoveryTime),
                item.EstimatedMarketValueInternal)
            {
                SourceObjectId = item.SourceObjectId,
                SourceName = item.SourceName ?? string.Empty,
                SourceType = item.SourceType
            })
            .ToArray();
        return new DungeonSessionRunSnapshot(
            dto.GuidList!.ToArray(),
            dto.MapType,
            dto.Mode,
            dto.MainMapIndex ?? string.Empty,
            enteredAt,
            DungeonSessionRunStatus.Done,
            intervals,
            dto.TotalRunTimeInSeconds,
            new DungeonSessionValues(
                dto.Fame,
                dto.ReSpec,
                dto.Silver,
                dto.Might,
                dto.Favor),
            dto.Tier > 0 ? dto.Tier : 0,
            dto.Level,
            dto.IsLevelLockedFromEntrance,
            dto.Faction,
            events)
        {
            Loot = loot,
            TotalLootValue = loot.Sum(item =>
                item.TotalEstimatedMarketValue),
            MostValuableLoot = loot.MaxBy(item =>
                item.EstimatedMarketValueInternal),
            DiedName = dto.DiedName ?? string.Empty,
            KilledBy = dto.KilledBy ?? string.Empty,
            KillStatus = dto.KillStatus,
            CheckPoints = (dto.CheckPoints ?? [])
                .Where(checkPoint => checkPoint is not null)
                .Select(checkPoint => new DungeonSessionCheckPoint(
                    checkPoint.ObjectId != 0
                        ? checkPoint.ObjectId
                        : checkPoint.Id,
                    checkPoint.Status))
                .ToArray(),
            BrecilienStanding = dto.BrecilianStanding,
            ClusterType = dto.ClusterType,
            MistsRarity = dto.MistsRarity
        };
    }

    private static DateTimeOffset AsUtc(DateTime value)
    {
        return new DateTimeOffset(
            value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
            });
    }

    private static byte[] Serialize<T>(T value)
    {
        return JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
    }

    private static List<DungeonHistoryRunDto>? TryLoad(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.SequentialScan);
            return JsonSerializer.Deserialize<List<DungeonHistoryRunDto>>(
                stream,
                JsonOptions);
        }
        catch (Exception ex) when (
            ex is IOException
                or UnauthorizedAccessException
                or JsonException
                or NotSupportedException)
        {
            return null;
        }
    }

    private void EnsureDirectory()
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static void RestrictPermissions(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class DungeonHistoryRunDto
{
    public DungeonSessionMode Mode { get; set; }
    public DungeonSessionMapType MapType { get; set; }
    public string? MainMapIndex { get; set; }
    public List<Guid>? GuidList { get; set; } = [];
    public int Tier { get; set; } = -1;
    public int Level { get; set; } = -1;
    public DungeonSessionFaction Faction { get; set; }
    public int CityFaction { get; set; }
    public DateTime EnterDungeonFirstTime { get; set; }
    public int TotalRunTimeInSeconds { get; set; }
    public List<DungeonHistoryPointOfInterestDto>? Events { get; set; } = [];
    public List<DungeonHistoryLootDto>? Loot { get; set; } = [];
    public DungeonSessionRunStatus Status { get; set; }
    public double Fame { get; set; }
    public double ReSpec { get; set; }
    public double Silver { get; set; }
    public double Might { get; set; }
    public double Favor { get; set; }
    public double BrecilianStanding { get; set; }
    public double FactionCoins { get; set; }
    public double FactionFlags { get; set; }
    public string? DiedName { get; set; }
    public string? KilledBy { get; set; }
    public DungeonSessionKillStatus KillStatus { get; set; }
    public DungeonSessionMistsRarity MistsRarity { get; set; }
    public List<DungeonHistoryCheckPointDto>? CheckPoints { get; set; } = [];

    // Additive fields are ignored by the current Windows DTO.
    public List<DungeonSessionInterval>? RunningIntervals { get; set; } = [];
    public bool IsLevelLockedFromEntrance { get; set; }
    public DungeonSessionClusterType ClusterType { get; set; }
}

internal sealed class DungeonHistoryPointOfInterestDto
{
    public int Id { get; set; }
    public DateTime Opened { get; set; }
    public bool IsBossChest { get; set; }
    public bool IsChestOpen { get; set; }
    public DungeonSessionTreasureRarity Rarity { get; set; }
    // Windows ChestStatus is Unknown=0, Close=1, Open=2.
    public int Status { get; set; }
    public DungeonSessionPointOfInterestType Type { get; set; }
    public string? UniqueName { get; set; }
    public DungeonSessionShrineType ShrineType { get; set; }
    public DungeonSessionShrineBuff ShrineBuff { get; set; }

    // Preserves the portable 64-bit identity without breaking Windows.
    public long ObjectId { get; set; }
}

internal sealed class DungeonHistoryLootDto
{
    public string? UniqueName { get; set; }
    public DateTime UtcDiscoveryTime { get; set; }
    public int Quantity { get; set; }
    public long EstimatedMarketValueInternal { get; set; }
    public long SourceObjectId { get; set; }
    public string? SourceName { get; set; }
    public DungeonSessionLootSourceType SourceType { get; set; }

    // Additive correlation metadata ignored by the current Windows DTO.
    public long ObjectId { get; set; }
    public int ItemIndex { get; set; }
}

internal sealed class DungeonHistoryCheckPointDto
{
    public int Id { get; set; }
    public DungeonSessionCheckPointStatus Status { get; set; }

    // Preserves the portable 64-bit identity without breaking Windows.
    public long ObjectId { get; set; }
}
