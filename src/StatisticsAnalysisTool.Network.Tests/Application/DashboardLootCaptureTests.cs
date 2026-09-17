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
public class DashboardLootCaptureTests
{
    private static readonly Guid Player = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931");
    private static readonly Guid Interact = Guid.NewGuid(), Container = Guid.NewGuid();
    private static void Join(CharacterCaptureFixtures f, string name = "Alice", string map = "1001")
    {
        f.Accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        var changed = f.Next();
        f.Accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = map }), changed, changed);
        var at = f.Next();
        f.Accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new()
            { [0] = 100L, [1] = Player.ToByteArray(), [2] = name, [8] = map, [54] = Interact.ToByteArray(), [65] = map }), at, at);
    }
    private static void Event(CharacterCaptureFixtures f, EventCodes code, Dictionary<byte, object> p)
    { var at = f.Next(); f.Accumulator.Add(new EventPacket((short)code, p), at, at); }
    private static void Request(CharacterCaptureFixtures f, OperationCodes code, Dictionary<byte, object> p)
    { var at = f.Next(); f.Accumulator.Add(new RequestPacket((short)code, p), at, at); }
    private static void Body(CharacterCaptureFixtures f, string name = " Body ") => Event(f, EventCodes.NewLoot, new() { [0] = 20L, [3] = name });
    private static void Item(CharacterCaptureFixtures f, long id = 30, int index = 50, int quantity = 2, long price = 125_000,
        EventCodes family = EventCodes.NewSimpleItem) => Event(f, family, new() { [0] = id, [1] = index, [2] = quantity, [4] = price });
    private static void Attach(CharacterCaptureFixtures f, params long[] ids)
        => Event(f, EventCodes.AttachItemContainer, new() { [0] = 20L, [1] = Container.ToByteArray(), [3] = ids });
    private static void Move(CharacterCaptureFixtures f, int slot = 0, Guid? interact = null)
        => Request(f, OperationCodes.InventoryMoveItem, new() { [0] = slot, [1] = Container.ToByteArray(), [4] = (interact ?? Interact).ToByteArray() });
    private static void Given(CharacterCaptureFixtures f, object ids)
        => Request(f, OperationCodes.InventoryMoveGivenItems, new() { [0] = Container.ToByteArray(), [2] = Interact.ToByteArray(), [4] = ids,
            [5] = new int[] { 1 } });
    private static void NewChest(CharacterCaptureFixtures f, string name = "STATIC_TEST_POI", int? rarity = null)
    {
        var p = new Dictionary<byte, object> { [0] = 20, [3] = name }; if (rarity.HasValue) p[21] = rarity.Value;
        Event(f, EventCodes.NewLootChest, p);
    }
    private static void Open(CharacterCaptureFixtures f, int? rarity = 2, Guid? player = null, int? state = 7)
    {
        var p = new Dictionary<byte, object> { [0] = 20, [3] = (player ?? Player).ToByteArray() };
        if (state.HasValue) p[1] = state.Value; if (rarity.HasValue) p[13] = rarity.Value;
        Event(f, EventCodes.UpdateLootChest, p);
    }
    private static TrackingSessionEvent[] Batches(CharacterCaptureFixtures f) => f.Snapshot().SessionEvents.Where(x => x.DashboardLoot is not null).ToArray();
    private static DashboardLocationEvidenceProvider Location() => new(new DashboardWorldCatalog(
        [new("1001", "Forest", "OPENWORLD_BLACK"), new("2002", "Town", "OPENWORLD_SAFEAREA")]), CultureInfo.InvariantCulture, x => x);
    private static DashboardSessionHost Host(DashboardStorageFixtures.DirectoryScope dir, DashboardLootEntryProvider? loot = null,
        Func<TrackingSessionEvent, bool?>? allowed = null)
    {
        var location = Location();
        return new(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe), new DashboardEntryContextResolver(location.Resolve).Resolve,
            loot ?? new DashboardLootEntryProvider(location.ResolveLootArea, (_, _) => 42, (_, _) => 0), trackingAllowed: allowed);
    }

    [TestCase(EventCodes.NewSimpleItem)] [TestCase(EventCodes.NewEquipmentItem)] [TestCase(EventCodes.NewFurnitureItem)]
    [TestCase(EventCodes.NewJournalItem)] [TestCase(EventCodes.NewKillTrophyItem)] [TestCase(EventCodes.NewLaborerItem)]
    public async Task DiscoveryFamilies_FreezeFirstItemPriceQuantityIdentityAreaAndReceiptAndPersistOnce(EventCodes family)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f, family: family); Item(f, price: 990_000, quantity: 8);
        Attach(f, 30); Move(f); Move(f); Join(f, "Bob", "2002");
        var batch = Batches(f).Should().ContainSingle().Subject;
        batch.Player.CharacterName.Should().Be("Alice"); batch.DashboardLoot.Candidates.Single().EstimatedMarketValueInternal.Should().Be(125_000);
        ((IList<TrackingDashboardLootCandidate>)batch.DashboardLoot.Candidates).IsReadOnly.Should().BeTrue();
        var raw = f.Snapshot(); var snapshot = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, raw))).Update!.Snapshot!;
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime);
        var entry = host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Subject;
        entry.Value.Should().Be(25); entry.ItemQuantity.Should().Be(2); entry.ItemIndex.Should().Be(50); entry.ValueType.Should().Be(10);
        entry.LootAreaIndex.Should().Be("1001"); entry.LootAreaClusterType.Should().Be(7);
        entry.LootAreaEnteredAtUtc.Should().Be(Start.AddSeconds(2).UtcDateTime); entry.OccurredAtUtc.Should().Be(batch.ReceivedAtUtc!.Value.UtcDateTime);
        entry.CityFaction.Should().Be(0); host.Current.HasIncompleteContext.Should().BeFalse(); await host.SaveAsync();
        var restarted = Host(dir); await restarted.LoadAsync(Start.AddMinutes(1).UtcDateTime); await restarted.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo([entry]);
        new DashboardSessionService().Apply(snapshot).Fame.Total.Should().Be(0);
    }

    [Test]
    public void GivenItems_UsesDistinctFirstOrderContainerMembershipAndDiscoveredQuantity()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f, 30); Item(f, 31, quantity: 9); Item(f, 32);
        Attach(f, 30, 31); Given(f, new object[] { "31", 31L, (short)30, 31L, 32L }); Given(f, new long[] { 30, 31 });
        var rows = Batches(f).Single().DashboardLoot.Candidates;
        rows.Select(x => x.ObjectId).Should().Equal(31, 30); rows.Select(x => x.ItemQuantity).Should().Equal(9, 2);
    }

    [TestCase("")] [TestCase(" ")]
    public void BodyNames_PreserveWhitespaceAndFirstObjectIdentity(string body)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f, body); Body(f, "replacement"); Item(f); Attach(f, 30); Move(f);
        Batches(f).Length.Should().Be(body.Length == 0 ? 0 : 1);
    }

    [Test]
    public void Moves_RequireByteEnumerableGuidsAndMatchingInteractAndContainer()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f); Attach(f, 30);
        Move(f, interact: Guid.NewGuid()); Move(f, -1); Move(f, 99);
        Request(f, OperationCodes.InventoryMoveItem, new() { [0] = 0, [1] = Container.ToString(), [4] = Interact.ToByteArray() });
        Request(f, OperationCodes.InventoryMoveItem, new() { [0] = 0, [1] = Container.ToByteArray(), [4] = Interact });
        Batches(f).Should().BeEmpty(); Move(f); Batches(f).Should().HaveCount(1);
    }

    [Test]
    public void ChangeCluster_RetainsDedupAndDiscoveryJoinResetsThemAndRetainsContainer()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f); Attach(f, 30); Move(f);
        var at = f.Next(); f.Accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = "2002" }), at, at);
        Move(f); Batches(f).Should().HaveCount(1);
        Join(f); Body(f); Item(f, price: 250_000); Move(f); Batches(f).Should().HaveCount(2);
        Batches(f)[1].DashboardLocation.EnteredAtUtc!.Value.Should().BeAfter(Batches(f)[0].DashboardLocation.EnteredAtUtc!.Value);
    }

    [Test]
    public async Task RecordedIds_AreConsumedBeforeItemValidationAndMainCharacterGate()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f, index: 0); Attach(f, 30); Move(f); Item(f, index: 50); Move(f);
        Batches(f).Should().HaveCount(1);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime); host.Current.Files.Single().Entries.Should().BeEmpty();
        host.Current.HasIncompleteContext.Should().BeFalse();
        using var other = new DashboardStorageFixtures.DirectoryScope(); var gated = Host(other, allowed: _ => false); await gated.LoadAsync(Start.UtcDateTime);
        Join(f, "Bob"); Body(f); Item(f); Move(f);
        await gated.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime, mainTrackingCharacterName: "Alice");
        gated.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty();
    }

    [TestCase(null)] [TestCase(0)] [TestCase(10)]
    public async Task PriceFallback_RequiresExplicitEventTimeProofIncludingProvenZero(long? price)
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f, price: -10_000); Attach(f, 30); Move(f);
        var location = Location(); var provider = new DashboardLootEntryProvider(location.ResolveLootArea, (evt, candidate) =>
        { evt.Player.CharacterName.Should().Be("Alice"); candidate.EstimatedMarketValueInternal.Should().Be(-10_000); return price; });
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, provider); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime);
        host.Current.HasIncompleteContext.Should().Be(price is null);
        var rows = host.Current.Files.Single().Entries;
        if (price.HasValue) rows.Should().ContainSingle().Which.Value.Should().Be(Math.Max(0, price.Value) * 2);
        else rows.Should().BeEmpty();
    }

    [Test]
    public void ChestCorrelation_RequiresOpenedPrimaryLocalGuidAndScansNonlocalOnce()
    {
        var f = new CharacterCaptureFixtures(); Join(f); NewChest(f); Open(f, state: 1); Open(f, player: Guid.NewGuid()); Open(f);
        Batches(f).Should().BeEmpty(); Join(f); NewChest(f); Open(f, state: null); Open(f);
        var row = Batches(f).Should().ContainSingle().Subject;
        row.DashboardLoot.Candidates.Single().UpdatedRarity.Should().Be(3);
        row.AfterDungeonEventSequence.Should().Be(f.Snapshot().DungeonEvents.Single(x => x.ObservedAt == row.ObservedAt
            && x.Kind == TrackingDungeonEventKind.PointOfInterestOpened).Sequence);
    }

    [TestCase(null, null, 0, 1)] [TestCase(null, 2, 0, 3)] [TestCase(null, 2, 4, 4)] [TestCase(0, 3, null, 1)]
    public async Task ChestRarity_UsesUpdateThenCurrentDungeonThenRegistrationThenName(int? updated, int? registered, int? tracked, int expected)
    {
        var f = new CharacterCaptureFixtures(); Join(f); NewChest(f, rarity: registered); Open(f, rarity: updated);
        var location = Location(); var provider = new DashboardLootEntryProvider(location.ResolveLootArea, trackedChestRarity: (_, _) => tracked);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, provider); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime);
        var entry = host.Current.Files.Single().Entries.Should().ContainSingle().Subject;
        entry.TreasureRarity.Should().Be(expected); entry.ValueType.Should().Be(11); entry.Value.Should().Be(1);
        entry.LootAreaEnteredAtUtc.Should().Be(default); entry.LootAreaIndex.Should().Be("1001");
    }

    [Test]
    public async Task MissingDungeonRarity_NeverUsesRegisteredOrNameBeforeProofAndPersistsTheGap()
    {
        var f = new CharacterCaptureFixtures(); Join(f); NewChest(f, rarity: 3); Open(f, rarity: null);
        var location = Location(); using var dir = new DashboardStorageFixtures.DirectoryScope();
        var host = Host(dir, new(location.ResolveLootArea)); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime); host.Current.Files.Single().Entries.Should().BeEmpty();
        host.Current.HasIncompleteContext.Should().BeTrue(); await host.SaveAsync();
        var restart = Host(dir); await restart.LoadAsync(Start.AddMinutes(1).UtcDateTime); restart.Current.HasIncompleteContext.Should().BeTrue();
    }

    [TestCase("STATIC_TEST_POI", 2)] [TestCase("static_TEST_POI", 0)]
    public void StaticRegistration_UsesRawOrdinalPrefixAndSecondaryRarity(string name, int expected)
    {
        var f = new CharacterCaptureFixtures(); Join(f);
        Event(f, EventCodes.NewLootChest, new() { [0] = "20", [3] = name, [23] = 1 }); Open(f);
        Batches(f).Single().DashboardLoot.Candidates.Single().RegisteredRarity.Should().Be(expected);
    }

    [Test]
    public async Task ProviderException_RetriesWholeMultiItemBatchWithoutAdvancingCursor()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f, 30); Item(f, 31, price: 0); Attach(f, 30, 31); Given(f, new long[] { 30, 31 });
        var location = Location(); var fail = true;
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, new(location.ResolveLootArea,
            (_, _) => fail ? throw new InvalidOperationException("fixture") : 20)); await host.LoadAsync(Start.UtcDateTime);
        Func<Task> apply = async () => await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Should().BeEmpty();
        fail = false; await apply(); host.Current.Files.Single().Entries.Select(x => x.Value).Should().Equal(25, 40);
    }

    [Test]
    public async Task MissingAreaClockOrPartialBatch_IsAtomicAndExplicit()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f, 30); Item(f, 31, price: 0); Attach(f, 30, 31); Given(f, new long[] { 30, 31 });
        var location = Location();
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir, new(location.ResolveLootArea)); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime); host.Current.Files.Single().Entries.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
        using var other = new DashboardStorageFixtures.DirectoryScope(); var missingClock = Host(other, new((_, _) => new("1001", 7, null), (_, _) => 1));
        await missingClock.LoadAsync(Start.UtcDateTime); await missingClock.ApplyAsync(f.Snapshot(), Start.AddMinutes(1).UtcDateTime);
        missingClock.Current.Files.Single().Entries.Should().BeEmpty(); missingClock.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public async Task BoundsAndOlderIpc_AreExplicitAndCompatible()
    {
        var f = new CharacterCaptureFixtures(); Join(f); Body(f); Item(f); Attach(f, 30);
        Event(f, EventCodes.AttachItemContainer, new() { [0] = 20L, [1] = Container.ToByteArray(), [3] = new long[32769] }); Move(f);
        Batches(f).Single().DashboardLoot.HasIncompleteEvidence.Should().BeTrue();
        Join(f); Body(f); Item(f); Move(f);
        Batches(f).Should().HaveCount(2).And.OnlyContain(x => x.DashboardLoot.HasIncompleteEvidence);
        Attach(f, 30); Move(f); Batches(f).Last().DashboardLoot.HasIncompleteEvidence.Should().BeFalse();
        var node = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, f.Snapshot())))!;
        foreach (var row in node["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray()) row!.AsObject().Remove("DashboardLoot");
        var snapshot = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!;
        snapshot.SessionEvents.Should().OnlyContain(x => x.DashboardLoot == null);
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var host = Host(dir); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime); host.Current.HasIncompleteContext.Should().BeTrue();
    }
}
