using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using WpfCheckPointDto = StatisticsAnalysisTool.Dungeon.Models.CheckPointDto;
using WpfCheckPointStatus = StatisticsAnalysisTool.Enumerations.CheckPointStatus;
using WpfChestStatus = StatisticsAnalysisTool.Enumerations.ChestStatus;
using WpfCityFaction = StatisticsAnalysisTool.Enumerations.CityFaction;
using WpfDragonAreaPortalSize = StatisticsAnalysisTool.Cluster.DragonAreaPortalSize;
using WpfDragonAreaPortalSizeResolver = StatisticsAnalysisTool.Cluster.DragonAreaPortalSizeResolver;
using WpfDungeonCombatEventDto = StatisticsAnalysisTool.Dungeon.Models.DungeonCombatEventDto;
using WpfDungeonData = StatisticsAnalysisTool.Dungeon.DungeonData;
using WpfDungeonDto = StatisticsAnalysisTool.Dungeon.Models.DungeonDto;
using WpfDungeonEventDto = StatisticsAnalysisTool.Dungeon.Models.DungeonEventDto;
using WpfDungeonLootSourceType = StatisticsAnalysisTool.Enumerations.DungeonLootSourceType;
using WpfDungeonMode = StatisticsAnalysisTool.Dungeon.DungeonMode;
using WpfDungeonStatus = StatisticsAnalysisTool.Enumerations.DungeonStatus;
using WpfEventType = StatisticsAnalysisTool.Dungeon.EventType;
using WpfFaction = StatisticsAnalysisTool.Dungeon.Faction;
using WpfKillStatus = StatisticsAnalysisTool.Dungeon.KillStatus;
using WpfLootDto = StatisticsAnalysisTool.Dungeon.Models.LootDto;
using WpfMapType = StatisticsAnalysisTool.Cluster.MapType;
using WpfMistsRarity = StatisticsAnalysisTool.Cluster.MistsRarity;
using WpfMistsRarityResolver = StatisticsAnalysisTool.Cluster.MistsRarityResolver;
using WpfMistsType = StatisticsAnalysisTool.Cluster.MistsType;
using WpfMistsTypeResolver = StatisticsAnalysisTool.Cluster.MistsTypeResolver;
using WpfShrineBuff = StatisticsAnalysisTool.Enumerations.ShrineBuff;
using WpfShrineType = StatisticsAnalysisTool.Enumerations.ShrineType;
using WpfTier = StatisticsAnalysisTool.Enumerations.Tier;
using WpfTreasureRarity = StatisticsAnalysisTool.Enumerations.TreasureRarity;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentDungeonFoundationTests
{
    [Test]
    public void PortableEnums_MatchActualWpfNumericValuesExactly()
    {
        AssertEnumValuesMatch<CurrentDungeonMode, WpfDungeonMode>();
        AssertEnumValuesMatch<CurrentDungeonMapType, WpfMapType>();
        AssertEnumValuesMatch<CurrentDungeonFaction, WpfFaction>();
        AssertEnumValuesMatch<CurrentDungeonTier, WpfTier>();
        AssertEnumValuesMatch<CurrentDungeonCityFaction, WpfCityFaction>();
        AssertEnumValuesMatch<CurrentDungeonStatus, WpfDungeonStatus>();
        AssertEnumValuesMatch<CurrentDungeonKillStatus, WpfKillStatus>();
        AssertEnumValuesMatch<CurrentDungeonEventType, WpfEventType>();
        AssertEnumValuesMatch<CurrentDungeonChestStatus, WpfChestStatus>();
        AssertEnumValuesMatch<CurrentDungeonTreasureRarity, WpfTreasureRarity>();
        AssertEnumValuesMatch<CurrentDungeonShrineType, WpfShrineType>();
        AssertEnumValuesMatch<CurrentDungeonShrineBuff, WpfShrineBuff>();
        AssertEnumValuesMatch<CurrentDungeonMistsRarity, WpfMistsRarity>();
        AssertEnumValuesMatch<CurrentDungeonMistsType, WpfMistsType>();
        AssertEnumValuesMatch<CurrentDungeonDragonAreaPortalSize, WpfDragonAreaPortalSize>();
        AssertEnumValuesMatch<CurrentDungeonLootSourceType, WpfDungeonLootSourceType>();
        AssertEnumValuesMatch<CurrentDungeonCheckPointStatus, WpfCheckPointStatus>();
    }

    [TestCase("")]
    [TestCase("HD_SHRINE_WRATH_BUFF")]
    [TestCase("CORRUPTED_LAIR_01")]
    [TestCase("STATIC_HELL_DUNGEON")]
    [TestCase("HELL_STD_PVP")]
    [TestCase("HELLGATE_2V2")]
    [TestCase("T6_RANDOM_DUNGEON_SOLO_LEVEL1")]
    [TestCase("GENERAL_SHRINE_COMBAT_BUFF")]
    [TestCase("T7_RANDOM_DUNGEON_VETERAN_LEVEL2")]
    [TestCase("T5_DUNGEON_HALLOWEEN")]
    [TestCase("T8_AVALON_RANDOM_DUNGEON")]
    [TestCase("UNRECOGNIZED")]
    public void GetDungeonMode_MatchesActualWpfDungeonData(string value)
    {
        ((int)CurrentDungeonRules.GetDungeonMode(value)).Should()
            .Be((int)WpfDungeonData.GetDungeonMode(value));
    }

    [TestCase("T5_EXIT_AVALON")]
    [TestCase("T6_RANDOM_EXIT_SOLO")]
    [TestCase("T8_RANDOM_EXIT_STANDARD")]
    [TestCase("T9_INVALID_EXIT")]
    [TestCase("MISTS_SOLO_COMMON")]
    [TestCase("")]
    public void ExitModeAndTier_MatchActualWpfDungeonData(string value)
    {
        ((int)CurrentDungeonRules.GetRandomDungeonModeFromExit(value)).Should()
            .Be((int)WpfDungeonData.GetRandomDungeonModeFromExit(value));
        ((int)CurrentDungeonRules.GetDungeonTierFromExit(value)).Should()
            .Be((int)WpfDungeonData.GetDungeonTierFromExit(value));
    }

    [TestCase("DUNGEON_BLACK_1")]
    [TestCase("DUNGEON_BLACK_2")]
    [TestCase("DUNGEON_BLACK_6")]
    [TestCase("DUNGEON_BLACK_9")]
    [TestCase("DUNGEON_BLACK")]
    [TestCase("DUNGEON_ORANGE")]
    [TestCase("DUNGEON_RED")]
    [TestCase("DUNGEON_YELLOW")]
    [TestCase("DUNGEON_SAFE")]
    [TestCase("DUNGEON_BLUE")]
    [TestCase("UNKNOWN")]
    [TestCase("")]
    public void HitPointsAndZoneLootFactors_MatchActualWpfDungeonData(
        string dungeonType)
    {
        CurrentDungeonRules.GetDungeonMobHitPointsFactor(dungeonType).Should()
            .Be(WpfDungeonData.GetDungeonMobHitPointsFactor(dungeonType));
        CurrentDungeonRules.GetDungeonZoneLootFactor(dungeonType).Should()
            .Be(WpfDungeonData.GetDungeonZoneLootFactor(dungeonType));
    }

    [TestCase(2.6, 2.6, 0)]
    [TestCase(2.6 * 1.4268, 2.6, 1)]
    [TestCase(2.6 * 1.8768, 2.6, 2)]
    [TestCase(2.6 * 2.4332, 2.6, 3)]
    [TestCase(2.6 * 3.1832, 2.6, 4)]
    [TestCase(5.0, 2.6, -1)]
    [TestCase(0.0, 2.6, -1)]
    [TestCase(2.6, 0.0, -1)]
    public void GetDungeonLevelFromLootFactor_MatchesActualWpfDungeonData(
        double combinedFactor,
        double zoneFactor,
        int expectedLevel)
    {
        var actual = CurrentDungeonRules.GetDungeonLevelFromLootFactor(
            combinedFactor,
            zoneFactor);
        var wpf = WpfDungeonData.GetDungeonLevelFromLootFactor(
            combinedFactor,
            zoneFactor);

        actual.Should().Be(wpf).And.Be(expectedLevel);
    }

    [TestCase("HIGHLAND_DEAD_DNG_HELL_BUFFSHRINE")]
    [TestCase("HELLGATE_CHEST")]
    [TestCase("CORRUPTED_CHEST")]
    [TestCase("SWAMP_GREEN_DNG-KPR_01")]
    [TestCase("STEPPE_KPR_STATIC")]
    [TestCase("FOREST_HERETIC_01")]
    [TestCase("HIGHLAND_DNG-MOR_02")]
    [TestCase("MOUNTAIN_MOR_BOSS")]
    [TestCase("SWAMP_DNG-UND_03")]
    [TestCase("STEPPE_UND_CRYPT")]
    [TestCase("AVALON_ROAD_CHEST")]
    [TestCase("UNKNOWN")]
    public void GetFaction_MatchesActualWpfDungeonData(string value)
    {
        ((int)CurrentDungeonRules.GetFaction(value)).Should()
            .Be((int)WpfDungeonData.GetFaction(value));
    }

    [TestCase("SHRINE_COMBAT_STANDARD")]
    [TestCase("SHRINE_SILVER_STANDARD")]
    [TestCase("SHRINE_FAME_STANDARD")]
    [TestCase("T6_BOOKCHEST_RARE")]
    [TestCase("STATIC_DUNGEON_REWARD_RARE")]
    [TestCase("HIGHLAND_DEAD_DNG_HELL_CHEST_LEGENDARY")]
    [TestCase("DRAGON_AREA_CHEST_SOLO_UNCOMMON")]
    [TestCase("BOSS_CHEST_STANDARD")]
    [TestCase("BOSS_BUFF_SHRINE")]
    [TestCase("BOSSLAIR_REWARD")]
    [TestCase("AVALON_ELITE_CHEST_RARE")]
    public void EventChestBossAndShrineRules_MatchActualWpfDungeonData(
        string value)
    {
        ((int)CurrentDungeonRules.GetDungeonEventType(value)).Should()
            .Be((int)WpfDungeonData.GetDungeonEventType(value));
        ((int)CurrentDungeonRules.GetChestRarity(value)).Should()
            .Be((int)WpfDungeonData.GetChestRarity(value));
        CurrentDungeonRules.IsBossChest(value).Should()
            .Be(WpfDungeonData.IsBossChest(value));
        ((int)CurrentDungeonRules.GetShrineBuff(value)).Should()
            .Be((int)WpfDungeonData.GetShrineBuff(value));
        ((int)CurrentDungeonRules.GetShrineType(value)).Should()
            .Be((int)WpfDungeonData.GetShrineType(value));

        foreach (var mode in Enum.GetValues<CurrentDungeonMode>())
        {
            CurrentDungeonRules.IsRandomDungeonLootChest(value, mode).Should()
                .Be(WpfDungeonData.IsRandomDungeonLootChest(
                    value,
                    (WpfDungeonMode)(int)mode));
        }
    }

    [TestCase("DRAGON_AREA_PORTAL_SMALL")]
    [TestCase("DRAGON_AREA_CHEST_SOLO_RARE")]
    [TestCase("DRAGON_AREA_PORTAL_MEDIUM")]
    [TestCase("DRAGON_AREA_CHEST_VETERAN_COMMON")]
    [TestCase("DRAGON_AREA_PORTAL_LARGE")]
    [TestCase("DRAGON_AREA_CHEST_ELITE_LEGENDARY")]
    [TestCase("OTHER_PORTAL_SMALL")]
    [TestCase("")]
    public void DragonAreaPortalSizeResolver_MatchesActualWpf(string uniqueName)
    {
        ((int)CurrentDungeonRules.ResolveDragonAreaPortalSize(uniqueName))
            .Should()
            .Be((int)WpfDragonAreaPortalSizeResolver.FromUniqueName(uniqueName));
    }

    [TestCase("MISTS_SOLO_COMMON")]
    [TestCase("MISTS_DUO_EPIC")]
    [TestCase("OTHER_MISTS")]
    [TestCase("")]
    public void MistsTypeAndRarityResolvers_MatchActualWpf(string uniqueName)
    {
        ((int)CurrentDungeonRules.ResolveMistsType(uniqueName)).Should()
            .Be((int)WpfMistsTypeResolver.FromUniqueName(uniqueName));

        for (var i = -1; i <= 6; i++)
        {
            ((int)CurrentDungeonRules.ResolveMistsRarity(i)).Should()
                .Be((int)WpfMistsRarityResolver.FromValue(i));
        }
    }

    [Test]
    public void ResolveOpenedChestRarity_DefaultsDragonAreaToCommonWhenUnknown()
    {
        CurrentDungeonRules.ResolveOpenedChestRarity(
                CurrentDungeonMode.DragonArea,
                CurrentDungeonTreasureRarity.Unknown,
                CurrentDungeonTreasureRarity.Unknown)
            .Should()
            .Be(CurrentDungeonTreasureRarity.Common);
        CurrentDungeonRules.ResolveOpenedChestRarity(
                CurrentDungeonMode.Solo,
                CurrentDungeonTreasureRarity.Unknown,
                CurrentDungeonTreasureRarity.Unknown)
            .Should()
            .Be(CurrentDungeonTreasureRarity.Unknown);
        CurrentDungeonRules.ResolveOpenedChestRarity(
                CurrentDungeonMode.DragonArea,
                CurrentDungeonTreasureRarity.Rare,
                CurrentDungeonTreasureRarity.Legendary)
            .Should()
            .Be(CurrentDungeonTreasureRarity.Legendary);
    }

    [Test]
    public void Codec_RoundTripsActualWpfDungeonDtosAcrossV10ModesAndMigrations()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var soloGuid = Guid.NewGuid();
        var dragonGuid = Guid.NewGuid();
        var staticGuid = Guid.NewGuid();
        var mistsGuid = Guid.NewGuid();
        var expiredGuid = Guid.NewGuid();

        var wpfDtos = new List<WpfDungeonDto>
        {
            new()
            {
                Mode = WpfDungeonMode.DragonArea,
                MapType = WpfMapType.DragonArea,
                MainMapIndex = "3005",
                GuidList = [dragonGuid],
                Tier = WpfTier.T7,
                Faction = WpfFaction.Unknown,
                EnterDungeonFirstTime = now.AddHours(-1),
                TotalRunTimeInSeconds = 420,
                PartySize = 0, // should clamp to 1
                Status = WpfDungeonStatus.Done,
                Fame = 85_000,
                Silver = 12_000,
                Might = 600,
                Favor = 1_200,
                DragonAreaPortalSize = WpfDragonAreaPortalSize.Unknown,
                Events =
                [
                    new WpfDungeonEventDto
                    {
                        Id = 101,
                        Opened = now.AddMinutes(-55),
                        IsBossChest = true,
                        IsChestOpen = true,
                        Rarity = WpfTreasureRarity.Rare,
                        Status = WpfChestStatus.Open,
                        Type = WpfEventType.Chest,
                        UniqueName = "DRAGON_AREA_CHEST_VETERAN_RARE"
                    }
                ],
                Loot =
                [
                    new WpfLootDto
                    {
                        UniqueName = "T7_MAIN_SWORD",
                        UtcDiscoveryTime = now.AddMinutes(-54),
                        Quantity = 2,
                        EstimatedMarketValueInternal = 500_000_000,
                        SourceObjectId = 101,
                        SourceName = "DRAGON_AREA_CHEST_VETERAN_RARE",
                        SourceType = WpfDungeonLootSourceType.Chest
                    }
                ],
                KillStatus = WpfKillStatus.OpponentDead,
                DiedName = "Rival",
                KilledBy = "LocalHero"
            },
            new()
            {
                Mode = WpfDungeonMode.Solo,
                MapType = WpfMapType.RandomDungeon,
                MainMapIndex = "1001",
                GuidList = [soloGuid],
                Tier = WpfTier.T6,
                Level = 2,
                Faction = WpfFaction.Undead,
                CityFaction = WpfCityFaction.Lymhurst,
                EnterDungeonFirstTime = now.AddHours(-3),
                TotalRunTimeInSeconds = 300,
                PartySize = 2,
                Status = WpfDungeonStatus.Done,
                Fame = 40_000,
                FactionCoins = 500,
                LegacyFactionFlags = 1_250,
                CombatEvents =
                [
                    new WpfDungeonCombatEventDto
                    {
                        Status = WpfKillStatus.LocalPlayerDead,
                        DiedName = "LocalHero",
                        KilledBy = "Ganker"
                    }
                ]
            },
            new()
            {
                Mode = WpfDungeonMode.StaticDungeon,
                MapType = WpfMapType.StaticDungeon,
                MainMapIndex = "2004",
                GuidList = [staticGuid],
                Tier = WpfTier.T8,
                Faction = WpfFaction.Morgana,
                EnterDungeonFirstTime = now.AddHours(-2),
                TotalRunTimeInSeconds = 600,
                PartySize = 5,
                Status = WpfDungeonStatus.Done,
                Fame = 120_000,
                ReSpec = 30_000,
                Silver = 25_000,
                Might = 999 // StaticDungeon does not track Might/Favor
            },
            new()
            {
                Mode = WpfDungeonMode.Mists,
                MapType = WpfMapType.Mists,
                MainMapIndex = "4001",
                GuidList = [mistsGuid],
                Tier = WpfTier.T6,
                Faction = WpfFaction.Mists,
                EnterDungeonFirstTime = now.AddMinutes(-30),
                TotalRunTimeInSeconds = 900,
                PartySize = 2,
                Status = WpfDungeonStatus.Done,
                MistsRarity = WpfMistsRarity.Epic,
                MistsType = WpfMistsType.Duo,
                BrecilianStanding = 350,
                Might = 1_100,
                Favor = 2_200
            },
            new()
            {
                Mode = WpfDungeonMode.Solo,
                MapType = WpfMapType.RandomDungeon,
                GuidList = [expiredGuid],
                EnterDungeonFirstTime = now.AddYears(-2).AddSeconds(-1),
                Status = WpfDungeonStatus.Done
            },
            new()
            {
                Mode = WpfDungeonMode.Unknown,
                EnterDungeonFirstTime = now.AddMinutes(-10),
                Status = WpfDungeonStatus.Done
            }
        };

        var wpfJson = JsonSerializer.SerializeToUtf8Bytes(wpfDtos);
        // Also verify raw legacy "FactionFlags" property works directly.
        var jsonWithLegacyFlags = System.Text.Encoding.UTF8.GetString(wpfJson)
            .Replace("\"FactionStanding\":1250", "\"FactionStanding\":0,\"FactionFlags\":1250");
        var decodedOk = CurrentDungeonCodec.TryDecode(
            System.Text.Encoding.UTF8.GetBytes(jsonWithLegacyFlags),
            retentionUtcNow: now,
            out var decoded);

        decodedOk.Should().BeTrue();
        decoded.ExpiredCount.Should().Be(1);
        decoded.InvalidCount.Should().Be(1);
        decoded.Runs.Should().HaveCount(4);

        // Loaded ascending by EnterDungeonFirstTimeUtc matching DungeonController.
        decoded.Runs.Select(x => x.Mode).Should().Equal(
            CurrentDungeonMode.Solo,
            CurrentDungeonMode.StaticDungeon,
            CurrentDungeonMode.DragonArea,
            CurrentDungeonMode.Mists);

        var solo = decoded.Runs[0];
        solo.FactionStanding.Should().Be(1_250);
        solo.Level.Should().Be(2);
        solo.CityFaction.Should().Be(CurrentDungeonCityFaction.Lymhurst);
        solo.CombatEvents.Should().ContainSingle(x =>
            x.Status == CurrentDungeonKillStatus.LocalPlayerDead
            && x.KilledBy == "Ganker");

        var staticRun = decoded.Runs[1];
        staticRun.Might.Should().Be(0);
        staticRun.PartySize.Should().Be(5);

        var dragon = decoded.Runs[2];
        dragon.Faction.Should().Be(CurrentDungeonFaction.DragonArea);
        dragon.DragonAreaPortalSize.Should()
            .Be(CurrentDungeonDragonAreaPortalSize.Medium);
        dragon.PartySize.Should().Be(1);
        dragon.CombatEvents.Should().ContainSingle(x =>
            x.Status == CurrentDungeonKillStatus.OpponentDead
            && x.DiedName == "Rival"
            && x.KilledBy == "LocalHero");
        dragon.Loot.Should().ContainSingle(x =>
            x.SourceObjectId == 101
            && x.SourceType == CurrentDungeonLootSourceType.Chest
            && Math.Abs(x.TotalEstimatedMarketValue - 100_000d) < 0.001d);

        var mists = decoded.Runs[3];
        mists.MistsType.Should().Be(CurrentDungeonMistsType.Duo);
        mists.MistsRarity.Should().Be(CurrentDungeonMistsRarity.Epic);
        mists.BrecilianStanding.Should().Be(350);

        // Re-encode with portable codec and deserialize back into actual WPF DungeonDto.
        var reEncoded = CurrentDungeonCodec.Encode(
            decoded.Runs.Append(solo with
            {
                Status = CurrentDungeonStatus.Active
            }));
        System.Text.Encoding.UTF8.GetString(reEncoded).Should()
            .NotContain("\"FactionFlags\"");

        var roundTrippedWpf = JsonSerializer.Deserialize<List<WpfDungeonDto>>(
            reEncoded);
        roundTrippedWpf.Should().NotBeNull();
        roundTrippedWpf!.Should().HaveCount(4);
        roundTrippedWpf[0].FactionStanding.Should().Be(1_250);
        roundTrippedWpf[2].DragonAreaPortalSize.Should()
            .Be(WpfDragonAreaPortalSize.Medium);
        roundTrippedWpf[2].Loot[0].SourceType.Should()
            .Be(WpfDungeonLootSourceType.Chest);
        roundTrippedWpf[3].MistsType.Should().Be(WpfMistsType.Duo);
    }

    [Test]
    public void Store_RecoversTmpPreservesMalformedAndEnforcesUnixMode0600()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var filePath = Path.Combine(directory, "DungeonRuns.json");
            var store = new CurrentDungeonStore(filePath);
            var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
            var run = new CurrentDungeonRunRecord
            {
                Mode = CurrentDungeonMode.StaticDungeon,
                MapType = CurrentDungeonMapType.StaticDungeon,
                MainMapIndex = "2004",
                GuidList = [Guid.NewGuid()],
                Tier = CurrentDungeonTier.T7,
                EnterDungeonFirstTimeUtc = now.AddMinutes(-20),
                TotalRunTimeInSeconds = 300,
                PartySize = 4,
                Status = CurrentDungeonStatus.Done,
                Fame = 50_000
            };

            store.Load(now).Status.Should()
                .Be(CurrentDungeonLoadStatus.Missing);

            store.Save([run]).Should().Be(CurrentDungeonSaveStatus.Saved);
            store.Save([run]).Should().Be(CurrentDungeonSaveStatus.Unchanged);
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(filePath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            // Valid .tmp recovers over primary.
            var recoveredRun = run with { Fame = 99_000 };
            File.WriteAllBytes(
                filePath + ".tmp",
                CurrentDungeonCodec.Encode([recoveredRun]));
            var recovered = store.Load(now);
            recovered.Status.Should()
                .Be(CurrentDungeonLoadStatus.RecoveredTemporaryFile);
            recovered.Runs.Should().ContainSingle(x => x.Fame == 99_000);
            File.Exists(filePath + ".tmp").Should().BeFalse();

            // Malformed primary blocks empty overwrite.
            File.WriteAllText(filePath, "{corrupt-json");
            var malformed = store.Load(now);
            malformed.Status.Should().Be(CurrentDungeonLoadStatus.Malformed);
            store.Save([]).Should()
                .Be(CurrentDungeonSaveStatus.BlockedByMalformedHistory);
            File.ReadAllText(filePath).Should().Be("{corrupt-json");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Projection_ComputesV10PeriodAnalyticsEfficiencyAndPlayerLootToggle()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var currentFastRun = new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.Solo,
            MapType = CurrentDungeonMapType.RandomDungeon,
            MainMapIndex = "1001",
            GuidList = [Guid.NewGuid()],
            Tier = CurrentDungeonTier.T7,
            Level = 2,
            EnterDungeonFirstTimeUtc = now.AddMinutes(-20),
            TotalRunTimeInSeconds = 180,
            PartySize = 1,
            Fame = 60_000,
            Silver = 10_000,
            Might = 300,
            Favor = 600,
            Events =
            [
                new CurrentDungeonEventRecord(
                    10,
                    now.AddMinutes(-18),
                    true,
                    true,
                    CurrentDungeonTreasureRarity.Rare,
                    CurrentDungeonChestStatus.Open,
                    CurrentDungeonEventType.Chest,
                    "T7_SOLO_CHEST_RARE",
                    CurrentDungeonShrineType.Unknown,
                    CurrentDungeonShrineBuff.Unknown)
            ],
            Loot =
            [
                new CurrentDungeonLootRecord(
                    "T7_BAG",
                    now.AddMinutes(-18),
                    1,
                    400_000_000, // 40,000 silver
                    10,
                    "T7_SOLO_CHEST_RARE",
                    CurrentDungeonLootSourceType.Chest),
                new CurrentDungeonLootRecord(
                    "T8_PLAYER_WEAPON",
                    now.AddMinutes(-17),
                    1,
                    2_000_000_000, // 200,000 silver (player loot)
                    99,
                    "Ganker",
                    CurrentDungeonLootSourceType.Player)
            ],
            CombatEvents =
            [
                new CurrentDungeonCombatEventRecord(
                    CurrentDungeonKillStatus.LocalPlayerDead,
                    "LocalHero",
                    "Ganker")
            ]
        };

        var currentDragonRun = new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.DragonArea,
            MapType = CurrentDungeonMapType.DragonArea,
            MainMapIndex = "3005",
            GuidList = [Guid.NewGuid()],
            Tier = CurrentDungeonTier.Unknown,
            EnterDungeonFirstTimeUtc = now.AddMinutes(-40),
            TotalRunTimeInSeconds = 360,
            PartySize = 3,
            Fame = 90_000,
            Silver = 5_000,
            DragonAreaPortalSize = CurrentDungeonDragonAreaPortalSize.Large
        };

        var previousRun = new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.Solo,
            MapType = CurrentDungeonMapType.RandomDungeon,
            MainMapIndex = "1001",
            GuidList = [Guid.NewGuid()],
            Tier = CurrentDungeonTier.T7,
            Level = 2,
            EnterDungeonFirstTimeUtc = now.AddMinutes(-90),
            TotalRunTimeInSeconds = 240,
            Fame = 30_000
        };

        var allTiers = Enum.GetValues<CurrentDungeonTier>().ToHashSet();
        var allLevels = new HashSet<int> { -1, 0, 1, 2, 3, 4 };
        var filtered = CurrentDungeonProjection.FilterPeriods(
            [previousRun, currentDragonRun, currentFastRun],
            CurrentDungeonMode.Unknown,
            allTiers,
            allLevels,
            TimeSpan.FromHours(1),
            now);

        filtered.Current.Should().Equal(currentFastRun, currentDragonRun);
        filtered.Previous.Should().Equal(previousRun);

        var withoutPlayerLoot = CurrentDungeonProjection.ComputeAnalytics(
            filtered.Current,
            filtered.Previous,
            isPlayerLootVisible: false,
            resolveMainMapName: index => index == "1001" ? "Lymhurst" : "DragonWilds",
            translate: key => key);

        withoutPlayerLoot.TotalRuns.CurrentValue.Should().Be(2);
        withoutPlayerLoot.TotalRuns.PreviousValue.Should().Be(1);
        withoutPlayerLoot.TotalFame.CurrentValue.Should().Be(150_000);
        withoutPlayerLoot.TotalFame.PreviousValue.Should().Be(30_000);
        withoutPlayerLoot.TotalLootValue.CurrentValue.Should()
            .BeApproximately(40_000d, 0.001d);
        withoutPlayerLoot.MostValuableLoot!.UniqueName.Should().Be("T7_BAG");
        withoutPlayerLoot.Deaths.CurrentValue.Should().Be(1);
        withoutPlayerLoot.HasFastestRun.Should().BeTrue();
        withoutPlayerLoot.FastestRunTimeInSeconds.Should().Be(180);
        withoutPlayerLoot.FastestRunTierEnchantment.Should().Be("T7.2");
        withoutPlayerLoot.FastestRunPartySize.Should().Be(1);
        withoutPlayerLoot.AverageChestsPerRun.Should().Be(0.5);
        withoutPlayerLoot.MostProfitableTierEnchantment.Should().Be("T7.2");
        withoutPlayerLoot.BestDungeonMap.Should().Be("Lymhurst");
        withoutPlayerLoot.EfficiencyEntries.Should().HaveCount(2);
        withoutPlayerLoot.EfficiencyEntries[0].TierEnchantment.Should()
            .Be("T7.2");
        withoutPlayerLoot.EfficiencyEntries[0].LootScore.Should().Be(100d);
        withoutPlayerLoot.EfficiencyEntries[1].TierEnchantment.Should()
            .Be("DRAGONAREA");

        var withPlayerLoot = CurrentDungeonProjection.ComputeAnalytics(
            filtered.Current,
            filtered.Previous,
            isPlayerLootVisible: true,
            resolveMainMapName: index => index == "1001" ? "Lymhurst" : "DragonWilds",
            translate: key => key);

        withPlayerLoot.TotalLootValue.CurrentValue.Should()
            .BeApproximately(240_000d, 0.001d);
        withPlayerLoot.MostValuableLoot!.UniqueName.Should()
            .Be("T8_PLAYER_WEAPON");
    }

    [Test]
    public void BuildLootPresentation_AppliesAbyssalAndStaticChestVisibilityAndPlayerLootFilter()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var closedChest = new CurrentDungeonEventRecord(
            1,
            default,
            false,
            false,
            CurrentDungeonTreasureRarity.Common,
            CurrentDungeonChestStatus.Close,
            CurrentDungeonEventType.Chest,
            "STATIC_CHEST_COMMON",
            CurrentDungeonShrineType.Unknown,
            CurrentDungeonShrineBuff.Unknown);
        var openedChest = new CurrentDungeonEventRecord(
            2,
            now,
            true,
            true,
            CurrentDungeonTreasureRarity.Legendary,
            CurrentDungeonChestStatus.Open,
            CurrentDungeonEventType.Chest,
            "STATIC_CHEST_LEGENDARY",
            CurrentDungeonShrineType.Unknown,
            CurrentDungeonShrineBuff.Unknown);
        var orphanChestLoot = new CurrentDungeonLootRecord(
            "T8_CAPE",
            now,
            1,
            100_000_000,
            99,
            "ORPHAN_CHEST",
            CurrentDungeonLootSourceType.Chest);
        var playerLoot = new CurrentDungeonLootRecord(
            "T8_ARMOR",
            now,
            1,
            300_000_000,
            500,
            "EnemyPlayer",
            CurrentDungeonLootSourceType.Player);

        var staticRun = new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.StaticDungeon,
            Events = [closedChest, openedChest],
            Loot = [orphanChestLoot, playerLoot]
        };
        var staticPresentation = CurrentDungeonProjection.BuildLootPresentation(
            staticRun,
            isPlayerLootVisible: false);
        staticPresentation.ChestGroups.Should().ContainSingle(x =>
            x.SourceObjectId == 2
            && x.IsOpened
            && x.Rarity == CurrentDungeonTreasureRarity.Legendary);
        staticPresentation.OtherLootGroup.Items.Should().BeEmpty();

        var abyssalRun = staticRun with
        {
            Mode = CurrentDungeonMode.AbyssalDepths
        };
        var abyssalPresentation = CurrentDungeonProjection.BuildLootPresentation(
            abyssalRun,
            isPlayerLootVisible: true);
        // Closed chest without loot hidden; opened chest + orphan chest loot shown.
        abyssalPresentation.ChestGroups.Select(x => x.SourceObjectId).Should()
            .Equal(2L, 99L);
        abyssalPresentation.OtherLootGroup.Items.Should()
            .ContainSingle(x => x.UniqueName == "T8_ARMOR");
    }

    [Test]
    public void GetContentIconPath_MatchesV10WindowsAssetsForAllModes()
    {
        CurrentDungeonRules.GetContentIconPath(new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.DragonArea,
            DragonAreaPortalSize = CurrentDungeonDragonAreaPortalSize.Large
        }).Should().Be("/Assets/ancient_lands_portal_big.png");

        CurrentDungeonRules.GetContentIconPath(new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.StaticDungeon
        }).Should().Be("/Assets/MiniMapMarker/group_dungeon.png");

        CurrentDungeonRules.GetContentIconPath(new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.Mists,
            MistsRarity = CurrentDungeonMistsRarity.Legendary
        }).Should().Be("/Assets/shiny_legendary.png");

        CurrentDungeonRules.GetContentIconPath(new CurrentDungeonRunRecord
        {
            Mode = CurrentDungeonMode.Solo
        }).Should().Be("/Assets/MiniMapMarker/solo_dungeon.png");
    }

    private static void AssertEnumValuesMatch<TPortable, TWpf>()
        where TPortable : struct, Enum
        where TWpf : struct, Enum
    {
        var portable = Enum.GetNames<TPortable>()
            .Select(name => (name, value: Convert.ToInt32(Enum.Parse<TPortable>(name))))
            .OrderBy(x => x.value)
            .ToArray();
        var wpf = Enum.GetNames<TWpf>()
            .Select(name => (name, value: Convert.ToInt32(Enum.Parse<TWpf>(name))))
            .OrderBy(x => x.value)
            .ToArray();

        portable.Should().Equal(
            wpf,
            $"{typeof(TPortable).Name} must match {typeof(TWpf).Name} exact names and numeric values");
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-current-dungeons-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
