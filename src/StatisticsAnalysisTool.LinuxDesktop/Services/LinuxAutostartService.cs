using System.Diagnostics;
using System.Text;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

/// <summary>
/// Manages the freedesktop.org XDG autostart desktop entry for the Linux desktop
/// application and safely launches an optional companion executable configured
/// in Settings ("Another App to Start").
/// </summary>
internal sealed class LinuxAutostartService
{
    private const string SystemInstalledCommandPath = "/usr/bin/albion-statistics-analysis";
    private const string LocalInstalledCommandPath = "/usr/local/bin/albion-statistics-analysis";
    private readonly string _desktopEntryPath;
    private readonly Func<string?> _executablePathProvider;
    private readonly Func<string, bool> _externalLauncher;

    public LinuxAutostartService(
        string? desktopEntryPath = null,
        Func<string?>? executablePathProvider = null,
        Func<string, bool>? externalLauncher = null)
    {
        _desktopEntryPath = Path.GetFullPath(
            string.IsNullOrWhiteSpace(desktopEntryPath)
                ? LinuxDesktopPaths.GetAutostartDesktopEntryPath()
                : desktopEntryPath);
        _executablePathProvider = executablePathProvider ?? ResolveDefaultExecutablePath;
        _externalLauncher = externalLauncher ?? TryLaunchExternalApp;
    }

    public string DesktopEntryPath => _desktopEntryPath;

    public bool IsEnabled()
    {
        return File.Exists(_desktopEntryPath);
    }

    public bool SetEnabled(bool enabled, bool startInTray = false)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(_desktopEntryPath))
                {
                    File.Delete(_desktopEntryPath);
                }

                return true;
            }

            var executable = _executablePathProvider();
            if (string.IsNullOrWhiteSpace(executable))
            {
                return false;
            }

            var content = BuildDesktopEntryContent(executable, startInTray);
            WriteAtomic(_desktopEntryPath, content);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public bool TryLaunchConfiguredCompanionApp(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var trimmed = executablePath.Trim();
        if (!Path.IsPathRooted(trimmed) || !File.Exists(trimmed))
        {
            return false;
        }

        return _externalLauncher(trimmed);
    }

    internal static string BuildDesktopEntryContent(string executablePath, bool startInTray)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        var escapedExec = EscapeDesktopExecArgument(executablePath.Trim());
        var execLine = startInTray ? $"{escapedExec} --start-in-tray" : escapedExec;

        var builder = new StringBuilder();
        builder.AppendLine("[Desktop Entry]");
        builder.AppendLine("Type=Application");
        builder.AppendLine("Name=AlbionOnline - StatisticsAnalysisTool");
        builder.AppendLine("Comment=Statistics and session analysis for Albion Online");
        builder.Append("Exec=").AppendLine(execLine);
        builder.AppendLine("Icon=albion-statistics-analysis");
        builder.AppendLine("Terminal=false");
        builder.AppendLine("Categories=Game;");
        builder.AppendLine("StartupNotify=false");
        builder.AppendLine("X-GNOME-Autostart-enabled=true");
        return builder.ToString();
    }

    internal static string EscapeDesktopExecArgument(string argument)
    {
        var needsQuotes = false;
        foreach (var ch in argument)
        {
            if (char.IsWhiteSpace(ch)
                || ch is '"' or '\'' or '\\' or '$' or '`' or '>' or '<' or '~' or '|' or '&' or ';' or '*' or '?' or '#' or '(' or ')')
            {
                needsQuotes = true;
                break;
            }
        }

        var escapedPercent = argument.Replace("%", "%%", StringComparison.Ordinal);
        if (!needsQuotes)
        {
            return escapedPercent;
        }

        var escaped = escapedPercent
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static string? ResolveDefaultExecutablePath()
    {
        var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
        if (!string.IsNullOrWhiteSpace(appImagePath) && File.Exists(appImagePath))
        {
            return appImagePath;
        }

        if (File.Exists(SystemInstalledCommandPath))
        {
            return SystemInstalledCommandPath;
        }

        if (File.Exists(LocalInstalledCommandPath))
        {
            return LocalInstalledCommandPath;
        }

        return Environment.ProcessPath;
    }

    private static void WriteAtomic(string destinationPath, string content)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool TryLaunchExternalApp(string executablePath)
    {
        try
        {
            var startInfo = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? Environment.CurrentDirectory
            };
            using var process = Process.Start(startInfo);
            return process is not null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
