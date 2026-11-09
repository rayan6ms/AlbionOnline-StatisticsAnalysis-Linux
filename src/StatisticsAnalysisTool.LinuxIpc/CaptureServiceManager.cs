using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace StatisticsAnalysisTool.LinuxIpc;

public enum CaptureServiceActivationStatus
{
    Running,
    Started,
    Stopped,
    NotInstalled,
    Unavailable,
    Failed
}

public sealed record CaptureServiceActivationResult(
    CaptureServiceActivationStatus Status,
    string Message)
{
    public bool IsRunning =>
        Status is CaptureServiceActivationStatus.Running
            or CaptureServiceActivationStatus.Started;
}

public sealed class CaptureServiceManager
{
    public const string UnitName = "albion-statistics-analysis-capture.service";

    private readonly ISystemdUserCommandRunner _commandRunner;

    public CaptureServiceManager()
        : this(new SystemdUserCommandRunner())
    {
    }

    internal CaptureServiceManager(ISystemdUserCommandRunner commandRunner)
    {
        _commandRunner = commandRunner;
    }

    public async Task<CaptureServiceActivationResult> EnsureStartedAsync(
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux())
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                "The managed capture service is only available on Linux.");
        }

        SystemdCommandResult loadState;
        try
        {
            loadState = await ShowPropertyAsync("LoadState", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException
                                       or InvalidOperationException
                                       or Win32Exception)
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                $"The systemd user service manager is unavailable: {ex.Message}");
        }

        var loadStateValue = loadState.StandardOutput.Trim();
        if (loadState.ExitCode != 0 && string.IsNullOrWhiteSpace(loadStateValue))
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                DescribeFailure("Could not query the capture service", loadState));
        }

        if (!string.Equals(loadStateValue, "loaded", StringComparison.Ordinal))
        {
            return Result(
                CaptureServiceActivationStatus.NotInstalled,
                "Capture service is not installed.");
        }

        try
        {
            var activeState = await ShowPropertyAsync("ActiveState", cancellationToken).ConfigureAwait(false);
            if (IsActive(activeState))
            {
                return Result(
                    CaptureServiceActivationStatus.Running,
                    "Capture service is running.");
            }

            var start = await _commandRunner
                .RunAsync(["--user", "start", UnitName], cancellationToken)
                .ConfigureAwait(false);
            if (start.ExitCode != 0)
            {
                return Result(
                    CaptureServiceActivationStatus.Failed,
                    DescribeFailure("Capture service could not be started", start));
            }

            activeState = await ShowPropertyAsync("ActiveState", cancellationToken).ConfigureAwait(false);
            if (!IsActive(activeState))
            {
                return Result(
                    CaptureServiceActivationStatus.Failed,
                    DescribeFailure("Capture service did not become active", activeState));
            }

            return Result(
                CaptureServiceActivationStatus.Started,
                "Capture service started.");
        }
        catch (Exception ex) when (ex is IOException
                                       or InvalidOperationException
                                       or Win32Exception)
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                $"The systemd user service manager is unavailable: {ex.Message}");
        }
    }

    public async Task<CaptureServiceActivationResult> StopAsync(
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux())
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                "The managed capture service is only available on Linux.");
        }

        SystemdCommandResult loadState;
        try
        {
            loadState = await ShowPropertyAsync("LoadState", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException
                                       or InvalidOperationException
                                       or Win32Exception)
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                $"The systemd user service manager is unavailable: {ex.Message}");
        }

        var loadStateValue = loadState.StandardOutput.Trim();
        if (loadState.ExitCode != 0 && string.IsNullOrWhiteSpace(loadStateValue))
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                DescribeFailure("Could not query the capture service", loadState));
        }

        if (!string.Equals(loadStateValue, "loaded", StringComparison.Ordinal))
        {
            return Result(
                CaptureServiceActivationStatus.NotInstalled,
                "Capture service is not installed.");
        }

        try
        {
            var activeState = await ShowPropertyAsync("ActiveState", cancellationToken).ConfigureAwait(false);
            if (!IsActive(activeState))
            {
                return Result(
                    CaptureServiceActivationStatus.Stopped,
                    "Capture service is already stopped.");
            }

            var stop = await _commandRunner
                .RunAsync(["--user", "stop", UnitName], cancellationToken)
                .ConfigureAwait(false);
            if (stop.ExitCode != 0)
            {
                return Result(
                    CaptureServiceActivationStatus.Failed,
                    DescribeFailure("Capture service could not be stopped", stop));
            }

            return Result(
                CaptureServiceActivationStatus.Stopped,
                "Capture service stopped.");
        }
        catch (Exception ex) when (ex is IOException
                                       or InvalidOperationException
                                       or Win32Exception)
        {
            return Result(
                CaptureServiceActivationStatus.Unavailable,
                $"The systemd user service manager is unavailable: {ex.Message}");
        }
    }

    private Task<SystemdCommandResult> ShowPropertyAsync(
        string property,
        CancellationToken cancellationToken)
    {
        return _commandRunner.RunAsync(
            ["--user", "show", $"--property={property}", "--value", UnitName],
            cancellationToken);
    }

    private static bool IsActive(SystemdCommandResult result)
    {
        var state = result.StandardOutput.Trim();
        return result.ExitCode == 0
               && state is "active" or "activating";
    }

    private static CaptureServiceActivationResult Result(
        CaptureServiceActivationStatus status,
        string message)
    {
        return new CaptureServiceActivationResult(status, message);
    }

    private static string DescribeFailure(string prefix, SystemdCommandResult result)
    {
        var detail = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StandardOutput.Trim()
            : result.StandardError.Trim();
        return string.IsNullOrWhiteSpace(detail)
            ? $"{prefix} (systemctl exit code {result.ExitCode})."
            : $"{prefix}: {detail}";
    }
}

internal interface ISystemdUserCommandRunner
{
    Task<SystemdCommandResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken);
}

internal sealed record SystemdCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);

internal sealed class SystemdUserCommandRunner : ISystemdUserCommandRunner
{
    public async Task<SystemdCommandResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "systemctl",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Could not start systemctl.");
        var standardOutput = new StringBuilder();
        var standardError = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                standardOutput.AppendLine(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                standardError.AppendLine(e.Data);
            }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            process.WaitForExit();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw;
        }

        return new SystemdCommandResult(
            process.ExitCode,
            standardOutput.ToString(),
            standardError.ToString());
    }
}
