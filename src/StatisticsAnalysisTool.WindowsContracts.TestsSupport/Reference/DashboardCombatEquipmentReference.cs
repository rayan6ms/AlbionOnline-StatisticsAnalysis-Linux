// Frozen upstream v10.0.3 equipment snapshot bodies; item/image getters are outside this host.
using StatisticsAnalysisTool.Models;
namespace StatisticsAnalysisTool.Models.NetworkModel;
public sealed partial class CharacterEquipment
{
    public bool HasEquippedItems()
    {
        return GetEquippedItemIndexes().Count > 0;
    }

    public IReadOnlyList<int> GetEquippedItemIndexes()
    {
        return new[]
            {
                MainHand,
                OffHand,
                Head,
                Chest,
                Shoes,
                Bag,
                Cape,
                Mount,
                Potion,
                BuffFood
            }
            .Where(itemIndex => itemIndex > 0)
            .ToArray();
    }

    public CharacterEquipment CreateSnapshot()
    {
        return new CharacterEquipment
        {
            MainHand = MainHand,
            OffHand = OffHand,
            Head = Head,
            Chest = Chest,
            Shoes = Shoes,
            Bag = Bag,
            Cape = Cape,
            Mount = Mount,
            Potion = Potion,
            BuffFood = BuffFood,
            ActiveSpells = ActiveSpells?.Select(spell => new SlotSpell
            {
                SlotType = spell.SlotType,
                Value = spell.Value,
                ItemIndex = spell.ItemIndex
            }).ToList() ?? []
        };
    }
}
