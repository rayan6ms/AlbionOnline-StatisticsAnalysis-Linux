using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.ItemsJsonModel;

namespace StatisticsAnalysisTool.Common;

public static class BlackMarketItemEligibility
{
    public static bool IsEligible(Item item)
    {
        return item?.FullItemInformation switch
        {
            Weapon weapon => CurrentBlackMarketEligibility.IsEligible(new(CurrentBlackMarketItemKind.Weapon,
                weapon.SlotTypeEnum == SlotType.MainHand, false, weapon.CanHarvest != null)),
            TransformationWeapon transformationWeapon => CurrentBlackMarketEligibility.IsEligible(new(CurrentBlackMarketItemKind.TransformationWeapon,
                transformationWeapon.SlotTypeEnum == SlotType.MainHand, false, false)),
            EquipmentItem equipmentItem => CurrentBlackMarketEligibility.IsEligible(new(CurrentBlackMarketItemKind.Equipment, false,
                equipmentItem.SlotTypeEnum is SlotType.OffHand
                or SlotType.Armor
                or SlotType.Head
                or SlotType.Shoes
                or SlotType.Cape
                or SlotType.Bag, false)),
            _ => false
        };
    }
}
