using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Events;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardDungeonEvidenceTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly DashboardWorldCatalog Catalog = new([new("1001", "Forest", "BLACK"), new("STATIC", "Crypt", "DUNGEON_BLACK_1")]);
    private const string A = "@RANDOMDUNGEON@11111111-1111-1111-1111-111111111111";
    private const string B = "@RANDOMDUNGEON@22222222-2222-2222-2222-222222222222";
    private static DashboardDungeonEvidenceProvider Provider(TrackingPacketSnapshot image,
        DashboardDungeonBaseline? baseline = null, IReadOnlyList<DashboardDungeonCommand>? commands = null,
        Func<TrackingDashboardDungeonEvent, DashboardDungeonPolicy?>? policy = null)
        => new(image, Catalog, English, x => x, baseline ?? new([]), commands ?? [], policy ?? (_ => new(true, true)));
    private static TrackingSessionEvent Last(TrackingPacketSnapshot image) => image.SessionEvents.Last(x => x.ValueKind == TrackingSessionValueKind.Fame);
    private static int? ContextMode(TrackingSessionEvent value, DashboardDungeonEvidenceProvider proof)
        => new DashboardEntryContextResolver(new DashboardLocationEvidenceProvider(Catalog, English, x => x, proof.ResolveMode).Resolve).Resolve(value)?.DungeonMode;

    [TestCase(null, false, -1)] [TestCase(-1, false, -1)] [TestCase(0, false, 0)]
    [TestCase(1, false, 1)] [TestCase(2, false, 2)] [TestCase(3, false, 3)]
    [TestCase(4, false, 4)] [TestCase(5, false, -1)] [TestCase(3, true, -1)]
    public void Exit_FieldNineMatchesActualWpfDecoderWithoutChangingLegacyFieldEight(int? level, bool entered, int visible)
    {
        var f = new Fixture(); f.Join("1001");
        var parameters = Exit(50, "T8_KEEPER_SOLO", x: null); parameters[8] = 2;
        if (level is not null) parameters[9] = level.Value;
        parameters[10] = entered;
        var windows = new NewRandomDungeonExitEvent(parameters).ToRandomDungeonExitInfo("1001");
        f.Event(EventCodes.NewRandomDungeonExit, parameters); f.Select(50); f.Join(A); f.Value();
        var image = f.Snapshot(); var raw = image.DashboardDungeonEvents.Single(x => x.Kind == TrackingDashboardDungeonEventKind.ExitDiscovered);
        raw.Level.Should().Be(windows.Level); raw.UniqueName.Should().Be(windows.UniqueName); raw.DungeonType.Should().Be(windows.DungeonType);
        Provider(image).Resolve(Last(image))!.Run!.EntranceLevel.Should().Be(visible);
        OracleModes(image, observation: (oracle, _) =>
        { oracle.CurrentEntranceLevel.Should().Be(visible); oracle.CurrentEntranceTier.Should().Be(8); }).Should().Equal(1);
        // The v9 decoder requires a position, and retains its field-8 contract when present.
        if (raw.Position is null) image.DungeonEvents.Should().BeEmpty();
    }

    [TestCase("T8_KEEPER_SOLO", 1, 8)] [TestCase("T8_KEEPER", 2, 8)] [TestCase("T8_AVALON_SOLO", 3, 8)]
    [TestCase("AVALON", 3, -1)] [TestCase("_SOLO", 1, -1)] [TestCase("T1", 2, 1)]
    [TestCase("T9_KEEPER", 0, -1)] [TestCase("t8_solo", 0, -1)] [TestCase(" T8_KEEPER", 0, -1)]
    [TestCase("T8_KEEPER ", 2, 8)] [TestCase("", 0, -1)] [TestCase(null, 0, -1)]
    public void EntranceNames_ExecuteCurrentWpfClassifier(string? name, int mode, int tier)
    {
        DashboardWorldRules.RandomDungeonExitMode(name).Should().Be(mode);
        DashboardWorldRules.RandomDungeonExitTier(name).Should().Be(tier);
        ((int)DungeonData.GetRandomDungeonModeFromExit(name)).Should().Be(mode);
        ((int)DungeonData.GetDungeonTierFromExit(name)).Should().Be(tier);
    }

    [TestCase("DRAGON_AREA_SMALL", true)] [TestCase("DRAGON_AREA_CHEST_SOLO", true)]
    [TestCase("DRAGON_AREA_MEDIUM", true)] [TestCase("DRAGON_AREA_CHEST_VETERAN", true)]
    [TestCase("DRAGON_AREA_LARGE", true)] [TestCase("DRAGON_AREA_CHEST_ELITE", true)]
    [TestCase("dragon_area_small", false)] [TestCase("DRAGON_AREA_UNKNOWN", false)]
    public void DragonEntranceCompatibility_ExecutesCurrentWpfResolver(string name, bool dragon)
    {
        DashboardWorldRules.IsDragonAreaExit(name).Should().Be(dragon);
        (DragonAreaPortalSizeResolver.FromUniqueName(name) != DragonAreaPortalSize.Unknown).Should().Be(dragon);
    }

    [TestCase(OperationCodes.ExitEnterStart)] [TestCase(OperationCodes.ChangeCluster)]
    public void SelectedExit_WinsWithoutPositionAndRetainsFirstDiscovery(OperationCodes operation)
    {
        var f = new Fixture(); f.Join("1001"); f.Event(EventCodes.NewRandomDungeonExit, Exit(50, "T8_AVALON", null));
        f.Event(EventCodes.NewRandomDungeonExit, Exit(50, "T8_SOLO", 0)); // duplicate does not replace
        f.Event(EventCodes.NewRandomDungeonExit, Exit(60, "T8_SOLO", 0));
        f.Select(50, operation); f.Join(A, position: new(0, 0)); f.Value();
        var image = f.Snapshot(); ContextMode(Last(image), Provider(image)).Should().Be(3);
        OracleModes(image).Should().Equal(3);
    }

    [TestCase("MISTS_SOLO", "", 1)] [TestCase("DRAGON_AREA_SMALL", "", 1)]
    [TestCase("T8_AVALON", "DRAGON_AREA_LARGE", 1)] [TestCase("T8_AVALON", "", 3)]
    public void IncompatibleSelectedExit_FallsBackToClosestCompatible(string name, string dungeonType, int expected)
    {
        var f = new Fixture(); f.Join("1001");
        var p = Exit(50, name, 0); p[4] = dungeonType; f.Event(EventCodes.NewRandomDungeonExit, p);
        f.Event(EventCodes.NewRandomDungeonExit, Exit(60, "T8_SOLO", 1)); f.Select(50); f.Join(A, position: new(0, 0)); f.Value();
        var image = f.Snapshot(); Provider(image).ResolveMode(Last(image)).Should().Be(expected);
        OracleModes(image).Should().Equal(expected);
    }

    [TestCase(5f, 3)] [TestCase(5.01f, 1)]
    public void NearestExit_IncludesFiveUnitBoundaryAndLastEqualDistance(float distance, int expected)
    {
        var f = new Fixture(); f.Join("1001"); f.Event(EventCodes.NewRandomDungeonExit, Exit(50, "T8_SOLO", 5));
        f.Event(EventCodes.NewRandomDungeonExit, Exit(60, "T8_AVALON", distance));
        f.Select(999); f.Join(A, position: new(0, 0)); f.Value();
        var image = f.Snapshot(); Provider(image).ResolveMode(Last(image)).Should().Be(expected); OracleModes(image).Should().Equal(expected);
    }

    [Test]
    public void EntranceSource_IsOrdinalAndSelectedExitDoesNotCrossClusters()
    {
        var f = new Fixture(); f.Join("1001"); f.Event(EventCodes.NewRandomDungeonExit, Exit(50, "T8_AVALON", 0));
        f.Select(50); f.Join(A, source: "1001 ", position: new(0, 0)); f.Value();
        var image = f.Snapshot(); Provider(image).ResolveMode(Last(image)).Should().Be(0); OracleModes(image).Should().Equal(0);
    }

    [Test]
    public void OrderedReplay_FreezesUnknownPoiInferenceFloorsCompletionAndKnownRunReactivation()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value();
        f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        f.Join(B); f.Value(); f.Join("1001"); f.Value(); f.Join(A); f.Value();
        var image = f.Snapshot(); var evidence = Provider(image);
        var values = image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).ToArray();
        values.Select(evidence.ResolveMode).Should().Equal(0, 1, 1, 0, 1); OracleModes(image).Should().Equal(0, 1, 1, 0, 1);
        evidence.Resolve(values[1])!.Run!.MapGuids.Should().HaveCount(1);
        evidence.Resolve(values[2])!.Run!.MapGuids.Should().HaveCount(2);
        evidence.Resolve(values[0])!.Run!.Mode.Should().Be(0); // later inference must not rewrite it
        var roundtrip = RoundTrip(image); var replay = Provider(roundtrip);
        roundtrip.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(replay.ResolveMode).Should().Equal(0, 1, 1, 0, 1);
        evidence.ResolveMode(Last(roundtrip)).Should().BeNull(); // proof belongs to the frozen input image
    }

    [Test]
    public void ChangeClusterBeforeJoin_UsesPreviousActiveRunBeforeCurrentNameFallback()
    {
        var f = new Fixture(); f.Join("1001"); f.Event(EventCodes.NewRandomDungeonExit, Exit(50, "T8_AVALON", null));
        f.Select(50); f.Join(A); f.Value();
        f.Change(B, "T8_SOLO_ENTRANCE"); f.Value(); f.Join(B); f.Value();
        var image = f.Snapshot(); var provider = Provider(image);
        image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(x => ContextMode(x, provider)).Should().Equal(3, 3, 3);
        OracleModes(image).Should().Equal(3, 3, 3);
    }

    [TestCase("HELLCLUSTER", 4)] [TestCase("CORRUPTEDDUNGEON", 5)] [TestCase("EXPEDITION", 6)]
    [TestCase("MISTS", 7)] [TestCase("MISTSDUNGEON", 8)] [TestCase("HELLDUNGEON", 9)] [TestCase("DRAGONAREA", 10)]
    [TestCase("STATIC", 11)]
    public void CurrentTypes_AggregateOnlyNonIsolatedRunsAndKeepDashboardStaticModeUnknown(string type, int expected)
    {
        var f = new Fixture(); f.Join("1001");
        string Map(int id) => type == "STATIC" ? "STATIC" : $"@{type}@{id:00000000}-1111-1111-1111-111111111111";
        f.Join(Map(1)); f.Value(); f.Join(Map(2)); f.Value();
        var image = f.Snapshot(); var provider = Provider(image); var value = Last(image);
        provider.ResolveMode(value).Should().Be(expected); ContextMode(value, provider).Should().Be(type == "STATIC" ? 0 : expected);
        provider.Resolve(value)!.Run!.MapGuids.Should().HaveCount(type is "EXPEDITION" or "HELLDUNGEON" ? 2 : 1);
        OracleModes(image).Should().Equal(expected, expected);
    }

    [Test]
    public void PoiDeduplication_StopsAtFirstRecognizedNonRandomMode()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value();
        f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "unknown" });
        f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        f.Event(EventCodes.NewLootChest, new() { [0] = 60, [3] = "STATIC_AVALON" }); f.Value();
        f.Event(EventCodes.NewShrine, new() { [0] = 70, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        var image = f.Snapshot(); var proof = Provider(image);
        image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(proof.ResolveMode).Should().Equal(0, 0, 11, 11);
        ContextMode(Last(image), proof).Should().Be(0); OracleModes(image).Should().Equal(0, 0, 11, 11);
    }

    [Test]
    public void ExplicitPolicy_JoinMainCharacterGateDoesNotGatePoiOrErasePreviousContext()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value();
        var deniedAt = f.NextCapture; f.Join(B); f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        var image = f.Snapshot(); DashboardDungeonPolicy Policy(TrackingDashboardDungeonEvent x) => new(true, x.CaptureSequence < deniedAt);
        var proof = Provider(image, policy: x => Policy(x));
        proof.Resolve(Last(image))!.CurrentGuid.Should().Be(Guid.Parse(A.Split('@').Last())); proof.ResolveMode(Last(image)).Should().Be(1);
        OracleModes(image, Policy).Should().Equal(0, 1);
    }

    [Test]
    public void AppliedTrackingState_CompletesAndResetsContextWhileEnabledResetLeavesOrphanActiveRuns()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        var reset = f.NextCapture; f.Value(); f.Join(B); f.Value();
        var image = f.Snapshot(); var commands = new[] { new DashboardDungeonCommand(reset, DashboardDungeonCommandKind.ApplyTrackingState, false) };
        var proof = Provider(image, commands: commands, policy: x => new(x.CaptureSequence < reset, true));
        image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(proof.ResolveMode).Should().Equal(1, 0, 0);
        Provider(image, commands: [new(reset, DashboardDungeonCommandKind.ApplyTrackingState)]).ResolveMode(Last(image)).Should().Be(0);
    }

    [Test]
    public void ResetRuns_DoesNotInventCurrentGuidResetAndNextJoinCanCreateAgain()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        var reset = f.NextCapture; f.Value(); f.Join(A); f.Value();
        var image = f.Snapshot(); var proof = Provider(image, commands: [new(reset, DashboardDungeonCommandKind.ClearRuns)]);
        image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(proof.ResolveMode).Should().Equal(1, 0, 0);
    }

    [Test]
    public void ExplicitRestoredDoneRun_ReactivationMatchesFrozenWpfLifecycle()
    {
        var f = new Fixture(); f.Join(A); f.Value(); f.Join(B); f.Value();
        var image = f.Snapshot(); var baseline = new DashboardDungeonBaseline([new(1, 3, false, [Guid.Parse(A.Split('@').Last())])]);
        var proof = Provider(image, baseline); image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(proof.ResolveMode).Should().Equal(3, 3);
        OracleModes(image, baseline: baseline).Should().Equal(3, 3);
        var doneAt = image.DashboardDungeonEvents.Last().CaptureSequence;
        // Reset enabled clears _last; a subsequent fresh run completes the older run.
        Provider(image, baseline, [new(doneAt, DashboardDungeonCommandKind.ApplyTrackingState)]).ResolveMode(Last(image)).Should().Be(0);
    }

    [Test]
    public void MissingBaselinePolicyOrPrefix_RemainsUnavailableAndCanBeRebuiltWithCompleteEvidence()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value(); var image = f.Snapshot(); var value = Last(image);
        new DashboardDungeonEvidenceProvider(image, Catalog, English, x => x, null, [], _ => new(true, true)).ResolveMode(value).Should().BeNull();
        Provider(image, policy: _ => null).ResolveMode(value).Should().BeNull();
        Provider(image with { DashboardDungeonEvents = image.DashboardDungeonEvents.Skip(1).ToArray() }).ResolveMode(value).Should().BeNull();
        Provider(image with { DashboardDungeonEvents = image.DashboardDungeonEvents.Take(1).ToArray() }).ResolveMode(value).Should().BeNull();
        Provider(image with { LatestDashboardDungeonEventSequence = null }).ResolveMode(value).Should().BeNull();
        Provider(image with { CaptureStartedAt = null }).ResolveMode(value).Should().BeNull();
        Provider(image).ResolveMode(value).Should().Be(0);
        Provider(image).ResolveMode(value with { CaptureSequence = null }).Should().BeNull();
        ContextMode(value, Provider(image, policy: _ => null)).Should().BeNull();
        var oldJson = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(CharacterCaptureFixtures.Start, TrackingSessionStatus.Capturing, image)))!;
        oldJson["Update"]!["Snapshot"]!.AsObject().Remove("DashboardDungeonEvents");
        oldJson["Update"]!["Snapshot"]!.AsObject().Remove("LatestDashboardDungeonEventSequence");
        var legacy = CaptureIpcProtocol.Deserialize(oldJson.ToJsonString()).Update!.Snapshot!;
        legacy.DashboardDungeonEvents.Should().BeEmpty(); legacy.LatestDashboardDungeonEventSequence.Should().BeNull();
        Provider(legacy).ResolveMode(Last(legacy)).Should().BeNull();
    }

    [Test]
    public void FrozenProof_OwnsBaselineAndPublishedGuidArrays()
    {
        var f = new Fixture(); f.Join(A); f.Value(); var image = f.Snapshot(); var guids = new[] { Guid.Parse(A.Split('@').Last()) };
        var proof = Provider(image, new([new(1, 3, false, guids)])); guids[0] = Guid.Empty;
        proof.ResolveMode(Last(image)).Should().Be(3);
        var run = proof.Resolve(Last(image))!.Run!;
        ((IList<Guid>)run.MapGuids).Invoking(x => x[0] = Guid.Empty).Should().Throw<NotSupportedException>();
    }

    [Test]
    public void EncodedPhotonPackets_RoundTripCurrentExitSelectionJoinAndFrozenValues()
    {
        var f = new Fixture(encoded: true); f.Join("1001");
        f.Event(EventCodes.NewRandomDungeonExit, Exit(50, "T8_AVALON", 0, 4)); f.Select(50); f.Join(A); f.Value();
        var image = RoundTrip(f.Snapshot()); var value = Last(image); var proof = Provider(image);
        proof.ResolveMode(value).Should().Be(3); proof.Resolve(value)!.Run!.EntranceLevel.Should().Be(4);
        ContextMode(value, proof).Should().Be(3); image.DungeonEvents.Single().Level.Should().Be(2);
        OracleModes(image).Should().Equal(3);
        var diagnostic = JsonSerializer.Deserialize<TrackingPacketSnapshot>(JsonSerializer.Serialize(image))!;
        Provider(diagnostic).ResolveMode(Last(diagnostic)).Should().Be(3);
    }

    [Test]
    public void RetainedStreamCapAndCaptureRestart_NeverReusePriorProof()
    {
        var f = new Fixture(); f.Join("1001");
        for (var i = 0; i < 8200; i++) f.Select(i);
        f.Join(A); f.Value(); var image = f.Snapshot(); image.DashboardDungeonEvents.Should().HaveCount(8192);
        Provider(image).ResolveMode(Last(image)).Should().BeNull();
        var next = new Fixture(); next.Join("1001"); next.Join(A); next.Value();
        var restarted = next.Snapshot() with { CaptureStartedAt = CharacterCaptureFixtures.Start.AddHours(2) };
        Provider(restarted).ResolveMode(Last(restarted)).Should().Be(0);
        Provider(image).ResolveMode(Last(restarted)).Should().BeNull();
    }

    [Test]
    public async Task DashboardHost_UsesFrozenModesThroughAppendSerializationRepeatAndDurableRestart()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value();
        var first = f.Snapshot(); DashboardDungeonEvidenceProvider proof = Provider(first);
        var resolver = new DashboardEntryContextResolver(new DashboardLocationEvidenceProvider(Catalog, English, x => x, x => proof.ResolveMode(x)).Resolve);
        var store = new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe);
        var host = new DashboardSessionHost(store, resolver.Resolve); var now = CharacterCaptureFixtures.Start.AddMinutes(1).UtcDateTime;
        (await host.LoadAsync(now)).Should().BeTrue(); await host.ApplyAsync(first, now);
        f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        f.Join(B); f.Value(); f.Join("1001"); f.Value();
        var complete = RoundTrip(f.Snapshot()); proof = Provider(complete);
        await host.ApplyAsync(complete, now); await host.ApplyAsync(complete, now);
        host.Current.Files.SelectMany(x => x.Entries).Select(x => x.DungeonMode).Should().Equal(0, 1, 1, 0);
        host.Current.HasIncompleteContext.Should().BeFalse(); (await host.SaveAsync()).Should().BeTrue();
        var restarted = new DashboardSessionHost(store, resolver.Resolve);
        (await restarted.LoadAsync(now.AddHours(1))).Should().BeTrue(); await restarted.ApplyAsync(complete, now.AddHours(1));
        restarted.Current.Files.SelectMany(x => x.Entries).Select(x => x.DungeonMode).Should().Equal(0, 1, 1, 0);
    }

    [TestCase(true)] [TestCase(false)]
    public void KnownDisabledOrDeniedPolicy_ProvesUnknownInsteadOfUnavailable(bool enabled)
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value(); var image = f.Snapshot();
        Provider(image, policy: _ => new(enabled, false)).ResolveMode(Last(image)).Should().Be(0);
        OracleModes(image, _ => new(enabled, false)).Should().Equal(0);
    }

    [Test]
    public void SettingsFlagWithoutAppliedReset_DoesNotHideAnActiveModeGetter()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        var disabledAt = f.NextCapture; f.Join(B); f.Value(); var image = f.Snapshot();
        DashboardDungeonPolicy Policy(TrackingDashboardDungeonEvent x) => new(x.CaptureSequence < disabledAt, true);
        Provider(image, policy: Policy).ResolveMode(Last(image)).Should().Be(1); OracleModes(image, Policy).Should().Equal(1, 1);
    }

    [Test]
    public void NonRandomActiveRun_IsFilteredBeforeDashboardRandomNameFallback()
    {
        var f = new Fixture(); f.Join("1001"); f.Join("@DRAGONAREA@11111111-1111-1111-1111-111111111111");
        f.Change(A, "T8_SOLO_ENTRANCE"); f.Value(); var image = f.Snapshot(); var proof = Provider(image);
        proof.ResolveMode(Last(image)).Should().Be(10); ContextMode(Last(image), proof).Should().Be(1); OracleModes(image).Should().Equal(10);
    }

    [Test]
    public void InvalidCurrentInputs_DoNotEraseEarlierFrozenEvidence()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value();
        var before = f.Snapshot(); var bad = Exit(50, "T8_AVALON", null); bad[1] = new object[] { "bad", 0 };
        f.Event(EventCodes.NewRandomDungeonExit, bad); f.Value(); var image = f.Snapshot(); var proof = Provider(image);
        proof.ResolveMode(Last(before)).Should().Be(0); proof.ResolveMode(Last(image)).Should().BeNull();
        image.DashboardDungeonEvents.Last().HasIncompleteEvidence.Should().BeTrue();
    }

    [Test]
    public void RemovedRun_DoesNotResetExitOrTrackingContextAndInvalidRemovalIsUnavailable()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value(); var at = f.NextCapture; f.Value(); f.Join(A); f.Value();
        var image = f.Snapshot(); var proof = Provider(image, commands: [new(at, DashboardDungeonCommandKind.RemoveRun, RunIndex: 0)]);
        image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).Select(proof.ResolveMode).Should().Equal(0, 0, 0);
        proof.Resolve(Last(image))!.Run!.MapGuids.Should().ContainSingle();
        Provider(image, commands: [new(at, DashboardDungeonCommandKind.RemoveRun, RunIndex: 99)]).ResolveMode(Last(image)).Should().BeNull();
    }

    [Test]
    public void MalformedStreamOrderDuplicateOrUnaccountedTailIsUnavailable()
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Value(); var image = f.Snapshot(); var rows = image.DashboardDungeonEvents.ToArray();
        Provider(image with { DashboardDungeonEvents = rows.Reverse().ToArray() }).ResolveMode(Last(image)).Should().BeNull();
        Provider(image with { DashboardDungeonEvents = [rows[0], rows[1] with { CaptureSequence = rows[0].CaptureSequence }] }).ResolveMode(Last(image)).Should().BeNull();
        Provider(image with { LatestDashboardDungeonEventSequence = 3 }).ResolveMode(Last(image)).Should().BeNull();
        Provider(image, new([], Guid.NewGuid())).ResolveMode(Last(image)).Should().BeNull();
        Provider(image, commands: [new(3, DashboardDungeonCommandKind.ClearRuns), new(2, DashboardDungeonCommandKind.ClearRuns)]).ResolveMode(Last(image)).Should().BeNull();
    }

    [TestCase("")] [TestCase(" ")] [TestCase("@RANDOMDUNGEON@not-a-guid")]
    public void MissingRawJoinGuid_CompletesPreviousRunEvenWhenClusterInfoRetainsItsMap(string map)
    {
        var f = new Fixture(); f.Join("1001"); f.Join(A); f.Event(EventCodes.NewShrine, new() { [0] = 50, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }); f.Value();
        f.Join(map); f.Value(); var image = f.Snapshot(); var proof = Provider(image);
        proof.ResolveMode(Last(image)).Should().Be(0); OracleModes(image).Should().Equal(1, 0);
    }

    [Test]
    public void StaticRunGuid_IsFreshOnRepeatedRawStaticJoin()
    {
        var f = new Fixture(); f.Join("1001"); f.Join("STATIC"); f.Value(); f.Join("STATIC"); f.Value();
        var image = f.Snapshot(); var proof = Provider(image); var values = image.SessionEvents.Where(x => x.ValueKind == TrackingSessionValueKind.Fame).ToArray();
        proof.Resolve(values[0])!.CurrentGuid!.Value.Should().NotBe(proof.Resolve(values[1])!.CurrentGuid!.Value);
        OracleModes(image).Should().Equal(11, 11);
    }

    private static Dictionary<byte, object> Exit(int id, string name, float? x, int? level = null)
    {
        var p = new Dictionary<byte, object> { [0] = id, [3] = name, [4] = "DUNGEON_BLACK_3", [8] = 2, [10] = false };
        if (x is not null) p[1] = new[] { x.Value, 0f }; if (level is not null) p[9] = level.Value; return p;
    }
    private static TrackingPacketSnapshot RoundTrip(TrackingPacketSnapshot image)
        => CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(CharacterCaptureFixtures.Start, TrackingSessionStatus.Capturing, image))).Update!.Snapshot!;

    // Run the untouched frozen current WPF lifecycle/exit methods with neutral hosts.
    private static int[] OracleModes(TrackingPacketSnapshot image,
        Func<TrackingDashboardDungeonEvent, DashboardDungeonPolicy>? policy = null, DashboardDungeonBaseline? baseline = null,
        Action<DashboardDungeonReference, TrackingSessionEvent>? observation = null)
    {
        var windows = new DashboardDungeonReference();
        foreach (var run in baseline?.Runs ?? []) windows.Seed((MapType)run.MapType, (DungeonMode)run.Mode, run.MapGuids, run.Active);
        var result = new List<int>(); var index = 0;
        foreach (var value in image.SessionEvents.OrderBy(x => x.CaptureSequence))
        {
            while (index < image.DashboardDungeonEvents.Count && image.DashboardDungeonEvents[index].CaptureSequence <= value.CaptureSequence)
            {
                var raw = image.DashboardDungeonEvents[index++]; var settings = policy?.Invoke(raw) ?? new(true, true);
                windows.IsTrackingActive = settings.TrackingEnabled; windows.MainCharacterAllowed = settings.MainCharacterAllowed;
                if (raw.Kind == TrackingDashboardDungeonEventKind.ExitDiscovered)
                    windows.AddRandomDungeonExit(new() { ObjectId = raw.ObjectId, SourceClusterIndex = raw.Location.Index,
                        SourceExitPosition = raw.Position is null ? null : new(raw.Position.X, raw.Position.Y),
                        UniqueName = raw.UniqueName, DungeonType = raw.DungeonType, Level = raw.Level, IsAlreadyEntered = raw.IsAlreadyEntered });
                else if (raw.Kind == TrackingDashboardDungeonEventKind.ExitSelected) windows.SelectRandomDungeonExit(raw.ObjectId);
                else if (raw.Kind == TrackingDashboardDungeonEventKind.PointOfInterest) windows.Poi(raw.ObjectId, raw.UniqueName, raw.IsLootChest);
                else
                {
                    var type = (MapType)(int)Catalog.MapType(raw.JoinMapIndex, English);
                    var source = JoinClusterResolver.ResolveSourceClusterIndex(raw.JoinParents.Primary, raw.JoinParents.Secondary, type == MapType.StaticDungeon);
                    var effectiveSource = string.IsNullOrWhiteSpace(source) ? raw.Location.Index : source;
                    windows.Names = [effectiveSource, effectiveSource, raw.Location.Index, Catalog.Find(raw.Location.Index)?.UniqueName,
                        Catalog.UniqueNameOrDefault(raw.Location.Index, English, x => x) ?? raw.Location.InstanceName ?? string.Empty];
                    var guid = Guid.TryParse(raw.JoinMapIndex?.Split('@').Last(), out var parsed) ? parsed : (Guid?)null;
                    windows.AddDungeonAsync(type, guid, source, raw.Position is null ? null : new(raw.Position.X, raw.Position.Y)).GetAwaiter().GetResult();
                }
            }
            if (value.ValueKind == TrackingSessionValueKind.Fame)
            { result.Add((int)windows.GetCurrentDungeonMode()); observation?.Invoke(windows, value); }
        }
        return result.ToArray();
    }

    private sealed class Fixture(bool encoded = false)
    {
        private readonly TrackingPacketAccumulator _accumulator = new();
        private long _capture;
        public long NextCapture => _capture + 1;
        private DateTimeOffset Time => CharacterCaptureFixtures.Start.AddMilliseconds(_capture);
        public void Join(string map, string source = "1001", TrackingWorldPosition? position = null)
        {
            _accumulator.SetCurrentServer(AlbionServerLocation.Europe);
            var p = new Dictionary<byte, object> { [0] = 100, [1] = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931").ToByteArray(), [2] = "Alice", [8] = map, [65] = source };
            if (position is not null) p[64] = new[] { position.X, position.Y };
            Response(OperationCodes.Join, p);
        }
        public void Change(string map, string name) => Response(OperationCodes.ChangeCluster, new() { [0] = map, [2] = name });
        public void Select(int id, OperationCodes code = OperationCodes.ExitEnterStart)
        { _capture++; Add(2, (short)code, new() { [code == OperationCodes.ExitEnterStart ? (byte)1 : (byte)0] = id }); }
        public void Event(EventCodes code, Dictionary<byte, object> p) { _capture++; Add(4, (short)code, p); }
        public void Value() => Event(EventCodes.UpdateFame, new() { [2] = 100_000L });
        private void Response(OperationCodes code, Dictionary<byte, object> p) { _capture++; Add(3, (short)code, p); }
        public TrackingPacketSnapshot Snapshot() => _accumulator.CreateSnapshot(Time) with { CaptureStartedAt = CharacterCaptureFixtures.Start };
        private void Add(int type, short code, Dictionary<byte, object> p)
        {
            if (!encoded)
            {
                if (type == 4) _accumulator.Add(new EventPacket(code, p), Time, Time);
                else if (type == 3) _accumulator.Add(new ResponsePacket(code, p), Time, Time);
                else _accumulator.Add(new RequestPacket(code, p), Time, Time);
                return;
            }
            var builder = ReceiverBuilder.Create();
            builder.AddObserver<EventPacket>(x => _accumulator.Add(x, Time, Time));
            builder.AddObserver<ResponsePacket>(x => _accumulator.Add(x, Time, Time));
            builder.AddObserver<RequestPacket>(x => _accumulator.Add(x, Time, Time));
            builder.Build().ReceivePacket(Photon(type, code, p));
        }
    }

    private static byte[] Photon(int type, short code, Dictionary<byte, object> p)
    {
        var payload = new List<byte> { 0, (byte)type, 1 };
        if (type == 3) payload.AddRange([0, 0, 8]);
        payload.Add((byte)(p.Count + 1)); payload.Add(type == 4 ? (byte)252 : (byte)253); Write(code);
        foreach (var (key, value) in p) { payload.Add(key); Write(value); }
        var packet = new byte[24 + payload.Count]; packet[3] = 1; packet[12] = 6;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(16, 4), 12 + payload.Count);
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(20, 4), 1); payload.CopyTo(packet, 24); return packet;
        void UInt(ulong number) { while (number >= 128) { payload.Add((byte)(number | 128)); number >>= 7; } payload.Add((byte)number); }
        void Write(object value)
        {
            switch (value)
            {
                case short x: payload.Add(4); payload.AddRange(BitConverter.GetBytes(x)); break;
                case int x: payload.Add(9); UInt((uint)((x << 1) ^ (x >> 31))); break;
                case long x: payload.Add(10); UInt((ulong)((x << 1) ^ (x >> 63))); break;
                case bool x: payload.Add(x ? (byte)28 : (byte)27); break;
                case string x: var bytes = Encoding.UTF8.GetBytes(x); payload.Add(7); UInt((uint)bytes.Length); payload.AddRange(bytes); break;
                case byte[] x: payload.Add(67); UInt((uint)x.Length); payload.AddRange(x); break;
                case float[] x: payload.Add(69); UInt((uint)x.Length); foreach (var v in x) payload.AddRange(BitConverter.GetBytes(v)); break;
                default: throw new InvalidOperationException("Unsupported fixture value.");
            }
        }
    }
}
