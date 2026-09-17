using System.Globalization;
using System.Text;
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
public class DashboardLocationEvidenceTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static DashboardWorldCatalog Catalog(params DashboardWorldEntry[] extra)
        => new(new DashboardWorldEntry[] { new("1001", "Forest", "OPENWORLD_BLACK"),
            new("2002", "Plain", "OPENWORLD_YELLOW"), new("STATIC", "Crypt", "DUNGEON_BLACK_6") }.Concat(extra));
    private static DashboardLocationEvidenceProvider Provider(DashboardWorldCatalog? catalog = null,
        Func<TrackingSessionEvent, int?>? active = null, Func<string, string>? translate = null)
        => new(catalog ?? Catalog(), English, translate ?? (key => key), active);
    private static void Change(CharacterCaptureFixtures fixture, string? map, string? instance = null)
        => fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster,
            new() { [0] = map!, [2] = instance! }), fixture.Next());
    private static void Join(CharacterCaptureFixtures fixture, string? map, string? primary = null, string? secondary = null)
    {
        fixture.Accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new()
        { [0] = 100L, [1] = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931").ToByteArray(), [2] = "Alice",
            [8] = map!, [65] = primary!, [66] = secondary! }), fixture.Next());
    }
    private static TrackingSessionEvent Value(CharacterCaptureFixtures fixture)
    {
        fixture.Value(); return fixture.Snapshot().SessionEvents.Last();
    }
    private static DashboardStatisticContext? Context(TrackingSessionEvent value, DashboardLocationEvidenceProvider? provider = null)
        => new DashboardEntryContextResolver((provider ?? Provider()).Resolve).Resolve(value);
    private static TrackingPacketSnapshot RoundTrip(TrackingPacketSnapshot snapshot)
        => CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot))).Update!.Snapshot!;

    [TestCase("TUNNEL_BLACK_LOW", 5)] [TestCase("TUNNEL_BLACK_MEDIUM", 5)] [TestCase("TUNNEL_BLACK_HIGH", 5)]
    [TestCase("TUNNEL_LOW", 5)] [TestCase("TUNNEL_MEDIUM", 5)] [TestCase("TUNNEL_HIGH", 5)]
    [TestCase("TUNNEL_DEEP", 5)] [TestCase("TUNNEL_ROYAL", 5)] [TestCase("TUNNEL_HIDEOUT", 5)]
    [TestCase("TUNNEL_OTHER_BLACK", 4)] [TestCase("TUNNEL", 0)]
    [TestCase("SAFEAREA_BLACK", 1)] [TestCase("HIDEOUT", 1)] [TestCase(" HIDEOUT ", 0)]
    [TestCase("PLAYERCITY_YELLOW", 1)] [TestCase("ISLAND_BLACK", 6)] [TestCase("YELLOW_RED", 2)]
    [TestCase("RED_BLACK", 3)] [TestCase("BLACK_MISTS", 4)] [TestCase("MISTS", 7)]
    [TestCase("mists", 7)] [TestCase("DUNGEON", 0)] [TestCase("", 0)] [TestCase(null, 0)]
    public void ClusterModes_PreserveCurrentClusterInfoPrecedence(string? type, int expected)
        => DashboardWorldRules.ClusterMode(type, English).Should().Be(expected);

    [TestCase("HD_SHRINE_WRATH_BUFF_SOLO_", 9)] [TestCase("CORRUPTED_STATIC_SOLO_", 5)]
    [TestCase("STATIC_AVALON", 11)] [TestCase("HELL_SOLO_", 4)] [TestCase("HELLGATE", 4)]
    [TestCase("A_SOLO_VETERAN_AVALON", 1)] [TestCase("GENERAL_SHRINE_COMBAT_BUFF", 1)]
    [TestCase("A_VETERAN_AVALON", 2)] [TestCase("A_HALLOWEEN_AVALON", 2)] [TestCase("AVALON", 3)]
    [TestCase("a_solo_", 0)] [TestCase("_SOLO", 0)] [TestCase("HALLOWEEN", 0)]
    [TestCase("", 0)] [TestCase(null, 0)]
    public void DungeonNames_ExecuteTheUnmodifiedCurrentWindowsClassifier(string? name, int expected)
    {
        DashboardWorldRules.DungeonMode(name).Should().Be(expected);
        ((int) StatisticsAnalysisTool.Dungeon.DungeonData.GetDungeonMode(name)).Should().Be(expected);
    }

    [Test]
    public void DungeonNameSequence_StopsAtTheFirstRecognizedNonRandomMode()
    {
        string[] names = ["unknown", "STATIC_CRYPT", "T8_SOLO_ENTRANCE"];
        DashboardWorldRules.DungeonMode(names).Should().Be(11);
        DashboardWorldRules.DungeonMode(names).Should().Be((int) StatisticsAnalysisTool.Dungeon.DungeonData.GetDungeonMode(names));
        DashboardEntryContextResolver.ResolveDungeonMode(1, () => 0, () => DashboardWorldRules.DungeonMode(names)).Should().Be(0);
        DashboardWorldRules.DungeonMode((string?[]?) null).Should().Be(0);
    }

    [Test]
    public async Task Catalog_PreservesExactFirstMatchRawWhitespaceCaseAndNullVersusEmpty()
    {
        const string rows = """
            [ { "@id":"Exact", "@displayname":" Name ", "@type":"" },
              { "@id":"Exact", "@displayname":"ignored", "@type":"BLACK" },
              { "@id":"exact", "@displayname":"different", "@type":"YELLOW" },
              { "@id":" padded ", "@displayname":null, "@type":" RED " } ]
            """;
        foreach (var json in new[] { rows, "{\"world\":{\"clusters\":{\"cluster\":" + rows + "}}}" })
        {
            await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            var catalog = await DashboardWorldCatalog.LoadAsync(stream);
            catalog.Find("Exact")!.UniqueName.Should().Be(" Name "); catalog.Find("Exact")!.Type.Should().BeEmpty();
            catalog.Find("exact")!.Type.Should().Be("YELLOW"); catalog.Find("EXACT").Should().BeNull();
            catalog.Find("padded").Should().BeNull(); catalog.Find(" padded ")!.UniqueName.Should().BeNull();
            catalog.WorldType(" padded ").Should().Be(" RED ");
            catalog.WorldType("@@RANDOMDUNGEON@id").Should().Be("RANDOMDUNGEON");
        }
        await using var singleton = new MemoryStream(Encoding.UTF8.GetBytes("{\"world\":{\"clusters\":{\"cluster\":{\"@id\":\"one\"}}}}"));
        (await DashboardWorldCatalog.LoadAsync(singleton)).Find("one").Should().NotBeNull();
    }

    [TestCase("{}")] [TestCase("{\"world\":false}")] [TestCase("{\"world\":{\"clusters\":[]}}")]
    [TestCase("[null]")] [TestCase("[{\"@id\":123}]")]
    public async Task Catalog_RejectsUnvalidatedShapes(string json)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        await ((Func<Task>)(async () => await DashboardWorldCatalog.LoadAsync(stream))).Should().ThrowAsync<System.Text.Json.JsonException>();
    }

    [Test]
    public void Catalog_DynamicNameFallbackUsesTheExactSecondSegmentAndTranslation()
    {
        var catalog = Catalog(new("a", "prefix@RANDOMDUNGEON@guid", null), new("b", "@AVALON@guid", null));
        catalog.UniqueNameOrDefault("a", English, key => "translated:" + key).Should().Be("translated:DUNGEON");
        catalog.UniqueNameOrDefault("b", English, key => "translated:" + key).Should().Be("translated:UNKNOWN");
        catalog.UniqueNameOrDefault("@RANDOMDUNGEON@guid", English, key => key).Should().Be("DUNGEON");
        catalog.UniqueNameOrDefault("RANDOMDUNGEON@guid", English, key => key).Should().Be("UNKNOWN");
        Catalog(new DashboardWorldEntry(null, "null index name", "BLACK")).Find(null)!.UniqueName.Should().Be("null index name");
    }

    [Test]
    public void ChangeCluster_UpdatesMapBeforeJoinAndRetainsPreviousClusterMode()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001"); Join(fixture, "1001");
        var first = Value(fixture); Context(first).Should().Be(new DashboardStatisticContext(0, 0, 4));
        Change(fixture, "@RANDOMDUNGEON@id", "T8_SOLO_ENTRANCE");
        var between = Value(fixture); between.Zone.MapIndex.Should().Be("1001");
        between.DashboardLocation.Index.Should().BeNull(); between.DashboardLocation.SourceFromJoin.Should().BeFalse();
        Context(between, Provider(active: _ => 0)).Should().Be(new DashboardStatisticContext(1, 1, 4));
        Join(fixture, "@RANDOMDUNGEON@id", "2002");
        Context(Value(fixture), Provider(active: _ => 0)).Should().Be(new DashboardStatisticContext(1, 0, 0));
        Context(first).Should().Be(new DashboardStatisticContext(0, 0, 4)); // later changes do not replace earlier context
    }

    [Test]
    public void Join_FoldsKnownMapTypesAndPreservesUnknownJoinsUntilChangeCluster()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "@ISLAND@owner");
        Join(fixture, "1001"); Join(fixture, "2002");
        Context(Value(fixture)).Should().Be(new DashboardStatisticContext(4, 0, 2));
        Change(fixture, "1001"); Context(Value(fixture)).Should().Be(new DashboardStatisticContext(0, 0, 2));
        Join(fixture, "1001"); Context(Value(fixture)).Should().Be(new DashboardStatisticContext(0, 0, 4));
        Change(fixture, "STATIC"); // ChangeCluster's non-dynamic form itself has Unknown map type.
        Context(Value(fixture)).Should().Be(new DashboardStatisticContext(0, 0, 4));
        Join(fixture, "STATIC", "1001", "2002"); Context(Value(fixture)).Should().Be(new DashboardStatisticContext(12, 0, 4));
    }

    [TestCase("DUNGEON_SAFEAREA", 1)] [TestCase("DUNGEON_YELLOW", 2)] [TestCase("DUNGEON_RED", 3)]
    [TestCase("DUNGEON_BLACK_1", 4)] [TestCase("DUNGEON_BLACK_2", 4)] [TestCase("DUNGEON_BLACK_3", 4)]
    [TestCase("DUNGEON_BLACK_4", 4)] [TestCase("DUNGEON_BLACK_5", 4)] [TestCase("DUNGEON_BLACK_6", 4)]
    public void StaticDungeon_UsesExactCatalogTypeAndKeepsUnknownDashboardDungeonMode(string type, int cluster)
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "STATIC"); Join(fixture, "STATIC", "1001", "2002");
        var catalog = new DashboardWorldCatalog([new("STATIC", "Crypt", type)]);
        Context(Value(fixture), Provider(catalog)).Should().Be(new DashboardStatisticContext(12, 0, cluster));
    }

    [Test]
    public void ClusterSource_PrefersEmptyOwnTypeOverParentAndRetainsBothRawParents()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "STATIC"); Join(fixture, "STATIC", "1001", "2002");
        var catalog = Catalog(new("NO_TYPE", null, null), new("EMPTY_TYPE", null, ""));
        Join(fixture, "NO_TYPE", "1001", "2002"); Context(Value(fixture), Provider(catalog))!.ClusterMode.Should().Be(4);
        Join(fixture, "EMPTY_TYPE", "1001", "2002"); Context(Value(fixture), Provider(catalog))!.ClusterMode.Should().Be(0);
        Value(fixture).DashboardLocation.ClusterModeSource.Parents.Should().Be(new TrackingJoinParentClusters("1001", "2002"));
    }

    [TestCase("@DRAGONAREA@id", 11, 10)] [TestCase("@MISTS@id", 8, 7)]
    [TestCase("@MISTSDUNGEON@id", 9, 8)] [TestCase("@HELLDUNGEON@id", 10, 9)]
    [TestCase("@EXPEDITION@id", 6, 6)] [TestCase("@HELLCLUSTER@id", 2, 4)]
    [TestCase("@CORRUPTEDDUNGEON@id", 3, 5)] [TestCase("@ARENA@id", 7, 0)]
    public void SpecialMaps_DoNotRequireOrInvokeRandomDungeonRuntime(string map, int type, int mode)
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, map); Join(fixture, map);
        Context(Value(fixture), Provider(active: _ => throw new InvalidOperationException("unneeded")))!
            .Should().Be(new DashboardStatisticContext(type, mode, type is 8 or 9 ? 7 : 0));
    }

    [Test]
    public void MissingBaselineOrBoundedJoinLoss_RemainsMissingUntilARecognizedJoinRestoresMapProof()
    {
        var fixture = new CharacterCaptureFixtures(); Join(fixture, "1001");
        Context(Value(fixture)).Should().BeNull();
        Change(fixture, "1001"); Join(fixture, "@ISLAND@owner");
        for (var index = 0; index < 256; index++) Join(fixture, "1001");
        var lost = Value(fixture); lost.DashboardLocation.JoinedMapIndexes.Should().HaveCount(256);
        lost.DashboardLocation.LostEarlierJoinContext.Should().BeTrue(); Context(lost).Should().BeNull();
        Join(fixture, "@DRAGONAREA@id"); Context(Value(fixture))!.MapType.Should().Be(11);
        Context(lost).Should().BeNull();
        Change(fixture, "1001"); Context(Value(fixture))!.MapType.Should().Be(0);
    }

    [Test]
    public void EmptyJoinIndex_RetainsEffectiveIndexForTypeAndClusterLookup()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001"); Join(fixture, "STATIC"); Join(fixture, " ");
        var value = Value(fixture); value.DashboardLocation.Index.Should().Be("STATIC");
        value.DashboardLocation.JoinedMapIndexes.Should().Equal("STATIC", "STATIC");
        Context(value).Should().Be(new DashboardStatisticContext(12, 0, 4));
    }

    [Test]
    public void RandomDungeon_RequiresExplicitActiveModeAndUsesExactEventRichWatermark()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "@RANDOMDUNGEON@id"); Join(fixture, "@RANDOMDUNGEON@id", "1001");
        var before = Value(fixture); before.AfterDungeonEventSequence.Should().Be(0);
        fixture.Accumulator.Add(new EventPacket((short) EventCodes.NewShrine,
            new() { [0] = 50L, [3] = "GENERAL_SHRINE_COMBAT_BUFF" }), fixture.Next());
        var after = Value(fixture); after.AfterDungeonEventSequence.Should().Be(1);
        Context(before).Should().BeNull(); Context(after).Should().BeNull();
        var provider = Provider(active: value => value.AfterDungeonEventSequence == 0 ? 0 : 1);
        Context(before, provider)!.DungeonMode.Should().Be(0); Context(after, provider)!.DungeonMode.Should().Be(1);
        var replayed = RoundTrip(fixture.Snapshot()).SessionEvents.Where(x => x.Kind == TrackingSessionEventKind.ValueGained).ToArray();
        replayed.Select(x => Context(x, provider)!.DungeonMode).Should().Equal(0, 1);
        Context(after with { AfterDungeonEventSequence = null }, provider).Should().BeNull();
        Context(after, Provider(active: _ => 99)).Should().BeNull();
        Context(after, Provider(active: _ => 2, translate: _ => throw new Exception("unused name fallback")))!.DungeonMode.Should().Be(2);
        Context(before, provider)!.DungeonMode.Should().Be(0);
    }

    [Test]
    public void RandomFallback_UsesSourceBeforeMapAndRawCatalogNameBeforeTranslatedName()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "@RANDOMDUNGEON@id");
        Join(fixture, "@RANDOMDUNGEON@id", "T8_VETERAN_SOURCE");
        var value = Value(fixture);
        var catalog = Catalog(new DashboardWorldEntry("@RANDOMDUNGEON@id", "_SOLO_RAW", null));
        Context(value, Provider(catalog, _ => 0))!.DungeonMode.Should().Be(2);
        Join(fixture, "@RANDOMDUNGEON@id", "STATIC_SOURCE");
        Context(Value(fixture), Provider(catalog, _ => 0))!.DungeonMode.Should().Be(0);
        Join(fixture, "@RANDOMDUNGEON@id", "1001");
        Context(Value(fixture), Provider(catalog, _ => 0))!.DungeonMode.Should().Be(1);
        Context(Value(fixture), Provider(active: _ => 0, translate: _ => "AVALON translated"))!.DungeonMode.Should().Be(3);
    }

    [Test]
    public void ExplicitCulture_PreservesWindowsUppercasingWithoutChangingAmbientCulture()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "@island@owner"); Join(fixture, "@island@owner");
        var value = Value(fixture); var culture = (CultureInfo) CultureInfo.GetCultureInfo("tr-TR").Clone();
        var provider = new DashboardLocationEvidenceProvider(Catalog(), culture, key => key);
        culture.NumberFormat.NumberDecimalSeparator = "!";
        Context(value, provider).Should().Be(new DashboardStatisticContext(0, 0, 0));
        Context(value).Should().Be(new DashboardStatisticContext(4, 0, 6));
    }

    [Test]
    public void RawContext_RequiresObservedJoinClusterModeAndOwnsItsBoundedArray()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001");
        var initial = Value(fixture); initial.DashboardLocation.ClusterModeSource.Should().BeNull(); Context(initial).Should().BeNull();
        Join(fixture, "1001"); var first = Value(fixture);
        var editable = (IList<string>) first.DashboardLocation.JoinedMapIndexes;
        ((Action)(() => editable[0] = "STATIC")).Should().Throw<NotSupportedException>();
        Join(fixture, "2002"); Context(first).Should().Be(new DashboardStatisticContext(0, 0, 4));
        Context(first with { DashboardLocation = first.DashboardLocation with { JoinedMapIndexes = new string[257] } }).Should().BeNull();
    }

    [Test]
    public void HideoutChange_UsesDynamicMapSourceWhileClusterModeStillBelongsToThePreviousJoin()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001"); Join(fixture, "1001");
        Change(fixture, "@HIDEOUT@2002@owner", "House"); var first = Value(fixture);
        Context(first).Should().Be(new DashboardStatisticContext(5, 0, 4));
        Join(fixture, "2002"); Context(Value(fixture)).Should().Be(new DashboardStatisticContext(5, 0, 2));
        first.DashboardLocation.InstanceName.Should().Be("House");
        Change(fixture, "1001"); var next = Value(fixture); next.DashboardLocation.InstanceName.Should().BeNull();
        first.DashboardLocation.InstanceName.Should().Be("House");
    }

    [Test]
    public void RequestPackets_DoNotApplyResponseOnlyMapChanges()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001"); Join(fixture, "1001");
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.ChangeCluster, new() { [0] = "@ISLAND@owner" }), fixture.Next());
        Context(Value(fixture)).Should().Be(new DashboardStatisticContext(0, 0, 4));
    }

    [Test]
    public async Task FrozenIpcContext_PreservesEarlierValuesThroughCharacterSwitchSaveAndRestart()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001"); Join(fixture, "1001"); Value(fixture);
        Change(fixture, "@DRAGONAREA@id"); fixture.Join("Bob", map: "@DRAGONAREA@id"); Value(fixture);
        var snapshot = RoundTrip(fixture.Snapshot());
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var resolver = new DashboardEntryContextResolver(Provider().Resolve);
        var store = new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe);
        var host = new DashboardSessionHost(store, resolver.Resolve); await host.LoadAsync(Start.UtcDateTime);
        await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime); await host.SaveAsync();
        var entries = host.Current.Files.SelectMany(x => x.Entries).ToArray();
        entries.Select(x => (x.MapType, x.DungeonMode, x.ClusterMode)).Should().Equal((0, 0, 4), (11, 10, 0));
        host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = new DashboardSessionHost(store, resolver.Resolve); await restarted.LoadAsync(Start.AddMinutes(1).UtcDateTime);
        await restarted.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo(entries);
    }

    [Test]
    public async Task LegacyMissingRawContext_IsSkippedExplicitlyWithoutLatestZoneSubstitution()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "1001"); Join(fixture, "1001"); Value(fixture);
        var json = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1,
            new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, fixture.Snapshot())))!;
        foreach (var row in json["Update"]!["Snapshot"]!["SessionEvents"]!.AsArray())
        { row!.AsObject().Remove("DashboardLocation"); row.AsObject().Remove("AfterDungeonEventSequence"); }
        var snapshot = CaptureIpcProtocol.Deserialize(json.ToJsonString()).Update!.Snapshot!;
        var value = snapshot.SessionEvents.Last(); value.DashboardLocation.Should().BeNull(); value.AfterDungeonEventSequence.Should().BeNull();
        Context(value).Should().BeNull();
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var host = new DashboardSessionHost(new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe), new DashboardEntryContextResolver(Provider().Resolve).Resolve);
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(snapshot, Start.AddMinutes(1).UtcDateTime);
        host.Current.HasIncompleteContext.Should().BeTrue(); host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty();
    }

    [Test]
    public async Task ActiveRuntimeFailure_KeepsHostCandidateRetryable()
    {
        var fixture = new CharacterCaptureFixtures(); Change(fixture, "@RANDOMDUNGEON@id"); Join(fixture, "@RANDOMDUNGEON@id"); Value(fixture);
        var fail = true; var provider = Provider(active: _ => fail ? throw new InvalidOperationException("fixture evidence") : 3);
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var host = new DashboardSessionHost(new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe), new DashboardEntryContextResolver(provider.Resolve).Resolve);
        await host.LoadAsync(Start.UtcDateTime);
        await ((Func<Task>)(() => host.ApplyAsync(fixture.Snapshot(), Start.AddMinutes(1).UtcDateTime))).Should().ThrowAsync<InvalidOperationException>();
        host.Current.Files.Should().BeEmpty(); fail = false; await host.ApplyAsync(fixture.Snapshot(), Start.AddMinutes(1).UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().ContainSingle().Which.DungeonMode.Should().Be(3);
    }
}
