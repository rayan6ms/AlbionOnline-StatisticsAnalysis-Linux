using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class WorldCatalogTests
{
    [Test]
    public async Task LoadAsync_ReadsWindowsRawWorldAndMarkerShapes()
    {
        await using var stream = JsonStream(
            """
            {
              "world": {
                "clusters": {
                  "cluster": [
                    {
                      "@id": "1001",
                      "@displayname": "Mardale",
                      "@type": "OPENWORLD_RED",
                      "@file": "Level01",
                      "@enabled": "true",
                      "@rareresourcedistribution": "STANDARD",
                      "minimapmarkers": {
                        "marker": [
                          { "@type": "Wood" },
                          { "@type": "dungeon_solo" }
                        ]
                      }
                    },
                    {
                      "@id": "2001",
                      "@displayname": "Flatriver Trough",
                      "minimapmarkers": {
                        "marker": { "@type": "Hide" }
                      }
                    }
                  ]
                }
              }
            }
            """);

        var catalog = await WorldCatalog.LoadAsync(stream);

        catalog.Count.Should().Be(2);
        catalog.ResolveDisplayName("1001").Should().Be("Mardale");
        catalog.ResolveDisplayName("missing", "2001")
            .Should().Be("Flatriver Trough");
        catalog.ResolveDisplayName("unknown", "also-unknown")
            .Should().Be("unknown");
        catalog.ResolveDisplayName(
                "@RANDOMDUNGEON@fixture",
                translate: key => $"translated:{key}")
            .Should().Be("translated:DUNGEON");
        catalog.TryGet("1001", out var first).Should().BeTrue();
        first!.Type.Should().Be("OPENWORLD_RED");
        first.MiniMapMarkerTypes.Should()
            .Equal("Wood", "dungeon_solo");
        catalog.TryGet("2001", out var second).Should().BeTrue();
        second!.MiniMapMarkerTypes.Should().Equal("Hide");
    }

    [TestCase("@HELLCLUSTER@fixture", "HELLGATE")]
    [TestCase("@RANDOMDUNGEON@fixture", "DUNGEON")]
    [TestCase("@CORRUPTEDDUNGEON@fixture", "CORRUPTED_LAIR")]
    [TestCase("@ISLAND@fixture", "ISLAND")]
    [TestCase("@HIDEOUT@fixture", "HIDEOUT")]
    [TestCase("@EXPEDITION@fixture", "EXPEDITION")]
    [TestCase("@ARENA@fixture", "ARENA")]
    [TestCase("@MISTSDUNGEON@fixture", "MISTS_DUNGEON")]
    [TestCase("@MISTS@fixture", "MISTS")]
    [TestCase("@HELLDUNGEON@fixture", "ABYSSALDEPTHS")]
    public void SpecialDisplayNameKey_MatchesWindowsMapTypes(
        string value,
        string expected)
    {
        WorldCatalog.GetSpecialDisplayNameKey(value)
            .Should().Be(expected);
    }

    [Test]
    public async Task WindowsCache_RoundTripsExactModifiedSchema()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"world-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "world-modified.json");
            var original = new WorldCatalog(
            [
                new WorldCatalogEntry(
                    "3004",
                    "Martlock",
                    "SAFEAREA",
                    "Level02",
                    "true",
                    "NONE",
                    ["Ore"])
            ]);

            await original.SaveWindowsCacheAsync(path);
            var reloaded = await WorldCatalog.LoadAsync(path);

            reloaded.Count.Should().Be(1);
            reloaded.TryGet("3004", out var entry).Should().BeTrue();
            entry.Should().BeEquivalentTo(original.Entries.Single());
            var json = await File.ReadAllTextAsync(path);
            json.Should().Contain("\"@id\": \"3004\"");
            json.Should().Contain("\"minimapmarkers\"");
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
    public async Task LoadAsync_RejectsCatalogWithoutUsableClusters()
    {
        await using var stream = JsonStream(
            """{ "world": { "clusters": { "cluster": [] } } }""");

        var action = async () => await WorldCatalog.LoadAsync(stream);

        await action.Should().ThrowAsync<InvalidDataException>();
    }

    private static MemoryStream JsonStream(string json)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(json));
    }
}
