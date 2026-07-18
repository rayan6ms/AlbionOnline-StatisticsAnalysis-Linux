using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public class AlbionServerDetectionStateMachineTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Observe_RequiresFiveSecondsOfStableTraffic()
    {
        var detector = new AlbionServerDetectionStateMachine();

        detector.Observe(AlbionServerLocation.Europe, Now)
            .Should().BeNull();
        detector.Observe(
                AlbionServerLocation.Europe,
                Now.AddSeconds(4.999))
            .Should().BeNull();
        var transition = detector.Observe(
            AlbionServerLocation.Europe,
            Now.AddSeconds(5));

        transition.Should().Be(new AlbionServerTransition(
            AlbionServerLocation.Unknown,
            AlbionServerLocation.Europe,
            Now.AddSeconds(5)));
        detector.Current.Should().Be(AlbionServerLocation.Europe);
        detector.Candidate.Should().Be(AlbionServerLocation.Unknown);
    }

    [Test]
    public void Observe_WhenCandidateChanges_RestartsStabilityWindow()
    {
        var detector = new AlbionServerDetectionStateMachine();

        detector.Observe(AlbionServerLocation.America, Now);
        detector.Observe(
            AlbionServerLocation.Asia,
            Now.AddSeconds(4));
        detector.Observe(
                AlbionServerLocation.Asia,
                Now.AddSeconds(8))
            .Should().BeNull();
        detector.Observe(
                AlbionServerLocation.Asia,
                Now.AddSeconds(9))
            .Should().NotBeNull();

        detector.Current.Should().Be(AlbionServerLocation.Asia);
    }

    [Test]
    public void Observe_WhenKnownServerChanges_TransitionsThroughUnknown()
    {
        var detector = CreateDetected(AlbionServerLocation.America);

        var lost = detector.Observe(
            AlbionServerLocation.Europe,
            Now.AddSeconds(10));
        var stillWaiting = detector.Observe(
            AlbionServerLocation.Europe,
            Now.AddSeconds(14));
        var detected = detector.Observe(
            AlbionServerLocation.Europe,
            Now.AddSeconds(15));

        lost.Should().Be(new AlbionServerTransition(
            AlbionServerLocation.America,
            AlbionServerLocation.Unknown,
            Now.AddSeconds(10)));
        stillWaiting.Should().BeNull();
        detected.Should().Be(new AlbionServerTransition(
            AlbionServerLocation.Unknown,
            AlbionServerLocation.Europe,
            Now.AddSeconds(15)));
    }

    [Test]
    public void Observe_PreviousServerTraffic_RestartsCandidateWindow()
    {
        var detector = CreateDetected(AlbionServerLocation.America);
        detector.Observe(
            AlbionServerLocation.Europe,
            Now.AddSeconds(10));

        detector.Observe(
                AlbionServerLocation.America,
                Now.AddSeconds(11))
            .Should().BeNull();

        detector.Current.Should().Be(AlbionServerLocation.Unknown);
        detector.Candidate.Should().Be(AlbionServerLocation.America);
    }

    [Test]
    public void Observe_UnknownTraffic_IsIgnored()
    {
        var detector = new AlbionServerDetectionStateMachine();

        detector.Observe(AlbionServerLocation.Unknown, Now)
            .Should().BeNull();

        detector.Current.Should().Be(AlbionServerLocation.Unknown);
        detector.Candidate.Should().Be(AlbionServerLocation.Unknown);
        detector.LastServerPacketObservedAt.Should().BeNull();
    }

    private static AlbionServerDetectionStateMachine CreateDetected(
        AlbionServerLocation server)
    {
        var detector = new AlbionServerDetectionStateMachine();
        detector.Observe(server, Now);
        detector.Observe(server, Now.AddSeconds(5));
        return detector;
    }
}
