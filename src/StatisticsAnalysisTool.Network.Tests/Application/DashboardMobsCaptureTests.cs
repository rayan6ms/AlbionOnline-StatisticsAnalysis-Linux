using System.Globalization;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardMobsCaptureTests
{
    private static void Join(CharacterCaptureFixtures f, string name = "Alice", string map = "1001")
    {
        f.Accumulator.SetCurrentServer(AlbionServerLocation.Europe); var at = f.Next();
        f.Accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = map }), at, at);
        at = f.Next(); f.Accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new()
        { [0] = 100L, [1] = Guid.NewGuid().ToByteArray(), [2] = name, [8] = map, [65] = map }), at, at);
    }
    private static void Event(CharacterCaptureFixtures f, EventCodes code, Dictionary<byte, object> p)
    { var at = f.Next(); f.Accumulator.Add(new EventPacket((short)code, p), at, at.AddMinutes(1)); }
    private static void Mob(CharacterCaptureFixtures f, long id = -5) => Event(f, EventCodes.NewMob, new() { [0] = id, [1] = 16, [14] = 100d });
    private static void Damage(CharacterCaptureFixtures f, long id = -5) => Event(f, EventCodes.HealthUpdate, new() { [0] = id, [2] = -10d, [6] = 100L });
    private static TrackingDashboardMobsBatch Parse(EventCodes code, Dictionary<byte, object> p) => TrackingDashboardMobs.Parse(new((short)code, p));
    private static TrackingPacketSnapshot Ipc(TrackingPacketSnapshot snapshot) => CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
        new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot))).Update!.Snapshot!;
    private static DashboardSessionHost Host(DashboardStorageFixtures.DirectoryScope dir,
        Func<TrackingSessionEvent, IReadOnlyList<string>?>? proof = null, bool enabled = true,
        Func<TrackingSessionEvent, DashboardStatisticContext?>? context = null, Func<TrackingSessionEvent, bool?>? allowed = null)
    {
        var location = new DashboardLocationEvidenceProvider(new DashboardWorldCatalog(
            [new("1001", "Forest", "OPENWORLD_BLACK"), new("2002", "Town", "OPENWORLD_SAFEAREA")]), CultureInfo.InvariantCulture, x => x);
        return new(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe),
            context ?? new DashboardEntryContextResolver(location.Resolve).Resolve, mobs: enabled ? new(proof ?? (_ => [])) : null,
            trackingAllowed: allowed);
    }

    [TestCase(EventCodes.HealthUpdate)] [TestCase(EventCodes.HealthUpdates)]
    public void RawHealthEvidencePreservesSignedIdsNegativeChangesAndNewHealthPresence(EventCodes code)
    {
        var p = code == EventCodes.HealthUpdate
            ? new Dictionary<byte, object> { [0] = -5L, [2] = -10.5f, [3] = null!, [6] = (ushort)100 }
            : new Dictionary<byte, object> { [0] = -5L, [2] = new double[] { -10.5, 2, -3 }, [3] = new object[] { 20d, null!, null! },
                [6] = new long[] { 100, 101, 200 } };
        var raw = Parse(code, p); raw.HasIncompleteEvidence.Should().BeFalse(); raw.EventCode.Should().Be((int)code);
        raw.Observations[0].Should().Be(new TrackingDashboardMobObservation(-5, 100, -10.5, true));
        if (code == EventCodes.HealthUpdates) raw.Observations[1].Should().Be(new TrackingDashboardMobObservation(-5, 200, -3, false));
    }
    [TestCase(0L)] [TestCase(-5L)] [TestCase(long.MaxValue)]
    public void DiscoveryPreservesAnyConvertibleIdAndUsesGuardedIndexAndDefaultNumbers(long id)
    {
        Parse(EventCodes.NewMob, new() { [0] = id, [1] = long.MaxValue, [14] = "100" }).Observations.Single()
            .Should().Be(new TrackingDashboardMobObservation(id));
        Parse(EventCodes.NewMob, new() { [0] = id, [1] = 17L, [14] = 123.5f }).Observations.Single()
            .Should().Be(new TrackingDashboardMobObservation(id, MobIndex: 17, HitPointsMax: 123.5));
        Parse(EventCodes.NewMob, new() { [0] = "5" }).Should().BeNull(); Parse(EventCodes.NewMob, []).Should().BeNull();
    }
    [Test]
    public void SparseHealthArraysFollowWindowsConvertedCountRatherThanHighestIndex()
    {
        Parse(EventCodes.HealthUpdates, new() { [2] = new object[] { null!, null!, -10d }, [6] = new object[] { null!, null!, 100L } }).Should().BeNull();
        var raw = Parse(EventCodes.HealthUpdates, new() { [2] = new object[] { -1d, null!, -3d }, [6] = new long[] { 100, 101, 102 } });
        raw.Observations.Select(x => (x.ObjectId, x.CauserId, x.HealthChange, x.HasNewHealthValue)).Should().Equal((0, 100, -1, false), (0, 102, -3, false));
    }
    [TestCase(EventCodes.HealthUpdate)] [TestCase(EventCodes.HealthUpdates)]
    public void DefaultsAndNonNegativeUpdatesProduceNoMobEvidence(EventCodes code)
    {
        Parse(code, []).Should().BeNull(); Parse(code, new() { [2] = "-1" }).Should().BeNull();
        Parse(code, new() { [2] = code == EventCodes.HealthUpdate ? 5d : new double[] { 0, 5 } }).Should().BeNull();
        Parse(EventCodes.UpdateFame, new() { [2] = -1d }).Should().BeNull();
    }
    [TestCase(EventCodes.NewMob)] [TestCase(EventCodes.HealthUpdate)] [TestCase(EventCodes.HealthUpdates)]
    public void NonfiniteHealthIsExplicitIncompleteEvidence(EventCodes code)
    {
        var p = new Dictionary<byte, object> { [0] = 5L };
        p[code == EventCodes.NewMob ? (byte)14 : (byte)2] = code == EventCodes.HealthUpdates ? new double[] { double.NaN } : double.PositiveInfinity;
        var raw = Parse(code, p); raw.HasIncompleteEvidence.Should().BeTrue(); raw.Observations.Should().BeEmpty();
    }
    [Test]
    public void MalformedAndOversizedArraysCannotSilentlyConfirmKills()
    {
        Parse(EventCodes.HealthUpdate, new() { [0] = "5", [2] = -1d }).HasIncompleteEvidence.Should().BeTrue();
        Parse(EventCodes.HealthUpdate, new() { [2] = -1d, [6] = "100" }).HasIncompleteEvidence.Should().BeTrue();
        Parse(EventCodes.HealthUpdates, new() { [2] = new double[2, 2] }).HasIncompleteEvidence.Should().BeTrue();
        Parse(EventCodes.HealthUpdates, new() { [2] = new double[TrackingDashboardMobs.MaximumObservations + 1] }).HasIncompleteEvidence.Should().BeTrue();
        Parse(EventCodes.HealthUpdates, new() { [2] = new[] { -1d }, [6] = new object[] { "100" } }).HasIncompleteEvidence.Should().BeTrue();
    }

    [Test]
    public async Task CaptureFreezesIdentityLocationReceiptAndPriorCombatDungeonPrefixesThenPersistsOnce()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Mob(f, 5); Damage(f, 5); Join(f, "Later", "2002");
        var snapshot = Ipc(f.Snapshot()); var raw = snapshot.SessionEvents.Where(x => x.DashboardMobs is not null).ToArray();
        raw.Should().HaveCount(2); raw.Should().OnlyContain(x => x.Player.CharacterName == "Alice" && x.Zone.MapIndex == "1001");
        // The preserved Combat stream emits no NewMob lifecycle row; its prefix is ordering, not cache proof.
        raw[0].DashboardMobs.BeforeCombatLifecycleEventSequence.Should().Be(1); raw[1].DashboardMobs.BeforeCombatLifecycleEventSequence.Should().Be(1);
        raw[0].AfterDungeonEventSequence.Should().BeLessThan(raw[1].AfterDungeonEventSequence!.Value);
        var frozen = new List<string> { " A " }; var calls = 0;
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, evt =>
        { calls++; return evt.DashboardMobs.EventCode == (int)EventCodes.NewMob ? [] : frozen; });
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        frozen.Add("later"); await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime); calls.Should().Be(2); await host.SaveAsync();
        var entry = host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Subject;
        (entry.MobUniqueName, entry.ValueType, entry.Value, entry.MapType, entry.CityFaction).Should().Be((" A ", 20, 1, 0, 0));
        entry.OccurredAtUtc.Should().Be(raw[1].ReceivedAtUtc!.Value.UtcDateTime); host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = Host(dir); await restarted.LoadAsync(Start.AddMinutes(5).UtcDateTime); await restarted.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo([entry]);
    }

    [TestCase(false, false)] [TestCase(true, false)] [TestCase(true, true)]
    public async Task MissingProofIsDurablyIncompleteWhileProvenEmptyNeedsNoAreaContext(bool enabled, bool complete)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Damage(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, _ => complete ? [] : null, enabled, _ => null);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime); await host.SaveAsync();
        host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().Be(!complete);
        var restarted = Host(dir); await restarted.LoadAsync(Start.AddMinutes(5).UtcDateTime); restarted.Current.HasIncompleteContext.Should().Be(!complete);
    }

    [Test]
    public async Task MultiKillBatchIsAtomicOnProofFailureRetryAndResetSuppressesOldReplay()
    {
        var f = new CharacterCaptureFixtures(); Join(f);
        Event(f, EventCodes.HealthUpdates, new() { [0] = 5L, [2] = new double[] { -1, -2 }, [6] = new long[] { 100, 100 } });
        var fail = true; using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, _ =>
        { if (fail) throw new InvalidOperationException("fixture"); return ["A", "B"]; });
        await host.LoadAsync(Start.UtcDateTime); Func<Task> apply = async () => await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Should().BeEmpty(); fail = false; await apply();
        host.Current.Files.Single().Entries.Select(x => x.MobUniqueName).Should().Equal("A", "B");
        await host.ResetAsync(Start.AddMinutes(5).UtcDateTime); await apply(); host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty();
    }

    [Test]
    public async Task FixturePendingProofRebuildsWithoutConsumptionAcrossFailedHostAttempt()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Damage(f, 5); Mob(f, 5); Damage(f, 5);
        var snapshot = Ipc(f.Snapshot()); var fail = true;
        IReadOnlyList<string>? Proof(TrackingSessionEvent target)
        {
            var tracker = new DashboardMobKillTracker(); var known = false;
            foreach (var evt in snapshot.SessionEvents.Where(x => x.Sequence <= target.Sequence && x.DashboardMobs is not null))
            {
                var names = new List<string>(); var raw = evt.DashboardMobs;
                foreach (var row in raw.Observations)
                {
                    string? name;
                    if (raw.EventCode == (int)EventCodes.NewMob)
                    {
                        known = true; // isolated fixture certifies TrackNewMob has resolved current full metadata
                        name = tracker.Discover(row.ObjectId!.Value, new(true, "A"), true, evt.ReceivedAtUtc!.Value.UtcDateTime);
                    }
                    else
                    {
                        tracker.TrackDamage(row.ObjectId!.Value, row.CauserId == evt.Player.ObjectId, row.HealthChange, true);
                        name = tracker.TryKill(row.ObjectId.Value, new(known, known ? "A" : null), row.HealthChange,
                            row.HasNewHealthValue, true, evt.ReceivedAtUtc!.Value.UtcDateTime);
                    }
                    if (name is not null) names.Add(name);
                }
                if (evt.Sequence == target.Sequence)
                {
                    if (fail && names.Count > 0) throw new InvalidOperationException("fixture");
                    return names;
                }
            }
            return null;
        }
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, Proof);
        await host.LoadAsync(Start.UtcDateTime); Func<Task> apply = async () => await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Should().BeEmpty(); fail = false; await apply();
        var entry = host.Current.Files.Single().Entries.Should().ContainSingle().Subject;
        entry.MobUniqueName.Should().Be("A"); entry.OccurredAtUtc.Should().Be(snapshot.SessionEvents.Single(x => x.DashboardMobs?.EventCode == 123).ReceivedAtUtc!.Value.UtcDateTime);
    }

    [Test]
    public async Task MainCharacterGateRunsBeforeProofAndConfirmedKillsRequireFrozenArea()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Damage(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, _ => throw new InvalidOperationException("must not run"), allowed: _ => false);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime, mainTrackingCharacterName: "Bob");
        host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeFalse();
        using var second = new DashboardStorageFixtures.DirectoryScope(); var missing = Host(second, _ => ["A"], context: _ => null);
        await missing.LoadAsync(Start.UtcDateTime); await missing.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        missing.Current.HasIncompleteContext.Should().BeTrue(); missing.Current.Files.Single().Entries.Should().BeEmpty();
    }

    [TestCase("blank")] [TestCase("unknown")] [TestCase("too many")] [TestCase("nonfinite")]
    [TestCase("missing receipt")] [TestCase("wrong code")] [TestCase("scalar")] [TestCase("mixed")]
    [TestCase("positive")] [TestCase("missing id")] [TestCase("incomplete")] [TestCase("wrong kind")]
    public void ProviderRejectsUncertifiedOrContradictoryBatchAndInvalidConfirmedNames(string invalid)
    {
        var evt = new TrackingSessionEvent(1, Start, TrackingSessionEventKind.ValueGained)
        { ReceivedAtUtc = Start, DashboardMobs = new((int)EventCodes.HealthUpdate, [new(1, 100, -1)]) };
        IReadOnlyList<string> names = ["A"];
        switch (invalid)
        {
            case "blank": names = [" "]; break; case "unknown": names = ["unknown_mob"]; break;
            case "too many": names = ["A", "B"]; break;
            case "nonfinite": evt = evt with { DashboardMobs = evt.DashboardMobs with { Observations = [new(1, HealthChange: double.NaN)] } }; break;
            case "missing receipt": evt = evt with { ReceivedAtUtc = null }; break;
            case "wrong code": evt = evt with { DashboardMobs = evt.DashboardMobs with { EventCode = 9999 } }; break;
            case "scalar": evt = evt with { Value = 1 }; break;
            case "mixed": evt = evt with { DashboardEconomy = new([]) }; break;
            case "positive": evt = evt with { DashboardMobs = evt.DashboardMobs with { Observations = [new(1, HealthChange: 1)] } }; break;
            case "missing id": evt = evt with { DashboardMobs = evt.DashboardMobs with { Observations = [new(null, HealthChange: -1)] } }; break;
            case "incomplete": evt = evt with { DashboardMobs = evt.DashboardMobs with { HasIncompleteEvidence = true } }; break;
            case "wrong kind": evt = evt with { Kind = TrackingSessionEventKind.MapChanged }; break;
        }
        new DashboardMobsEntryProvider(_ => names).ResolveKills(evt).Should().BeNull();
    }

    [Test]
    public void OptionalIpcFieldIsBackwardReadableAndCountBoundExposesSequenceLoss()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Mob(f); Damage(f);
        var json = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, f.Snapshot())))!;
        var events = json["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray();
        foreach (var evt in events) evt!.AsObject().Remove("DashboardMobs");
        CaptureIpcProtocol.Deserialize(json.ToJsonString()).Update!.Snapshot!.SessionEvents.Should().OnlyContain(x => x.DashboardMobs == null);
        var small = new TrackingPacketAccumulator(maximumRetainedSessionEvents: 2); small.SetCurrentServer(AlbionServerLocation.Europe);
        small.Add(new ResponsePacket((short)OperationCodes.Join, new() { [0] = 100L, [1] = Guid.NewGuid().ToByteArray(), [2] = "Alice", [8] = "1001", [65] = "1001" }), Start, Start);
        var replay = new CharacterSessionReplayService(); replay.Apply(small.CreateSnapshot(Start) with { CaptureStartedAt = Start });
        for (var i = 1; i <= 4; i++) small.Add(new EventPacket((short)EventCodes.HealthUpdate, new() { [0] = 5L, [2] = -1d, [6] = 100L }), Start.AddSeconds(i), Start.AddSeconds(i));
        var snapshot = small.CreateSnapshot(Start.AddSeconds(5)) with { CaptureStartedAt = Start };
        snapshot.SessionEvents.Should().HaveCount(2); snapshot.LatestSessionEventSequence.Should().Be(5);
        replay.Apply(snapshot); replay.HasSequenceGap.Should().BeTrue();
    }
}
