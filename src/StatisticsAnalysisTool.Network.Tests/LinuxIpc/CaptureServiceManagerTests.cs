using System.ComponentModel;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxIpc;

namespace StatisticsAnalysisTool.Network.Tests.LinuxIpc;

[TestFixture]
[Platform("Linux")]
public class CaptureServiceManagerTests
{
    [Test]
    public async Task EnsureStarted_WhenUnitIsActive_DoesNotStartAgain()
    {
        var runner = new FakeRunner(
            Result("loaded"),
            Result("active"));
        var manager = new CaptureServiceManager(runner);

        var result = await manager.EnsureStartedAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.Running);
        runner.Commands.Should().HaveCount(2);
    }

    [Test]
    public async Task EnsureStarted_WhenUnitIsInactive_StartsAndVerifiesIt()
    {
        var runner = new FakeRunner(
            Result("loaded"),
            Result("inactive"),
            Result(),
            Result("active"));
        var manager = new CaptureServiceManager(runner);

        var result = await manager.EnsureStartedAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.Started);
        runner.Commands[2].Should().Equal(
            "--user",
            "start",
            CaptureServiceManager.UnitName);
    }

    [Test]
    public async Task EnsureStarted_WhenUnitIsMissing_ReportsNotInstalled()
    {
        var manager = new CaptureServiceManager(new FakeRunner(Result("not-found")));

        var result = await manager.EnsureStartedAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.NotInstalled);
        result.Message.Should().Be("Capture service is not installed.");
    }

    [Test]
    public async Task EnsureStarted_WhenStartFails_ReturnsUsefulFailure()
    {
        var runner = new FakeRunner(
            Result("loaded"),
            Result("inactive"),
            new SystemdCommandResult(1, string.Empty, "start denied"));
        var manager = new CaptureServiceManager(runner);

        var result = await manager.EnsureStartedAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.Failed);
        result.Message.Should().Contain("start denied");
    }

    [Test]
    public async Task EnsureStarted_WhenSystemctlIsUnavailable_ReturnsUnavailable()
    {
        var manager = new CaptureServiceManager(new ThrowingRunner());

        var result = await manager.EnsureStartedAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.Unavailable);
        result.Message.Should().Contain("systemctl missing");
    }

    [Test]
    public async Task Stop_WhenUnitIsActive_StopsIt()
    {
        var runner = new FakeRunner(
            Result("loaded"),
            Result("active"),
            Result());
        var manager = new CaptureServiceManager(runner);

        var result = await manager.StopAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.Stopped);
        runner.Commands.Should().HaveCount(3);
        runner.Commands[2].Should().Equal(
            "--user",
            "stop",
            CaptureServiceManager.UnitName);
    }

    [Test]
    public async Task Stop_WhenUnitIsInactive_DoesNotInvokeStop()
    {
        var runner = new FakeRunner(
            Result("loaded"),
            Result("inactive"));
        var manager = new CaptureServiceManager(runner);

        var result = await manager.StopAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.Stopped);
        runner.Commands.Should().HaveCount(2);
    }

    [Test]
    public async Task Stop_WhenUnitIsMissing_ReportsNotInstalled()
    {
        var manager = new CaptureServiceManager(new FakeRunner(Result("not-found")));

        var result = await manager.StopAsync();

        result.Status.Should().Be(CaptureServiceActivationStatus.NotInstalled);
    }

    private static SystemdCommandResult Result(string output = "")
    {
        return new SystemdCommandResult(0, output, string.Empty);
    }

    private sealed class FakeRunner(params SystemdCommandResult[] results)
        : ISystemdUserCommandRunner
    {
        private readonly Queue<SystemdCommandResult> _results = new(results);

        public List<IReadOnlyList<string>> Commands { get; } = [];

        public Task<SystemdCommandResult> RunAsync(
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken)
        {
            Commands.Add(arguments.ToArray());
            return Task.FromResult(_results.Dequeue());
        }
    }

    private sealed class ThrowingRunner : ISystemdUserCommandRunner
    {
        public Task<SystemdCommandResult> RunAsync(
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken)
        {
            throw new Win32Exception("systemctl missing");
        }
    }
}
