using System.Reflection;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Dungeon;

namespace StatisticsAnalysisTool.UnitTests.GameFileData;

[TestFixture]
public sealed class MistsDataTests
{
    [SetUp]
    public void SetUp()
    {
        SetCatalog(new MistsCatalog(
        [
            new MistsCatalogEntry(
                "MISTS_TEST",
                "FIRST_POOL",
                "6",
                "FOREST"),
            new MistsCatalogEntry(
                "MISTS_TEST",
                "SECOND_POOL",
                "8",
                "STEPPE")
        ]));
    }

    [TearDown]
    public void TearDown()
    {
        SetCatalog(MistsCatalog.Empty);
    }

    [Test]
    public void Get_WithExactId_ReturnsFirstFlattenedMap()
    {
        var result = MistsData.Get("MISTS_TEST");

        result.TemplatePool.Should().Be("FIRST_POOL");
        result.ClusterTier.Should().Be("6");
        result.SubBiome.Should().Be("FOREST");
    }

    [Test]
    public void Get_WithDifferentCase_ReturnsEmptyWindowsModel()
    {
        var result = MistsData.Get("mists_test");

        result.Id.Should().BeNull();
    }

    [Test]
    public void GetTier_PreservesWindowsTierBehavior()
    {
        MistsData.GetTier("MISTS_TEST").Should().Be(6);
        MistsData.GetTier("missing").Should().Be(0);
    }

    private static void SetCatalog(MistsCatalog catalog)
    {
        var field = typeof(MistsData).GetField(
            "_catalog",
            BindingFlags.NonPublic | BindingFlags.Static);
        field!.SetValue(null, catalog);
    }
}
