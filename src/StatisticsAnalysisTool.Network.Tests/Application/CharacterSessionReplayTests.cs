using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CharacterSessionReplayTests
{
    [TestCase("negative")]
    [TestCase("missing_capture")]
    [TestCase("duplicate_dashboard")]
    [TestCase("duplicate_gathering")]
    [TestCase("multiple_active")]
    [TestCase("unknown_server")]
    [TestCase("null_sessions")]
    public void Restore_RejectsInvalidCheckpointBeforeReplacingLiveState(string invalid)
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice), Value(2, Alice)));
        var original = service.CreateCheckpoint();
        var session = original.DashboardSessions.Single();
        var checkpoint = invalid switch
        {
            "negative" => original with { LastSequence = -1 },
            "missing_capture" => original with { CaptureStartedAt = null },
            "duplicate_dashboard" => original with { DashboardSessions = [session, session] },
            "duplicate_gathering" => original with { GatheringSessions = [session, session] },
            "multiple_active" => original with { DashboardSessions = [session, session with { Id = Guid.NewGuid() }] },
            "unknown_server" => original with { DashboardSessions = [session with { Server = AlbionServerLocation.Unknown }] },
            _ => original with { DashboardSessions = null! }
        };
        ((Action) (() => service.Restore(checkpoint))).Should().Throw<ArgumentException>();
        service.CreateCheckpoint().Should().BeEquivalentTo(original);
    }

    [Test]
    public void Restore_KeepsConsumedCursorAndStickyFlagsAcrossSerialization()
    {
        var service = new CharacterSessionReplayService();
        var snapshot = Snapshot(Join(2, Alice), Value(3, Alice) with { Player = null! });
        service.Apply(snapshot);
        var checkpoint = System.Text.Json.JsonSerializer.Deserialize<CharacterSessionReplayCheckpoint>(
            System.Text.Json.JsonSerializer.Serialize(service.CreateCheckpoint()))!;
        var restored = new CharacterSessionReplayService(); restored.Restore(checkpoint);
        restored.Apply(snapshot).NewValues.Should().BeEmpty();
        restored.HasSequenceGap.Should().BeTrue(); restored.HasIncompleteIdentity.Should().BeTrue();
        restored.DashboardSessions.Should().BeEquivalentTo(service.DashboardSessions);
    }

    private static readonly DateTimeOffset Start = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly TrackingPlayerIdentity Alice = new("Alice", AlbionServerLocation.Europe)
    {
        CharacterGuid = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931"), ObjectId = 100
    };
    private static readonly TrackingPlayerIdentity Bob = new("Bob", AlbionServerLocation.Europe)
    {
        CharacterGuid = Guid.Parse("ddc57313-fd43-48b3-8801-e2d2dd326a39"), ObjectId = 200
    };

    [Test]
    public void Replay_CharacterSwitchesPreserveEventTimeOwnershipAndRepeatedJoin()
    {
        var service = new CharacterSessionReplayService();
        var snapshot = Snapshot(Join(1, Alice), Value(2, Alice), Join(3, Alice), Join(4, Bob), Value(5, Bob), Join(6, Alice));
        var result = service.Apply(snapshot);
        service.DashboardSessions.Select(x => x.CharacterName).Should().Equal("Alice", "Bob", "Alice");
        service.GatheringSessions.Select(x => x.CharacterName).Should().Equal("Alice", "Bob", "Alice");
        service.DashboardSessions[0].EndedAtUtc.Should().Be(Start.AddSeconds(4).UtcDateTime);
        result.NewValues.Select(x => x.DashboardSessionId).Should().Equal(
            service.DashboardSessions[0].Id, service.DashboardSessions[1].Id);
        service.Apply(snapshot).NewValues.Should().BeEmpty();
        service.DashboardSessions.Should().HaveCount(3);
        service.HasSequenceGap.Should().BeFalse();
        service.HasIncompleteIdentity.Should().BeFalse();
    }

    [Test]
    public void Replay_ServerScopeSwitchAlsoStartsANewGatheringSession()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice), Join(2, Alice with { Server = AlbionServerLocation.Asia })));
        service.DashboardSessions.Should().HaveCount(2);
        service.GatheringSessions.Should().HaveCount(2);
        service.ActiveGathering!.Server.Should().Be(AlbionServerLocation.Asia);
    }

    [Test]
    public void Replay_GuidAndObjectChangesDoNotChangeTheWindowsIdentityKey()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice)));
        var id = service.ActiveDashboard!.Id;
        var next = Alice with { CharacterGuid = Guid.NewGuid(), ObjectId = 300 };
        service.Apply(Snapshot(Join(1, Alice), Join(2, next), Value(3, next)))
            .NewValues.Should().ContainSingle().Which.DashboardSessionId.Should().Be(id);
        service.GatheringSessions.Should().ContainSingle();
    }

    [Test]
    public void Replay_MatchesTheSharedDirectWindowsLifecycleAcrossLoginsAndReset()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice), Value(2, Alice), Join(3, Bob), Value(4, Bob)));
        var first = CharacterSessionLifecycle.StartDashboard(null, "Alice", Alice.Server, Start.AddSeconds(1).UtcDateTime).Current;
        var second = CharacterSessionLifecycle.StartDashboard(first, "Bob", Bob.Server, Start.AddSeconds(3).UtcDateTime);
        service.DashboardSessions[0].Should().BeEquivalentTo(second.Previous!, x => x.Excluding(s => s.Id));
        service.ActiveDashboard.Should().BeEquivalentTo(second.Current!, x => x.Excluding(s => s.Id));
        var resetAt = Start.AddMinutes(1).UtcDateTime;
        service.ResetDashboard(resetAt);
        var reset = CharacterSessionLifecycle.StartDashboard(null, second.Current!.CharacterName, second.Current.Server, resetAt);
        service.ActiveDashboard.Should().BeEquivalentTo(reset.Current!, x => x.Excluding(s => s.Id));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Replay_MapResetUsesPreJoinActiveFlagAndLeavesGatheringIndependent(bool switchCharacter)
    {
        var service = new CharacterSessionReplayService { ResetDashboardOnJoin = true };
        var first = service.Apply(Snapshot(Join(1, Alice), Value(2, Alice)));
        first.DiscardedDashboardSessionIds.Should().BeEmpty();
        var originalDashboard = service.ActiveDashboard!;
        var originalGathering = service.ActiveGathering!;
        var player = switchCharacter ? Bob : Alice;
        var result = service.Apply(Snapshot(Join(1, Alice), Value(2, Alice), Join(3, player), Value(4, player)));
        result.DiscardedDashboardSessionIds.Should().ContainSingle();
        service.ActiveDashboard!.Id.Should().NotBe(originalDashboard.Id);
        result.NewValues.Should().ContainSingle().Which.DashboardSessionId.Should().Be(service.ActiveDashboard.Id);
        service.DashboardSessions.Any(x => x.Id == originalDashboard.Id).Should().Be(switchCharacter);
        service.GatheringSessions.Any(x => x.Id == originalGathering.Id).Should().BeTrue();
        service.ActiveGathering!.Id.Should().Be(switchCharacter ? service.GatheringSessions[1].Id : originalGathering.Id);
    }

    [Test]
    public void Replay_MapResetRemovesEarlierValuesFromTheSameReplayBatch()
    {
        var service = new CharacterSessionReplayService { ResetDashboardOnJoin = true };
        var result = service.Apply(Snapshot(Join(1, Alice), Value(2, Alice), Join(3, Alice), Value(4, Alice)));
        service.DashboardSessions.Should().ContainSingle();
        result.NewValues.Should().ContainSingle().Which.Event.Sequence.Should().Be(4);
    }

    [Test]
    public void Replay_ManualResetsKeepTheConsumedSequenceBaseline()
    {
        var service = new CharacterSessionReplayService();
        var snapshot = Snapshot(Join(1, Bob), Value(2, Bob), Join(3, Alice), Value(4, Alice));
        service.Apply(snapshot);
        var oldDashboard = service.ActiveDashboard!.Id;
        var oldGathering = service.ActiveGathering!.Id;
        service.ResetDashboard(Start.AddMinutes(1).UtcDateTime).Should().BeTrue();
        service.ActiveGathering.Id.Should().Be(oldGathering);
        service.ResetGathering(Start.AddMinutes(1).UtcDateTime).Should().BeTrue();
        service.DashboardSessions.Should().HaveCount(2).And.NotContain(x => x.Id == oldDashboard);
        service.GatheringSessions.Should().HaveCount(2).And.NotContain(x => x.Id == oldGathering);
        service.Apply(snapshot).NewValues.Should().BeEmpty();
        var result = service.Apply(Snapshot(Join(1, Bob), Value(2, Bob), Join(3, Alice), Value(4, Alice), Value(5, Alice)));
        result.NewValues.Should().ContainSingle().Which.DashboardSessionId.Should().Be(service.ActiveDashboard!.Id);
    }

    [Test]
    public void Replay_ConfirmedEndAllowsSameNameLoginAndRejectsActiveDeletion()
    {
        var service = new CharacterSessionReplayService();
        service.ResetDashboard(Start.UtcDateTime).Should().BeFalse();
        service.ResetGathering(Start.UtcDateTime).Should().BeFalse();
        var snapshot = Snapshot(Join(1, Alice));
        service.Apply(snapshot);
        var dashboard = service.ActiveDashboard!.Id;
        var gathering = service.ActiveGathering!.Id;
        service.DeleteDashboard(dashboard).Should().BeFalse();
        service.DeleteGathering(gathering).Should().BeFalse();
        service.EndSessions(Start.AddSeconds(-1).UtcDateTime);
        service.DashboardSessions[0].EndedAtUtc.Should().Be(service.DashboardSessions[0].StartedAtUtc);
        service.Apply(snapshot);
        service.ActiveDashboard.Should().BeNull();
        service.Apply(Snapshot(Join(1, Alice), Join(2, Alice)));
        service.ActiveDashboard!.Id.Should().NotBe(dashboard);
        service.DeleteDashboard(dashboard).Should().BeTrue();
        service.DeleteGathering(gathering).Should().BeTrue();
        service.DeleteDashboard(Guid.Empty).Should().BeFalse();
        service.DeleteDashboard(dashboard).Should().BeFalse();
    }

    [Test]
    public void Replay_HelperRestartDoesNotInventALogoutAndRebasesTheCursor()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice), Value(2, Alice)));
        var id = service.ActiveDashboard!.Id;
        var next = Snapshot(Join(1, Alice), Value(2, Alice)) with { CaptureStartedAt = Start.AddMinutes(1) };
        service.Apply(next).NewValues.Should().ContainSingle().Which.DashboardSessionId.Should().Be(id);
        service.DashboardSessions.Should().ContainSingle();
        service.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Replay_OlderCaptureCannotReplaceTheNewHelperIdentity()
    {
        var service = new CharacterSessionReplayService();
        var old = Snapshot(Join(1, Alice), Value(2, Alice));
        service.Apply(old);
        var next = Snapshot(Join(1, Bob), Value(2, Bob)) with { CaptureStartedAt = Start.AddMinutes(1) };
        service.Apply(next);
        var id = service.ActiveDashboard!.Id;
        service.Apply(old).NewValues.Should().BeEmpty();
        service.ActiveDashboard.Id.Should().Be(id);
        service.DashboardSessions.Should().HaveCount(2);
    }

    [Test]
    public void Replay_HelperRestartCannotClearAnEarlierIncompleteSession()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(2, Alice), Value(3, Alice) with { Player = null! }));
        service.HasSequenceGap.Should().BeTrue();
        service.HasIncompleteIdentity.Should().BeTrue();
        service.Apply(Snapshot(Join(1, Alice), Value(2, Alice)) with { CaptureStartedAt = Start.AddMinutes(1) });
        service.HasSequenceGap.Should().BeTrue();
        service.HasIncompleteIdentity.Should().BeTrue();
        service.DashboardSessions.Should().ContainSingle();
    }

    [Test]
    public void Replay_MissingCaptureOrSequenceMetadataDoesNotInventASession()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice)) with { CaptureStartedAt = null }).NewValues.Should().BeEmpty();
        service.Apply(Snapshot(Join(1, Alice)) with { LatestSessionEventSequence = null }).NewValues.Should().BeEmpty();
        service.HasIncompleteIdentity.Should().BeTrue();
        service.DashboardSessions.Should().BeEmpty();
    }

    [Test]
    public void Replay_GapsAndMissingLoginAreExplicitAndNeverSeedFromCumulativeTotals()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Value(5, Alice))).NewValues.Should().BeEmpty();
        service.HasSequenceGap.Should().BeTrue();
        service.HasIncompleteIdentity.Should().BeTrue();
        service.DashboardSessions.Should().BeEmpty();
        var next = Snapshot(Join(6, Alice), Value(8, Alice)) with { LatestSessionEventSequence = 10 };
        service.Apply(next).NewValues.Should().ContainSingle();
        service.HasSequenceGap.Should().BeTrue();
        service.Apply(next).NewValues.Should().BeEmpty();
    }

    [Test]
    public void Replay_OldOrMismatchedIdentityCannotBorrowCurrentPlayer()
    {
        var service = new CharacterSessionReplayService();
        var result = service.Apply(Snapshot(Join(1, Alice), Value(2, Bob), Value(3, Alice) with { Player = null! }));
        result.NewValues.Should().BeEmpty();
        service.HasIncompleteIdentity.Should().BeTrue();
        service.HasSequenceGap.Should().BeFalse();
        var unknown = Alice with { Server = AlbionServerLocation.Unknown };
        service.Apply(Snapshot(Join(4, unknown)));
        service.ActiveDashboard!.CharacterName.Should().Be("Alice");
    }

    [Test]
    public void Replay_DuplicateAndOlderSnapshotsDoNotRepeatValuesOrRollBackIdentity()
    {
        var service = new CharacterSessionReplayService();
        service.Apply(Snapshot(Join(1, Alice), Value(2, Alice), Value(2, Alice))).NewValues.Should().ContainSingle();
        service.Apply(Snapshot(Join(1, Alice), Value(2, Alice), Join(3, Bob)));
        service.Apply(Snapshot(Join(1, Alice))).NewValues.Should().BeEmpty();
        service.ActiveDashboard!.CharacterName.Should().Be("Bob");
        service.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void CaptureAndIpc_FreezeNamesServersAndGuidsForEachJoinAndValue()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        AddJoin(accumulator, Alice, 1);
        AddFame(accumulator, 2);
        accumulator.SetCurrentServer(AlbionServerLocation.Asia);
        AddJoin(accumulator, Bob with { Server = AlbionServerLocation.Asia }, 3);
        AddFame(accumulator, 4);
        var snapshot = accumulator.CreateSnapshot(Start.AddSeconds(5)) with { CaptureStartedAt = Start };
        snapshot.SessionEvents.Select(x => x.Player!.CharacterName).Should().Equal("Alice", "Alice", "Bob", "Bob");
        snapshot.SessionEvents.Select(x => x.Player!.Server).Should().Equal(
            AlbionServerLocation.Europe, AlbionServerLocation.Europe, AlbionServerLocation.Asia, AlbionServerLocation.Asia);
        snapshot.SessionEvents[0].Player.Should().Be(Alice);
        snapshot.LatestZoneTransition.Player.Should().Be(snapshot.SessionEvents[2].Player);
        var json = CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot, "session"));
        var restored = CaptureIpcProtocol.Deserialize(json).Update!.Snapshot!;
        restored.Should().BeEquivalentTo(snapshot);
        var direct = new CharacterSessionReplayService();
        var ipc = new CharacterSessionReplayService();
        direct.Apply(snapshot).NewValues.Select(x => x.Event.Value).Should().Equal(ipc.Apply(restored).NewValues.Select(x => x.Event.Value));
        direct.DashboardSessions.Select(x => (x.CharacterName, x.Server, x.StartedAtUtc, x.EndedAtUtc))
            .Should().Equal(ipc.DashboardSessions.Select(x => (x.CharacterName, x.Server, x.StartedAtUtc, x.EndedAtUtc)));
    }

    [Test]
    public void Capture_RetainedTransitionKeepsLoginAfterTheEventWindowExpires()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        AddJoin(accumulator, Alice, 1);
        var snapshot = accumulator.CreateSnapshot(Start.AddHours(2));
        snapshot.SessionEvents.Should().BeEmpty();
        snapshot.LatestZoneTransition.Player.Should().Be(Alice);
    }

    [Test]
    public void Ipc_OmittedIdentityRemainsCompatibleAndReplayReportsIncompleteData()
    {
        var snapshot = Snapshot(Join(1, Alice), Value(2, Alice));
        var root = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot, "legacy")))!.AsObject();
        foreach (var item in root["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray())
        {
            item!.AsObject().Remove("Player");
        }

        var restored = CaptureIpcProtocol.Deserialize(root.ToJsonString());
        restored.ProtocolVersion.Should().Be(2);
        restored.Update!.Snapshot!.SessionEvents.Should().OnlyContain(x => x.Player == null);
        var service = new CharacterSessionReplayService();
        service.Apply(restored.Update.Snapshot).NewValues.Should().BeEmpty();
        service.HasIncompleteIdentity.Should().BeTrue();
        service.DashboardSessions.Should().BeEmpty();
    }

    private static TrackingSessionEvent Join(long sequence, TrackingPlayerIdentity player)
        => new(sequence, Start.AddSeconds(sequence), TrackingSessionEventKind.MapChanged)
        {
            Player = player, CharacterGuid = player.CharacterGuid, Server = player.Server,
            Zone = new("1001", "1001")
        };

    private static TrackingSessionEvent Value(long sequence, TrackingPlayerIdentity player)
        => new(sequence, Start.AddSeconds(sequence), TrackingSessionEventKind.ValueGained, TrackingSessionValueKind.Fame, 10)
        { Player = player, CharacterGuid = player.CharacterGuid, Server = player.Server };

    private static TrackingPacketSnapshot Snapshot(params TrackingSessionEvent[] events)
        => new(Start.AddMinutes(1), 0, 0, 0, [], [], [], [], [])
        {
            CaptureStartedAt = Start, CurrentPlayer = Bob,
            SessionEvents = events, LatestSessionEventSequence = events.Max(x => x.Sequence),
            Session = new(999, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
        };

    private static void AddJoin(TrackingPacketAccumulator accumulator, TrackingPlayerIdentity player, int second)
        => accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new()
        {
            [0] = player.ObjectId!.Value, [1] = player.CharacterGuid!.Value.ToByteArray(),
            [2] = player.CharacterName, [8] = "1001"
        }), Start.AddSeconds(second));

    private static void AddFame(TrackingPacketAccumulator accumulator, int second)
        => accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new() { [2] = 100_000L }), Start.AddSeconds(second));
}
