using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DamageMeterFeatureAdapterTests
{
    [Test]
    public async Task MetadataGate_ConfiguresRecoveryAndPersistsAutomaticSnapshotOnce()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(
                directory,
                "DamageMeterSnapshots.json");
            var commandClient = new CompletedCommandClient();
            var adapter = new DamageMeterFeatureAdapter(
                commandClient,
                path,
                new TrackingDamageMeterPolicy(
                    true,
                    false,
                    false,
                    false,
                    true),
                locationResolver: zone =>
                    $"{zone?.MapIndex}-localized");
            var startedAt =
                new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
            var player = Player(100, Guid.NewGuid(), "Player");
            var update = new TrackingSessionUpdate(
                startedAt.AddSeconds(3),
                TrackingSessionStatus.Capturing,
                Snapshot(
                    startedAt,
                    [
                        new TrackingCombatHealthEvent(
                            1,
                            startedAt.AddSeconds(1),
                            new TrackingCombatParticipant(
                                900,
                                TrackingCombatParticipantType.Mob)
                            {
                                MobIndex = 16
                            },
                            player,
                            -125,
                            875,
                            0,
                            0,
                            1)
                    ],
                    [
                        new TrackingCombatLifecycleEvent(
                            1,
                            startedAt,
                            TrackingCombatLifecycleEventKind.ZoneChanged,
                            0)
                        {
                            Participant = player,
                            Zone = new TrackingZoneIdentity(
                                "T5_FOREST_RED",
                                "1001")
                        },
                        new TrackingCombatLifecycleEvent(
                            2,
                            startedAt.AddSeconds(2),
                            TrackingCombatLifecycleEventKind.ZoneChanged,
                            1)
                        {
                            Participant = player,
                            Zone = new TrackingZoneIdentity(
                                "T6_FOREST_RED",
                                "1002")
                        }
                    ]))
            {
                SupportsDamageMeterRecoveryCommands = true
            };

            await adapter.HandleSessionUpdateAsync(update);

            adapter.RecoveryState.Should()
                .Be(DamageMeterRecoveryState.Synchronized);
            adapter.Current.Players.Should().BeEmpty(
                "packet state waits until current game metadata is ready");
            commandClient.Commands.Should().ContainSingle();

            await adapter.SetMetadataAsync(
                MobCatalog.Empty,
                SpellCatalog.Empty,
                ItemCatalog.Empty,
                key => key);

            adapter.Current.Players.Single().Damage.Should().Be(125);
            adapter.StoredSnapshots.Should().ContainSingle();
            adapter.StoredSnapshots[0].IsAutoSave.Should().BeTrue();
            adapter.StoredSnapshots[0].Location.Should()
                .Be("T5_FOREST_RED-localized");
            File.Exists(path).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            await adapter.HandleSessionUpdateAsync(update);

            commandClient.Commands.Should().ContainSingle(
                "configuration is sent once per connected helper");
            adapter.StoredSnapshots.Should().ContainSingle(
                "periodic snapshots must not duplicate automatic saves");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ConfiguredAdapter_ImportsCheckpointAfterBothStreamsReportGaps()
    {
        const long latestHealthSequence = 32769;
        const long latestLifecycleSequence = 8193;
        var directory = CreateTestDirectory();
        try
        {
            var startedAt =
                new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
            var playerGuid = Guid.NewGuid();
            var synchronizationId = Guid.NewGuid();
            var commandClient = new CompletedCommandClient();
            var policy = new TrackingDamageMeterPolicy(
                true,
                false,
                false,
                false,
                false);
            var adapter = new DamageMeterFeatureAdapter(
                commandClient,
                Path.Combine(directory, "DamageMeterSnapshots.json"),
                policy,
                synchronizationId: synchronizationId);
            await adapter.SetMetadataAsync(
                MobCatalog.Empty,
                SpellCatalog.Empty,
                ItemCatalog.Empty,
                key => key);
            await adapter.HandleSessionUpdateAsync(
                ConnectedUpdate(
                    Snapshot(startedAt, [], [])));
            adapter.RecoveryState.Should()
                .Be(DamageMeterRecoveryState.Synchronized);

            var source = new DamageMeterSessionService
            {
                IsTrackingActive = true
            };
            source.SetRecoverySynchronization(synchronizationId);
            source.Record(new TrackingCombatHealthEvent(
                1,
                startedAt.AddSeconds(1),
                new TrackingCombatParticipant(
                    900,
                    TrackingCombatParticipantType.Mob)
                {
                    MobIndex = 16
                },
                Player(100, playerGuid, "Player"),
                -75,
                925,
                0,
                0,
                1));
            source.Record(new TrackingCombatLifecycleEvent(
                1,
                startedAt.AddSeconds(2),
                TrackingCombatLifecycleEventKind.CombatStateChanged,
                1)
            {
                Participant = Player(100, playerGuid, "Player"),
                InActiveCombat = true
            });
            var checkpoint = source
                .ExportRecoveryCheckpoint(synchronizationId) with
            {
                LatestHealthSequence = latestHealthSequence,
                LatestLifecycleSequence = latestLifecycleSequence
            };
            var retained = Snapshot(startedAt, [], []) with
            {
                LatestCombatHealthEventSequence = latestHealthSequence,
                LatestCombatLifecycleEventSequence =
                    latestLifecycleSequence,
                DamageMeterRecoveryCheckpoint = checkpoint
            };

            await adapter.HandleSessionUpdateAsync(
                ConnectedUpdate(retained));

            adapter.Current.HasSequenceGap.Should().BeFalse();
            adapter.Current.LatestSequence.Should()
                .Be(latestHealthSequence);
            adapter.Current.LatestLifecycleSequence.Should()
                .Be(latestLifecycleSequence);
            adapter.Current.Players.Single().Damage.Should()
                .Be(75);
            adapter.Current.Players.Single().Spells.Single().Ticks.Should()
                .Be(1);
            commandClient.Commands.Should().ContainSingle();

            await adapter.HandleSessionUpdateAsync(new TrackingSessionUpdate(
                startedAt.AddMinutes(5),
                TrackingSessionStatus.Disconnected,
                Message: "fixture disconnect"));
            await adapter.HandleSessionUpdateAsync(
                ConnectedUpdate(retained));

            adapter.RecoveryState.Should()
                .Be(DamageMeterRecoveryState.Synchronized);
            commandClient.Commands.Should().HaveCount(2,
                "a reconnected helper must be configured again");
            adapter.Current.Players.Single().Damage.Should()
                .Be(75);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task UpdatePolicy_WhenSynchronized_UpdatesHelperAndLocalPolicy()
    {
        var directory = CreateTestDirectory();
        try
        {
            var client = new CompletedCommandClient();
            var original = new TrackingDamageMeterPolicy(
                true,
                false,
                false,
                false,
                false);
            var requested = original with
            {
                OnlyDamageToPlayersCounts = true,
                IsDamageMeterResetBeforeCombatActive = true
            };
            var adapter = new DamageMeterFeatureAdapter(
                client,
                Path.Combine(directory, "DamageMeterSnapshots.json"),
                original);
            await adapter.HandleSessionUpdateAsync(
                ConnectedUpdate(Snapshot(
                    DateTimeOffset.UtcNow,
                    [],
                    [])));

            var result = await adapter.UpdatePolicyAsync(requested);

            result.Succeeded.Should().BeTrue();
            adapter.Policy.Should().Be(requested);
            adapter.RecoveryState.Should()
                .Be(DamageMeterRecoveryState.Synchronized);
            client.Commands.Should().HaveCount(2);
            client.Commands[1].DamageMeterConfiguration?.Policy
                .Should().Be(requested);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task UpdatePolicy_WhenHelperRejects_PreservesAcceptedPolicy()
    {
        var directory = CreateTestDirectory();
        try
        {
            var client = new ScriptedCommandClient(
                CaptureSessionCommandStatus.Completed,
                CaptureSessionCommandStatus.Rejected);
            var original = new TrackingDamageMeterPolicy(
                true,
                false,
                false,
                false,
                false);
            var adapter = new DamageMeterFeatureAdapter(
                client,
                Path.Combine(directory, "DamageMeterSnapshots.json"),
                original);
            await adapter.HandleSessionUpdateAsync(
                ConnectedUpdate(Snapshot(
                    DateTimeOffset.UtcNow,
                    [],
                    [])));

            var result = await adapter.UpdatePolicyAsync(original with
            {
                IsDamageMeterResetByMapChangeActive = true
            });

            result.Status.Should()
                .Be(CaptureSessionCommandStatus.Rejected);
            adapter.Policy.Should().Be(original);
            adapter.RecoveryState.Should()
                .Be(DamageMeterRecoveryState.Rejected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task SnapshotDeletion_PersistsSelectedAndDeleteAllChanges()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(
                directory,
                "DamageMeterSnapshots.json");
            var first = new DamageMeterStoredSnapshot
            {
                Timestamp = new DateTime(
                    2026, 7, 30, 12, 0, 0, DateTimeKind.Utc),
                Location = "Mardale"
            };
            var second = new DamageMeterStoredSnapshot
            {
                Timestamp = first.Timestamp.AddMinutes(-5),
                Location = "Cairn Darg"
            };
            await new DamageMeterSnapshotStore(path)
                .SaveAsync([second, first]);
            var adapter = new DamageMeterFeatureAdapter(
                new CompletedCommandClient(),
                path,
                new TrackingDamageMeterPolicy(
                    true,
                    false,
                    false,
                    false,
                    false));

            await adapter.InitializeAsync();

            adapter.StoredSnapshots.Select(x => x.Location)
                .Should().Equal("Mardale", "Cairn Darg");
            (await adapter.DeleteStoredSnapshotAsync(
                    adapter.StoredSnapshots[0]))
                .Should().BeTrue();
            adapter.StoredSnapshots.Should().ContainSingle()
                .Which.Location.Should().Be("Cairn Darg");
            (await new DamageMeterSnapshotStore(path).LoadAsync())
                .Should().ContainSingle()
                .Which.Location.Should().Be("Cairn Darg");

            (await adapter.DeleteAllStoredSnapshotsAsync())
                .Should().BeTrue();
            adapter.StoredSnapshots.Should().BeEmpty();
            (await new DamageMeterSnapshotStore(path).LoadAsync())
                .Should().BeEmpty();
            (await adapter.DeleteAllStoredSnapshotsAsync())
                .Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TrackingSessionUpdate ConnectedUpdate(
        TrackingPacketSnapshot snapshot)
    {
        return new TrackingSessionUpdate(
            snapshot.CreatedAt,
            TrackingSessionStatus.Capturing,
            snapshot)
        {
            SupportsDamageMeterRecoveryCommands = true
        };
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset startedAt,
        IReadOnlyList<TrackingCombatHealthEvent> healthEvents,
        IReadOnlyList<TrackingCombatLifecycleEvent> lifecycleEvents)
    {
        return new TrackingPacketSnapshot(
            startedAt.AddSeconds(3),
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = startedAt,
            CombatHealthEvents = healthEvents,
            LatestCombatHealthEventSequence =
                healthEvents.LastOrDefault()?.Sequence,
            CombatLifecycleEvents = lifecycleEvents,
            LatestCombatLifecycleEventSequence =
                lifecycleEvents.LastOrDefault()?.Sequence
        };
    }

    private static TrackingCombatParticipant Player(
        long objectId,
        Guid characterGuid,
        string name)
    {
        return new TrackingCombatParticipant(
            objectId,
            TrackingCombatParticipantType.Player)
        {
            CharacterGuid = characterGuid,
            Name = name,
            IsInParty = true,
            IsLocalPlayer = true
        };
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"damage-meter-feature-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class CompletedCommandClient
        : ICaptureSessionCommandClient
    {
        public List<CaptureSessionCommand> Commands { get; } = [];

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
            return Task.FromResult(new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Completed,
                "fixture command completed"));
        }
    }

    private sealed class ScriptedCommandClient(
        params CaptureSessionCommandStatus[] statuses)
        : ICaptureSessionCommandClient
    {
        private readonly Queue<CaptureSessionCommandStatus> _statuses =
            new(statuses);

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
            var status = _statuses.Dequeue();
            return Task.FromResult(new CaptureSessionCommandResult(
                command.CommandId,
                status,
                $"fixture command {status}"));
        }
    }

}
