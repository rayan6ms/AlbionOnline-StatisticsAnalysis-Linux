using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringSessionReplayTests
{
    private static GatheringSessionReplayService Service() => new(AlbionServerLocation.Europe);

    [Test]
    public void Replay_PreservesSessionOwnershipAcrossCharacterSwitchAndRepetition()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        fixture.Join("Bob", objectId: 200); fixture.Harvest(); fixture.Join(); fixture.Harvest();
        var service = Service(); var result = service.Apply(fixture.Snapshot());
        service.Sessions.Select(x => x.CharacterName).Should().Equal("Alice", "Bob", "Alice");
        result.Select(x => x.SessionId).Should().Equal(service.Sessions.Select(x => x.Id));
        result.Select(x => x.CharacterName).Should().Equal("Alice", "Bob", "Alice");
        service.Apply(fixture.Snapshot()).Should().BeEmpty();
        service.HasSequenceGap.Should().BeFalse(); service.HasIncompleteIdentity.Should().BeFalse();
    }

    [Test]
    public void Replay_DelayedFishUsesCompletionBoundaryAndZoneWhileKeepingCastTime()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        var cast = fixture.Cast(); fixture.Join(map: "2002"); fixture.Harvest(); fixture.CompleteFish();
        var service = Service(); var result = service.Apply(fixture.Snapshot());
        service.Sessions.Should().ContainSingle(); result.Should().HaveCount(3);
        result.Select(x => x.ResourceBoundarySequence).Should().Equal(1, 2, 2);
        var fish = result.Last(); fish.Event.GatheredAt.Should().Be(cast);
        fish.Event.CompletedAt.Should().BeAfter(cast);
        fish.Event.SessionZone.MapIndex.Should().Be("2002");
        fish.SessionId.Should().Be(service.ActiveSession!.Id);
        fish.Event.FishingStartedCaptureSequence.Should().BeLessThan(fish.Event.CaptureSequence!.Value);
    }

    [TestCase("character")]
    [TestCase("server")]
    [TestCase("logout")]
    public void Replay_CastFromReplacedOrEndedLoginCannotMoveIntoTheNextSession(string boundary)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Cast();
        switch (boundary)
        {
            case "character": fixture.Join("Bob", objectId: 200); break;
            case "server": fixture.Join(server: AlbionServerLocation.Asia); break;
            case "logout": var start = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(8)); fixture.Join(); break;
        }
        fixture.CompleteFish();
        fixture.Snapshot().GatheringEvents.Should().ContainSingle(); // legacy evidence stays intact
        var service = Service(); service.Apply(fixture.Snapshot()).Should().BeEmpty();
        if (boundary == "server") service.ActiveSession.Should().BeNull();
        else service.ActiveSession.Should().NotBeNull();
        service.HasSequenceGap.Should().BeFalse();
    }

    [Test]
    public void Replay_PostLogoutHarvestAndFishAreDiscardedAndSameNameReloginStartsFresh()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); fixture.Cast();
        var logout = fixture.LogoutStart(); fixture.Accumulator.AdvanceCharacterLifecycle(logout.AddSeconds(8));
        fixture.Harvest(); fixture.CompleteFish(); fixture.Join(); fixture.Harvest();
        var service = Service(); var result = service.Apply(fixture.Snapshot());
        result.Should().HaveCount(2); service.Sessions.Should().HaveCount(2);
        result.Select(x => x.SessionId).Should().Equal(service.Sessions.Select(x => x.Id));
        service.Sessions[0].EndedAtUtc.Should().Be(logout.AddSeconds(8).UtcDateTime);
        service.HasIncompleteIdentity.Should().BeFalse();
    }

    [Test]
    public void Replay_ManualResetKeepsCursorAndRejectsCastAlreadyPendingAtReset()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); fixture.Cast();
        var service = Service(); service.Apply(fixture.Snapshot()); var old = service.ActiveSession!.Id;
        service.Reset(Start.AddMinutes(1).UtcDateTime).Should().BeTrue();
        fixture.CompleteFish(); fixture.Harvest();
        var after = service.Apply(fixture.Snapshot());
        after.Should().ContainSingle().Which.Event.HasBeenFished.Should().BeFalse();
        after.Single().SessionId.Should().Be(service.ActiveSession!.Id);
        service.Sessions.Should().NotContain(x => x.Id == old);
        fixture.Cast(); fixture.CompleteFish();
        service.Apply(fixture.Snapshot()).Should().ContainSingle().Which.Event.HasBeenFished.Should().BeTrue();
    }

    [TestCase("Alice", 2)]
    [TestCase("Bob", 0)]
    public void Replay_ResourceCloseBoundaryHonorsTheWindowsMainCharacterGate(string tracked, long expectedBoundary)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest(); fixture.Join(map: "2002"); fixture.Harvest();
        var service = Service(); var result = service.Apply(fixture.Snapshot(), tracked,
            _ => CharacterTrackingRules.IsAllowedByMainCharacter("Alice", tracked));
        result.Should().HaveCount(2); service.Sessions.Should().ContainSingle();
        result.Last().ResourceBoundarySequence.Should().Be(expectedBoundary);
    }

    [Test]
    public void Replay_CheckpointRoundTripPreservesResetBaselineAndDeletedHistory()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join("Bob"); fixture.Harvest(); fixture.Join(); fixture.Harvest(); fixture.Cast();
        var service = Service(); service.Apply(fixture.Snapshot());
        var history = service.Sessions.First().Id;
        service.Delete(service.ActiveSession!.Id).Should().BeFalse(); service.Delete(history).Should().BeTrue();
        service.Reset(Start.AddMinutes(1).UtcDateTime);
        var checkpoint = JsonSerializer.Deserialize<GatheringSessionReplayCheckpoint>(JsonSerializer.Serialize(service.CreateCheckpoint()))!;
        var restarted = Service(); restarted.Restore(checkpoint);
        restarted.Apply(fixture.Snapshot()).Should().BeEmpty();
        restarted.Sessions.Should().ContainSingle().Which.Id.Should().Be(service.ActiveSession!.Id);
        fixture.CompleteFish(); restarted.Apply(fixture.Snapshot()).Should().BeEmpty();
    }

    [Test]
    public void Replay_HelperRestartKeepsSessionButRequiresFreshLoginEvidenceAndRejectsOlderCapture()
    {
        var first = new CharacterCaptureFixtures(); first.Join(); first.Harvest();
        var service = Service(); service.Apply(first.Snapshot()); var id = service.ActiveSession!.Id;
        var next = new CharacterCaptureFixtures { CaptureStartedAt = Start.AddMinutes(1) }; next.Join(); next.Harvest();
        service.Apply(next.Snapshot()).Should().ContainSingle().Which.SessionId.Should().Be(id);
        service.Apply(first.Snapshot()).Should().BeEmpty(); service.ActiveSession!.Id.Should().Be(id);
    }

    [Test]
    public void Replay_MissingOrderingAndRetainedWindowGapsRemainExplicit()
    {
        var fixture = new CharacterCaptureFixtures(1); fixture.Join("Bob"); fixture.Join(); fixture.Harvest();
        var service = Service(); service.Apply(fixture.Snapshot()).Should().ContainSingle(); service.HasSequenceGap.Should().BeTrue();
        var missing = fixture.Snapshot() with { GatheringEvents = [fixture.Snapshot().GatheringEvents[0] with { CaptureSequence = null }] };
        var incomplete = Service(); incomplete.Apply(missing).Should().BeEmpty(); incomplete.HasIncompleteIdentity.Should().BeTrue();
        var gap = fixture.Snapshot() with { GatheringEvents = [], LatestGatheringEventSequence = 5 };
        var lost = Service(); lost.Apply(gap).Should().BeEmpty(); lost.HasSequenceGap.Should().BeTrue();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Replay_MissingLoginCannotBorrowCurrentPlayerOrClosedSession(bool blankName)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(blankName ? " " : "Alice", blankName ? AlbionServerLocation.Europe : AlbionServerLocation.Unknown); fixture.Harvest();
        var service = Service(); service.Apply(fixture.Snapshot() with { CurrentPlayer = new("Alice", AlbionServerLocation.Europe) }).Should().BeEmpty();
        service.ActiveSession.Should().BeNull(); service.HasIncompleteIdentity.Should().BeTrue();
    }

    [TestCase("cursor")]
    [TestCase("scope")]
    [TestCase("login")]
    [TestCase("completion")]
    public void Restore_RejectsIncompatibleCheckpointBeforeReplacingOwnedState(string invalid)
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(); fixture.Harvest();
        var service = Service(); service.Apply(fixture.Snapshot()); var original = service.CreateCheckpoint();
        var candidate = invalid switch
        {
            "cursor" => original with { LastCaptureSequence = -1 },
            "scope" => original with { Sessions = [original.Sessions[0] with { Server = AlbionServerLocation.Asia }] },
            "completion" => original with { LastFishingCompletionSequence = -1 },
            _ => original with { ActiveLoginSequence = 999 }
        };
        ((Action) (() => service.Restore(candidate))).Should().Throw<ArgumentException>();
        service.CreateCheckpoint().Should().BeEquivalentTo(original);
    }
}
