using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CraftingMetadataCatalogTests
{
    [Test]
    public async Task CraftingCatalog_FlattensRawAndMatchesExactLocations()
    {
        await using var stream = JsonStream(ValidRawCraftingModifiers);

        var catalog = await CraftingModifierCatalog.LoadAsync(stream);
        var world = new WorldCatalog(
        [
            new WorldCatalogEntry(
                "3003",
                "Bridgewatch",
                "PLAYERCITY_SAFEAREA",
                "CITY",
                "true",
                string.Empty,
                [])
        ]);

        var results = catalog.GetCraftingLocations(["bow"], world);

        catalog.Count.Should().Be(2);
        results.Should().ContainSingle(result =>
            result.ClusterId == "3003");
        var bridgewatch = results.Single(result =>
            result.ClusterId == "3003");
        bridgewatch.DisplayName.Should().Be("Bridgewatch");
        bridgewatch.BaseCraftingBonusPercent.Should().Be(18m);
        bridgewatch.MatchingModifierPercent.Should().Be(15m);
        bridgewatch.TotalProductionBonusPercent.Should().Be(33m);
    }

    [Test]
    public async Task CraftingCatalog_ExpandsOutlandsTemplateAndSortsLikeWindows()
    {
        await using var stream = JsonStream(ValidRawCraftingModifiers);
        var catalog = await CraftingModifierCatalog.LoadAsync(stream);
        var world = new WorldCatalog(
        [
            new WorldCatalogEntry(
                "OUT-1",
                "Outlands",
                "OPENPVP_BLACK",
                "T5_FR_OUT_Q2",
                "true",
                string.Empty,
                []),
            new WorldCatalogEntry(
                "3003",
                "Bridgewatch",
                "PLAYERCITY_SAFEAREA",
                "CITY",
                "true",
                string.Empty,
                [])
        ]);

        var results = catalog.GetCraftingLocations(["BOW"], world);

        results.Select(result => result.ClusterId).Should().Equal(
            "3003",
            "OUT-1");
        results[1].BaseCraftingBonusPercent.Should().Be(0m);
        results[1].MatchingModifierPercent.Should().Be(6m);
    }

    [TestCase(0, false, 0)]
    [TestCase(-10, false, 0)]
    [TestCase(15, false, 13.04)]
    [TestCase(15, true, 42.53)]
    public void ExpectedReturnRate_MatchesWindowsFormula(
        double bonus,
        bool focus,
        double expected)
    {
        CraftingModifierCatalog.GetExpectedReturnRatePercent(
                (decimal) bonus,
                focus)
            .Should().Be((decimal) expected);
    }

    [Test]
    public async Task CraftingWindowsCache_RoundTripsExactAttributeShape()
    {
        var directory = CreateTestDirectory();
        try
        {
            await using var stream = JsonStream(ValidRawCraftingModifiers);
            var original = await CraftingModifierCatalog.LoadAsync(stream);
            var path = Path.Combine(
                directory,
                "craftingmodifiers-modified.json");

            await original.SaveWindowsCacheAsync(path);
            var reloaded = await CraftingModifierCatalog.LoadAsync(path);

            reloaded.Locations.Should().BeEquivalentTo(
                original.Locations,
                options => options.WithStrictOrdering());
            var json = await File.ReadAllTextAsync(path);
            json.Should().Contain("\"@clusterid\": \"3003\"");
            json.Should().Contain("\"craftingmodifier\"");
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task HideoutCatalog_ParsesOrdersAndConvertsBonuses()
    {
        await using var stream = JsonStream(ValidRawHideouts);

        var catalog = await HideoutPowerLevelCatalog.LoadAsync(stream);

        catalog.Count.Should().Be(3);
        catalog.CraftingPowerLevels.Select(level => level.ParsedLevel)
            .Should().Equal(1, 2);
        catalog.CraftingPowerLevels[0].GeneralistBonusPercent
            .Should().Be(0m);
        catalog.CraftingPowerLevels[1].GeneralistBonusPercent
            .Should().Be(6m);
        catalog.CraftingPowerLevels[1].SpecialistBonusPercent
            .Should().Be(3.75m);
    }

    [Test]
    public async Task HideoutWindowsCache_RoundTripsConsumedFields()
    {
        var directory = CreateTestDirectory();
        try
        {
            await using var stream = JsonStream(ValidRawHideouts);
            var original = await HideoutPowerLevelCatalog.LoadAsync(stream);
            var path = Path.Combine(directory, "hideouts-modified.json");

            await original.SaveWindowsCacheAsync(path);
            var reloaded = await HideoutPowerLevelCatalog.LoadAsync(path);

            reloaded.PowerLevels.Should().Equal(original.PowerLevels);
            var json = await File.ReadAllTextAsync(path);
            json.Should().Contain("\"@level\": \"2\"");
            json.Should().Contain(
                "\"@generalistcraftingbonus\": \"0.06\"");
            json.Should().NotContain("@powerpointspool");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("""{ "craftingmodifiers": { "craftinglocation": [] } }""")]
    [TestCase("""[{ "@clusterid": "", "@continent": "" }]""")]
    public async Task CraftingCatalog_RejectsUnusableData(string json)
    {
        await using var stream = JsonStream(json);

        var action = async () =>
            await CraftingModifierCatalog.LoadAsync(stream);

        await action.Should().ThrowAsync<InvalidDataException>();
    }

    [TestCase("""{ "hideouts": { "hideout": { "powerlevels": { "powerlevel": [] } } } }""")]
    [TestCase("""[{ "@level": "" }]""")]
    public async Task HideoutCatalog_RejectsUnusableData(string json)
    {
        await using var stream = JsonStream(json);

        var action = async () =>
            await HideoutPowerLevelCatalog.LoadAsync(stream);

        await action.Should().ThrowAsync<InvalidDataException>();
    }

    internal const string ValidRawCraftingModifiers =
        """
        {
          "craftingmodifiers": {
            "craftinglocation": [
              {
                "@clusterid": "3003",
                "craftingbonus": {
                  "@value": "0.18",
                  "@islandvalue": "0"
                },
                "refiningbonus": {
                  "@value": "0.18",
                  "@islandvalue": "0"
                },
                "craftingmodifier": [
                  { "@name": "bow", "@value": "0.15" },
                  { "@name": "sword", "@value": "0.10" }
                ]
              },
              {
                "@continent": "OUTLANDS",
                "@biome": "FOREST",
                "@clusterquality": "Q2",
                "refiningbonus": { "@value": "0.15" },
                "craftingmodifier": {
                  "@name": "bow",
                  "@value": "0.06"
                }
              }
            ]
          }
        }
        """;

    internal const string ValidRawHideouts =
        """
        {
          "hideouts": {
            "hideout": {
              "powerlevels": {
                "powerlevel": [
                  {
                    "@level": "2",
                    "@generalistcraftingbonus": "0.06",
                    "@specialistcraftingbonus": "0.0375"
                  },
                  { "@level": "1" },
                  {
                    "@level": "10",
                    "@generalistcraftingbonus": "0.50",
                    "@specialistcraftingbonus": "0.50"
                  }
                ]
              }
            }
          }
        }
        """;

    private static MemoryStream JsonStream(string json)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(json));
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"crafting-metadata-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
