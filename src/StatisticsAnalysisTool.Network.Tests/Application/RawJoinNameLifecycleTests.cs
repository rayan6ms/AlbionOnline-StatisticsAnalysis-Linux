using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture, NonParallelizable]
public class RawJoinNameLifecycleTests
{
    private static TrackingPacketSnapshot Ipc(TrackingPacketSnapshot image) => CaptureIpcProtocol.Deserialize(
        CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, image))).Update!.Snapshot!;

    [TestCase("Alice")] [TestCase("alice")] [TestCase(" Alice ")] [TestCase("Alice ")]
    [TestCase("")] [TestCase(" \t")] [TestCase(null)]
    public void EncodedJoinNameMatchesFrozenDecoderAndNeverRetainsEarlierRawIdentity(string? name)
    {
        var oracle = new CharacterTrackingReference(); oracle.DecodeName(new() { [2] = name! });
        var f = new CharacterCaptureFixtures(encoded: true); f.Join("Previous"); f.Join(name!); var image = Ipc(f.Snapshot());
        image.LatestCharacterLifecycleEvent.RawJoinPlayer.CharacterName.Should().Be(oracle.Username);
        if (string.IsNullOrWhiteSpace(name))
        {
            image.CurrentPlayer.Should().BeNull(); image.LatestCharacterLifecycleEvent.Player.Should().BeNull();
            image.SessionEvents.Last().Player.Should().BeNull(); image.LatestZoneTransition.Player.Should().BeNull();
        }
        else
        {
            image.CurrentPlayer.CharacterName.Should().Be(name);
            image.SessionEvents.Last().Player.Should().Be(image.LatestCharacterLifecycleEvent.Player);
            image.LatestZoneTransition.Player.Should().Be(image.CurrentPlayer);
        }
        image.SessionEvents.First().Player.CharacterName.Should().Be("Previous");
    }

    [TestCase(true)] [TestCase(false)]
    public void MissingAndNumericJoinNamesMatchTheSourceToStringBlock(bool missing)
    {
        var parameters = new Dictionary<byte, object> { [0] = 100L, [8] = "1001" };
        if (!missing) parameters[2] = 42;
        var oracle = new CharacterTrackingReference(); oracle.DecodeName(parameters);
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(); f.Add(3, (short)OperationCodes.Join, parameters, f.Next());
        var image = Ipc(f.Snapshot()); image.LatestCharacterLifecycleEvent.RawJoinPlayer.CharacterName.Should().Be(oracle.Username);
        image.CurrentPlayer?.CharacterName.Should().Be(missing ? null : "42");
    }

    [Test]
    public void RawIdentitySurvivesTheOriginalSessionWindowAndOldV2OmitsOnlyTheNewProof()
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice ");
        var retained = f.Accumulator.CreateSnapshot(Start.AddHours(2)) with { CaptureStartedAt = Start };
        var image = Ipc(retained); image.SessionEvents.Should().BeEmpty();
        image.LatestZoneTransition.Player.CharacterName.Should().Be(" Alice ");
        image.LatestCharacterLifecycleEvent.RawJoinPlayer.CharacterName.Should().Be(" Alice ");
        var replay = new CharacterSessionReplayService(); replay.Apply(image);
        replay.ActiveDashboard!.CharacterName.Should().Be(" Alice ");
        var node = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, image)))!;
        var snapshot = node["Update"]!["Snapshot"]!;
        foreach (var row in snapshot["CharacterLifecycleEvents"]!.AsArray()) row!.AsObject().Remove("RawJoinPlayer");
        snapshot["LatestCharacterLifecycleEvent"]!.AsObject().Remove("RawJoinPlayer");
        var old = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!;
        old.LatestCharacterLifecycleEvent.RawJoinPlayer.Should().BeNull();
        var legacy = new CharacterSessionReplayService(); legacy.Apply(old);
        legacy.ActiveDashboard!.CharacterName.Should().Be(" Alice ");
        legacy.HasIncompleteIdentity.Should().BeFalse();
    }

    [Test]
    public void ChangedGuidAndObjectIdNeverReplaceAnExactRawNameSessionOrItsLoginGeneration()
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Value();
        var replay = new CharacterSessionReplayService(); replay.Apply(Ipc(f.Snapshot())); var id = replay.ActiveDashboard!.Id;
        var guid = Guid.NewGuid(); f.Add(3, (short)OperationCodes.Join, new()
        { [0] = 999L, [1] = guid.ToByteArray(), [2] = " Alice ", [8] = "1001" }, f.Next());
        f.Value(); var image = Ipc(f.Snapshot()); replay.Apply(image);
        image.CurrentPlayer.ObjectId.Should().Be(999); image.CurrentPlayer.CharacterGuid.Should().Be(guid);
        image.LatestCharacterLifecycleEvent.LoginSequence.Should().Be(1); replay.ActiveDashboard!.Id.Should().Be(id);
        image.SessionEvents.First().Player.ObjectId.Should().Be(100);
        replay.DashboardSessions.Should().ContainSingle();
    }

    [TestCase(null, "Alice")] [TestCase("", "Alice")] [TestCase("Alice", null)] [TestCase("Alice", "")]
    [TestCase("Alice", "Alice")] [TestCase("Alice", "alice")] [TestCase(" Alice ", "Alice")]
    [TestCase(" Alice ", " Alice ")] [TestCase("Alice", " ")] [TestCase(" ", " ")]
    public void MainCharacterAndJoinVisibilityRulesMatchBothUntouchedWpfBodies(string? local, string? configured)
    {
        var oracle = new CharacterTrackingReference(local!, configured!);
        CharacterTrackingRules.IsAllowedByMainCharacter(local!, configured!).Should().Be(oracle.IsTrackingAllowedByMainCharacter());
        CharacterTrackingRules.IsJoinCharacterTracked(local!, configured!).Should().Be(oracle.JoinTracked(local!));
    }

    [Test]
    public void EncodedRawCaseWhitespaceSwitchesMatchActualWpfDashboardModelAndFrozenEventOwnership()
    {
        var f = new CharacterCaptureFixtures(encoded: true);
        foreach (var name in new[] { " Alice ", "Alice", "alice", " Alice " }) { f.Join(name); f.Value(); f.Harvest(); }
        var image = Ipc(f.Snapshot()); var dashboard = new CharacterSessionReplayService(); var values = dashboard.Apply(image);
        var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe); var harvests = gathering.Apply(image);
        var oracle = new StatisticsAnalysisTool.Models.DashboardStatistics();
        foreach (var join in image.CharacterLifecycleEvents)
            oracle.StartSession(join.Player.CharacterName, StatisticsAnalysisTool.Enumerations.ServerLocation.Europe, join.ObservedAt.UtcDateTime);
        dashboard.DashboardSessions.Select(x => (x.CharacterName, x.StartedAtUtc, x.EndedAtUtc)).Should().Equal(
            oracle.Sessions.Select(x => (x.CharacterName, x.StartedAtUtc, x.EndedAtUtc)));
        values.NewValues.Select(x => x.Event.Player.CharacterName).Should().Equal(" Alice ", "Alice", "alice", " Alice ");
        harvests.Select(x => x.CharacterName).Should().Equal(values.NewValues.Select(x => x.Event.Player.CharacterName));
        image.CharacterLifecycleEvents.Select(x => x.LoginSequence).Distinct().Should().HaveCount(4);
        dashboard.HasIncompleteIdentity.Should().BeFalse(); gathering.HasIncompleteIdentity.Should().BeFalse();
    }

    [TestCase(null)] [TestCase("")] [TestCase(" \t")]
    public void KnownBlankJoinPreservesActiveSessionsAndPendingFishAcrossCheckpointRestore(string? name)
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Cast();
        var dashboard = new CharacterSessionReplayService(); dashboard.Apply(Ipc(f.Snapshot()));
        var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe); gathering.Apply(Ipc(f.Snapshot()));
        var dashboardId = dashboard.ActiveDashboard!.Id; var gatheringId = gathering.ActiveSession!.Id;
        f.Join(name!); var blank = Ipc(f.Snapshot()); dashboard.Apply(blank); gathering.Apply(blank);
        dashboard.ActiveDashboard.Id.Should().Be(dashboardId); gathering.ActiveSession.Id.Should().Be(gatheringId);
        blank.LatestCharacterLifecycleEvent.LoginSequence.Should().Be(1);
        dashboard.HasIncompleteIdentity.Should().BeFalse(); gathering.HasIncompleteIdentity.Should().BeFalse();
        var restoredDashboard = new CharacterSessionReplayService(); restoredDashboard.Restore(JsonSerializer.Deserialize<CharacterSessionReplayCheckpoint>(
            JsonSerializer.Serialize(dashboard.CreateCheckpoint()))!);
        var restoredGathering = new GatheringSessionReplayService(AlbionServerLocation.Europe); restoredGathering.Restore(JsonSerializer.Deserialize<GatheringSessionReplayCheckpoint>(
            JsonSerializer.Serialize(gathering.CreateCheckpoint()))!);
        f.Join(" Alice ", objectId: 101); f.CompleteFish(); var image = Ipc(f.Snapshot());
        restoredDashboard.Apply(image); var fish = restoredGathering.Apply(image);
        restoredDashboard.ActiveDashboard!.Id.Should().Be(dashboardId);
        fish.Should().ContainSingle().Which.SessionId.Should().Be(gatheringId);
        fish.Single().Event.HasBeenFished.Should().BeTrue(); fish.Single().CharacterName.Should().Be(" Alice ");
        image.LatestCharacterLifecycleEvent.LoginSequence.Should().Be(1);
    }

    [TestCase(null)] [TestCase("")] [TestCase(" \t")]
    public void KnownBlankJoinStillPerformsPreexistingDashboardMapResetWithoutReplacingGathering(string? name)
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Value();
        var replay = new CharacterSessionReplayService { ResetDashboardOnJoin = true }; replay.Apply(Ipc(f.Snapshot()));
        var dashboardId = replay.ActiveDashboard!.Id; var gatheringId = replay.ActiveGathering!.Id;
        f.Join(name!); var update = replay.Apply(Ipc(f.Snapshot()));
        update.DiscardedDashboardSessionIds.Should().Equal(dashboardId);
        replay.ActiveDashboard!.Id.Should().NotBe(dashboardId); replay.ActiveDashboard.CharacterName.Should().Be(" Alice ");
        replay.ActiveGathering!.Id.Should().Be(gatheringId); replay.HasIncompleteIdentity.Should().BeFalse();
    }

    [Test]
    public void EncodedBlankJoinCancelsPendingLogoutAndConfirmedLogoutStillEndsTheAcceptedSession()
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); var start = f.LogoutStart(); f.Join("");
        f.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(40));
        var dashboard = new CharacterSessionReplayService(); var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe);
        var image = Ipc(f.Snapshot()); image.CharacterLifecycleEvents.Should().HaveCount(2);
        dashboard.Apply(image); gathering.Apply(image); var prior = dashboard.ActiveDashboard!.Id;
        start = f.LogoutStart(); f.Accumulator.AdvanceCharacterLifecycle(start.AddSeconds(8)); image = Ipc(f.Snapshot());
        image.LatestCharacterLifecycleEvent.Player.CharacterName.Should().Be(" Alice ");
        dashboard.Apply(image).ConfirmedLogoutApplied.Should().BeTrue(); gathering.Apply(image);
        dashboard.ActiveDashboard.Should().BeNull(); gathering.ActiveSession.Should().BeNull();
        f.Join(" Alice "); image = Ipc(f.Snapshot()); dashboard.Apply(image); gathering.Apply(image);
        dashboard.ActiveDashboard!.Id.Should().NotBe(prior); image.LatestCharacterLifecycleEvent.LoginSequence.Should().Be(4);
        dashboard.HasIncompleteIdentity.Should().BeFalse(); gathering.HasIncompleteIdentity.Should().BeFalse();
    }

    [TestCase("case")] [TestCase("space")] [TestCase("reset")]
    public void EncodedFishCannotCrossRawNameChangeOrManualReset(string action)
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Cast();
        var replay = new GatheringSessionReplayService(AlbionServerLocation.Europe); replay.Apply(Ipc(f.Snapshot()));
        if (action == "reset") replay.Reset(Start.AddMinutes(1).UtcDateTime);
        else f.Join(action == "case" ? " alice " : "Alice");
        f.CompleteFish(); replay.Apply(Ipc(f.Snapshot())).Should().BeEmpty();
        replay.HasIncompleteIdentity.Should().BeFalse();
    }

    [TestCase(false)] [TestCase(true)]
    public void BlankOrRawNameProofMismatchCannotBorrowTheLatestSnapshotIdentity(bool oldMessage)
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Join(""); f.Value(); var image = Ipc(f.Snapshot());
        image = image with { CurrentPlayer = new("Latest impostor", AlbionServerLocation.Europe),
            CharacterLifecycleEvents = image.CharacterLifecycleEvents.Select(x => x.Sequence == 2
                ? x with { RawJoinPlayer = oldMessage ? null! : new("Contradiction", AlbionServerLocation.Europe) } : x).ToArray(),
            LatestCharacterLifecycleEvent = null! };
        var dashboard = new CharacterSessionReplayService(); dashboard.Apply(image).NewValues.Should().BeEmpty();
        dashboard.ActiveDashboard!.CharacterName.Should().Be(" Alice "); dashboard.HasIncompleteIdentity.Should().BeTrue();
        var gathering = new GatheringSessionReplayService(AlbionServerLocation.Europe); gathering.Apply(image);
        gathering.ActiveSession!.CharacterName.Should().Be(" Alice "); gathering.HasIncompleteIdentity.Should().BeTrue();
    }

    [TestCase(null, true)] [TestCase("Previous", false)] [TestCase(" Alice ", true)] [TestCase("Alice", false)]
    public void GatheringMapPolicyUsesTheActualPreInsertionLocalEntityInsteadOfIncomingRawName(string? sourceLocal, bool accepted)
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Harvest();
        var calls = 0; var oracle = new CharacterTrackingReference(sourceLocal!, " Alice ");
        var replay = new GatheringSessionReplayService(AlbionServerLocation.Europe);
        var rows = replay.Apply(Ipc(f.Snapshot()), " Alice ", _ => { calls++; return oracle.IsTrackingAllowedByMainCharacter(); });
        rows.Single().ResourceBoundarySequence.Should().Be(accepted ? 1 : 0); calls.Should().Be(1);
        replay.Apply(Ipc(f.Snapshot()), " Alice ", _ => throw new InvalidOperationException()).Should().BeEmpty();
        replay.HasIncompleteIdentity.Should().BeFalse();
        var missing = new GatheringSessionReplayService(AlbionServerLocation.Europe); missing.Apply(Ipc(f.Snapshot()), " Alice ").Should().BeEmpty();
        missing.HasIncompleteIdentity.Should().BeTrue(); missing.CreateCheckpoint().ResourceBoundarySequence.Should().Be(0);
    }

    [TestCase(true)] [TestCase(false)] [TestCase(null)]
    public async Task DashboardPolicyUsesEventTimeSourceProofAndMissingProofRemainsDurable(bool? allowed)
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Value(); f.Join("Bob"); f.Value();
        var image = Ipc(f.Snapshot()); using var dir = new DashboardStorageFixtures.DirectoryScope(); var calls = new List<string>();
        var host = new DashboardSessionHost(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe), _ => new(0, 0, 4),
            trackingAllowed: evt => { calls.Add(evt.Player.CharacterName); return evt.Player.CharacterName == " Alice " ? allowed : false; });
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(image, Start.AddMinutes(2).UtcDateTime, mainTrackingCharacterName: "different setting now");
        host.Current.Files.SelectMany(x => x.Entries).Count().Should().Be(allowed == true ? 1 : 0);
        host.Current.HasIncompleteContext.Should().Be(allowed is null); calls.Should().Equal(" Alice ", "Bob");
        await host.ApplyAsync(image, Start.AddMinutes(2).UtcDateTime); calls.Should().HaveCount(2); await host.SaveAsync();
        var restored = new DashboardSessionHost(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe), _ => new(0, 0, 4));
        await restored.LoadAsync(Start.AddMinutes(2).UtcDateTime); await restored.ApplyAsync(image, Start.AddMinutes(3).UtcDateTime);
        restored.Current.Files.SelectMany(x => x.Entries).Count().Should().Be(allowed == true ? 1 : 0);
        restored.Current.HasIncompleteContext.Should().Be(allowed is null);
    }

    [Test]
    public async Task EncodedIpcHostsPreserveRawNamesAcrossFailureRetrySaveRestartAndFreshCapture()
    {
        var f = new CharacterCaptureFixtures(encoded: true); f.Join(" Alice "); f.Value(); f.Harvest(); var image = Ipc(f.Snapshot());
        using var dashboardDir = new DashboardStorageFixtures.DirectoryScope(); using var gatheringDir = new DashboardStorageFixtures.DirectoryScope();
        var fail = true;
        var dashboard = new DashboardSessionHost(new DashboardSessionRecordStore(dashboardDir.Path, AlbionServerLocation.Europe), _ => new(0, 0, 4),
            trackingAllowed: _ => fail ? throw new InvalidOperationException("source phase") : true);
        var gathering = GatheringStorageFixtures.Host(GatheringStorageFixtures.Store(gatheringDir), mapTrackingAllowed:
            _ => fail ? throw new InvalidOperationException("source phase") : true);
        await dashboard.LoadAsync(Start.UtcDateTime); await gathering.LoadAsync(Start.UtcDateTime);
        Func<Task> dashboardAttempt = () => dashboard.ApplyAsync(image, Start.UtcDateTime);
        await dashboardAttempt.Should().ThrowAsync<InvalidOperationException>(); dashboard.Current.Files.Should().BeEmpty();
        Func<Task> attempt = () => gathering.ApplyAsync(image); await attempt.Should().ThrowAsync<InvalidOperationException>();
        gathering.Current.ActiveSession.Should().BeNull(); fail = false;
        await dashboard.ApplyAsync(image, Start.UtcDateTime); await gathering.ApplyAsync(image);
        await dashboard.SaveAsync(); var restoredDashboard = new DashboardSessionHost(new DashboardSessionRecordStore(dashboardDir.Path, AlbionServerLocation.Europe), _ => new(0, 0, 4));
        var restoredGathering = GatheringStorageFixtures.Host(GatheringStorageFixtures.Store(gatheringDir));
        await restoredDashboard.LoadAsync(Start.AddMinutes(1).UtcDateTime); await restoredGathering.LoadAsync(Start.AddMinutes(1).UtcDateTime);
        await restoredDashboard.ApplyAsync(image, Start.AddMinutes(1).UtcDateTime); await restoredGathering.ApplyAsync(image);
        restoredDashboard.Current.Files.Should().OnlyContain(x => x.Session.CharacterName == " Alice ");
        restoredDashboard.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle();
        restoredGathering.Current.Rows.Single().CharacterName.Should().Be(" Alice ");
        var fresh = new CharacterCaptureFixtures(encoded: true) { CaptureStartedAt = Start.AddMinutes(2) }; fresh.Join(" Alice "); fresh.Value(); fresh.Harvest();
        await restoredDashboard.ApplyAsync(Ipc(fresh.Snapshot()), Start.AddMinutes(3).UtcDateTime); await restoredGathering.ApplyAsync(Ipc(fresh.Snapshot()));
        restoredDashboard.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
        restoredGathering.Current.Rows.Should().HaveCount(2);
        restoredDashboard.Current.HasIncompleteIdentity.Should().BeFalse(); restoredGathering.Current.HasIncompleteIdentity.Should().BeFalse();
    }
}
