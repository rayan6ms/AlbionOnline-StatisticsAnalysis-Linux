using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using WpfDamageMeter = StatisticsAnalysisTool.DamageMeter;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentDamageMeterV10StatsAndHostTests
{
    [Test]
    public void SortTypeEnum_MatchesWpfNumericValues()
    {
        ((int)CurrentDamageMeterSortType.Damage).Should().Be((int)WpfDamageMeter.DamageMeterSortType.Damage);
        ((int)CurrentDamageMeterSortType.Dps).Should().Be((int)WpfDamageMeter.DamageMeterSortType.Dps);
        ((int)CurrentDamageMeterSortType.Name).Should().Be((int)WpfDamageMeter.DamageMeterSortType.Name);
        ((int)CurrentDamageMeterSortType.Heal).Should().Be((int)WpfDamageMeter.DamageMeterSortType.Heal);
        ((int)CurrentDamageMeterSortType.Hps).Should().Be((int)WpfDamageMeter.DamageMeterSortType.Hps);
        ((int)CurrentDamageMeterSortType.TakenDamage).Should().Be((int)WpfDamageMeter.DamageMeterSortType.TakenDamage);
        ((int)CurrentDamageMeterSortType.Mob).Should().Be((int)WpfDamageMeter.DamageMeterSortType.Mob);
    }

    [Test]
    public void RollingDamageWindow_TracksInclusiveBoundaryPeak()
    {
        var t0 = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var window = new CurrentRollingDamageWindow(TimeSpan.FromSeconds(5));

        window.AddDamage(new CurrentDamageStatsEvent(t0, 1_000));
        window.AddDamage(new CurrentDamageStatsEvent(t0.AddSeconds(5), 2_000)); // inclusive -> 3,000
        window.HighestDamage.Should().Be(3_000);

        window.AddDamage(new CurrentDamageStatsEvent(t0.AddSeconds(6), 1_500)); // t0 evicted -> 3,500
        window.HighestDamage.Should().Be(3_500);

        window.AddDamage(new CurrentDamageStatsEvent(t0.AddSeconds(20), 500)); // all evicted, peak remains 3,500
        window.HighestDamage.Should().Be(3_500);
    }

    [Test]
    public void DamageStatsTracker_RanksAllCategories_AppliesFallbacks_AndGroupsSpells()
    {
        var tracker = new CurrentDamageStatsTracker();
        var t0 = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var healer = Guid.NewGuid();

        tracker.RecordDamage(alice, "Alice", targetObjectId: 10, value: 4_000, newHealthValue: 5_000, isMobTarget: true, causingSpellIndex: 100, CurrentDamageType.Physical, t0);
        tracker.RecordDamage(alice, "Alice", targetObjectId: 10, value: 6_000, newHealthValue: 0, isMobTarget: true, causingSpellIndex: 101, CurrentDamageType.Physical, t0.AddSeconds(2));
        tracker.RecordDamage(alice, "Alice", targetObjectId: 11, value: 2_000, newHealthValue: 0, isMobTarget: false, causingSpellIndex: 0, CurrentDamageType.True, t0.AddSeconds(7));

        tracker.RecordDamage(bob, "Bob", targetObjectId: 12, value: 9_000, newHealthValue: 0, isMobTarget: true, causingSpellIndex: 200, CurrentDamageType.Magic, t0.AddSeconds(1));
        tracker.RecordHeal(healer, "Healer", 5_000);
        tracker.RecordHeal(healer, "Healer", 8_000);
        tracker.RecordOverheal(healer, "Healer", 2_500);
        tracker.RecordHeal(alice, "Alice", 1_000);

        // Presentation resolver collapses spell 101 -> 100
        var snapshot = tracker.CreateSnapshot(
            activePlayerGuids: [Guid.NewGuid()], // no match -> WPF fallback uses all tracked players
            healingPlayerGuids: [healer],
            resolvePresentationSpellIndex: idx => idx == 101 ? 100 : idx,
            resolveSpellUniqueName: idx => idx switch
            {
                100 => "RENDING_STRIKE",
                200 => "FIREBOLT",
                _ => null
            });

        snapshot.TopSingleHits.Select(x => (x.Rank, x.PlayerName, x.Value))
            .Should().Equal((1, "Bob", 9_000), (2, "Alice", 6_000));
        snapshot.TopSingleHits[0].BarPercentage.Should().Be(100);

        snapshot.TopSingleHeals.Should().ContainSingle();
        snapshot.TopSingleHeals[0].PlayerName.Should().Be("Healer");
        snapshot.TopSingleHeals[0].Value.Should().Be(8_000);

        snapshot.TopTotalDamage.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Alice", 12_000), ("Bob", 9_000));
        snapshot.TopEffectiveHealing.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Healer", 13_000), ("Alice", 1_000));
        snapshot.TopOverheals.Should().ContainSingle(x => x.PlayerName == "Healer" && x.Value == 2_500);

        snapshot.TopLastHits.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Alice", 2), ("Bob", 1));
        snapshot.TopMobKillContribution.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Alice", 1), ("Bob", 1));
        snapshot.TopMobKillContribution[0].SharePercentage.Should().Be(50);

        snapshot.TopBurstDamageFiveSeconds.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Alice", 10_000), ("Bob", 9_000));
        snapshot.TopBurstDamageTenSeconds.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Alice", 12_000), ("Bob", 9_000));
        snapshot.TopAttackedTargets.Select(x => (x.PlayerName, x.Value))
            .Should().Equal(("Alice", 2), ("Bob", 1));

        // Always all 3 damage types ordered by Value DESC
        snapshot.DamageTypeTotals.Select(x => (x.Rank, x.DamageType, x.Value))
            .Should().Equal(
                (1, CurrentDamageType.Physical, 10_000),
                (2, CurrentDamageType.Magic, 9_000),
                (3, CurrentDamageType.True, 2_000));

        // Spell 101 collapsed into 100 (10k), spell 200 (9k), auto-attack 0 (2k)
        snapshot.TopDamageSpells.Select(x => (x.Rank, x.SpellIndex, x.UniqueName, x.Value))
            .Should().Equal(
                (1, 100, "RENDING_STRIKE", 10_000),
                (2, 200, "FIREBOLT", 9_000),
                (3, 0, "AUTO_ATTACK", 2_000));
    }

    [Test]
    public void DamageStatsSnapshotFactory_AppliesLiveOverlay_AndSnapshotFallback()
    {
        var t0 = new DateTime(2026, 11, 26, 13, 0, 0, DateTimeKind.Utc);
        var livePlayers = new[]
        {
            new CurrentDamageMeterLivePlayer(
                Guid.NewGuid(), 1001, "Tank", TimeSpan.FromSeconds(30),
                Damage: 5_000, Dps: 166.7, Heal: 0, Hps: 0, Overhealed: 0, TakenDamage: 22_000,
                LastContributionWeaponItemIndex: 10,
                Spells:
                [
                    new CurrentDamageMeterLiveSpell(10, 10, "SHIELD_SLAM", "Enemy", "damage", 3_000, 3, 0),
                    new CurrentDamageMeterLiveSpell(11, 10, "TAUNT_HIT", "Enemy", "damage", 2_000, 2, 0)
                ])
        };

        var fights = new[]
        {
            new CurrentCombatFightRecord(
                t0, t0.AddSeconds(20), t0.AddSeconds(20),
                new HashSet<long> { 1001 },
                [new CurrentCombatEventContribution(t0.AddSeconds(1), CurrentCombatEventValueType.Damage, 1001, 9001, 5_000, 10)]),
            // Empty fight without contributions is excluded
            new CurrentCombatFightRecord(
                t0.AddSeconds(25), t0.AddSeconds(30), t0.AddSeconds(30),
                new HashSet<long> { 1001 },
                [])
        };

        var liveStats = CurrentDamageStatsSnapshotFactory.FromLiveData(
            trackerSnapshot: new CurrentDamageStatsSnapshotDto
            {
                TopDamageSpells =
                [
                    new CurrentDamageSpellStatsEntryDto { SpellIndex = 10, UniqueName = "SHIELD_SLAM", Value = 3_000 }
                ]
            },
            players: livePlayers,
            combatFights: fights);

        liveStats.TopTakenDamage.Should().ContainSingle(x => x.PlayerName == "Tank" && x.Value == 22_000);
        liveStats.TopDamageSpells.Should().HaveCount(2); // fallback live list has more entries (2 > 1)
        liveStats.TrackedFightCount.Should().Be(1);
        liveStats.TrackedFightDuration.Should().Be(TimeSpan.FromSeconds(20));

        // Snapshot fragment fallback fills missing TopTotalDamage & DamageTypeTotals
        var fragments = new[]
        {
            new CurrentDamageMeterSnapshotFragmentDto
            {
                Name = "Ranger",
                Damage = 15_000,
                Heal = 2_000,
                TakenDamage = 4_000,
                Spells =
                [
                    new CurrentSpellFragmentDto { SpellIndex = 0, DamageHealValue = 6_000, HealthChangeType = 0 },
                    new CurrentSpellFragmentDto { SpellIndex = 300, UniqueName = "RAIN_OF_ARROWS", DamageHealValue = 9_000, HealthChangeType = 0 }
                ]
            }
        };

        var enriched = CurrentDamageStatsSnapshotFactory.WithSnapshotFragmentFallback(
            snapshot: new CurrentDamageStatsSnapshotDto(),
            fragments: fragments,
            resolveDamageTypeFromSpell: idx => idx == 300 ? CurrentDamageType.Physical : CurrentDamageType.Physical);

        enriched.TopTotalDamage.Should().ContainSingle(x => x.PlayerName == "Ranger" && x.Value == 15_000);
        enriched.TopSingleHits.Should().ContainSingle(x => x.PlayerName == "Ranger" && x.Value == 9_000);
        enriched.DamageTypeTotals.First(x => x.DamageType == CurrentDamageType.Physical).Value.Should().Be(15_000);
    }

    [Test]
    public void YourStatsFactory_ComputesLiveAndFragmentStats_WithExactFormatting()
    {
        var culture = CultureInfo.InvariantCulture;
        var t0 = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);
        var localGuid = Guid.NewGuid();
        var localPlayer = new CurrentDamageMeterLivePlayer(
            localGuid,
            ObjectId: 500,
            Name: "Hero",
            CombatTime: TimeSpan.FromSeconds(10),
            Damage: 12_500,
            Dps: 1_250,
            Heal: 3_000,
            Hps: 300,
            Overhealed: 1_000,
            TakenDamage: 2_000,
            LastContributionWeaponItemIndex: 55,
            Spells: []);

        var fights = new[]
        {
            new CurrentCombatFightRecord(
                StartTimeUtc: t0,
                EndTimeUtc: t0.AddSeconds(10),
                LastEventTimeUtc: t0.AddSeconds(10),
                PlayerObjectIds: new HashSet<long> { 500, 600 }, // 600 is another player -> PvP
                Contributions:
                [
                    new CurrentCombatEventContribution(t0.AddSeconds(1), CurrentCombatEventValueType.Damage, 500, 9001, 4_500, 10), // PvE
                    new CurrentCombatEventContribution(t0.AddSeconds(2), CurrentCombatEventValueType.Damage, 500, 600, 8_000, 11),  // PvP
                    new CurrentCombatEventContribution(t0.AddSeconds(3), CurrentCombatEventValueType.Heal, 500, 500, 2_000, 20),
                    new CurrentCombatEventContribution(t0.AddSeconds(4), CurrentCombatEventValueType.Heal, 500, 777, 1_000, 20),
                    new CurrentCombatEventContribution(t0.AddSeconds(5), CurrentCombatEventValueType.TakenDamage, 600, 500, 1_200, 0),
                    new CurrentCombatEventContribution(t0.AddSeconds(6), CurrentCombatEventValueType.TakenDamage, 9001, 500, 800, 99)
                ])
        };

        var live = CurrentDamageMeterYourStatsFactory.FromLiveData(
            localPlayer,
            fights,
            objectNameResolver: id => id == 500 ? "Hero" : null,
            resolveSpellDisplayName: idx => idx == 99 ? "Cleaver" : null,
            culture: culture);

        live.HasData.Should().BeTrue();
        live.TotalDamage.Should().Be("12.5K");
        live.TotalDps.Should().Be("1.25K");
        live.BiggestHit.Should().Be("8K");
        live.PveDamage.Should().Be("4.5K");
        live.PvpDamage.Should().Be("8K");
        live.TotalHealing.Should().Be("4K");
        live.EffectiveHealing.Should().Be("3K");
        live.OverhealPercent.Should().Be("25.00%");
        live.TopHealingTargets.Select(x => (x.Rank, x.Name, x.Value))
            .Should().Equal((1, "Hero", 2_000), (2, "Unknown", 1_000));
        live.DamageTaken.Should().Be("2K");
        live.Dtps.Should().Be("200");
        live.TopDamageTakenBySpell.Select(x => (x.Rank, x.Name, x.Value))
            .Should().Equal((1, "Auto Attack", 1_200), (2, "Cleaver", 800));
        live.CombatTime.Should().Be("0:10");
        live.FightCount.Should().Be("1");
        live.AverageFightDuration.Should().Be("0:10");

        var fromFragment = CurrentDamageMeterYourStatsFactory.FromSnapshotFragments(
            [
                new CurrentDamageMeterSnapshotFragmentDto
                {
                    CauserGuid = localGuid,
                    Name = "Hero",
                    CombatTime = TimeSpan.FromSeconds(65),
                    Damage = 15_000,
                    Dps = 230.7,
                    Heal = 2_000,
                    OverhealedPercentageOfTotalHealing = 10.5,
                    TakenDamage = 650,
                    Spells =
                    [
                        new CurrentSpellFragmentDto { SpellIndex = 10, DamageHealValue = 15_000, HealthChangeType = 0 }
                    ]
                }
            ],
            localPlayerGuid: localGuid,
            localPlayerName: "Hero",
            culture: culture);

        fromFragment.HasData.Should().BeTrue();
        fromFragment.TotalDamage.Should().Be("15K");
        fromFragment.CombatTime.Should().Be("1:05");
        fromFragment.OverhealPercent.Should().Be("10.50%");
    }

    [Test]
    public async Task ContentAggregator_AndSnapshotHost_RoundTripPerContentAndMobSnapshots()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "sat-dm-v10-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var aggregator = new CurrentDamageMeterContentAggregator();
            var t0 = new DateTime(2026, 11, 26, 16, 0, 0, DateTimeKind.Utc);
            var playerGuid = Guid.NewGuid();
            var soloMobId = Guid.NewGuid();
            var mistsMobId = Guid.NewGuid();

            aggregator.RecordDamage(DashboardContentType.SoloDungeon, playerGuid, "Runner", 101, 8_000, 0, true, 10, CurrentDamageType.Physical, t0);
            aggregator.RecordDamage(DashboardContentType.Mists, playerGuid, "Runner", 202, 12_000, 0, true, 20, CurrentDamageType.Magic, t0.AddSeconds(10));

            aggregator.UpsertMob(
                soloMobId, 101, DashboardContentType.SoloDungeon, "D1", "Solo Crypt", t0,
                new CurrentCombatMobMetadata(1, "T8_MOB_BOSS", "BOSS", 8_000, 8, false));
            aggregator.RecordMobDamage(soloMobId, 101, DashboardContentType.SoloDungeon, "D1", "Solo Crypt", playerGuid, "Runner", 10, 501, 8_000, t0.AddSeconds(1));

            aggregator.UpsertMob(
                mistsMobId, 202, DashboardContentType.Mists, "M1", "Mists Glade", t0.AddSeconds(10),
                new CurrentCombatMobMetadata(2, "T8_MOB_FEY", "MOB", 12_000, 8, false));
            aggregator.RecordMobDamage(mistsMobId, 202, DashboardContentType.Mists, "M1", "Mists Glade", playerGuid, "Runner", 20, 502, 12_000, t0.AddSeconds(11));

            aggregator.GetMobSnapshots().Should().HaveCount(2);
            aggregator.GetMobSnapshots(DashboardContentType.SoloDungeon).Should().ContainSingle(x => x.MobInstanceId == soloMobId);
            aggregator.GetMobSnapshots(DashboardContentType.Mists).Should().ContainSingle(x => x.MobInstanceId == mistsMobId);

            var livePlayer = new CurrentDamageMeterLivePlayer(
                playerGuid, 1, "Runner", TimeSpan.FromSeconds(20),
                Damage: 20_000, Dps: 1_000, Heal: 0, Hps: 0, Overhealed: 0, TakenDamage: 500,
                LastContributionWeaponItemIndex: 502, Spells: []);

            var fullSnapshot = aggregator.CreateFullSnapshot(
                timestampUtc: t0.AddSeconds(30),
                location: "Brecilien",
                isAutoSave: true,
                allContentInput: new CurrentDamageMeterContentInput([livePlayer], [], livePlayer),
                contentInputs: new Dictionary<DashboardContentType, CurrentDamageMeterContentInput>
                {
                    [DashboardContentType.SoloDungeon] = new([livePlayer with { Damage = 8_000 }], [], livePlayer with { Damage = 8_000 }),
                    [DashboardContentType.Mists] = new([livePlayer with { Damage = 12_000 }], [], livePlayer with { Damage = 12_000 })
                },
                resolveItemUniqueName: idx => idx == 502 ? "T8_2H_FIRE" : "T8_MAIN_AXE",
                culture: CultureInfo.InvariantCulture);

            fullSnapshot.MobDamageMeter.Should().HaveCount(2);
            fullSnapshot.MobDamageMeterPlayers.Should().ContainSingle(x => x.CauserGuid == playerGuid);
            fullSnapshot.ContentSnapshots.Keys.Should().BeEquivalentTo(
                [DashboardContentType.SoloDungeon, DashboardContentType.Mists]);
            fullSnapshot.ContentSnapshots[DashboardContentType.SoloDungeon].MobDamageMeter.Should().BeNull();
            fullSnapshot.ContentSnapshots[DashboardContentType.SoloDungeon].DamageStats!.TopTotalDamage[0].Value.Should().Be(8_000);
            fullSnapshot.ContentSnapshots[DashboardContentType.Mists].DamageStats!.TopTotalDamage[0].Value.Should().Be(12_000);
            fullSnapshot.DamageStats!.TopTotalDamage[0].Value.Should().Be(20_000);

            var host = new CurrentDamageMeterSnapshotHost(new CurrentDamageMeterSnapshotStorage(root));
            var snapshotId = await host.AddSnapshotAsync(fullSnapshot, saveImmediately: true);

            // Reload in a fresh host -> lazy index load then on-demand snapshot hydration
            var reloadedHost = new CurrentDamageMeterSnapshotHost(new CurrentDamageMeterSnapshotStorage(root));
            var index = await reloadedHost.LoadAsync();
            index.Should().ContainSingle(x => x.Id == snapshotId && x.Location == "Brecilien");

            var hydrated = await reloadedHost.GetSnapshotAsync(snapshotId);
            hydrated.Should().NotBeNull();
            hydrated!.MobDamageMeter.Should().HaveCount(2);
            hydrated.DamageStats!.TopTotalDamage[0].Value.Should().Be(20_000);

            (await reloadedHost.DeleteSnapshotAsync(snapshotId, saveImmediately: true)).Should().BeTrue();
            (await reloadedHost.GetIndexAsync()).Should().BeEmpty();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
