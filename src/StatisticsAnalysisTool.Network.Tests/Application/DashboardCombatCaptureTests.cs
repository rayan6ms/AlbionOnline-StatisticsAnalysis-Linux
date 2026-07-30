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
public class DashboardCombatCaptureTests
{
    [Test]
    public async Task Lifecycle_LaterLootInvalidatesCombatEvenWhenNoRowTypeTimeOrCountChanges()
    {
        var capture = new CharacterCaptureFixtures(); Join(capture); Result(capture);
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(directory);
        var lifecycle = new DashboardSessionLifecycle(host, new(TimeZoneInfo.Utc, CultureInfo.InvariantCulture)
        { LootItem = _ => null, Translate = x => x, AreaName = x => x, TranslateValue = (x, _) => x });
        var now = Start.AddMinutes(5).UtcDateTime;
        await lifecycle.StartAsync(now); await lifecycle.ApplyAsync(capture.Snapshot(), now); await lifecycle.RefreshAsync(now.AddSeconds(1));
        lifecycle.Current.Statistics!.Combat!.TotalKillLootValue.Should().Be(0);
        var before = lifecycle.Current.Host.Files.Single().Entries.Single();
        Loot(capture, item: 0); await lifecycle.ApplyAsync(capture.Snapshot(), now.AddSeconds(2));
        lifecycle.Current.Host.Files.Single().Entries.Should().ContainSingle();
        var after = lifecycle.Current.Host.Files.Single().Entries.Single();
        (after.ValueType, after.OccurredAtUtc, after.Value).Should().Be((before.ValueType, before.OccurredAtUtc, before.Value));
        lifecycle.Current.PendingScopes.Should().Be(DashboardUpdateScope.Combat);
        lifecycle.Current.Statistics.Combat.TotalKillLootValue.Should().Be(0);
        await lifecycle.RefreshAsync(now.AddSeconds(2.5)); lifecycle.Current.Statistics.Combat.TotalKillLootValue.Should().Be(25);
        lifecycle.Current.LastRefreshScopes.Should().Be(DashboardUpdateScope.Combat);
        await lifecycle.ApplyAsync(capture.Snapshot(), now.AddSeconds(3)); lifecycle.Current.PendingScopes.Should().Be(DashboardUpdateScope.None);
    }
    private static readonly Guid Interact = Guid.NewGuid(), Container = Guid.NewGuid();
    private static void Join(CharacterCaptureFixtures f, string name = "Alice", string map = "1001")
    {
        f.Accumulator.SetCurrentServer(AlbionServerLocation.Europe); var at = f.Next();
        f.Accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = map }), at, at);
        at = f.Next(); f.Accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new()
        { [0] = 100L, [1] = Guid.NewGuid().ToByteArray(), [2] = name, [8] = map, [65] = map, [54] = Interact.ToByteArray() }), at, at);
    }
    private static void Event(CharacterCaptureFixtures f, EventCodes code, Dictionary<byte, object> parameters)
    { var at = f.Next(); f.Accumulator.Add(new EventPacket((short)code, parameters), at, at.AddMinutes(1)); }
    private static void Result(CharacterCaptureFixtures f, bool localVictim = false, bool lethal = true)
        => Event(f, EventCodes.Died, new() { [1] = localVictim ? 100L : 200L, [2] = localVictim ? "Alice" : "Bob",
            [9] = localVictim ? 200L : 100L, [10] = localVictim ? "Bob" : "Alice", [17] = lethal });
    private static DashboardLocationEvidenceProvider Location() => new(new DashboardWorldCatalog(
        [new("1001", "Forest", "OPENWORLD_BLACK"), new("2002", "Town", "OPENWORLD_SAFEAREA")]), CultureInfo.InvariantCulture, x => x);
    private static DashboardCombatParticipantsEvidence Evidence(long killerValue = 10, long victimValue = 50) => new(
        DashboardCombatEntries.Snapshot("Alice", [1], _ => killerValue), DashboardCombatEntries.Snapshot("Bob", [2, 9], _ => victimValue));
    private static DashboardSessionHost Host(DashboardStorageFixtures.DirectoryScope dir,
        Func<TrackingSessionEvent, int, DashboardCombatParticipantsEvidence?>? evidence = null, bool? mob = false, bool enable = true,
        Func<TrackingSessionEvent, bool?>? allowed = null)
    {
        var location = Location();
        return new(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe), new DashboardEntryContextResolver(location.Resolve).Resolve,
            new(location.ResolveLootArea, (_, _) => 50, isMob: (_, _) => mob),
            enable ? new(location.ResolveLootArea, evidence ?? ((_, _) => Evidence())) : null, trackingAllowed: allowed);
    }
    private static TrackingPacketSnapshot Ipc(TrackingPacketSnapshot snapshot)
        => CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot))).Update!.Snapshot!;
    private static void Loot(CharacterCaptureFixtures f, int item = 50)
    {
        Event(f, EventCodes.NewLoot, new() { [0] = 20L, [3] = "bOB" });
        Event(f, EventCodes.NewSimpleItem, new() { [0] = 30L, [1] = item, [2] = 2, [4] = 125_000L });
        Event(f, EventCodes.AttachItemContainer, new() { [0] = 20L, [1] = Container.ToByteArray(), [3] = new long[] { 30 } });
        var at = f.Next(); f.Accumulator.Add(new RequestPacket((short)OperationCodes.InventoryMoveItem,
            new() { [0] = 0, [1] = Container.ToByteArray(), [4] = Interact.ToByteArray() }), at, at.AddMinutes(1));
    }

    [TestCase(false, true, 18)] [TestCase(true, true, 19)] [TestCase(false, false, 21)] [TestCase(true, false, 22)]
    public async Task OrderedResults_FreezePacketReceiptIdentityContextAndProviderSnapshotsThenPersistOnce(bool victim, bool lethal, int type)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f, victim, lethal); Join(f, "Later", "2002");
        var snapshot = Ipc(f.Snapshot()); var raw = snapshot.SessionEvents.Single(x => x.DashboardCombat is not null);
        raw.Player.CharacterName.Should().Be("Alice"); raw.Player.ObjectId.Should().Be(100); raw.Zone.MapIndex.Should().Be("1001");
        raw.ValueKind.Should().BeNull(); raw.Value.Should().Be(0); raw.DashboardCombat.AfterCombatLifecycleEventSequence.Should().NotBeNull();
        var originalIds = new List<int> { 1, 2 }; var supplied = Evidence() with { Victim = new() { Name = "Frozen", EquipmentItemIndexes = originalIds, EstimatedEquipmentValue = 90 } };
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, (evt, resultType) =>
        { evt.Should().BeEquivalentTo(raw); resultType.Should().Be(type); return supplied; });
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        originalIds.Add(99); await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime); await host.SaveAsync();
        var entry = host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Subject;
        entry.ValueType.Should().Be(type); entry.Value.Should().Be(1); entry.CityFaction.Should().Be(0);
        entry.CombatAreaIndex.Should().Be("1001"); entry.CombatAreaClusterType.Should().Be(7); entry.CombatVictim!.EquipmentItemIndexes.Should().Equal(1, 2);
        entry.CombatVictim.EstimatedEquipmentValue.Should().Be(90); entry.OccurredAtUtc.Should().Be(raw.ReceivedAtUtc!.Value.UtcDateTime);
        host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = Host(dir); await restarted.LoadAsync(Start.AddMinutes(5).UtcDateTime); await restarted.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo([entry]);
        new DashboardSessionService().Apply(snapshot).Fame.Total.Should().Be(0);
    }

    [TestCase(EventCodes.Died)] [TestCase(EventCodes.KnockedDown)] [TestCase(EventCodes.KilledPlayer)]
    public void RawParser_PreservesSignedNumericIdsRawNamesAndSourceSpecificFields(EventCodes code)
    {
        var p = new Dictionary<byte, object> { [0] = -5L, [1] = (ushort)200, [2] = " Body ", [3] = "Causer", [4] = -1L,
            [5] = "Victim", [9] = (uint)100, [10] = "Killer", [17] = true };
        var actual = DashboardCombatRules.Parse(new EventPacket((short)code, p));
        actual.EventCode.Should().Be((int)code);
        if (code == EventCodes.Died) (actual.VictimObjectId, actual.VictimName, actual.KillerObjectId, actual.KillerName, actual.IsLethal).Should().Be((200, " Body ", 100, "Killer", true));
        if (code == EventCodes.KnockedDown) (actual.VictimObjectId, actual.VictimName, actual.KillerObjectId, actual.KillerName, actual.IsLethal).Should().Be((-5, "Victim", 0, "Causer", false));
        if (code == EventCodes.KilledPlayer) (actual.VictimObjectId, actual.VictimName, actual.KillerObjectId, actual.IsLethal).Should().Be((200, " Body ", -5, true));
    }

    [TestCase(true, true)] [TestCase(1, false)] [TestCase("true", false)]
    public void LethalFlag_OnlyAcceptsActualBoolean(object raw, bool expected)
        => DashboardCombatRules.Parse(new EventPacket((short)EventCodes.Died, new() { [17] = raw })).IsLethal.Should().Be(expected);

    [Test]
    public void KnockedDown_PlayerObjectFieldPrefersPositiveOverrideAndStringIdsDefaultToZero()
    {
        DashboardCombatRules.Parse(new EventPacket((short)EventCodes.KnockedDown, new() { [0] = 10L, [4] = 20L })).VictimObjectId.Should().Be(20);
        DashboardCombatRules.Parse(new EventPacket((short)EventCodes.KnockedDown, new() { [0] = 10L, [4] = "20" })).VictimObjectId.Should().Be(10);
        DashboardCombatRules.Parse(new EventPacket((short)EventCodes.UpdateFame, [])).Should().BeNull();
    }

    [Test]
    public async Task PendingFixture_EvidenceReplaysCurrentRulesWithoutMutatingProviderStateOnRetry()
    {
        var f = new CharacterCaptureFixtures(); Join(f);
        Event(f, EventCodes.KilledPlayer, new() { [0] = 100L, [1] = 200L, [2] = "Bob" }); Result(f);
        var snapshot = Ipc(f.Snapshot()); var candidate = snapshot.SessionEvents.Single(x => x.DashboardCombat?.EventCode == (int)EventCodes.KilledPlayer);
        var old = Evidence(10, 50); var current = Evidence(30, 100); var fail = true;
        DashboardCombatParticipantsEvidence? Provider(TrackingSessionEvent target, int type)
        {
            IReadOnlyList<DashboardPendingCombatKill> pending = [];
            foreach (var value in snapshot.SessionEvents.Where(x => x.Sequence <= target.Sequence && x.DashboardCombat is not null))
            {
                var raw = value.DashboardCombat;
                if (raw.EventCode == (int)EventCodes.KilledPlayer && raw.KillerObjectId == value.Player.ObjectId)
                    pending = DashboardCombatEntries.Track(pending, new(raw.VictimObjectId, raw.VictimName, old.Killer, old.Victim, value.ReceivedAtUtc!.Value.UtcDateTime));
                else
                {
                    var (left, taken) = DashboardCombatEntries.Take(pending, raw.VictimObjectId, raw.VictimName, value.ReceivedAtUtc!.Value.UtcDateTime); pending = left;
                    if (value.Sequence == target.Sequence)
                    {
                        if (fail) throw new InvalidOperationException("fixture");
                        return type is 18 or 21 && taken is not null ? new(taken.Killer, taken.Victim) : current;
                    }
                }
            }
            return null;
        }
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, Provider); await host.LoadAsync(Start.UtcDateTime);
        Func<Task> apply = async () => await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Should().BeEmpty(); fail = false; await apply();
        host.Current.Files.Single().Entries.Should().ContainSingle().Which.CombatVictim!.EstimatedEquipmentValue.Should().Be(100);
        candidate.DashboardCombat.KillerName.Should().BeEmpty(); // candidate supplies no result/causer-name inference
    }

    [TestCase(null)] [TestCase(true)] [TestCase(false)]
    public async Task MissingCurrentSnapshotProof_IsExplicitWhileEmptySnapshotsAreValid(bool? proof)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, (_, _) => proof switch
        { true => new(new(), new()), false => new(new(), new() { EquipmentItemIndexes = null! }), _ => null });
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        host.Current.HasIncompleteContext.Should().Be(proof is not true);
        host.Current.Files.Single().Entries.Count.Should().Be(proof is true ? 1 : 0);
        await host.SaveAsync(); var restarted = Host(dir); await restarted.LoadAsync(Start.AddMinutes(5).UtcDateTime);
        restarted.Current.HasIncompleteContext.Should().Be(proof is not true);
    }

    [Test]
    public async Task MobAndUnrelatedResults_NeverRequireEquipmentProofAndMainGateRunsBeforeProvider()
    {
        var f = new CharacterCaptureFixtures(); Join(f);
        Event(f, EventCodes.Died, new() { [1] = 200L, [2] = "@MOB_BOAR", [9] = 100L, [10] = "Alice", [17] = true });
        Event(f, EventCodes.Died, new() { [1] = 200L, [2] = "Bob", [9] = 300L, [10] = "Other", [17] = true });
        var allowed = true;
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, (_, _) => throw new Exception("not called"), allowed: _ => allowed);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeFalse();
        Result(f); allowed = false; await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime, mainTrackingCharacterName: "Bob");
        host.Current.Files.Single().Entries.Should().BeEmpty();
    }

    [TestCase(null, true)] [TestCase(false, false)] [TestCase(true, false)]
    public async Task LootMutation_UsesExplicitMobProofAndPreservesIndependentLootRows(bool? mob, bool incomplete)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f); Loot(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, mob: mob); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(Ipc(f.Snapshot()), Start.AddMinutes(5).UtcDateTime);
        var rows = host.Current.Files.Single().Entries; rows.Should().HaveCount(2);
        rows.Single(x => x.ValueType == 10).Value.Should().Be(25); rows.Single(x => x.ValueType == 18).CombatLootValue.Should().Be(mob is false ? 25 : 0);
        host.Current.HasIncompleteContext.Should().Be(incomplete);
        await host.SaveAsync(); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        host.Current.Files.Single().Entries.Should().BeEquivalentTo(rows);
    }

    [Test]
    public async Task LootMutation_UpdatesPriorGenerationsAndInvalidItemIndexesWithoutAddingInvalidLootRows()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime); await host.SaveAsync();
        Loot(f, item: 0); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        var kill = host.Current.Files.Single().Entries.Should().ContainSingle().Subject; kill.CombatLootValue.Should().Be(25);
        host.Current.DirtySessionIds.Should().Contain(kill.SessionId); await host.SaveAsync();
        var restarted = Host(dir); await restarted.LoadAsync(Start.AddMinutes(5).UtcDateTime); await restarted.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Which.CombatLootValue.Should().Be(25);
    }

    [Test]
    public async Task LootMutation_ProviderFaultKeepsRowsAndCursorUnpublishedThenRetriesExactlyOnce()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f);
        var location = Location(); var fail = true;
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = new DashboardSessionHost(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe),
            new DashboardEntryContextResolver(location.Resolve).Resolve, new(location.ResolveLootArea, isMob: (_, _) => fail ? throw new InvalidOperationException("fixture") : false),
            new(location.ResolveLootArea, (_, _) => Evidence()));
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime); Loot(f);
        Func<Task> apply = async () => await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Single().Entries.Should().ContainSingle().Which.CombatLootValue.Should().Be(0);
        fail = false; await apply(); await apply(); host.Current.Files.Single().Entries.Single(x => x.ValueType == 18).CombatLootValue.Should().Be(25);
    }

    [Test]
    public async Task MapReset_DeletesEarlierKillsAndCannotAssociateNewSessionLoot()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f); Join(f); Loot(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime, resetOnMapChange: true);
        host.Current.Files.Should().ContainSingle().Which.Entries.Should().ContainSingle().Which.ValueType.Should().Be(10);
    }

    [Test]
    public async Task CorruptedArea_UsesOrangeClusterOverrideAndChestVisitClockIsNotRequired()
    {
        var f = new CharacterCaptureFixtures(); Join(f, map: "CORRUPTEDDUNGEON@instance"); Result(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        var entry = host.Current.Files.Single().Entries.Should().ContainSingle().Subject;
        entry.CombatAreaIndex.Should().BeEmpty(); entry.CombatAreaClusterType.Should().Be(8); entry.DungeonMode.Should().Be(5);
    }

    [Test]
    public async Task CandidateOnlyEvidence_RequiresNoAreaOrEquipmentProvider()
    {
        var f = new CharacterCaptureFixtures(); Join(f);
        Event(f, EventCodes.KilledPlayer, new() { [0] = 100L, [1] = 200L, [2] = "Bob" });
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var host = new DashboardSessionHost(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe),
            _ => throw new InvalidOperationException("candidate needs no area"));
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeFalse();
    }

    [TestCase("receipt", true)] [TestCase("valueKind", true)] [TestCase("scalar", true)]
    [TestCase("loot", true)] [TestCase("economy", true)]
    [TestCase("receipt", false)] [TestCase("valueKind", false)] [TestCase("scalar", false)]
    [TestCase("loot", false)] [TestCase("economy", false)]
    public async Task MalformedCombatEvidence_DoesNotBypassValidationOrPublishRows(string field, bool candidate)
    {
        var f = new CharacterCaptureFixtures(); Join(f);
        if (candidate) Event(f, EventCodes.KilledPlayer, new() { [0] = 100L, [1] = 200L, [2] = "Bob" });
        else Result(f);
        var snapshot = f.Snapshot();
        snapshot = snapshot with { SessionEvents = snapshot.SessionEvents.Select(evt => evt.DashboardCombat is null ? evt : field switch
        {
            "receipt" => evt with { ReceivedAtUtc = null },
            "valueKind" => evt with { ValueKind = TrackingSessionValueKind.Fame },
            "scalar" => evt with { Value = 1 },
            "loot" => evt with { DashboardLoot = new([new(10, 30, 50, 2, 125_000)]) },
            "economy" => evt with { DashboardEconomy = new([new(13, 50)]) },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        }).ToArray() };
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, (_, _) => throw new Exception("not called"));
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(5).UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public void LootProvider_RejectsMixedCombatPayloadBeforeResolvingArea()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f); Loot(f);
        var snapshot = f.Snapshot(); var loot = snapshot.SessionEvents.Single(x => x.DashboardLoot is not null);
        var mixed = loot with { DashboardCombat = snapshot.SessionEvents.Single(x => x.DashboardCombat is not null).DashboardCombat };
        new DashboardLootEntryProvider((_, _) => throw new Exception("not called"))
            .ResolveBatch(mixed, new(0, 0, 4), includeCombat: true).Should().BeNull();
    }

    [Test]
    public async Task MissingProviderOrOlderIpc_ProducesNoGuessedCurrentStatistics()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Result(f);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, enable: false); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(5).UtcDateTime); host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
        var node = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, f.Snapshot())))!;
        foreach (var row in node["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray()) row!.AsObject().Remove("DashboardCombat");
        var old = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!;
        old.SessionEvents.Should().OnlyContain(x => x.DashboardCombat == null);
    }
}
