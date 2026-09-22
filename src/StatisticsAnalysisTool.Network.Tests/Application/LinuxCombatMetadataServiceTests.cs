using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LinuxCombatMetadataServiceTests
{
    [Test]
    public async Task PrepareAsync_RefreshesBothCachesThenUsesThem()
    {
        var directory = CreateTestDirectory();
        try
        {
            var mobPath = Path.Combine(
                directory,
                "game-data",
                "mobs-modified.json");
            var spellPath = Path.Combine(
                directory,
                "game-data",
                "spells.xml");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCombatExtractor();
            var service = new LinuxCombatMetadataService(extractor);
            var progress = new RecordingProgress();

            var refreshed = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath,
                progress);

            refreshed.State.Should()
                .Be(LinuxCombatMetadataState.Refreshed);
            refreshed.MobCatalog.Count.Should().Be(2);
            refreshed.SpellCatalog.Count.Should().Be(4);
            extractor.ExtractionCount.Should().Be(1);
            extractor.LastExtractedMob.Should().BeTrue();
            extractor.LastExtractedSpell.Should().BeTrue();
            progress.Values.Should()
                .ContainInOrder(5, 15, 55, 85, 100);
            (await File.ReadAllTextAsync(mobPath))
                .Should().StartWith("[");
            (await File.ReadAllTextAsync(spellPath))
                .Should().Contain("<spells>");

            extractor.MobSourceIsNewer = false;
            extractor.SpellSourceIsNewer = false;
            var current = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath);

            current.State.Should()
                .Be(LinuxCombatMetadataState.Current);
            extractor.ExtractionCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_RefreshesOnlyStaleSpellCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var mobPath = Path.Combine(directory, "mobs-modified.json");
            var spellPath = Path.Combine(directory, "spells.xml");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCombatExtractor();
            var service = new LinuxCombatMetadataService(extractor);
            await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath);
            extractor.MobSourceIsNewer = false;
            extractor.SpellSourceIsNewer = true;

            var result = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath);

            result.State.Should()
                .Be(LinuxCombatMetadataState.Refreshed);
            extractor.LastExtractedMob.Should().BeFalse();
            extractor.LastExtractedSpell.Should().BeTrue();
            result.MobCatalog.Count.Should().Be(2);
            result.SpellCatalog.Count.Should().Be(4);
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
            var mobPath = Path.Combine(directory, "mobs-modified.json");
            var spellPath = Path.Combine(directory, "spells.xml");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCombatExtractor();
            var service = new LinuxCombatMetadataService(extractor);
            var initial = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath);
            initial.State.Should()
                .Be(LinuxCombatMetadataState.Refreshed);
            extractor.Failure = new IOException("synthetic failure");

            var fallback = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath);

            fallback.State.Should()
                .Be(LinuxCombatMetadataState.Cached);
            fallback.MobCatalog.Count.Should().Be(2);
            fallback.SpellCatalog.Count.Should().Be(4);
            fallback.Message.Should().Contain("previous caches");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_RebuildsMalformedCachesAndCleansTemps()
    {
        var directory = CreateTestDirectory();
        try
        {
            var mobPath = Path.Combine(
                directory,
                "game-data",
                "mobs-modified.json");
            var spellPath = Path.Combine(
                directory,
                "game-data",
                "spells.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(mobPath)!);
            await File.WriteAllTextAsync(mobPath, "{ malformed");
            await File.WriteAllTextAsync(spellPath, "<malformed");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCombatExtractor
            {
                MobSourceIsNewer = false,
                SpellSourceIsNewer = false
            };
            var service = new LinuxCombatMetadataService(extractor);

            var result = await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath);

            result.State.Should()
                .Be(LinuxCombatMetadataState.Refreshed);
            Directory.GetFiles(
                    Path.GetDirectoryName(mobPath)!,
                    "*.tmp",
                    SearchOption.TopDirectoryOnly)
                .Should().BeEmpty();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(mobPath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
                File.GetUnixFileMode(spellPath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PrepareAsync_CancelledBeforeExtractionWritesNothing()
    {
        var directory = CreateTestDirectory();
        try
        {
            var mobPath = Path.Combine(directory, "mobs-modified.json");
            var spellPath = Path.Combine(directory, "spells.xml");
            var gameFolder = Path.Combine(directory, "Albion Online");
            Directory.CreateDirectory(gameFolder);
            var extractor = new FakeCombatExtractor();
            var service = new LinuxCombatMetadataService(extractor);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var action = async () => await service.PrepareAsync(
                null,
                null,
                gameFolder,
                mobPath,
                spellPath,
                cancellationToken: cancellation.Token);

            await action.Should().ThrowAsync<OperationCanceledException>();
            extractor.ExtractionCount.Should().Be(0);
            File.Exists(mobPath).Should().BeFalse();
            File.Exists(spellPath).Should().BeFalse();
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
            $"linux-combat-metadata-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class FakeCombatExtractor : ICombatMetadataExtractor
    {
        public bool MobSourceIsNewer { get; set; } = true;
        public bool SpellSourceIsNewer { get; set; } = true;
        public Exception? Failure { get; set; }
        public int ExtractionCount { get; private set; }
        public bool LastExtractedMob { get; private set; }
        public bool LastExtractedSpell { get; private set; }

        public bool IsMobSourceNewer(
            string catalogPath,
            string gameFolder)
        {
            return MobSourceIsNewer;
        }

        public bool IsSpellSourceNewer(
            string catalogPath,
            string gameFolder)
        {
            return SpellSourceIsNewer;
        }

        public async Task ExtractAsync(
            string gameFolder,
            string? mobOutputPath,
            string? spellOutputPath)
        {
            ExtractionCount++;
            LastExtractedMob = mobOutputPath is not null;
            LastExtractedSpell = spellOutputPath is not null;
            if (Failure is not null)
            {
                throw Failure;
            }

            if (mobOutputPath is not null)
            {
                await File.WriteAllTextAsync(
                    mobOutputPath,
                    ValidRawMobs);
            }

            if (spellOutputPath is not null)
            {
                await File.WriteAllTextAsync(
                    spellOutputPath,
                    ValidSpells);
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

    private const string ValidRawMobs =
        """
        {
          "Mobs": {
            "Mob": [
              {
                "@uniquename": "T6_MOB_RD_MORGANA_SOLDIER",
                "@tier": "6",
                "@hitpointsmax": "1328",
                "@namelocatag": "@MOB_MORGANA_SOLDIER",
                "@avatar": "MORGANASOLDIER1",
                "@faction": "MORGANA"
              },
              {
                "@uniquename": "T5_MOB_RD_UNDEAD_MAGE",
                "@tier": "5",
                "@hitpointsmax": "923",
                "@namelocatag": "@MOB_UNDEAD_MAGE",
                "@avatar": "UNDEADMAGE1",
                "@faction": "UNDEAD"
              }
            ]
          }
        }
        """;

    private const string ValidSpells =
        """
        <spells>
          <passivespell uniquename="PASSIVE_FIXTURE" />
          <activespell uniquename="ACTIVE_FIXTURE">
            <channelingspell />
          </activespell>
          <togglespell uniquename="TOGGLE_FIXTURE" />
        </spells>
        """;
}
