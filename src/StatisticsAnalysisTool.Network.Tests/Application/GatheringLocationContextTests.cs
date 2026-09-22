using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringLocationContextTests
{
    [TestCase("HELLCLUSTER@fixture", GatheringMapType.HellGate)]
    [TestCase("RANDOMDUNGEON@fixture", GatheringMapType.RandomDungeon)]
    [TestCase("CORRUPTEDDUNGEON@fixture", GatheringMapType.CorruptedDungeon)]
    [TestCase("ISLAND@fixture", GatheringMapType.Island)]
    [TestCase("HIDEOUT@fixture", GatheringMapType.Hideout)]
    [TestCase("EXPEDITION@fixture", GatheringMapType.Expedition)]
    [TestCase("ARENA@fixture", GatheringMapType.Arena)]
    [TestCase("MISTSDUNGEON@fixture", GatheringMapType.MistsDungeon)]
    [TestCase("MISTS@fixture", GatheringMapType.Mists)]
    [TestCase("HELLDUNGEON@fixture", GatheringMapType.AbyssalDepths)]
    [TestCase("DRAGONAREA@fixture", GatheringMapType.DragonArea)]
    public void Classifier_UsesCurrentWindowsSpecialMapOrder(string index, GatheringMapType expected)
        => GatheringLocationClassifier.ClassifyMap(index, "DUNGEON_BLACK_6").Should().Be(expected);
    [TestCase("DUNGEON_SAFEAREA")]
    [TestCase("DUNGEON_YELLOW")]
    [TestCase("DUNGEON_RED")]
    [TestCase("DUNGEON_BLACK_1")]
    [TestCase("DUNGEON_BLACK_2")]
    [TestCase("DUNGEON_BLACK_3")]
    [TestCase("DUNGEON_BLACK_4")]
    [TestCase("DUNGEON_BLACK_5")]
    [TestCase("DUNGEON_BLACK_6")]
    public void Classifier_UsesExactCurrentStaticCatalogTypes(string type)
    {
        GatheringLocationClassifier.ClassifyMap("STATIC", type).Should().Be(GatheringMapType.StaticDungeon);
        GatheringLocationClassifier.ClassifyMap("STATIC", type.ToLowerInvariant()).Should().Be(GatheringMapType.Unknown);
    }
    [Test]
    public void Capture_RawChangeContextIsFrozenAtCompletionAndUnknownJoinsRetainPriorMapType()
    {
        var fixture = new CharacterCaptureFixtures();
        fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster, new() { [0] = "ISLAND@owner", [2] = "Island" }), Start);
        fixture.Join(map: "1001"); fixture.Join(map: "1002"); fixture.Harvest();
        var first = fixture.Snapshot().GatheringEvents.Single();
        GatheringLocationClassifier.Resolve(first.Location, _ => null).Should().Be(GatheringMapType.Island);
        fixture.Accumulator.Add(new ResponsePacket((short) OperationCodes.ChangeCluster, new() { [0] = "1003" }), Start);
        fixture.Join(map: "1003"); fixture.Harvest();
        var second = fixture.Snapshot().GatheringEvents.Last();
        GatheringLocationClassifier.Resolve(second.Location, _ => null).Should().Be(GatheringMapType.Unknown);
        second.Location.InstanceName.Should().BeNull(); first.Location.InstanceName.Should().Be("Island");
        first.Location.ClusterIndex.Should().Be("1002"); second.Location.ClusterIndex.Should().Be("1003");
    }
    [Test]
    public void Capture_BoundedJoinFoldReportsLostTypeUntilAnotherKnownJoinRestoresIt()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join(map: "ISLAND@owner");
        for (var i = 0; i < 256; i++) fixture.Join(map: "1001"); fixture.Harvest();
        var first = fixture.Snapshot().GatheringEvents.Single();
        first.Location.JoinedMapIndexes.Should().HaveCount(256); first.Location.LostEarlierJoinContext.Should().BeTrue();
        GatheringLocationClassifier.Resolve(first.Location, _ => null).Should().BeNull();
        fixture.Join(map: "DRAGONAREA@fixture"); fixture.Harvest();
        GatheringLocationClassifier.Resolve(fixture.Snapshot().GatheringEvents.Last().Location, _ => null)
            .Should().Be(GatheringMapType.DragonArea);
    }
    [Test]
    public void Capture_FishingUsesStartReceiptForRowAndFinishReceiptForRetention()
    {
        var fixture = new CharacterCaptureFixtures(); fixture.Join();
        fixture.Accumulator.Add(new RequestPacket((short) OperationCodes.FishingStart, new() { [0] = 700L, [2] = 99 }), Start.AddHours(-1), Start);
        fixture.CompleteFish();
        var fish = fixture.Snapshot().GatheringEvents.Single();
        fish.GatheredAt.Should().Be(Start.AddHours(-1)); fish.RowTimestampUtc.Should().Be(Start);
        fish.CompletedAtUtc.Should().Be(fish.CompletedAt); fish.CompletedAtUtc.Should().BeAfter(Start);
    }
}
