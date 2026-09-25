using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LinuxMistsCatalogServiceTests
{
    [Test]
    public async Task PrepareAsync_RefreshesToWindowsCacheThenUsesIt()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachePath = Path.Combine(
                directory,
                "game-data",
                "mists-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeMistsExtractor(ValidRawMists);
            var service = new LinuxMistsCatalogService(extractor);
            var progress = new RecordingProgress();

            var refreshed = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath,
                progress);

            refreshed.State.Should()
                .Be(LinuxMistsCatalogState.Refreshed);
            refreshed.Catalog.Count.Should().Be(2);
            refreshed.Catalog.GetTier("MISTS_TEST_2").Should().Be(7);
            extractor.ExtractionCount.Should().Be(1);
            progress.Values.Should().ContainInOrder(5, 15, 65, 100);
            var json = await File.ReadAllTextAsync(cachePath);
            json.Should().StartWith("[");
            json.Should().Contain("\"Id\": \"MISTS_TEST_1\"");

            extractor.SourceIsNewer = false;
            var current = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);

            current.State.Should().Be(LinuxMistsCatalogState.Current);
            current.Catalog.Count.Should().Be(2);
            extractor.ExtractionCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_PreservesValidCacheAfterRefreshFailure()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachePath = Path.Combine(
                directory,
                "mists-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeMistsExtractor(ValidRawMists);
            var service = new LinuxMistsCatalogService(extractor);
            var initial = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);
            initial.State.Should()
                .Be(LinuxMistsCatalogState.Refreshed);
            extractor.Failure = new IOException("synthetic failure");

            var fallback = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);

            fallback.State.Should().Be(LinuxMistsCatalogState.Cached);
            fallback.Catalog.Count.Should().Be(2);
            fallback.Message.Should().Contain("previous cache");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_MalformedCacheIsRebuiltAtomically()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachePath = Path.Combine(
                directory,
                "game-data",
                "mists-modified.json");
            Directory.CreateDirectory(
                Path.GetDirectoryName(cachePath)!);
            await File.WriteAllTextAsync(cachePath, "{ malformed");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeMistsExtractor(ValidRawMists)
            {
                SourceIsNewer = false
            };
            var service = new LinuxMistsCatalogService(extractor);

            var result = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);

            result.State.Should()
                .Be(LinuxMistsCatalogState.Refreshed);
            result.Catalog.Count.Should().Be(2);
            Directory.GetFiles(
                    Path.GetDirectoryName(cachePath)!,
                    "*.tmp",
                    SearchOption.TopDirectoryOnly)
                .Should().BeEmpty();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(cachePath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_UsesExplicitRawOrModifiedCatalog()
    {
        var directory = CreateTestDirectory();
        try
        {
            var rawPath = Path.Combine(directory, "mists.json");
            await File.WriteAllTextAsync(rawPath, ValidRawMists);
            var extractor = new FakeMistsExtractor(ValidRawMists);
            var service = new LinuxMistsCatalogService(extractor);

            var result = await service.PrepareAsync(
                rawPath,
                null,
                Path.Combine(directory, "unused.json"));

            result.State.Should().Be(LinuxMistsCatalogState.Cached);
            result.Catalog.Count.Should().Be(2);
            extractor.ExtractionCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_CancelledBeforeExtraction_DoesNotWriteCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachePath = Path.Combine(
                directory,
                "mists-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeMistsExtractor(ValidRawMists);
            var service = new LinuxMistsCatalogService(extractor);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var action = async () => await service.PrepareAsync(
                null,
                gameFolder,
                cachePath,
                cancellationToken: cancellation.Token);

            await action.Should().ThrowAsync<OperationCanceledException>();
            extractor.ExtractionCount.Should().Be(0);
            File.Exists(cachePath).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private const string ValidRawMists =
        """
        {
          "mists": {
            "mistsmaps": {
              "mapset": [
                {
                  "@name": "fixture",
                  "map": [
                    {
                      "@id": "MISTS_TEST_1",
                      "@templatepool": "POOL_1",
                      "@clustertier": "6",
                      "@subbiome": "FOREST"
                    },
                    {
                      "@id": "MISTS_TEST_2",
                      "@templatepool": "POOL_2",
                      "@clustertier": "7",
                      "@subbiome": "STEPPE"
                    }
                  ]
                }
              ]
            }
          }
        }
        """;

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"linux-mists-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class FakeMistsExtractor(string rawMists)
        : IMistsCatalogExtractor
    {
        public bool SourceIsNewer { get; set; } = true;
        public Exception? Failure { get; set; }
        public int ExtractionCount { get; private set; }

        public bool IsSourceNewer(
            string catalogPath,
            string gameFolder)
        {
            return SourceIsNewer;
        }

        public async Task ExtractRawAsync(
            string gameFolder,
            string outputPath)
        {
            ExtractionCount++;
            if (Failure is not null)
            {
                throw Failure;
            }

            await File.WriteAllTextAsync(outputPath, rawMists);
        }
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value)
        {
            Values.Add(value);
        }
    }
}
