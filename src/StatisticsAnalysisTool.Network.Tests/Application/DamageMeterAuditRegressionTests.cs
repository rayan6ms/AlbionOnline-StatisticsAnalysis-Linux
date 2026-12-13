using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Party;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DamageMeterAuditRegressionTests
{
    private static readonly DateTimeOffset BaseTime =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void PartyDisbanded_StopsTrackingExPartyMembersInCombatAccumulator()
    {
        var accumulator = new TrackingPacketAccumulator();
        var localGuid = Guid.NewGuid();
        var teammateGuid = Guid.NewGuid();

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 100L,
            [1] = localGuid.ToByteArray(),
            [2] = "LocalPlayer",
            [8] = "4001"
        }), BaseTime);
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 200L,
            [1] = "Teammate",
            [7] = teammateGuid.ToByteArray()
        }), BaseTime.AddSeconds(1));
        accumulator.Add(new EventPacket((short) EventCodes.PartyJoined, new Dictionary<byte, object>
        {
            [8] = localGuid.ToByteArray().Concat(teammateGuid.ToByteArray()).ToArray(),
            [9] = new[] { "LocalPlayer", "Teammate" }
        }), BaseTime.AddSeconds(2));
        accumulator.Add(new EventPacket((short) EventCodes.HealthUpdate, new Dictionary<byte, object>
        {
            [0] = 900L,
            [2] = -500d,
            [3] = 500d,
            [4] = (byte) 1,
            [6] = 200L,
            [7] = (short) 10
        }), BaseTime.AddSeconds(3));
        accumulator.Add(new EventPacket((short) EventCodes.PartyDisbanded, new Dictionary<byte, object>()),
            BaseTime.AddSeconds(4));
        accumulator.Add(new EventPacket((short) EventCodes.HealthUpdate, new Dictionary<byte, object>
        {
            [0] = 900L,
            [2] = -700d,
            [3] = 0d,
            [4] = (byte) 1,
            [6] = 200L,
            [7] = (short) 10
        }), BaseTime.AddSeconds(5));

        var snapshot = accumulator.CreateSnapshot(BaseTime.AddSeconds(6));
        snapshot.CombatHealthEvents.Should().ContainSingle();
        snapshot.CombatHealthEvents[0].HealthChange.Should().Be(-500d);
    }

    [Test]
    public void NewCharacter_MistPlaceholderPA_DoesNotOverwriteKnownPartyMemberName()
    {
        var accumulator = new TrackingPacketAccumulator();
        var localGuid = Guid.NewGuid();
        var teammateGuid = Guid.NewGuid();

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 100L,
            [1] = localGuid.ToByteArray(),
            [2] = "LocalPlayer",
            [8] = "4001"
        }), BaseTime);
        accumulator.Add(new EventPacket((short) EventCodes.PartyJoined, new Dictionary<byte, object>
        {
            [8] = localGuid.ToByteArray().Concat(teammateGuid.ToByteArray()).ToArray(),
            [9] = new[] { "LocalPlayer", "RealAllyName" }
        }), BaseTime.AddSeconds(1));
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 200L,
            [1] = "PA",
            [7] = teammateGuid.ToByteArray()
        }), BaseTime.AddSeconds(2));
        accumulator.Add(new EventPacket((short) EventCodes.HealthUpdate, new Dictionary<byte, object>
        {
            [0] = 900L,
            [2] = -250d,
            [3] = 750d,
            [4] = (byte) 1,
            [6] = 200L,
            [7] = (short) 10
        }), BaseTime.AddSeconds(3));

        var snapshot = accumulator.CreateSnapshot(BaseTime.AddSeconds(4));
        snapshot.CombatHealthEvents.Should().ContainSingle();
        snapshot.CombatHealthEvents[0].Causer.Name.Should().Be("RealAllyName");
    }

    [Test]
    public void DamageMeterSessionService_FoldsFinishedFightImmediatelyAndClosesOpenIntervalsOnZoneChange()
    {
        var service = new DamageMeterSessionService();
        var guid = Guid.NewGuid();
        var player = new TrackingCombatParticipant(100, TrackingCombatParticipantType.Player)
        {
            CharacterGuid = guid,
            Name = "Hero",
            IsInParty = true,
            IsLocalPlayer = true
        };
        var mob = new TrackingCombatParticipant(900, TrackingCombatParticipantType.Mob) { MobIndex = 42 };

        service.Record(new TrackingCombatLifecycleEvent(
            1, BaseTime, TrackingCombatLifecycleEventKind.CombatStateChanged, 0)
        {
            Participant = player,
            InActiveCombat = true
        });
        service.Record(new TrackingCombatHealthEvent(
            1, BaseTime.AddSeconds(2), mob, player, -1000, 500, 1, 0, 10));
        var afterFirstEnd = service.Record(new TrackingCombatLifecycleEvent(
            2, BaseTime.AddSeconds(10), TrackingCombatLifecycleEventKind.CombatStateChanged, 1)
        {
            Participant = player,
            InActiveCombat = false
        });

        afterFirstEnd.Players.Single().CombatTime.Should().Be(TimeSpan.FromSeconds(10));
        afterFirstEnd.Players.Single().CombatIntervals.Should().BeEmpty();

        // Start a second fight and zone out while still in combat: zone change must close the open interval.
        service.Record(new TrackingCombatLifecycleEvent(
            3, BaseTime.AddSeconds(20), TrackingCombatLifecycleEventKind.CombatStateChanged, 1)
        {
            Participant = player,
            InActiveCombat = true
        });
        var afterZone = service.Record(new TrackingCombatLifecycleEvent(
            4, BaseTime.AddSeconds(25), TrackingCombatLifecycleEventKind.ZoneChanged, 1)
        {
            Participant = player,
            Zone = new TrackingZoneIdentity("MorganaRest", "4002")
        });

        afterZone.Players.Single().CombatTime.Should().Be(TimeSpan.FromSeconds(15));
        afterZone.Players.Single().CombatIntervals.Should().BeEmpty();
        DamageMeterSessionService.GetEffectiveCombatTime(afterZone.Players.Single(), BaseTime.AddMinutes(30))
            .Should().Be(TimeSpan.FromSeconds(15));
    }

    [Test]
    public async Task SpellCatalog_ParsesIgnoreArmorAndHasIconFromSpellsXml()
    {
        const string xml = """
            <spells>
              <activespell uniquename="TRUE_STRIKE" uisprite="TRUE_STRIKE_ICON" namelocatag="@SPELLS_TRUE_STRIKE">
                <directattributechange target="enemy" attribute="health" change="-120" ignorearmor="true" />
              </activespell>
              <activespell uniquename="NORMAL_STRIKE" namelocatag="">
                <directattributechange target="enemy" attribute="health" change="-100" ignorearmor="false" />
              </activespell>
            </spells>
            """;

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var catalog = await SpellCatalog.LoadAsync(stream);

        var trueSpell = catalog.GetByIndexOrDefault(0)!;
        trueSpell.HasIcon.Should().BeTrue();
        trueSpell.IgnoresArmorAgainstPlayers.Should().BeTrue();
        trueSpell.IgnoresArmorAgainstMobs.Should().BeTrue();

        var normalSpell = catalog.GetByIndexOrDefault(1)!;
        normalSpell.HasIcon.Should().BeFalse();
        normalSpell.IgnoresArmorAgainstPlayers.Should().BeFalse();
        normalSpell.IgnoresArmorAgainstMobs.Should().BeFalse();
        catalog.ResolveLocalizedName("NORMAL_STRIKE", key => key == "@SPELLS_NORMAL_STRIKE" ? "Normal Strike" : key)
            .Should().Be("Normal Strike");
    }

    [Test]
    public void CurrentDamageMeterCaptureAdapter_SeparatesOverheal_RespectsTrackingToggle_AndFiltersByContent()
    {
        var tracker = new CurrentDamageStatsTracker();
        var adapter = new CurrentDamageMeterCaptureAdapter(
            tracker,
            resolveZone: zone => zone?.MapIndex == "DUNGEON"
                ? new CurrentDamageMeterZoneContext("DUNGEON", "Dungeon", DashboardContentType.StandardDungeon, 6)
                : new CurrentDamageMeterZoneContext("OPEN", "OpenWorld", DashboardContentType.OpenWorld, 6),
            resolveSpellMetadata: spell => spell == 99
                ? new CurrentDamageMeterSpellMetadata(true, true)
                : null);

        var healerGuid = Guid.NewGuid();
        var tankGuid = Guid.NewGuid();
        var healer = new TrackingCombatParticipant(10, TrackingCombatParticipantType.Player)
        {
            CharacterGuid = healerGuid,
            Name = "Healer",
            IsInParty = true
        };
        var tank = new TrackingCombatParticipant(11, TrackingCombatParticipantType.Player)
        {
            CharacterGuid = tankGuid,
            Name = "Tank",
            IsInParty = true
        };
        var unknownMob = new TrackingCombatParticipant(500, TrackingCombatParticipantType.Unknown);

        var snapshot = new TrackingPacketAccumulator().CreateSnapshot(BaseTime.AddSeconds(10)) with
        {
            CaptureStartedAt = BaseTime,
            LatestCombatLifecycleEventSequence = 2,
            CombatLifecycleEvents =
            [
                new TrackingCombatLifecycleEvent(1, BaseTime, TrackingCombatLifecycleEventKind.ZoneChanged, 0)
                {
                    Zone = new TrackingZoneIdentity("OPEN", "1")
                },
                new TrackingCombatLifecycleEvent(2, BaseTime.AddSeconds(5), TrackingCombatLifecycleEventKind.ZoneChanged, 3)
                {
                    Zone = new TrackingZoneIdentity("DUNGEON", "2")
                }
            ],
            LatestCombatHealthEventSequence = 4,
            CombatHealthEvents =
            [
                // Effective heal to 3000 HP
                new TrackingCombatHealthEvent(1, BaseTime.AddSeconds(1), tank, healer, 400, 3000, 2, 0, 5),
                // Overheal (same 3000 HP)
                new TrackingCombatHealthEvent(2, BaseTime.AddSeconds(2), tank, healer, 250, 3000, 2, 0, 5),
                // True damage against unknown mob in OpenWorld
                new TrackingCombatHealthEvent(3, BaseTime.AddSeconds(3), unknownMob, healer, -800, 0, 1, 0, 99),
                // Physical damage in StandardDungeon
                new TrackingCombatHealthEvent(4, BaseTime.AddSeconds(6), unknownMob, tank, -600, 100, 1, 0, 10)
            ]
        };

        adapter.Apply(snapshot, onlyDamageToPlayersCounts: false, isTrackingActive: true);

        var allStats = adapter.CreateStatsSnapshot();
        allStats.TopEffectiveHealing.Should().ContainSingle(x => x.PlayerName == "Healer" && x.Value == 400);
        allStats.TopOverheals.Should().ContainSingle(x => x.PlayerName == "Healer" && x.Value == 250);
        allStats.DamageTypeTotals.Single(x => x.DamageType == CurrentDamageType.True).Value.Should().Be(800);
        allStats.DamageTypeTotals.Single(x => x.DamageType == CurrentDamageType.Physical).Value.Should().Be(600);

        var dungeonStats = adapter.CreateStatsSnapshot(DashboardContentType.StandardDungeon);
        dungeonStats.TopTotalDamage.Should().ContainSingle(x => x.PlayerName == "Tank" && x.Value == 600);
        dungeonStats.TopEffectiveHealing.Should().BeEmpty();

        var dungeonPlayers = adapter.SnapshotContentPlayers(DashboardContentType.StandardDungeon);
        dungeonPlayers.Should().ContainSingle(x => x.Name == "Tank" && x.Damage == 600);

        // Pausing tracking must not record additional damage.
        var pausedSnapshot = snapshot with
        {
            LatestCombatHealthEventSequence = 5,
            CombatHealthEvents =
            [
                .. snapshot.CombatHealthEvents,
                new TrackingCombatHealthEvent(5, BaseTime.AddSeconds(7), unknownMob, tank, -999, 0, 1, 0, 10)
            ]
        };
        adapter.Apply(pausedSnapshot, onlyDamageToPlayersCounts: false, isTrackingActive: false);
        adapter.CreateStatsSnapshot(DashboardContentType.StandardDungeon)
            .TopTotalDamage.Single().Value.Should().Be(600);
    }

    [Test]
    public void PartyHeader_UpdatesImmediatelyWhenHidden_AndResetsToLocalOnLocalPlayerLeft()
    {
        using var locStream = new MemoryStream(Encoding.UTF8.GetBytes("{\"en-US\":{}}"));
        var translations = DashboardTranslations.Load(locStream, "en-US");
        var partyPanel = new PartyPanelViewModel(translations, _ => null)
        {
            IsHostVisible = false
        };
        var headerNotifications = 0;
        partyPanel.PartyHeaderChanged += (_, _) => headerNotifications++;

        var localGuid = Guid.NewGuid();
        var allyGuid = Guid.NewGuid();
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 100L,
            [1] = localGuid.ToByteArray(),
            [2] = "LocalHero",
            [8] = "4001"
        }), BaseTime);
        accumulator.Add(new EventPacket((short) EventCodes.PartyJoined, new Dictionary<byte, object>
        {
            [8] = localGuid.ToByteArray().Concat(allyGuid.ToByteArray()).ToArray(),
            [9] = new[] { "LocalHero", "PartyAlly" }
        }), BaseTime.AddSeconds(1));

        partyPanel.ApplyCaptureSnapshot(accumulator.CreateSnapshot(BaseTime.AddSeconds(2)));

        // Even while Party tab is hidden, header must immediately reflect both party members with local player first.
        headerNotifications.Should().BeGreaterThan(0);
        partyPanel.HeaderMembers.Select(m => m.Username).Should().Equal("LocalHero", "PartyAlly");

        // When local player leaves the party, party resets to local player only (matching Windows).
        accumulator.Add(new EventPacket((short) EventCodes.PartyPlayerLeft, new Dictionary<byte, object>
        {
            [1] = localGuid.ToByteArray()
        }), BaseTime.AddSeconds(3));
        partyPanel.ApplyCaptureSnapshot(accumulator.CreateSnapshot(BaseTime.AddSeconds(4)));

        partyPanel.HeaderMembers.Select(m => m.Username).Should().Equal("LocalHero");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FivePlayerParty_ReusedObjectIdsAcrossClusterChange_RegistersAllFiveOnDamageMeter(bool withChangeCluster)
    {
        var accumulator = new TrackingPacketAccumulator();
        var guids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var names = new[] { "LocalHero", "AllyTwo", "AllyThree", "AllyFour", "AllyFive" };
        var townStrangerGuid = Guid.NewGuid();

        // Zone 1 (e.g. Morgana's Rest): all 5 party members + a non-party town player have ObjectIds.
        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 100L,
            [1] = guids[0].ToByteArray(),
            [2] = names[0],
            [8] = "4001"
        }), BaseTime);
        accumulator.Add(new EventPacket((short) EventCodes.PartyJoined, new Dictionary<byte, object>
        {
            [8] = guids.SelectMany(g => g.ToByteArray()).ToArray(),
            [9] = names
        }), BaseTime.AddSeconds(1));

        for (var i = 1; i < 5; i++)
        {
            accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
            {
                [0] = 200L + i,
                [1] = names[i],
                [7] = guids[i].ToByteArray()
            }), BaseTime.AddSeconds(1 + i));
        }

        // Non-party player seen in Zone 1 with ObjectId 350.
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 350L,
            [1] = "TownStranger",
            [7] = townStrangerGuid.ToByteArray()
        }), BaseTime.AddSeconds(6));

        // Transition to Zone 2 (e.g. dungeon / portal zone).
        if (withChangeCluster)
        {
            accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster, new Dictionary<byte, object>
            {
                [0] = "4002"
            }), BaseTime.AddSeconds(10));
        }

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 101L,
            [1] = guids[0].ToByteArray(),
            [2] = names[0],
            [8] = "4002"
        }), BaseTime.AddSeconds(11));

        // Zone 2 spawns in a different order and reuses Zone 1 ObjectIds:
        // AllyFive gets AllyTwo's old ObjectId (201); AllyFour gets TownStranger's old ObjectId (350).
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 201L,
            [1] = names[4],
            [7] = guids[4].ToByteArray()
        }), BaseTime.AddSeconds(12));
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 350L,
            [1] = names[3],
            [7] = guids[3].ToByteArray()
        }), BaseTime.AddSeconds(13));
        // Now AllyTwo and TownStranger spawn with new ObjectIds — their stale Zone 1 ObjectIds (201, 350)
        // must NOT erase AllyFive or AllyFour from the ObjectId index.
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 501L,
            [1] = names[1],
            [7] = guids[1].ToByteArray()
        }), BaseTime.AddSeconds(14));
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 502L,
            [1] = names[2],
            [7] = guids[2].ToByteArray()
        }), BaseTime.AddSeconds(15));
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 600L,
            [1] = "TownStranger",
            [7] = townStrangerGuid.ToByteArray()
        }), BaseTime.AddSeconds(16));

        accumulator.Add(new EventPacket((short) EventCodes.NewMob, new Dictionary<byte, object>
        {
            [0] = 900L,
            [1] = 42
        }), BaseTime.AddSeconds(17));

        // All 5 party members hit the mob.
        var zone2ObjectIds = new[] { 101L, 501L, 502L, 350L, 201L };
        for (var i = 0; i < zone2ObjectIds.Length; i++)
        {
            accumulator.Add(new EventPacket((short) EventCodes.HealthUpdate, new Dictionary<byte, object>
            {
                [0] = 900L,
                [2] = -500d - (i * 100d),
                [3] = 5000d - (i * 600d),
                [4] = (byte) 1,
                [6] = zone2ObjectIds[i],
                [7] = (short) (10 + i)
            }), BaseTime.AddSeconds(20 + i));
        }

        var snapshot = accumulator.CreateSnapshot(BaseTime.AddSeconds(30));
        snapshot.CombatHealthEvents.Should().HaveCount(5);
        snapshot.CombatHealthEvents.Select(e => e.Causer.Name).Should().BeEquivalentTo(names);

        var sessionService = new DamageMeterSessionService();
        var session = sessionService.Apply(snapshot);
        session.Players.Should().HaveCount(5);
        session.Players.Select(p => p.Name).Should().BeEquivalentTo(names);
    }

    [Test]
    public void FivePlayerParty_NewCharacterArrivingBetweenChangeClusterAndJoin_IsPreservedOnDamageMeter()
    {
        var accumulator = new TrackingPacketAccumulator();
        var guids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var names = new[] { "LocalHero", "AllyTwo", "AllyThree", "AllyFour", "AllyFive" };

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 100L,
            [1] = guids[0].ToByteArray(),
            [2] = names[0],
            [8] = "4001"
        }), BaseTime);
        accumulator.Add(new EventPacket((short) EventCodes.PartyJoined, new Dictionary<byte, object>
        {
            [8] = guids.SelectMany(g => g.ToByteArray()).ToArray(),
            [9] = names
        }), BaseTime.AddSeconds(1));

        // Zone change begins with ChangeCluster.
        accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster, new Dictionary<byte, object>
        {
            [0] = "4002"
        }), BaseTime.AddSeconds(5));

        // AllyFive's NewCharacter arrives before the fragmented Join response finishes.
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 250L,
            [1] = names[4],
            [7] = guids[4].ToByteArray()
        }), BaseTime.AddSeconds(6));

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 101L,
            [1] = guids[0].ToByteArray(),
            [2] = names[0],
            [8] = "4002"
        }), BaseTime.AddSeconds(7));

        for (var i = 1; i < 4; i++)
        {
            accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
            {
                [0] = 210L + i,
                [1] = names[i],
                [7] = guids[i].ToByteArray()
            }), BaseTime.AddSeconds(7 + i));
        }

        // All 5 deal damage to mob 900.
        var zone2ObjectIds = new[] { 101L, 211L, 212L, 213L, 250L };
        for (var i = 0; i < zone2ObjectIds.Length; i++)
        {
            accumulator.Add(new EventPacket((short) EventCodes.HealthUpdate, new Dictionary<byte, object>
            {
                [0] = 900L,
                [2] = -400d,
                [3] = 2000d - (i * 400d),
                [4] = (byte) 1,
                [6] = zone2ObjectIds[i],
                [7] = (short) 10
            }), BaseTime.AddSeconds(15 + i));
        }

        var snapshot = accumulator.CreateSnapshot(BaseTime.AddSeconds(25));
        var session = new DamageMeterSessionService().Apply(snapshot);
        session.Players.Should().HaveCount(5);
        session.Players.Select(p => p.Name).Should().BeEquivalentTo(names);
    }

    [Test]
    public void PartyJoined_BoxedByteGuidArrays_AreRecognizedByCombatAccumulator()
    {
        var accumulator = new TrackingPacketAccumulator();
        var localGuid = Guid.NewGuid();
        var allyGuid = Guid.NewGuid();

        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            [0] = 100L,
            [1] = localGuid.ToByteArray().Cast<object>().ToArray(),
            [2] = "LocalHero",
            [8] = "4001"
        }), BaseTime);
        accumulator.Add(new EventPacket((short) EventCodes.PartyJoined, new Dictionary<byte, object>
        {
            [8] = new object[]
            {
                localGuid.ToByteArray().Cast<object>().ToArray(),
                allyGuid.ToByteArray().Cast<object>().ToArray()
            },
            [9] = new object[] { "LocalHero", "BoxedAlly" }
        }), BaseTime.AddSeconds(1));
        accumulator.Add(new EventPacket((short) EventCodes.NewCharacter, new Dictionary<byte, object>
        {
            [0] = 200L,
            [1] = "BoxedAlly",
            [7] = allyGuid.ToByteArray().Cast<object>().ToArray()
        }), BaseTime.AddSeconds(2));
        accumulator.Add(new EventPacket((short) EventCodes.HealthUpdate, new Dictionary<byte, object>
        {
            [0] = 900L,
            [2] = -300d,
            [3] = 700d,
            [4] = (byte) 1,
            [6] = 200L,
            [7] = (short) 10
        }), BaseTime.AddSeconds(3));

        var snapshot = accumulator.CreateSnapshot(BaseTime.AddSeconds(4));
        snapshot.CombatHealthEvents.Should().ContainSingle();
        snapshot.CombatHealthEvents[0].Causer.Name.Should().Be("BoxedAlly");
        snapshot.CombatHealthEvents[0].Causer.CharacterGuid.Should().Be(allyGuid);
    }
}
