using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentDungeonSessionHostTests
{
    private static readonly DateTime BaseUtc =
        new(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);

    [TestCase(1000, 1.0, 0)]
    [TestCase(1079, 1.0, 0)]
    [TestCase(1080, 1.0, 1)]
    [TestCase(1259, 1.0, 1)]
    [TestCase(1260, 1.0, 2)]
    [TestCase(1469, 1.0, 2)]
    [TestCase(1470, 1.0, 3)]
    [TestCase(1709, 1.0, 3)]
    [TestCase(1710, 1.0, 4)]
    [TestCase(2000, 1.0, 4)]
    [TestCase(2001, 1.0, -1)]
    [TestCase(1260 * 1.25, 1.25, 2)]
    public void MobLevelInference_AppliesV10HpFactorThresholds(
        double inGameHp,
        double zoneHpFactor,
        int expectedLevel)
    {
        var catalog = new MobCatalog([
            new MobCatalogEntry(
                "T6_MOB_RD_UNDEAD_ARCHER",
                6,
                1000,
                string.Empty,
                string.Empty,
                "UNDEAD"),
            new MobCatalogEntry(
                "T6_MOB_RD_UNDEAD_BOSS",
                6,
                1000,
                string.Empty,
                string.Empty,
                "UNDEAD")
        ]);

        CurrentDungeonRules.GetRandomDungeonMobTier(catalog, 16).Should()
            .Be(CurrentDungeonTier.T6);
        CurrentDungeonRules.GetRandomDungeonMobTier(catalog, 17).Should()
            .Be(CurrentDungeonTier.Unknown);
        CurrentDungeonRules.GetMobTier(catalog, 17).Should()
            .Be(CurrentDungeonTier.T6);
        CurrentDungeonRules.GetRandomDungeonMobLevel(
                catalog,
                16,
                inGameHp,
                zoneHpFactor)
            .Should()
            .Be(expectedLevel);
        CurrentDungeonRules.GetRandomDungeonMobLevel(
                catalog,
                17,
                inGameHp,
                zoneHpFactor)
            .Should()
            .Be(-1);
    }

    [Test]
    public void EntranceExitSelection_AppliesFactorsLocksAndFallbackInference()
    {
        var host = new CurrentDungeonSessionHost();
        var mobCatalog = new MobCatalog([
            new MobCatalogEntry(
                "T7_MOB_RD_KEEPER_AXE",
                7,
                1000,
                string.Empty,
                string.Empty,
                "KEEPER")
        ]);

        // Two exits equidistant (dist^2 = 4) -> last wins unless selected.
        host.AddRandomDungeonExit(new CurrentDungeonExitInfo(
            10,
            "3001",
            new CurrentDungeonWorldPosition(2, 0),
            "T6_EXIT_SOLO_KEEPER",
            "DUNGEON_BLACK_6",
            Level: -1,
            IsAlreadyEntered: false));
        host.AddRandomDungeonExit(new CurrentDungeonExitInfo(
            11,
            "3001",
            new CurrentDungeonWorldPosition(-2, 0),
            "T8_EXIT_AVALON",
            "DUNGEON_BLACK_2",
            Level: 3,
            IsAlreadyEntered: false));
        host.SelectRandomDungeonExit(10);

        var runGuid = Guid.NewGuid();
        var entered = host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.RandomDungeon,
            runGuid,
            sourceClusterIndex: "3001",
            sourceExitPosition: new CurrentDungeonWorldPosition(0, 0),
            partySize: 2,
            utcNow: BaseUtc));

        entered.Mutated.Should().BeTrue();
        entered.ActiveRun.Should().NotBeNull();
        entered.ActiveRun!.Mode.Should().Be(CurrentDungeonMode.Solo);
        entered.ActiveRun.Tier.Should().Be(CurrentDungeonTier.T6);
        entered.ActiveRun.Faction.Should().Be(CurrentDungeonFaction.Keeper);
        entered.ActiveRun.PartySize.Should().Be(2);
        entered.ActiveRun.Level.Should().Be(-1);

        // Tier is locked from entrance (T6), so T7 mob cannot overwrite tier;
        // Level is unlocked, so BLACK_6 (HP factor 1.25) * 1.50 * 1000 = 1875 => level 3!
        host.ApplyMobObserved(16, 1875d, runGuid, mobCatalog).Should().BeTrue();
        var afterMob = host.GetRunsSnapshot(BaseUtc.AddSeconds(30))[0];
        afterMob.Tier.Should().Be(CurrentDungeonTier.T6);
        afterMob.Level.Should().Be(3);

        // Loot chest factor with BLACK_6 zone loot factor (3.6) * 3.1832 => level 4.
        host.RegisterDungeonChest(
                50,
                "T6_KEEPER_SOLO_CHEST_RARE",
                CurrentDungeonTreasureRarity.Rare)
            .Should()
            .BeTrue();
        host.ApplyLootChestFactor(50, 3.6d * 3.1832d).Should().BeTrue();
        host.GetRunsSnapshot(BaseUtc.AddSeconds(40))[0].Level.Should().Be(4);
    }

    [Test]
    public void EntranceZeroLevel_RemainsProvisionalAndUpgradesFromMobHpOrChestLootFactor()
    {
        var host = new CurrentDungeonSessionHost();
        var mobCatalog = new MobCatalog([
            new MobCatalogEntry(
                "T6_MOB_RD_KEEPER_AXE",
                6,
                1000,
                string.Empty,
                string.Empty,
                "KEEPER")
        ]);

        // Group dungeon exit where butterflies were cleared (Level = 0, IsAlreadyEntered = false)
        // and DungeonType lacks zone quality, falling back to WorldMapDataType = OPENPVP_BLACK_5.
        host.AddRandomDungeonExit(new CurrentDungeonExitInfo(
            42,
            "0313",
            new CurrentDungeonWorldPosition(10, 10),
            "T6_EXIT_KEEPER",
            "DUNGEON",
            Level: 0,
            IsAlreadyEntered: false));
        host.SelectRandomDungeonExit(42);

        var runGuid = Guid.NewGuid();
        var entered = host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.RandomDungeon,
            runGuid,
            sourceClusterIndex: "0313",
            clusterSourceClusterIndex: "0313",
            sourceExitPosition: new CurrentDungeonWorldPosition(10, 10),
            worldMapDataType: "OPENPVP_BLACK_5",
            partySize: 5,
            utcNow: BaseUtc));

        entered.ActiveRun.Should().NotBeNull();
        entered.ActiveRun!.Tier.Should().Be(CurrentDungeonTier.T6);
        entered.ActiveRun.Level.Should().Be(0);

        // Quality 5 Black Zone HP factor = 1.20; .4 dungeon HP factor = 1.84 => 2208 HP upgrades 0 -> 4.
        host.ApplyMobObserved(16, 1000 * 1.20 * 1.84, runGuid, mobCatalog)
            .Should()
            .BeTrue();
        host.GetRunsSnapshot(BaseUtc.AddSeconds(30))[0].Level.Should().Be(4);

        // Exact chest loot factor (3.4 * 3.1832 for Q5 BZ .4) confirms level 4 and locks against mob noise.
        host.RegisterDungeonChest(
                88,
                "KEEPER_VETERAN_CHEST_RARE",
                CurrentDungeonTreasureRarity.Rare)
            .Should()
            .BeTrue();
        host.ApplyLootChestFactor(88, 3.4d * 3.1832d);
        host.GetRunsSnapshot(BaseUtc.AddSeconds(40))[0].Level.Should().Be(4);
    }

    [Test]
    public void LootFactor_OverridesMisestimatedMobLevelAndLocksAgainstLaterMobNoise()
    {
        var host = new CurrentDungeonSessionHost();
        var mobCatalog = new MobCatalog([
            new MobCatalogEntry(
                "T6_MOB_RD_KEEPER_AXE",
                6,
                1000,
                string.Empty,
                string.Empty,
                "KEEPER")
        ]);

        host.AddRandomDungeonExit(new CurrentDungeonExitInfo(
            43,
            "0313",
            new CurrentDungeonWorldPosition(10, 10),
            "T6_EXIT_KEEPER",
            "OPENPVP_BLACK_5",
            Level: 0,
            IsAlreadyEntered: false));
        host.SelectRandomDungeonExit(43);

        var runGuid = Guid.NewGuid();
        host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.RandomDungeon,
            runGuid,
            sourceClusterIndex: "0313",
            clusterSourceClusterIndex: "0313",
            sourceExitPosition: new CurrentDungeonWorldPosition(10, 10),
            utcNow: BaseUtc));

        // First mob overestimates level 2; exact .0 chest loot factor (3.4 * 1.0) corrects it back to 0
        // and prevents a later high-HP mob from overwriting the exact chest-derived level.
        host.ApplyMobObserved(16, 1000 * 1.20 * 1.35, runGuid, mobCatalog)
            .Should()
            .BeTrue();
        host.GetRunsSnapshot(BaseUtc.AddSeconds(10))[0].Level.Should().Be(2);

        host.RegisterDungeonChest(
                89,
                "KEEPER_VETERAN_CHEST_STANDARD",
                CurrentDungeonTreasureRarity.Common)
            .Should()
            .BeTrue();
        host.ApplyLootChestFactor(89, 3.4d * 1.0d).Should().BeTrue();
        host.GetRunsSnapshot(BaseUtc.AddSeconds(20))[0].Level.Should().Be(0);

        host.ApplyMobObserved(16, 1000 * 1.20 * 1.84, runGuid, mobCatalog)
            .Should()
            .BeFalse();
        host.GetRunsSnapshot(BaseUtc.AddSeconds(30))[0].Level.Should().Be(0);
    }

    [Test]
    public void V10Modes_HandleDragonAreaStaticDungeonMistsAndFloorLifecycle()
    {
        var host = new CurrentDungeonSessionHost();
        var mistsCatalog = new MistsCatalog([
            new MistsCatalogEntry("MISTS_MAP_T7", "POOL", "7", "FOREST")
        ]);

        // 1. Mists with Duo exit + catalog tier.
        host.AddRandomDungeonExit(new CurrentDungeonExitInfo(
            1,
            "1001",
            new CurrentDungeonWorldPosition(1, 1),
            "MISTS_DUO_EPIC",
            "MISTS",
            Level: 3,
            IsAlreadyEntered: false));
        var mistsGuid = Guid.NewGuid();
        host.EnterCluster(
            CreateTransition(
                CurrentDungeonMapType.Mists,
                mistsGuid,
                sourceClusterIndex: "1001",
                sourceExitPosition: new CurrentDungeonWorldPosition(1, 1),
                worldMapDataType: "MISTS_MAP_T7",
                partySize: 2,
                utcNow: BaseUtc),
            mistsCatalog);
        host.AddValue(
                500,
                CurrentDungeonValueType.BrecilianStanding,
                BaseUtc.AddSeconds(30))
            .Should()
            .BeTrue();

        // 2. Dragon Area completes Mists, resolves PortalSize from POI & defaults chest rarity to Common.
        var dragonGuid = Guid.NewGuid();
        var enterDragon = host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.DragonArea,
            dragonGuid,
            sourceClusterIndex: "3005",
            partySize: 4,
            utcNow: BaseUtc.AddMinutes(2)));
        enterDragon.CompletedRunCount.Should().Be(1);
        host.RegisterDungeonChest(
                200,
                "DRAGON_AREA_CHEST_ELITE_UNKNOWN",
                CurrentDungeonTreasureRarity.Unknown)
            .Should()
            .BeTrue();
        var opened = host.UpdateDungeonChest(
            200,
            isAnyEntityInParty: true,
            isOpened: true,
            rarity: CurrentDungeonTreasureRarity.Unknown,
            utcNow: BaseUtc.AddMinutes(3));
        opened.Opened.Should().BeTrue();
        opened.TrackedRarity.Should().Be(CurrentDungeonTreasureRarity.Common);

        // 3. Static Dungeon gets fresh run GUID, uses sourceClusterIndex, ignores Might/Favor.
        var staticOverride = Guid.NewGuid();
        var enterStatic = host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.StaticDungeon,
            mapGuid: Guid.NewGuid(),
            sourceClusterIndex: "2004",
            clusterSourceClusterIndex: "9999",
            clusterIndex: "SWAMP_DNG-MOR_01",
            clusterTier: CurrentDungeonTier.T8,
            partySize: 5,
            utcNow: BaseUtc.AddMinutes(5),
            staticGuidOverride: staticOverride));
        enterStatic.CompletedRunCount.Should().Be(1);
        host.CurrentGuid.Should().Be(staticOverride);
        host.AddValue(
                100_000,
                CurrentDungeonValueType.Fame,
                BaseUtc.AddMinutes(6))
            .Should()
            .BeTrue();
        host.AddValue(
                500,
                CurrentDungeonValueType.Might,
                BaseUtc.AddMinutes(6))
            .Should()
            .BeFalse();

        // Leave to normal zone completes Static Dungeon.
        var leave = host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.Unknown,
            mapGuid: null,
            utcNow: BaseUtc.AddMinutes(10)));
        leave.CompletedRunCount.Should().Be(1);

        var runs = host.GetRunsSnapshot();
        runs.Should().HaveCount(3);
        runs[0].Mode.Should().Be(CurrentDungeonMode.StaticDungeon);
        runs[0].MainMapIndex.Should().Be("2004");
        runs[0].Faction.Should().Be(CurrentDungeonFaction.Morgana);
        runs[0].Tier.Should().Be(CurrentDungeonTier.T8);
        runs[0].Fame.Should().Be(100_000);
        runs[0].Might.Should().Be(0);

        runs[1].Mode.Should().Be(CurrentDungeonMode.DragonArea);
        runs[1].DragonAreaPortalSize.Should()
            .Be(CurrentDungeonDragonAreaPortalSize.Large);
        runs[1].Events.Should().ContainSingle(x =>
            x.Id == 200
            && x.IsBossChest
            && x.Rarity == CurrentDungeonTreasureRarity.Common);

        runs[2].Mode.Should().Be(CurrentDungeonMode.Mists);
        runs[2].Tier.Should().Be(CurrentDungeonTier.T7);
        runs[2].MistsType.Should().Be(CurrentDungeonMistsType.Duo);
        runs[2].MistsRarity.Should().Be(CurrentDungeonMistsRarity.Epic);
        runs[2].BrecilianStanding.Should().Be(500);
    }

    [Test]
    public void AbyssalPendingChestsLootSourcesCombatEventsCheckpointsAndDeletesWork()
    {
        var host = new CurrentDungeonSessionHost();
        var abyssalGuid = Guid.NewGuid();
        var abyssalFloor2 = Guid.NewGuid();
        host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.AbyssalDepths,
            abyssalGuid,
            utcNow: BaseUtc));
        host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.AbyssalDepths,
            abyssalFloor2,
            utcNow: BaseUtc.AddMinutes(1)));

        // Pending chest does not appear until opened by party; caches rarity before open.
        host.RegisterDungeonChest(
                77,
                "HIGHLAND_DEAD_DNG_HELL_CHEST",
                CurrentDungeonTreasureRarity.Unknown)
            .Should()
            .BeTrue();
        host.UpdateDungeonChest(
                77,
                isAnyEntityInParty: true,
                isOpened: false,
                rarity: CurrentDungeonTreasureRarity.Legendary,
                utcNow: BaseUtc.AddMinutes(1).AddSeconds(10))
            .Opened
            .Should()
            .BeFalse();
        host.GetRunsSnapshot()[0].Events.Should().BeEmpty();

        var open = host.UpdateDungeonChest(
            77,
            isAnyEntityInParty: true,
            isOpened: true,
            rarity: CurrentDungeonTreasureRarity.Unknown,
            utcNow: BaseUtc.AddMinutes(2));
        open.Opened.Should().BeTrue();
        open.TrackedRarity.Should().Be(CurrentDungeonTreasureRarity.Legendary);

        // Local loot from chest container + SILVERBAG exclusion.
        var containerGuid = Guid.NewGuid();
        var interactGuid = Guid.NewGuid();
        host.SetCurrentItemContainer(
            new CurrentDungeonItemContainer(containerGuid, 77, [1001, 1002]));
        host.AddDiscoveredItem(new CurrentDungeonDiscoveredItem(
            1001,
            10,
            1,
            500_000_000,
            BaseUtc.AddMinutes(2)));
        host.AddDiscoveredItem(new CurrentDungeonDiscoveredItem(
            1002,
            11,
            1,
            100_000_000,
            BaseUtc.AddMinutes(2)));

        host.AddLocalPlayerLootFromObjectIds(
                [1001, 1001, 1002],
                containerGuid,
                interactGuid,
                interactGuid,
                index => index == 10 ? "T8_MAIN_AXE" : "T4_SILVERBAG_NONTRADABLE")
            .Should()
            .Be(1);

        host.RecordDied("Rival", "LocalHero", "LocalHero").Should().BeTrue();
        host.RecordDied("LocalHero", "BossPlayer", "LocalHero").Should().BeTrue();

        var abyssalRun = host.GetRunsSnapshot()[0];
        abyssalRun.FloorCount.Should().Be(2);
        abyssalRun.Loot.Should().ContainSingle(x =>
            x.UniqueName == "T8_MAIN_AXE"
            && x.SourceObjectId == 77
            && x.SourceType == CurrentDungeonLootSourceType.Chest);
        abyssalRun.CombatEvents.Should().HaveCount(2);
        abyssalRun.KillStatus.Should()
            .Be(CurrentDungeonKillStatus.LocalPlayerDead);

        // Expedition checkpoints + DeleteZeroFameCompleted keeps active run.
        var expeditionGuid = Guid.NewGuid();
        host.EnterCluster(CreateTransition(
            CurrentDungeonMapType.Expedition,
            expeditionGuid,
            utcNow: BaseUtc.AddMinutes(5)));
        host.UpdateCheckPoint(
                1,
                CurrentDungeonCheckPointStatus.Active,
                CurrentDungeonMapType.Expedition)
            .Should()
            .BeTrue();
        host.UpdateCheckPoint(
                1,
                CurrentDungeonCheckPointStatus.Done,
                CurrentDungeonMapType.Expedition)
            .Should()
            .BeTrue();

        // Abyssal is Done with 0 Fame, Expedition is Active with 0 Fame.
        host.DeleteZeroFameCompleted().Should().Be(1);
        var remaining = host.GetRunsSnapshot();
        remaining.Should().ContainSingle(x =>
            x.Mode == CurrentDungeonMode.Expedition
            && x.CheckPoints.Single().Status
               == CurrentDungeonCheckPointStatus.Done);
    }

    [Test]
    public async Task Lifecycle_IntegratesWithGlobalSaveAndServerUserDataTransitions()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var paths = new IsolatedServerUserDataPaths(directory);
            var euScope = paths.ForServer(AlbionServerLocation.Europe);
            var asiaScope = paths.ForServer(AlbionServerLocation.Asia);
            Directory.CreateDirectory(euScope.Directory);
            Directory.CreateDirectory(asiaScope.Directory);

            var euStorePath = Path.Combine(
                euScope.Directory,
                CurrentDungeonSessionLifecycle.DefaultFileName);
            var asiaStorePath = Path.Combine(
                asiaScope.Directory,
                CurrentDungeonSessionLifecycle.DefaultFileName);

            // Seed Europe with 1 valid + 1 expired (>2 years) run.
            var seedStore = new CurrentDungeonStore(euStorePath);
            seedStore.Save([
                new CurrentDungeonRunRecord
                {
                    Mode = CurrentDungeonMode.Solo,
                    MapType = CurrentDungeonMapType.RandomDungeon,
                    MainMapIndex = "1001",
                    GuidList = [Guid.NewGuid()],
                    EnterDungeonFirstTimeUtc = BaseUtc.AddDays(-5),
                    TotalRunTimeInSeconds = 120,
                    Status = CurrentDungeonStatus.Done,
                    Fame = 10_000
                },
                new CurrentDungeonRunRecord
                {
                    Mode = CurrentDungeonMode.Solo,
                    MapType = CurrentDungeonMapType.RandomDungeon,
                    MainMapIndex = "1001",
                    GuidList = [Guid.NewGuid()],
                    EnterDungeonFirstTimeUtc = BaseUtc.AddYears(-3),
                    TotalRunTimeInSeconds = 120,
                    Status = CurrentDungeonStatus.Done,
                    Fame = 5_000
                }
            ]);

            var activeLifecycle = new CurrentDungeonSessionLifecycle(
                new CurrentDungeonStore(euStorePath));
            var load = await activeLifecycle.StartupLoadAsync(BaseUtc);
            load.Status.Should().Be(CurrentDungeonLoadStatus.Loaded);
            load.ExpiredCount.Should().Be(1);
            load.Runs.Should().ContainSingle(x => x.Fame == 10_000);

            // Completing a Dragon Area run auto-saves to Europe store.
            var dragonGuid = Guid.NewGuid();
            await activeLifecycle.EnterClusterAsync(CreateTransition(
                CurrentDungeonMapType.DragonArea,
                dragonGuid,
                utcNow: BaseUtc));
            await activeLifecycle.MutateAsync(h =>
                h.AddValue(
                    75_000,
                    CurrentDungeonValueType.Fame,
                    BaseUtc.AddMinutes(1)));
            await activeLifecycle.EnterClusterAsync(CreateTransition(
                CurrentDungeonMapType.Unknown,
                mapGuid: null,
                utcNow: BaseUtc.AddMinutes(2)));

            var reloadedEu = new CurrentDungeonStore(euStorePath).Load(BaseUtc);
            reloadedEu.Runs.Should().HaveCount(2);
            reloadedEu.Runs.Should().Contain(x =>
                x.Mode == CurrentDungeonMode.DragonArea && x.Fame == 75_000);

            // Wire into GlobalSaveCoordinator and ServerUserDataTransitionCoordinator.
            GlobalSaveCoordinator CreateGlobalSave(
                CurrentDungeonSessionLifecycle lifecycle)
            {
                var participants = Enum.GetValues<TrackingSaveFeature>()
                    .ToDictionary(
                        feature => feature,
                        feature => feature == TrackingSaveFeature.Dungeons
                            ? SessionGlobalSaveParticipants.Dungeons(lifecycle)
                            : new GlobalSaveParticipant(
                                (_, _) => Task.CompletedTask,
                                _ => Task.CompletedTask,
                                (_, _) => Task.CompletedTask));
                var services = new GlobalSaveServices(
                    _ => Task.CompletedTask,
                    () => true,
                    _ => Task.CompletedTask,
                    () => { },
                    _ => { });
                return new GlobalSaveCoordinator(participants, services);
            }

            var coordinator = CreateGlobalSave(activeLifecycle);
            var transitionCoordinator = new ServerUserDataTransitionCoordinator(
                paths,
                AlbionServerLocation.Europe,
                new ServerUserDataTransitionBindings(
                    scope => Directory.CreateDirectory(scope.Directory),
                    async (_, nowUtc, ct) =>
                        await ServerUserDataGlobalSaveAdapter.SaveAsync(
                            coordinator,
                            nowUtc,
                            ct),
                    async (scope, nowUtc, ct) =>
                    {
                        var storePath = Path.Combine(
                            scope.Directory,
                            CurrentDungeonSessionLifecycle.DefaultFileName);
                        activeLifecycle = new CurrentDungeonSessionLifecycle(
                            new CurrentDungeonStore(storePath));
                        await activeLifecycle.StartupLoadAsync(nowUtc, ct);
                        coordinator = CreateGlobalSave(activeLifecycle);
                    },
                    (_, _) => Task.CompletedTask,
                    (_, _) => Task.CompletedTask,
                    failure => throw failure.Exception),
                initialDataLoaded: true);

            var switched = await transitionCoordinator
                .DetectedServerChangedAsync(
                    AlbionServerLocation.Asia,
                    BaseUtc.AddMinutes(5));
            switched.Status.Should()
                .Be(ServerUserDataTransitionStatus.Completed);
            switched.ActiveScope!.Server.Should().Be(AlbionServerLocation.Asia);
            (await activeLifecycle.GetRunsSnapshotAsync()).Should().BeEmpty();

            // Record an Asia run and stop via GlobalSaveCoordinator.
            await activeLifecycle.EnterClusterAsync(CreateTransition(
                CurrentDungeonMapType.StaticDungeon,
                Guid.NewGuid(),
                sourceClusterIndex: "4001",
                utcNow: BaseUtc.AddMinutes(6)));
            await activeLifecycle.EnterClusterAsync(CreateTransition(
                CurrentDungeonMapType.Unknown,
                null,
                utcNow: BaseUtc.AddMinutes(8)));

            var stopOutcome = await coordinator.StopAsync(
                BaseUtc.AddMinutes(9));
            stopOutcome.Should().Be(GlobalSaveOutcome.Completed);
            activeLifecycle.IsQuiesced.Should().BeTrue();
            activeLifecycle.IsStopped.Should().BeTrue();

            var postQuiesce = () => activeLifecycle.EnterClusterAsync(
                CreateTransition(
                    CurrentDungeonMapType.Mists,
                    Guid.NewGuid(),
                    utcNow: BaseUtc.AddMinutes(10)));
            await postQuiesce.Should()
                .ThrowAsync<InvalidOperationException>();

            new CurrentDungeonStore(asiaStorePath).Load(BaseUtc).Runs.Should()
                .ContainSingle(x =>
                    x.Mode == CurrentDungeonMode.StaticDungeon
                    && x.MainMapIndex == "4001");
            new CurrentDungeonStore(euStorePath).Load(BaseUtc).Runs.Should()
                .HaveCount(2);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static CurrentDungeonClusterTransition CreateTransition(
        CurrentDungeonMapType mapType,
        Guid? mapGuid,
        string sourceClusterIndex = "1000",
        string clusterSourceClusterIndex = "1000",
        CurrentDungeonWorldPosition? sourceExitPosition = null,
        string clusterIndex = "",
        string clusterFile = "",
        string clusterUniqueName = "",
        string clusterUniqueClusterName = "",
        string worldMapDataType = "",
        CurrentDungeonMistsRarity clusterMistsRarity =
            CurrentDungeonMistsRarity.Unknown,
        CurrentDungeonTier clusterTier = CurrentDungeonTier.Unknown,
        CurrentDungeonTier mistsDungeonTier = CurrentDungeonTier.Unknown,
        int partySize = 1,
        bool isTrackingAllowedByMainCharacter = true,
        DateTime? utcNow = null,
        Guid? staticGuidOverride = null)
    {
        return new CurrentDungeonClusterTransition(
            mapType,
            mapGuid,
            sourceClusterIndex,
            clusterSourceClusterIndex,
            sourceExitPosition,
            clusterIndex,
            clusterFile,
            clusterUniqueName,
            clusterUniqueClusterName,
            worldMapDataType,
            clusterMistsRarity,
            clusterTier,
            mistsDungeonTier,
            partySize,
            isTrackingAllowedByMainCharacter,
            utcNow ?? BaseUtc,
            staticGuidOverride);
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-dungeon-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
