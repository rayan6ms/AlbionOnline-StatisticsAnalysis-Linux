using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class GatheringServiceTests
{
    [Test]
    public void Apply_GroupsWindowsResourceProcessesAndPersistsOnce()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var captureStartedAt = now.AddHours(-1);
            var characterGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            var snapshot = CreateSnapshot(
                captureStartedAt,
                characterGuid,
                [
                    Gathered(1, now.AddMinutes(-2), 420, 2715, 3, 1, 2),
                    Gathered(2, now.AddMinutes(-1), 420, 2715, 4, 0, 2),
                    Gathered(3, now, 421, 2716, 1, 0, 0)
                ]);

            var first = service.Apply(snapshot, now);
            var repeated = service.Apply(snapshot, now);
            var restarted = new GatheringService(store)
                .Apply(snapshot, now);
            var grouped = first.Entries.Single(x => x.ObjectId == 420);

            grouped.StandardAmount.Should().Be(7);
            grouped.CollectorBonusAmount.Should().Be(1);
            grouped.PremiumBonusAmount.Should().Be(4);
            grouped.TotalAmount.Should().Be(12);
            grouped.MiningProcesses.Should().Be(2);
            first.TotalAmount.Should().Be(13);
            repeated.Should().BeEquivalentTo(first);
            restarted.Should().BeEquivalentTo(first);
            store.Load().Should().HaveCount(3);
            Directory.GetFiles(directory, "*.tmp").Should().BeEmpty();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(store.Path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Delete_RemovesOnlyCurrentPlayersSelectedEntry()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var playerGuid = Guid.NewGuid();
            var otherGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            var playerSnapshot = CreateSnapshot(
                now.AddHours(-1),
                playerGuid,
                [Gathered(1, now, 420, 2715, 3, 1, 2)]);
            var otherSnapshot = CreateSnapshot(
                now.AddHours(-2),
                otherGuid,
                [Gathered(1, now, 500, 3000, 5, 0, 0)]);
            service.Apply(playerSnapshot, now);
            service.Apply(otherSnapshot, now);
            var player = playerSnapshot.CurrentPlayer;
            var selected = service.CreateSnapshot(player).Entries.Single();

            service.Delete(selected.RecordIds, player).Should().BeTrue();

            service.CreateSnapshot(player).Entries.Should().BeEmpty();
            service.CreateSnapshot(otherSnapshot.CurrentPlayer)
                .Entries.Should().ContainSingle();
            store.Load().Should().ContainSingle(x =>
                x.CharacterGuid == otherGuid);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_RetriesAnEventAfterTheStoreBecomesWritable()
    {
        var directory = CreateTestDirectory();
        try
        {
            var blockedDirectory = Path.Combine(directory, "blocked");
            File.WriteAllText(blockedDirectory, "not a directory");
            var store = new GatheringStore(
                Path.Combine(blockedDirectory, "gathering.json"));
            var service = new GatheringService(store);
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var snapshot = CreateSnapshot(
                now.AddHours(-1),
                Guid.NewGuid(),
                [Gathered(1, now, 420, 2715, 3, 1, 2)]);

            service.Apply(snapshot, now).Entries.Should().BeEmpty();

            File.Delete(blockedDirectory);
            Directory.CreateDirectory(blockedDirectory);
            service.Apply(snapshot, now).Entries.Should().ContainSingle();
            store.Load().Should().ContainSingle();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_DoesNotImportEventsObservedWhileGatheringIsInactive()
    {
        var directory = CreateTestDirectory();
        try
        {
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var snapshot = CreateSnapshot(
                now.AddHours(-1),
                Guid.NewGuid(),
                [Gathered(1, now, 420, 2715, 3, 1, 2)]);

            service.Apply(snapshot, now, acceptNewEvents: false)
                .Entries.Should().BeEmpty();
            service.Apply(snapshot, now, acceptNewEvents: true)
                .Entries.Should().BeEmpty();
            store.Load().Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_PersistsFishingDistinctionAndSnapshotMarketValue()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            var snapshot = CreateSnapshot(
                now.AddHours(-1),
                Guid.NewGuid(),
                [
                    Gathered(
                        1,
                        now,
                        900,
                        2717,
                        2,
                        0,
                        0,
                        hasBeenFished: true,
                        estimatedMarketValueInternal: 800_000)
                ]);

            var result = service.Apply(snapshot, now);
            var restarted = new GatheringService(store)
                .Apply(snapshot, now);

            result.Entries.Should().ContainSingle();
            result.Entries[0].HasBeenFished.Should().BeTrue();
            result.Entries[0].MiningProcesses.Should().Be(0);
            result.Entries[0].EstimatedMarketValue.Should().Be(80);
            result.Entries[0].TotalMarketValue.Should().Be(160);
            result.TotalMarketValue.Should().Be(160);
            restarted.Should().BeEquivalentTo(result);
            store.Load().Should().ContainSingle(x =>
                x.HasBeenFished
                && x.EstimatedMarketValueInternal == 800_000);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(GatheringAutoDelete.DeleteAfter7Days, 7)]
    [TestCase(GatheringAutoDelete.DeleteAfter14Days, 14)]
    [TestCase(GatheringAutoDelete.DeleteAfter30Days, 30)]
    [TestCase(GatheringAutoDelete.DeleteAfter365Days, 365)]
    public void Apply_AutoDeleteUsesStrictWindowsUtcBoundaryAfterNewObject(
        GatheringAutoDelete autoDelete,
        int days)
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            var playerSnapshot = CreateSnapshot(
                now.AddDays(-400),
                characterGuid,
                [
                    Gathered(
                        1,
                        now.AddDays(-days),
                        100,
                        2715,
                        1,
                        0,
                        0),
                    Gathered(
                        2,
                        now.AddDays(-days).AddTicks(-1),
                        101,
                        2715,
                        1,
                        0,
                        0),
                    Gathered(
                        3,
                        now.AddDays(-1),
                        102,
                        2715,
                        1,
                        0,
                        0)
                ]);
            service.Apply(
                playerSnapshot,
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);
            var trigger = CreateSnapshot(
                now.AddMinutes(-1),
                characterGuid,
                [Gathered(1, now, 200, 2716, 1, 0, 0)]);

            var result = service.Apply(
                trigger,
                now,
                autoDelete: autoDelete);

            result.Entries.Select(x => x.ObjectId).Should()
                .BeEquivalentTo([100L, 102L, 200L]);
            store.Load().Select(x => x.ObjectId).Should()
                .BeEquivalentTo([100L, 102L, 200L]);
            new GatheringService(store)
                .CreateSnapshot(trigger.CurrentPlayer)
                .Should().BeEquivalentTo(result);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_NeverDeletePreservesRecordsOlderThan365Days()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            service.Apply(
                CreateSnapshot(
                    now.AddDays(-500),
                    characterGuid,
                    [
                        Gathered(
                            1,
                            now.AddDays(-400),
                            100,
                            2715,
                            1,
                            0,
                            0)
                    ]),
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);
            var trigger = CreateSnapshot(
                now.AddMinutes(-1),
                characterGuid,
                [Gathered(1, now, 200, 2716, 1, 0, 0)]);

            var result = service.Apply(
                trigger,
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);

            result.Entries.Select(x => x.ObjectId).Should()
                .BeEquivalentTo([100L, 200L]);
            new GatheringService(store)
                .CreateSnapshot(trigger.CurrentPlayer)
                .Entries.Select(x => x.ObjectId).Should()
                .BeEquivalentTo([100L, 200L]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_ChangingAutoDeleteDoesNotPruneUntilNewObjectArrives()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            var seeded = CreateSnapshot(
                now.AddDays(-30),
                characterGuid,
                [
                    Gathered(
                        1,
                        now.AddDays(-8),
                        100,
                        2715,
                        1,
                        0,
                        0),
                    Gathered(
                        2,
                        now.AddMinutes(-1),
                        420,
                        2715,
                        1,
                        0,
                        0)
                ]);
            service.Apply(
                seeded,
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);

            service.Apply(
                    CreateSnapshot(
                        seeded.CaptureStartedAt!.Value,
                        characterGuid,
                        []),
                    now,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Select(x => x.ObjectId).Should()
                .BeEquivalentTo([100L, 420L]);

            var repeatedProcess = CreateSnapshot(
                seeded.CaptureStartedAt.Value,
                characterGuid,
                [
                    .. seeded.GatheringEvents,
                    Gathered(3, now, 420, 2715, 1, 0, 0)
                ]);
            service.Apply(
                    repeatedProcess,
                    now,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Select(x => x.ObjectId).Should()
                .BeEquivalentTo([100L, 420L]);

            var newObject = repeatedProcess with
            {
                GatheringEvents =
                [
                    .. repeatedProcess.GatheringEvents,
                    Gathered(4, now, 421, 2716, 1, 0, 0)
                ],
                LatestGatheringEventSequence = 4
            };
            service.Apply(
                    newObject,
                    now,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Select(x => x.ObjectId).Should()
                .BeEquivalentTo([420L, 421L]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_InactiveGatheringDoesNotTriggerRetentionLater()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            service.Apply(
                CreateSnapshot(
                    now.AddDays(-30),
                    characterGuid,
                    [
                        Gathered(
                            1,
                            now.AddDays(-8),
                            100,
                            2715,
                            1,
                            0,
                            0)
                    ]),
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);
            var trigger = CreateSnapshot(
                now.AddMinutes(-1),
                characterGuid,
                [Gathered(1, now, 200, 2716, 1, 0, 0)]);

            service.Apply(
                    trigger,
                    now,
                    acceptNewEvents: false,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Should().ContainSingle(x => x.ObjectId == 100);
            service.Apply(
                    trigger,
                    now,
                    acceptNewEvents: true,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Should().ContainSingle(x => x.ObjectId == 100);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_RetriesRetentionAndNewObjectAfterSaveFailure()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var storageDirectory = Path.Combine(directory, "storage");
            var savedDirectory = Path.Combine(directory, "saved");
            var store = new GatheringStore(
                Path.Combine(storageDirectory, "gathering.json"));
            var service = new GatheringService(store);
            service.Apply(
                CreateSnapshot(
                    now.AddDays(-30),
                    characterGuid,
                    [
                        Gathered(
                            1,
                            now.AddDays(-8),
                            100,
                            2715,
                            1,
                            0,
                            0)
                    ]),
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);
            Directory.Move(storageDirectory, savedDirectory);
            File.WriteAllText(storageDirectory, "not a directory");
            var trigger = CreateSnapshot(
                now.AddMinutes(-1),
                characterGuid,
                [Gathered(1, now, 200, 2716, 1, 0, 0)]);

            service.Apply(
                    trigger,
                    now,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Should().ContainSingle(x => x.ObjectId == 100);

            File.Delete(storageDirectory);
            Directory.Move(savedDirectory, storageDirectory);
            service.Apply(
                    trigger,
                    now,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Should().ContainSingle(x => x.ObjectId == 200);
            store.Load().Should().ContainSingle(x => x.ObjectId == 200);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_SuccessfulFishingCatchTriggersRetention()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new GatheringStore(
                Path.Combine(directory, "gathering.json"));
            var service = new GatheringService(store);
            service.Apply(
                CreateSnapshot(
                    now.AddDays(-30),
                    characterGuid,
                    [
                        Gathered(
                            1,
                            now.AddDays(-8),
                            100,
                            2715,
                            1,
                            0,
                            0)
                    ]),
                now,
                autoDelete: GatheringAutoDelete.NeverDelete);
            var fishing = CreateSnapshot(
                now.AddMinutes(-1),
                characterGuid,
                [
                    Gathered(
                        1,
                        now,
                        900,
                        2717,
                        2,
                        0,
                        0,
                        hasBeenFished: true)
                ]);

            service.Apply(
                    fishing,
                    now,
                    autoDelete: GatheringAutoDelete.DeleteAfter7Days)
                .Entries.Should().ContainSingle(x =>
                    x.ObjectId == 900 && x.HasBeenFished);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TrackingGatheringEvent Gathered(
        long sequence,
        DateTimeOffset gatheredAt,
        long objectId,
        int itemIndex,
        int standard,
        int collector,
        int premium,
        bool hasBeenFished = false,
        long estimatedMarketValueInternal = 0)
    {
        return new TrackingGatheringEvent(
            sequence,
            gatheredAt,
            1562,
            objectId,
            itemIndex,
            standard,
            collector,
            premium,
            0,
            null,
            AlbionServerLocation.Unknown,
            new TrackingZoneIdentity(
                "T6_STEPPE_RED",
                "fixture-cluster"),
            hasBeenFished,
            estimatedMarketValueInternal);
    }

    private static TrackingPacketSnapshot CreateSnapshot(
        DateTimeOffset captureStartedAt,
        Guid characterGuid,
        IReadOnlyList<TrackingGatheringEvent> events)
    {
        return new TrackingPacketSnapshot(
            DateTimeOffset.UtcNow,
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt,
            CurrentPlayer = new TrackingPlayerIdentity(
                "PlayerOne",
                AlbionServerLocation.Europe)
            {
                CharacterGuid = characterGuid
            },
            GatheringEvents = events,
            LatestGatheringEventSequence =
                events.Count == 0 ? null : events.Max(x => x.Sequence)
        };
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-gathering-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
