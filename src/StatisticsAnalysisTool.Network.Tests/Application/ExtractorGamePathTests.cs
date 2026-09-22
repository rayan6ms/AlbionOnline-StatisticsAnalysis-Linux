using FluentAssertions;
using NUnit.Framework;
using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ExtractorGamePathTests
{
    [Test]
    public void ResolveMainGameServerFolder_AcceptsLinuxSteamGameX64()
    {
        var directory = CreateTestDirectory();
        try
        {
            var serverFolder = Path.Combine(directory, "game_x64");
            var gameData = Path.Combine(
                serverFolder,
                "Albion-Online_Data",
                "StreamingAssets",
                "GameData");
            Directory.CreateDirectory(Path.Combine(gameData, "cluster"));
            foreach (var path in new[]
                     {
                         Path.Combine(gameData, "items.bin"),
                         Path.Combine(gameData, "mobs.bin"),
                         Path.Combine(gameData, "spells.bin"),
                         Path.Combine(gameData, "mists.bin"),
                         Path.Combine(gameData, "cluster", "world.bin")
                     })
            {
                File.WriteAllBytes(path, [1]);
            }

            Extractor.ResolveMainGameServerFolder(directory, ServerType.Live)
                .Should().Be(serverFolder);
            Extractor.ResolveMainGameServerFolder(
                    serverFolder,
                    ServerType.Live)
                .Should().Be(serverFolder);
            Extractor.IsValidMainGameFolder(directory, ServerType.Live)
                .Should().BeTrue();
            Extractor.GetGameDataFilePath(
                    directory,
                    ServerType.Live,
                    "items.bin")
                .Should().Be(Path.Combine(gameData, "items.bin"));
            Extractor.GetGameDataFilePath(
                    directory,
                    ServerType.Live,
                    @"cluster\world.bin")
                .Should().Be(
                    Path.Combine(gameData, "cluster", "world.bin"));
            Extractor.GetGameDataFilePath(
                    directory,
                    ServerType.Live,
                    "cluster/world.bin")
                .Should().Be(
                    Path.Combine(gameData, "cluster", "world.bin"));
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
            $"statistics-analysis-tool-extractor-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
