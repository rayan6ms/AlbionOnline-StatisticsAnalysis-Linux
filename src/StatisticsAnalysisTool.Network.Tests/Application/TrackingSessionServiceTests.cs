using System.Runtime.CompilerServices;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class TrackingSessionServiceTests
{
    [Test]
    public async Task RunAsync_PublishesUpdatesAndRetainsCurrentState()
    {
        var snapshot = new TrackingPacketAccumulator().CreateSnapshot();
        var updates = new[]
        {
            new TrackingSessionUpdate(DateTimeOffset.UtcNow, TrackingSessionStatus.Connecting),
            new TrackingSessionUpdate(DateTimeOffset.UtcNow, TrackingSessionStatus.Capturing, snapshot)
        };
        var source = new TestTrackingSessionSource(updates);
        var service = new TrackingSessionService(source);
        var observed = new List<TrackingSessionUpdate>();
        service.Updated += (_, update) => observed.Add(update);

        await service.RunAsync(CancellationToken.None);

        observed.Should().Equal(updates);
        service.Current.Should().Be(updates[^1]);
    }

    private sealed class TestTrackingSessionSource(IReadOnlyList<TrackingSessionUpdate> updates)
        : ITrackingSessionSource
    {
        public async IAsyncEnumerable<TrackingSessionUpdate> ReadAllAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var update in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
                await Task.Yield();
            }
        }
    }
}
