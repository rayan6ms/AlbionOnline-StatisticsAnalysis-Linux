namespace StatisticsAnalysisTool.Network.Tracking;

public static class PacketObservationExtractor
{
    private const double FixPointFactor = 10000d;

    private static readonly TrackingObservation[] ObsMoveRequest = [Observation(TrackingObservationKind.Movement, "move_request")];
    private static readonly TrackingObservation[] ObsCombatRequest = [Observation(TrackingObservationKind.Combat, "combat_request")];
    private static readonly TrackingObservation[] ObsCombatEvent = [Observation(TrackingObservationKind.Combat, "combat_event")];
    private static readonly TrackingObservation[] ObsMobSeen = [Observation(TrackingObservationKind.Entity, "mob_seen")];
    private static readonly TrackingObservation[] ObsEntityLeft = [Observation(TrackingObservationKind.Entity, "entity_left")];
    private static readonly TrackingObservation[] ObsHarvestableSeen = [Observation(TrackingObservationKind.Harvesting, "harvestable_seen")];
    private static readonly TrackingObservation[] ObsHarvestableListSeen = [Observation(TrackingObservationKind.Harvesting, "harvestable_list_seen")];
    private static readonly TrackingObservation[] ObsHarvestStarted = [Observation(TrackingObservationKind.Harvesting, "harvest_started")];
    private static readonly TrackingObservation[] ObsEquipChanged = [Observation(TrackingObservationKind.Inventory, "character_equipment_changed")];
    private static readonly TrackingObservation[] ObsMountHealth = [Observation(TrackingObservationKind.Mount, "mount_health_update")];
    private static readonly TrackingObservation[] ObsMinimapMarkers = [Observation(TrackingObservationKind.Map, "minimap_position_markers")];
    private static readonly TrackingObservation[] ObsClusterRequest = [Observation(TrackingObservationKind.Cluster, "cluster_request")];

    public static IReadOnlyList<TrackingObservation> Extract(
        EventPacket packet, SilverTaxAmounts appliedSilverTaxes = null)
    {
        return (EventCodes)packet.EventCode switch
        {
            EventCodes.UpdateFame => ExtractFame(packet.Parameters),
            EventCodes.ReputationUpdate => [Observation(TrackingObservationKind.Progression, "reputation_updated")],
            EventCodes.AchievementProgressInfo => [Observation(TrackingObservationKind.Progression, "achievement_progress")],
            EventCodes.FullAchievementProgressInfo => [Observation(TrackingObservationKind.Progression, "full_achievement_progress")],
            EventCodes.FinishedAchievement => [Observation(TrackingObservationKind.Progression, "achievement_finished")],
            EventCodes.QuestGiverQuestOffered => [Observation(TrackingObservationKind.Progression, "quest_offered")],
            EventCodes.QuestProgressInfo => [Observation(TrackingObservationKind.Progression, "quest_progress")],
            EventCodes.ExpeditionQuestProgressInfo => [Observation(TrackingObservationKind.Progression, "expedition_quest_progress")],
            EventCodes.HuntQuestProgressInfo => [Observation(TrackingObservationKind.Progression, "hunt_quest_progress")],
            EventCodes.JournalQuestProgressInfo => [Observation(TrackingObservationKind.Progression, "journal_quest_progress")],
            EventCodes.PersonalSeasonPointsGained => ExtractPersonalSeasonPoints(packet.Parameters),
            EventCodes.UpdateInfamy => ExtractInfamy(packet.Parameters),
            EventCodes.UpdateReSpecPoints => ExtractReSpec(packet.Parameters),
            EventCodes.MightAndFavorReceivedEvent => ExtractMightAndFavor(packet.Parameters),
            EventCodes.UpdateFactionStanding => ExtractFactionStanding(packet.Parameters),
            EventCodes.UpdateCurrency => ExtractFactionCurrency(packet.Parameters),
            EventCodes.TakeSilver => ExtractSilver(packet.Parameters, appliedSilverTaxes),
            EventCodes.PartySilverGained => ExtractPartySilver(packet.Parameters),
            EventCodes.UpdateMoney => ExtractMoney(packet.Parameters),
            EventCodes.NewSilverObject => [Observation(TrackingObservationKind.Silver, "silver_object_seen")],
            EventCodes.OtherGrabbedLoot => ExtractGrabbedLoot(packet.Parameters),
            EventCodes.NewLoot => ExtractNewLoot(packet.Parameters),
            EventCodes.HarvestFinished => ExtractHarvestFinished(packet.Parameters),
            EventCodes.HarvestStart => ObsHarvestStarted,
            EventCodes.InventoryPutItem => [Observation(TrackingObservationKind.Inventory, "inventory_item_put")],
            EventCodes.InventoryDeleteItem => [Observation(TrackingObservationKind.Inventory, "inventory_item_deleted")],
            EventCodes.AttachItemContainer => [Observation(TrackingObservationKind.Inventory, "item_container_attached")],
            EventCodes.CharacterEquipmentChanged => ObsEquipChanged,
            EventCodes.NewEquipmentItem => ExtractItemDiscovery(packet.Parameters, "equipment_item_seen"),
            EventCodes.NewSimpleItem => ExtractItemDiscovery(packet.Parameters, "simple_item_seen"),
            EventCodes.NewHarvestableObject => ObsHarvestableSeen,
            EventCodes.NewSimpleHarvestableObjectList => ObsHarvestableListSeen,
            EventCodes.NewLootChest => ExtractNewLootChest(packet.Parameters),
            EventCodes.UpdateLootChest => ExtractUpdateLootChest(packet.Parameters),
            EventCodes.NewRandomDungeonExit => [Observation(TrackingObservationKind.Dungeon, "random_dungeon_exit_seen")],
            EventCodes.NewExit => [Observation(TrackingObservationKind.Dungeon, "exit_seen")],
            EventCodes.BankVaultInfo => [Observation(TrackingObservationKind.Storage, "bank_vault_info")],
            EventCodes.NewBuilding => [Observation(TrackingObservationKind.Building, "building_seen")],
            EventCodes.NewBuildingBaseEvent => [Observation(TrackingObservationKind.Building, "building_base_seen")],
            EventCodes.ActionOnBuildingStart => [Observation(TrackingObservationKind.Building, "building_action_started")],
            EventCodes.ActionOnBuildingFinished => ExtractBuildingActionFinished(packet.Parameters),
            EventCodes.Mounted => [Observation(TrackingObservationKind.Mount, "mounted")],
            EventCodes.MountStart => [Observation(TrackingObservationKind.Mount, "mount_started")],
            EventCodes.MountHealthUpdate => ObsMountHealth,
            EventCodes.NewMountObject => [Observation(TrackingObservationKind.Mount, "mount_object_seen")],
            EventCodes.AccessStatus => [Observation(TrackingObservationKind.Entity, "access_status")],
            EventCodes.MinimapPositionMarkers => ObsMinimapMarkers,
            EventCodes.NewLocationMarker => [Observation(TrackingObservationKind.Map, "location_marker_seen")],
            EventCodes.ClusterInfoUpdate => [Observation(TrackingObservationKind.Cluster, "cluster_info_updated")],
            EventCodes.RedZoneWorldEvent => [Observation(TrackingObservationKind.World, "red_zone_world_event")],
            EventCodes.NewUnreadMails => [Observation(TrackingObservationKind.Mail, "unread_mail_seen")],
            EventCodes.PartyJoinRequest => [Observation(TrackingObservationKind.Party, "party_join_requested")],
            EventCodes.PartyJoined => [Observation(TrackingObservationKind.Party, "party_joined")],
            EventCodes.PartyPlayerJoined => [Observation(TrackingObservationKind.Party, "party_player_joined")],
            EventCodes.PartyJoinRequestAnswer => [Observation(TrackingObservationKind.Party, "party_join_request_answer")],
            EventCodes.PartyOnClusterPartyJoined => [Observation(TrackingObservationKind.Party, "cluster_party_joined")],
            EventCodes.PartyInviteOrJoinPlayerEquipmentInfo => [Observation(TrackingObservationKind.Party, "party_equipment_info")],
            EventCodes.PartyFinderJoinRequestDeclined => [Observation(TrackingObservationKind.Party, "party_finder_join_declined")],
            EventCodes.PartyJoinRequestAborted => [Observation(TrackingObservationKind.Party, "party_join_request_aborted")],
            EventCodes.SetPartyNavigation => [Observation(TrackingObservationKind.Party, "party_navigation_set")],
            EventCodes.EndPartyNavigation => [Observation(TrackingObservationKind.Party, "party_navigation_ended")],
            EventCodes.InvitationPlayerTrade => [Observation(TrackingObservationKind.Trade, "trade_invitation")],
            EventCodes.PlayerTradeStart => [Observation(TrackingObservationKind.Trade, "trade_started")],
            EventCodes.PlayerTradeCancel => [Observation(TrackingObservationKind.Trade, "trade_cancelled")],
            EventCodes.PlayerTradeUpdate => [Observation(TrackingObservationKind.Trade, "trade_updated")],
            EventCodes.PlayerTradeFinished => [Observation(TrackingObservationKind.Trade, "trade_finished")],
            EventCodes.PlayerTradeAcceptChange => [Observation(TrackingObservationKind.Trade, "trade_accept_changed")],
            EventCodes.NewMob => ObsMobSeen,
            EventCodes.Leave => ObsEntityLeft,
            EventCodes.Attack or EventCodes.CastStart or EventCodes.CastHit or EventCodes.CastHits => ObsCombatEvent,
            EventCodes.LogoutCancel => [Observation(TrackingObservationKind.Entity, "logout_cancelled")],
            EventCodes.BattlEyeServerMessage => [Observation(TrackingObservationKind.Security, "battleye_server_message")],
            EventCodes.NotifyPlatformAccountConfirmed => [Observation(TrackingObservationKind.Security, "platform_account_confirmed")],
            _ => []
        };
    }

    public static IReadOnlyList<TrackingObservation> Extract(RequestPacket packet)
    {
        return (OperationCodes)packet.OperationCode switch
        {
            OperationCodes.Move => ObsMoveRequest,
            OperationCodes.AttackStart or OperationCodes.CastStart => ObsCombatRequest,
            OperationCodes.TakeSilver => [Observation(TrackingObservationKind.Silver, "take_silver_request")],
            OperationCodes.InventoryMoveItem => [Observation(TrackingObservationKind.Inventory, "inventory_item_move_request")],
            OperationCodes.InventoryMoveGivenItems => [Observation(TrackingObservationKind.Inventory, "inventory_given_items_move_request")],
            OperationCodes.GetCharacterEquipment => [Observation(TrackingObservationKind.Inventory, "character_equipment_request")],
            OperationCodes.EquipmentItemChangeSpell => [Observation(TrackingObservationKind.Inventory, "equipment_spell_change_request")],
            OperationCodes.Mount => [Observation(TrackingObservationKind.Mount, "mount_request")],
            OperationCodes.GetGameServerByCluster or OperationCodes.GetClusterMapInfo or OperationCodes.ChangeCluster
                or OperationCodes.GetClusterInstanceInfoForStaticCluster or OperationCodes.SubscribeToCluster => ObsClusterRequest,
            OperationCodes.ExitEnterStart => [Observation(TrackingObservationKind.Cluster, "exit_enter_start_request")],
            OperationCodes.LogoutStart => [Observation(TrackingObservationKind.Entity, "logout_start_request")],
            OperationCodes.LogoutCancel => [Observation(TrackingObservationKind.Entity, "logout_cancel_request")],
            OperationCodes.GetPersonalSeasonTrackerData or OperationCodes.GetPersonalSeasonPastRewardData => [Observation(TrackingObservationKind.Progression, "season_data_request")],
            OperationCodes.TrackAlbionJournalAchievements => [Observation(TrackingObservationKind.Progression, "journal_achievements_tracked")],
            OperationCodes.UseConsumableFromInventory => [Observation(TrackingObservationKind.Inventory, "use_consumable_request")],
            OperationCodes.ActionOnBuildingStart => ExtractBuildingActionStart(packet.Parameters),
            OperationCodes.HarvestStart => [Observation(TrackingObservationKind.Harvesting, "harvest_start_request")],
            OperationCodes.RegisterToObject => ExtractBuildingRegistration(packet.Parameters, true),
            OperationCodes.UnRegisterFromObject => ExtractBuildingRegistration(packet.Parameters, false),
            OperationCodes.ContainerOpen => [Observation(TrackingObservationKind.Storage, "container_open_request")],
            OperationCodes.ContainerClose => [Observation(TrackingObservationKind.Storage, "container_close_request")],
            OperationCodes.PartyInvitePlayer => [Observation(TrackingObservationKind.Party, "party_invite_request")],
            OperationCodes.PartyRequestJoin => [Observation(TrackingObservationKind.Party, "party_join_request")],
            OperationCodes.PartyAnswerInvitation => [Observation(TrackingObservationKind.Party, "party_invitation_answer_request")],
            OperationCodes.PartyAnswerJoinRequest => [Observation(TrackingObservationKind.Party, "party_join_answer_request")],
            OperationCodes.PartyLeave => [Observation(TrackingObservationKind.Party, "party_leave_request")],
            OperationCodes.PartyKickPlayer => [Observation(TrackingObservationKind.Party, "party_kick_request")],
            OperationCodes.PartyMakeLeader => [Observation(TrackingObservationKind.Party, "party_make_leader_request")],
            OperationCodes.PartyChangeLootSetting => [Observation(TrackingObservationKind.Party, "party_loot_setting_request")],
            OperationCodes.GetPartyMemberCluster => [Observation(TrackingObservationKind.Party, "party_member_cluster_request")],
            OperationCodes.SetPartyNavigation => [Observation(TrackingObservationKind.Party, "party_navigation_set_request")],
            OperationCodes.EndPartyNavigation => [Observation(TrackingObservationKind.Party, "party_navigation_end_request")],
            OperationCodes.ForfeitCustomMatch => [Observation(TrackingObservationKind.Combat, "custom_match_forfeit_request")],
            OperationCodes.ClientPerformanceStats => [Observation(TrackingObservationKind.Performance, "client_performance_stats")],
            OperationCodes.ExtendedHardwareStats => [Observation(TrackingObservationKind.Performance, "extended_hardware_stats")],
            OperationCodes.ArmoryItemUsageStatistics => [Observation(TrackingObservationKind.Performance, "armory_item_usage_stats")],
            OperationCodes.EventBasedPopupAddSeen => [Observation(TrackingObservationKind.Progression, "event_popup_seen_request")],
            OperationCodes.DeathRecap => [Observation(TrackingObservationKind.Combat, "death_recap_request")],
            OperationCodes.RequestRedZoneEventStandings => [Observation(TrackingObservationKind.World, "red_zone_standings_request")],
            OperationCodes.RequestEstimatedMarketValue => [Observation(TrackingObservationKind.Market, "estimated_market_value_request")],
            OperationCodes.AuctionGetOffers or OperationCodes.AuctionGetRequests or OperationCodes.AuctionGetItemAverageStats
                or OperationCodes.AuctionGetItemAverageValue or OperationCodes.AuctionGetLowestOfferPrices
                or OperationCodes.AuctionGetFinishedAuctions or OperationCodes.AuctionGetFinishedAuctionsCount
                or OperationCodes.AuctionFetchAuction or OperationCodes.AuctionGetMyOpenOffers
                or OperationCodes.AuctionGetMyOpenRequests or OperationCodes.AuctionGetMyOpenAuctions
                or OperationCodes.AuctionGetLoadoutOffers => [Observation(TrackingObservationKind.Market, "auction_query_request")],
            OperationCodes.AuctionCreateOffer or OperationCodes.AuctionCreateRequest or OperationCodes.AuctionBuyOffer
                or OperationCodes.AuctionAbortAuction or OperationCodes.AuctionModifyAuction
                or OperationCodes.AuctionAbortOffer or OperationCodes.AuctionAbortRequest
                or OperationCodes.AuctionSellRequest or OperationCodes.AuctionBuyLoadoutOffer
                or OperationCodes.AuctionSellSpecificItemRequest or OperationCodes.QuickSellAuctionQueryAction
                or OperationCodes.QuickSellAuctionSellAction => [Observation(TrackingObservationKind.Market, "auction_action_request")],
            OperationCodes.LoadoutCreate or OperationCodes.LoadoutRead or OperationCodes.LoadoutReadHeaders
                or OperationCodes.LoadoutUpdate or OperationCodes.LoadoutDelete or OperationCodes.LoadoutOrderUpdate
                or OperationCodes.LoadoutEquip => [Observation(TrackingObservationKind.Loadout, "loadout_request")],
            OperationCodes.InviteToPlayerTrade => [Observation(TrackingObservationKind.Trade, "trade_invite_request")],
            OperationCodes.PlayerTradeCancel => [Observation(TrackingObservationKind.Trade, "trade_cancel_request")],
            OperationCodes.PlayerTradeInvitationAccept => [Observation(TrackingObservationKind.Trade, "trade_invitation_accept_request")],
            OperationCodes.PlayerTradeAddItem => [Observation(TrackingObservationKind.Trade, "trade_add_item_request")],
            OperationCodes.PlayerTradeRemoveItem => [Observation(TrackingObservationKind.Trade, "trade_remove_item_request")],
            OperationCodes.PlayerTradeAcceptTrade => [Observation(TrackingObservationKind.Trade, "trade_accept_request")],
            OperationCodes.PlayerTradeSetSilverOrGold => [Observation(TrackingObservationKind.Trade, "trade_set_money_request")],
            OperationCodes.BattlEyeMessageToServer => [Observation(TrackingObservationKind.Security, "battleye_client_message")],
            _ => []
        };
    }

    public static IReadOnlyList<TrackingObservation> Extract(ResponsePacket packet)
    {
        return (OperationCodes)packet.OperationCode switch
        {
            OperationCodes.Join => [ExtractJoinResponse(packet.Parameters)],
            OperationCodes.ChangeCluster =>
                [ExtractChangeClusterResponse(packet.Parameters)],
            OperationCodes.GetGameServerByCluster or OperationCodes.GetClusterMapInfo
                or OperationCodes.GetClusterInstanceInfoForStaticCluster or OperationCodes.SubscribeToCluster => [Observation(TrackingObservationKind.Cluster, "cluster_response")],
            OperationCodes.GetPersonalSeasonTrackerData or OperationCodes.GetPersonalSeasonPastRewardData => [Observation(TrackingObservationKind.Progression, "season_data_response")],
            OperationCodes.UseConsumableFromInventory => [Observation(TrackingObservationKind.Inventory, "use_consumable_response")],
            OperationCodes.GetCharacterEquipment => [Observation(TrackingObservationKind.Inventory, "character_equipment_response")],
            OperationCodes.EquipmentItemChangeSpell => [Observation(TrackingObservationKind.Inventory, "equipment_spell_change_response")],
            OperationCodes.ArmoryItemUsageStatistics => [Observation(TrackingObservationKind.Performance, "armory_item_usage_stats_response")],
            OperationCodes.DeathRecap => [Observation(TrackingObservationKind.Combat, "death_recap_response")],
            OperationCodes.RequestRedZoneEventStandings => [Observation(TrackingObservationKind.World, "red_zone_standings_response")],
            OperationCodes.PartyInvitePlayer => [Observation(TrackingObservationKind.Party, "party_invite_response")],
            OperationCodes.PartyRequestJoin => [Observation(TrackingObservationKind.Party, "party_join_response")],
            OperationCodes.GetPartyMemberCluster => [Observation(TrackingObservationKind.Party, "party_member_cluster_response")],
            OperationCodes.SetPartyNavigation => [Observation(TrackingObservationKind.Party, "party_navigation_set_response")],
            OperationCodes.EndPartyNavigation => [Observation(TrackingObservationKind.Party, "party_navigation_end_response")],
            OperationCodes.ForfeitCustomMatch => [Observation(TrackingObservationKind.Combat, "custom_match_forfeit_response")],
            OperationCodes.RequestEstimatedMarketValue => [Observation(TrackingObservationKind.Market, "estimated_market_value_response")],
            OperationCodes.AuctionGetOffers or OperationCodes.AuctionGetRequests or OperationCodes.AuctionGetItemAverageStats
                or OperationCodes.AuctionGetItemAverageValue or OperationCodes.AuctionGetLowestOfferPrices
                or OperationCodes.AuctionGetFinishedAuctions or OperationCodes.AuctionGetFinishedAuctionsCount
                or OperationCodes.AuctionFetchAuction or OperationCodes.AuctionGetMyOpenOffers
                or OperationCodes.AuctionGetMyOpenRequests or OperationCodes.AuctionGetMyOpenAuctions
                or OperationCodes.AuctionGetLoadoutOffers => [Observation(TrackingObservationKind.Market, "auction_query_response")],
            OperationCodes.AuctionCreateOffer or OperationCodes.AuctionCreateRequest or OperationCodes.AuctionBuyOffer
                or OperationCodes.AuctionAbortAuction or OperationCodes.AuctionModifyAuction
                or OperationCodes.AuctionAbortOffer or OperationCodes.AuctionAbortRequest
                or OperationCodes.AuctionSellRequest or OperationCodes.AuctionBuyLoadoutOffer
                or OperationCodes.AuctionSellSpecificItemRequest or OperationCodes.QuickSellAuctionQueryAction
                or OperationCodes.QuickSellAuctionSellAction => [Observation(TrackingObservationKind.Market, "auction_action_response")],
            OperationCodes.LoadoutCreate or OperationCodes.LoadoutRead or OperationCodes.LoadoutReadHeaders
                or OperationCodes.LoadoutUpdate or OperationCodes.LoadoutDelete or OperationCodes.LoadoutOrderUpdate
                or OperationCodes.LoadoutEquip => [Observation(TrackingObservationKind.Loadout, "loadout_response")],
            OperationCodes.InviteToPlayerTrade => [Observation(TrackingObservationKind.Trade, "trade_invite_response")],
            _ => []
        };
    }

    private static TrackingObservation ExtractChangeClusterResponse(
        Dictionary<byte, object> parameters)
    {
        return Observation(
            TrackingObservationKind.Cluster,
            "cluster_response",
            properties: new Dictionary<string, object>
            {
                ["map_index"] =
                    Get(parameters, 0)?.ToString()?.Trim(),
                ["world_map_data_type"] =
                    Get(parameters, 1)?.ToString()?.Trim(),
                ["instance_name"] =
                    Get(parameters, 2)?.ToString()?.Trim(),
                ["mists_rarity"] =
                    GetMistsRarity(Get(parameters, 3))
            });
    }

    private static TrackingObservation ExtractJoinResponse(Dictionary<byte, object> parameters)
    {
        var zone = JoinClusterResolver.ExtractZone(parameters);
        return Observation(
            TrackingObservationKind.Cluster,
            "join_response",
            properties: new Dictionary<string, object>
            {
                ["user_object_id"] = TrackingPacketValueConverter.ToLong(Get(parameters, 0)),
                ["character_guid"] = TrackingPacketValueConverter.ToGuid(Get(parameters, 1)),
                ["character_name"] = Get(parameters, 2)?.ToString(),
                ["interact_guid"] = TrackingPacketValueConverter.ToGuid(Get(parameters, 54)),
                ["map_index"] = zone?.MapIndex,
                ["source_exit_position"] = Get(parameters, 64),
                ["source_cluster_index"] = zone?.SourceClusterIndex,
                ["join_parent_clusters"] = zone?.JoinParentClusters,
                ["home_cluster_index"] = zone?.HomeClusterIndex
            });
    }

    private static TrackingMistsRarity GetMistsRarity(object value)
    {
        var dungeonInformation = value switch
        {
            byte[] bytes => bytes,
            IReadOnlyList<byte> bytes => bytes.ToArray(),
            _ => []
        };
        if (dungeonInformation.Length == 0)
        {
            return TrackingMistsRarity.Unknown;
        }

        return dungeonInformation[^1] switch
        {
            0 => TrackingMistsRarity.Common,
            1 => TrackingMistsRarity.Uncommon,
            2 => TrackingMistsRarity.Rare,
            3 => TrackingMistsRarity.Epic,
            4 => TrackingMistsRarity.Legendary,
            _ => TrackingMistsRarity.Unknown
        };
    }

    private static IReadOnlyList<TrackingObservation> ExtractBuildingActionStart(
        Dictionary<byte, object> parameters)
    {
        return [Observation(
            TrackingObservationKind.Building,
            "building_action_start_request",
            properties: new Dictionary<string, object>
            {
                ["building_object_id"] = TrackingPacketValueConverter.ToLong(Get(parameters, 1)),
                ["action_type"] = TrackingPacketValueConverter.ToLong(Get(parameters, 2)),
                ["cost"] = ToFixPoint(Get(parameters, 4))
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractBuildingActionFinished(
        Dictionary<byte, object> parameters)
    {
        return [Observation(
            TrackingObservationKind.Building,
            "building_action_finished",
            properties: new Dictionary<string, object>
            {
                ["user_object_id"] = TrackingPacketValueConverter.ToLong(Get(parameters, 0)),
                ["building_object_id"] = TrackingPacketValueConverter.ToLong(Get(parameters, 2)),
                ["action_type"] = TrackingPacketValueConverter.ToLong(Get(parameters, 4))
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractBuildingRegistration(
        Dictionary<byte, object> parameters,
        bool isRegistered)
    {
        return [Observation(
            TrackingObservationKind.Entity,
            isRegistered ? "object_registered" : "object_unregistered",
            properties: new Dictionary<string, object>
            {
                ["building_object_id"] = TrackingPacketValueConverter.ToLong(Get(parameters, 0))
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractNewLootChest(
        Dictionary<byte, object> parameters)
    {
        return [Observation(
            TrackingObservationKind.Dungeon,
            "loot_chest_seen",
            properties: new Dictionary<string, object>
            {
                ["object_id"] = TrackingPacketValueConverter.ToInt(Get(parameters, 0)),
                ["unique_name"] = Get(parameters, 3)?.ToString()?.Trim(),
                ["unique_name_with_location"] = Get(parameters, 4)?.ToString()?.Trim()
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractUpdateLootChest(
        Dictionary<byte, object> parameters)
    {
        return [Observation(
            TrackingObservationKind.Dungeon,
            "loot_chest_updated",
            properties: new Dictionary<string, object>
            {
                ["object_id"] = TrackingPacketValueConverter.ToInt(Get(parameters, 0)),
                ["opened_by"] = TrackingPacketValueConverter.ToGuids(Get(parameters, 3))
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractFame(Dictionary<byte, object> parameters)
    {
        var fameWithZoneMultiplier = ToFixPoint(Get(parameters, 2));
        var satchelFame = ToFixPoint(Get(parameters, 10));
        var isPremium = ToBool(Get(parameters, 5));
        var totalGained = (isPremium ? fameWithZoneMultiplier * 1.5d : fameWithZoneMultiplier) + satchelFame;

        return [Observation(TrackingObservationKind.Fame, "fame_gained", totalGained, new Dictionary<string, object>
        {
            ["base"] = fameWithZoneMultiplier,
            ["satchel"] = satchelFame,
            ["premium"] = isPremium
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractSilver(
        Dictionary<byte, object> parameters, SilverTaxAmounts appliedTaxes)
    {
        var grossInternal = TrackingPacketValueConverter.ToLong(Get(parameters, 3));
        var taxes = appliedTaxes ?? new SilverTaxAmounts(
            TrackingPacketValueConverter.ToLong(Get(parameters, 4)),
            TrackingPacketValueConverter.ToLong(Get(parameters, 5)),
            TrackingPacketValueConverter.ToLong(Get(parameters, 6)));
        var result = SilverYieldCalculator.Calculate(grossInternal, taxes, false);
        var afterTax = result.YieldAfterTaxInternal / FixPointFactor;

        return [Observation(TrackingObservationKind.Silver, "silver_gained", afterTax, new Dictionary<string, object>
        {
            ["pre_tax"] = grossInternal / FixPointFactor,
            ["guild_tax"] = taxes.GuildTaxInternal / FixPointFactor,
            ["cluster_tax"] = taxes.ClusterTaxInternal / FixPointFactor,
            ["alliance_penalty"] = taxes.AlliancePenaltyInternal / FixPointFactor,
            ["silver_contract_version"] = SilverYieldCalculator.ContractVersion,
            ["after_tax"] = afterTax
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractMoney(Dictionary<byte, object> parameters)
    {
        return [Observation(TrackingObservationKind.Silver, "money_updated", ToFixPoint(Get(parameters, 1)), new Dictionary<string, object>
        {
            ["object_id"] = ToLong(Get(parameters, 0))
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractPartySilver(Dictionary<byte, object> parameters)
    {
        return [Observation(TrackingObservationKind.Silver, "party_silver_gained", ToFixPoint(Get(parameters, 2)), new Dictionary<string, object>
        {
            ["target_entity_id"] = ToLong(Get(parameters, 1)),
            ["pre_tax"] = ToFixPoint(Get(parameters, 3))
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractPersonalSeasonPoints(Dictionary<byte, object> parameters)
    {
        return [Observation(TrackingObservationKind.Progression, "season_points_gained", ToFixPoint(Get(parameters, 0)), new Dictionary<string, object>
        {
            ["total"] = ToFixPoint(Get(parameters, 1))
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractInfamy(Dictionary<byte, object> parameters)
    {
        return [Observation(TrackingObservationKind.Progression, "infamy_updated", ToFixPoint(Get(parameters, 1)), new Dictionary<string, object>
        {
            ["object_id"] = ToLong(Get(parameters, 0))
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractMightAndFavor(Dictionary<byte, object> parameters)
    {
        return
        [
            Observation(TrackingObservationKind.Progression, "might_gained", ToFixPoint(Get(parameters, 1)), new Dictionary<string, object>
            {
                ["bonus"] = ToFixPoint(Get(parameters, 2)),
                ["premium"] = ToFixPoint(Get(parameters, 3))
            }),
            Observation(TrackingObservationKind.Progression, "favor_gained", ToFixPoint(Get(parameters, 4)), new Dictionary<string, object>
            {
                ["bonus"] = ToFixPoint(Get(parameters, 5)),
                ["premium"] = ToFixPoint(Get(parameters, 6)),
                ["total"] = ToFixPoint(Get(parameters, 7))
            })
        ];
    }

    private static IReadOnlyList<TrackingObservation> ExtractFactionStanding(
        Dictionary<byte, object> parameters)
    {
        return [Observation(
            TrackingObservationKind.Progression,
            "faction_fame_gained",
            ToFixPoint(Get(parameters, 1)),
            new Dictionary<string, object>
            {
                ["city_faction"] = TrackingPacketValueConverter.ToInt(Get(parameters, 0)),
                ["premium_bonus"] = ToFixPoint(Get(parameters, 2)),
                ["total"] = ToFixPoint(Get(parameters, 3))
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractFactionCurrency(
        Dictionary<byte, object> parameters)
    {
        return [Observation(
            TrackingObservationKind.Progression,
            "faction_points_gained",
            ToFixPoint(Get(parameters, 3)),
            new Dictionary<string, object>
            {
                ["city_faction"] = TrackingPacketValueConverter.ToInt(Get(parameters, 2)),
                ["rank_points"] = ToFixPoint(Get(parameters, 4)),
                ["total"] = ToFixPoint(Get(parameters, 9))
            })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractReSpec(Dictionary<byte, object> parameters)
    {
        var hasCurrentTotal = Get(parameters, 0) switch
        {
            int[] values => values.Length > 1,
            long[] values => values.Length > 1,
            _ => false
        };
        if (!hasCurrentTotal)
        {
            return [];
        }

        return
        [
            Observation(
                TrackingObservationKind.Progression,
                "respec_gained",
                ToFixPoint(Get(parameters, 2))),
            Observation(
                TrackingObservationKind.Progression,
                "respec_silver_paid",
                ToFixPoint(Get(parameters, 3)))
        ];
    }

    private static IReadOnlyList<TrackingObservation> ExtractGrabbedLoot(Dictionary<byte, object> parameters)
    {
        var isSilver = ToBool(Get(parameters, 3));
        var itemIndex = ToInt(Get(parameters, 4));
        var rawQuantity = Get(parameters, 5);
        var value = isSilver ? ToFixPoint(rawQuantity) : ToInt(rawQuantity);

        return [Observation(TrackingObservationKind.Loot, isSilver ? "silver_looted" : "item_looted", value, new Dictionary<string, object>
        {
            ["item_index"] = itemIndex,
            ["quantity"] = value,
            ["looted_from"] = Get(parameters, 1)?.ToString(),
            ["looted_by"] = Get(parameters, 2)?.ToString()
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractNewLoot(Dictionary<byte, object> parameters)
    {
        return [Observation(TrackingObservationKind.Loot, "loot_seen", null, new Dictionary<string, object>
        {
            ["object_id"] = ToLong(Get(parameters, 0)),
            ["body"] = Get(parameters, 3)?.ToString()
        })];
    }

    private static IReadOnlyList<TrackingObservation> ExtractHarvestFinished(Dictionary<byte, object> parameters)
    {
        var standardAmount = ToInt(Get(parameters, 5));
        var collectorBonus = ToInt(Get(parameters, 6));
        var premiumBonus = ToInt(Get(parameters, 7));
        var total = standardAmount + collectorBonus + premiumBonus;

        return
        [
            Observation(TrackingObservationKind.Harvesting, "harvest_finished", total, new Dictionary<string, object>
            {
                ["item_index"] = ToInt(Get(parameters, 4)),
                ["standard_amount"] = standardAmount,
                ["collector_bonus"] = collectorBonus,
                ["premium_bonus"] = premiumBonus
            }),
            Observation(TrackingObservationKind.Harvesting, "harvest_standard_amount", standardAmount),
            Observation(TrackingObservationKind.Harvesting, "harvest_collector_bonus", collectorBonus),
            Observation(TrackingObservationKind.Harvesting, "harvest_premium_bonus", premiumBonus)
        ];
    }

    private static IReadOnlyList<TrackingObservation> ExtractItemDiscovery(Dictionary<byte, object> parameters, string name)
    {
        return [Observation(TrackingObservationKind.Inventory, name, ToInt(Get(parameters, 2)), new Dictionary<string, object>
        {
            ["object_id"] = ToLong(Get(parameters, 0)),
            ["item_index"] = ToInt(Get(parameters, 1)),
            ["quantity"] = ToInt(Get(parameters, 2)),
            ["estimated_market_value"] = ToLong(Get(parameters, 4))
        })];
    }

    private static TrackingObservation Observation(
        TrackingObservationKind kind,
        string name,
        double? value = null,
        IReadOnlyDictionary<string, object> properties = null)
    {
        return new TrackingObservation(kind, name, value, properties);
    }

    private static object Get(Dictionary<byte, object> parameters, byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }

    private static double ToFixPoint(object value)
    {
        return ToLong(value) / FixPointFactor;
    }

    private static int ToInt(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            int x => x,
            long x => checked((int)x),
            float x => checked((int)x),
            double x => checked((int)x),
            _ => 0
        };
    }

    private static long ToLong(object value)
    {
        return value switch
        {
            byte x => x,
            short x => x,
            int x => x,
            long x => x,
            float x => checked((long)x),
            double x => checked((long)x),
            _ => 0
        };
    }

    private static bool ToBool(object value)
    {
        return value is bool x && x;
    }
}
