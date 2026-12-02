using System.Diagnostics;
using System.Globalization;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum AlertSoundPlaybackStatus
{
    NotRequested,
    Played,
    MissingAsset,
    NoSupportedPlayer
}

internal sealed class LinuxAlertSoundPlayer : IItemAlertSoundHost
{
    private static readonly Lazy<string?> CachedDefaultPlayer = new(ResolveFirstAvailablePlayer);
    private readonly string _soundPath;
    private readonly Func<string, IReadOnlyList<string>, bool> _launch;
    private readonly double _volumePercentage;
    private readonly bool _usesDefaultLaunch;

    public LinuxAlertSoundPlayer(
        string? soundPath = null,
        Func<string, IReadOnlyList<string>, bool>? launch = null,
        double volumePercentage = 100d)
    {
        _soundPath = Path.GetFullPath(
            soundPath
            ?? Path.Combine(AppContext.BaseDirectory, "Sounds", "alert1.wav"));
        _usesDefaultLaunch = launch is null;
        _launch = launch ?? TryLaunch;
        _volumePercentage = Math.Clamp(volumePercentage, 0d, 100d);
    }

    public AlertSoundPlaybackStatus LastStatus { get; private set; } =
        AlertSoundPlaybackStatus.NotRequested;

    public static string? ResolveBundledSoundPath(
        string? configuredIdentifier,
        string? defaultFileName = null,
        string? soundsDirectory = null)
    {
        var directory = string.IsNullOrWhiteSpace(soundsDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "Sounds")
            : soundsDirectory;

        var candidate = string.IsNullOrWhiteSpace(configuredIdentifier)
            ? defaultFileName
            : configuredIdentifier.Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        // Prevent path traversal; only allow flat filenames inside Sounds/ or
        // an existing absolute path to a .wav file.
        if (Path.IsPathRooted(candidate))
        {
            return candidate.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(candidate)
                : null;
        }

        var safeFileName = Path.GetFileName(candidate);
        if (string.IsNullOrWhiteSpace(safeFileName)
            || !string.Equals(safeFileName, candidate, StringComparison.Ordinal)
            || !safeFileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Path.GetFullPath(Path.Combine(directory, safeFileName));
    }

    public Task PlayAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_usesDefaultLaunch)
        {
            LastStatus = Play();
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            LastStatus = Play();
        }, cancellationToken);
    }

    public AlertSoundPlaybackStatus Play()
    {
        return Play(_soundPath, _volumePercentage);
    }

    public AlertSoundPlaybackStatus Play(string? soundPath, double volumePercentage = 100d)
    {
        if (string.IsNullOrWhiteSpace(soundPath))
        {
            return AlertSoundPlaybackStatus.NotRequested;
        }

        var clampedVolume = Math.Clamp(volumePercentage, 0d, 100d);
        if (clampedVolume <= 0d)
        {
            return AlertSoundPlaybackStatus.NotRequested;
        }

        var fullPath = Path.GetFullPath(soundPath);
        if (!File.Exists(fullPath))
        {
            return AlertSoundPlaybackStatus.MissingAsset;
        }

        var invocations = BuildPlayerInvocations(fullPath, clampedVolume);
        if (_usesDefaultLaunch)
        {
            var preferred = CachedDefaultPlayer.Value;
            if (preferred is null)
            {
                return AlertSoundPlaybackStatus.NoSupportedPlayer;
            }

            foreach (var (command, arguments) in invocations)
            {
                if (string.Equals(command, preferred, StringComparison.Ordinal)
                    && _launch(command, arguments))
                {
                    return AlertSoundPlaybackStatus.Played;
                }
            }
        }

        foreach (var (command, arguments) in invocations)
        {
            if (_launch(command, arguments))
            {
                return AlertSoundPlaybackStatus.Played;
            }
        }

        return AlertSoundPlaybackStatus.NoSupportedPlayer;
    }

    internal static string? ResolveFirstAvailablePlayer()
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        var dirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        ReadOnlySpan<string> candidates = ["pw-play", "paplay", "aplay"];
        foreach (var candidate in candidates)
        {
            foreach (var dir in dirs)
            {
                var full = Path.Combine(dir, candidate);
                if (File.Exists(full))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    internal static (string Command, string[] Arguments)[] BuildPlayerInvocations(
        string soundPath,
        double volumePercentage)
    {
        var clamped = Math.Clamp(volumePercentage, 0d, 100d);
        var normalized = clamped / 100d;
        var pulseVolume = (int)Math.Round(normalized * 65536d, MidpointRounding.AwayFromZero);

        if (clamped >= 99.5d)
        {
            return
            [
                ("pw-play", [soundPath]),
                ("paplay", [soundPath]),
                ("aplay", ["-q", soundPath])
            ];
        }

        return
        [
            ("pw-play", ["--volume", normalized.ToString("0.00", CultureInfo.InvariantCulture), soundPath]),
            ("paplay", ["--volume", pulseVolume.ToString(CultureInfo.InvariantCulture), soundPath]),
            ("aplay", ["-q", soundPath])
        ];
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
        catch (Exception exception) when (
            exception is InvalidOperationException
                or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
