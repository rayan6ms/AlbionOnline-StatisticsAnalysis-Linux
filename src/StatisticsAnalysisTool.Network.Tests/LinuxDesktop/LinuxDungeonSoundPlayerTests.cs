using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class LinuxDungeonSoundPlayerTests
{
    [Test]
    public void Play_UsesSafeArgumentListsAndFallsBackToNextPlayer()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var soundPath = Path.Combine(
                directory,
                "dungeon closed.wav");
            File.WriteAllBytes(soundPath, [1, 2, 3]);
            var attempts =
                new List<(string Command, IReadOnlyList<string> Arguments)>();
            var player = new LinuxDungeonSoundPlayer(
                soundPath,
                (command, arguments) =>
                {
                    attempts.Add((command, arguments.ToArray()));
                    return command == "paplay";
                });

            player.Play().Should().Be(
                DungeonSoundPlaybackStatus.Played);
            attempts.Select(x => x.Command).Should().Equal(
                "pw-play",
                "paplay");
            attempts.Should().OnlyContain(attempt =>
                attempt.Arguments.Last() == soundPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Play_ReportsMissingAssetWithoutLaunchingAProcess()
    {
        var launched = false;
        var player = new LinuxDungeonSoundPlayer(
            Path.Combine(
                Path.GetTempPath(),
                $"{Guid.NewGuid():N}.wav"),
            (_, _) =>
            {
                launched = true;
                return true;
            });

        player.Play().Should().Be(
            DungeonSoundPlaybackStatus.MissingAsset);
        launched.Should().BeFalse();
    }

    [Test]
    public void Play_ReportsUnavailablePlayers()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var soundPath = Path.Combine(directory, "sound.wav");
            File.WriteAllBytes(soundPath, [1]);
            var player = new LinuxDungeonSoundPlayer(
                soundPath,
                (_, _) => false);

            player.Play().Should().Be(
                DungeonSoundPlaybackStatus.NoSupportedPlayer);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"asa-dungeon-sound-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
