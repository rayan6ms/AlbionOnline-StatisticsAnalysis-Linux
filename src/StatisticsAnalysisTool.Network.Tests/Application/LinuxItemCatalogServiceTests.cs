using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LinuxItemCatalogServiceTests
{
    [Test]
    public async Task PrepareAsync_RefreshesAtomicallyThenUsesCurrentCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var catalogPath = Path.Combine(directory, "data", "items.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeExtractor(gameFolder, ValidCatalog);
            var service = new LinuxItemCatalogService(extractor);
            var progress = new RecordingProgress();

            var refreshed = await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath,
                progress);

            refreshed.State.Should().Be(LinuxItemCatalogState.Refreshed);
            refreshed.Catalog.Count.Should().Be(1);
            File.Exists(catalogPath).Should().BeTrue();
            Directory.GetFiles(
                    Path.GetDirectoryName(catalogPath)!,
                    "*.tmp",
                    SearchOption.TopDirectoryOnly)
                .Should().BeEmpty();
            extractor.ExtractionCount.Should().Be(1);
            progress.Values.Should().ContainInOrder(5, 15, 75, 100);
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(catalogPath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            extractor.SourcesAreNewer = false;
            var current = await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath);

            current.State.Should().Be(LinuxItemCatalogState.Current);
            current.Catalog.Count.Should().Be(1);
            extractor.ExtractionCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_ReplacesMalformedCacheAndPreservesValidFallback()
    {
        var directory = CreateTestDirectory();
        try
        {
            var catalogPath = Path.Combine(directory, "data", "items.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(Path.GetDirectoryName(catalogPath)!);
            Directory.CreateDirectory(gameFolder);
            await File.WriteAllTextAsync(catalogPath, "{ malformed");
            var extractor = new FakeExtractor(gameFolder, ValidCatalog)
            {
                SourcesAreNewer = false
            };
            var service = new LinuxItemCatalogService(extractor);

            var repaired = await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath);

            repaired.State.Should().Be(LinuxItemCatalogState.Refreshed);
            repaired.Catalog.Count.Should().Be(1);

            extractor.SourcesAreNewer = true;
            extractor.Failure = new IOException("synthetic extraction failure");
            var fallback = await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath);

            fallback.State.Should().Be(LinuxItemCatalogState.Cached);
            fallback.Catalog.Count.Should().Be(1);
            fallback.Message.Should().Contain("previous cache");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_RefreshesLegacyCacheMissingItemSearchMetadata()
    {
        var directory = CreateTestDirectory();
        try
        {
            var catalogPath = Path.Combine(directory, "data", "items.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(Path.GetDirectoryName(catalogPath)!);
            Directory.CreateDirectory(gameFolder);
            await File.WriteAllTextAsync(
                catalogPath,
                ValidCatalog.Replace(
                    "\n    \"ShopSubCategory3\": \"logs\",",
                    string.Empty,
                    StringComparison.Ordinal));
            var extractor = new FakeExtractor(gameFolder, ValidCatalog)
            {
                SourcesAreNewer = false
            };
            var service = new LinuxItemCatalogService(extractor);

            var result = await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath);

            result.State.Should().Be(LinuxItemCatalogState.Refreshed);
            result.Catalog.HasItemSearchMetadata.Should().BeTrue();
            extractor.ExtractionCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("InformationSchemaVersion")]
    [TestCase("GatheringSchemaVersion")]
    public async Task PrepareAsync_RefreshesLegacyCacheMissingCurrentMetadata(string marker)
    {
        var directory = CreateTestDirectory();
        try
        {
            var catalogPath = Path.Combine(directory, "data", "items.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(Path.GetDirectoryName(catalogPath)!);
            Directory.CreateDirectory(gameFolder);
            await File.WriteAllTextAsync(
                catalogPath,
                ValidCatalog.Replace(
                    $"\n    \"{marker}\": \"1\",",
                    string.Empty,
                    StringComparison.Ordinal));
            var extractor = new FakeExtractor(gameFolder, ValidCatalog)
            {
                SourcesAreNewer = false
            };
            var service = new LinuxItemCatalogService(extractor);

            var result = await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath);

            result.State.Should().Be(LinuxItemCatalogState.Refreshed);
            result.Catalog.HasItemWindowInformationMetadata.Should().BeTrue();
            result.Catalog.HasGatheringMetadata.Should().BeTrue();
            extractor.ExtractionCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_RejectsUnvalidatedExtractedMetadataAndPreservesPreviousCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var catalogPath = Path.Combine(directory, "items.json"); var gameFolder = Path.Combine(directory, "game");
            Directory.CreateDirectory(gameFolder); await File.WriteAllTextAsync(catalogPath, ValidCatalog);
            var extractor = new FakeExtractor(gameFolder, ValidCatalog.Replace("\"GatheringSchemaVersion\": \"1\",", ""));
            var service = new LinuxItemCatalogService(extractor);
            var result = await service.PrepareAsync(null, gameFolder, catalogPath);
            result.State.Should().Be(LinuxItemCatalogState.Cached); result.Message.Should().Contain("validated Gathering metadata");
            (await File.ReadAllTextAsync(catalogPath)).Should().Be(ValidCatalog);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Test]
    public async Task PrepareAsync_CancelledBeforeExtraction_DoesNotWriteCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var catalogPath = Path.Combine(directory, "data", "items.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeExtractor(gameFolder, ValidCatalog);
            var service = new LinuxItemCatalogService(extractor);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var action = async () => await service.PrepareAsync(
                null,
                gameFolder,
                catalogPath,
                cancellation.Token);

            await action.Should().ThrowAsync<OperationCanceledException>();
            extractor.ExtractionCount.Should().Be(0);
            File.Exists(catalogPath).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private const string ValidCatalog =
        """
        [
          {
            "Index": "2715",
            "UniqueName": "T4_WOOD",
            "LocalizedNames": { "EN-US": "Pine Logs" },
            "Tier": "4",
            "EnchantmentLevel": "0",
            "ShopSubCategory1": "resources",
            "ShopSubCategory2": "wood",
            "ShopSubCategory3": "logs",
            "ItemType": "simpleitem",
            "InformationSchemaVersion": "1",
            "GatheringSchemaVersion": "1",
            "Weight": "1.5",
            "Durability": "0",
            "CanBeOvercharged": false,
            "ShowInMarketplace": false
          }
        ]
        """;

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"linux-item-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class FakeExtractor(
        string validGameFolder,
        string catalogJson)
        : IIndexedItemCatalogExtractor
    {
        public bool SourcesAreNewer { get; set; } = true;

        public Exception? Failure { get; set; }

        public int ExtractionCount { get; private set; }

        public bool IsValidGameFolder(string path)
        {
            return string.Equals(
                path,
                validGameFolder,
                StringComparison.Ordinal);
        }

        public bool IsSourceNewer(
            string catalogPath,
            string gameFolder,
            string fileName)
        {
            return SourcesAreNewer;
        }

        public async Task ExtractAsync(
            string gameFolder,
            string outputDirectory,
            string outputFileName)
        {
            ExtractionCount++;
            if (Failure is not null)
            {
                throw Failure;
            }

            await File.WriteAllTextAsync(
                Path.Combine(outputDirectory, outputFileName),
                catalogJson);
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
