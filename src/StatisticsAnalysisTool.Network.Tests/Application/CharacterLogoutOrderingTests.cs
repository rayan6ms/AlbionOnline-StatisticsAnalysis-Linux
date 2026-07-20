using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.LinuxProbe;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CharacterLogoutOrderingTests
{
    [TestCase(7.999, 0, false)]
    [TestCase(8, 0, true)]
    [TestCase(8, 3, true)]
    [TestCase(8, 3.001, false)]
    [TestCase(34.999, 34.999, false)]
    [TestCase(35, 35, true)]
    [TestCase(-1, 0, false)]
    [TestCase(8, -1, true)]
    public void SharedRules_MatchTheExactWindowsThresholds(double now, double lastServer, bool expected)
        => CharacterLogoutRules.IsConfirmed(Start.AddSeconds(now).UtcDateTime, Start.UtcDateTime,
            Start.AddSeconds(lastServer).UtcDateTime).Should().Be(expected);

    [TestCase("join")]
    [TestCase("cancel")]
    [TestCase("suspend")]
    public void Capture_JoinCancelAndCaptureSuspensionCancelPendingDetection(string cancellation)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); var start = fixture.LogoutStart();
        switch (cancellation)
        {
            case "join": fixture.Join(); break;
            case "cancel": fixture.LogoutCancel(); break;
            case "suspend": fixture.Accumulator.CancelCharacterLogoutDetection(); break;
        }
        fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(40));
        fixture.Snapshot().CharacterLifecycleEvents.Should().NotContain(x => x.Kind == TrackingCharacterLifecycleKind.LogoutConfirmed);
    }

    [Test]
    public void Capture_ServerTrafficDelaysConfirmationUntilSilenceOrMaximumAndEmitsOnce()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); var start = fixture.LogoutStart();
        fixture.Accumulator.ObserveServerPacket(start.AddSeconds(7));
        fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(8));
        fixture.Snapshot().LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.Joined);
        fixture.Accumulator.ObserveServerPacket(start.AddSeconds(6)); // late receipt cannot move silence backward
        fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(12));
        fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(60));
        var snapshot = fixture.Snapshot();
        snapshot.CharacterLifecycleEvents.Should().HaveCount(2);
        snapshot.LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.LogoutConfirmed);
        snapshot.LatestCharacterLifecycleEvent.ObservedAt.Should().Be(start.AddSeconds(12));
        snapshot.CurrentPlayer.CharacterName.Should().Be("Alice"); // preserved legacy field, authoritative new state is logged out
    }

    [Test]
    public void Capture_RepeatedLogoutStartRestartsTheMinimumAndReceiptClockIsIndependentOfPacketTime()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.LogoutStart(Start);
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.LogoutStart, []), Start.AddHours(-1), Start.AddSeconds(7));
        fixture.Accumulator.AdvanceCharacterLifecycle(Start.AddSeconds(14));
        fixture.Snapshot().CharacterLifecycleEvents.Should().ContainSingle();
        fixture.Accumulator.AdvanceCharacterLifecycle(Start.AddSeconds(15));
        fixture.Snapshot().LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.LogoutConfirmed);
    }

    [Test]
    public void ProbeClock_StoppedCaptureCannotConfirmLogoutAndActiveCaptureUsesServerReceiptTime()
    {
        var now = Start;
        var stats = new PacketStats(() => now);
        stats.Accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        stats.Accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new() { [0] = 100L, [2] = "Alice", [8] = "1001" }), now);
        stats.SetCaptureActive(true);
        stats.Accumulator.Add(new RequestPacket((short) OperationCodes.LogoutStart, []), now, now);
        now = Start.AddSeconds(7); stats.ObserveServer(AlbionServerLocation.Europe);
        now = Start.AddSeconds(8); stats.CreateSnapshot().LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.Joined);
        stats.SetCaptureActive(false);
        now = Start.AddSeconds(50); stats.CreateSnapshot().LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.Joined);
        stats.SetCaptureActive(true); stats.Accumulator.Add(new RequestPacket((short) OperationCodes.LogoutStart, []), now, now);
        now = Start.AddSeconds(58); stats.CreateSnapshot().LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.LogoutConfirmed);
    }

    [Test]
    public async Task ProbeClock_ConfirmsWithoutAnySnapshotPublisherOrConnectedDesktop()
    {
        var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = false;
        var stats = new PacketStats(() =>
        {
            if (running) tick.TrySetResult();
            return running ? Start.AddSeconds(8) : Start;
        });
        stats.Accumulator.Add(new RequestPacket((short) OperationCodes.LogoutStart, []), Start, Start);
        stats.SetCaptureActive(true);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        running = true;
        var clock = stats.RunCharacterLifecycleClockAsync(cancellation.Token, TimeSpan.FromMilliseconds(10));
        try { await tick.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        finally { await cancellation.CancelAsync(); await clock; }
        // Inspect the accumulator directly: CreateSnapshot on PacketStats would itself tick.
        stats.Accumulator.CreateSnapshot().LatestCharacterLifecycleEvent.Kind.Should().Be(TrackingCharacterLifecycleKind.LogoutConfirmed);
    }

    [Test]
    public void Replay_AdoptingOrderedEvidenceDoesNotRepeatAnAlreadyConsumedJoinReset()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var current = fixture.Snapshot();
        var legacy = current with { LatestCaptureSequence = null, CharacterLifecycleEvents = [],
            LatestCharacterLifecycleSequence = null, LatestCharacterLifecycleEvent = null };
        var replay = new CharacterSessionReplayService { ResetDashboardOnJoin = true };
        replay.Apply(legacy); var original = replay.ActiveDashboard!.Id;
        fixture.Value();
        var result = replay.Apply(fixture.Snapshot());
        result.DiscardedDashboardSessionIds.Should().BeEmpty();
        result.NewValues.Should().ContainSingle().Which.DashboardSessionId.Should().Be(original);
        replay.ActiveDashboard!.Id.Should().Be(original);
        replay.HasIncompleteIdentity.Should().BeTrue(); // legacy logout history cannot be certified
    }

    [Test]
    public void Replay_MissingLogoutBetweenKnownJoinsCannotAttributeIntermediateValues()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value(); fixture.Harvest();
        var replay = new CharacterSessionReplayService(); replay.Apply(fixture.Snapshot());
        var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe); gathering.Apply(fixture.Snapshot());
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        fixture.Value(); fixture.Harvest(); fixture.Join(); fixture.Value(); fixture.Harvest();
        var snapshot = fixture.Snapshot();
        var missing = snapshot with { CharacterLifecycleEvents = snapshot.CharacterLifecycleEvents
            .Where(x => x.Kind == TrackingCharacterLifecycleKind.Joined).ToArray() };
        var result = replay.Apply(missing);
        result.NewValues.Should().ContainSingle().Which.Event.Sequence.Should().Be(snapshot.LatestSessionEventSequence);
        replay.DashboardSessions.Should().HaveCount(2);
        replay.HasSequenceGap.Should().BeTrue(); replay.HasIncompleteIdentity.Should().BeTrue();
        gathering.Apply(missing).Should().ContainSingle(); gathering.Sessions.Should().HaveCount(2);
        gathering.HasSequenceGap.Should().BeTrue(); gathering.HasIncompleteIdentity.Should().BeTrue();
    }

    [Test]
    public void Replay_MissingFinalLifecycleCannotReuseOldLoginProofAfterCheckpointRestore()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var replay = new CharacterSessionReplayService(); replay.Apply(fixture.Snapshot());
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8)); fixture.Value();
        TrackingPacketSnapshot MissingMarker() => fixture.Snapshot() with { CharacterLifecycleEvents = [], LatestCharacterLifecycleEvent = null };
        replay.Apply(MissingMarker()).NewValues.Should().BeEmpty();
        var restored = new CharacterSessionReplayService(); restored.Restore(replay.CreateCheckpoint());
        fixture.Value(); restored.Apply(MissingMarker()).NewValues.Should().BeEmpty();
        restored.HasSequenceGap.Should().BeTrue(); restored.HasIncompleteIdentity.Should().BeTrue();
    }

    [Test]
    public void Replay_StaleSnapshotsDoNotChangeEitherConsumerCheckpointOrEvidenceFlags()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        var stale = fixture.Snapshot(); fixture.Join(); fixture.Value(); fixture.Harvest();
        var dashboard = new CharacterSessionReplayService(); dashboard.Apply(fixture.Snapshot());
        var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe); gathering.Apply(fixture.Snapshot());
        var beforeDashboard = dashboard.CreateCheckpoint(); var beforeGathering = gathering.CreateCheckpoint();
        dashboard.Apply(stale).NewValues.Should().BeEmpty(); gathering.Apply(stale).Should().BeEmpty();
        dashboard.CreateCheckpoint().Should().BeEquivalentTo(beforeDashboard);
        gathering.CreateCheckpoint().Should().BeEquivalentTo(beforeGathering);
    }

    [TestCase(0)]
    [TestCase(99)]
    public void Replay_InvalidLoginGenerationCannotEstablishOwnership(long generation)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Value();
        var snapshot = fixture.Snapshot();
        var marker = snapshot.LatestCharacterLifecycleEvent with { LoginSequence = generation };
        var replay = new CharacterSessionReplayService();
        replay.Apply(snapshot with { CharacterLifecycleEvents = [marker], LatestCharacterLifecycleEvent = marker }).NewValues.Should().BeEmpty();
        replay.ActiveDashboard.Should().BeNull(); replay.HasIncompleteIdentity.Should().BeTrue();
        CharacterSessionReplayService.IsValidCheckpoint(replay.CreateCheckpoint()).Should().BeTrue();
    }

    [TestCase("lifecycle")]
    [TestCase("capture")]
    [TestCase("generation")]
    [TestCase("kind")]
    public void Restore_InvalidLifecycleCheckpointDoesNotReplaceOwnedState(string field)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var replay = new CharacterSessionReplayService(); replay.Apply(fixture.Snapshot()); var original = replay.CreateCheckpoint();
        var invalid = field switch
        {
            "lifecycle" => original with { LastCharacterLifecycleSequence = -1 },
            "capture" => original with { LastCaptureSequence = 0 },
            "generation" => original with { LatestCharacterLifecycleEvent = original.LatestCharacterLifecycleEvent! with { LoginSequence = 99 } },
            _ => original with { LatestCharacterLifecycleEvent = original.LatestCharacterLifecycleEvent! with { Kind = (TrackingCharacterLifecycleKind) 99 } }
        };
        ((Action) (() => replay.Restore(invalid))).Should().Throw<ArgumentException>();
        replay.CreateCheckpoint().Should().BeEquivalentTo(original);
    }

    [Test]
    public void Replay_ForeignServerLogoutDoesNotEndTheScopedSessionAndItsCheckpointRemainsReadable()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var replay = new CharacterSessionReplayService(); replay.Apply(fixture.Snapshot(), AlbionServerLocation.Europe);
        var id = replay.ActiveDashboard!.Id;
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        var snapshot = fixture.Snapshot();
        var marker = snapshot.LatestCharacterLifecycleEvent with { Player = new("Alice", AlbionServerLocation.Asia) };
        replay.Apply(snapshot with { CharacterLifecycleEvents = [marker], LatestCharacterLifecycleEvent = marker }, AlbionServerLocation.Europe)
            .ConfirmedLogoutApplied.Should().BeFalse();
        replay.ActiveDashboard!.Id.Should().Be(id);
        var restored = new CharacterSessionReplayService(); restored.Restore(replay.CreateCheckpoint());
        restored.CreateCheckpoint().Should().BeEquivalentTo(replay.CreateCheckpoint());
    }

    [Test]
    public void Replay_LogoutAndSameNameReloginAreOrderedWithValuesEvenWhenTimestampsTie()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(at: Start); fixture.Value(Start);
        fixture.LogoutStart(Start); fixture.Accumulator.AdvanceCharacterLifecycle(Start.AddSeconds(8));
        fixture.Value(Start); fixture.Join(at: Start); fixture.Value(Start);
        var replay = new CharacterSessionReplayService();
        var result = replay.Apply(fixture.Snapshot(), AlbionServerLocation.Europe);
        result.NewValues.Should().HaveCount(2);
        replay.DashboardSessions.Should().HaveCount(2);
        replay.DashboardSessions[0].EndedAtUtc.Should().Be(Start.AddSeconds(8).UtcDateTime);
        result.NewValues.Select(x => x.DashboardSessionId).Should().Equal(replay.DashboardSessions.Select(x => x.Id));
        result.ConfirmedLogoutApplied.Should().BeTrue();
        replay.HasIncompleteIdentity.Should().BeFalse();
        replay.Apply(fixture.Snapshot()).NewValues.Should().BeEmpty();
    }

    [Test]
    public void Replay_RetainedLogoutIsAuthoritativeAfterSessionWindowExpiresAndMissingLifecycleIsExplicit()
    {
        var fixture = new CharacterCaptureFixtures(1); fixture.Join(); var start = fixture.LogoutStart();
        fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(8));
        var snapshot = fixture.Accumulator.CreateSnapshot(Start.AddHours(2)) with { CaptureStartedAt = Start };
        snapshot.SessionEvents.Should().BeEmpty();
        var replay = new CharacterSessionReplayService(); replay.Apply(snapshot);
        replay.ActiveDashboard.Should().BeNull(); replay.HasSequenceGap.Should().BeTrue();
        replay.CreateCheckpoint().LatestCharacterLifecycleEvent!.Kind.Should().Be(TrackingCharacterLifecycleKind.LogoutConfirmed);
    }

    [Test]
    public void Ipc_NewEvidenceRoundTripsAndOldV2OmissionsRemainReadableWithoutChangingVersion()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); fixture.Cast(); fixture.CompleteFish();
        var snapshot = fixture.Snapshot();
        var json = CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot));
        var restored = CaptureIpcProtocol.Deserialize(json);
        restored.ProtocolVersion.Should().Be(2); restored.Update!.Snapshot.Should().BeEquivalentTo(snapshot);
        var root = JsonNode.Parse(json)!;
        var old = root["Update"]!["Snapshot"]!.AsObject();
        foreach (var field in new[] { "LatestCaptureSequence", "CharacterLifecycleEvents", "LatestCharacterLifecycleSequence", "LatestCharacterLifecycleEvent" }) old.Remove(field);
        foreach (var evt in old["SessionEvents"]!.AsArray()) evt!.AsObject().Remove("CaptureSequence");
        foreach (var evt in old["GatheringEvents"]!.AsArray())
            foreach (var field in new[] { "CaptureSequence", "CharacterLifecycleSequence", "LoginSequence", "Player", "SessionZone", "CompletedAt", "FishingStartedCaptureSequence", "FishingStartedLoginSequence" }) evt!.AsObject().Remove(field);
        var legacy = CaptureIpcProtocol.Deserialize(root.ToJsonString()).Update!.Snapshot!;
        legacy.LatestCharacterLifecycleSequence.Should().BeNull();
        legacy.GatheringEvents.Should().HaveCount(2);
        var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe);
        gathering.Apply(legacy).Should().BeEmpty(); gathering.HasIncompleteIdentity.Should().BeTrue();
        new CharacterSessionReplayService().Apply(legacy).NewValues.Should().BeEmpty();
    }
}
