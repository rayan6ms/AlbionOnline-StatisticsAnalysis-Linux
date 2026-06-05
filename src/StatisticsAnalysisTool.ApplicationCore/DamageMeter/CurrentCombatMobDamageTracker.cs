using StatisticsAnalysisTool.ApplicationCore.Dashboard;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public sealed record CurrentCombatMobMetadata(
    int MobIndex,
    string UniqueName,
    string TypeId,
    double MaxHealth,
    int MapTier,
    bool IsProvisional);

public sealed class CurrentCombatMobPlayerDamageStats
{
    private readonly Dictionary<int, long> _damageBySpell = [];
    private readonly Dictionary<int, int> _hitCountBySpell = [];

    public Guid PlayerGuid { get; init; }
    public string PlayerName { get; private set; } = string.Empty;
    public long Damage { get; private set; }
    public DateTime FirstDamageTimeUtc { get; private set; }
    public DateTime LastDamageTimeUtc { get; private set; }
    public int LastContributionWeaponItemIndex { get; private set; }
    public IReadOnlyDictionary<int, long> DamageBySpell => _damageBySpell;
    public IReadOnlyDictionary<int, int> HitCountBySpell => _hitCountBySpell;

    public TimeSpan CombatTime =>
        FirstDamageTimeUtc == default || LastDamageTimeUtc < FirstDamageTimeUtc
            ? TimeSpan.Zero
            : LastDamageTimeUtc - FirstDamageTimeUtc;

    public void RecordDamage(
        string? playerName,
        int causingSpellIndex,
        int weaponItemIndex,
        long value,
        DateTime timestampUtc)
    {
        if (value <= 0)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(playerName))
        {
            PlayerName = playerName;
        }

        if (FirstDamageTimeUtc == default)
        {
            FirstDamageTimeUtc = timestampUtc;
        }

        LastDamageTimeUtc = timestampUtc;
        Damage += value;
        if (weaponItemIndex > 0)
        {
            LastContributionWeaponItemIndex = weaponItemIndex;
        }

        _damageBySpell[causingSpellIndex] =
            _damageBySpell.GetValueOrDefault(causingSpellIndex) + value;
        _hitCountBySpell[causingSpellIndex] =
            _hitCountBySpell.GetValueOrDefault(causingSpellIndex) + 1;
    }

    public CurrentCombatMobPlayerDamageStats Clone()
    {
        var clone = new CurrentCombatMobPlayerDamageStats
        {
            PlayerGuid = PlayerGuid,
            PlayerName = PlayerName,
            Damage = Damage,
            FirstDamageTimeUtc = FirstDamageTimeUtc,
            LastDamageTimeUtc = LastDamageTimeUtc,
            LastContributionWeaponItemIndex = LastContributionWeaponItemIndex
        };

        foreach (var (spellIndex, damage) in _damageBySpell)
        {
            clone._damageBySpell[spellIndex] = damage;
            clone._hitCountBySpell[spellIndex] =
                _hitCountBySpell.GetValueOrDefault(spellIndex);
        }

        return clone;
    }
}

public sealed class CurrentCombatMobDamageStats
{
    private readonly Dictionary<Guid, CurrentCombatMobPlayerDamageStats> _players = [];

    public Guid MobInstanceId { get; init; }
    public long MobObjectId { get; init; }
    public int MobIndex { get; private set; }
    public string UniqueName { get; private set; } = string.Empty;
    public string TypeId { get; private set; } = string.Empty;
    public string ClusterKey { get; init; } = string.Empty;
    public string ClusterName { get; init; } = string.Empty;
    public DashboardContentType ContentType { get; init; }
    public bool IsConfirmedMob { get; private set; }
    public int MapTier { get; private set; } = -1;
    public DateTime FirstSeenUtc { get; init; }
    public DateTime FirstDamageTimeUtc { get; private set; }
    public DateTime LastDamageTimeUtc { get; private set; }
    public double MaxHealth { get; private set; }
    public long Damage { get; private set; }
    public long Version { get; private set; }
    public IReadOnlyCollection<CurrentCombatMobPlayerDamageStats> Players =>
        _players.Values;

    public TimeSpan CombatTime =>
        FirstDamageTimeUtc == default || LastDamageTimeUtc < FirstDamageTimeUtc
            ? TimeSpan.Zero
            : LastDamageTimeUtc - FirstDamageTimeUtc;

    public bool UpdateMob(CurrentCombatMobMetadata mob)
    {
        ArgumentNullException.ThrowIfNull(mob);
        var wasConfirmed = IsConfirmedMob;
        MobIndex = mob.MobIndex;
        UniqueName = mob.UniqueName ?? string.Empty;
        TypeId = mob.TypeId ?? string.Empty;
        MaxHealth = mob.MaxHealth;
        MapTier = mob.MapTier;
        IsConfirmedMob = !mob.IsProvisional;
        return !wasConfirmed && IsConfirmedMob;
    }

    public void RecordDamage(
        Guid? playerGuid,
        string? playerName,
        int causingSpellIndex,
        int weaponItemIndex,
        long value,
        DateTime timestampUtc)
    {
        if (value <= 0)
        {
            return;
        }

        Damage += value;
        if (FirstDamageTimeUtc == default)
        {
            FirstDamageTimeUtc = timestampUtc;
        }

        LastDamageTimeUtc = timestampUtc;

        if (!playerGuid.HasValue)
        {
            return;
        }

        if (!_players.TryGetValue(playerGuid.Value, out var playerStats))
        {
            playerStats = new CurrentCombatMobPlayerDamageStats
            {
                PlayerGuid = playerGuid.Value
            };
            _players.Add(playerGuid.Value, playerStats);
        }

        playerStats.RecordDamage(
            playerName,
            causingSpellIndex,
            weaponItemIndex,
            value,
            timestampUtc);
    }

    public void MarkUpdated(long version)
    {
        Version = version;
    }

    public CurrentCombatMobDamageStats Clone()
    {
        var clone = new CurrentCombatMobDamageStats
        {
            MobInstanceId = MobInstanceId,
            MobObjectId = MobObjectId,
            MobIndex = MobIndex,
            UniqueName = UniqueName,
            TypeId = TypeId,
            ClusterKey = ClusterKey,
            ClusterName = ClusterName,
            ContentType = ContentType,
            IsConfirmedMob = IsConfirmedMob,
            MapTier = MapTier,
            FirstSeenUtc = FirstSeenUtc,
            FirstDamageTimeUtc = FirstDamageTimeUtc,
            LastDamageTimeUtc = LastDamageTimeUtc,
            MaxHealth = MaxHealth,
            Damage = Damage,
            Version = Version
        };

        foreach (var (guid, stats) in _players)
        {
            clone._players[guid] = stats.Clone();
        }

        return clone;
    }

    public CurrentMobDamageMeterFragmentDto ToFragmentDto(
        List<CurrentMobDamageMeterPlayerIdentityDto> playerDirectory,
        Func<int, string?>? resolveItemUniqueName = null)
    {
        ArgumentNullException.ThrowIfNull(playerDirectory);
        var playerIndexMap = new Dictionary<Guid, int>();
        for (var i = 0; i < playerDirectory.Count; i++)
        {
            if (playerDirectory[i].CauserGuid != Guid.Empty)
            {
                playerIndexMap.TryAdd(playerDirectory[i].CauserGuid, i + 1);
            }
        }

        var players = new List<CurrentMobDamageMeterPlayerDto>(_players.Count);
        foreach (var player in _players.Values.OrderByDescending(x => x.Damage))
        {
            if (!playerIndexMap.TryGetValue(player.PlayerGuid, out var playerId))
            {
                playerDirectory.Add(new CurrentMobDamageMeterPlayerIdentityDto
                {
                    CauserGuid = player.PlayerGuid,
                    Name = player.PlayerName
                });
                playerId = playerDirectory.Count;
                playerIndexMap[player.PlayerGuid] = playerId;
            }

            var mainHandUniqueName = player.LastContributionWeaponItemIndex > 0
                ? resolveItemUniqueName?.Invoke(
                      player.LastContributionWeaponItemIndex)
                  ?? string.Empty
                : string.Empty;
            var spells = player.DamageBySpell
                .OrderByDescending(x => x.Value)
                .Select(kvp => new CurrentMobDamageMeterSpellDto
                {
                    SpellIndex = kvp.Key,
                    DamageHealValue = kvp.Value,
                    Ticks = player.HitCountBySpell.GetValueOrDefault(kvp.Key)
                })
                .ToList();

            players.Add(new CurrentMobDamageMeterPlayerDto
            {
                PlayerId = playerId,
                CombatTime = player.CombatTime,
                Damage = player.Damage,
                CauserMainHandItemUniqueName = mainHandUniqueName,
                Spells = spells
            });
        }

        return new CurrentMobDamageMeterFragmentDto
        {
            MobInstanceId = MobInstanceId,
            MobObjectId = MobObjectId,
            UniqueName = UniqueName,
            MapName = ClusterName,
            Damage = Damage,
            FirstAttackTime = FirstDamageTimeUtc,
            CombatTime = CombatTime,
            ContentType = ContentType,
            MapTier = MapTier,
            Players = players
        };
    }
}
