using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DamageMeterSessionServiceTests
{
    [Test]
    public void Record_AssociatesEquipmentWithExactAndPrefixedSpells()
    {
        var playerGuid = Guid.NewGuid();
        var player = Player(100, playerGuid, "Player", true);
        var spells = new SpellCatalog(
        [
            new SpellCatalogEntry(
                0, "DUMMY", "", "", "", ""),
            new SpellCatalogEntry(
                1, "FIRE_BOLT", "enemy", "damage", "", ""),
            new SpellCatalogEntry(
                2, "FIRE_BOLT_AOE", "area", "damage", "", "")
        ]);
        var items = new ItemCatalog(
        [
            new ItemCatalogEntry(
                1234,
                "T5_MAIN_FIRESTAFF",
                new Dictionary<string, string>(),
                5,
                0,
                "",
                "",
                "")
        ]);
        var service = new DamageMeterSessionService(
            new DamageMeterMetadataResolver(
                spellCatalog: spells,
                itemCatalog: items));
        service.Record(new TrackingCombatLifecycleEvent(
            1,
            new DateTimeOffset(
                2026, 7, 30, 12, 0, 0, TimeSpan.Zero),
            TrackingCombatLifecycleEventKind.EquipmentChanged,
            0)
        {
            Participant = player,
            Equipment = new TrackingCombatEquipment(
                1234, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            {
                ActiveSpells =
                [
                    new TrackingCombatSlotSpell(
                        TrackingCombatEquipmentSlot.MainHand,
                        1,
                        1234)
                ]
            }
        });

        var result = service.Record(Event(
            1,
            player,
            Mob(900, 42),
            -25,
            75,
            2));

        result.Players.Single().Equipment!.MainHand.Should().Be(1234);
        result.Players.Single().Spells.Single().ItemIndex.Should().Be(1234);
    }

    [Test]
    public void Record_UpdatesExistingSpellWhenEquipmentArrivesLater()
    {
        var playerGuid = Guid.NewGuid();
        var player = Player(100, playerGuid, "Player", true);
        var service = new DamageMeterSessionService();
        service.Record(Event(
            1,
            player,
            Mob(900, 42),
            -25,
            75,
            321));

        var result = service.Record(new TrackingCombatLifecycleEvent(
            1,
            new DateTimeOffset(
                2026, 7, 30, 12, 0, 2, TimeSpan.Zero),
            TrackingCombatLifecycleEventKind.EquipmentChanged,
            1)
        {
            Participant = player,
            Equipment = new TrackingCombatEquipment(
                987, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            {
                ActiveSpells =
                [
                    new TrackingCombatSlotSpell(
                        TrackingCombatEquipmentSlot.MainHand,
                        321,
                        987)
                ]
            }
        });

        result.Players.Single().Spells.Single().ItemIndex.Should().Be(987);
    }

    [Test]
    public void Record_MatchesWindowsContributionAndOverhealRules()
    {
        var localGuid = Guid.NewGuid();
        var partyGuid = Guid.NewGuid();
        var service = new DamageMeterSessionService();
        var sequence = 0L;

        service.Record(Event(
            ++sequence,
            Player(100, localGuid, "Local", true),
            Mob(900, 42),
            -10.5,
            89.5,
            321));
        service.Record(Event(
            ++sequence,
            Mob(900, 42),
            Player(100, localGuid, "Local", true),
            -7.5,
            82,
            12));
        service.Record(Event(
            ++sequence,
            Player(100, localGuid, "Local", true),
            Player(200, partyGuid, "Party", true),
            5.5,
            100,
            500));
        service.Record(Event(
            ++sequence,
            Player(100, localGuid, "Local", true),
            Player(200, partyGuid, "Party", true),
            2.5,
            100,
            500));
        var result = service.Record(Event(
            ++sequence,
            Player(100, localGuid, "Local", true),
            Player(100, localGuid, "Local", true),
            -99,
            1,
            999));

        var local = result.Players.Single(x =>
            x.CharacterGuid == localGuid);
        local.Damage.Should().Be(11);
        local.Heal.Should().Be(6);
        local.Overheal.Should().Be(3);
        local.TakenDamage.Should().Be(8);
        local.Spells.Should().BeEquivalentTo(
        [
            new DamageMeterSpellSnapshot(
                321,
                DamageMeterContributionType.Damage,
                11,
                1),
            new DamageMeterSpellSnapshot(
                500,
                DamageMeterContributionType.Heal,
                6,
                1)
        ]);
        result.Players.Should().ContainSingle();
        result.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Record_CalculatesWindowsTopStatisticsAndInclusiveBursts()
    {
        var aliceGuid = Guid.NewGuid();
        var bobGuid = Guid.NewGuid();
        var healedGuid = Guid.NewGuid();
        var alice = Player(100, aliceGuid, "Alice", true);
        var bob = Player(200, bobGuid, "Bob", true);
        var healed = Player(300, healedGuid, "Healed", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = new DamageMeterSessionService();

        service.Record(Event(
            1,
            alice,
            Mob(900, 42),
            -40,
            60,
            10,
            startedAt));
        service.Record(Event(
            2,
            bob,
            Mob(902, 42),
            -80,
            20,
            10,
            startedAt));
        service.Record(Event(
            3,
            alice,
            Mob(900, 42),
            -70,
            0,
            10,
            startedAt.AddSeconds(1)));
        service.Record(Event(
            4,
            alice,
            healed,
            25,
            95,
            20,
            startedAt.AddSeconds(2)));
        service.Record(Event(
            5,
            alice,
            healed,
            10,
            95,
            20,
            startedAt.AddSeconds(3)));
        service.Record(Event(
            6,
            bob,
            healed,
            40,
            100,
            20,
            startedAt.AddSeconds(4)));
        service.Record(Event(
            7,
            Mob(903, 42),
            alice,
            -90,
            10,
            30,
            startedAt.AddSeconds(4)));
        service.Record(Event(
            8,
            bob,
            Mob(902, 42),
            -30,
            10,
            10,
            startedAt.AddSeconds(5)));
        var result = service.Record(Event(
            9,
            alice,
            Mob(901, 42),
            -50,
            0,
            10,
            startedAt.AddSeconds(7)));

        var top = result.TopStatistics;
        top.TopSingleHits.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Bob", 80),
            new DamageMeterTopStatisticsEntry(2, "Alice", 70));
        top.TopSingleHeals.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Bob", 40),
            new DamageMeterTopStatisticsEntry(2, "Alice", 25));
        top.TopLastHits.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Alice", 2));
        top.TopOverheals.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Alice", 10));
        top.TopTakenDamage.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Alice", 90));
        top.TopBurstDamageFiveSeconds.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Alice", 110),
            new DamageMeterTopStatisticsEntry(2, "Bob", 110));
        top.TopBurstDamageTenSeconds.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Alice", 160),
            new DamageMeterTopStatisticsEntry(2, "Bob", 110));
        top.TopAttackedTargets.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Alice", 2),
            new DamageMeterTopStatisticsEntry(2, "Bob", 1));
    }

    [Test]
    public void Record_TopStatisticsRetainFiveAndBreakTiesByName()
    {
        var service = new DamageMeterSessionService();
        var names = new[]
        {
            "Foxtrot",
            "Echo",
            "Delta",
            "Charlie",
            "Bravo",
            "Alpha"
        };

        for (var index = 0; index < names.Length; index++)
        {
            service.Record(Event(
                index + 1,
                Player(
                    100 + index,
                    Guid.NewGuid(),
                    names[index],
                    true),
                Mob(900 + index, 42),
                -10,
                90,
                10));
        }

        service.Current.TopStatistics.TopSingleHits
            .Select(x => (x.Rank, x.PlayerName, x.Value))
            .Should().Equal(
                (1, "Alpha", 10L),
                (2, "Bravo", 10L),
                (3, "Charlie", 10L),
                (4, "Delta", 10L),
                (5, "Echo", 10L));
    }

    [Test]
    public void Record_CalculatesExactWindowsYourStats()
    {
        var localGuid = Guid.NewGuid();
        var enemyGuid = Guid.NewGuid();
        var allyGuid = Guid.NewGuid();
        var otherGuid = Guid.NewGuid();
        var local = Player(100, localGuid, "Local", true);
        var enemy = Player(200, enemyGuid, "Enemy", false);
        var ally = Player(300, allyGuid, "Ally", true);
        var other = Player(301, otherGuid, "Other", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = CreateMetadataAwareDamageMeter();
        service.SetLocalPlayer(localGuid, 100, "Local");

        service.Record(CombatState(1, startedAt, local, true));
        service.Record(Event(
            1,
            local,
            Mob(900, 16),
            -30,
            70,
            1,
            startedAt.AddSeconds(1)));
        service.Record(Event(
            2,
            local,
            enemy,
            -60,
            40,
            2,
            startedAt.AddSeconds(2)));
        service.Record(Event(
            3,
            local,
            ally,
            20,
            90,
            1,
            startedAt.AddSeconds(3)));
        service.Record(Event(
            4,
            local,
            ally,
            5,
            90,
            1,
            startedAt.AddSeconds(4)));
        service.Record(Event(
            5,
            Mob(900, 16),
            local,
            -40,
            60,
            1,
            startedAt.AddSeconds(5)));
        service.Record(Event(
            6,
            enemy,
            local,
            -30,
            30,
            2,
            startedAt.AddSeconds(6)));
        service.Record(CombatState(
            2,
            startedAt.AddSeconds(7),
            local,
            false));
        service.Record(CombatState(
            3,
            startedAt.AddSeconds(10),
            local,
            true));
        service.Record(Event(
            7,
            local,
            Mob(901, 16),
            -90,
            10,
            1,
            startedAt.AddSeconds(10)));
        service.Record(Event(
            8,
            local,
            other,
            30,
            80,
            1,
            startedAt.AddSeconds(11)));
        service.Record(Event(
            9,
            Mob(901, 16),
            local,
            -10,
            20,
            0,
            startedAt.AddSeconds(12)));
        var result = service.Record(CombatState(
            4,
            startedAt.AddSeconds(14),
            local,
            false));

        var stats = result.YourStats;
        stats.HasData.Should().BeTrue();
        stats.TotalDamage.Should().Be(180);
        stats.TotalDps.Should().BeApproximately(180d / 11, 0.000001);
        stats.PeakDpsThreeSeconds.Should().Be(30);
        stats.PeakDpsFiveSeconds.Should().Be(18);
        stats.PeakDpsTenSeconds.Should().Be(18);
        stats.BiggestHit.Should().Be(90);
        stats.PveDamage.Should().Be(120);
        stats.PvpDamage.Should().Be(60);
        stats.TotalHealing.Should().Be(55);
        stats.EffectiveHealing.Should().Be(50);
        stats.OverhealPercent.Should()
            .BeApproximately(5d / 55 * 100, 0.000001);
        stats.TopHealingTargets.Should().Equal(
            new DamageMeterYourStatsTopEntry(1, "Other", 30)
            {
                ObjectId = 301,
                ParticipantType = TrackingCombatParticipantType.Player
            },
            new DamageMeterYourStatsTopEntry(2, "Ally", 20)
            {
                ObjectId = 300,
                ParticipantType = TrackingCombatParticipantType.Player
            });
        stats.DamageTaken.Should().Be(80);
        stats.Dtps.Should().BeApproximately(80d / 11, 0.000001);
        stats.TopDamageTakenBySpell.Should().Equal(
            new DamageMeterYourStatsTopEntry(1, "Flame", 40)
            {
                SpellIndex = 1
            },
            new DamageMeterYourStatsTopEntry(2, "Slash", 30)
            {
                SpellIndex = 2
            },
            new DamageMeterYourStatsTopEntry(3, "Auto Attack", 10));
        stats.CombatTime.Should().Be(TimeSpan.FromSeconds(11));
        stats.FightCount.Should().Be(2);
        stats.AverageFightDuration.Should()
            .Be(TimeSpan.FromSeconds(5.5));
    }

    [Test]
    public void Record_YourStatsUseCurrentWindowsObjectIdScope()
    {
        var localGuid = Guid.NewGuid();
        var first = Player(100, localGuid, "Local", true);
        var second = Player(200, localGuid, "Local", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = new DamageMeterSessionService();
        service.SetLocalPlayer(localGuid, 100, "Local");
        service.Record(Event(
            1,
            first,
            Mob(900, 16),
            -100,
            0,
            1,
            startedAt));
        service.Record(ZoneChanged(
            1,
            startedAt.AddSeconds(1),
            1,
            new TrackingZoneIdentity("T5_FOREST_RED", "1001")));
        service.SetLocalPlayer(localGuid, 200, "Local");
        var result = service.Record(Event(
            2,
            second,
            Mob(901, 16),
            -25,
            75,
            1,
            startedAt.AddSeconds(2)));

        result.YourStats.TotalDamage.Should().Be(125);
        result.YourStats.BiggestHit.Should().Be(25);
        result.YourStats.PveDamage.Should().Be(25);
        result.YourStats.PeakDpsThreeSeconds.Should()
            .BeApproximately(25d / 3, 0.000001);
        result.YourStats.FightCount.Should().Be(1);
    }

    [Test]
    public void Apply_AndDirectRecord_ProduceEquivalentSnapshots()
    {
        var playerGuid = Guid.NewGuid();
        var events = new[]
        {
            Event(
                1,
                Player(100, playerGuid, "Player", true),
                Mob(900, 42),
                -20,
                80,
                10),
            Event(
                2,
                Player(100, playerGuid, "Player", true),
                Mob(900, 42),
                -30,
                50,
                10)
        };
        var direct = new DamageMeterSessionService();
        foreach (var combatEvent in events)
        {
            direct.Record(combatEvent);
        }

        var fromCapture = new DamageMeterSessionService();
        var captured = fromCapture.Apply(Snapshot(
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero),
            events));

        captured.Should().BeEquivalentTo(direct.Current);
        captured.Players.Single().Spells.Single()
            .Should().Be(new DamageMeterSpellSnapshot(
                10,
                DamageMeterContributionType.Damage,
                50,
                2));
    }

    [Test]
    public void Apply_DeduplicatesReportsGapsAndRebasesOnNewCapture()
    {
        var playerGuid = Guid.NewGuid();
        var firstCapture =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = new DamageMeterSessionService();
        var first = Event(
            1,
            Player(100, playerGuid, "Player", true),
            Mob(900, 42),
            -10,
            90,
            10);
        service.Apply(Snapshot(firstCapture, [first]));
        service.Apply(Snapshot(firstCapture, [first]));
        var gap = service.Apply(Snapshot(
            firstCapture,
            [Event(
                3,
                Player(100, playerGuid, "Player", true),
                Mob(900, 42),
                -5,
                85,
                11)]));

        gap.Players.Single().Damage.Should().Be(15);
        gap.HasSequenceGap.Should().BeTrue();

        var rebased = service.Apply(Snapshot(
            firstCapture.AddMinutes(1),
            [Event(
                1,
                Player(100, playerGuid, "Player", true),
                Mob(900, 42),
                -2,
                98,
                12)]));

        rebased.Players.Single().Damage.Should().Be(2);
        rebased.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Reset_PreservesStreamPositionAndOnlyPlayerFilterIsExact()
    {
        var playerGuid = Guid.NewGuid();
        var service = new DamageMeterSessionService
        {
            OnlyDamageToPlayersCounts = true
        };
        service.Record(Event(
            1,
            Player(100, playerGuid, "Player", true),
            Mob(900, 42),
            -10,
            90,
            10));
        service.Record(Event(
            2,
            Player(100, playerGuid, "Player", true),
            Player(200, Guid.NewGuid(), "Target", false),
            -7,
            93,
            11));

        service.Current.Players.Single().Damage.Should().Be(7);
        var reset = service.Reset();
        reset.Players.Should().BeEmpty();
        reset.TopStatistics.Should()
            .BeEquivalentTo(DamageMeterTopStatisticsSnapshot.Empty);
        var afterRepeatedSnapshot = service.Apply(Snapshot(
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero),
            [
                Event(
                    1,
                    Player(100, playerGuid, "Player", true),
                    Mob(900, 42),
                    -10,
                    90,
                    10),
                Event(
                    2,
                    Player(100, playerGuid, "Player", true),
                    Player(200, Guid.NewGuid(), "Target", false),
                    -7,
                    93,
                    11)
            ]));

        afterRepeatedSnapshot.Players.Should().BeEmpty();
        afterRepeatedSnapshot.LatestSequence.Should().Be(2);
    }

    [Test]
    public void Reset_ClearsAllYourStatsAggregatesButRetainsLocalIdentity()
    {
        var localGuid = Guid.NewGuid();
        var local = Player(100, localGuid, "Local", true);
        var target = Player(200, Guid.NewGuid(), "Target", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = CreateMetadataAwareDamageMeter();
        service.SetLocalPlayer(localGuid, 100, "Local");
        service.Record(CombatState(1, startedAt, local, true));
        service.Record(Event(
            1,
            local,
            Mob(900, 3),
            -30,
            70,
            1,
            startedAt.AddSeconds(1)));
        service.Record(Event(
            2,
            local,
            target,
            20,
            80,
            1,
            startedAt.AddSeconds(2)));
        service.Record(Event(
            3,
            Mob(900, 3),
            local,
            -10,
            90,
            2,
            startedAt.AddSeconds(3)));

        var reset = service.Reset();

        reset.YourStats.Should().BeEquivalentTo(
            DamageMeterYourStatsSnapshot.Empty with { HasData = true });

        var afterReset = service.Record(Event(
            4,
            local,
            Mob(901, 3),
            -5,
            95,
            1,
            startedAt.AddSeconds(4)));

        afterReset.YourStats.TotalDamage.Should().Be(5);
        afterReset.YourStats.BiggestHit.Should().Be(5);
        afterReset.YourStats.TopHealingTargets.Should().BeEmpty();
        afterReset.YourStats.TopDamageTakenBySpell.Should().BeEmpty();
        afterReset.YourStats.FightCount.Should().Be(1);
    }

    [Test]
    public void Record_CombatIntervalsMatchCurrentWindowsCallbackOrder()
    {
        var playerGuid = Guid.NewGuid();
        var player = Player(100, playerGuid, "Player", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = new DamageMeterSessionService();

        service.Record(CombatState(1, startedAt, player, true));
        service.Record(Event(
            1,
            player,
            Mob(900, 42),
            -10,
            90,
            10,
            startedAt.AddSeconds(1)));
        service.Record(CombatState(
            2,
            startedAt.AddSeconds(5),
            player,
            false));
        service.Record(CombatState(
            3,
            startedAt.AddSeconds(10),
            player,
            true));
        var result = service.Record(Event(
            2,
            player,
            Mob(900, 42),
            -5,
            85,
            10,
            startedAt.AddSeconds(11)));

        var currentPlayer = result.Players.Single();
        currentPlayer.CombatTime.Should().Be(TimeSpan.FromSeconds(5));
        currentPlayer.CombatStart.Should().Be(startedAt.AddSeconds(1));
        currentPlayer.CombatIntervals.Should().ContainSingle()
            .Which.Should().Be(new DamageMeterCombatInterval(
                startedAt.AddSeconds(10),
                null));
    }

    [Test]
    public void Record_ResetBeforeCombatClearsNewlyOpenedIntervalLikeWindows()
    {
        var playerGuid = Guid.NewGuid();
        var player = Player(100, playerGuid, "Player", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var service = new DamageMeterSessionService
        {
            IsDamageMeterResetBeforeCombatActive = true
        };

        service.Record(CombatState(1, startedAt, player, true));
        service.Record(Event(
            1,
            player,
            Mob(900, 42),
            -10,
            90,
            10,
            startedAt.AddSeconds(1)));
        service.Record(CombatState(
            2,
            startedAt.AddSeconds(5),
            player,
            false));
        service.Record(CombatState(
            3,
            startedAt.AddSeconds(10),
            player,
            true));
        var result = service.Record(Event(
            2,
            player,
            Mob(900, 42),
            -5,
            85,
            10,
            startedAt.AddSeconds(11)));

        var currentPlayer = result.Players.Single();
        currentPlayer.Damage.Should().Be(5);
        currentPlayer.CombatTime.Should().Be(TimeSpan.Zero);
        currentPlayer.CombatIntervals.Should().ContainSingle()
            .Which.Should().Be(new DamageMeterCombatInterval(
                startedAt.AddSeconds(10),
                null));
        result.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Apply_AutoSnapshotsBeforeMapResetUsingLocationBeingLeft()
    {
        var playerGuid = Guid.NewGuid();
        var player = Player(100, playerGuid, "Player", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var firstZone = new TrackingZoneIdentity("T5_FOREST_RED", "1001");
        var secondZone = new TrackingZoneIdentity("T6_STEPPE_RED", "2001");
        var service = new DamageMeterSessionService
        {
            IsSnapshotAfterMapChangeActive = true,
            IsDamageMeterResetByMapChangeActive = true
        };
        service.SetLocalPlayer(playerGuid, 100, "Player");
        var healthEvent = Event(
            1,
            player,
            Mob(900, 42),
            -25,
            75,
            10,
            startedAt.AddSeconds(2));

        var result = service.Apply(Snapshot(
            startedAt,
            [healthEvent],
            [
                ZoneChanged(1, startedAt.AddSeconds(1), 0, firstZone),
                ZoneChanged(2, startedAt.AddSeconds(3), 1, secondZone)
            ]));

        result.Players.Should().BeEmpty();
        result.CurrentZone.Should().Be(secondZone);
        result.AutomaticSnapshots.Should().ContainSingle();
        var automatic = result.AutomaticSnapshots.Single();
        automatic.Timestamp.Should().Be(startedAt.AddSeconds(3));
        automatic.Location.Should().Be(firstZone);
        automatic.Players.Single().Damage.Should().Be(25);
        automatic.TopStatistics.TopSingleHits.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Player", 25));
        automatic.YourStats.TotalDamage.Should().Be(25);
        automatic.YourStats.BiggestHit.Should().Be(25);
        result.TopStatistics.Should().Be(
            DamageMeterTopStatisticsSnapshot.Empty);
        result.YourStats.HasData.Should().BeTrue();
        result.YourStats.TotalDamage.Should().Be(0);
        result.LatestSequence.Should().Be(1);
        result.LatestLifecycleSequence.Should().Be(2);
        result.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Apply_RecoversCompleteStateFromSynchronizedCheckpoint()
    {
        var synchronizationId = Guid.NewGuid();
        var playerGuid = Guid.NewGuid();
        var player = Player(100, playerGuid, "Player", true);
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var source = new DamageMeterSessionService
        {
            IsSnapshotAfterMapChangeActive = true
        };
        source.SetRecoverySynchronization(synchronizationId);
        source.SetLocalPlayer(playerGuid, 100, "Player");
        source.Record(ZoneChanged(
            1,
            startedAt,
            0,
            new TrackingZoneIdentity("T5_FOREST_RED", "1001")));
        source.Record(CombatState(
            2,
            startedAt.AddSeconds(1),
            player,
            true));
        source.Record(Event(
            1,
            player,
            Mob(900, 42),
            -20,
            80,
            10,
            startedAt.AddSeconds(2)));
        source.Record(Event(
            2,
            player,
            Player(200, Guid.NewGuid(), "Target", true),
            5,
            100,
            20,
            startedAt.AddSeconds(3)));
        source.Record(CombatState(
            3,
            startedAt.AddSeconds(4),
            player,
            false));
        source.Record(CombatState(
            4,
            startedAt.AddSeconds(5),
            player,
            true));
        var checkpoint =
            source.ExportRecoveryCheckpoint(synchronizationId);

        var recovered = new DamageMeterSessionService
        {
            IsSnapshotAfterMapChangeActive = true
        };
        recovered.SetRecoverySynchronization(synchronizationId);
        var result = recovered.Apply(Snapshot(
            startedAt,
            [],
            [],
            checkpoint));

        result.Should().BeEquivalentTo(source.Current);
        result.HasSequenceGap.Should().BeFalse();

        var repeatedHealth = Event(
            3,
            player,
            Player(200, checkpoint.LastPlayerHealth.Single().CharacterGuid,
                "Target", true),
            3,
            100,
            20,
            startedAt.AddSeconds(6));
        source.Record(repeatedHealth);
        var afterRecovery = recovered.Record(repeatedHealth);

        afterRecovery.Should().BeEquivalentTo(source.Current);
        afterRecovery.Players.Single(x => x.CharacterGuid == playerGuid)
            .Overheal.Should().Be(3);

        var damageAfterRecovery = Event(
            4,
            player,
            Mob(901, 42),
            -7,
            0,
            10,
            startedAt.AddSeconds(8));
        source.Record(damageAfterRecovery);
        afterRecovery = recovered.Record(damageAfterRecovery);

        afterRecovery.Should().BeEquivalentTo(source.Current);
        var top = afterRecovery.TopStatistics;
        top.TopLastHits.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Player", 1));
        top.TopAttackedTargets.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Player", 2));
        top.TopBurstDamageFiveSeconds.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Player", 20));
        top.TopBurstDamageTenSeconds.Should().Equal(
            new DamageMeterTopStatisticsEntry(1, "Player", 27));
        afterRecovery.YourStats.TotalDamage.Should().Be(27);
        afterRecovery.YourStats.PveDamage.Should().Be(27);
        afterRecovery.YourStats.PeakDpsFiveSeconds.Should().Be(4);
        afterRecovery.YourStats.PeakDpsTenSeconds.Should().Be(2.7);
        afterRecovery.YourStats.FightCount.Should().Be(2);
        afterRecovery.YourStats.AverageFightDuration.Should()
            .Be(TimeSpan.FromSeconds(3));
    }

    [Test]
    public void Apply_RejectsCheckpointWithoutMatchingPolicyAndSynchronization()
    {
        var synchronizationId = Guid.NewGuid();
        var playerGuid = Guid.NewGuid();
        var source = new DamageMeterSessionService();
        source.Record(Event(
            1,
            Player(100, playerGuid, "Player", true),
            Mob(900, 42),
            -10,
            90,
            10));
        source.SetRecoverySynchronization(synchronizationId);
        var checkpoint =
            source.ExportRecoveryCheckpoint(synchronizationId);
        var target = new DamageMeterSessionService
        {
            OnlyDamageToPlayersCounts = true
        };
        target.SetRecoverySynchronization(synchronizationId);

        var result = target.Apply(Snapshot(
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero),
            [],
            [],
            checkpoint));

        result.HasSequenceGap.Should().BeTrue();
        result.Players.Should().BeEmpty();

        target.OnlyDamageToPlayersCounts = false;
        target.SetRecoverySynchronization(Guid.NewGuid());
        target.Apply(Snapshot(
                new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero),
                [],
                [],
                checkpoint))
            .HasSequenceGap.Should().BeTrue();
    }

    [Test]
    public void RecoveryCoordinator_ReplaysConfiguresAndGuardsReset()
    {
        var synchronizationId = Guid.NewGuid();
        var playerGuid = Guid.NewGuid();
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var healthEvent = Event(
            1,
            Player(100, playerGuid, "Player", true),
            Mob(900, 42),
            -15,
            85,
            10);
        var coordinator = new DamageMeterRecoveryCoordinator();
        var configuration = new DamageMeterRecoveryConfiguration(
            synchronizationId,
            new TrackingDamageMeterPolicy(
                true,
                false,
                false,
                false,
                false));

        coordinator.Configure(
                configuration,
                Snapshot(startedAt, [healthEvent]),
                out var configureMessage)
            .Should().BeTrue(configureMessage);
        coordinator.ExportCheckpoint()!.Players.Single().Damage
            .Should().Be(15);

        coordinator.Reset(Guid.NewGuid(), out _).Should().BeFalse();
        coordinator.Reset(synchronizationId, out var resetMessage)
            .Should().BeTrue(resetMessage);
        coordinator.ExportCheckpoint()!.Players.Should().BeEmpty();
    }

    [Test]
    public async Task RecoveryClient_ChangesLocalStateOnlyAfterHelperAcknowledges()
    {
        var synchronizationId = Guid.NewGuid();
        var service = new DamageMeterSessionService();
        service.Record(Event(
            1,
            Player(100, Guid.NewGuid(), "Player", true),
            Mob(900, 42),
            -10,
            90,
            10));
        var commandClient = new FakeCaptureSessionCommandClient();
        var client = new DamageMeterRecoveryClient(
            commandClient,
            service,
            synchronizationId);
        var policy = new TrackingDamageMeterPolicy(
            true,
            true,
            true,
            true,
            true);

        commandClient.Enqueue(CaptureSessionCommandStatus.Completed);
        var configured = await client.ConfigureAsync(policy);

        configured.Succeeded.Should().BeTrue();
        client.IsSynchronized.Should().BeTrue();
        service.OnlyDamageToPlayersCounts.Should().BeTrue();
        service.IsDamageMeterResetByMapChangeActive.Should().BeTrue();
        service.IsDamageMeterResetBeforeCombatActive.Should().BeTrue();
        service.IsSnapshotAfterMapChangeActive.Should().BeTrue();
        commandClient.Commands.Single().DamageMeterConfiguration
            .Should().Be(new DamageMeterRecoveryConfiguration(
                synchronizationId,
                policy));

        commandClient.Enqueue(CaptureSessionCommandStatus.Rejected);
        var rejectedReset = await client.ResetAsync();

        rejectedReset.Succeeded.Should().BeFalse();
        service.Current.Players.Single().Damage.Should().Be(10);

        commandClient.Enqueue(CaptureSessionCommandStatus.Completed);
        var completedReset = await client.ResetAsync();

        completedReset.Succeeded.Should().BeTrue();
        service.Current.Players.Should().BeEmpty();
        commandClient.Commands.Last().DamageMeterSynchronizationId
            .Should().Be(synchronizationId);
    }

    [Test]
    public async Task RecoveryClient_RejectsResetUntilConfigurationCompletes()
    {
        var commandClient = new FakeCaptureSessionCommandClient();
        var client = new DamageMeterRecoveryClient(
            commandClient,
            new DamageMeterSessionService());

        var result = await client.ResetAsync();

        result.Status.Should().Be(CaptureSessionCommandStatus.Rejected);
        commandClient.Commands.Should().BeEmpty();
    }

    [Test]
    public void RecoveryCheckpoint_RestoresEventsExpiredFromBothRetainedStreams()
    {
        const int healthEventCount = 32769;
        const int combatStateEventCount = 8193;
        var synchronizationId = Guid.NewGuid();
        var playerGuid = Guid.NewGuid();
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var accumulator = new TrackingPacketAccumulator();
        var coordinator = new DamageMeterRecoveryCoordinator();
        accumulator.CombatHealthEventAdded += coordinator.Record;
        accumulator.CombatLifecycleEventAdded += coordinator.Record;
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
        var policy = new TrackingDamageMeterPolicy(
            true,
            false,
            false,
            false,
            false);
        coordinator.Configure(
                new DamageMeterRecoveryConfiguration(
                    synchronizationId,
                    policy),
                accumulator.CreateSnapshot() with
                {
                    CaptureStartedAt = startedAt
                },
                out var configureMessage)
            .Should().BeTrue(configureMessage);

        var healthParameters = new Dictionary<byte, object>
        {
            { 0, 900L },
            { 2, -1d },
            { 3, 99d },
            { 6, 100L },
            { 7, (short)10 }
        };
        for (var index = 0; index < healthEventCount; index++)
        {
            accumulator.Add(new EventPacket(
                    (short) EventCodes.HealthUpdate,
                    healthParameters),
                startedAt.AddMilliseconds(index + 1));
        }

        for (var index = 0; index < combatStateEventCount; index++)
        {
            accumulator.Add(new EventPacket(
                    (short) EventCodes.InCombatStateUpdate,
                    new Dictionary<byte, object>
                    {
                        { 0, 100L },
                        { 1, index % 2 == 0 },
                        { 2, false }
                    }),
                startedAt.AddSeconds(60).AddMilliseconds(index));
        }

        var retained = accumulator.CreateSnapshot() with
        {
            CaptureStartedAt = startedAt,
            DamageMeterRecoveryCheckpoint =
                coordinator.ExportCheckpoint()
        };
        retained.CombatHealthEvents.Should().HaveCount(32768);
        retained.CombatHealthEvents[0].Sequence.Should().Be(2);
        retained.CombatLifecycleEvents.Should().HaveCount(8192);
        retained.CombatLifecycleEvents[0].Sequence.Should().Be(3);

        var recovered = new DamageMeterSessionService();
        recovered.SetRecoverySynchronization(synchronizationId);
        var result = recovered.Apply(retained);

        result.HasSequenceGap.Should().BeFalse();
        result.LatestSequence.Should().Be(healthEventCount);
        result.LatestLifecycleSequence.Should()
            .Be(combatStateEventCount + 1);
        var player = result.Players.Single();
        player.Damage.Should().Be(healthEventCount);
        player.Spells.Single().Ticks.Should().Be(healthEventCount);
    }

    private static DamageMeterSessionService
        CreateMetadataAwareDamageMeter()
    {
        var mobs = new MobCatalog(
        [
            new MobCatalogEntry(
                "MOB_WOLF",
                3,
                100,
                "@MOB_WOLF",
                "wolf",
                "FOREST")
        ]);
        var spells = new SpellCatalog(
        [
            new SpellCatalogEntry(
                0,
                "DUMMY",
                string.Empty,
                string.Empty,
                "@DUMMY",
                string.Empty),
            new SpellCatalogEntry(
                1,
                "FLAME",
                string.Empty,
                string.Empty,
                "@FLAME",
                string.Empty),
            new SpellCatalogEntry(
                2,
                "SLASH",
                string.Empty,
                string.Empty,
                "@SLASH",
                string.Empty)
        ]);
        var translations = new Dictionary<string, string>
        {
            ["AUTO_ATTACK"] = "Auto Attack",
            ["UNKNOWN"] = "Unknown",
            ["@MOB_WOLF"] = "Wolf",
            ["@FLAME"] = "Flame",
            ["@SLASH"] = "Slash"
        };
        return new DamageMeterSessionService(
            new DamageMeterMetadataResolver(
                mobs,
                spells,
                key => translations.GetValueOrDefault(key, key)));
    }

    private static TrackingCombatHealthEvent Event(
        long sequence,
        TrackingCombatParticipant causer,
        TrackingCombatParticipant affected,
        double healthChange,
        double? newHealth,
        int spellIndex)
    {
        return Event(
            sequence,
            causer,
            affected,
            healthChange,
            newHealth,
            spellIndex,
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero)
                .AddSeconds(sequence));
    }

    private static TrackingCombatHealthEvent Event(
        long sequence,
        TrackingCombatParticipant causer,
        TrackingCombatParticipant affected,
        double healthChange,
        double? newHealth,
        int spellIndex,
        DateTimeOffset occurredAt)
    {
        return new TrackingCombatHealthEvent(
            sequence,
            occurredAt,
            affected,
            causer,
            healthChange,
            newHealth,
            0,
            0,
            spellIndex);
    }

    private static TrackingCombatParticipant Player(
        long objectId,
        Guid characterGuid,
        string name,
        bool isInParty)
    {
        return new TrackingCombatParticipant(
            objectId,
            TrackingCombatParticipantType.Player)
        {
            CharacterGuid = characterGuid,
            Name = name,
            IsInParty = isInParty
        };
    }

    private static TrackingCombatParticipant Mob(long objectId, int mobIndex)
    {
        return new TrackingCombatParticipant(
            objectId,
            TrackingCombatParticipantType.Mob)
        {
            MobIndex = mobIndex
        };
    }

    private static TrackingCombatLifecycleEvent CombatState(
        long sequence,
        DateTimeOffset occurredAt,
        TrackingCombatParticipant participant,
        bool isInCombat)
    {
        return new TrackingCombatLifecycleEvent(
            sequence,
            occurredAt,
            TrackingCombatLifecycleEventKind.CombatStateChanged,
            0)
        {
            Participant = participant,
            InActiveCombat = isInCombat
        };
    }

    private static TrackingCombatLifecycleEvent ZoneChanged(
        long sequence,
        DateTimeOffset occurredAt,
        long afterHealthSequence,
        TrackingZoneIdentity zone)
    {
        return new TrackingCombatLifecycleEvent(
            sequence,
            occurredAt,
            TrackingCombatLifecycleEventKind.ZoneChanged,
            afterHealthSequence)
        {
            Zone = zone
        };
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset captureStartedAt,
        IReadOnlyList<TrackingCombatHealthEvent> events,
        IReadOnlyList<TrackingCombatLifecycleEvent>? lifecycleEvents = null,
        TrackingDamageMeterRecoveryCheckpoint? checkpoint = null)
    {
        lifecycleEvents ??= [];
        return new TrackingPacketSnapshot(
            captureStartedAt,
            0,
            0,
            events.Count,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt,
            CombatHealthEvents = events,
            CombatLifecycleEvents = lifecycleEvents,
            LatestCombatLifecycleEventSequence =
                lifecycleEvents.Count == 0
                    ? checkpoint?.LatestLifecycleSequence
                    : lifecycleEvents.Max(x => x.Sequence),
            DamageMeterRecoveryCheckpoint = checkpoint,
            LatestCombatHealthEventSequence = events.Count == 0
                ? checkpoint?.LatestHealthSequence
                : events.Max(x => x.Sequence)
        };
    }

    private sealed class FakeCaptureSessionCommandClient
        : ICaptureSessionCommandClient
    {
        private readonly Queue<CaptureSessionCommandStatus> _statuses = [];

        public List<CaptureSessionCommand> Commands { get; } = [];

        public void Enqueue(CaptureSessionCommandStatus status)
        {
            _statuses.Enqueue(status);
        }

        public Task<CaptureSessionCommandResult> SendAsync(
            CaptureSessionCommandKind kind,
            CancellationToken cancellationToken = default)
        {
            return SendAsync(
                new CaptureSessionCommand(Guid.NewGuid(), kind),
                cancellationToken);
        }

        public Task<CaptureSessionCommandResult> SendAsync(
            CaptureSessionCommand command,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            var status = _statuses.Dequeue();
            return Task.FromResult(new CaptureSessionCommandResult(
                command.CommandId,
                status,
                status.ToString()));
        }
    }
}
