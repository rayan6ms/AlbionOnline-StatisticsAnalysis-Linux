using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class ServerContextServiceTests
{
    [Test]
    public void Constructor_NormalizesInvalidStartupServerToEurope()
    {
        var service =
            new ServerContextService(AlbionServerLocation.Unknown);

        service.Current.Should().Be(new ServerContext(
            AlbionServerLocation.Europe,
            AlbionServerLocation.Unknown,
            AlbionServerLocation.Europe));
    }

    [Test]
    public void SelectStartupDataServer_BeforeDetection_ChangesActiveData()
    {
        var service =
            new ServerContextService(AlbionServerLocation.Europe);

        var transition = service.SelectStartupDataServer(
            AlbionServerLocation.Asia);

        transition.Should().NotBeNull();
        service.Current.Should().Be(new ServerContext(
            AlbionServerLocation.Asia,
            AlbionServerLocation.Unknown,
            AlbionServerLocation.Asia));
    }

    [Test]
    public void ObserveDetectedServer_ChangesActiveDataAndRequestsRefresh()
    {
        var service =
            new ServerContextService(AlbionServerLocation.Europe);

        var transition = service.ObserveDetectedServer(
            AlbionServerLocation.America);

        transition.Should().NotBeNull();
        transition!.ActiveDataServerChanged.Should().BeTrue();
        transition.ShouldRefreshServerBoundFeatures.Should().BeTrue();
        service.Current.ActiveDataServer.Should()
            .Be(AlbionServerLocation.America);
    }

    [Test]
    public void ObserveDetectedServer_WhenDetectionIsLost_DisablesActiveData()
    {
        var service =
            new ServerContextService(AlbionServerLocation.Europe);
        service.ObserveDetectedServer(AlbionServerLocation.Asia);

        var transition = service.ObserveDetectedServer(
            AlbionServerLocation.Unknown);

        transition.Should().NotBeNull();
        transition!.ShouldRefreshServerBoundFeatures.Should().BeTrue();
        service.Current.Should().Be(new ServerContext(
            AlbionServerLocation.Europe,
            AlbionServerLocation.Unknown,
            AlbionServerLocation.Unknown));
    }

    [Test]
    public void SelectStartupDataServer_AfterDetection_KeepsDetectedDataActive()
    {
        var service =
            new ServerContextService(AlbionServerLocation.Europe);
        service.ObserveDetectedServer(AlbionServerLocation.America);

        service.SelectStartupDataServer(AlbionServerLocation.Asia);

        service.Current.Should().Be(new ServerContext(
            AlbionServerLocation.Asia,
            AlbionServerLocation.America,
            AlbionServerLocation.America));
    }

    [Test]
    public void SelectStartupDataServer_RejectsUnknown()
    {
        var service =
            new ServerContextService(AlbionServerLocation.Europe);

        var action = () => service.SelectStartupDataServer(
            AlbionServerLocation.Unknown);

        action.Should().Throw<ArgumentOutOfRangeException>();
    }
}
