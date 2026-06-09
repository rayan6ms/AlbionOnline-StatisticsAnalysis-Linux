namespace StatisticsAnalysisTool.ApplicationCore.Party;

public static class CurrentPartyItemPowerRules
{
    public static int GetBasicItemPower(CurrentPartyItemSlot? item)
    {
        if (item is null)
        {
            return 0;
        }

        var itemPower = item.Tier switch
        {
            1 => 100,
            2 => 300,
            3 => 500,
            4 => 700,
            5 => 800,
            6 => 900,
            7 => 1000,
            8 => 1100,
            _ => 0
        };

        itemPower += item.Level switch
        {
            1 => 100,
            2 => 200,
            3 => 300,
            4 => 400,
            _ => 0
        };

        itemPower += item.ArtefactType switch
        {
            CurrentPartyArtefactType.Rune => 25,
            CurrentPartyArtefactType.Soul => 50,
            CurrentPartyArtefactType.Relic => 75,
            CurrentPartyArtefactType.Avalonian => 100,
            _ => 0
        };

        return itemPower;
    }

    public static double GetAverageBasicItemPower(CurrentPartyEquipment? equipment)
    {
        if (equipment is null)
        {
            return 0;
        }

        var slots = new[]
        {
            equipment.MainHand,
            equipment.OffHand,
            equipment.Head,
            equipment.Chest,
            equipment.Shoes,
            equipment.Cape
        };

        var totalValue = 0;
        foreach (var slot in slots)
        {
            totalValue += GetBasicItemPower(slot);
        }

        var itemCount = slots.Length;
        var weapon = slots.FirstOrDefault(x => x is { IsWeapon: true });
        if (weapon is { IsTwoHanded: true })
        {
            totalValue += GetBasicItemPower(weapon);
            itemCount++;
        }

        return (double)totalValue / itemCount;
    }

    public static CurrentPartyBuilderItemPowerCondition EvaluateCondition(
        double itemPower,
        double minimal,
        double maximum)
    {
        if (itemPower < minimal)
        {
            return CurrentPartyBuilderItemPowerCondition.UnderMinimal;
        }

        if (itemPower > maximum)
        {
            return CurrentPartyBuilderItemPowerCondition.AboveMaximum;
        }

        if (itemPower >= minimal && itemPower <= maximum)
        {
            return CurrentPartyBuilderItemPowerCondition.Normal;
        }

        return CurrentPartyBuilderItemPowerCondition.Unknown;
    }
}

public sealed class CurrentPartyService
{
    private sealed class TrackedMember
    {
        public Guid Guid { get; init; }
        public string Username { get; set; } = string.Empty;
        public bool IsLocalPlayer { get; set; }
        public bool IsPlayerInspected { get; set; }
        public bool IsDeathAlertActive { get; set; }
        public double AverageItemPower { get; set; }
        public double AverageBasicItemPower { get; set; }
        public CurrentPartyEquipment Equipment { get; set; } = new();
        public DateTime LastUpdateUtc { get; set; }
    }

    private readonly object _sync = new();
    private readonly List<TrackedMember> _members = [];
    private CurrentPartyBuilderThresholds _thresholds = new();

    public CurrentPartySnapshot SetThresholds(CurrentPartyBuilderThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        lock (_sync)
        {
            _thresholds = thresholds;
            return CreateSnapshotLocked();
        }
    }

    public CurrentPartySnapshot SyncParty(
        IEnumerable<CurrentPartyMemberInput>? currentParty,
        Guid? localPlayerGuid,
        DateTime? observedUtc = null)
    {
        var now = observedUtc ?? DateTime.UtcNow;
        var list = (currentParty ?? []).Where(x => x is not null).ToList();

        lock (_sync)
        {
            foreach (var input in list)
            {
                var equipment = input.Equipment ?? new CurrentPartyEquipment();
                var existing = _members.FirstOrDefault(x => x.Guid == input.UserGuid);
                if (existing is not null)
                {
                    existing.Username = input.Username ?? string.Empty;
                    existing.IsLocalPlayer = localPlayerGuid.HasValue && localPlayerGuid.Value == input.UserGuid;
                    if (existing.IsLocalPlayer)
                    {
                        existing.IsPlayerInspected = true;
                    }

                    existing.AverageItemPower = input.ItemPower;
                    existing.Equipment = equipment;
                    existing.AverageBasicItemPower =
                        CurrentPartyItemPowerRules.GetAverageBasicItemPower(equipment);
                    existing.LastUpdateUtc = now;
                }
                else
                {
                    var isLocal = localPlayerGuid.HasValue && localPlayerGuid.Value == input.UserGuid;
                    _members.Add(new TrackedMember
                    {
                        Guid = input.UserGuid,
                        Username = input.Username ?? string.Empty,
                        IsLocalPlayer = isLocal,
                        IsPlayerInspected = isLocal,
                        AverageItemPower = input.ItemPower,
                        Equipment = equipment,
                        AverageBasicItemPower =
                            CurrentPartyItemPowerRules.GetAverageBasicItemPower(equipment),
                        LastUpdateUtc = now
                    });
                }
            }

            var currentGuids = list.Select(x => x.UserGuid).ToHashSet();
            _members.RemoveAll(x => !currentGuids.Contains(x.Guid));

            return CreateSnapshotLocked();
        }
    }

    public CurrentPartySnapshot UpdateInspectedPlayer(
        Guid playerGuid,
        CurrentPartyEquipment equipment,
        double itemPower,
        DateTime? observedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(equipment);
        var now = observedUtc ?? DateTime.UtcNow;

        lock (_sync)
        {
            var member = _members.FirstOrDefault(x => x.Guid == playerGuid);
            if (member is not null)
            {
                member.AverageItemPower = itemPower;
                member.Equipment = equipment;
                member.AverageBasicItemPower =
                    CurrentPartyItemPowerRules.GetAverageBasicItemPower(equipment);
                member.IsPlayerInspected = true;
                member.LastUpdateUtc = now;
            }

            return CreateSnapshotLocked();
        }
    }

    public CurrentPartySnapshot ResetInspectedPlayers()
    {
        lock (_sync)
        {
            foreach (var member in _members)
            {
                member.IsPlayerInspected = member.IsLocalPlayer;
            }

            return CreateSnapshotLocked();
        }
    }

    public bool SetDeathAlertActive(Guid playerGuid, bool isActive)
    {
        lock (_sync)
        {
            var member = _members.FirstOrDefault(x => x.Guid == playerGuid);
            if (member is null)
            {
                return false;
            }

            member.IsDeathAlertActive = isActive;
            return true;
        }
    }

    public bool ShouldTriggerDeathAlert(string? diedPlayerName)
    {
        if (string.IsNullOrEmpty(diedPlayerName))
        {
            return false;
        }

        lock (_sync)
        {
            return _members.Any(x =>
                x.IsDeathAlertActive
                && string.Equals(x.Username, diedPlayerName, StringComparison.Ordinal));
        }
    }

    public CurrentPartySnapshot CreateSnapshot()
    {
        lock (_sync)
        {
            return CreateSnapshotLocked();
        }
    }

    private CurrentPartySnapshot CreateSnapshotLocked()
    {
        var ordered = _members
            .OrderBy(x => x.Username, StringComparer.Ordinal)
            .Select(m => new CurrentPartyMemberState(
                Guid: m.Guid,
                Username: m.Username,
                IsLocalPlayer: m.IsLocalPlayer,
                IsPlayerInspected: m.IsLocalPlayer || m.IsPlayerInspected,
                IsDeathAlertActive: m.IsDeathAlertActive,
                AverageItemPower: m.AverageItemPower,
                IsItemPowerAvailable: m.AverageItemPower > 0,
                AverageBasicItemPower: m.AverageBasicItemPower,
                IsBasicItemPowerAvailable: m.AverageBasicItemPower > 0,
                ItemPowerCondition: CurrentPartyItemPowerRules.EvaluateCondition(
                    m.AverageItemPower,
                    _thresholds.MinimalItemPower,
                    _thresholds.MaximumItemPower),
                BasicItemPowerCondition: CurrentPartyItemPowerRules.EvaluateCondition(
                    m.AverageBasicItemPower,
                    _thresholds.MinimalBasicItemPower,
                    _thresholds.MaximumBasicItemPower),
                Equipment: m.Equipment,
                LastUpdateUtc: m.LastUpdateUtc))
            .ToArray();

        var nonLocalMembers = ordered.Where(x => !x.IsLocalPlayer).ToList();
        var ipSum = nonLocalMembers.Sum(x => x.AverageItemPower);
        var averagePartyIp = ipSum > 0 && nonLocalMembers.Count > 0
            ? ipSum / nonLocalMembers.Count
            : 0d;

        var basicIpSum = ordered.Sum(x => x.AverageBasicItemPower);
        var averagePartyBasicIp = basicIpSum > 0 && ordered.Length > 0
            ? basicIpSum / ordered.Length
            : 0d;

        return new CurrentPartySnapshot(
            Members: ordered,
            AveragePartyIp: averagePartyIp,
            AveragePartyBasicIp: averagePartyBasicIp,
            Thresholds: _thresholds);
    }
}
