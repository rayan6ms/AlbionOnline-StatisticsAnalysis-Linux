using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class TrackingDisplayCoordinatorTests
{
    [Test]
    public void DiagnosticFallback_SuppressesTransientIpcRetryFlicker()
    {
        var coordinator = new TrackingDisplayCoordinator();

        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Connecting)).Should().BeTrue();
        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Disconnected)).Should().BeTrue();
        coordinator.TryPresentDiagnostic().Should().BeTrue();

        coordinator.Source.Should().Be(TrackingDisplaySource.Diagnostic);
        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Connecting)).Should().BeFalse();
        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Disconnected)).Should().BeFalse();
        coordinator.Source.Should().Be(TrackingDisplaySource.Diagnostic);
    }

    [Test]
    public void Capturing_OverridesDiagnosticFallback()
    {
        var coordinator = new TrackingDisplayCoordinator();
        coordinator.TryPresentDiagnostic().Should().BeTrue();

        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Capturing)).Should().BeTrue();

        coordinator.Source.Should().Be(TrackingDisplaySource.Ipc);
        coordinator.IsIpcLive.Should().BeTrue();
        coordinator.TryPresentDiagnostic().Should().BeFalse();
    }

    [Test]
    public void TerminalIpcStatus_RemainsVisibleAcrossReconnectRetries()
    {
        var coordinator = new TrackingDisplayCoordinator();
        coordinator.TryPresentIpc(Update(TrackingSessionStatus.PermissionDenied)).Should().BeTrue();

        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Disconnected)).Should().BeFalse();
        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Connecting)).Should().BeFalse();
        coordinator.TryPresentDiagnostic().Should().BeFalse();
    }

    [Test]
    public void LifecycleServiceTerminalState_YieldsToRealDisconnect()
    {
        var coordinator = new TrackingDisplayCoordinator();
        coordinator.TryPresentIpc(
            Update(TrackingSessionStatus.Ready) with
            {
                SupportsLifecycleCommands = true
            }).Should().BeTrue();

        coordinator.TryPresentIpc(Update(TrackingSessionStatus.Disconnected)).Should().BeTrue();

        coordinator.IsIpcLive.Should().BeFalse();
        coordinator.TryPresentDiagnostic().Should().BeTrue();
    }

    private static TrackingSessionUpdate Update(TrackingSessionStatus status)
    {
        return new TrackingSessionUpdate(DateTimeOffset.UtcNow, status);
    }
}
