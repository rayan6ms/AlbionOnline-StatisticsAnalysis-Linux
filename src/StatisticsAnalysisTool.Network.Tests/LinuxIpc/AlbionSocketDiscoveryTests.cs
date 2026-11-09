using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxProbe;

namespace StatisticsAnalysisTool.Network.Tests.LinuxIpc;

[TestFixture]
public sealed class AlbionSocketDiscoveryTests
{
    [Test]
    public void CreateBpfFilter_WhenNoSocketsDetected_ReturnsUpstreamPhotonAndFragmentFilter()
    {
        var filter = AlbionSocketDiscovery.CreateBpfFilter([]);

        filter.Should().Be(AlbionSocketDiscovery.DefaultAlbionPacketFilter);
        filter.Should().Contain("port 5055");
        filter.Should().Contain("port 5056");
        filter.Should().Contain("port 5058");
        filter.Should().Contain("ip[6:2] & 0x3fff != 0");
    }

    [Test]
    public void CreateBpfFilter_WhenSocketsDetected_IncludesDiscoveredEndpointsStandardPortsAndFragments()
    {
        var sockets = new[]
        {
            new AlbionUdpSocket("192.168.0.10", 40000, "5.188.125.15", 5056),
            new AlbionUdpSocket("192.168.0.10", 40001, "5.188.125.56", 4535)
        };

        var filter = AlbionSocketDiscovery.CreateBpfFilter(sockets);

        filter.Should().Contain("host 5.188.125.15");
        filter.Should().Contain("host 5.188.125.56");
        filter.Should().Contain("port 4535");
        filter.Should().Contain("port 5055");
        filter.Should().Contain("port 5056");
        filter.Should().Contain("port 5058");
        filter.Should().Contain("ip[6:2] & 0x3fff != 0");
    }
}
