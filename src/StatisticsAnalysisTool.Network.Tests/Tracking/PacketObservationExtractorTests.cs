using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public class PacketObservationExtractorTests
{
    [Test]
    public void Extract_ChangeClusterPreservesWindowsMistsMetadata()
    {
        var mapGuid = Guid.NewGuid();
        var packet = new ResponsePacket(
            (short) OperationCodes.ChangeCluster,
            new Dictionary<byte, object>
            {
                { 0, $"@MISTS@{mapGuid}" },
                { 1, "MISTS_T7_EPIC" },
                { 2, "Guild | Home" },
                { 3, new byte[] { 42, 3 } }
            });

        var result = PacketObservationExtractor.Extract(packet)
            .Should().ContainSingle().Which;

        result.Kind.Should().Be(TrackingObservationKind.Cluster);
        result.Name.Should().Be("cluster_response");
        result.Properties.Should().Contain(
            "map_index",
            $"@MISTS@{mapGuid}");
        result.Properties.Should().Contain(
            "world_map_data_type",
            "MISTS_T7_EPIC");
        result.Properties.Should().Contain(
            "instance_name",
            "Guild | Home");
        result.Properties.Should().Contain(
            "mists_rarity",
            TrackingMistsRarity.Epic);
    }

    [Test]
    public void Extract_ChangeClusterUsesUnknownForMissingMistsInformation()
    {
        var packet = new ResponsePacket(
            (short) OperationCodes.ChangeCluster,
            new Dictionary<byte, object>
            {
                { 0, "@MISTS@target" },
                { 1, "MISTS_UNKNOWN" },
                { 3, Array.Empty<byte>() }
            });

        PacketObservationExtractor.Extract(packet).Single()
            .Properties.Should().Contain(
                "mists_rarity",
                TrackingMistsRarity.Unknown);
    }

    [Test]
    public void Extract_WithFameEvent_ReturnsTotalFameObservation()
    {
        var packet = new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 100_000L },
            { 5, true },
            { 10, 25_000L }
        });

        var result = PacketObservationExtractor.Extract(packet);

        result.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new
            {
                Kind = TrackingObservationKind.Fame,
                Name = "fame_gained",
                Value = 17.5d
            });
    }

    [Test]
    public void Extract_WithEquipmentItemEvent_ReturnsInventoryObservation()
    {
        var packet = new EventPacket((short) EventCodes.NewEquipmentItem, new Dictionary<byte, object>
        {
            { 0, 123L },
            { 1, 456 },
            { 2, 3 },
            { 4, 1_500L }
        });

        var result = PacketObservationExtractor.Extract(packet);

        result.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new
            {
                Kind = TrackingObservationKind.Inventory,
                Name = "equipment_item_seen",
                Value = 3d
            });
    }

    [Test]
    public void Extract_WithProgressionEvents_ReturnsProgressionObservations()
    {
        var seasonPoints = new EventPacket((short) EventCodes.PersonalSeasonPointsGained, new Dictionary<byte, object>
        {
            { 0, 70_000L },
            { 1, 1_000_000L }
        });
        var infamy = new EventPacket((short) EventCodes.UpdateInfamy, new Dictionary<byte, object>
        {
            { 0, 123L },
            { 1, 42_000L }
        });

        var result = PacketObservationExtractor.Extract(seasonPoints)
            .Concat(PacketObservationExtractor.Extract(infamy));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "season_points_gained"
                                     && x.Value == 7d);
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "infamy_updated"
                                     && x.Value == 4.2d);
    }

    [Test]
    public void Extract_WithDashboardProgressionEvents_ReturnsPortableValues()
    {
        var reSpec = new EventPacket((short) EventCodes.UpdateReSpecPoints, new Dictionary<byte, object>
        {
            { 0, new long[] { 0, 1_000_000L } },
            { 2, 50_000L },
            { 3, 120_000L }
        });
        var mightAndFavor = new EventPacket((short) EventCodes.MightAndFavorReceivedEvent, new Dictionary<byte, object>
        {
            { 1, 70_000L },
            { 4, 30_000L }
        });

        var result = PacketObservationExtractor.Extract(reSpec)
            .Concat(PacketObservationExtractor.Extract(mightAndFavor));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "respec_gained"
                                     && x.Value == 5d);
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "respec_silver_paid"
                                     && x.Value == 12d);
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "might_gained"
                                     && x.Value == 7d);
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "favor_gained"
                                     && x.Value == 3d);
    }

    [Test]
    public void Extract_WithFactionEvents_ReturnsDashboardHistoryValues()
    {
        var factionStanding = new EventPacket(
            (short) EventCodes.UpdateFactionStanding,
            new Dictionary<byte, object>
            {
                { 0, 2 },
                { 1, 150_000L },
                { 2, 30_000L },
                { 3, 1_500_000L }
            });
        var factionCurrency = new EventPacket(
            (short) EventCodes.UpdateCurrency,
            new Dictionary<byte, object>
            {
                { 2, 2 },
                { 3, 70_000L },
                { 4, 20_000L },
                { 9, 900_000L }
            });

        var result = PacketObservationExtractor.Extract(factionStanding)
            .Concat(PacketObservationExtractor.Extract(factionCurrency))
            .ToArray();

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "faction_fame_gained"
                                     && x.Value == 15d);
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "faction_points_gained"
                                     && x.Value == 7d);
        result[0].Properties.Should().Contain("city_faction", 2);
        result[1].Properties.Should().Contain("total", 90d);
    }

    [Test]
    public void Extract_WithReSpecEventWithoutCurrentTotal_MatchesWindowsAndIgnoresIt()
    {
        var packet = new EventPacket((short) EventCodes.UpdateReSpecPoints, new Dictionary<byte, object>
        {
            { 2, 50_000L },
            { 3, 120_000L }
        });

        PacketObservationExtractor.Extract(packet).Should().BeEmpty();
    }

    [Test]
    public void Extract_WithSilverGrabbedLootEvent_ConvertsFixedPointAmount()
    {
        var packet = new EventPacket((short) EventCodes.OtherGrabbedLoot, new Dictionary<byte, object>
        {
            { 0, 6436L },
            { 2, "Looter" },
            { 3, true },
            { 5, 1_550_115L }
        });

        var result = PacketObservationExtractor.Extract(packet);

        result.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new
            {
                Kind = TrackingObservationKind.Loot,
                Name = "silver_looted",
                Value = 155.0115d
            });
    }

    [Test]
    public void Extract_WithMovementRequest_ReturnsMovementObservation()
    {
        var packet = new RequestPacket((short) OperationCodes.Move, []);

        var result = PacketObservationExtractor.Extract(packet);

        result.Should().ContainSingle(x => x.Kind == TrackingObservationKind.Movement
                                           && x.Name == "move_request");
    }

    [Test]
    public void Extract_WithJoinResponse_PreservesPortableZoneIdentity()
    {
        var characterGuid = Guid.NewGuid();
        var packet = new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            { 0, 1562L },
            { 1, characterGuid.ToByteArray() },
            { 2, "PlayerOne" },
            { 8, "T5_FOREST_RED" },
            { 65, "1001" }
        });

        var result = PacketObservationExtractor.Extract(packet).Single();

        result.Kind.Should().Be(TrackingObservationKind.Cluster);
        result.Name.Should().Be("join_response");
        result.Properties.Should().Contain("user_object_id", 1562L);
        result.Properties.Should().Contain("character_guid", characterGuid);
        result.Properties.Should().Contain("character_name", "PlayerOne");
        result.Properties.Should().Contain("map_index", "T5_FOREST_RED");
        result.Properties.Should().Contain("source_cluster_index", "1001");
    }

    [Test]
    public void Extract_WithLootChestEvents_PreservesCorrelationFields()
    {
        var playerGuid = Guid.NewGuid();
        var discovered = new EventPacket(
            (short) EventCodes.NewLootChest,
            new Dictionary<byte, object>
            {
                { 0, 4769 },
                { 3, "KEEPER_SOLO_BOOKCHEST_STANDARD" },
                { 4, "FOREST_KEEPER_SOLO_BOOKCHEST_STANDARD" }
            });
        var updated = new EventPacket(
            (short) EventCodes.UpdateLootChest,
            new Dictionary<byte, object>
            {
                { 0, 4769 },
                { 3, new object[] { playerGuid.ToByteArray() } }
            });

        var discoveredObservation = PacketObservationExtractor.Extract(discovered).Single();
        var updatedObservation = PacketObservationExtractor.Extract(updated).Single();

        discoveredObservation.Name.Should().Be("loot_chest_seen");
        discoveredObservation.Properties.Should().Contain("object_id", 4769);
        discoveredObservation.Properties.Should().Contain(
            "unique_name",
            "KEEPER_SOLO_BOOKCHEST_STANDARD");
        updatedObservation.Name.Should().Be("loot_chest_updated");
        updatedObservation.Properties["opened_by"]
            .Should().BeEquivalentTo(new[] { playerGuid });
    }

    [Test]
    public void Extract_WithStorageAndTradePackets_ReturnsPortableFeatureObservations()
    {
        var storageEvent = new EventPacket((short) EventCodes.BankVaultInfo, []);
        var tradeRequest = new RequestPacket((short) OperationCodes.PlayerTradeAddItem, []);

        var result = PacketObservationExtractor.Extract(storageEvent)
            .Concat(PacketObservationExtractor.Extract(tradeRequest));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Storage
                                     && x.Name == "bank_vault_info");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Trade
                                     && x.Name == "trade_add_item_request");
    }

    [Test]
    public void Extract_WithMarketAndLoadoutPackets_ReturnsWorkflowObservations()
    {
        var marketRequest = new RequestPacket((short) OperationCodes.AuctionGetOffers, []);
        var marketResponse = new ResponsePacket((short) OperationCodes.AuctionBuyOffer, []);
        var loadoutRequest = new RequestPacket((short) OperationCodes.LoadoutReadHeaders, []);

        var result = PacketObservationExtractor.Extract(marketRequest)
            .Concat(PacketObservationExtractor.Extract(marketResponse))
            .Concat(PacketObservationExtractor.Extract(loadoutRequest));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Market
                                     && x.Name == "auction_query_request");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Market
                                     && x.Name == "auction_action_response");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Loadout
                                     && x.Name == "loadout_request");
    }

    [Test]
    public void Extract_WithPartyBuildingAndPerformancePackets_ReturnsWorkflowObservations()
    {
        var partyRequest = new RequestPacket((short) OperationCodes.PartyInvitePlayer, []);
        var buildingEvent = new EventPacket((short) EventCodes.NewBuilding, []);
        var performanceRequest = new RequestPacket((short) OperationCodes.ClientPerformanceStats, []);

        var result = PacketObservationExtractor.Extract(partyRequest)
            .Concat(PacketObservationExtractor.Extract(buildingEvent))
            .Concat(PacketObservationExtractor.Extract(performanceRequest));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Party
                                     && x.Name == "party_invite_request");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Building
                                     && x.Name == "building_seen");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Performance
                                     && x.Name == "client_performance_stats");
    }

    [Test]
    public void Extract_WithRepairPackets_PreservesWindowsCorrelationFields()
    {
        var registration = new RequestPacket(
            (short) OperationCodes.RegisterToObject,
            new Dictionary<byte, object> { { 0, 442L } });
        var start = new RequestPacket(
            (short) OperationCodes.ActionOnBuildingStart,
            new Dictionary<byte, object>
            {
                { 1, 442L },
                { 2, 2 },
                { 4, 530_000L }
            });
        var finished = new EventPacket(
            (short) EventCodes.ActionOnBuildingFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 2, 442L },
                { 4, 2 }
            });

        var registrationObservation =
            PacketObservationExtractor.Extract(registration).Single();
        var startObservation = PacketObservationExtractor.Extract(start).Single();
        var finishedObservation =
            PacketObservationExtractor.Extract(finished).Single();

        registrationObservation.Properties.Should().Contain(
            "building_object_id",
            442L);
        startObservation.Properties.Should().Contain("building_object_id", 442L);
        startObservation.Properties.Should().Contain("action_type", 2L);
        startObservation.Properties.Should().Contain("cost", 53d);
        finishedObservation.Properties.Should().Contain("user_object_id", 1562L);
        finishedObservation.Properties.Should().Contain("building_object_id", 442L);
        finishedObservation.Properties.Should().Contain("action_type", 2L);
    }

    [Test]
    public void Extract_WithEquipmentAndProgressionPackets_ReturnsWorkflowObservations()
    {
        var equipmentRequest = new RequestPacket((short) OperationCodes.GetCharacterEquipment, []);
        var spellChangeRequest = new RequestPacket((short) OperationCodes.EquipmentItemChangeSpell, []);
        var achievementEvent = new EventPacket((short) EventCodes.FinishedAchievement, []);

        var result = PacketObservationExtractor.Extract(equipmentRequest)
            .Concat(PacketObservationExtractor.Extract(spellChangeRequest))
            .Concat(PacketObservationExtractor.Extract(achievementEvent));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Inventory
                                     && x.Name == "character_equipment_request");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Inventory
                                     && x.Name == "equipment_spell_change_request");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                     && x.Name == "achievement_finished");
    }

    [Test]
    public void Extract_WithCurrentUpstreamPartyNavigationPackets_ReturnsPartyObservations()
    {
        var navigationEvent = new EventPacket((short) EventCodes.SetPartyNavigation, []);
        var clusterRequest = new RequestPacket((short) OperationCodes.GetPartyMemberCluster, []);
        var navigationResponse = new ResponsePacket((short) OperationCodes.EndPartyNavigation, []);

        var result = PacketObservationExtractor.Extract(navigationEvent)
            .Concat(PacketObservationExtractor.Extract(clusterRequest))
            .Concat(PacketObservationExtractor.Extract(navigationResponse));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Party
                                     && x.Name == "party_navigation_set");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Party
                                     && x.Name == "party_member_cluster_request");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Party
                                     && x.Name == "party_navigation_end_response");
    }

    [Test]
    public void Extract_WithCurrentUpstreamAccountAndMatchPackets_ReturnsPortableObservations()
    {
        var accountEvent = new EventPacket((short) EventCodes.NotifyPlatformAccountConfirmed, []);
        var matchRequest = new RequestPacket((short) OperationCodes.ForfeitCustomMatch, []);

        var result = PacketObservationExtractor.Extract(accountEvent)
            .Concat(PacketObservationExtractor.Extract(matchRequest));

        result.Should().Contain(x => x.Kind == TrackingObservationKind.Security
                                     && x.Name == "platform_account_confirmed");
        result.Should().Contain(x => x.Kind == TrackingObservationKind.Combat
                                     && x.Name == "custom_match_forfeit_request");
    }
}
