using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DamageMeterHostSessionTests
{
    [Test]
    public async Task HostAndIpcFixture_ProduceEquivalentStateAndFile()
    {
        var startedAt =
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var localGuid = Guid.Parse(
            "11111111-1111-1111-1111-111111111111");
        var partyGuid = Guid.Parse(
            "22222222-2222-2222-2222-222222222222");
        var local = Player(100, localGuid, "Local", isLocal: true);
        var party = Player(200, partyGuid, "Party");
        var mob = new TrackingCombatParticipant(
            900,
            TrackingCombatParticipantType.Mob)
        {
            MobIndex = 42
        };
        var equipment = new TrackingCombatEquipment(
            1234, 0, 0, 0, 0, 0, 0, 0, 0, 0)
        {
            ActiveSpells =
            [
                new TrackingCombatSlotSpell(
                    TrackingCombatEquipmentSlot.MainHand,
                    321,
                    1234)
            ]
        };
        var policy = new TrackingDamageMeterPolicy(
            true,
            false,
            false,
            false,
            true);

        var host = new DamageMeterHostSession();
        host.ApplyPolicy(policy);
        host.SetLocalPlayer(localGuid, 100, "Local");
        host.RecordEquipment(startedAt, local, equipment);
        host.RecordCombatState(
            startedAt.AddSeconds(1),
            local,
            inActiveCombat: true,
            inPassiveCombat: false);
        host.RecordHealth(
            startedAt.AddSeconds(2),
            mob,
            local,
            -10.5,
            89.5,
            0,
            0,
            321);
        host.RecordHealth(
            startedAt.AddSeconds(3),
            local,
            mob,
            -7.5,
            82,
            0,
            0,
            12);
        host.RecordHealth(
            startedAt.AddSeconds(4),
            party,
            local,
            5.5,
            100,
            0,
            0,
            500);
        host.RecordHealth(
            startedAt.AddSeconds(5),
            party,
            local,
            2.5,
            100,
            0,
            0,
            500);
        var hostBeforeZone = host.RecordCombatState(
            startedAt.AddSeconds(6),
            local,
            inActiveCombat: false,
            inPassiveCombat: false);

        var healthEvents = new[]
        {
            Health(1, startedAt.AddSeconds(2), mob, local, -10.5, 89.5, 321),
            Health(2, startedAt.AddSeconds(3), local, mob, -7.5, 82, 12),
            Health(3, startedAt.AddSeconds(4), party, local, 5.5, 100, 500),
            Health(4, startedAt.AddSeconds(5), party, local, 2.5, 100, 500)
        };
        var lifecycleEvents = new[]
        {
            new TrackingCombatLifecycleEvent(
                1,
                startedAt,
                TrackingCombatLifecycleEventKind.EquipmentChanged,
                0)
            {
                Participant = local,
                Equipment = equipment
            },
            new TrackingCombatLifecycleEvent(
                2,
                startedAt.AddSeconds(1),
                TrackingCombatLifecycleEventKind.CombatStateChanged,
                0)
            {
                Participant = local,
                InActiveCombat = true
            },
            new TrackingCombatLifecycleEvent(
                3,
                startedAt.AddSeconds(6),
                TrackingCombatLifecycleEventKind.CombatStateChanged,
                4)
            {
                Participant = local
            }
        };
        var ipc = new DamageMeterSessionService
        {
            IsTrackingActive = policy.IsTrackingActive,
            OnlyDamageToPlayersCounts =
                policy.OnlyDamageToPlayersCounts,
            IsDamageMeterResetByMapChangeActive =
                policy.IsDamageMeterResetByMapChangeActive,
            IsDamageMeterResetBeforeCombatActive =
                policy.IsDamageMeterResetBeforeCombatActive,
            IsSnapshotAfterMapChangeActive =
                policy.IsSnapshotAfterMapChangeActive
        };
        var ipcBeforeZone = ipc.Apply(new TrackingPacketSnapshot(
            startedAt.AddSeconds(6),
            0,
            0,
            healthEvents.Length,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = startedAt,
            CurrentPlayer = new TrackingPlayerIdentity(
                "Local",
                AlbionServerLocation.America)
            {
                CharacterGuid = localGuid,
                ObjectId = 100
            },
            CombatHealthEvents = healthEvents,
            LatestCombatHealthEventSequence = 4,
            CombatLifecycleEvents = lifecycleEvents,
            LatestCombatLifecycleEventSequence = 3
        });

        hostBeforeZone.Should().BeEquivalentTo(ipcBeforeZone);

        var hostFile = host.CreateSnapshot(
            hostBeforeZone,
            startedAt.AddSeconds(6),
            "Fixture Zone",
            false);
        var ipcFile = new DamageMeterSnapshotFactory().Create(
            ipcBeforeZone,
            startedAt.AddSeconds(6),
            "Fixture Zone",
            false);
        hostFile.Should().BeEquivalentTo(ipcFile);

        var directory = Path.Combine(
            Path.GetTempPath(),
            $"damage-meter-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(
                directory,
                "DamageMeterSnapshots.json");
            var store = new DamageMeterSnapshotStore(path);
            await store.SaveAsync([hostFile!]);

            var loaded = await store.LoadAsync();
            loaded.Should().BeEquivalentTo([ipcFile!]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TrackingCombatParticipant Player(
        long objectId,
        Guid guid,
        string name,
        bool isLocal = false)
    {
        return new TrackingCombatParticipant(
            objectId,
            TrackingCombatParticipantType.Player)
        {
            CharacterGuid = guid,
            Name = name,
            IsInParty = true,
            IsLocalPlayer = isLocal
        };
    }

    private static TrackingCombatHealthEvent Health(
        long sequence,
        DateTimeOffset occurredAt,
        TrackingCombatParticipant affected,
        TrackingCombatParticipant causer,
        double healthChange,
        double? newHealth,
        int spellIndex)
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
}
