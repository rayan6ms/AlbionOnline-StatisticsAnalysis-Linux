using System.Globalization;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class MistsCatalogTests
{
    [Test]
    public async Task LoadAsync_FlattensRawMapSetsInWindowsOrder()
    {
        await using var stream = JsonStream(
            """
            {
              "mists": {
                "mistsmaps": {
                  "mapset": [
                    {
                      "@name": "solo",
                      "map": [
                        {
                          "@id": "MISTS_TEST_1",
                          "@templatepool": "TEMPLATE_POOL_1",
                          "@clustertier": "6",
                          "@subbiome": "FOREST"
                        },
                        {
                          "@id": "MISTS_DUPLICATE",
                          "@templatepool": "FIRST",
                          "@clustertier": 7,
                          "@subbiome": "HIGHLAND"
                        }
                      ]
                    },
                    {
                      "@name": "duo",
                      "map": {
                        "@id": "MISTS_DUPLICATE",
                        "@templatepool": "SECOND",
                        "@clustertier": "8",
                        "@subbiome": "STEPPE"
                      }
                    }
                  ]
                }
              }
            }
            """);

        var catalog = await MistsCatalog.LoadAsync(stream);

        catalog.Count.Should().Be(3);
        catalog.Entries.Select(entry => entry.Id).Should().Equal(
            "MISTS_TEST_1",
            "MISTS_DUPLICATE",
            "MISTS_DUPLICATE");
        catalog.GetByIdOrDefault("MISTS_DUPLICATE")!.TemplatePool
            .Should().Be("FIRST");
        catalog.GetByIdOrDefault("mists_duplicate").Should().BeNull();
        catalog.GetTier(
                "MISTS_DUPLICATE",
                CultureInfo.InvariantCulture)
            .Should().Be(7);
        catalog.GetTier("missing").Should().Be(0);
    }

    [Test]
    public async Task LoadAsync_AcceptsSingleMapSetAndMap()
    {
        await using var stream = JsonStream(
            """
            {
              "mists": {
                "mistsmaps": {
                  "mapset": {
                    "map": {
                      "@id": "MISTS_SINGLE",
                      "@templatepool": "POOL",
                      "@clustertier": "5",
                      "@subbiome": "SWAMP"
                    }
                  }
                }
              }
            }
            """);

        var catalog = await MistsCatalog.LoadAsync(stream);

        catalog.Entries.Should().ContainSingle()
            .Which.Should().Be(
                new MistsCatalogEntry(
                    "MISTS_SINGLE",
                    "POOL",
                    "5",
                    "SWAMP"));
    }

    [Test]
    public async Task WindowsCache_RoundTripsExactModifiedSchema()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(
                directory,
                "mists-modified.json");
            var original = new MistsCatalog(
            [
                new MistsCatalogEntry(
                    "MISTS_TEST_1",
                    "TEMPLATE_POOL_1",
                    "6",
                    "FOREST")
            ]);

            await original.SaveWindowsCacheAsync(path);
            var reloaded = await MistsCatalog.LoadAsync(path);

            reloaded.Entries.Should().Equal(original.Entries);
            var json = await File.ReadAllTextAsync(path);
            json.Should().Contain("\"Id\": \"MISTS_TEST_1\"");
            json.Should().Contain(
                "\"TemplatePool\": \"TEMPLATE_POOL_1\"");
            json.Should().NotContain("\"@id\"");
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

    [TestCase("""{ "mists": { "mistsmaps": { "mapset": [] } } }""")]
    [TestCase("""[{ "Id": "", "ClusterTier": "6" }]""")]
    public async Task LoadAsync_RejectsCatalogWithoutUsableMaps(
        string json)
    {
        await using var stream = JsonStream(json);

        var action = async () => await MistsCatalog.LoadAsync(stream);

        await action.Should().ThrowAsync<InvalidDataException>();
    }

    private static MemoryStream JsonStream(string json)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(json));
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"mists-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
