using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CharacterSessionLifecycleTests
{
    private static readonly DateTime Start = new(2026, 10, 6, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Dashboard_RepeatedNameAndServerPreserveSession()
    {
        var active = Create();
        var transition = CharacterSessionLifecycle.StartDashboard(active, "Alice", active.Server, Start.AddHours(1));
        transition.Changed.Should().BeFalse();
        transition.Current.Should().BeSameAs(active);
    }

    [TestCase("alice", AlbionServerLocation.Europe)]
    [TestCase("Alice ", AlbionServerLocation.Europe)]
    [TestCase("Alice", AlbionServerLocation.Asia)]
    public void Dashboard_ExactNameOrServerChangeCreatesNewSession(string name, AlbionServerLocation server)
    {
        var active = Create();
        var transition = CharacterSessionLifecycle.StartDashboard(active, name, server, Start.AddMinutes(1));
        transition.Changed.Should().BeTrue();
        transition.Current!.Id.Should().NotBe(active.Id).And.NotBeEmpty();
        transition.Current.CharacterName.Should().Be(name);
        transition.Current.Server.Should().Be(server);
        transition.Previous!.EndedAtUtc.Should().Be(Start.AddMinutes(1));
        active.EndedAtUtc.Should().BeNull();
    }

    [Test]
    public void Dashboard_ModelNormalizesNullNameButHostMustGateIncompleteLogin()
    {
        CharacterSessionLifecycle.StartDashboard(null, null, AlbionServerLocation.Unknown, Start)
            .Current!.CharacterName.Should().BeEmpty();
    }

    [Test]
    public void Dashboard_SwitchTimeIsVerbatimWhileExplicitEndClamps()
    {
        var active = Create();
        var earlier = Start.AddMinutes(-1);
        CharacterSessionLifecycle.StartDashboard(active, "Bob", active.Server, earlier)
            .Previous!.EndedAtUtc.Should().Be(earlier);
        CharacterSessionLifecycle.End(active, earlier)!.EndedAtUtc.Should().Be(Start);
        CharacterSessionLifecycle.End(null, Start).Should().BeNull();
    }

    [Test]
    public void Dashboard_LoadClosesAtLastEntryOrStartAndPreservesClosedSession()
    {
        var active = Create();
        CharacterSessionLifecycle.RecoverDashboard(active, []).EndedAtUtc.Should().Be(Start);
        CharacterSessionLifecycle.RecoverDashboard(active, [Start.AddHours(1), Start.AddMinutes(1)])
            .EndedAtUtc.Should().Be(Start.AddHours(1));
        CharacterSessionLifecycle.RecoverDashboard(active, [Start.AddSeconds(-1)]).EndedAtUtc.Should().Be(Start);
        var closed = active with { EndedAtUtc = Start.AddMinutes(1) };
        CharacterSessionLifecycle.RecoverDashboard(closed, [Start.AddHours(1)]).Should().BeSameAs(closed);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \t")]
    public void Gathering_BlankNameDoesNotReplaceAnActiveSession(string? name)
    {
        var active = Create();
        var result = CharacterSessionLifecycle.StartGathering(active, name, Start.AddMinutes(1));
        result.Changed.Should().BeFalse();
        result.Current.Should().BeSameAs(active);
        CharacterSessionLifecycle.StartGathering(null, name, Start).Current.Should().BeNull();
    }

    [Test]
    public void Gathering_NameOnlyKeyRequiresHostServerIsolation()
    {
        var active = Create();
        CharacterSessionLifecycle.StartGathering(active, "Alice", Start.AddHours(1), server: AlbionServerLocation.Asia)
            .Current.Should().BeSameAs(active);
        CharacterSessionLifecycle.StartGathering(active, "alice", Start.AddHours(1))
            .Current!.Id.Should().NotBe(active.Id);
    }

    [Test]
    public void Gathering_ResetReplacesOnlyAnActiveSession()
    {
        var active = Create();
        var reset = CharacterSessionLifecycle.ResetGathering(active, Start.AddHours(1))!;
        reset.Id.Should().NotBe(active.Id);
        reset.CharacterName.Should().Be(active.CharacterName);
        reset.Server.Should().Be(active.Server);
        reset.StartedAtUtc.Should().Be(Start.AddHours(1));
        reset.EndedAtUtc.Should().BeNull();
        CharacterSessionLifecycle.ResetGathering(null, Start).Should().BeNull();
    }

    [TestCase(-365, 365)]
    [TestCase(30, 30)]
    [TestCase(0, 1)]
    public void Retention_DashboardUsesUtcDateAndSignedConfiguration(int configuredDays, int days)
    {
        var cutoff = CharacterSessionRetention.DashboardCutoff(Start, configuredDays);
        cutoff.Should().Be(Start.Date.AddDays(-days));
        var entries = new[] { cutoff.AddTicks(-1), cutoff, cutoff.AddHours(1) };
        entries.Where(x => x >= cutoff).Should().Equal(cutoff, cutoff.AddHours(1));
    }

    [Test]
    public void Retention_GatheringUsesThreeCalendarYearsAndStrictInstantBoundary()
    {
        var leapDay = new DateTime(2028, 2, 29, 12, 34, 56, DateTimeKind.Utc);
        var cutoff = CharacterSessionRetention.GatheringCutoff(leapDay);
        cutoff.Should().Be(new DateTime(2025, 2, 28, 12, 34, 56, DateTimeKind.Utc));
        var rows = new[] { cutoff.AddTicks(-1), cutoff, cutoff.AddTicks(1) };
        rows.Where(x => x >= cutoff).Should().Equal(cutoff, cutoff.AddTicks(1));
    }

    private static CharacterTrackingSession Create()
        => new(Guid.NewGuid(), Start, "Alice", AlbionServerLocation.Europe);
}
