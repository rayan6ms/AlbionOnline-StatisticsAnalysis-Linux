using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DungeonHistoryStoreTests
{
    [Test]
    public void SaveAndLoad_PreservesWindowsShapeAndPortableRunState()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "DungeonRuns.json");
        var store = new DungeonHistoryStore(path);
        var run = RichRun(At(10));

        store.Save(Snapshot(run)).Should()
            .Be(DungeonHistorySaveStatus.Saved);

        using (var document = JsonDocument.Parse(File.ReadAllBytes(path)))
        {
            var root = document.RootElement[0];
            root.GetProperty("Mode").GetInt32().Should()
                .Be((int) DungeonSessionMode.Mists);
            root.GetProperty("MapType").GetInt32().Should()
                .Be((int) DungeonSessionMapType.Mists);
            root.GetProperty("Status").GetInt32().Should().Be(1);
            root.GetProperty("Tier").GetInt32().Should().Be(7);
            root.GetProperty("CityFaction").GetInt32().Should().Be(0);
            root.GetProperty("FactionCoins").GetDouble().Should().Be(0);
            root.GetProperty("Events")[0]
                .GetProperty("Status").GetInt32().Should().Be(2);
            root.GetProperty("Events")[0]
                .GetProperty("Id").GetInt32().Should().Be(42);
            root.GetProperty("CheckPoints")[0]
                .GetProperty("Id").GetInt32().Should().Be(51);
            root.GetProperty("RunningIntervals").GetArrayLength()
                .Should().Be(2);
        }

        var loaded = new DungeonHistoryStore(path).Load();
        loaded.Status.Should().Be(DungeonHistoryLoadStatus.Loaded);
        loaded.Runs.Should().ContainSingle();
        loaded.Runs[0].Should().BeEquivalentTo(run);
        if (OperatingSystem.IsLinux())
        {
            File.GetUnixFileMode(path).Should().Be(
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Test]
    public void Load_ReadsCurrentWindowsDtoWithoutPortableAdditions()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "DungeonRuns.json");
        File.WriteAllText(
            path,
            """
            [{
              "Mode":1,
              "MapType":1,
              "MainMapIndex":"T6_SOLO_BLACK",
              "GuidList":["11111111-1111-1111-1111-111111111111"],
              "Tier":6,
              "Level":2,
              "Faction":1,
              "CityFaction":0,
              "EnterDungeonFirstTime":"2026-07-30T12:00:00Z",
              "TotalRunTimeInSeconds":125,
              "Events":[{
                "Id":12,
                "Opened":"2026-07-30T12:01:00Z",
                "IsBossChest":true,
                "IsChestOpen":true,
                "Rarity":3,
                "Status":2,
                "Type":1,
                "UniqueName":"KEEPER_BOSS_CHEST_RARE",
                "ShrineType":0,
                "ShrineBuff":0
              }],
              "Loot":[{
                "UniqueName":"T6_MAIN_SWORD",
                "UtcDiscoveryTime":"2026-07-30T12:01:30Z",
                "Quantity":2,
                "EstimatedMarketValueInternal":1230000
              }],
              "Status":1,
              "Fame":1000,
              "ReSpec":20,
              "Silver":300,
              "Might":0,
              "Favor":0,
              "BrecilianStanding":0,
              "FactionCoins":5,
              "FactionFlags":6,
              "DiedName":"",
              "KilledBy":"",
              "KillStatus":0,
              "MistsRarity":0,
              "CheckPoints":[{"Id":4,"Status":2}]
            }]
            """);

        var result = new DungeonHistoryStore(path).Load();

        result.Status.Should().Be(DungeonHistoryLoadStatus.Loaded);
        var run = result.Runs.Should().ContainSingle().Subject;
        run.Status.Should().Be(DungeonSessionRunStatus.Done);
        run.TotalRunTimeInSeconds.Should().Be(125);
        run.RunningIntervals.Should().Equal(
            new DungeonSessionInterval(
                At(0),
                At(125)));
        run.Events.Should().ContainSingle()
            .Which.Status.Should()
            .Be(DungeonSessionPointOfInterestStatus.Open);
        run.Events[0].ObjectId.Should().Be(12);
        run.Loot.Should().ContainSingle();
        run.Loot[0].ItemIndex.Should().Be(0);
        run.CheckPoints.Should().Equal(
            new DungeonSessionCheckPoint(
                4,
                DungeonSessionCheckPointStatus.Done));
    }

    [Test]
    public void Load_RecoversValidTemporaryFileAndRejectsMalformedData()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "DungeonRuns.json");
        var source = new DungeonHistoryStore(
            Path.Combine(directory.Path, "source.json"));
        source.Save(Snapshot(RichRun(At(10))));
        File.Copy(source.FilePath, path + ".tmp");
        File.WriteAllText(path, "{not json");

        var recovered = new DungeonHistoryStore(path).Load();

        recovered.Status.Should()
            .Be(DungeonHistoryLoadStatus.RecoveredTemporaryFile);
        recovered.Runs.Should().ContainSingle();
        File.Exists(path + ".tmp").Should().BeFalse();

        File.WriteAllText(path, "{still not json");
        var malformedStore = new DungeonHistoryStore(path);
        var malformed = malformedStore.Load();
        malformed.Status.Should()
            .Be(DungeonHistoryLoadStatus.Malformed);
        malformed.Runs.Should().BeEmpty();
        malformedStore.Save(Snapshot()).Should().Be(
            DungeonHistorySaveStatus.BlockedByMalformedHistory);
        File.ReadAllText(path).Should().Be("{still not json");
    }

    [Test]
    public void Save_DoesNotReplaceHistoryFromIncompleteSession()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "DungeonRuns.json");
        var store = new DungeonHistoryStore(path);
        store.Save(Snapshot(RichRun(At(10))));
        var original = File.ReadAllBytes(path);
        var incomplete = Snapshot(
            RichRun(At(20)) with
            {
                Status = DungeonSessionRunStatus.Active
            }) with
        {
            HasDungeonEventSequenceGap = true
        };
        incomplete = incomplete with { };
        incomplete = new DungeonSessionSnapshot(
            incomplete.Runs,
            incomplete.CurrentMapGuid,
            true,
            incomplete.LastSessionEventSequence,
            incomplete.UpdatedAt)
        {
            HasDungeonEventSequenceGap = true
        };

        store.Save(incomplete).Should()
            .Be(DungeonHistorySaveStatus.SkippedIncompleteSession);
        File.ReadAllBytes(path).Should().Equal(original);
    }

    [Test]
    public void Save_SkipsActiveRunsAndBoundsNewestCompletedHistory()
    {
        using var directory = new TemporaryDirectory();
        var store = new DungeonHistoryStore(
            Path.Combine(directory.Path, "DungeonRuns.json"));
        var runs = Enumerable.Range(
                0,
                DungeonHistoryStore.MaximumRuns + 2)
            .Select(index => BasicRun(
                At(index),
                GuidFrom(index + 1)))
            .Append(BasicRun(
                    At(DungeonHistoryStore.MaximumRuns + 10),
                    Guid.NewGuid())
                with { Status = DungeonSessionRunStatus.Active })
            .ToArray();

        store.Save(Snapshot(runs)).Should()
            .Be(DungeonHistorySaveStatus.Saved);
        var loaded = new DungeonHistoryStore(store.FilePath).Load();

        loaded.Runs.Should().HaveCount(
            DungeonHistoryStore.MaximumRuns);
        loaded.Runs.Should().OnlyContain(run =>
            run.Status == DungeonSessionRunStatus.Done);
        loaded.Runs[0].EnteredAt.Should()
            .Be(At(DungeonHistoryStore.MaximumRuns + 1));
        loaded.Runs[^1].EnteredAt.Should().Be(At(2));
    }

    [Test]
    public void RestoreCompletedRuns_DeduplicatesAndSurvivesCaptureRestart()
    {
        var completed = BasicRun(At(0), Guid.NewGuid());
        var service = new DungeonSessionService(At(0));
        service.RestoreCompletedRuns([completed, completed], At(20))
            .Runs.Should().ContainSingle();
        var activeGuid = Guid.NewGuid();
        service.Record(new StatisticsAnalysisTool.Network.Tracking
            .TrackingSessionEvent(
                1,
                At(30),
                StatisticsAnalysisTool.Network.Tracking
                    .TrackingSessionEventKind.MapChanged)
            {
                Zone = new StatisticsAnalysisTool.Network.Tracking
                    .TrackingZoneIdentity(
                        $"@RANDOMDUNGEON@{activeGuid}",
                        "T6_SOLO_BLACK")
            });

        var restarted = service.Apply(
            new StatisticsAnalysisTool.Network.Tracking
                .TrackingPacketSnapshot(
                    At(40),
                    0,
                    0,
                    0,
                    [],
                    [],
                    [],
                    [],
                    [])
            {
                CaptureStartedAt = At(40),
                LatestSessionEventSequence = 0
            },
            At(40));

        restarted.Runs.Should().ContainSingle();
        restarted.Runs[0].Should().BeEquivalentTo(completed);
    }

    [Test]
    public void RestoreCompletedRuns_SeedsRetainedReplayAfterStoredHistory()
    {
        var storedGuid = Guid.NewGuid();
        var stored = BasicRun(At(0), storedGuid) with
        {
            Values = new DungeonSessionValues(100, 0, 0, 0, 0)
        };
        var currentGuid = Guid.NewGuid();
        var service = new DungeonSessionService();
        service.RestoreCompletedRuns([stored], At(11));
        var retained = new[]
        {
            MapEvent(1, At(0), storedGuid),
            new TrackingSessionEvent(
                2,
                At(5),
                TrackingSessionEventKind.ValueGained,
                TrackingSessionValueKind.Fame,
                100),
            new TrackingSessionEvent(
                3,
                At(10),
                TrackingSessionEventKind.MapChanged)
            {
                Zone = new TrackingZoneIdentity("T6_BLACK", "T6_BLACK")
            },
            MapEvent(4, At(20), currentGuid),
            new TrackingSessionEvent(
                5,
                At(25),
                TrackingSessionEventKind.ValueGained,
                TrackingSessionValueKind.Fame,
                5)
        };

        var result = service.Apply(new TrackingPacketSnapshot(
            At(25),
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = At(0),
            SessionEvents = retained,
            LatestSessionEventSequence = 5
        });

        result.HasSequenceGap.Should().BeFalse();
        result.Runs.Should().HaveCount(2);
        result.Runs.Single(run => run.MapGuids.Contains(storedGuid))
            .Values.Fame.Should().Be(100);
        result.ActiveRun!.MapGuids.Should().Contain(currentGuid);
        result.ActiveRun.Values.Fame.Should().Be(5);
    }

    private static DungeonSessionSnapshot Snapshot(
        params DungeonSessionRunSnapshot[] runs)
    {
        return new DungeonSessionSnapshot(
            runs,
            null,
            false,
            null,
            runs.Length == 0 ? At(0) : runs.Max(x => x.EnteredAt));
    }

    private static DungeonSessionRunSnapshot RichRun(
        DateTimeOffset enteredAt)
    {
        var firstGuid = Guid.Parse(
            "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var secondGuid = Guid.Parse(
            "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var loot = new DungeonSessionLootItem(
            43,
            9001,
            "T7_MAIN_SWORD",
            2,
            enteredAt.AddSeconds(50),
            1_250_000);
        return new DungeonSessionRunSnapshot(
            [firstGuid, secondGuid],
            DungeonSessionMapType.Mists,
            DungeonSessionMode.Mists,
            "T7_BLACK",
            enteredAt,
            DungeonSessionRunStatus.Done,
            [
                new DungeonSessionInterval(
                    enteredAt,
                    enteredAt.AddSeconds(30)),
                new DungeonSessionInterval(
                    enteredAt.AddSeconds(40),
                    enteredAt.AddSeconds(70))
            ],
            60,
            new DungeonSessionValues(100, 5, 25, 7, 9),
            7,
            -1,
            false,
            DungeonSessionFaction.Mists,
            [
                new DungeonSessionPointOfInterest(
                    42,
                    "MISTS_CHEST_RARE",
                    DungeonSessionPointOfInterestType.Chest,
                    DungeonSessionTreasureRarity.Rare,
                    DungeonSessionShrineType.Unknown,
                    DungeonSessionShrineBuff.Unknown,
                    true,
                    DungeonSessionPointOfInterestStatus.Open,
                    enteredAt.AddSeconds(45))
            ])
        {
            Loot = [loot],
            TotalLootValue = loot.TotalEstimatedMarketValue,
            MostValuableLoot = loot,
            DiedName = "Opponent",
            KilledBy = "Local",
            KillStatus = DungeonSessionKillStatus.OpponentDead,
            CheckPoints =
            [
                new DungeonSessionCheckPoint(
                    51,
                    DungeonSessionCheckPointStatus.Done)
            ],
            BrecilienStanding = 12.5,
            ClusterType = DungeonSessionClusterType.Black,
            MistsRarity = DungeonSessionMistsRarity.Epic
        };
    }

    private static DungeonSessionRunSnapshot BasicRun(
        DateTimeOffset enteredAt,
        Guid guid)
    {
        return new DungeonSessionRunSnapshot(
            [guid],
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            "T6_SOLO_BLACK",
            enteredAt,
            DungeonSessionRunStatus.Done,
            [
                new DungeonSessionInterval(
                    enteredAt,
                    enteredAt.AddSeconds(10))
            ],
            10,
            new DungeonSessionValues(1, 0, 0, 0, 0),
            6,
            0,
            true,
            DungeonSessionFaction.Keeper,
            []);
    }

    private static Guid GuidFrom(int value)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(value).CopyTo(bytes, 0);
        return new Guid(bytes);
    }

    private static TrackingSessionEvent MapEvent(
        long sequence,
        DateTimeOffset observedAt,
        Guid guid)
    {
        return new TrackingSessionEvent(
            sequence,
            observedAt,
            TrackingSessionEventKind.MapChanged)
        {
            Zone = new TrackingZoneIdentity(
                $"@RANDOMDUNGEON@{guid}",
                "T6_SOLO_BLACK")
        };
    }

    private static DateTimeOffset At(int seconds)
    {
        return new DateTimeOffset(
            2026,
            7,
            30,
            12,
            0,
            0,
            TimeSpan.Zero).AddSeconds(seconds);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"dungeon-history-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
