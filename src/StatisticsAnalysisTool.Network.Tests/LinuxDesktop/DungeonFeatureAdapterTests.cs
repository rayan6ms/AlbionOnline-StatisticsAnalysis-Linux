using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class DungeonFeatureAdapterTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Adapter_LoadsProjectsSelectsDeletesAndPersists()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var path = Path.Combine(directory, "DungeonRuns.json");
            var store = new DungeonHistoryStore(path);
            var first = Run(1, Now.AddHours(-2), fame: 10);
            var second = Run(2, Now.AddHours(-1), fame: 20);
            store.Save(Snapshot(first, second))
                .Should().Be(DungeonHistorySaveStatus.Saved);

            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(path),
                new DungeonPresentationSettings(false, 125),
                Now);

            adapter.LoadStatus.Should().Be(DungeonHistoryLoadStatus.Loaded);
            adapter.Current.FilteredRuns
                .Select(DungeonRunIdentity.From)
                .Should().Equal(
                    DungeonRunIdentity.From(second),
                    DungeonRunIdentity.From(first));
            adapter.SelectRun(
                DungeonRunIdentity.From(second),
                true,
                Now);
            var result = adapter.Delete(
                DungeonRunDeleteScope.Selected,
                Now);

            result.RemovedRuns.Should().Be(1);
            result.IsPersisted.Should().BeTrue();
            adapter.Current.Session.Runs.Should().ContainSingle();
            DungeonRunIdentity.From(adapter.Current.Session.Runs[0])
                .Should().Be(DungeonRunIdentity.From(first));
            var persisted = new DungeonHistoryStore(path).Load().Runs;
            persisted.Should().ContainSingle();
            DungeonRunIdentity.From(persisted[0])
                .Should().Be(DungeonRunIdentity.From(first));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Adapter_ReportsMalformedHistoryAndBlockedEmptyReplacement()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var path = Path.Combine(directory, "DungeonRuns.json");
            File.WriteAllText(path, "{ malformed");

            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(path),
                new DungeonPresentationSettings(false, 125),
                Now);

            adapter.LoadStatus.Should().Be(
                DungeonHistoryLoadStatus.Malformed);
            var result = adapter.Delete(
                DungeonRunDeleteScope.All,
                Now);
            result.RemovedRuns.Should().Be(0);
            result.SaveStatus.Should().Be(
                DungeonHistorySaveStatus.BlockedByMalformedHistory);
            File.ReadAllText(path).Should().Be("{ malformed");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Adapter_ReportsPersistenceFailure()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var blockingFile = Path.Combine(directory, "not-a-directory");
            File.WriteAllText(blockingFile, "block");
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(
                    Path.Combine(blockingFile, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 125),
                Now);

            var result = adapter.Delete(
                DungeonRunDeleteScope.All,
                Now);

            result.SaveStatus.Should().Be(
                DungeonHistorySaveStatus.Failed);
            result.IsPersisted.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Adapter_SwitchesHistoryStoresWithoutCrossServerLeakage()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var americaPath = Path.Combine(directory, "america.json");
            var europePath = Path.Combine(directory, "europe.json");
            var america = Run(1, Now.AddHours(-2), fame: 10);
            var europe = Run(2, Now.AddHours(-1), fame: 20);
            new DungeonHistoryStore(americaPath).Save(Snapshot(america));
            new DungeonHistoryStore(europePath).Save(Snapshot(europe));
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(americaPath),
                new DungeonPresentationSettings(false, 125),
                Now);

            var switched = adapter.SwitchHistoryStore(
                new DungeonHistoryStore(europePath),
                Now);
            switched.Session.Runs.Should().ContainSingle();
            DungeonRunIdentity.From(switched.Session.Runs[0])
                .Should().Be(DungeonRunIdentity.From(europe));
            adapter.HistoryPath.Should().Be(
                Path.GetFullPath(europePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(0)]
    [TestCase(-1)]
    public void Adapter_NormalizesInvalidSplitterSettings(double value)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(
                    Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(true, value),
                Now);

            adapter.PresentationSettings.Should().Be(
                new DungeonPresentationSettings(true, 125));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Adapter_CommitsPresentationSettingsOnlyAfterPersistence()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            DungeonPresentationSettings? saved = null;
            var shouldSave = false;
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(
                    Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 125),
                Now,
                settings =>
                {
                    saved = settings;
                    return shouldSave;
                });

            var rejected = adapter.UpdatePresentationSettings(
                new DungeonPresentationSettings(true, 180));
            rejected.IsPersisted.Should().BeFalse();
            rejected.Settings.Should().Be(
                new DungeonPresentationSettings(false, 125));
            saved.Should().Be(
                new DungeonPresentationSettings(true, 180));

            shouldSave = true;
            var accepted = adapter.UpdatePresentationSettings(
                new DungeonPresentationSettings(true, 180));
            accepted.IsPersisted.Should().BeTrue();
            adapter.PresentationSettings.Should().Be(
                new DungeonPresentationSettings(true, 180));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Adapter_EmitsOneSoundRequestWhenEnabledTimerExpires()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(
                    Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(true, 125),
                Now);
            var requests = 0;
            adapter.DungeonClosedSoundRequested += (_, _) => requests++;
            adapter.ResetCloseTimer(Now);

            adapter.TickCloseTimer(Now.AddSeconds(90));
            adapter.TickCloseTimer(Now.AddSeconds(91));

            requests.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Adapter_CloseTimerDoesNotResetWhenEnteringNextDungeonFloor()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(
                    Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 125),
                Now);
            var floor1 = Guid.NewGuid();
            var floor2 = Guid.NewGuid();
            var floor3 = Guid.NewGuid();
            var nextDungeon = Guid.NewGuid();

            var s1 = new StatisticsAnalysisTool.Network.Tracking.TrackingPacketSnapshot(
                Now, 0, 1, 0, [], [], [], [], [])
            {
                CaptureStartedAt = Now,
                SessionEvents =
                [
                    new StatisticsAnalysisTool.Network.Tracking.TrackingSessionEvent(
                        1,
                        Now,
                        StatisticsAnalysisTool.Network.Tracking.TrackingSessionEventKind.MapChanged)
                    {
                        Zone = new StatisticsAnalysisTool.Network.Tracking.TrackingZoneIdentity(
                            $"@RANDOMDUNGEON@{floor1}", "4312")
                    }
                ],
                LatestSessionEventSequence = 1
            };
            adapter.Apply(s1, Now);
            adapter.CloseTimer.IsVisible.Should().BeTrue();
            adapter.CloseTimer.IsRunning.Should().BeTrue();
            adapter.CloseTimer.IsDungeonClosed.Should().BeFalse();

            // Advance 40s, then enter floor 2 of the SAME dungeon: timer must keep counting down
            adapter.TickCloseTimer(Now.AddSeconds(40));
            adapter.CloseTimer.Remaining.Should().Be(TimeSpan.FromSeconds(50));

            var s2 = s1 with
            {
                CreatedAt = Now.AddSeconds(41),
                SessionEvents =
                [
                    .. s1.SessionEvents,
                    new StatisticsAnalysisTool.Network.Tracking.TrackingSessionEvent(
                        2,
                        Now.AddSeconds(41),
                        StatisticsAnalysisTool.Network.Tracking.TrackingSessionEventKind.MapChanged)
                    {
                        Zone = new StatisticsAnalysisTool.Network.Tracking.TrackingZoneIdentity(
                            $"@RANDOMDUNGEON@{floor2}", "4312")
                    }
                ],
                LatestSessionEventSequence = 2
            };
            adapter.Apply(s2, Now.AddSeconds(41));
            adapter.CloseTimer.IsRunning.Should().BeTrue();
            adapter.CloseTimer.EndsAt.Should().Be(Now.AddSeconds(90));

            // Expire timer (dungeon is now Safe), then enter floor 3 of the SAME dungeon: must STAY Safe!
            adapter.TickCloseTimer(Now.AddSeconds(95));
            adapter.CloseTimer.IsDungeonClosed.Should().BeTrue();
            adapter.CloseTimer.IsRunning.Should().BeFalse();

            var s3 = s2 with
            {
                CreatedAt = Now.AddSeconds(100),
                SessionEvents =
                [
                    .. s2.SessionEvents,
                    new StatisticsAnalysisTool.Network.Tracking.TrackingSessionEvent(
                        3,
                        Now.AddSeconds(100),
                        StatisticsAnalysisTool.Network.Tracking.TrackingSessionEventKind.MapChanged)
                    {
                        Zone = new StatisticsAnalysisTool.Network.Tracking.TrackingZoneIdentity(
                            $"@RANDOMDUNGEON@{floor3}", "4312")
                    }
                ],
                LatestSessionEventSequence = 3
            };
            adapter.Apply(s3, Now.AddSeconds(100));
            adapter.CloseTimer.IsVisible.Should().BeTrue();
            adapter.CloseTimer.IsDungeonClosed.Should().BeTrue();
            adapter.CloseTimer.IsRunning.Should().BeFalse();

            // Leave to overworld, then enter a new dungeon: timer MUST restart!
            var s4 = s3 with
            {
                CreatedAt = Now.AddSeconds(120),
                SessionEvents =
                [
                    .. s3.SessionEvents,
                    new StatisticsAnalysisTool.Network.Tracking.TrackingSessionEvent(
                        4,
                        Now.AddSeconds(120),
                        StatisticsAnalysisTool.Network.Tracking.TrackingSessionEventKind.MapChanged)
                    {
                        Zone = new StatisticsAnalysisTool.Network.Tracking.TrackingZoneIdentity(
                            "4312", "4312")
                    }
                ],
                LatestSessionEventSequence = 4
            };
            adapter.Apply(s4, Now.AddSeconds(120));
            adapter.CloseTimer.IsVisible.Should().BeFalse();

            var s5 = s4 with
            {
                CreatedAt = Now.AddSeconds(130),
                SessionEvents =
                [
                    .. s4.SessionEvents,
                    new StatisticsAnalysisTool.Network.Tracking.TrackingSessionEvent(
                        5,
                        Now.AddSeconds(130),
                        StatisticsAnalysisTool.Network.Tracking.TrackingSessionEventKind.MapChanged)
                    {
                        Zone = new StatisticsAnalysisTool.Network.Tracking.TrackingZoneIdentity(
                            $"@RANDOMDUNGEON@{nextDungeon}", "4312")
                    }
                ],
                LatestSessionEventSequence = 5
            };
            adapter.Apply(s5, Now.AddSeconds(130));
            adapter.CloseTimer.IsVisible.Should().BeTrue();
            adapter.CloseTimer.IsRunning.Should().BeTrue();
            adapter.CloseTimer.IsDungeonClosed.Should().BeFalse();
            adapter.CloseTimer.EndsAt.Should().Be(Now.AddSeconds(220));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static DungeonSessionSnapshot Snapshot(
        params DungeonSessionRunSnapshot[] runs)
    {
        return new DungeonSessionSnapshot(
            runs,
            null,
            false,
            null,
            Now);
    }

    private static DungeonSessionRunSnapshot Run(
        int id,
        DateTimeOffset enteredAt,
        double fame)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(id).CopyTo(bytes, 0);
        return new DungeonSessionRunSnapshot(
            [new Guid(bytes)],
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            $"MAP_{id}",
            enteredAt,
            DungeonSessionRunStatus.Done,
            [
                new DungeonSessionInterval(
                    enteredAt,
                    enteredAt.AddMinutes(1))
            ],
            60,
            new DungeonSessionValues(fame, 0, 0, 0, 0),
            6,
            0,
            true,
            DungeonSessionFaction.Keeper,
            []);
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"asa-dungeon-feature-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
