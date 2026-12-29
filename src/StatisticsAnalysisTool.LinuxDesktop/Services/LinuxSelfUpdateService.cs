using System.Diagnostics;
using System.Security.Cryptography;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxInstallMethod
{
    Manual,
    AppImage,
    Rpm,
    Deb,
    Tarball
}

internal sealed record LinuxUpdateProgress(
    string Status,
    double? Fraction);

internal sealed record LinuxSelfUpdateOutcome(
    bool Succeeded,
    bool ShouldRestartAndExit,
    string Message);

internal sealed class LinuxSelfUpdateService
{
    private readonly HttpClient _httpClient;

    public LinuxSelfUpdateService(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public static LinuxInstallMethod DetectInstallMethod(
        string? appImageEnv = null,
        string? executablePath = null,
        Func<string, string[], bool>? probeCommand = null)
    {
        var appImage = appImageEnv ?? Environment.GetEnvironmentVariable("APPIMAGE");
        if (!string.IsNullOrWhiteSpace(appImage) && File.Exists(appImage))
        {
            return LinuxInstallMethod.AppImage;
        }

        var exe = executablePath ?? Environment.ProcessPath ?? AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(exe))
        {
            if (exe.StartsWith("/usr/local/lib/albion-statistics-analysis/", StringComparison.Ordinal))
            {
                return LinuxInstallMethod.Tarball;
            }

            if (exe.StartsWith("/usr/lib/albion-statistics-analysis/", StringComparison.Ordinal))
            {
                var runProbe = probeCommand ?? RunQuietProbe;
                if (runProbe("rpm", ["-q", "albion-statistics-analysis"]))
                {
                    return LinuxInstallMethod.Rpm;
                }

                if (runProbe("dpkg", ["-s", "albion-statistics-analysis"]))
                {
                    return LinuxInstallMethod.Deb;
                }
            }
        }

        return LinuxInstallMethod.Manual;
    }

    public static string DescribeInstallMethod(LinuxInstallMethod method) => method switch
    {
        LinuxInstallMethod.Rpm => "RPM package (.rpm)",
        LinuxInstallMethod.Deb => "Debian package (.deb)",
        LinuxInstallMethod.AppImage => "AppImage (.AppImage)",
        LinuxInstallMethod.Tarball => "Linux tarball bundle (/usr/local)",
        _ => "Manual / local build"
    };

    public static LinuxReleaseAsset? SelectAsset(
        LinuxInstallMethod method,
        IReadOnlyList<LinuxReleaseAsset> assets)
    {
        if (assets.Count == 0)
        {
            return null;
        }

        return method switch
        {
            LinuxInstallMethod.Rpm => assets.FirstOrDefault(a =>
                a.Name.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase)),
            LinuxInstallMethod.Deb => assets.FirstOrDefault(a =>
                a.Name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase)),
            LinuxInstallMethod.AppImage => assets.FirstOrDefault(a =>
                a.Name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase)),
            LinuxInstallMethod.Tarball => assets.FirstOrDefault(a =>
                a.Name.EndsWith("-linux-x64.tar.gz", StringComparison.OrdinalIgnoreCase)),
            _ => null
        };
    }

    internal static bool TryParseSha256Sums(
        string content,
        string assetFileName,
        out string? expectedHex)
    {
        expectedHex = null;
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(assetFileName))
        {
            return false;
        }

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length < 66)
            {
                continue;
            }

            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2)
            {
                continue;
            }

            var hash = parts[0].Trim();
            var fileName = Path.GetFileName(parts[1].Trim().TrimStart('*'));
            if (hash.Length == 64
                && hash.All(Uri.IsHexDigit)
                && string.Equals(fileName, assetFileName, StringComparison.Ordinal))
            {
                expectedHex = hash.ToLowerInvariant();
                return true;
            }
        }

        return false;
    }

    public async Task<LinuxSelfUpdateOutcome> DownloadAndInstallAsync(
        LinuxReleaseUpdateResult update,
        LinuxInstallMethod installMethod,
        IProgress<LinuxUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        var asset = SelectAsset(installMethod, update.SafeAssets);
        if (asset is null)
        {
            return new LinuxSelfUpdateOutcome(
                Succeeded: false,
                ShouldRestartAndExit: false,
                Message: "No matching automatic update package was found for this install type. Use 'Open Release Page' instead.");
        }

        if (!LinuxReleaseUpdateService.TryGetTrustedAssetDownloadUri(asset.DownloadUrl.AbsoluteUri, out _))
        {
            return new LinuxSelfUpdateOutcome(
                Succeeded: false,
                ShouldRestartAndExit: false,
                Message: "Refused to download update from an untrusted URL.");
        }

        var stagingDir = Path.Combine(Path.GetTempPath(), $"albion-sat-update-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                stagingDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        try
        {
            var targetFile = Path.Combine(stagingDir, Path.GetFileName(asset.Name));
            await DownloadFileAsync(asset, targetFile, progress, cancellationToken).ConfigureAwait(false);

            var checksumAsset = update.SafeAssets.FirstOrDefault(a =>
                string.Equals(a.Name, "SHA256SUMS", StringComparison.OrdinalIgnoreCase));
            if (checksumAsset is not null)
            {
                progress?.Report(new LinuxUpdateProgress("Verifying SHA-256 checksum…", null));
                var sumsText = await DownloadStringAsync(checksumAsset.DownloadUrl, cancellationToken).ConfigureAwait(false);
                if (!TryParseSha256Sums(sumsText, asset.Name, out var expectedHash)
                    || expectedHash is null)
                {
                    return new LinuxSelfUpdateOutcome(
                        Succeeded: false,
                        ShouldRestartAndExit: false,
                        Message: $"SHA-256 entry for {asset.Name} was missing from SHA256SUMS. Update aborted for safety.");
                }

                var actualHash = await ComputeSha256HexAsync(targetFile, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    return new LinuxSelfUpdateOutcome(
                        Succeeded: false,
                        ShouldRestartAndExit: false,
                        Message: $"SHA-256 checksum mismatch for {asset.Name}. Download aborted for safety.");
                }
            }

            progress?.Report(new LinuxUpdateProgress("Installing update…", null));
            return installMethod switch
            {
                LinuxInstallMethod.AppImage => await InstallAppImageAsync(targetFile, cancellationToken).ConfigureAwait(false),
                LinuxInstallMethod.Rpm => await InstallRpmAsync(targetFile, cancellationToken).ConfigureAwait(false),
                LinuxInstallMethod.Deb => await InstallDebAsync(targetFile, cancellationToken).ConfigureAwait(false),
                LinuxInstallMethod.Tarball => await InstallTarballAsync(targetFile, stagingDir, cancellationToken).ConfigureAwait(false),
                _ => new LinuxSelfUpdateOutcome(false, false, "Automatic install is not supported for this install type.")
            };
        }
        catch (OperationCanceledException)
        {
            return new LinuxSelfUpdateOutcome(false, false, "Update cancelled.");
        }
        catch (Exception ex)
        {
            return new LinuxSelfUpdateOutcome(false, false, $"Update failed: {ex.Message}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDir))
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }
    }

    public static bool TryRelaunchUpdatedApp(LinuxInstallMethod installMethod)
    {
        try
        {
            var launcher = installMethod switch
            {
                LinuxInstallMethod.AppImage => Environment.GetEnvironmentVariable("APPIMAGE"),
                LinuxInstallMethod.Rpm or LinuxInstallMethod.Deb => "/usr/bin/albion-statistics-analysis",
                LinuxInstallMethod.Tarball => "/usr/local/bin/albion-statistics-analysis",
                _ => Environment.ProcessPath
            };

            if (string.IsNullOrWhiteSpace(launcher) || !File.Exists(launcher))
            {
                return false;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = launcher,
                UseShellExecute = false
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task DownloadFileAsync(
        LinuxReleaseAsset asset,
        string destinationPath,
        IProgress<LinuxUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        request.Headers.UserAgent.ParseAdd("AlbionStatisticsAnalysis-Linux/1.0");

        using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? (asset.SizeBytes > 0 ? asset.SizeBytes : (long?)null);
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var destination = File.Create(destinationPath);

        var buffer = new byte[81920];
        long downloaded = 0;
        var lastReported = DateTimeOffset.MinValue;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            downloaded += read;

            var now = DateTimeOffset.UtcNow;
            if (now - lastReported >= TimeSpan.FromMilliseconds(120) || (totalBytes.HasValue && downloaded >= totalBytes.Value))
            {
                lastReported = now;
                var fraction = totalBytes is > 0 ? Math.Clamp((double)downloaded / totalBytes.Value, 0d, 1d) : (double?)null;
                var mbDone = downloaded / (1024.0 * 1024.0);
                var status = totalBytes is > 0
                    ? $"Downloading {asset.Name}… {mbDone:F1} / {totalBytes.Value / (1024.0 * 1024.0):F1} MB ({fraction!.Value * 100:F0}%)"
                    : $"Downloading {asset.Name}… {mbDone:F1} MB";
                progress?.Report(new LinuxUpdateProgress(status, fraction));
            }
        }
    }

    private async Task<string> DownloadStringAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("AlbionStatisticsAnalysis-Linux/1.0");
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static Task<LinuxSelfUpdateOutcome> InstallAppImageAsync(
        string downloadedAppImage,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var currentAppImage = Environment.GetEnvironmentVariable("APPIMAGE");
        if (string.IsNullOrWhiteSpace(currentAppImage) || !File.Exists(currentAppImage))
        {
            return Task.FromResult(new LinuxSelfUpdateOutcome(false, false, "Could not locate active AppImage path."));
        }

        var parentDir = Path.GetDirectoryName(currentAppImage) ?? ".";
        var stagedSibling = Path.Combine(parentDir, $".{Path.GetFileName(currentAppImage)}.update-{Guid.NewGuid():N}");
        try
        {
            File.Copy(downloadedAppImage, stagedSibling, overwrite: true);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    stagedSibling,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            File.Move(stagedSibling, currentAppImage, overwrite: true);
            return Task.FromResult(new LinuxSelfUpdateOutcome(
                Succeeded: true,
                ShouldRestartAndExit: true,
                Message: "AppImage updated. Restarting…"));
        }
        catch (Exception ex)
        {
            try { if (File.Exists(stagedSibling)) File.Delete(stagedSibling); } catch { }
            return Task.FromResult(new LinuxSelfUpdateOutcome(false, false, $"Could not replace AppImage: {ex.Message}"));
        }
    }

    private static async Task<LinuxSelfUpdateOutcome> InstallRpmAsync(
        string rpmPath,
        CancellationToken cancellationToken)
    {
        var tool = CommandExists("dnf")
            ? ("dnf", new[] { "upgrade", "-y", rpmPath })
            : CommandExists("zypper")
                ? ("zypper", new[] { "--non-interactive", "install", "--allow-unsigned-rpm", rpmPath })
                : ("rpm", new[] { "-Uvh", rpmPath });

        var (exitCode, stderr) = await RunPrivilegedAsync(tool.Item1, tool.Item2, cancellationToken).ConfigureAwait(false);
        if (exitCode == 0)
        {
            RunQuietProbe("systemctl", ["--user", "daemon-reload"]);
            return new LinuxSelfUpdateOutcome(true, true, "RPM package upgraded. Restarting…");
        }

        return FormatPrivilegedFailure(exitCode, stderr);
    }

    private static async Task<LinuxSelfUpdateOutcome> InstallDebAsync(
        string debPath,
        CancellationToken cancellationToken)
    {
        var tool = CommandExists("apt-get")
            ? ("apt-get", new[] { "install", "-y", debPath })
            : ("dpkg", new[] { "-i", debPath });

        var (exitCode, stderr) = await RunPrivilegedAsync(tool.Item1, tool.Item2, cancellationToken).ConfigureAwait(false);
        if (exitCode == 0)
        {
            RunQuietProbe("systemctl", ["--user", "daemon-reload"]);
            return new LinuxSelfUpdateOutcome(true, true, "Debian package upgraded. Restarting…");
        }

        return FormatPrivilegedFailure(exitCode, stderr);
    }

    private static async Task<LinuxSelfUpdateOutcome> InstallTarballAsync(
        string tarballPath,
        string stagingDir,
        CancellationToken cancellationToken)
    {
        var extractDir = Path.Combine(stagingDir, "extracted");
        Directory.CreateDirectory(extractDir);
        var (tarExit, tarErr) = await RunCommandAsync("tar", ["-xzf", tarballPath, "-C", extractDir], cancellationToken).ConfigureAwait(false);
        if (tarExit != 0)
        {
            return new LinuxSelfUpdateOutcome(false, false, $"Failed to extract update archive: {tarErr}");
        }

        var installScript = Directory.GetFiles(extractDir, "install.sh", SearchOption.AllDirectories).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(installScript))
        {
            return new LinuxSelfUpdateOutcome(false, false, "Update archive did not contain install.sh.");
        }

        var (exitCode, stderr) = await RunPrivilegedAsync("/bin/bash", [installScript], cancellationToken).ConfigureAwait(false);
        if (exitCode == 0)
        {
            RunQuietProbe("systemctl", ["--user", "daemon-reload"]);
            return new LinuxSelfUpdateOutcome(true, true, "Linux package bundle upgraded. Restarting…");
        }

        return FormatPrivilegedFailure(exitCode, stderr);
    }

    private static LinuxSelfUpdateOutcome FormatPrivilegedFailure(int exitCode, string stderr)
    {
        if (exitCode is 126 or 127)
        {
            return new LinuxSelfUpdateOutcome(
                false,
                false,
                "Administrator authorization was cancelled or pkexec is unavailable. You can update manually from the release page.");
        }

        var detail = string.IsNullOrWhiteSpace(stderr)
            ? $"Installer exited with code {exitCode}."
            : stderr.Trim();
        return new LinuxSelfUpdateOutcome(false, false, $"Install failed: {detail}");
    }

    private static Task<(int ExitCode, string Stderr)> RunPrivilegedAsync(
        string command,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        if (!CommandExists("pkexec"))
        {
            return Task.FromResult((127, "pkexec is not installed."));
        }

        var args = new string[arguments.Length + 1];
        args[0] = command;
        Array.Copy(arguments, 0, args, 1, arguments.Length);
        return RunCommandAsync("pkexec", args, cancellationToken);
    }

    private static async Task<(int ExitCode, string Stderr)> RunCommandAsync(
        string fileName,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return (-1, $"Could not start {fileName}.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best-effort child cleanup on cancel.
            }

            throw;
        }
        _ = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, stderr);
    }

    private static bool CommandExists(string command)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return false;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, command);
            if (File.Exists(candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RunQuietProbe(string fileName, string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in arguments)
            {
                startInfo.ArgumentList.Add(arg);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(3000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
