using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public class TrackingPacketAccumulatorTests
{
    [Test]
    public void CreateSnapshot_AttachesLatestClusterMetadataToOneJoin()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 15, 0, 0, TimeSpan.Zero);
        var firstMapGuid = Guid.NewGuid();
        var secondMapGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.ChangeCluster,
            new Dictionary<byte, object>
            {
                { 0, $"@MISTS@{firstMapGuid}" },
                { 1, "MISTS_T8_LEGENDARY" },
                { 2, "Mists instance" },
                { 3, new byte[] { 10, 4 } }
            }),
            observedAt);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 8, $"@MISTS@{firstMapGuid}" },
                { 65, "T8_BLACK" }
            }),
            observedAt.AddSeconds(1));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 8, $"@MISTS@{secondMapGuid}" },
                { 65, "T7_BLACK" }
            }),
            observedAt.AddSeconds(2));

        var snapshot = accumulator.CreateSnapshot(
            observedAt.AddSeconds(3));

        snapshot.SessionEvents.Should().HaveCount(2);
        snapshot.SessionEvents[0].Zone.Should().Be(
            JoinZone(
                $"@MISTS@{firstMapGuid}",
                "T8_BLACK") with
            {
                InstanceName = "Mists instance",
                WorldMapDataType = "MISTS_T8_LEGENDARY",
                MistsRarity = TrackingMistsRarity.Legendary
            });
        snapshot.SessionEvents[1].Zone.Should().Be(
            JoinZone(
                $"@MISTS@{secondMapGuid}",
                "T7_BLACK"));
        snapshot.CurrentZone.Should().Be(
            snapshot.SessionEvents[1].Zone);
        snapshot.LatestZoneTransition!.Zone.Should().Be(
            snapshot.SessionEvents[1].Zone);
    }

    [Test]
    public void CreateSnapshot_PreservesEquipmentAndActiveSpellSlotsInOrder()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 14, 0, 0, TimeSpan.Zero);
        var playerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, playerGuid.ToByteArray() },
                { 2, "Player" }
            }),
            observedAt);
        var activeSpells = Enumerable.Repeat((short)-1, 14).ToArray();
        activeSpells[0] = 321;
        activeSpells[3] = 654;
        activeSpells[12] = 777;
        var capeSpells = Enumerable.Repeat((short)-1, 14).ToArray();
        capeSpells[13] = 888;

        accumulator.Add(new EventPacket(
            (short) EventCodes.CharacterEquipmentChanged,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                {
                    2,
                    new short[]
                    {
                        1001, 1002, 1003, 1004, 1005,
                        1006, 1007, 1008, 1009, 1010
                    }
                },
                { 7, activeSpells },
                { 5, capeSpells }
            }),
            observedAt.AddSeconds(1));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestCombatLifecycleEventSequence.Should().Be(2);
        var equipmentEvent = snapshot.CombatLifecycleEvents[1];
        equipmentEvent.Kind.Should().Be(
            TrackingCombatLifecycleEventKind.EquipmentChanged);
        equipmentEvent.AfterCombatHealthEventSequence.Should().Be(0);
        equipmentEvent.Participant.CharacterGuid.Should().Be(playerGuid);
        equipmentEvent.Equipment.Should().BeEquivalentTo(
            new TrackingCombatEquipment(
                1001, 1002, 1003, 1004, 1005,
                1006, 1007, 1008, 1009, 1010)
            {
                ActiveSpells =
                [
                    new TrackingCombatSlotSpell(
                        TrackingCombatEquipmentSlot.MainHand,
                        321,
                        1001),
                    new TrackingCombatSlotSpell(
                        TrackingCombatEquipmentSlot.Armor,
                        654,
                        1004),
                    new TrackingCombatSlotSpell(
                        TrackingCombatEquipmentSlot.Potion,
                        777,
                        1009),
                    new TrackingCombatSlotSpell(
                        TrackingCombatEquipmentSlot.Cape,
                        888,
                        1007)
                ]
            });
    }

    [Test]
    public void CreateSnapshot_AppliesEquipmentReceivedBeforeCharacter()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 14, 5, 0, TimeSpan.Zero);
        var localGuid = Guid.NewGuid();
        var partyGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, localGuid.ToByteArray() },
                { 2, "Local" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.PartyPlayerJoined,
            new Dictionary<byte, object>
            {
                { 1, partyGuid.ToByteArray() },
                { 2, "Party" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.CharacterEquipmentChanged,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                {
                    2,
                    new short[] { 456, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
                }
            }),
            observedAt.AddSeconds(1));

        accumulator.Add(new EventPacket(
            (short) EventCodes.NewCharacter,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                { 1, "Party" },
                { 7, partyGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(2));

        var equipmentEvent = accumulator.CreateSnapshot()
            .CombatLifecycleEvents
            .Single(x =>
                x.Kind
                == TrackingCombatLifecycleEventKind.EquipmentChanged);
        equipmentEvent.Participant.CharacterGuid.Should().Be(partyGuid);
        equipmentEvent.Equipment.MainHand.Should().Be(456);
    }

    [Test]
    public void CreateSnapshot_InfersMainHandFromDiscoveredSpellEffect()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 14, 10, 0, TimeSpan.Zero);
        var playerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, playerGuid.ToByteArray() },
                { 2, "Player" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewEquipmentItem,
            new Dictionary<byte, object>
            {
                { 1, 2345 },
                { 8, new short[] { 901, 902 } }
            }),
            observedAt.AddSeconds(1));

        accumulator.Add(new EventPacket(
            (short) EventCodes.ActiveSpellEffectsUpdate,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, new short[] { 902 } }
            }),
            observedAt.AddSeconds(2));

        var equipmentEvent = accumulator.CreateSnapshot()
            .CombatLifecycleEvents
            .Single(x =>
                x.Kind
                == TrackingCombatLifecycleEventKind.EquipmentChanged);
        equipmentEvent.Equipment.MainHand.Should().Be(2345);
    }

    [Test]
    public void CreateSnapshot_PreservesAttributedSingleCombatHealthEvent()
    {
        var occurredAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var localGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, localGuid.ToByteArray() },
                { 2, "Local" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewMob,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 1, 42 }
            }));

        accumulator.Add(new EventPacket(
            (short) EventCodes.HealthUpdate,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 2, -12.5d },
                { 3, 87.5d },
                { 4, (byte)3 },
                { 5, (byte)4 },
                { 6, 100L },
                { 7, (short)321 }
            }),
            occurredAt);

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestCombatHealthEventSequence.Should().Be(1);
        snapshot.CombatHealthEvents.Should().ContainSingle()
            .Which.Should().Be(new TrackingCombatHealthEvent(
                1,
                occurredAt,
                new TrackingCombatParticipant(
                    900,
                    TrackingCombatParticipantType.Mob)
                {
                    MobIndex = 42
                },
                new TrackingCombatParticipant(
                    100,
                    TrackingCombatParticipantType.Player)
                {
                    CharacterGuid = localGuid,
                    Name = "Local",
                    IsInParty = true,
                    IsLocalPlayer = true
                },
                -12.5d,
                87.5d,
                3,
                4,
                321));
    }

    [Test]
    public void CreateSnapshot_ExpandsBatchedHealthUpdatesForPartyMembers()
    {
        var occurredAt =
            new DateTimeOffset(2026, 7, 30, 12, 1, 0, TimeSpan.Zero);
        var localGuid = Guid.NewGuid();
        var partyGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        var emitted = new List<TrackingCombatHealthEvent>();
        accumulator.CombatHealthEventAdded += emitted.Add;
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, localGuid.ToByteArray() },
                { 2, "Local" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.PartyPlayerJoined,
            new Dictionary<byte, object>
            {
                { 1, partyGuid.ToByteArray() },
                { 2, "Party" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewCharacter,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                { 1, "Party" },
                { 7, partyGuid.ToByteArray() }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewMob,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 1, 42 }
            }));

        accumulator.Add(new EventPacket(
            (short) EventCodes.HealthUpdates,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 2, new[] { -10d, -20d } },
                { 3, new[] { 90d, 70d } },
                { 4, new byte[] { 1, 2 } },
                { 5, new byte[] { 3, 4 } },
                { 6, new long[] { 100, 200 } },
                { 7, new short[] { 11, 22 } }
            }),
            occurredAt);

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestCombatHealthEventSequence.Should().Be(2);
        snapshot.CombatHealthEvents.Should().HaveCount(2);
        snapshot.CombatHealthEvents.Select(x => x.Causer.CharacterGuid)
            .Should().Equal(localGuid, partyGuid);
        snapshot.CombatHealthEvents.Select(x => x.Causer.IsInParty)
            .Should().OnlyContain(x => x);
        snapshot.CombatHealthEvents.Select(x => x.CausingSpellIndex)
            .Should().Equal(11, 22);
        emitted.Should().Equal(snapshot.CombatHealthEvents);
    }

    [Test]
    public void CreateSnapshot_PreservesAttributedCombatStateWithHealthBarrier()
    {
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 1, 0, TimeSpan.Zero);
        var playerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        var emitted = new List<TrackingCombatLifecycleEvent>();
        accumulator.CombatLifecycleEventAdded += emitted.Add;
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, playerGuid.ToByteArray() },
                { 2, "Player" },
                { 8, "T5_FOREST_RED" },
                { 65, "1001" }
            }),
            startedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.HealthUpdate,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 2, -10d },
                { 6, 100L }
            }),
            startedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.InCombatStateUpdate,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, true },
                { 2, false }
            }),
            startedAt.AddSeconds(2));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestCombatLifecycleEventSequence.Should().Be(2);
        snapshot.CombatLifecycleEvents.Should().HaveCount(2);
        snapshot.CombatLifecycleEvents[0].Should().BeEquivalentTo(
            new TrackingCombatLifecycleEvent(
                1,
                startedAt,
                TrackingCombatLifecycleEventKind.ZoneChanged,
                0)
            {
                Participant = new TrackingCombatParticipant(
                    100,
                    TrackingCombatParticipantType.Player)
                {
                    CharacterGuid = playerGuid,
                    Name = "Player",
                    IsInParty = true,
                    IsLocalPlayer = true
                },
                Zone = JoinZone("T5_FOREST_RED", "1001")
            });
        snapshot.CombatLifecycleEvents[1].Should().BeEquivalentTo(
            new TrackingCombatLifecycleEvent(
                2,
                startedAt.AddSeconds(2),
                TrackingCombatLifecycleEventKind.CombatStateChanged,
                1)
            {
                Participant = new TrackingCombatParticipant(
                    100,
                    TrackingCombatParticipantType.Player)
                {
                    CharacterGuid = playerGuid,
                    Name = "Player",
                    IsInParty = true,
                    IsLocalPlayer = true
                },
                InActiveCombat = true,
                InPassiveCombat = false
            });
        emitted.Should().Equal(snapshot.CombatLifecycleEvents);
    }

    [Test]
    public void CreateSnapshot_DropsCombatHealthUnrelatedToParty()
    {
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new EventPacket(
            (short) EventCodes.HealthUpdate,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 2, -10d },
                { 6, 901L }
            }));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.CombatHealthEvents.Should().BeEmpty();
        snapshot.LatestCombatHealthEventSequence.Should().BeNull();
    }

    [Test]
    public void CreateSnapshot_ResolvesMobForTenSecondsAfterLeave()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 12, 2, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, Guid.NewGuid().ToByteArray() },
                { 2, "Local" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewMob,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 1, 42 }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.Leave,
            new Dictionary<byte, object>
            {
                { 0, 900L }
            }),
            observedAt.AddSeconds(1));

        accumulator.Add(new EventPacket(
            (short) EventCodes.HealthUpdate,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 2, -10d },
                { 6, 100L }
            }),
            observedAt.AddSeconds(10));

        accumulator.CreateSnapshot().CombatHealthEvents.Should()
            .ContainSingle()
            .Which.Affected.Should().Be(new TrackingCombatParticipant(
                900,
                TrackingCombatParticipantType.Mob)
            {
                MobIndex = 42
            });
    }

    [Test]
    public void Add_WithPackets_AggregatesCountsByPacketKind()
    {
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new RequestPacket((short) OperationCodes.Move, []));
        accumulator.Add(new RequestPacket((short) OperationCodes.Move, []));
        accumulator.Add(new RequestPacket((short) OperationCodes.AttackStart, []));
        accumulator.Add(new EventPacket((short) EventCodes.NewMob, []));
        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, []));

        accumulator.RequestCount.Should().Be(3);
        accumulator.EventCount.Should().Be(1);
        accumulator.ResponseCount.Should().Be(1);
        accumulator.Requests.Should().ContainEquivalentOf(new TrackingPacketCodeCount((short) OperationCodes.Move, 2, nameof(OperationCodes.Move)));
        accumulator.Requests.Should().ContainEquivalentOf(new TrackingPacketCodeCount((short) OperationCodes.AttackStart, 1, nameof(OperationCodes.AttackStart)));
        accumulator.Events.Should().ContainEquivalentOf(new TrackingPacketCodeCount((short) EventCodes.NewMob, 1, nameof(EventCodes.NewMob)));
        accumulator.Responses.Should().ContainEquivalentOf(new TrackingPacketCodeCount((short) OperationCodes.Join, 1, nameof(OperationCodes.Join)));
    }

    [Test]
    public void Add_WithPackets_ExtractsObservationsAndFeatureSignals()
    {
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new EventPacket((short) EventCodes.NewMob, []));
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 10_000L }
        }));

        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Entity
                                                       && x.Name == "mob_seen"
                                                       && x.Count == 1);
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Fame
                                                       && x.Name == "fame_gained"
                                                       && x.Total == 1d);
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("mobs", true));
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("fame", true));
    }

    [Test]
    public void CreateSnapshot_ReturnsImmutableSummaryForCurrentPackets()
    {
        var createdAt = new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new RequestPacket((short) OperationCodes.Move, []));
        accumulator.Add(new EventPacket((short) EventCodes.NewMob, []));

        var snapshot = accumulator.CreateSnapshot(createdAt);

        snapshot.CreatedAt.Should().Be(createdAt);
        snapshot.RequestCount.Should().Be(1);
        snapshot.EventCount.Should().Be(1);
        snapshot.ResponseCount.Should().Be(0);
        snapshot.Requests.Should().ContainEquivalentOf(new TrackingPacketCodeCount((short) OperationCodes.Move, 1, nameof(OperationCodes.Move)));
        snapshot.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Movement
                                                    && x.Name == "move_request");
        snapshot.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("movement", true));
        snapshot.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("mobs", true));
    }

    [Test]
    public void CreateSnapshot_ExposesDetectedServerWithoutCharacter()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Asia);

        var snapshot = accumulator.CreateSnapshot();

        snapshot.DetectedServer.Should().Be(AlbionServerLocation.Asia);
        snapshot.CurrentPlayer.Should().BeNull();
    }

    [Test]
    public void SetCurrentServer_UnknownClearsSnapshotServerAttribution()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, Guid.NewGuid().ToByteArray() },
                { 2, "PlayerOne" }
            }));

        accumulator.SetCurrentServer(AlbionServerLocation.Unknown);
        var snapshot = accumulator.CreateSnapshot();

        snapshot.DetectedServer.Should().Be(AlbionServerLocation.Unknown);
        snapshot.CurrentPlayer.Should().BeNull();
    }

    [Test]
    public void CreateSnapshot_WithFameSilverLootAndHarvesting_BuildsPortableSessionSummary()
    {
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join,
            new Dictionary<byte, object> { { 0, 100L }, { 8, "fixture" } }));
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 20_000L }
        }));
        accumulator.Add(new EventPacket((short) EventCodes.TakeSilver, new Dictionary<byte, object>
        {
            { 0, 100L }, { 2, 101L }, { 3, 30_000L }
        }));
        accumulator.Add(new EventPacket((short) EventCodes.OtherGrabbedLoot, new Dictionary<byte, object>
        {
            { 3, true },
            { 5, 40_000L }
        }));
        accumulator.Add(new EventPacket((short) EventCodes.OtherGrabbedLoot, new Dictionary<byte, object>
        {
            { 3, false },
            { 5, 2 }
        }));
        accumulator.Add(new EventPacket((short) EventCodes.NewLoot, []));
        accumulator.Add(new EventPacket((short) EventCodes.HarvestFinished, new Dictionary<byte, object>
        {
            { 5, 3 },
            { 6, 1 },
            { 7, 1 }
        }));
        accumulator.Add(new EventPacket((short) EventCodes.HarvestStart, []));
        accumulator.Add(new RequestPacket((short) OperationCodes.HarvestStart, []));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.Session.FameGained.Should().Be(2);
        snapshot.Session.SilverGained.Should().Be(3);
        snapshot.Session.SilverLooted.Should().Be(4);
        snapshot.Session.ItemsLooted.Should().Be(2);
        snapshot.Session.LootObjectsSeen.Should().Be(1);
        snapshot.Session.HarvestedResources.Should().Be(5);
        snapshot.Session.HarvestedStandardResources.Should().Be(3);
        snapshot.Session.HarvestedBonusResources.Should().Be(1);
        snapshot.Session.HarvestedPremiumResources.Should().Be(1);
        snapshot.Session.HarvestFinishedActions.Should().Be(1);
        snapshot.Session.HarvestStartedActions.Should().Be(2);
    }

    [Test]
    public void CreateSnapshot_PreservesOnlyLocalRichGatheringEvents()
    {
        var gatheredAt =
            new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, "T6_STEPPE_RED" },
                { 65, "fixture-cluster" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.HarvestFinished,
            new Dictionary<byte, object>
            {
                { 0, 9999L },
                { 3, 420L },
                { 4, 2715 },
                { 5, 50 },
                { 6, 10 },
                { 7, 25 }
            }), gatheredAt.AddSeconds(-1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.HarvestFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 3, 420L },
                { 4, 2715 },
                { 5, 3 },
                { 6, 1 },
                { 7, 2 },
                { 8, 7 }
            }), gatheredAt);

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestGatheringEventSequence.Should().Be(1);
        snapshot.GatheringEvents.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new TrackingGatheringEvent(
                1,
                gatheredAt,
                1562,
                420,
                2715,
                3,
                1,
                2,
                7,
                characterGuid,
                AlbionServerLocation.Europe,
                JoinZone(
                    "T6_STEPPE_RED",
                    "fixture-cluster"))
            {
                CaptureSequence = 3, CharacterLifecycleSequence = 1, LoginSequence = 1,
                Player = new("PlayerOne", AlbionServerLocation.Europe) { CharacterGuid = characterGuid, ObjectId = 1562 },
                SessionZone = JoinZone("T6_STEPPE_RED", "fixture-cluster"), CompletedAt = gatheredAt,
                RowTimestampUtc = gatheredAt, CompletedAtUtc = gatheredAt,
                Location = new("T6_STEPPE_RED", null, null, ["T6_STEPPE_RED"], false)
            });
    }

    [Test]
    public void CreateSnapshot_CapturesWindowsEstimatedMarketValuesAndPricesHarvests()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, Guid.NewGuid().ToByteArray() }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewEquipmentItem,
            new Dictionary<byte, object>
            {
                { 1, 2715 },
                { 4, 1_000_000L },
                { 6, 1 }
            }), observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewEquipmentItem,
            new Dictionary<byte, object>
            {
                { 1, 2715 },
                { 4, 2_000_000L },
                { 6, 2 }
            }), observedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewEquipmentItem,
            new Dictionary<byte, object>
            {
                { 1, 2715 },
                { 4, 10_000_000L },
                { 6, 5 }
            }), observedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.HarvestFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 3, 420L },
                { 4, 2715 },
                { 5, 3 }
            }), observedAt.AddSeconds(3));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestEstimatedMarketValueEventSequence.Should().Be(3);
        snapshot.EstimatedMarketValueEvents.Should().Equal(
            new TrackingEstimatedMarketValueEvent(
                1,
                observedAt,
                2715,
                1_000_000,
                TrackingItemQuality.Normal,
                AlbionServerLocation.Europe) { CaptureSequence = 2 },
            new TrackingEstimatedMarketValueEvent(
                2,
                observedAt.AddSeconds(1),
                2715,
                2_000_000,
                TrackingItemQuality.Good,
                AlbionServerLocation.Europe) { CaptureSequence = 3 },
            new TrackingEstimatedMarketValueEvent(
                3,
                observedAt.AddSeconds(2),
                2715,
                10_000_000,
                TrackingItemQuality.Masterpiece,
                AlbionServerLocation.Europe) { CaptureSequence = 4 });
        snapshot.GatheringEvents.Should().ContainSingle()
            .Which.EstimatedMarketValueInternal.Should().Be(2_000_000);
    }

    [Test]
    public void CreateSnapshot_DoesNotPriceGatheringFromAnotherServer()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewSimpleItem,
            new Dictionary<byte, object>
            {
                { 1, 2715 },
                { 4, 1_000_000L }
            }));
        accumulator.SetCurrentServer(AlbionServerLocation.America);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, Guid.NewGuid().ToByteArray() }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.HarvestFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 3, 420L },
                { 4, 2715 },
                { 5, 3 }
            }));

        accumulator.CreateSnapshot().GatheringEvents.Should()
            .ContainSingle()
            .Which.EstimatedMarketValueInternal.Should().Be(0);
    }

    [Test]
    public void CreateSnapshot_CorrelatesSuccessfulWindowsFishingSequence()
    {
        var startedAt =
            new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, characterGuid.ToByteArray() },
                { 8, "T6_STEPPE_RED" },
                { 65, "fixture-cluster" }
            }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.FishingStart,
            new Dictionary<byte, object>
            {
                { 0, 700L },
                { 2, 99 }
            }), startedAt);
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.FishingCatch,
            new Dictionary<byte, object>
            {
                { 0, 900L }
            }), startedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewSimpleItem,
            new Dictionary<byte, object>
            {
                { 0, 600L },
                { 1, 2717 },
                { 4, 800_000L }
            }), startedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.RewardGranted,
            new Dictionary<byte, object>
            {
                { 1, 2717 },
                { 3, 2 }
            }), startedAt.AddSeconds(3));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.FishingFinish,
            new Dictionary<byte, object>
            {
                { 1, true }
            }), startedAt.AddSeconds(4));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.FishingCancel,
            []), startedAt.AddSeconds(5));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.GatheringEvents.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new TrackingGatheringEvent(
                1,
                startedAt,
                -1,
                900,
                2717,
                2,
                0,
                0,
                0,
                characterGuid,
                AlbionServerLocation.Europe,
                JoinZone(
                    "T6_STEPPE_RED",
                    "fixture-cluster"),
                HasBeenFished: true,
                EstimatedMarketValueInternal: 800_000)
            {
                CaptureSequence = 7, CharacterLifecycleSequence = 1,
                SessionZone = JoinZone("T6_STEPPE_RED", "fixture-cluster"), CompletedAt = startedAt.AddSeconds(5),
                FishingStartedCaptureSequence = 2,
                RowTimestampUtc = startedAt, CompletedAtUtc = startedAt.AddSeconds(5),
                Location = new("T6_STEPPE_RED", null, null, ["T6_STEPPE_RED"], false),
                FishingCompletionSequence = 1, FishingItemOrdinal = 0
            });
    }

    [Test]
    public void CreateSnapshot_WithDashboardProgression_BuildsPortableSessionSummary()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateReSpecPoints, new Dictionary<byte, object>
        {
            { 0, new long[] { 0, 1_000_000L } },
            { 2, 50_000L },
            { 3, 120_000L }
        }));
        accumulator.Add(new EventPacket((short) EventCodes.MightAndFavorReceivedEvent, new Dictionary<byte, object>
        {
            { 1, 70_000L },
            { 4, 30_000L }
        }));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.Session.ReSpecGained.Should().Be(5);
        snapshot.Session.PaidSilverForReSpec.Should().Be(12);
        snapshot.Session.MightGained.Should().Be(7);
        snapshot.Session.FavorGained.Should().Be(3);
    }

    [Test]
    public void Add_WithClusterMapWorldAndMailPackets_ExtractsHostFacingObservations()
    {
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new RequestPacket((short) OperationCodes.SubscribeToCluster, []));
        accumulator.Add(new ResponsePacket((short) OperationCodes.GetClusterInstanceInfoForStaticCluster, []));
        accumulator.Add(new RequestPacket((short) OperationCodes.ExitEnterStart, []));
        accumulator.Add(new EventPacket((short) EventCodes.ClusterInfoUpdate, []));
        accumulator.Add(new EventPacket((short) EventCodes.NewLocationMarker, []));
        accumulator.Add(new EventPacket((short) EventCodes.RedZoneWorldEvent, []));
        accumulator.Add(new EventPacket((short) EventCodes.NewUnreadMails, []));

        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Cluster
                                                       && x.Name == "cluster_request");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Cluster
                                                       && x.Name == "cluster_response");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Cluster
                                                       && x.Name == "exit_enter_start_request");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Cluster
                                                       && x.Name == "cluster_info_updated");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Map
                                                       && x.Name == "location_marker_seen");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.World
                                                       && x.Name == "red_zone_world_event");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Mail
                                                       && x.Name == "unread_mail_seen");
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("cluster", true));
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("map", true));
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("world", true));
        accumulator.FeatureSignals.Should().ContainEquivalentOf(new TrackingFeatureSignal("mail", true));
    }

    [Test]
    public void Add_WithSessionQuestAndWorldPackets_ExtractsHostFacingObservations()
    {
        var accumulator = new TrackingPacketAccumulator();

        accumulator.Add(new RequestPacket((short) OperationCodes.LogoutStart, []));
        accumulator.Add(new RequestPacket((short) OperationCodes.LogoutCancel, []));
        accumulator.Add(new EventPacket((short) EventCodes.LogoutCancel, []));
        accumulator.Add(new EventPacket((short) EventCodes.QuestGiverQuestOffered, []));
        accumulator.Add(new RequestPacket((short) OperationCodes.RequestRedZoneEventStandings, []));
        accumulator.Add(new ResponsePacket((short) OperationCodes.RequestRedZoneEventStandings, []));

        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Entity
                                                       && x.Name == "logout_start_request");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Entity
                                                       && x.Name == "logout_cancel_request");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Entity
                                                       && x.Name == "logout_cancelled");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.Progression
                                                       && x.Name == "quest_offered");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.World
                                                       && x.Name == "red_zone_standings_request");
        accumulator.Observations.Should().Contain(x => x.Kind == TrackingObservationKind.World
                                                       && x.Name == "red_zone_standings_response");
    }

    [Test]
    public void CreateSnapshot_PreservesOrderedDashboardEventTimestamps()
    {
        var startedAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 20_000L }
        }), startedAt.AddSeconds(2), startedAt.AddSeconds(2));
        accumulator.Add(
            new ResponsePacket((short) OperationCodes.Join, []),
            startedAt.AddSeconds(3), startedAt.AddSeconds(3));

        var snapshot = accumulator.CreateSnapshot(startedAt.AddSeconds(4));

        snapshot.LatestSessionEventSequence.Should().Be(2);
        snapshot.SessionEvents.Should().BeEquivalentTo(new[] {
            new TrackingSessionEvent(
                1,
                startedAt.AddSeconds(2),
                TrackingSessionEventKind.ValueGained,
                TrackingSessionValueKind.Fame,
                2) { CaptureSequence = 1, ReceivedAtUtc = startedAt.AddSeconds(2), CityFaction = 0,
                    AfterDungeonEventSequence = 0,
                    DashboardLocation = new(false, null, null, null, [], false, null, false) },
            new TrackingSessionEvent(
                2,
                startedAt.AddSeconds(3),
                TrackingSessionEventKind.MapChanged) { CaptureSequence = 2, ReceivedAtUtc = startedAt.AddSeconds(3), CityFaction = 0,
                    AfterDungeonEventSequence = 0,
                    DashboardLocation = new(false, null, null, null, [null], false,
                        new(null, null, new("", "")), true) { EnteredAtUtc = startedAt.AddSeconds(3) } }
            }, options => options.WithStrictOrdering());
    }

    [Test]
    public void CreateSnapshot_PreservesOrderedDungeonDetailsAtEventTime()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, "T6_FOREST" },
                { 65, "T5_FOREST" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewRandomDungeonExit,
            new Dictionary<byte, object>
            {
                { 0, 200 },
                { 1, new float[] { 12.5f, -8.25f } },
                { 9, 3 },
                { 10, false }
            }),
            observedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewMob,
            new Dictionary<byte, object>
            {
                { 0, 300L },
                { 1, 42 },
                { 14, 1_250d }
            }),
            observedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewLootChest,
            new Dictionary<byte, object>
            {
                { 0, 400 },
                { 3, "KEEPER_SOLO_BOSS_BOOKCHEST_RARE" }
            }),
            observedAt.AddSeconds(3));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewShrine,
            new Dictionary<byte, object>
            {
                { 0, 500 },
                { 3, "GENERAL_SHRINE_COMBAT_BUFF" }
            }),
            observedAt.AddSeconds(4));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewHellDungeonRoomShrineObject,
            new Dictionary<byte, object>
            {
                { 0, 600 },
                { 4, "HD_DEMON_CHEST_STANDARD" }
            }),
            observedAt.AddSeconds(4.5));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateLootChest,
            new Dictionary<byte, object>
            {
                { 0, 400 },
                { 3, characterGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(5));

        var snapshot = accumulator.CreateSnapshot(observedAt.AddSeconds(6));

        snapshot.LatestDungeonEventSequence.Should().Be(6);
        snapshot.DungeonEvents.Select(dungeonEvent => dungeonEvent.Kind)
            .Should().Equal(
                TrackingDungeonEventKind.RandomDungeonExitDiscovered,
                TrackingDungeonEventKind.MobDiscovered,
                TrackingDungeonEventKind.PointOfInterestDiscovered,
                TrackingDungeonEventKind.PointOfInterestDiscovered,
                TrackingDungeonEventKind.PointOfInterestDiscovered,
                TrackingDungeonEventKind.PointOfInterestOpened);
        // NewMob's raw Dashboard evidence precedes its dungeon path;
        // its own dungeon prefix excludes that current discovery.
        snapshot.DungeonEvents.Select(x => x.AfterSessionEventSequence).Should().Equal(1, 2, 2, 2, 2, 2);
        snapshot.SessionEvents.Single(x => x.DashboardMobs is not null).AfterDungeonEventSequence.Should().Be(1);
        snapshot.DungeonEvents.Should().OnlyContain(dungeonEvent =>
            dungeonEvent.Zone
            == JoinZone("T6_FOREST", "T5_FOREST")
            && dungeonEvent.CharacterGuid == characterGuid
            && dungeonEvent.Server == AlbionServerLocation.Europe);
        snapshot.DungeonEvents[0].Should().BeEquivalentTo(
            new TrackingDungeonEvent(
                1,
                observedAt.AddSeconds(1),
                TrackingDungeonEventKind.RandomDungeonExitDiscovered,
                1)
            {
                CaptureSequence = 2,
                Zone = JoinZone(
                    "T6_FOREST",
                    "T5_FOREST"),
                CharacterGuid = characterGuid,
                Server = AlbionServerLocation.Europe,
                ObjectId = 200,
                SourceExitPosition =
                    new TrackingWorldPosition(12.5f, -8.25f),
                Level = 3,
                IsAlreadyEntered = false
            });
        snapshot.DungeonEvents[1].MobIndex.Should().Be(42);
        snapshot.DungeonEvents[1].HitPointsMax.Should().Be(1_250);
        snapshot.DungeonEvents[2].UniqueName.Should()
            .Be("KEEPER_SOLO_BOSS_BOOKCHEST_RARE");
        snapshot.DungeonEvents[4].UniqueName.Should()
            .Be("HD_DEMON_CHEST_STANDARD");
        snapshot.DungeonEvents[5].OpenedByParty.Should().BeTrue();
        snapshot.DungeonEvents[5].AllowedToOpen.Should()
            .Equal(characterGuid);
    }

    [Test]
    public void CreateSnapshot_PreservesSelfContainedDungeonRunState()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 12, 30, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var mapGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, $"@MISTS@{mapGuid}" },
                { 65, "T6_MISTS" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.Died,
            new Dictionary<byte, object>
            {
                { 2, "Opponent" },
                { 10, "PlayerOne" },
                { 11, "Local Guild" }
            }),
            observedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewExpeditionCheckPoint,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                { 2, (short) 2 }
            }),
            observedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateStanding,
            new Dictionary<byte, object>
            {
                { 0, 11_575_080L }
            }),
            observedAt.AddSeconds(3));

        var snapshot = accumulator.CreateSnapshot(observedAt.AddSeconds(4));

        snapshot.LatestDungeonEventSequence.Should().Be(3);
        snapshot.DungeonEvents.Select(dungeonEvent => dungeonEvent.Kind)
            .Should().Equal(
                TrackingDungeonEventKind.PlayerDied,
                TrackingDungeonEventKind.ExpeditionCheckPointUpdated,
                TrackingDungeonEventKind.BrecilienStandingGained);
        // Died's dungeon path precedes its new raw Dashboard Combat event;
        // later dungeon packets see that event in their session prefix.
        snapshot.DungeonEvents.Select(x => x.AfterSessionEventSequence).Should().Equal(1, 2, 2);
        snapshot.SessionEvents.Single(x => x.DashboardCombat is not null).AfterDungeonEventSequence.Should().Be(1);
        snapshot.DungeonEvents.Should().OnlyContain(dungeonEvent =>
            dungeonEvent.Zone
                == JoinZone(
                    $"@MISTS@{mapGuid}",
                    "T6_MISTS")
            && dungeonEvent.CharacterGuid == characterGuid
            && dungeonEvent.Server == AlbionServerLocation.Europe);
        snapshot.DungeonEvents[0].Should().Match<
            TrackingDungeonEvent>(dungeonEvent =>
            dungeonEvent.LocalPlayerName == "PlayerOne"
            && dungeonEvent.DiedName == "Opponent"
            && dungeonEvent.KilledBy == "PlayerOne"
            && dungeonEvent.KilledByGuild == "Local Guild");
        snapshot.DungeonEvents[1].ObjectId.Should().Be(200);
        snapshot.DungeonEvents[1].CheckPointStatus.Should()
            .Be(TrackingDungeonCheckPointStatus.Done);
        snapshot.DungeonEvents[2].StandingPointsInternal.Should()
            .Be(11_575_080);
    }

    [Test]
    public void CreateSnapshot_CorrelatesOnlyLocalCurrentContainerLoot()
    {
        var observedAt =
            new DateTimeOffset(2026, 7, 30, 13, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var interactGuid = Guid.NewGuid();
        var otherInteractGuid = Guid.NewGuid();
        var containerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, "T6_FOREST" },
                { 54, interactGuid.ToByteArray() },
                { 65, "T5_FOREST" }
            }),
            observedAt);

        var itemEventCodes = new[]
        {
            EventCodes.NewSimpleItem,
            EventCodes.NewEquipmentItem,
            EventCodes.NewFurnitureItem,
            EventCodes.NewJournalItem,
            EventCodes.NewKillTrophyItem,
            EventCodes.NewLaborerItem
        };
        for (var index = 0; index < itemEventCodes.Length; index++)
        {
            accumulator.Add(new EventPacket(
                (short) itemEventCodes[index],
                new Dictionary<byte, object>
                {
                    { 0, 700L + index },
                    { 1, 2_000 + index },
                    { 2, 2 + index },
                    { 4, 1_250_000L + index }
                }),
                observedAt.AddSeconds(index + 1));
        }

        accumulator.Add(new EventPacket(
            (short) EventCodes.AttachItemContainer,
            new Dictionary<byte, object>
            {
                { 0, 400L },
                { 1, containerGuid.ToByteArray() },
                { 3, new long[] { 700, 701, 702, 703, 704, 705 } }
            }),
            observedAt.AddSeconds(7));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 0 },
                { 1, containerGuid.ToByteArray() },
                { 4, otherInteractGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(8));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveGivenItems,
            new Dictionary<byte, object>
            {
                { 0, containerGuid.ToByteArray() },
                { 2, interactGuid.ToByteArray() },
                { 4, new long[] { 700, 701, 702, 703, 704, 705, 705, 999 } }
            }),
            observedAt.AddSeconds(9));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 1 },
                { 1, containerGuid.ToByteArray() },
                { 4, interactGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(10));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestDungeonEventSequence.Should().Be(7);
        snapshot.DungeonEvents.Should().HaveCount(7);
        snapshot.DungeonEvents.Should().OnlyContain(dungeonEvent =>
            dungeonEvent.Kind
                == TrackingDungeonEventKind.LocalPlayerLootedItem
            && dungeonEvent.AfterSessionEventSequence == 1
            && dungeonEvent.Zone
                == JoinZone("T6_FOREST", "T5_FOREST")
            && dungeonEvent.CharacterGuid == characterGuid
            && dungeonEvent.Server == AlbionServerLocation.Europe
            && dungeonEvent.ContainerObjectId == 400
            && dungeonEvent.ContainerGuid == containerGuid);
        snapshot.DungeonEvents.Take(6)
            .Select(dungeonEvent => dungeonEvent.ObjectId)
            .Should().Equal(700, 701, 702, 703, 704, 705);
        snapshot.DungeonEvents[0].Should().BeEquivalentTo(
            new TrackingDungeonEvent(
                1,
                observedAt.AddSeconds(9),
                TrackingDungeonEventKind.LocalPlayerLootedItem,
                1)
            {
                CaptureSequence = 10,
                Zone = JoinZone(
                    "T6_FOREST",
                    "T5_FOREST"),
                CharacterGuid = characterGuid,
                Server = AlbionServerLocation.Europe,
                ObjectId = 700,
                ContainerObjectId = 400,
                ContainerGuid = containerGuid,
                ItemIndex = 2_000,
                Quantity = 2,
                EstimatedMarketValueInternal = 1_250_000,
                ItemDiscoveredAt = observedAt.AddSeconds(1)
            });
        snapshot.DungeonEvents[^1].ObjectId.Should().Be(701);
        snapshot.DungeonEvents[^1].ItemDiscoveredAt.Should()
            .Be(observedAt.AddSeconds(2));

        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, "T6_FOREST" },
                { 54, interactGuid.ToByteArray() },
                { 65, "T5_FOREST" }
            }),
            observedAt.AddSeconds(11));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 0 },
                { 1, containerGuid.ToByteArray() },
                { 4, interactGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(12));

        accumulator.CreateSnapshot().DungeonEvents.Should().HaveCount(7);
    }

    [Test]
    public void CreateSnapshot_SuppressesLootOutsideRecognizedDungeon()
    {
        var interactGuid = Guid.NewGuid();
        var containerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator(_ => false);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 2, "PlayerOne" },
                { 8, "T6_FOREST" },
                { 54, interactGuid.ToByteArray() }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewSimpleItem,
            new Dictionary<byte, object>
            {
                { 0, 700L },
                { 1, 2_000 },
                { 2, 2 },
                { 4, 1_250_000L }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.AttachItemContainer,
            new Dictionary<byte, object>
            {
                { 0, 400L },
                { 1, containerGuid.ToByteArray() },
                { 3, new long[] { 700 } }
            }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 0 },
                { 1, containerGuid.ToByteArray() },
                { 4, interactGuid.ToByteArray() }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.Died,
            new Dictionary<byte, object>
            {
                { 2, "PlayerOne" },
                { 10, "Opponent" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewExpeditionCheckPoint,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                { 2, (short) 1 }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateStanding,
            new Dictionary<byte, object>
            {
                { 0, 10_000L }
            }));

        accumulator.CreateSnapshot().DungeonEvents.Should().BeEmpty();
    }

    [Test]
    public void CreateSnapshot_RetainsLatestBoundedDungeonEvents()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 8, "T6_FOREST" },
                { 65, "T5_FOREST" }
            }));

        for (var index = 1; index <= 8_193; index++)
        {
            accumulator.Add(new EventPacket(
                (short) EventCodes.NewMob,
                new Dictionary<byte, object>
                {
                    { 0, (long) index },
                    { 1, 42 }
                }));
        }

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestDungeonEventSequence.Should().Be(8_193);
        snapshot.DungeonEvents.Should().HaveCount(8_192);
        snapshot.DungeonEvents[0].Sequence.Should().Be(2);
        snapshot.DungeonEvents[^1].Sequence.Should().Be(8_193);
    }

    [Test]
    public void CreateSnapshot_RetainsZoneIdentityAndTransitionBaseline()
    {
        var startedAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var transitionAt = startedAt.AddSeconds(10);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 1_000_000L }
        }), startedAt);
        accumulator.Add(
            new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
            {
                { 8, "T5_FOREST_RED" },
                { 64, new float[] { 12.5f, -8.25f } },
                { 65, "1001" }
            }),
            transitionAt);
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 250_000L }
        }), transitionAt.AddSeconds(5));

        var snapshot = accumulator.CreateSnapshot(startedAt.AddHours(2));

        snapshot.SessionEvents.Should().BeEmpty();
        snapshot.CurrentZone.Should().Be(JoinZone(
            "T5_FOREST_RED",
            "1001") with
        {
            SourceExitPosition =
                new TrackingWorldPosition(12.5f, -8.25f)
        });
        snapshot.LatestZoneTransition.Should().NotBeNull();
        snapshot.LatestZoneTransition.Sequence.Should().Be(2);
        snapshot.LatestZoneTransition.ObservedAt.Should().Be(transitionAt);
        snapshot.LatestZoneTransition.Zone.Should().Be(snapshot.CurrentZone);
        snapshot.LatestZoneTransition.Baseline.FameGained.Should().Be(100);
        snapshot.Session.FameGained.Should().Be(125);
    }

    [Test]
    public void Add_WithMultipleJoins_PreservesLatestTransition()
    {
        var startedAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 1_000_000L }
        }), startedAt);
        var first = new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            { 8, "T5_FOREST_RED" },
            { 65, "1001" }
        });
        var second = new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            { 8, "T6_STEPPE_RED" },
            { 65, "2001" }
        });

        accumulator.Add(first, startedAt.AddSeconds(1));
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 250_000L }
        }), startedAt.AddSeconds(2));
        accumulator.Add(second, startedAt.AddSeconds(3));
        var snapshot = accumulator.CreateSnapshot(startedAt.AddSeconds(4));

        snapshot.LatestSessionEventSequence.Should().Be(4);
        snapshot.SessionEvents.Should().Contain(x =>
            x.Kind == TrackingSessionEventKind.MapChanged
            && x.Zone == JoinZone("T5_FOREST_RED", "1001"));
        snapshot.CurrentZone.Should().Be(JoinZone("T6_STEPPE_RED", "2001"));
        snapshot.LatestZoneTransition.Sequence.Should().Be(4);
        snapshot.LatestZoneTransition.Baseline.FameGained.Should().Be(125);
    }

    [Test]
    public void CreateSnapshot_DropsDashboardEventsOutsideRateWindowButKeepsSequence()
    {
        var startedAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 20_000L }
        }), startedAt);

        var snapshot = accumulator.CreateSnapshot(startedAt.AddHours(1).AddSeconds(1));

        snapshot.SessionEvents.Should().BeEmpty();
        snapshot.LatestSessionEventSequence.Should().Be(1);
        snapshot.Session.FameGained.Should().Be(2);
    }

    [Test]
    public void CreateSnapshot_CorrelatesAndDeduplicatesOpenedChests()
    {
        var openedAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var playerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewLootChest,
            new Dictionary<byte, object>
            {
                { 0, 4769 },
                { 3, "KEEPER_SOLO_BOOKCHEST_STANDARD" }
            }));
        var update = new EventPacket(
            (short) EventCodes.UpdateLootChest,
            new Dictionary<byte, object>
            {
                { 0, 4769 },
                { 3, playerGuid.ToByteArray() }
            });

        accumulator.Add(update, openedAt);
        accumulator.Add(update, openedAt.AddSeconds(1));
        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestChestEventSequence.Should().Be(1);
        snapshot.ChestEvents.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new TrackingChestOpenedEvent(
                1,
                openedAt,
                4769,
                "KEEPER_SOLO_BOOKCHEST_STANDARD",
                new[] { playerGuid }));
    }

    [Test]
    public void CreateSnapshot_PreservesFactionHistoryValuesWithPlayerIdentity()
    {
        var observedAt = new DateTimeOffset(
            2026,
            7,
            29,
            12,
            0,
            0,
            TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateFactionStanding,
            new Dictionary<byte, object> { { 1, 150_000L } }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateCurrency,
            new Dictionary<byte, object> { { 3, 70_000L } }),
            observedAt.AddSeconds(1));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.Session.FactionFameGained.Should().Be(15);
        snapshot.Session.FactionPointsGained.Should().Be(7);
        snapshot.SessionEvents.Should().Contain(x =>
            x.ValueKind == TrackingSessionValueKind.FactionFame
            && x.Value == 15
            && x.CharacterGuid == characterGuid
            && x.Server == AlbionServerLocation.Europe);
        snapshot.SessionEvents.Should().Contain(x =>
            x.ValueKind == TrackingSessionValueKind.FactionPoints
            && x.Value == 7
            && x.CharacterGuid == characterGuid
            && x.Server == AlbionServerLocation.Europe);
    }

    [Test]
    public void CreateSnapshot_JoinPreservesPlayerGuidAndClearsUnresolvedChests()
    {
        var characterGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewLootChest,
            new Dictionary<byte, object>
            {
                { 0, 4769 },
                { 3, "KEEPER_SOLO_BOOKCHEST_STANDARD" }
            }));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateLootChest,
            new Dictionary<byte, object>
            {
                { 0, 4769 },
                { 3, characterGuid.ToByteArray() }
            }));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.CurrentPlayer.Should().Be(new TrackingPlayerIdentity(
            "PlayerOne",
            AlbionServerLocation.Europe)
        {
            CharacterGuid = characterGuid,
            ObjectId = 1562
        });
        snapshot.ChestEvents.Should().BeEmpty();
    }

    [Test]
    public void CreateSnapshot_CorrelatesConfirmedLocalRepairCosts()
    {
        var paidAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" }
            }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.RegisterToObject,
            new Dictionary<byte, object> { { 0, 442L } }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.ActionOnBuildingStart,
            new Dictionary<byte, object>
            {
                { 1, 442L },
                { 2, 2 },
                { 4, 530_000L }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.ActionOnBuildingFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 2, 442L },
                { 4, 2 }
            }), paidAt);

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestRepairCostEventSequence.Should().Be(1);
        snapshot.RepairCostEvents.Should().ContainSingle()
            .Which.Should().Be(new TrackingRepairCostEvent(
                1,
                paidAt,
                53,
                characterGuid,
                AlbionServerLocation.Europe));
    }

    [Test]
    public void CreateSnapshot_RejectsRepairWithoutMatchingWindowsState()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 1, Guid.NewGuid().ToByteArray() },
                { 2, "PlayerOne" }
            }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.RegisterToObject,
            new Dictionary<byte, object> { { 0, 442L } }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.ActionOnBuildingStart,
            new Dictionary<byte, object>
            {
                { 1, 442L },
                { 4, 530_000L }
            }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.ActionOnBuildingFinished,
            new Dictionary<byte, object>
            {
                { 0, 9999L },
                { 2, 442L },
                { 4, 2 }
            }));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.UnRegisterFromObject,
            new Dictionary<byte, object> { { 0, 442L } }));
        accumulator.Add(new EventPacket(
            (short) EventCodes.ActionOnBuildingFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 2, 442L },
                { 4, 2 }
            }));

        accumulator.CreateSnapshot().RepairCostEvents.Should().BeEmpty();
    }

    [Test]
    public void CreateSnapshot_PreservesSelfContainedLoggingEvents()
    {
        var observedAt =
            new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var opponentGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, "T6_FOREST" },
                { 58, "Local Guild" },
                { 65, "T5_FOREST" },
                { 79, "Local Alliance" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewCharacter,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                { 1, "Opponent" },
                { 7, opponentGuid.ToByteArray() },
                { 8, "Opponent Guild" }
            }),
            observedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateFame,
            new Dictionary<byte, object>
            {
                { 1, 10_000_000L },
                { 2, 200_000L },
                { 3, 150_000L },
                { 5, true },
                { 10, 25_000L },
                { 17, 0.1f }
            }),
            observedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.TakeSilver,
            new Dictionary<byte, object>
            {
                { 0, 100L },
                { 2, 300L },
                { 3, 500_000L },
                { 4, 15_000L },
                { 5, 25_000L },
                { 6, 5_000L },
                { 7, true },
                { 8, 15_000L }
            }),
            observedAt.AddSeconds(3));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateFactionStanding,
            new Dictionary<byte, object>
            {
                { 0, 2 },
                { 1, 300_000L },
                { 2, 150_000L },
                { 3, 2_000_000L }
            }),
            observedAt.AddSeconds(4));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateCurrency,
            new Dictionary<byte, object>
            {
                { 2, 3 },
                { 3, 400_000L },
                { 4, 200_000L },
                { 6, 50_000L },
                { 8, 100_000L },
                { 9, 3_000_000L }
            }),
            observedAt.AddSeconds(5));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewSimpleItem,
            new Dictionary<byte, object>
            {
                { 0, 500L },
                { 1, 2715 },
                { 2, 2 },
                { 4, 1_250_000L }
            }),
            observedAt.AddSeconds(5.5));
        accumulator.Add(new EventPacket(
            (short) EventCodes.OtherGrabbedLoot,
            new Dictionary<byte, object>
            {
                { 1, "Opponent" },
                { 2, "PlayerOne" },
                { 3, false },
                { 4, 2715 },
                { 5, 2 }
            }),
            observedAt.AddSeconds(6));
        accumulator.Add(new EventPacket(
            (short) EventCodes.Died,
            new Dictionary<byte, object>
            {
                { 2, "Opponent" },
                { 3, "Opponent Guild" },
                { 10, "PlayerOne" },
                { 11, "Local Guild" }
            }),
            observedAt.AddSeconds(7));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestLoggingEventSequence.Should().Be(6);
        snapshot.LoggingEvents.Select(loggingEvent => loggingEvent.Kind)
            .Should().Equal(
                TrackingLoggingEventKind.Fame,
                TrackingLoggingEventKind.Silver,
                TrackingLoggingEventKind.FactionStanding,
                TrackingLoggingEventKind.FactionPoints,
                TrackingLoggingEventKind.Loot,
                TrackingLoggingEventKind.Kill);
        snapshot.LoggingEvents.Should().OnlyContain(loggingEvent =>
            loggingEvent.Zone
            == JoinZone("T6_FOREST", "T5_FOREST")
            && loggingEvent.CharacterGuid == characterGuid
            && loggingEvent.CharacterName == "PlayerOne"
            && loggingEvent.Server == AlbionServerLocation.Europe);

        var fame = snapshot.LoggingEvents[0];
        fame.Should().Match<TrackingLoggingEvent>(loggingEvent =>
            loggingEvent.TotalValueInternal == 10_000_000
            && loggingEvent.GainedValueInternal == 200_000
            && loggingEvent.ZoneValueInternal == 150_000
            && loggingEvent.PremiumValueInternal == 100_000
            && loggingEvent.SatchelValueInternal == 25_000
            && loggingEvent.IsPremium
            && loggingEvent.IsBonusFactorActive);
        fame.BonusFactorPercent.Should().BeApproximately(10d, 0.0001d);

        snapshot.LoggingEvents[1].Should().Match<TrackingLoggingEvent>(
            loggingEvent =>
                loggingEvent.ObjectId == 100
                && loggingEvent.TargetObjectId == 300
                && loggingEvent.GainedValueInternal == 500_000
                && loggingEvent.GuildTaxInternal == 25_000
                && loggingEvent.ClusterTaxInternal == 5_000
                && loggingEvent.SilverPacketTaxes == new SilverTaxAmounts(15_000, 25_000, 5_000)
                && loggingEvent.MultiplierInternal == 15_000
                && loggingEvent.IsLocalPlayerAction
                && loggingEvent.IsPartyPlayerAction);
        snapshot.LoggingEvents[2].Should().Match<TrackingLoggingEvent>(
            loggingEvent =>
                loggingEvent.CityFaction == 2
                && loggingEvent.GainedValueInternal == 300_000
                && loggingEvent.PremiumValueInternal == 150_000);
        snapshot.LoggingEvents[3].Should().Match<TrackingLoggingEvent>(
            loggingEvent =>
                loggingEvent.CityFaction == 3
                && loggingEvent.RankValueInternal == 200_000
                && loggingEvent.PopulationBonusInternal == 50_000
                && loggingEvent.RankPremiumValueInternal == 100_000
                && loggingEvent.PremiumValueInternal == 0);

        snapshot.LoggingEvents[4].Should().Match<TrackingLoggingEvent>(
            loggingEvent =>
                loggingEvent.ItemIndex == 2715
                && loggingEvent.Quantity == 2
                && loggingEvent.EstimatedMarketValueInternal == 1_250_000
                && loggingEvent.LootedByName == "PlayerOne"
                && loggingEvent.LootedByGuild == "Local Guild"
                && loggingEvent.LootedByAlliance == "Local Alliance"
                && loggingEvent.LootedByParty
                && loggingEvent.LootedFromName == "Opponent"
                && loggingEvent.LootedFromGuild == "Opponent Guild"
                && !loggingEvent.LootedFromParty
                && !loggingEvent.IsSilverLoot
                && !loggingEvent.IsLootedFromMob);
        snapshot.LoggingEvents[5].Should().Match<TrackingLoggingEvent>(
            loggingEvent =>
                loggingEvent.DiedName == "Opponent"
                && loggingEvent.DiedGuild == "Opponent Guild"
                && loggingEvent.KilledBy == "PlayerOne"
                && loggingEvent.KilledByGuild == "Local Guild");
    }

    [Test]
    public void CreateSnapshot_RetainsLatestBoundedLoggingEvents()
    {
        var accumulator = new TrackingPacketAccumulator();
        for (var index = 0; index < 8_193; index++)
        {
            accumulator.Add(new EventPacket(
                (short) EventCodes.Died,
                new Dictionary<byte, object>
                {
                    { 2, $"Died {index}" },
                    { 10, "Killer" }
                }));
        }

        var snapshot = accumulator.CreateSnapshot();

        snapshot.LatestLoggingEventSequence.Should().Be(8_193);
        snapshot.LoggingEvents.Should().HaveCount(8_192);
        snapshot.LoggingEvents[0].Sequence.Should().Be(2);
        snapshot.LoggingEvents[^1].Sequence.Should().Be(8_193);
    }

    [Test]
    public void CreateSnapshot_CorrelatesLocalLootForLoggingOnAnyMap()
    {
        var observedAt =
            new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.NewGuid();
        var interactGuid = Guid.NewGuid();
        var otherInteractGuid = Guid.NewGuid();
        var containerGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator(_ => false);
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 1, characterGuid.ToByteArray() },
                { 2, "PlayerOne" },
                { 8, "T6_FOREST" },
                { 54, interactGuid.ToByteArray() },
                { 58, "Local Guild" },
                { 65, "T5_FOREST" },
                { 79, "Local Alliance" }
            }),
            observedAt);
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewLoot,
            new Dictionary<byte, object>
            {
                { 0, 400L },
                { 3, "@MOB_KEEPER" }
            }),
            observedAt.AddSeconds(1));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewSimpleItem,
            new Dictionary<byte, object>
            {
                { 0, 700L },
                { 1, 2_000 },
                { 2, 3 },
                { 4, 1_250_000L }
            }),
            observedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.AttachItemContainer,
            new Dictionary<byte, object>
            {
                { 0, 400L },
                { 1, containerGuid.ToByteArray() },
                { 3, new long[] { 700 } }
            }),
            observedAt.AddSeconds(3));

        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 0 },
                { 1, containerGuid.ToByteArray() },
                { 4, otherInteractGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(4));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveGivenItems,
            new Dictionary<byte, object>
            {
                { 0, containerGuid.ToByteArray() },
                { 2, interactGuid.ToByteArray() },
                { 4, new long[] { 700, 700, 999 } }
            }),
            observedAt.AddSeconds(5));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.DungeonEvents.Should().BeEmpty();
        snapshot.LatestLoggingEventSequence.Should().Be(1);
        snapshot.LoggingEvents.Should().ContainSingle();
        snapshot.LoggingEvents[0].Should().BeEquivalentTo(
            new TrackingLoggingEvent(
                1,
                observedAt.AddSeconds(5),
                TrackingLoggingEventKind.Loot)
            {
                Zone = JoinZone("T6_FOREST", "T5_FOREST"),
                CharacterGuid = characterGuid,
                CharacterName = "PlayerOne",
                Server = AlbionServerLocation.Europe,
                ObjectId = 700,
                ItemIndex = 2_000,
                Quantity = 3,
                EstimatedMarketValueInternal = 1_250_000,
                IsLootedFromMob = true,
                LootedByName = "PlayerOne",
                LootedByGuild = "Local Guild",
                LootedByAlliance = "Local Alliance",
                LootedFromName = "MOB"
            });

        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.Join,
            new Dictionary<byte, object>
            {
                { 2, "PlayerOne" },
                { 8, "T7_FOREST" },
                { 54, interactGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(6));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 0 },
                { 1, containerGuid.ToByteArray() },
                { 4, interactGuid.ToByteArray() }
            }),
            observedAt.AddSeconds(7));

        accumulator.CreateSnapshot().LoggingEvents.Should().ContainSingle();
    }

    private static TrackingZoneIdentity JoinZone(string mapIndex, string source)
        => new(mapIndex, source)
        {
            JoinParentClusters = new TrackingJoinParentClusters(source, string.Empty)
        };
}
