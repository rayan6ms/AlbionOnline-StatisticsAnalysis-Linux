using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DamageMeterYourStatsTopEntry(
    int Rank,
    string Name,
    long Value)
{
    public long ObjectId { get; init; }
    public int SpellIndex { get; init; }
    public TrackingCombatParticipantType ParticipantType { get; init; }
    public int MobIndex { get; init; }
}

public sealed record DamageMeterYourStatsSnapshot(
    bool HasData,
    long TotalDamage,
    double TotalDps,
    double PeakDpsThreeSeconds,
    double PeakDpsFiveSeconds,
    double PeakDpsTenSeconds,
    long BiggestHit,
    long PveDamage,
    long PvpDamage,
    long TotalHealing,
    long EffectiveHealing,
    double OverhealPercent,
    IReadOnlyList<DamageMeterYourStatsTopEntry> TopHealingTargets,
    long DamageTaken,
    double Dtps,
    IReadOnlyList<DamageMeterYourStatsTopEntry> TopDamageTakenBySpell,
    TimeSpan CombatTime,
    int FightCount,
    TimeSpan AverageFightDuration)
{
    public static DamageMeterYourStatsSnapshot Empty { get; } =
        new(
            false,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            [],
            0,
            0,
            [],
            TimeSpan.Zero,
            0,
            TimeSpan.Zero);
}

public sealed class DamageMeterMetadataResolver
{
    private MetadataState _state;

    public DamageMeterMetadataResolver(
        MobCatalog? mobCatalog = null,
        SpellCatalog? spellCatalog = null,
        Func<string, string>? translate = null,
        ItemCatalog? itemCatalog = null,
        Func<string, string>? mobTranslate = null)
    {
        _state = CreateState(
            mobCatalog,
            spellCatalog,
            translate,
            itemCatalog,
            mobTranslate);
    }

    public void Update(
        MobCatalog? mobCatalog,
        SpellCatalog? spellCatalog,
        Func<string, string>? translate,
        ItemCatalog? itemCatalog,
        Func<string, string>? mobTranslate = null)
    {
        Volatile.Write(
            ref _state,
            CreateState(
                mobCatalog,
                spellCatalog,
                translate,
                itemCatalog,
                mobTranslate));
    }

    public string ResolveParticipant(TrackingCombatParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        var state = Volatile.Read(ref _state);
        if (participant.Type == TrackingCombatParticipantType.Player
            && !string.IsNullOrWhiteSpace(participant.Name))
        {
            return participant.Name;
        }

        if (participant.Type == TrackingCombatParticipantType.Mob)
        {
            var mob = state.MobCatalog.GetByInGameIndexOrDefault(
                participant.MobIndex);
            var localized = state.MobCatalog.ResolveLocalizedName(
                mob,
                state.MobTranslate);
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }
        }

        return !string.IsNullOrWhiteSpace(participant.Name)
            ? participant.Name
            : participant.ObjectId.ToString(CultureInfo.CurrentCulture);
    }

    public string ResolveSpell(int spellIndex)
    {
        var state = Volatile.Read(ref _state);
        if (spellIndex <= 0)
        {
            return state.Translate("AUTO_ATTACK");
        }

        var spell = state.SpellCatalog.GetByIndexOrDefault(spellIndex);
        if (spell is not null)
        {
            var localized = state.SpellCatalog.ResolveLocalizedName(
                spell.UniqueName,
                state.Translate);
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            "Spell {0}",
            spellIndex);
    }

    public SpellCatalogEntry? GetSpell(int spellIndex)
    {
        var state = Volatile.Read(ref _state);
        return spellIndex > 0
            ? state.SpellCatalog.GetByIndexOrDefault(spellIndex)
            : null;
    }

    public ItemCatalogEntry? GetItem(int itemIndex)
    {
        var state = Volatile.Read(ref _state);
        return state.ItemCatalog.TryGet(itemIndex, out var item)
            ? item
            : null;
    }

    public int ResolveSpellItemIndex(
        int spellIndex,
        TrackingCombatEquipment? equipment)
    {
        if (equipment is null)
        {
            return 0;
        }

        var uniqueName = GetSpell(spellIndex)?.UniqueName ?? string.Empty;
        var slotSpell = (equipment.ActiveSpells ?? [])
            .LastOrDefault(x =>
                x.SpellIndex == spellIndex
                || (!string.IsNullOrEmpty(uniqueName)
                    && !string.IsNullOrEmpty(
                        GetSpell(x.SpellIndex)?.UniqueName)
                    && uniqueName.StartsWith(
                        GetSpell(x.SpellIndex)!.UniqueName,
                        StringComparison.OrdinalIgnoreCase)));
        if (slotSpell is not null)
        {
            var itemIndex = slotSpell.ItemIndex > 0
                ? slotSpell.ItemIndex
                : GetItemIndex(equipment, slotSpell.Slot);
            return slotSpell.Slot == TrackingCombatEquipmentSlot.Potion
                ? GetBasePotionItemIndex(itemIndex)
                : itemIndex;
        }

        var inferredSlot = InferSlot(uniqueName);
        var inferredItemIndex = inferredSlot
            == TrackingCombatEquipmentSlot.Unknown
            ? equipment.MainHand
            : GetItemIndex(equipment, inferredSlot);
        return inferredSlot == TrackingCombatEquipmentSlot.Potion
            ? GetBasePotionItemIndex(inferredItemIndex)
            : inferredItemIndex;
    }

    public string ResolveUnknown()
    {
        return Volatile.Read(ref _state).Translate("UNKNOWN");
    }

    private int GetBasePotionItemIndex(int itemIndex)
    {
        var state = Volatile.Read(ref _state);
        if (itemIndex <= 0
            || !state.ItemCatalog.TryGet(itemIndex, out var item)
            || item is null
            || item.EnchantmentLevel == 0
            || !string.Equals(
                item.SlotType,
                "potion",
                StringComparison.OrdinalIgnoreCase))
        {
            return itemIndex;
        }

        var separator = item.UniqueName.IndexOf('@');
        var baseName = separator >= 0
            ? item.UniqueName[..separator]
            : item.UniqueName;
        return state.ItemCatalog.TryGet(baseName, out var baseItem)
               && baseItem is not null
            ? baseItem.Index
            : itemIndex;
    }

    private static MetadataState CreateState(
        MobCatalog? mobCatalog,
        SpellCatalog? spellCatalog,
        Func<string, string>? translate,
        ItemCatalog? itemCatalog,
        Func<string, string>? mobTranslate)
    {
        var translation = translate ?? (key => key);
        return new MetadataState(
            mobCatalog ?? MobCatalog.Empty,
            spellCatalog ?? SpellCatalog.Empty,
            translation,
            itemCatalog ?? ItemCatalog.Empty,
            mobTranslate ?? translation);
    }

    private static TrackingCombatEquipmentSlot InferSlot(
        string uniqueName)
    {
        if (uniqueName.StartsWith("PASSIVECAPE_",
                StringComparison.OrdinalIgnoreCase)
            || uniqueName.StartsWith("PASSIVE_CAPE_",
                StringComparison.OrdinalIgnoreCase)
            || uniqueName.StartsWith("CAPE_",
                StringComparison.OrdinalIgnoreCase))
        {
            return TrackingCombatEquipmentSlot.Cape;
        }

        if (uniqueName.StartsWith(
                "POTION_",
                StringComparison.OrdinalIgnoreCase))
        {
            return TrackingCombatEquipmentSlot.Potion;
        }

        return uniqueName.StartsWith(
            "FOOD_",
            StringComparison.OrdinalIgnoreCase)
            ? TrackingCombatEquipmentSlot.Food
            : TrackingCombatEquipmentSlot.Unknown;
    }

    private static int GetItemIndex(
        TrackingCombatEquipment equipment,
        TrackingCombatEquipmentSlot slot)
    {
        return slot switch
        {
            TrackingCombatEquipmentSlot.MainHand => equipment.MainHand,
            TrackingCombatEquipmentSlot.OffHand => equipment.OffHand,
            TrackingCombatEquipmentSlot.Head => equipment.Head,
            TrackingCombatEquipmentSlot.Armor => equipment.Armor,
            TrackingCombatEquipmentSlot.Shoes => equipment.Shoes,
            TrackingCombatEquipmentSlot.Bag => equipment.Bag,
            TrackingCombatEquipmentSlot.Cape => equipment.Cape,
            TrackingCombatEquipmentSlot.Mount => equipment.Mount,
            TrackingCombatEquipmentSlot.Potion => equipment.Potion,
            TrackingCombatEquipmentSlot.Food => equipment.Food,
            _ => equipment.MainHand
        };
    }

    private sealed record MetadataState(
        MobCatalog MobCatalog,
        SpellCatalog SpellCatalog,
        Func<string, string> Translate,
        ItemCatalog ItemCatalog,
        Func<string, string> MobTranslate);
}
