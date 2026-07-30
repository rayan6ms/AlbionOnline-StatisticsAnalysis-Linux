using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Party;
using WpfParty = StatisticsAnalysisTool.Party;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentPartyV10FoundationTests
{
    [Test]
    public void ItemPowerConditionEnum_MatchesWpfContract()
    {
        ((int)CurrentPartyBuilderItemPowerCondition.Unknown)
            .Should().Be((int)WpfParty.PartyBuilderItemPowerCondition.Unknown);
        ((int)CurrentPartyBuilderItemPowerCondition.AboveMaximum)
            .Should().Be((int)WpfParty.PartyBuilderItemPowerCondition.AboveMaximum);
        ((int)CurrentPartyBuilderItemPowerCondition.Normal)
            .Should().Be((int)WpfParty.PartyBuilderItemPowerCondition.Normal);
        ((int)CurrentPartyBuilderItemPowerCondition.UnderMinimal)
            .Should().Be((int)WpfParty.PartyBuilderItemPowerCondition.UnderMinimal);
    }

    [Test]
    public void ItemPowerRules_ComputeBasicItemPower_TwoHandedAverage_AndConditions()
    {
        // T8 (1100) + .2 (200) + Avalonian (100) = 1400
        var avaWeapon = new CurrentPartyItemSlot(
            1, "T8_2H_AXE_AVALON@2", Tier: 8, Level: 2,
            CurrentPartyArtefactType.Avalonian, IsWeapon: true, IsTwoHanded: true);
        CurrentPartyItemPowerRules.GetBasicItemPower(avaWeapon).Should().Be(1400);

        // T6 (900) + .1 (100) + Relic (75) = 1075
        var relicHead = new CurrentPartyItemSlot(
            2, "T6_HEAD_PLATE_KEEPER@1", Tier: 6, Level: 1,
            CurrentPartyArtefactType.Relic);
        CurrentPartyItemPowerRules.GetBasicItemPower(relicHead).Should().Be(1075);

        // Two-handed weapon: total = 1400 + 1075 + 1400 (2H bonus) = 3875, divided by 7
        var twoHandedAvg = CurrentPartyItemPowerRules.GetAverageBasicItemPower(
            new CurrentPartyEquipment(MainHand: avaWeapon, Head: relicHead));
        twoHandedAvg.Should().BeApproximately(3875d / 7d, 0.0001);

        // One-handed weapon: total = 1100 + 900 = 2000, divided by 6
        var oneHandedAvg = CurrentPartyItemPowerRules.GetAverageBasicItemPower(
            new CurrentPartyEquipment(
                MainHand: new CurrentPartyItemSlot(3, "T8_MAIN_SWORD", 8, 0, IsWeapon: true, IsTwoHanded: false),
                OffHand: new CurrentPartyItemSlot(4, "T6_OFF_SHIELD", 6, 0)));
        oneHandedAvg.Should().BeApproximately(2000d / 6d, 0.0001);

        CurrentPartyItemPowerRules.EvaluateCondition(900, 1000, 1400)
            .Should().Be(CurrentPartyBuilderItemPowerCondition.UnderMinimal);
        CurrentPartyItemPowerRules.EvaluateCondition(1200, 1000, 1400)
            .Should().Be(CurrentPartyBuilderItemPowerCondition.Normal);
        CurrentPartyItemPowerRules.EvaluateCondition(1500, 1000, 1400)
            .Should().Be(CurrentPartyBuilderItemPowerCondition.AboveMaximum);
        CurrentPartyItemPowerRules.EvaluateCondition(double.NaN, 1000, 1400)
            .Should().Be(CurrentPartyBuilderItemPowerCondition.Unknown);
    }

    [Test]
    public void PartyService_SyncsMembers_ComputesAveragesAndConditions_HandlesInspectionAndDeathAlerts()
    {
        var service = new CurrentPartyService();
        var localGuid = Guid.NewGuid();
        var allyGuid = Guid.NewGuid();
        var tankGuid = Guid.NewGuid();
        var now = new DateTime(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);

        service.SetThresholds(new CurrentPartyBuilderThresholds(
            MinimalBasicItemPower: 900,
            MaximumBasicItemPower: 1200,
            MinimalItemPower: 1100,
            MaximumItemPower: 1400));

        var t8FullSet = new CurrentPartyEquipment(
            MainHand: new CurrentPartyItemSlot(1, "T8_MAIN_AXE", 8, 0, IsWeapon: true, IsTwoHanded: false),
            OffHand: new CurrentPartyItemSlot(2, "T8_OFF_TORCH", 8, 0),
            Head: new CurrentPartyItemSlot(3, "T8_HEAD", 8, 0),
            Chest: new CurrentPartyItemSlot(4, "T8_ARMOR", 8, 0),
            Shoes: new CurrentPartyItemSlot(5, "T8_SHOES", 8, 0),
            Cape: new CurrentPartyItemSlot(6, "T8_CAPE", 8, 0)); // BIP = 1100

        var snapshot = service.SyncParty(
            [
                new CurrentPartyMemberInput(tankGuid, "ZedTank", ItemPower: 1500, Equipment: t8FullSet),
                new CurrentPartyMemberInput(localGuid, "LocalHero", ItemPower: 900, Equipment: t8FullSet),
                new CurrentPartyMemberInput(allyGuid, "AliceHealer", ItemPower: 1300, Equipment: t8FullSet)
            ],
            localPlayerGuid: localGuid,
            observedUtc: now);

        // Ordinal username ordering: AliceHealer, LocalHero, ZedTank
        snapshot.Members.Select(x => x.Username)
            .Should().Equal("AliceHealer", "LocalHero", "ZedTank");

        // LocalHero is always inspected; others start uninspected
        snapshot.Members[0].IsPlayerInspected.Should().BeFalse();
        snapshot.Members[1].IsPlayerInspected.Should().BeTrue();
        snapshot.Members[2].IsPlayerInspected.Should().BeFalse();

        // AveragePartyIp averages non-local players only: (1300 + 1500) / 2 = 1400
        snapshot.AveragePartyIp.Should().Be(1400);
        // AveragePartyBasicIp averages all players: 1100
        snapshot.AveragePartyBasicIp.Should().Be(1100);

        snapshot.Members[0].ItemPowerCondition.Should().Be(CurrentPartyBuilderItemPowerCondition.Normal);
        snapshot.Members[1].ItemPowerCondition.Should().Be(CurrentPartyBuilderItemPowerCondition.UnderMinimal);
        snapshot.Members[2].ItemPowerCondition.Should().Be(CurrentPartyBuilderItemPowerCondition.AboveMaximum);

        // Inspect AliceHealer -> IsPlayerInspected becomes true
        var inspected = service.UpdateInspectedPlayer(allyGuid, t8FullSet, itemPower: 1350, now.AddSeconds(5));
        inspected.Members.Single(x => x.Guid == allyGuid).IsPlayerInspected.Should().BeTrue();
        inspected.AveragePartyIp.Should().Be(1425); // (1350 + 1500) / 2

        // Cluster change resets inspected flag for non-local players only
        var afterReset = service.ResetInspectedPlayers();
        afterReset.Members.Single(x => x.Guid == allyGuid).IsPlayerInspected.Should().BeFalse();
        afterReset.Members.Single(x => x.Guid == localGuid).IsPlayerInspected.Should().BeTrue();

        // Death alert triggers only for flagged members with exact ordinal match
        service.SetDeathAlertActive(allyGuid, true).Should().BeTrue();
        service.ShouldTriggerDeathAlert("AliceHealer").Should().BeTrue();
        service.ShouldTriggerDeathAlert("alicehealer").Should().BeFalse();
        service.ShouldTriggerDeathAlert("ZedTank").Should().BeFalse();

        // Syncing without ZedTank removes them
        var shrunk = service.SyncParty(
            [
                new CurrentPartyMemberInput(localGuid, "LocalHero", 900, t8FullSet),
                new CurrentPartyMemberInput(allyGuid, "AliceHealer", 1350, t8FullSet)
            ],
            localPlayerGuid: localGuid,
            observedUtc: now.AddSeconds(10));
        shrunk.Members.Should().HaveCount(2);
        shrunk.AveragePartyIp.Should().Be(1350);
    }
}
