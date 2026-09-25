using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LinuxWorldCatalogServiceTests
{
    [Test]
    public void CombineGameDataState_PreservesFailureAndRefreshSemantics()
    {
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Current);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Refreshed,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Refreshed);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Cached,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Cached);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Missing,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Missing);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Cached,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Cached);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Missing,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Missing);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Faulted,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Faulted);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Faulted,
                LinuxMistsCatalogState.Current)
            .Should().Be(LinuxGameDataState.Faulted);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Cached)
            .Should().Be(LinuxGameDataState.Cached);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Missing)
            .Should().Be(LinuxGameDataState.Missing);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Faulted)
            .Should().Be(LinuxGameDataState.Faulted);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current,
                LinuxCraftingMetadataState.Refreshed)
            .Should().Be(LinuxGameDataState.Refreshed);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current,
                LinuxCraftingMetadataState.Missing)
            .Should().Be(LinuxGameDataState.Missing);
        MainWindowViewModel.CombineGameDataState(
                LinuxItemCatalogState.Current,
                LinuxWorldCatalogState.Current,
                LinuxCombatMetadataState.Current,
                LinuxMistsCatalogState.Current,
                LinuxCraftingMetadataState.Faulted)
            .Should().Be(LinuxGameDataState.Faulted);
    }

    [Test]
    public void GameDataResult_UsesCacheOnlyWithAValidatedGameFolder()
    {
        new LinuxGameDataResult(
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .ItemCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .WorldCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .MobCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .SpellCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .MistsCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .CraftingModifierCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .HideoutPowerLevelCatalog.Empty,
                LinuxGameDataState.Cached,
                string.Empty,
                "/games/albion")
            .IsUsable.Should().BeTrue();
        new LinuxGameDataResult(
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .ItemCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .WorldCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .MobCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .SpellCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .MistsCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .CraftingModifierCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .HideoutPowerLevelCatalog.Empty,
                LinuxGameDataState.Cached,
                string.Empty,
                null)
            .IsUsable.Should().BeFalse();
        new LinuxGameDataResult(
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .ItemCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .WorldCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .MobCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .SpellCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .MistsCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .CraftingModifierCatalog.Empty,
                StatisticsAnalysisTool.ApplicationCore.GameData
                    .HideoutPowerLevelCatalog.Empty,
                LinuxGameDataState.Refreshed,
                string.Empty,
                null)
            .IsUsable.Should().BeTrue();
    }

    [Test]
    public async Task PrepareAsync_RefreshesToWindowsCacheThenUsesIt()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachePath = Path.Combine(
                directory,
                "game-data",
                "world-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeWorldExtractor(ValidRawWorld);
            var service = new LinuxWorldCatalogService(extractor);
            var progress = new RecordingProgress();

            var refreshed = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath,
                progress);

            refreshed.State.Should()
                .Be(LinuxWorldCatalogState.Refreshed);
            refreshed.Catalog.ResolveDisplayName("1001")
                .Should().Be("Mardale");
            extractor.ExtractionCount.Should().Be(1);
            progress.Values.Should().ContainInOrder(5, 15, 65, 100);
            (await File.ReadAllTextAsync(cachePath))
                .Should().StartWith("[");

            extractor.SourceIsNewer = false;
            var current = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);

            current.State.Should().Be(LinuxWorldCatalogState.Current);
            current.Catalog.Count.Should().Be(1);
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
                "world-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeWorldExtractor(ValidRawWorld);
            var service = new LinuxWorldCatalogService(extractor);
            var initial = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);
            initial.State.Should()
                .Be(LinuxWorldCatalogState.Refreshed);
            extractor.Failure = new IOException("synthetic failure");

            var fallback = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);

            fallback.State.Should().Be(LinuxWorldCatalogState.Cached);
            fallback.Catalog.Count.Should().Be(1);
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
                "world-modified.json");
            Directory.CreateDirectory(
                Path.GetDirectoryName(cachePath)!);
            await File.WriteAllTextAsync(cachePath, "{ malformed");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeWorldExtractor(ValidRawWorld)
            {
                SourceIsNewer = false
            };
            var service = new LinuxWorldCatalogService(extractor);

            var result = await service.PrepareAsync(
                null,
                gameFolder,
                cachePath);

            result.State.Should()
                .Be(LinuxWorldCatalogState.Refreshed);
            result.Catalog.Count.Should().Be(1);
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
    public async Task PrepareAsync_CancelledBeforeExtraction_DoesNotWriteCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachePath = Path.Combine(
                directory,
                "world-modified.json");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeWorldExtractor(ValidRawWorld);
            var service = new LinuxWorldCatalogService(extractor);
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

    private const string ValidRawWorld =
        """
        {
          "world": {
            "clusters": {
              "cluster": [
                {
                  "@id": "1001",
                  "@displayname": "Mardale",
                  "@type": "OPENWORLD_RED"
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
            $"linux-world-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class FakeWorldExtractor(string rawWorld)
        : IWorldCatalogExtractor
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

            await File.WriteAllTextAsync(outputPath, rawWorld);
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
