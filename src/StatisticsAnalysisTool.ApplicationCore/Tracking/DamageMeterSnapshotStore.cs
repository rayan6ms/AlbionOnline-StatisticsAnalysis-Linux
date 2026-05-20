using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DamageMeterStoredSpell
{
    public int SpellIndex { get; init; }
    public int ItemIndex { get; init; }
    public string UniqueName { get; init; } = string.Empty;
    public long DamageHealValue { get; init; }
    public string DamageHealShortString { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public int Ticks { get; init; }
    public double DamageInPercent { get; init; }
    public double DamagePercentage { get; init; }
    public int HealthChangeType { get; init; }
}

public sealed record DamageMeterStoredPlayer
{
    public string Name { get; init; } = string.Empty;
    public Guid CauserGuid { get; init; }
    public TimeSpan CombatTime { get; init; }
    public long Damage { get; init; }
    public string DamageShortString { get; init; } = string.Empty;
    public double Dps { get; init; }
    public string DpsString { get; init; } = string.Empty;
    public double DamageInPercent { get; init; }
    public double DamagePercentage { get; init; }
    public long Heal { get; init; }
    public string HealShortString { get; init; } = string.Empty;
    public string HpsString { get; init; } = string.Empty;
    public double Hps { get; init; }
    public double HealInPercent { get; init; }
    public double HealPercentage { get; init; }
    public double OverhealedPercentageOfTotalHealing { get; init; }
    public long TakenDamage { get; init; }
    public string TakenDamageShortString { get; init; } = string.Empty;
    public double TakenDamageInPercent { get; init; }
    public double TakenDamagePercentage { get; init; }
    public IReadOnlyList<DamageMeterStoredSpell> Spells { get; init; } = [];
    public string CauserMainHandItemUniqueName { get; init; } = string.Empty;
    public string ShopSubCategory { get; init; } = string.Empty;
}

public sealed record DamageMeterStoredTopEntry
{
    public int Rank { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public long Value { get; init; }
    public string ValueString =>
        DamageMeterSnapshotFactory.FormatShort(Value);
    public string Detail { get; init; } = string.Empty;
}

public sealed record DamageMeterStoredTopStatistics
{
    public IReadOnlyList<DamageMeterStoredTopEntry> TopSingleHits
    {
        get;
        init;
    } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry> TopSingleHeals
    {
        get;
        init;
    } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry> TopLastHits
    {
        get;
        init;
    } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry> TopOverheals
    {
        get;
        init;
    } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry> TopTakenDamage
    {
        get;
        init;
    } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry>
        TopBurstDamageFiveSeconds { get; init; } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry>
        TopBurstDamageTenSeconds { get; init; } = [];
    public IReadOnlyList<DamageMeterStoredTopEntry> TopAttackedTargets
    {
        get;
        init;
    } = [];
}

public sealed record DamageMeterStoredYourStatsTopEntry
{
    public int Rank { get; init; }
    public string Name { get; init; } = string.Empty;
    public long Value { get; init; }
    public string ValueString =>
        DamageMeterSnapshotFactory.FormatShort(Value);
}

public sealed record DamageMeterStoredYourStats
{
    public bool HasData { get; init; }
    public string TotalDamage { get; init; } = "0";
    public string TotalDps { get; init; } = "0";
    public string PeakDpsThreeSeconds { get; init; } = "0";
    public string PeakDpsFiveSeconds { get; init; } = "0";
    public string PeakDpsTenSeconds { get; init; } = "0";
    public string BiggestHit { get; init; } = "0";
    public string PveDamage { get; init; } = "0";
    public string PvpDamage { get; init; } = "0";
    public string TotalHealing { get; init; } = "0";
    public string EffectiveHealing { get; init; } = "0";
    public string OverhealPercent { get; init; } = "0.00%";
    public IReadOnlyList<DamageMeterStoredYourStatsTopEntry>
        TopHealingTargets { get; init; } = [];
    public string DamageTaken { get; init; } = "0";
    public string Dtps { get; init; } = "0";
    public IReadOnlyList<DamageMeterStoredYourStatsTopEntry>
        TopDamageTakenBySpell { get; init; } = [];
    public string CombatTime { get; init; } = "0:00";
    public string FightCount { get; init; } = "0";
    public string AverageFightDuration { get; init; } = "0:00";
}

public sealed record DamageMeterStoredSnapshot
{
    public DateTime Timestamp { get; init; }
    public string Location { get; init; } = string.Empty;
    public bool IsAutoSave { get; init; }
    public IReadOnlyList<DamageMeterStoredPlayer> DamageMeter
    {
        get;
        init;
    } = [];
    public DamageMeterStoredTopStatistics DamageStats { get; init; } =
        new();
    public DamageMeterStoredYourStats YourStats { get; init; } = new();
}

public sealed class DamageMeterSnapshotFactory(
    DamageMeterMetadataResolver? metadataResolver = null)
{
    private const double MaximumDps = 9999;
    private readonly DamageMeterMetadataResolver _metadataResolver =
        metadataResolver ?? new DamageMeterMetadataResolver();

    public DamageMeterStoredSnapshot? Create(
        DamageMeterSessionSnapshot session,
        DateTimeOffset timestamp,
        string? location,
        bool isAutoSave)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!(session.Players ?? []).Any(x =>
                x.Damage > 0 || x.Heal > 0))
        {
            return null;
        }

        var players = (session.Players ?? [])
            .Where(x =>
                x.Damage > 0 || x.Heal > 0 || x.Overheal > 0)
            .ToArray();
        var maximumDamage = players.Max(x => x.Damage);
        var maximumHeal = players.Max(x => x.Heal);
        var maximumTakenDamage = players.Max(x => x.TakenDamage);
        var totalDamage = players.Sum(x => x.Damage);
        var totalHeal = players.Sum(x => x.Heal);
        var totalTakenDamage = players.Sum(x => x.TakenDamage);
        return new DamageMeterStoredSnapshot
        {
            Timestamp = timestamp.UtcDateTime,
            Location = location ?? string.Empty,
            IsAutoSave = isAutoSave,
            DamageMeter = players.Select(player => CreatePlayer(
                    player,
                    timestamp,
                    maximumDamage,
                    maximumHeal,
                    maximumTakenDamage,
                    totalDamage,
                    totalHeal,
                    totalTakenDamage))
                .ToArray(),
            DamageStats = CreateTopStatistics(session.TopStatistics),
            YourStats = CreateYourStats(session.YourStats)
        };
    }

    private DamageMeterStoredPlayer CreatePlayer(
        DamageMeterPlayerSnapshot player,
        DateTimeOffset timestamp,
        long maximumDamage,
        long maximumHeal,
        long maximumTakenDamage,
        long totalDamage,
        long totalHeal,
        long totalTakenDamage)
    {
        var combatTime = GetCombatTime(player, timestamp);
        var dps = GetPerSecond(player.Damage, player, timestamp);
        var hps = GetPerSecond(player.Heal, player, timestamp);
        var mainHand = _metadataResolver.GetItem(
            player.Equipment?.MainHand ?? 0);
        var spells = player.Spells ?? [];
        return new DamageMeterStoredPlayer
        {
            Name = player.Name,
            CauserGuid = player.CharacterGuid,
            CombatTime = combatTime,
            Damage = player.Damage,
            DamageShortString = FormatShort(player.Damage),
            Dps = dps,
            DpsString = FormatShort(dps),
            DamageInPercent = Percent(player.Damage, maximumDamage),
            DamagePercentage = Percent(player.Damage, totalDamage),
            Heal = player.Heal,
            HealShortString = FormatShort(player.Heal),
            Hps = hps,
            HpsString = FormatShort(hps),
            HealInPercent = Percent(player.Heal, maximumHeal),
            HealPercentage = Percent(player.Heal, totalHeal),
            OverhealedPercentageOfTotalHealing = Percent(
                player.Overheal,
                player.Heal + player.Overheal),
            TakenDamage = player.TakenDamage,
            TakenDamageShortString = FormatShort(player.TakenDamage),
            TakenDamageInPercent = Percent(
                player.TakenDamage,
                maximumTakenDamage),
            TakenDamagePercentage = Percent(
                player.TakenDamage,
                totalTakenDamage),
            Spells = spells
                .Select(spell => CreateSpell(spell, spells))
                .ToArray(),
            CauserMainHandItemUniqueName =
                mainHand?.UniqueName ?? string.Empty,
            ShopSubCategory =
                mainHand?.ShopSubCategory1 ?? string.Empty
        };
    }

    private DamageMeterStoredSpell CreateSpell(
        DamageMeterSpellSnapshot spell,
        IReadOnlyList<DamageMeterSpellSnapshot> playerSpells)
    {
        var metadata = _metadataResolver.GetSpell(spell.SpellIndex);
        var maximum = playerSpells
            .Select(x => x.Value)
            .DefaultIfEmpty()
            .Max();
        var total = playerSpells.Sum(x => x.Value);
        return new DamageMeterStoredSpell
        {
            SpellIndex = spell.SpellIndex,
            ItemIndex = spell.ItemIndex,
            UniqueName = metadata?.UniqueName
                         ?? (spell.SpellIndex <= 0
                             ? "AUTO_ATTACK"
                             : spell.UniqueName),
            DamageHealValue = spell.Value,
            DamageHealShortString = FormatShort(spell.Value),
            Target = metadata?.Target ?? spell.Target,
            Category = spell.SpellIndex <= 0
                ? "damage"
                : metadata?.Category ?? spell.Category,
            Ticks = checked((int) Math.Min(int.MaxValue, spell.Ticks)),
            DamageInPercent = Percent(spell.Value, maximum),
            DamagePercentage = Percent(spell.Value, total),
            HealthChangeType =
                spell.Type == DamageMeterContributionType.Heal ? 1 : 0
        };
    }

    public static DamageMeterStoredTopStatistics CreateTopStatistics(
        DamageMeterTopStatisticsSnapshot? top)
    {
        top ??= DamageMeterTopStatisticsSnapshot.Empty;
        return new DamageMeterStoredTopStatistics
        {
            TopSingleHits = Entries(top.TopSingleHits),
            TopSingleHeals = Entries(top.TopSingleHeals),
            TopLastHits = Entries(top.TopLastHits),
            TopOverheals = Entries(top.TopOverheals),
            TopTakenDamage = Entries(top.TopTakenDamage),
            TopBurstDamageFiveSeconds =
                Entries(top.TopBurstDamageFiveSeconds),
            TopBurstDamageTenSeconds =
                Entries(top.TopBurstDamageTenSeconds),
            TopAttackedTargets = Entries(top.TopAttackedTargets)
        };
    }

    private static IReadOnlyList<DamageMeterStoredTopEntry> Entries(
        IEnumerable<DamageMeterTopStatisticsEntry>? entries)
    {
        return (entries ?? []).Select(x => new DamageMeterStoredTopEntry
        {
            Rank = x.Rank,
            PlayerName = x.PlayerName,
            Value = x.Value
        }).ToArray();
    }

    public static DamageMeterStoredYourStats CreateYourStats(
        DamageMeterYourStatsSnapshot? stats)
    {
        stats ??= DamageMeterYourStatsSnapshot.Empty;
        return new DamageMeterStoredYourStats
        {
            HasData = stats.HasData,
            TotalDamage = FormatShort(stats.TotalDamage),
            TotalDps = FormatShort(stats.TotalDps),
            PeakDpsThreeSeconds = FormatShort(stats.PeakDpsThreeSeconds),
            PeakDpsFiveSeconds = FormatShort(stats.PeakDpsFiveSeconds),
            PeakDpsTenSeconds = FormatShort(stats.PeakDpsTenSeconds),
            BiggestHit = FormatShort(stats.BiggestHit),
            PveDamage = FormatShort(stats.PveDamage),
            PvpDamage = FormatShort(stats.PvpDamage),
            TotalHealing = FormatShort(stats.TotalHealing),
            EffectiveHealing = FormatShort(stats.EffectiveHealing),
            OverhealPercent = FormatPercent(stats.OverhealPercent),
            TopHealingTargets = YourStatsEntries(
                stats.TopHealingTargets),
            DamageTaken = FormatShort(stats.DamageTaken),
            Dtps = FormatShort(stats.Dtps),
            TopDamageTakenBySpell = YourStatsEntries(
                stats.TopDamageTakenBySpell),
            CombatTime = FormatDuration(stats.CombatTime),
            FightCount = stats.FightCount.ToString(
                "N0",
                CultureInfo.CurrentCulture),
            AverageFightDuration =
                FormatDuration(stats.AverageFightDuration)
        };
    }

    private static IReadOnlyList<DamageMeterStoredYourStatsTopEntry>
        YourStatsEntries(
            IEnumerable<DamageMeterYourStatsTopEntry>? entries)
    {
        return (entries ?? [])
            .Select(x => new DamageMeterStoredYourStatsTopEntry
            {
                Rank = x.Rank,
                Name = x.Name,
                Value = x.Value
            })
            .ToArray();
    }

    private static TimeSpan GetCombatTime(
        DamageMeterPlayerSnapshot player,
        DateTimeOffset timestamp)
    {
        var active = (player.CombatIntervals ?? [])
            .Where(x => x.EndTime is null && timestamp > x.StartTime)
            .Aggregate(
                TimeSpan.Zero,
                (sum, interval) =>
                    sum + (timestamp - interval.StartTime));
        return player.CombatTime + active;
    }

    private static double GetPerSecond(
        long value,
        DamageMeterPlayerSnapshot player,
        DateTimeOffset timestamp)
    {
        var seconds = GetCombatTime(player, timestamp).TotalSeconds;
        if (seconds <= 0 && player.CombatStart is { } start)
        {
            seconds = (timestamp - start).TotalSeconds;
        }

        if (seconds <= 0)
        {
            return value > 0 ? MaximumDps : 0;
        }

        return Math.Min(value / seconds, MaximumDps);
    }

    private static double Percent(long value, long total)
    {
        return total > 0 ? value / (double) total * 100 : 0;
    }

    private static string FormatPercent(double value)
    {
        return $"{value.ToString("N2", CultureInfo.CurrentCulture)}%";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss", CultureInfo.CurrentCulture)
            : duration.ToString(@"m\:ss", CultureInfo.CurrentCulture);
    }

    public static string FormatShort(double value)
    {
        if (double.IsNaN(value))
        {
            return "0";
        }

        if (double.IsInfinity(value))
        {
            return double.MaxValue.ToString(CultureInfo.InvariantCulture);
        }

        return FormatShort((decimal) value);
    }

    public static string FormatShort(long value)
    {
        return FormatShort((decimal) value);
    }

    private static string FormatShort(decimal value)
    {
        var culture = CultureInfo.CurrentCulture;
        if (value < -10_000_000)
        {
            return (value / 1_000_000m).ToString("#.##'M'", culture);
        }

        if (value < -1_000)
        {
            return (value / 1_000m).ToString("#.##'K'", culture);
        }

        if (value < 1_000)
        {
            return value.ToString("N0", culture);
        }

        if (value < 1_000_000)
        {
            return (value / 1_000m).ToString("#.##'K'", culture);
        }

        return (value / 1_000_000m).ToString("#.##'M'", culture);
    }
}

public sealed class DamageMeterSnapshotStore(string path)
{
    private const int BufferSize = 65_536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private readonly string _path = Path.GetFullPath(
        string.IsNullOrWhiteSpace(path)
            ? throw new ArgumentException(
                "A snapshot path is required.",
                nameof(path))
            : path);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath => _path;

    public async Task<IReadOnlyList<DamageMeterStoredSnapshot>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var temporaryPath = _path + ".tmp";
            if (File.Exists(temporaryPath))
            {
                var temporary = await TryLoadAsync(
                        temporaryPath,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (temporary is not null)
                {
                    File.Move(temporaryPath, _path, overwrite: true);
                    return temporary;
                }

                File.Delete(temporaryPath);
            }

            return await TryLoadAsync(_path, cancellationToken)
                       .ConfigureAwait(false)
                   ?? [];
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(
        IEnumerable<DamageMeterStoredSnapshot> snapshots,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporaryPath = _path + ".tmp";
            await using (var stream = new FileStream(
                             temporaryPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             FileOptions.Asynchronous
                             | FileOptions.SequentialScan))
            {
                await JsonSerializer.SerializeAsync(
                        stream,
                        snapshots.ToArray(),
                        JsonOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            RestrictPermissions(temporaryPath);
            File.Move(temporaryPath, _path, overwrite: true);
            RestrictPermissions(_path);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<
        IReadOnlyList<DamageMeterStoredSnapshot>?> TryLoadAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var snapshots = await JsonSerializer.DeserializeAsync<
                    List<DamageMeterStoredSnapshot>>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
            return snapshots?.Select(Normalize).ToArray();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DamageMeterStoredSnapshot Normalize(
        DamageMeterStoredSnapshot snapshot)
    {
        return snapshot with
        {
            Location = snapshot.Location ?? string.Empty,
            DamageMeter = (snapshot.DamageMeter ?? [])
                .Where(x => x is not null)
                .Select(x => x with
                {
                    Name = x.Name ?? string.Empty,
                    DamageShortString =
                        x.DamageShortString ?? string.Empty,
                    DpsString = x.DpsString ?? string.Empty,
                    HealShortString =
                        x.HealShortString ?? string.Empty,
                    HpsString = x.HpsString ?? string.Empty,
                    TakenDamageShortString =
                        x.TakenDamageShortString ?? string.Empty,
                    Spells = (x.Spells ?? [])
                        .Where(y => y is not null)
                        .Select(y => y with
                        {
                            UniqueName = y.UniqueName ?? string.Empty,
                            DamageHealShortString =
                                y.DamageHealShortString ?? string.Empty,
                            Target = y.Target ?? string.Empty,
                            Category = y.Category ?? string.Empty
                        })
                        .ToArray(),
                    CauserMainHandItemUniqueName =
                        x.CauserMainHandItemUniqueName ?? string.Empty,
                    ShopSubCategory =
                        x.ShopSubCategory ?? string.Empty
                })
                .ToArray(),
            DamageStats = snapshot.DamageStats ?? new(),
            YourStats = snapshot.YourStats ?? new()
        };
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
}
