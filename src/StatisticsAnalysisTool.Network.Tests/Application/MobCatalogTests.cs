using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class MobCatalogTests
{
    [Test]
    public async Task LoadAsync_ReadsRawSchemaAndPreservesWindowsIndexRules()
    {
        await using var stream = JsonStream(RawMobCatalog);

        var catalog = await MobCatalog.LoadAsync(stream);

        catalog.Count.Should().Be(7);
        catalog.GetByInGameIndexOrDefault(15).Should().BeNull();
        catalog.GetByInGameIndexOrDefault(16)!.UniqueName
            .Should().Be("T6_MOB_RD_MORGANA_SOLDIER");
        catalog.GetTierByInGameIndex(16).Should().Be(6);
        catalog.GetRandomDungeonTierByInGameIndex(16).Should().Be(6);
        catalog.GetRandomDungeonTierByInGameIndex(18).Should().Be(-1);
        catalog.GetRandomDungeonLevelByInGameIndex(16, 1328 * 1.35)
            .Should().Be(2);
        catalog.GetRandomDungeonLevelByInGameIndex(16, 1328 * 1.2 * 1.15, zoneHitPointsFactor: 1.2)
            .Should().Be(1);
        catalog.GetLevelByInGameIndex(16, 1328 * 1.41)
            .Should().Be(3);
        catalog.GetByHitPointsMaxOrDefault(923)!.UniqueName
            .Should().Be("T5_MOB_RD_UNDEAD_MAGE");
        catalog.GetFactions().Should().Equal("MORGANA", "UNDEAD");
    }

    [Test]
    public async Task LoadAsync_EnrichesOnlyUnambiguousVisualIdentity()
    {
        await using var stream = JsonStream(RawMobCatalog);

        var catalog = await MobCatalog.LoadAsync(stream);

        catalog.GetByUniqueNameOrDefault(
                "T5_MOB_RD_UNDEAD_MAGE")!
            .NameLocatag.Should().Be("@MOB_UNDEAD_MAGE");
        catalog.GetByUniqueNameOrDefault(
                "T4_MOB_UNDEAD_AMBIGUOUS")!
            .NameLocatag.Should().BeEmpty();
        catalog.ResolveLocalizedName(
                catalog.GetByUniqueNameOrDefault(
                    "T5_MOB_RD_UNDEAD_MAGE"),
                key => key == "@MOB_UNDEAD_MAGE"
                    ? "Undead Mage"
                    : key)
            .Should().Be("Undead Mage");
        catalog.ResolveLocalizedName(
                catalog.GetByUniqueNameOrDefault(
                    "T6_MOB_RD_MORGANA_SOLDIER"),
                key => key == "@MOB_T6_MOB_RD_MORGANA_SOLDIER"
                    ? "Morgana Soldier"
                    : key)
            .Should().Be("Morgana Soldier");
        MobCatalog.NormalizeAvatarFileName("MORGANASOLDIER1")
            .Should().Be("MORGANASOLDIER1.png");
        MobCatalog.NormalizeAvatarFileName("already.PNG")
            .Should().Be("already.PNG");
    }

    [Test]
    public async Task WindowsCache_RoundTripsEnrichedFlatSchema()
    {
        var directory = CreateTestDirectory();
        try
        {
            await using var stream = JsonStream(RawMobCatalog);
            var original = await MobCatalog.LoadAsync(stream);
            var path = Path.Combine(directory, "mobs-modified.json");

            await original.SaveWindowsCacheAsync(path);
            var reloaded = await MobCatalog.LoadAsync(path);

            reloaded.Entries.Should().BeEquivalentTo(
                original.Entries,
                options => options.WithStrictOrdering());
            var json = await File.ReadAllTextAsync(path);
            json.Should().StartWith("[");
            json.Should().Contain(
                "\"@namelocatag\": \"@MOB_UNDEAD_MAGE\"");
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
    public async Task LoadAsync_RejectsCatalogWithoutUsableMobs()
    {
        await using var stream = JsonStream(
            """{ "Mobs": { "Mob": [] } }""");

        var action = async () => await MobCatalog.LoadAsync(stream);

        await action.Should().ThrowAsync<InvalidDataException>();
    }

    private const string RawMobCatalog =
        """
        {
          "Mobs": {
            "Mob": [
              {
                "@uniquename": "T6_MOB_RD_MORGANA_SOLDIER",
                "@tier": "6",
                "@hitpointsmax": "1328",
                "@avatar": "MORGANASOLDIER1",
                "@faction": "MORGANA"
              },
              {
                "@uniquename": "T5_MOB_RD_UNDEAD_MAGE",
                "@tier": "5",
                "@hitpointsmax": "923",
                "@avatar": "UNDEADMAGE1",
                "@faction": "UNDEAD"
              },
              {
                "@uniquename": "T7_MOB_RD_MORGANA_BOSS",
                "@tier": "7",
                "@hitpointsmax": "12000",
                "@namelocatag": "@MOB_MORGANA_BOSS",
                "@avatar": "MORGANABOSS1",
                "@faction": "MORGANA"
              },
              {
                "@uniquename": "T5_MOB_UNDEAD_MAGE_REFERENCE",
                "@tier": 5,
                "@hitpointsmax": 923.5,
                "@namelocatag": "@MOB_UNDEAD_MAGE",
                "@avatar": "UNDEADMAGE1",
                "@faction": "UNDEAD"
              },
              {
                "@uniquename": "T4_MOB_UNDEAD_AMBIGUOUS",
                "@tier": "4",
                "@hitpointsmax": "500",
                "@avatar": "AMBIGUOUS1",
                "@faction": "UNDEAD"
              },
              {
                "@uniquename": "T4_MOB_UNDEAD_AMBIGUOUS_A",
                "@tier": "4",
                "@hitpointsmax": "501",
                "@avatar": "AMBIGUOUS1",
                "@faction": "UNDEAD",
                "@namelocatag": "@MOB_AMBIGUOUS_A"
              },
              {
                "@uniquename": "T4_MOB_UNDEAD_AMBIGUOUS_B",
                "@tier": "4",
                "@hitpointsmax": "502",
                "@avatar": "AMBIGUOUS1",
                "@faction": "UNDEAD",
                "@namelocatag": "@MOB_AMBIGUOUS_B"
              }
            ]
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
            $"mob-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
