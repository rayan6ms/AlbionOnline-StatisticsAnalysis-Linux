using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LinuxCraftingMetadataServiceTests
{
    [Test]
    public async Task PrepareAsync_RefreshesBothWindowsCachesThenUsesThem()
    {
        var directory = CreateTestDirectory();
        try
        {
            var modifiersPath = Path.Combine(
                directory,
                "game-data",
                "craftingmodifiers-modified.json");
            var hideoutPath = Path.Combine(
                directory,
                "game-data",
                "hideouts-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCraftingMetadataExtractor();
            var service = new LinuxCraftingMetadataService(extractor);
            var progress = new RecordingProgress();

            var refreshed = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath,
                progress);

            refreshed.State.Should()
                .Be(LinuxCraftingMetadataState.Refreshed);
            refreshed.CraftingModifiers.Count.Should().Be(2);
            refreshed.HideoutPowerLevels.Count.Should().Be(3);
            extractor.ExtractionCount.Should().Be(1);
            progress.Values.Should().ContainInOrder(5, 15, 55, 85, 100);
            File.Exists(modifiersPath).Should().BeTrue();
            File.Exists(hideoutPath).Should().BeTrue();

            extractor.ModifiersSourceIsNewer = false;
            extractor.HideoutSourceIsNewer = false;
            var current = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath);

            current.State.Should().Be(LinuxCraftingMetadataState.Current);
            extractor.ExtractionCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_RefreshesFamiliesIndependently()
    {
        var directory = CreateTestDirectory();
        try
        {
            var modifiersPath = Path.Combine(
                directory,
                "craftingmodifiers-modified.json");
            var hideoutPath = Path.Combine(
                directory,
                "hideouts-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCraftingMetadataExtractor();
            var service = new LinuxCraftingMetadataService(extractor);
            await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath);
            extractor.ModifiersSourceIsNewer = false;
            extractor.HideoutSourceIsNewer = true;

            var result = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath);

            result.State.Should()
                .Be(LinuxCraftingMetadataState.Refreshed);
            extractor.ModifiersOutputs.Should().Be(1);
            extractor.HideoutOutputs.Should().Be(2);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_PreservesBothCachesAfterRefreshFailure()
    {
        var directory = CreateTestDirectory();
        try
        {
            var modifiersPath = Path.Combine(
                directory,
                "craftingmodifiers-modified.json");
            var hideoutPath = Path.Combine(
                directory,
                "hideouts-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCraftingMetadataExtractor();
            var service = new LinuxCraftingMetadataService(extractor);
            await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath);
            extractor.Failure = new IOException("synthetic failure");

            var fallback = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath);

            fallback.State.Should()
                .Be(LinuxCraftingMetadataState.Cached);
            fallback.CraftingModifiers.Count.Should().Be(2);
            fallback.HideoutPowerLevels.Count.Should().Be(3);
            fallback.Message.Should().Contain("previous caches");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_UsesIndependentExplicitCatalogs()
    {
        var directory = CreateTestDirectory();
        try
        {
            var modifiersPath = Path.Combine(directory, "crafting.json");
            var hideoutPath = Path.Combine(directory, "hideouts.json");
            await File.WriteAllTextAsync(
                modifiersPath,
                CraftingMetadataCatalogTests.ValidRawCraftingModifiers);
            await File.WriteAllTextAsync(
                hideoutPath,
                CraftingMetadataCatalogTests.ValidRawHideouts);
            var extractor = new FakeCraftingMetadataExtractor();
            var service = new LinuxCraftingMetadataService(extractor);

            var result = await service.PrepareAsync(
                modifiersPath,
                hideoutPath,
                null,
                Path.Combine(directory, "unused-crafting.json"),
                Path.Combine(directory, "unused-hideout.json"));

            result.State.Should().Be(LinuxCraftingMetadataState.Cached);
            result.CraftingModifiers.Count.Should().Be(2);
            result.HideoutPowerLevels.Count.Should().Be(3);
            extractor.ExtractionCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_CancellationLeavesNoCachesOrTemps()
    {
        var directory = CreateTestDirectory();
        try
        {
            var modifiersPath = Path.Combine(
                directory,
                "craftingmodifiers-modified.json");
            var hideoutPath = Path.Combine(
                directory,
                "hideouts-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCraftingMetadataExtractor();
            var service = new LinuxCraftingMetadataService(extractor);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var action = async () => await service.PrepareAsync(
                null,
                null,
                gameFolder,
                modifiersPath,
                hideoutPath,
                cancellationToken: cancellation.Token);

            await action.Should().ThrowAsync<OperationCanceledException>();
            extractor.ExtractionCount.Should().Be(0);
            Directory.GetFiles(directory, "*.tmp")
                .Should().BeEmpty();
            File.Exists(modifiersPath).Should().BeFalse();
            File.Exists(hideoutPath).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"linux-crafting-metadata-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class FakeCraftingMetadataExtractor
        : ICraftingMetadataExtractor
    {
        public bool ModifiersSourceIsNewer { get; set; } = true;
        public bool HideoutSourceIsNewer { get; set; } = true;
        public Exception? Failure { get; set; }
        public int ExtractionCount { get; private set; }
        public int ModifiersOutputs { get; private set; }
        public int HideoutOutputs { get; private set; }

        public bool IsCraftingModifiersSourceNewer(
            string catalogPath,
            string gameFolder)
        {
            return ModifiersSourceIsNewer;
        }

        public bool IsHideoutSourceNewer(
            string catalogPath,
            string gameFolder)
        {
            return HideoutSourceIsNewer;
        }

        public async Task ExtractAsync(
            string gameFolder,
            string? craftingModifiersOutputPath,
            string? hideoutOutputPath)
        {
            ExtractionCount++;
            if (Failure is not null)
            {
                throw Failure;
            }

            if (craftingModifiersOutputPath is not null)
            {
                ModifiersOutputs++;
                await File.WriteAllTextAsync(
                    craftingModifiersOutputPath,
                    CraftingMetadataCatalogTests
                        .ValidRawCraftingModifiers);
            }

            if (hideoutOutputPath is not null)
            {
                HideoutOutputs++;
                await File.WriteAllTextAsync(
                    hideoutOutputPath,
                    CraftingMetadataCatalogTests.ValidRawHideouts);
            }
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
