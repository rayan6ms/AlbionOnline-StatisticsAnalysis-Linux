using System.Diagnostics;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum DungeonSoundPlaybackStatus
{
    NotRequested,
    Played,
    MissingAsset,
    NoSupportedPlayer
}

internal sealed class LinuxDungeonSoundPlayer
{
    private static readonly (string Command, string[] Arguments)[]
        Players =
        [
            ("pw-play", []),
            ("paplay", []),
            ("aplay", ["-q"])
        ];
    private static readonly Lazy<string?> CachedDefaultPlayer = new(LinuxAlertSoundPlayer.ResolveFirstAvailablePlayer);
    private readonly string _soundPath;
    private readonly Func<string, IReadOnlyList<string>, bool> _launch;
    private readonly bool _usesDefaultLaunch;

    public LinuxDungeonSoundPlayer(
        string? soundPath = null,
        Func<string, IReadOnlyList<string>, bool>? launch = null)
    {
        _soundPath = Path.GetFullPath(
            soundPath
            ?? Path.Combine(
                AppContext.BaseDirectory,
                "Sounds",
                "dungeon_closed.wav"));
        _usesDefaultLaunch = launch is null;
        _launch = launch ?? TryLaunch;
    }

    public DungeonSoundPlaybackStatus LastStatus { get; private set; } =
        DungeonSoundPlaybackStatus.NotRequested;

    public DungeonSoundPlaybackStatus Play()
    {
        if (!File.Exists(_soundPath))
        {
            return LastStatus =
                DungeonSoundPlaybackStatus.MissingAsset;
        }

        if (_usesDefaultLaunch)
        {
            var preferred = CachedDefaultPlayer.Value;
            if (preferred is null)
            {
                return LastStatus = DungeonSoundPlaybackStatus.NoSupportedPlayer;
            }

            foreach (var (command, prefixArguments) in Players)
            {
                if (!string.Equals(command, preferred, StringComparison.Ordinal))
                {
                    continue;
                }

                var arguments = prefixArguments.Append(_soundPath).ToArray();
                if (_launch(command, arguments))
                {
                    return LastStatus = DungeonSoundPlaybackStatus.Played;
                }
            }
        }

        foreach (var (command, prefixArguments) in Players)
        {
            var arguments = prefixArguments
                .Append(_soundPath)
                .ToArray();
            if (_launch(command, arguments))
            {
                return LastStatus =
                    DungeonSoundPlaybackStatus.Played;
            }
        }

        return LastStatus =
            DungeonSoundPlaybackStatus.NoSupportedPlayer;
    }

    private static bool TryLaunch(
        string command,
        IReadOnlyList<string> arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(command)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            return process is not null;
        }
        catch (Exception ex) when (
            ex is InvalidOperationException
                or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
