namespace StatisticsAnalysisTool.ApplicationCore.Party;

public enum CurrentPartyBuilderItemPowerCondition
{
    Unknown = 0,
    AboveMaximum = 1,
    Normal = 2,
    UnderMinimal = 3
}

public enum CurrentPartyArtefactType
{
    None = 0,
    Rune = 1,
    Soul = 2,
    Relic = 3,
    Avalonian = 4
}

public sealed record CurrentPartyItemSlot(
    int ItemIndex,
    string UniqueName,
    int Tier,
    int Level,
    CurrentPartyArtefactType ArtefactType = CurrentPartyArtefactType.None,
    bool IsWeapon = false,
    bool IsTwoHanded = false);

public sealed record CurrentPartyEquipment(
    CurrentPartyItemSlot? MainHand = null,
    CurrentPartyItemSlot? OffHand = null,
    CurrentPartyItemSlot? Head = null,
    CurrentPartyItemSlot? Chest = null,
    CurrentPartyItemSlot? Shoes = null,
    CurrentPartyItemSlot? Bag = null,
    CurrentPartyItemSlot? Cape = null,
    CurrentPartyItemSlot? Mount = null,
    CurrentPartyItemSlot? Potion = null,
    CurrentPartyItemSlot? BuffFood = null,
    IReadOnlyList<int>? MainHandSpells = null,
    IReadOnlyList<int>? OffHandSpells = null,
    IReadOnlyList<int>? HeadSpells = null,
    IReadOnlyList<int>? ChestSpells = null,
    IReadOnlyList<int>? ShoesSpells = null,
    IReadOnlyList<int>? MountSpells = null,
    IReadOnlyList<int>? PotionSpells = null,
    IReadOnlyList<int>? FoodSpells = null);

public sealed record CurrentPartyMemberInput(
    Guid UserGuid,
    string Username,
    double ItemPower,
    CurrentPartyEquipment? Equipment = null);

public sealed record CurrentPartyBuilderThresholds(
    double MinimalBasicItemPower = 0,
    double MaximumBasicItemPower = 0,
    double MinimalItemPower = 0,
    double MaximumItemPower = 0);

public sealed record CurrentPartyMemberState(
    Guid Guid,
    string Username,
    bool IsLocalPlayer,
    bool IsPlayerInspected,
    bool IsDeathAlertActive,
    double AverageItemPower,
    bool IsItemPowerAvailable,
    double AverageBasicItemPower,
    bool IsBasicItemPowerAvailable,
    CurrentPartyBuilderItemPowerCondition ItemPowerCondition,
    CurrentPartyBuilderItemPowerCondition BasicItemPowerCondition,
    CurrentPartyEquipment Equipment,
    DateTime LastUpdateUtc);

public sealed record CurrentPartySnapshot(
    IReadOnlyList<CurrentPartyMemberState> Members,
    double AveragePartyIp,
    double AveragePartyBasicIp,
    CurrentPartyBuilderThresholds Thresholds);
