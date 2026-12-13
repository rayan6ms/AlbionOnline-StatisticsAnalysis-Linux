using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DungeonSessionServiceTests
{
    [TestCase("@RANDOMDUNGEON@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.RandomDungeon)]
    [TestCase("@CORRUPTEDDUNGEON@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.CorruptedDungeon)]
    [TestCase("@HELLCLUSTER@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.HellGate)]
    [TestCase("@EXPEDITION@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.Expedition)]
    [TestCase("@MISTS@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.Mists)]
    [TestCase("@MISTSDUNGEON@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.MistsDungeon)]
    [TestCase("@HELLDUNGEON@7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf",
        DungeonSessionMapType.AbyssalDepths)]
    public void Classifier_MapsWindowsSpecialClusters(
        string mapIndex,
        DungeonSessionMapType expected)
    {
        DungeonSessionClassifier.GetMapType(mapIndex)
            .Should().Be(expected);
        DungeonSessionClassifier.GetMapGuid(mapIndex)
            .Should().Be(
                Guid.Parse(
                    "7b1c29c4-335b-4ae2-82ec-7b089ed1b0cf"));
    }

    [Test]
    public void Classifier_PreservesWindowsIslandAndHideoutGuidRules()
    {
        var islandGuid = Guid.NewGuid();
        var hideoutGuid = Guid.NewGuid();

        DungeonSessionClassifier.GetMapGuid(
                $"owner@@ISLAND@{islandGuid}")
            .Should().Be(islandGuid);
        DungeonSessionClassifier.GetMapGuid(
                $"@HIDEOUT@2306@{hideoutGuid}")
            .Should().Be(hideoutGuid);
        DungeonSessionClassifier.GetMapGuid("4001")
            .Should().BeNull();
    }

    [TestCase("T6_SOLO_RANDOM_DUNGEON", DungeonSessionMode.Solo)]
    [TestCase("T8_VETERAN_RANDOM_DUNGEON", DungeonSessionMode.Standard)]
    [TestCase("T8_AVALON_RANDOM_DUNGEON", DungeonSessionMode.Avalon)]
    [TestCase("HELL_STD_PVE", DungeonSessionMode.HellGate)]
    [TestCase("CORRUPTED_DUNGEON", DungeonSessionMode.Corrupted)]
    [TestCase("HD_SHRINE_WRATH_BUFF", DungeonSessionMode.AbyssalDepths)]
    public void Classifier_PreservesWindowsRandomDungeonModePriority(
        string value,
        DungeonSessionMode expected)
    {
        DungeonSessionClassifier.GetRandomDungeonMode(value)
            .Should().Be(expected);
    }

    [Test]
    public void Classifier_PreservesWindowsPointOfInterestRules()
    {
        const string bossBookChest =
            "KEEPER_SOLO_BOSS_BOOKCHEST_RARE";
        const string combatShrine =
            "GENERAL_SHRINE_COMBAT_BUFF_STANDARD";

        DungeonSessionClassifier.GetFaction(bossBookChest)
            .Should().Be(DungeonSessionFaction.Keeper);
        DungeonSessionClassifier.GetPointOfInterestType(bossBookChest)
            .Should().Be(DungeonSessionPointOfInterestType.BookChest);
        DungeonSessionClassifier.GetChestRarity(bossBookChest)
            .Should().Be(DungeonSessionTreasureRarity.Rare);
        DungeonSessionClassifier.IsBossChest(bossBookChest)
            .Should().BeTrue();
        DungeonSessionClassifier.GetPointOfInterestType(combatShrine)
            .Should().Be(DungeonSessionPointOfInterestType.CombatShrine);
        DungeonSessionClassifier.GetShrineBuff(combatShrine)
            .Should().Be(DungeonSessionShrineBuff.Combat);
        DungeonSessionClassifier.GetShrineType(combatShrine)
            .Should().Be(DungeonSessionShrineType.Standard);
        DungeonSessionClassifier.IsBossChest(
                "KEEPER_BOSS_BUFF_STANDARD")
            .Should().BeFalse();
    }

    [TestCase("SAFEAREA", DungeonSessionClusterType.SafeArea)]
    [TestCase("OPENWORLD_YELLOW", DungeonSessionClusterType.Yellow)]
    [TestCase("OPENWORLD_RED", DungeonSessionClusterType.Red)]
    [TestCase("OPENWORLD_BLACK", DungeonSessionClusterType.Black)]
    [TestCase("TUNNEL_ROYAL", DungeonSessionClusterType.Black)]
    [TestCase("EXPEDITION_CITY", DungeonSessionClusterType.Expedition)]
    [TestCase("CORRUPTED", DungeonSessionClusterType.Corrupted)]
    public void Classifier_PreservesWindowsClusterTypePriority(
        string type,
        DungeonSessionClusterType expected)
    {
        var catalog = new WorldCatalog(
        [
            new WorldCatalogEntry(
                "MAIN_MAP",
                "Main map",
                type,
                string.Empty,
                string.Empty,
                string.Empty,
                [])
        ]);

        DungeonSessionClassifier.GetClusterType(catalog, "MAIN_MAP")
            .Should().Be(expected);
        DungeonSessionClassifier.GetClusterType(catalog, "main_map")
            .Should().Be(DungeonSessionClusterType.Unknown);
    }

    [Test]
    public void Apply_ReplaysMistsMetadataAndLateCatalogsWithDirectParity()
    {
        var captureStartedAt = At(0);
        var mapGuid = Guid.NewGuid();
        var zone = new TrackingZoneIdentity(
            Mists(mapGuid),
            "T7_BLACK")
        {
            WorldMapDataType = "MISTS_T7_EPIC",
            MistsRarity = TrackingMistsRarity.Epic
        };
        var map = Map(
            1,
            At(1),
            zone.MapIndex,
            zone.SourceClusterIndex) with
        {
            Zone = zone
        };
        var worldCatalog = new WorldCatalog(
        [
            new WorldCatalogEntry(
                "T7_BLACK",
                "Black zone",
                "OPENWORLD_BLACK",
                string.Empty,
                string.Empty,
                string.Empty,
                [])
        ]);
        var mistsCatalog = new MistsCatalog(
        [
            new MistsCatalogEntry(
                "MISTS_T7_EPIC",
                "MISTS",
                "7",
                "FOREST")
        ]);
        var direct = new DungeonSessionService(captureStartedAt);
        direct.SetWorldCatalog(worldCatalog, At(0));
        direct.SetMistsCatalog(mistsCatalog, At(0));
        direct.Record(map, At(2));
        var retained = new DungeonSessionService(captureStartedAt);

        retained.Apply(Snapshot(
            At(2),
            captureStartedAt,
            1,
            map));
        retained.SetWorldCatalog(worldCatalog, At(3));
        var retainedResult =
            retained.SetMistsCatalog(mistsCatalog, At(3));

        retainedResult.Should().BeEquivalentTo(
            direct.Refresh(At(3)));
        var run = retainedResult.ActiveRun!;
        run.ClusterType.Should().Be(DungeonSessionClusterType.Black);
        run.MistsRarity.Should().Be(DungeonSessionMistsRarity.Epic);
        run.Tier.Should().Be(7);
    }

    [Test]
    public void Record_LeavesMistsDungeonTierAndRarityUnknownAtEntrance()
    {
        var mapGuid = Guid.NewGuid();
        var service = new DungeonSessionService(At(0));
        service.SetMistsCatalog(new MistsCatalog(
        [
            new MistsCatalogEntry(
                "MISTS_DUNGEON_T8",
                "MISTS_DUNGEON",
                "8",
                "FOREST")
        ]));
        var map = Map(
            1,
            At(1),
            $"@MISTSDUNGEON@{mapGuid}",
            "T8_BLACK") with
        {
            Zone = new TrackingZoneIdentity(
                $"@MISTSDUNGEON@{mapGuid}",
                "T8_BLACK")
            {
                WorldMapDataType = "MISTS_DUNGEON_T8",
                MistsRarity = TrackingMistsRarity.Legendary
            }
        };

        var result = service.Record(map);

        result.ActiveRun!.Tier.Should().Be(0);
        result.ActiveRun.MistsRarity.Should()
            .Be(DungeonSessionMistsRarity.Unknown);
    }

    [Test]
    public void Record_PreservesWindowsAbyssalOneGuidRunBehavior()
    {
        var firstFloor = Guid.NewGuid();
        var secondFloor = Guid.NewGuid();
        var service = new DungeonSessionService(At(0));

        service.Record(Map(
            1,
            At(1),
            $"@HELLDUNGEON@{firstFloor}",
            "T7_BLACK"));
        var result = service.Record(Map(
            2,
            At(2),
            $"@HELLDUNGEON@{secondFloor}",
            "T7_BLACK"));

        result.Runs.Should().HaveCount(2);
        result.Runs.Should().OnlyContain(run =>
            run.MapType == DungeonSessionMapType.AbyssalDepths
            && run.NumberOfFloors == 1);
    }

    [Test]
    public void Record_TracksRandomDungeonValuesAndCompletion()
    {
        var service = new DungeonSessionService(At(0));
        var mapGuid = Guid.NewGuid();

        service.Record(Map(1, At(1), Random(mapGuid), "T6_SOLO_BLACK"));
        service.Record(Value(2, At(2), TrackingSessionValueKind.Fame, 100));
        service.Record(Value(3, At(3), TrackingSessionValueKind.ReSpec, 5));
        service.Record(Value(4, At(4), TrackingSessionValueKind.Silver, 25));
        service.Record(Value(5, At(5), TrackingSessionValueKind.Might, 7));
        service.Record(Value(6, At(6), TrackingSessionValueKind.Favor, 9));
        service.Record(Value(
            7,
            At(7),
            TrackingSessionValueKind.PaidSilverForReSpec,
            30));
        service.Record(Value(
            8,
            At(8),
            TrackingSessionValueKind.FactionPoints,
            50));
        var result = service.Record(Map(9, At(11), "4001", "T6_MAIN"));

        result.Runs.Should().ContainSingle();
        var run = result.Runs.Single();
        run.MapGuids.Should().Equal(mapGuid);
        run.MapType.Should().Be(DungeonSessionMapType.RandomDungeon);
        run.Mode.Should().Be(DungeonSessionMode.Solo);
        run.MainMapIndex.Should().Be("T6_SOLO_BLACK");
        run.Status.Should().Be(DungeonSessionRunStatus.Done);
        run.TotalRunTimeInSeconds.Should().Be(10);
        run.Values.Should().Be(
            new DungeonSessionValues(100, 5, 25, 7, 9));
    }

    [Test]
    public void Record_AggregatesAdjacentRandomDungeonFloors()
    {
        var service = new DungeonSessionService(At(0));
        var firstFloor = Guid.NewGuid();
        var secondFloor = Guid.NewGuid();

        service.Record(Map(1, At(1), Random(firstFloor), "T7_SOLO"));
        service.Record(Value(2, At(2), TrackingSessionValueKind.Fame, 100));
        service.Record(Map(3, At(6), Random(secondFloor), "T7_SOLO"));
        service.Record(Value(4, At(7), TrackingSessionValueKind.Fame, 50));
        var result = service.Record(Map(5, At(11), "T7_MAIN", "T7_MAIN"));

        result.Runs.Should().ContainSingle();
        var run = result.Runs.Single();
        run.MapGuids.Should().Equal(firstFloor, secondFloor);
        run.NumberOfFloors.Should().Be(2);
        run.RunningIntervals.Should().HaveCount(2);
        run.TotalRunTimeInSeconds.Should().Be(10);
        run.Values.Fame.Should().Be(150);
    }

    [Test]
    public void Record_StartsSeparateRunsForIsolatedModes()
    {
        var service = new DungeonSessionService(At(0));
        var firstMists = Guid.NewGuid();
        var secondMists = Guid.NewGuid();

        service.Record(Map(1, At(1), Mists(firstMists), "T6_MISTS"));
        service.Record(Value(2, At(2), TrackingSessionValueKind.Fame, 10));
        var result = service.Record(
            Map(3, At(5), Mists(secondMists), "T7_MISTS"));

        result.Runs.Should().HaveCount(2);
        result.Runs[0].MapGuids.Should().Equal(secondMists);
        result.Runs[0].Status.Should().Be(DungeonSessionRunStatus.Active);
        result.Runs[1].MapGuids.Should().Equal(firstMists);
        result.Runs[1].Status.Should().Be(DungeonSessionRunStatus.Done);
        result.Runs[1].TotalRunTimeInSeconds.Should().Be(4);
    }

    [Test]
    public void Record_AppliesWindowsExpeditionValueSubset()
    {
        var service = new DungeonSessionService(At(0));
        var expeditionGuid = Guid.NewGuid();

        service.Record(
            Map(
                1,
                At(1),
                $"@EXPEDITION@{expeditionGuid}",
                "EXPEDITION"));
        service.Record(Value(2, At(2), TrackingSessionValueKind.Fame, 10));
        service.Record(Value(3, At(3), TrackingSessionValueKind.Silver, 20));
        service.Record(Value(4, At(4), TrackingSessionValueKind.ReSpec, 30));
        service.Record(Value(5, At(5), TrackingSessionValueKind.Might, 40));
        var result = service.Record(
            Value(6, At(6), TrackingSessionValueKind.Favor, 50));

        result.ActiveRun!.Values.Should().Be(
            new DungeonSessionValues(10, 30, 20, 0, 0));
    }

    [Test]
    public void Apply_DeduplicatesEventsAndReportsRetentionGap()
    {
        var captureStartedAt = At(0);
        var mapGuid = Guid.NewGuid();
        var map = Map(1, At(1), Random(mapGuid), "T6_SOLO");
        var firstValue =
            Value(2, At(2), TrackingSessionValueKind.Fame, 10);
        var service = new DungeonSessionService(captureStartedAt);

        service.Apply(Snapshot(
            At(3),
            captureStartedAt,
            2,
            map,
            firstValue));
        var duplicate = service.Apply(Snapshot(
            At(4),
            captureStartedAt,
            2,
            map,
            firstValue));
        var gap = service.Apply(Snapshot(
            At(8),
            captureStartedAt,
            5,
            Value(5, At(8), TrackingSessionValueKind.Fame, 20)));

        duplicate.ActiveRun!.Values.Fame.Should().Be(10);
        gap.ActiveRun!.Values.Fame.Should().Be(30);
        gap.HasSequenceGap.Should().BeTrue();
    }

    [Test]
    public void Apply_ReconstructsRetainedValuesWhenMapTransitionExpired()
    {
        var captureStartedAt = At(0);
        var mapGuid = Guid.NewGuid();
        var currentZone = new TrackingZoneIdentity(
            Random(mapGuid),
            "T8_VETERAN_RANDOM");
        var service = new DungeonSessionService(captureStartedAt);
        var snapshot = Snapshot(
            At(20),
            captureStartedAt,
            8,
            Value(7, At(18), TrackingSessionValueKind.Fame, 10),
            Value(8, At(19), TrackingSessionValueKind.Silver, 5)) with
        {
            CurrentZone = currentZone
        };

        var result = service.Apply(snapshot);

        result.ActiveRun.Should().NotBeNull();
        result.ActiveRun!.Mode.Should().Be(DungeonSessionMode.Standard);
        result.ActiveRun.Values.Fame.Should().Be(10);
        result.ActiveRun.Values.Silver.Should().Be(5);
        result.HasSequenceGap.Should().BeTrue();
    }

    [Test]
    public void Apply_ClearsRunsWhenCaptureIdentityChanges()
    {
        var service = new DungeonSessionService(At(0));
        var firstGuid = Guid.NewGuid();
        service.Apply(Snapshot(
            At(2),
            At(0),
            1,
            Map(1, At(1), Random(firstGuid), "T6_SOLO")));

        var result = service.Apply(Snapshot(
            At(12),
            At(10),
            1,
            Map(1, At(11), "T6_MAIN", "T6_MAIN")));

        result.Runs.Should().BeEmpty();
        result.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Apply_PreservesEntranceLevelAndClassifiedPointOfInterest()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var dungeonGuid = Guid.NewGuid();
        var sourcePosition = new TrackingWorldPosition(12.5f, -8.25f);
        var sourceMap = Map(1, At(1), "T5_FOREST", "T5_FOREST");
        var dungeonMap = Map(
            2,
            At(3),
            Random(dungeonGuid),
            "T5_FOREST") with
        {
            Zone = new TrackingZoneIdentity(
                Random(dungeonGuid),
                "T5_FOREST")
            {
                SourceExitPosition = sourcePosition
            },
            CharacterGuid = characterGuid
        };
        var service = new DungeonSessionService(captureStartedAt);
        service.SetMobCatalog(RandomDungeonMobCatalog());
        var snapshot = Snapshot(
            At(4),
            captureStartedAt,
            2,
            sourceMap,
            dungeonMap) with
        {
            DungeonEvents =
            [
                Dungeon(
                    1,
                    At(2),
                    TrackingDungeonEventKind
                        .RandomDungeonExitDiscovered,
                    1,
                    "T5_FOREST",
                    characterGuid) with
                {
                    ObjectId = 200,
                    SourceExitPosition = sourcePosition,
                    Level = 3
                }
            ],
            LatestDungeonEventSequence = 1
        };

        var entered = service.Apply(snapshot);
        var afterMob = service.Record(Dungeon(
            2,
            At(5),
            TrackingDungeonEventKind.MobDiscovered,
            2,
            Random(dungeonGuid),
            characterGuid) with
        {
            ObjectId = 300,
            MobIndex = 16,
            HitPointsMax = 220
        });
        service.Record(Dungeon(
            3,
            At(6),
            TrackingDungeonEventKind.PointOfInterestDiscovered,
            2,
            Random(dungeonGuid),
            characterGuid) with
        {
            ObjectId = 400,
            UniqueName = "KEEPER_SOLO_BOSS_BOOKCHEST_RARE"
        });
        service.Record(Dungeon(
            4,
            At(7),
            TrackingDungeonEventKind.PointOfInterestOpened,
            2,
            Random(dungeonGuid),
            characterGuid) with
        {
            ObjectId = 400,
            OpenedByParty = false
        });
        var opened = service.Record(Dungeon(
            5,
            At(8),
            TrackingDungeonEventKind.PointOfInterestOpened,
            2,
            Random(dungeonGuid),
            characterGuid) with
        {
            ObjectId = 400,
            OpenedByParty = true
        });

        entered.ActiveRun!.Level.Should().Be(3);
        entered.ActiveRun.IsLevelLockedFromEntrance.Should().BeTrue();
        afterMob.ActiveRun!.Tier.Should().Be(7);
        afterMob.ActiveRun.Level.Should().Be(3);
        var run = opened.ActiveRun!;
        run.Mode.Should().Be(DungeonSessionMode.Solo);
        run.Faction.Should().Be(DungeonSessionFaction.Keeper);
        run.Events.Should().ContainSingle();
        run.Events[0].Should().Be(
            new DungeonSessionPointOfInterest(
                400,
                "KEEPER_SOLO_BOSS_BOOKCHEST_RARE",
                DungeonSessionPointOfInterestType.BookChest,
                DungeonSessionTreasureRarity.Rare,
                DungeonSessionShrineType.Unknown,
                DungeonSessionShrineBuff.Unknown,
                true,
                DungeonSessionPointOfInterestStatus.Open,
                At(8)));
    }

    [Test]
    public void Record_UsesMobLevelFallbackAndRandomTierMinimum()
    {
        var service = new DungeonSessionService(At(0));
        service.SetMobCatalog(RandomDungeonMobCatalog());
        var dungeonGuid = Guid.NewGuid();
        service.Record(Map(
            1,
            At(1),
            Random(dungeonGuid),
            "T6_SOLO"));

        service.Record(Dungeon(
            1,
            At(2),
            TrackingDungeonEventKind.MobDiscovered,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 100,
            MobIndex = 16,
            HitPointsMax = 135
        });
        var result = service.Record(Dungeon(
            2,
            At(3),
            TrackingDungeonEventKind.MobDiscovered,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 101,
            MobIndex = 17,
            HitPointsMax = 100
        });

        result.ActiveRun!.Tier.Should().Be(6);
        result.ActiveRun.Level.Should().Be(2);
        result.ActiveRun.IsLevelLockedFromEntrance.Should().BeFalse();
    }

    [Test]
    public void Apply_DetectsTier8EnchantedGroupDungeonAndAttributesChestLoot()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var dungeonGuid = Guid.NewGuid();
        var exitPos = new TrackingWorldPosition(100f, 200f);
        var playerJoinPos = new TrackingWorldPosition(102.5f, 198.5f);
        var service = new DungeonSessionService(captureStartedAt);
        service.SetMobCatalog(new MobCatalog(
        [
            new MobCatalogEntry("T8_MOB_RD_MORGANA", 8, 1000, "@MOB_T8_RD", string.Empty, "MORGANA")
        ]));
        service.SetItemCatalog(DungeonItemCatalog());

        var sourceMap = Map(1, At(1), "4312", "4312") with { CharacterGuid = characterGuid };
        var dungeonMap = Map(2, At(3), Random(dungeonGuid), "4312") with
        {
            Zone = new TrackingZoneIdentity(Random(dungeonGuid), "4312")
            {
                SourceExitPosition = playerJoinPos
            },
            CharacterGuid = characterGuid
        };
        var snapshot = Snapshot(At(10), captureStartedAt, 2, sourceMap, dungeonMap) with
        {
            DashboardDungeonEvents =
            [
                new TrackingDashboardDungeonEvent(
                    1,
                    1,
                    TrackingDashboardDungeonEventKind.ExitDiscovered,
                    new TrackingDashboardDungeonLocation("4312", string.Empty))
                {
                    ObjectId = 9001,
                    Position = exitPos,
                    UniqueName = "T8_MORGANA",
                    DungeonType = "BLACK_5",
                    Level = 2,
                    IsAlreadyEntered = false
                },
                new TrackingDashboardDungeonEvent(
                    2,
                    2,
                    TrackingDashboardDungeonEventKind.ExitSelected,
                    new TrackingDashboardDungeonLocation("4312", string.Empty))
                {
                    ObjectId = 9001
                }
            ],
            LatestDashboardDungeonEventSequence = 2,
            DungeonEvents =
            [
                Dungeon(1, At(2), TrackingDungeonEventKind.RandomDungeonExitDiscovered, 1, "4312", characterGuid) with
                {
                    ObjectId = 9001,
                    SourceExitPosition = exitPos,
                    Level = 0,
                    IsAlreadyEntered = false
                },
                Dungeon(2, At(4), TrackingDungeonEventKind.MobDiscovered, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 500,
                    MobIndex = 16,
                    HitPointsMax = 1000 * 1.20 * 1.35
                },
                Dungeon(3, At(5), TrackingDungeonEventKind.PointOfInterestDiscovered, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 777,
                    UniqueName = "MORGANA_VETERAN_CHEST_RARE"
                },
                Dungeon(4, At(6), TrackingDungeonEventKind.PointOfInterestOpened, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 777,
                    OpenedByParty = true
                },
                Dungeon(5, At(7), TrackingDungeonEventKind.LocalPlayerLootedItem, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 8001,
                    ContainerObjectId = 777,
                    ItemIndex = 2_000,
                    Quantity = 2,
                    EstimatedMarketValueInternal = 50_000 * 10_000L,
                    ItemDiscoveredAt = At(7)
                },
                Dungeon(6, At(8), TrackingDungeonEventKind.LocalPlayerLootedItem, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 8002,
                    ContainerObjectId = 9999,
                    ItemIndex = 2_001,
                    Quantity = 1,
                    EstimatedMarketValueInternal = 10_000 * 10_000L,
                    ItemDiscoveredAt = At(8)
                }
            ],
            LatestDungeonEventSequence = 6
        };

        var result = service.Apply(snapshot, At(10));
        var run = result.ActiveRun!;
        run.Tier.Should().Be(8);
        run.Level.Should().Be(2);
        run.IsLevelLockedFromEntrance.Should().BeTrue();
        run.Mode.Should().Be(DungeonSessionMode.Standard);
        run.Faction.Should().Be(DungeonSessionFaction.Morgana);
        run.Loot.Should().HaveCount(2);
        run.Loot[0].SourceObjectId.Should().Be(777);
        run.Loot[0].SourceType.Should().Be(DungeonSessionLootSourceType.Chest);
        run.Loot[0].SourceName.Should().Be("MORGANA_VETERAN_CHEST_RARE");
        run.Loot[1].SourceObjectId.Should().Be(0);
        run.Loot[1].SourceType.Should().Be(DungeonSessionLootSourceType.Unknown);
    }

    [Test]
    public void Apply_InfersTier8Level1FromMobHpAndChestLootFactorWhenAlreadyEntered()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var dungeonGuid = Guid.NewGuid();
        var exitPos = new TrackingWorldPosition(10f, 10f);
        var service = new DungeonSessionService(captureStartedAt);
        service.SetMobCatalog(new MobCatalog(
        [
            new MobCatalogEntry("T8_MOB_RD_KEEPER", 8, 1000, "@MOB_T8_RD", string.Empty, "KEEPER")
        ]));

        var sourceMap = Map(1, At(1), "4312", "4312") with { CharacterGuid = characterGuid };
        var dungeonMap = Map(2, At(3), Random(dungeonGuid), "4312") with
        {
            Zone = new TrackingZoneIdentity(Random(dungeonGuid), "4312")
            {
                SourceExitPosition = exitPos
            },
            CharacterGuid = characterGuid
        };
        var snapshot = Snapshot(At(10), captureStartedAt, 2, sourceMap, dungeonMap) with
        {
            DashboardDungeonEvents =
            [
                new TrackingDashboardDungeonEvent(
                    1,
                    1,
                    TrackingDashboardDungeonEventKind.ExitDiscovered,
                    new TrackingDashboardDungeonLocation("4312", string.Empty))
                {
                    ObjectId = 9002,
                    Position = exitPos,
                    UniqueName = "T8_KEEPER",
                    DungeonType = "BLACK_5",
                    Level = 0,
                    IsAlreadyEntered = true
                }
            ],
            LatestDashboardDungeonEventSequence = 1,
            DungeonEvents =
            [
                Dungeon(1, At(4), TrackingDungeonEventKind.MobDiscovered, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 501,
                    MobIndex = 16,
                    // Quality 5 zone HP factor = 1.20; level 1 factor = 1.15
                    HitPointsMax = 1000 * 1.20 * 1.15
                },
                Dungeon(2, At(5), TrackingDungeonEventKind.PointOfInterestDiscovered, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 778,
                    UniqueName = "KEEPER_VETERAN_CHEST_STANDARD"
                },
                Dungeon(3, At(6), TrackingDungeonEventKind.PointOfInterestOpened, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 778,
                    OpenedByParty = true,
                    // Quality 5 zone loot factor = 3.4; level 2 loot factor = 1.8768
                    LootFactor = 3.4d * 1.8768d
                }
            ],
            LatestDungeonEventSequence = 3
        };

        var result = service.Apply(snapshot, At(10));
        result.ActiveRun!.Tier.Should().Be(8);
        result.ActiveRun.Level.Should().Be(2);
    }

    [Test]
    public void Apply_UpgradesProvisionalZeroEntranceLevelFromMobHpAndChestLootFactor()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var dungeonGuid = Guid.NewGuid();
        var exitPos = new TrackingWorldPosition(10f, 10f);
        var service = new DungeonSessionService(captureStartedAt);
        service.SetWorldCatalog(new WorldCatalog(
        [
            new WorldCatalogEntry(
                "0313",
                "Drownfield Fen",
                "OPENPVP_BLACK_5",
                "0313_WRL_SW_AUTO_T5_KPR_OUT_Q5.cluster.xml",
                "true",
                "OUT_Q5",
                [])
        ]));
        service.SetMobCatalog(new MobCatalog(
        [
            new MobCatalogEntry("T6_MOB_RD_KEEPER", 6, 1000, "@MOB_T6_RD", string.Empty, "KEEPER")
        ]));

        var sourceMap = Map(1, At(1), "0313", "0313") with { CharacterGuid = characterGuid };
        var dungeonMap = Map(2, At(3), Random(dungeonGuid), "0313") with
        {
            Zone = new TrackingZoneIdentity(Random(dungeonGuid), "0313")
            {
                SourceExitPosition = exitPos
            },
            CharacterGuid = characterGuid
        };
        var snapshot = Snapshot(At(10), captureStartedAt, 2, sourceMap, dungeonMap) with
        {
            DashboardDungeonEvents =
            [
                new TrackingDashboardDungeonEvent(
                    1,
                    1,
                    TrackingDashboardDungeonEventKind.ExitDiscovered,
                    new TrackingDashboardDungeonLocation("0313", string.Empty))
                {
                    ObjectId = 9010,
                    Position = exitPos,
                    UniqueName = "T6_KEEPER",
                    DungeonType = "DUNGEON",
                    Level = 0,
                    IsAlreadyEntered = false
                },
                new TrackingDashboardDungeonEvent(
                    2,
                    2,
                    TrackingDashboardDungeonEventKind.ExitSelected,
                    new TrackingDashboardDungeonLocation("0313", string.Empty))
                {
                    ObjectId = 9010
                }
            ],
            LatestDashboardDungeonEventSequence = 2,
            DungeonEvents =
            [
                Dungeon(1, At(4), TrackingDungeonEventKind.MobDiscovered, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 505,
                    MobIndex = 16,
                    // Quality 5 zone HP factor = 1.20; .4 dungeon HP factor = 1.84
                    HitPointsMax = 1000 * 1.20 * 1.84
                },
                Dungeon(2, At(5), TrackingDungeonEventKind.PointOfInterestDiscovered, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 780,
                    UniqueName = "KEEPER_VETERAN_CHEST_RARE"
                },
                Dungeon(3, At(6), TrackingDungeonEventKind.PointOfInterestOpened, 2, Random(dungeonGuid), characterGuid) with
                {
                    ObjectId = 780,
                    OpenedByParty = true,
                    // Quality 5 zone loot factor = 3.4; .4 dungeon loot factor = 3.1832
                    LootFactor = 3.4d * 3.1832d
                }
            ],
            LatestDungeonEventSequence = 3
        };

        var result = service.Apply(snapshot, At(10));
        result.ActiveRun!.Tier.Should().Be(6);
        result.ActiveRun.Level.Should().Be(4);
        result.ActiveRun.IsLevelLockedFromEntrance.Should().BeFalse();
    }

    [Test]
    public void Accumulator_ParsesNumericAlreadyEnteredFlagOnRandomDungeonExit()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket(
            (short)EventCodes.NewRandomDungeonExit,
            new Dictionary<byte, object>
            {
                [0] = 9011,
                [1] = new[] { 10f, 20f },
                [3] = "T6_KEEPER",
                [4] = "OPENPVP_BLACK_5",
                [9] = (byte)0,
                [10] = (byte)1
            }),
            At(1));

        var exit = accumulator.CreateSnapshot(At(2)).DashboardDungeonEvents
            .Single(x => x.Kind == TrackingDashboardDungeonEventKind.ExitDiscovered);
        exit.Level.Should().Be(0);
        exit.IsAlreadyEntered.Should().BeTrue();
    }

    [Test]
    public void SetMistsCatalog_PreservesTierAndLevelOfRestoredHistoryRuns()
    {
        var service = new DungeonSessionService(At(40));
        var restored = new DungeonSessionRunSnapshot(
            [Guid.NewGuid()],
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Standard,
            "4355",
            At(1),
            DungeonSessionRunStatus.Done,
            [new DungeonSessionInterval(At(1), At(30))],
            29,
            new DungeonSessionValues(1_500_000, 500_000, 100_000, 2_000, 500),
            8,
            2,
            false,
            DungeonSessionFaction.Morgana,
            []);

        service.RestoreCompletedRuns([restored], At(40));
        var afterCatalog = service.SetMistsCatalog(new MistsCatalog([]), At(41));

        afterCatalog.Runs.Should().ContainSingle();
        afterCatalog.Runs[0].Tier.Should().Be(8);
        afterCatalog.Runs[0].Level.Should().Be(2);
    }

    [Test]
    public void SetTrackingActive_PausesAndResumesWithoutReplayingSkippedRuns()
    {
        var captureStartedAt = At(0);
        var dungeon1 = Guid.NewGuid();
        var dungeon2 = Guid.NewGuid();
        var dungeon3 = Guid.NewGuid();
        var service = new DungeonSessionService(captureStartedAt);

        service.Apply(Snapshot(At(1), captureStartedAt, 1, Map(1, At(1), Random(dungeon1), "4355")), At(1));
        service.Current.ActiveRun.Should().NotBeNull();

        var paused = service.SetTrackingActive(false, At(2));
        service.IsTrackingActive.Should().BeFalse();
        paused.ActiveRun.Should().BeNull();
        paused.Runs.Should().ContainSingle();
        paused.Runs[0].Status.Should().Be(DungeonSessionRunStatus.Done);

        // Entering dungeon2 while paused must be ignored
        service.Apply(
            Snapshot(At(3), captureStartedAt, 2,
                Map(1, At(1), Random(dungeon1), "4355"),
                Map(2, At(3), Random(dungeon2), "4355")),
            At(3));
        service.Current.Runs.Should().ContainSingle();

        // Resuming must NOT retroactively create dungeon2, and MUST track dungeon3
        service.SetTrackingActive(true, At(4));
        service.IsTrackingActive.Should().BeTrue();
        service.Apply(
            Snapshot(At(5), captureStartedAt, 3,
                Map(1, At(1), Random(dungeon1), "4355"),
                Map(2, At(3), Random(dungeon2), "4355"),
                Map(3, At(5), Random(dungeon3), "4355")),
            At(5));
        service.Current.Runs.Should().HaveCount(2);
        service.Current.ActiveRun!.MapGuids.Should().Contain(dungeon3);
        service.Current.Runs.SelectMany(r => r.MapGuids).Should().NotContain(dungeon2);
    }

    [Test]
    public void Record_ResolvesLootAndCalculatesWindowsValues()
    {
        var service = new DungeonSessionService(At(0));
        service.SetItemCatalog(DungeonItemCatalog());
        var dungeonGuid = Guid.NewGuid();
        service.Record(Map(
            1,
            At(1),
            Random(dungeonGuid),
            "T6_SOLO"));

        service.Record(Dungeon(
            1,
            At(3),
            TrackingDungeonEventKind.LocalPlayerLootedItem,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 700,
            ItemIndex = 2_000,
            Quantity = 3,
            EstimatedMarketValueInternal = 1_250_000,
            ItemDiscoveredAt = At(2)
        });
        service.Record(Dungeon(
            2,
            At(5),
            TrackingDungeonEventKind.LocalPlayerLootedItem,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 701,
            ItemIndex = 2_001,
            Quantity = 1,
            EstimatedMarketValueInternal = 5_000_000,
            ItemDiscoveredAt = At(4)
        });
        var result = service.Record(Dungeon(
            3,
            At(7),
            TrackingDungeonEventKind.LocalPlayerLootedItem,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 702,
            ItemIndex = 2_002,
            Quantity = 20,
            EstimatedMarketValueInternal = 9_000_000,
            ItemDiscoveredAt = At(6)
        });

        var run = result.ActiveRun!;
        run.Loot.Should().Equal(
            new DungeonSessionLootItem(
                700,
                2_000,
                "T4_MAIN_SWORD",
                3,
                At(2),
                1_250_000),
            new DungeonSessionLootItem(
                701,
                2_001,
                "T6_BAG",
                1,
                At(4),
                5_000_000));
        run.TotalLootValue.Should().Be(875);
        run.MostValuableLoot.Should().Be(run.Loot[1]);
    }

    [Test]
    public void Apply_LateCatalogReplaysLootIntoCompletedRunWithDirectParity()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var dungeonGuid = Guid.NewGuid();
        var dungeonMap = Map(
            1,
            At(1),
            Random(dungeonGuid),
            "T6_SOLO") with
        {
            CharacterGuid = characterGuid
        };
        var normalMap = Map(
            2,
            At(5),
            "T6_MAIN",
            "T6_MAIN") with
        {
            CharacterGuid = characterGuid
        };
        var loot = Dungeon(
            1,
            At(3),
            TrackingDungeonEventKind.LocalPlayerLootedItem,
            1,
            Random(dungeonGuid),
            characterGuid) with
        {
            ObjectId = 700,
            ContainerObjectId = 400,
            ContainerGuid = Guid.NewGuid(),
            ItemIndex = 2_000,
            Quantity = 3,
            EstimatedMarketValueInternal = 1_250_000,
            ItemDiscoveredAt = At(2)
        };
        var ignoredOtherCharacterLoot = loot with
        {
            Sequence = 2,
            CharacterGuid = Guid.NewGuid(),
            ObjectId = 701
        };
        var direct = new DungeonSessionService(captureStartedAt);
        var retained = new DungeonSessionService(captureStartedAt);

        direct.Record(dungeonMap);
        direct.Record(loot);
        direct.Record(ignoredOtherCharacterLoot);
        direct.Record(normalMap);
        var beforeCatalog = retained.Apply(Snapshot(
            At(6),
            captureStartedAt,
            2,
            dungeonMap,
            normalMap) with
        {
            DungeonEvents = [loot, ignoredOtherCharacterLoot],
            LatestDungeonEventSequence = 2
        });

        beforeCatalog.Runs.Should().ContainSingle()
            .Which.Loot.Should().BeEmpty();
        var catalog = DungeonItemCatalog();
        var directResult = direct.SetItemCatalog(catalog, At(7));
        var retainedResult = retained.SetItemCatalog(catalog, At(7));

        retainedResult.Should().BeEquivalentTo(directResult);
        var run = retainedResult.Runs.Should().ContainSingle().Which;
        run.Status.Should().Be(DungeonSessionRunStatus.Done);
        run.Loot.Should().ContainSingle()
            .Which.DiscoveredAt.Should().Be(At(2));
        run.TotalLootValue.Should().Be(375);
    }

    [Test]
    public void Apply_PreservesDeathAttributionAndMistsStandingWithDirectParity()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var dungeonGuid = Guid.NewGuid();
        var dungeonMap = Map(
            1,
            At(1),
            Mists(dungeonGuid),
            "T6_MISTS") with
        {
            CharacterGuid = characterGuid
        };
        var normalMap = Map(
            2,
            At(5),
            "T6_MAIN",
            "T6_MAIN") with
        {
            CharacterGuid = characterGuid
        };
        var opponentDied = Dungeon(
            1,
            At(2),
            TrackingDungeonEventKind.PlayerDied,
            1,
            Mists(dungeonGuid),
            characterGuid) with
        {
            LocalPlayerName = "PlayerOne",
            DiedName = "Opponent",
            KilledBy = "PlayerOne"
        };
        var localPlayerDied = Dungeon(
            3,
            At(3),
            TrackingDungeonEventKind.PlayerDied,
            1,
            Mists(dungeonGuid),
            characterGuid) with
        {
            LocalPlayerName = "PlayerOne",
            DiedName = "PlayerOne",
            KilledBy = "Opponent"
        };
        var unrelatedDeath = opponentDied with
        {
            Sequence = 2,
            ObservedAt = At(2).AddMilliseconds(500),
            DiedName = "Other Victim",
            KilledBy = "Other Killer"
        };
        var standing = Dungeon(
            4,
            At(4),
            TrackingDungeonEventKind.BrecilienStandingGained,
            1,
            Mists(dungeonGuid),
            characterGuid) with
        {
            StandingPointsInternal = 11_575_080
        };
        var direct = new DungeonSessionService(captureStartedAt);
        var retained = new DungeonSessionService(captureStartedAt);

        direct.Record(dungeonMap);
        var afterOpponentDeath = direct.Record(opponentDied);
        var afterUnrelatedDeath = direct.Record(unrelatedDeath);
        direct.Record(localPlayerDied);
        direct.Record(standing);
        direct.Record(normalMap);
        var retainedResult = retained.Apply(Snapshot(
            At(6),
            captureStartedAt,
            2,
            dungeonMap,
            normalMap) with
        {
            DungeonEvents =
                [opponentDied, unrelatedDeath, localPlayerDied, standing],
            LatestDungeonEventSequence = 4
        });

        afterOpponentDeath.ActiveRun!.KillStatus.Should()
            .Be(DungeonSessionKillStatus.OpponentDead);
        afterUnrelatedDeath.ActiveRun!.KillStatus.Should()
            .Be(DungeonSessionKillStatus.OpponentDead);
        afterUnrelatedDeath.ActiveRun.DiedName.Should().Be("Other Victim");
        afterUnrelatedDeath.ActiveRun.KilledBy.Should().Be("Other Killer");
        retainedResult.Should().BeEquivalentTo(
            direct.Refresh(At(6)));
        var run = retainedResult.Runs.Should().ContainSingle().Which;
        run.Status.Should().Be(DungeonSessionRunStatus.Done);
        run.KillStatus.Should()
            .Be(DungeonSessionKillStatus.LocalPlayerDead);
        run.DiedName.Should().Be("PlayerOne");
        run.KilledBy.Should().Be("Opponent");
        run.BrecilienStanding.Should().Be(1_157.508);

        var stale = retained.Record(standing with
        {
            Sequence = 5,
            ObservedAt = At(6),
            StandingPointsInternal = 10_000
        });
        stale.Runs.Single().BrecilienStanding.Should().Be(1_157.508);
    }

    [Test]
    public void Apply_AddsAndUpdatesOnlyActiveExpeditionCheckPoints()
    {
        var captureStartedAt = At(0);
        var characterGuid = Guid.NewGuid();
        var expeditionGuid = Guid.NewGuid();
        var expeditionMap = Map(
            1,
            At(1),
            $"@EXPEDITION@{expeditionGuid}",
            "EXPEDITION") with
        {
            CharacterGuid = characterGuid
        };
        var normalMap = Map(
            2,
            At(5),
            "T6_MAIN",
            "T6_MAIN") with
        {
            CharacterGuid = characterGuid
        };
        var firstActive = Dungeon(
            1,
            At(2),
            TrackingDungeonEventKind.ExpeditionCheckPointUpdated,
            1,
            $"@EXPEDITION@{expeditionGuid}",
            characterGuid) with
        {
            ObjectId = 100,
            CheckPointStatus = TrackingDungeonCheckPointStatus.Active
        };
        var secondUnknown = Dungeon(
            2,
            At(3),
            TrackingDungeonEventKind.ExpeditionCheckPointUpdated,
            1,
            $"@EXPEDITION@{expeditionGuid}",
            characterGuid) with
        {
            ObjectId = 200,
            CheckPointStatus = TrackingDungeonCheckPointStatus.Unknown
        };
        var firstDone = firstActive with
        {
            Sequence = 3,
            ObservedAt = At(4),
            CheckPointStatus = TrackingDungeonCheckPointStatus.Done
        };
        var direct = new DungeonSessionService(captureStartedAt);
        var retained = new DungeonSessionService(captureStartedAt);

        direct.Record(expeditionMap);
        direct.Record(firstActive);
        direct.Record(secondUnknown);
        direct.Record(firstDone);
        direct.Record(normalMap);
        var retainedResult = retained.Apply(Snapshot(
            At(6),
            captureStartedAt,
            2,
            expeditionMap,
            normalMap) with
        {
            DungeonEvents =
                [firstActive, secondUnknown, firstDone],
            LatestDungeonEventSequence = 3
        });

        retainedResult.Should().BeEquivalentTo(
            direct.Refresh(At(6)));
        retainedResult.Runs.Single().CheckPoints.Should().Equal(
            new DungeonSessionCheckPoint(
                100,
                DungeonSessionCheckPointStatus.Done),
            new DungeonSessionCheckPoint(
                200,
                DungeonSessionCheckPointStatus.Unknown));

        var stale = retained.Record(firstActive with
        {
            Sequence = 4,
            ObservedAt = At(6),
            ObjectId = 300
        });
        stale.Runs.Single().CheckPoints.Should().HaveCount(2);

        var randomGuid = Guid.NewGuid();
        retained.Record(Map(
            3,
            At(7),
            Random(randomGuid),
            "T6_SOLO"));
        var wrongType = retained.Record(firstActive with
        {
            Sequence = 5,
            ObservedAt = At(8),
            Zone = new TrackingZoneIdentity(
                Random(randomGuid),
                string.Empty),
            ObjectId = 400
        });
        wrongType.ActiveRun!.CheckPoints.Should().BeEmpty();
    }

    [Test]
    public void Record_AcceptsBrecilienStandingOnlyForMists()
    {
        var service = new DungeonSessionService(At(0));
        var mistsGuid = Guid.NewGuid();
        service.Record(Map(
            1,
            At(1),
            Mists(mistsGuid),
            "T6_MISTS"));
        var mists = service.Record(Dungeon(
            1,
            At(2),
            TrackingDungeonEventKind.BrecilienStandingGained,
            1,
            Mists(mistsGuid)) with
        {
            StandingPointsInternal = 10_000
        });

        mists.ActiveRun!.BrecilienStanding.Should().Be(1);

        var mistsDungeonGuid = Guid.NewGuid();
        service.Record(Map(
            2,
            At(3),
            $"@MISTSDUNGEON@{mistsDungeonGuid}",
            "T6_MISTS_DUNGEON"));
        var mistsDungeon = service.Record(Dungeon(
            2,
            At(4),
            TrackingDungeonEventKind.BrecilienStandingGained,
            2,
            $"@MISTSDUNGEON@{mistsDungeonGuid}") with
        {
            StandingPointsInternal = 20_000
        });

        mistsDungeon.ActiveRun!.BrecilienStanding.Should().Be(0);
    }

    [Test]
    public void Apply_DeduplicatesDungeonEventsAndReportsRichStreamGap()
    {
        var captureStartedAt = At(0);
        var dungeonGuid = Guid.NewGuid();
        var map = Map(
            1,
            At(1),
            Random(dungeonGuid),
            "T6_SOLO");
        var point = Dungeon(
            1,
            At(2),
            TrackingDungeonEventKind.PointOfInterestDiscovered,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 400,
            UniqueName = "KEEPER_SOLO_BOOKCHEST_STANDARD"
        };
        var service = new DungeonSessionService(captureStartedAt);
        var first = Snapshot(
            At(3),
            captureStartedAt,
            1,
            map) with
        {
            DungeonEvents = [point],
            LatestDungeonEventSequence = 1
        };

        service.Apply(first);
        service.Apply(first);
        var gap = service.Apply(first with
        {
            CreatedAt = At(5),
            DungeonEvents =
            [
                Dungeon(
                    3,
                    At(5),
                    TrackingDungeonEventKind.PointOfInterestDiscovered,
                    1,
                    Random(dungeonGuid)) with
                {
                    ObjectId = 401,
                    UniqueName = "GENERAL_SHRINE_COMBAT_BUFF"
                }
            ],
            LatestDungeonEventSequence = 3
        });

        gap.ActiveRun!.Events.Should().HaveCount(2);
        gap.HasDungeonEventSequenceGap.Should().BeTrue();
        gap.HasSequenceGap.Should().BeTrue();
        gap.LastDungeonEventSequence.Should().Be(3);
    }

    [Test]
    public void DirectAndSnapshotRichEventIngestionHaveParity()
    {
        var captureStartedAt = At(0);
        var dungeonGuid = Guid.NewGuid();
        var map = Map(
            1,
            At(1),
            Random(dungeonGuid),
            "T6_SOLO");
        var mob = Dungeon(
            1,
            At(2),
            TrackingDungeonEventKind.MobDiscovered,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 100,
            MobIndex = 16,
            HitPointsMax = 120
        };
        var point = Dungeon(
            2,
            At(3),
            TrackingDungeonEventKind.PointOfInterestDiscovered,
            1,
            Random(dungeonGuid)) with
        {
            ObjectId = 400,
            UniqueName = "KEEPER_SOLO_BOOKCHEST_STANDARD"
        };
        var direct = new DungeonSessionService(captureStartedAt);
        var snapshot = new DungeonSessionService(captureStartedAt);
        direct.SetMobCatalog(RandomDungeonMobCatalog());
        snapshot.SetMobCatalog(RandomDungeonMobCatalog());

        direct.Record(map);
        direct.Record(mob);
        direct.Record(point);
        var snapshotResult = snapshot.Apply(Snapshot(
            At(3),
            captureStartedAt,
            1,
            map) with
        {
            DungeonEvents = [mob, point],
            LatestDungeonEventSequence = 2
        });

        snapshotResult.Should().BeEquivalentTo(
            direct.Refresh(At(3)));
    }

    [Test]
    public void Apply_CaptureRestartClearsRichStreamState()
    {
        var firstCapture = At(0);
        var firstGuid = Guid.NewGuid();
        var service = new DungeonSessionService(firstCapture);
        service.Apply(Snapshot(
            At(2),
            firstCapture,
            1,
            Map(1, At(1), Random(firstGuid), "T6_SOLO")) with
        {
            DungeonEvents =
            [
                Dungeon(
                    1,
                    At(2),
                    TrackingDungeonEventKind.PointOfInterestDiscovered,
                    1,
                    Random(firstGuid)) with
                {
                    ObjectId = 400,
                    UniqueName = "KEEPER_SOLO_BOOKCHEST_STANDARD"
                }
            ],
            LatestDungeonEventSequence = 1
        });

        var restarted = service.Apply(Snapshot(
            At(12),
            At(10),
            1,
            Map(1, At(11), "T6_MAIN", "T6_MAIN")) with
        {
            DungeonEvents = [],
            LatestDungeonEventSequence = null
        });

        restarted.Runs.Should().BeEmpty();
        restarted.LastDungeonEventSequence.Should().BeNull();
        restarted.HasDungeonEventSequenceGap.Should().BeFalse();
    }

    private static TrackingSessionEvent Map(
        long sequence,
        DateTimeOffset observedAt,
        string mapIndex,
        string sourceClusterIndex)
    {
        return new TrackingSessionEvent(
            sequence,
            observedAt,
            TrackingSessionEventKind.MapChanged)
        {
            Zone = new TrackingZoneIdentity(
                mapIndex,
                sourceClusterIndex)
        };
    }

    private static TrackingSessionEvent Value(
        long sequence,
        DateTimeOffset observedAt,
        TrackingSessionValueKind kind,
        double value)
    {
        return new TrackingSessionEvent(
            sequence,
            observedAt,
            TrackingSessionEventKind.ValueGained,
            kind,
            value);
    }

    private static TrackingDungeonEvent Dungeon(
        long sequence,
        DateTimeOffset observedAt,
        TrackingDungeonEventKind kind,
        long afterSessionSequence,
        string mapIndex,
        Guid? characterGuid = null)
    {
        return new TrackingDungeonEvent(
            sequence,
            observedAt,
            kind,
            afterSessionSequence)
        {
            Zone = new TrackingZoneIdentity(mapIndex, string.Empty),
            CharacterGuid = characterGuid,
            Server = AlbionServerLocation.Europe
        };
    }

    private static MobCatalog RandomDungeonMobCatalog()
    {
        return new MobCatalog(
        [
            new MobCatalogEntry(
                "T7_MOB_RD_KEEPER",
                7,
                100,
                "@MOB_T7_MOB_RD_KEEPER",
                string.Empty,
                "KEEPER"),
            new MobCatalogEntry(
                "T6_MOB_RD_KEEPER",
                6,
                100,
                "@MOB_T6_MOB_RD_KEEPER",
                string.Empty,
                "KEEPER")
        ]);
    }

    private static ItemCatalog DungeonItemCatalog()
    {
        return new ItemCatalog(
        [
            new ItemCatalogEntry(
                2_000,
                "T4_MAIN_SWORD",
                new Dictionary<string, string>(),
                4,
                0,
                string.Empty,
                string.Empty,
                string.Empty),
            new ItemCatalogEntry(
                2_001,
                "T6_BAG",
                new Dictionary<string, string>(),
                6,
                0,
                string.Empty,
                string.Empty,
                string.Empty),
            new ItemCatalogEntry(
                2_002,
                "T8_SILVERBAG_NONTRADABLE",
                new Dictionary<string, string>(),
                8,
                0,
                string.Empty,
                string.Empty,
                string.Empty)
        ]);
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset createdAt,
        DateTimeOffset captureStartedAt,
        long latestSequence,
        params TrackingSessionEvent[] events)
    {
        var snapshot =
            new TrackingPacketAccumulator().CreateSnapshot(createdAt);
        return snapshot with
        {
            CaptureStartedAt = captureStartedAt,
            SessionEvents = events,
            LatestSessionEventSequence = latestSequence
        };
    }

    private static string Random(Guid guid)
    {
        return $"@RANDOMDUNGEON@{guid}";
    }

    private static string Mists(Guid guid)
    {
        return $"@MISTS@{guid}";
    }

    private static DateTimeOffset At(int second)
    {
        return new DateTimeOffset(
            2026,
            7,
            30,
            12,
            0,
            second,
            TimeSpan.Zero);
    }
}
