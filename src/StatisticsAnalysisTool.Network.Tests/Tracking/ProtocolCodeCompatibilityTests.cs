using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public class ProtocolCodeCompatibilityTests
{
    [Test]
    public void EventCodes_MatchCurrentUpstreamWireValueSentinels()
    {
        ((short) EventCodes.Move).Should().Be(3);
        ((short) EventCodes.Leave).Should().Be(1);
        ((short) EventCodes.NewCharacter).Should().Be(29);
        ((short) EventCodes.CharacterEquipmentChanged).Should().Be(90);
        ((short) EventCodes.ActiveSpellEffectsUpdate).Should().Be(11);
        ((short) EventCodes.PartyJoined).Should().Be(230);
        ((short) EventCodes.PartyDisbanded).Should().Be(231);
        ((short) EventCodes.PartyPlayerJoined).Should().Be(232);
        ((short) EventCodes.PartyPlayerLeft).Should().Be(234);
        ((short) EventCodes.HealthUpdate).Should().Be(6);
        ((short) EventCodes.HealthUpdates).Should().Be(7);
        ((short) EventCodes.InCombatStateUpdate).Should().Be(277);
        ((short) EventCodes.HarvestStart).Should().Be(59);
        ((short) EventCodes.UpdateFame).Should().Be(82);
        ((short) EventCodes.InventoryDeleteItem).Should().Be(27);
        ((short) EventCodes.NewEquipmentItem).Should().Be(30);
        ((short) EventCodes.ActionOnBuildingFinished).Should().Be(66);
        ((short) EventCodes.ItemRerollQualityFinished).Should().Be(67);
        ((short) EventCodes.UpdateReSpecPoints).Should().Be(84);
        ((short) EventCodes.RerollItemTraitValueFinished).Should().Be(552);
        ((short) EventCodes.NewMob).Should().Be(123);
        ((short) EventCodes.DebugVariablesInfo).Should().Be(124);
        ((short) EventCodes.NewRandomDungeonExit).Should().Be(324);
        ((short) EventCodes.NewLootChest).Should().Be(392);
        ((short) EventCodes.NewShrine).Should().Be(396);
        ((short) EventCodes.NewHellDungeonRoomShrineObject).Should().Be(643);
        ((short) EventCodes.KilledPlayer).Should().Be(163);
        ((short) EventCodes.Died).Should().Be(164);
        ((short) EventCodes.KnockedDown).Should().Be(165);
        ((short) EventCodes.PartyReadyCheckUpdate).Should().Be(245);
        ((short) EventCodes.SetPartyNavigation).Should().Be(247);
        ((short) EventCodes.EndPartyNavigation).Should().Be(248);
        ((short) EventCodes.SpellCooldownUpdate).Should().Be(249);
        ((short) EventCodes.AceTokenEvent).Should().Be(473);
        ((short) EventCodes.NewDynamicTileComposition).Should().Be(570);
        ((short) EventCodes.DestroyDynamicTileComposition).Should().Be(571);
        ((short) EventCodes.DragonIncursionClusterState).Should().Be(687);
        ((short) EventCodes.NotifyPlatformAccountConfirmed).Should().Be(688);
        ((short) EventCodes.NewDragonAreaEntrance).Should().Be(694);
        ((short) EventCodes.FixedRotationForcedMovementPositionUpdate).Should().Be(710);
        ((short) EventCodes.InventoryFrozenSlotsUpdate).Should().Be(711);
    }

    [Test]
    public void OperationCodes_MatchCurrentUpstreamWireValueSentinels()
    {
        ((short) OperationCodes.Join).Should().Be(2);
        ((short) OperationCodes.GetCharacterEquipment).Should().Be(143);
        ((short) OperationCodes.ChangeCluster).Should().Be(41);
        ((short) OperationCodes.ExitEnterStart).Should().Be(237);
        ((short) OperationCodes.Move).Should().Be(22);
        ((short) OperationCodes.HarvestStart).Should().Be(52);
        ((short) OperationCodes.RegisterToObject).Should().Be(45);
        ((short) OperationCodes.UnRegisterFromObject).Should().Be(46);
        ((short) OperationCodes.ActionOnBuildingStart).Should().Be(55);
        ((short) OperationCodes.LogoutStart).Should().Be(128);
        ((short) OperationCodes.LogoutCancel).Should().Be(129);
        ((short) OperationCodes.FishingStart).Should().Be(316);
        ((short) OperationCodes.FishingCatch).Should().Be(319);
        ((short) OperationCodes.FishingFinish).Should().Be(322);
        ((short) OperationCodes.FishingCancel).Should().Be(323);
        ((short) OperationCodes.PartyInvitePlayer).Should().Be(225);
        ((short) OperationCodes.AceMessage).Should().Be(377);
        ((short) OperationCodes.GetPlatformIds).Should().Be(534);
        ((short) OperationCodes.RetrieveCarriableObjectCancel).Should().Be(544);
        ((short) OperationCodes.ForfeitCustomMatch).Should().Be(545);
        ((short) OperationCodes.GetPartyMemberCluster).Should().Be(546);
        ((short) OperationCodes.SetPartyNavigation).Should().Be(547);
        ((short) OperationCodes.EndPartyNavigation).Should().Be(548);
        ((short) OperationCodes.UseDragonAreaEntrance).Should().Be(549);
        ((short) OperationCodes.GetSurveyLogs).Should().Be(553);
        ((short) OperationCodes.ClientFrametimeSpike).Should().Be(554);
        ((short) OperationCodes.RequestDebugMobInfo).Should().Be(555);
    }
}
