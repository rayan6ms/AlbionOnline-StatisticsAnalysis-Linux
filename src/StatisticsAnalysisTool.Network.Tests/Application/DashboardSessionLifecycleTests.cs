using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using Wpf = StatisticsAnalysisTool.Models;
using WpfEnums = StatisticsAnalysisTool.Enumerations;
using static StatisticsAnalysisTool.Network.Tests.Application.DashboardStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSessionLifecycleTests
{
    private static DateTime Now => Start.AddMinutes(5).UtcDateTime;
    private static DashboardProjectionContext Context() => new(TimeZoneInfo.Utc, CultureInfo.InvariantCulture)
    { LootItem = _ => null, Translate = x => x, AreaName = x => x, TranslateValue = (x, _) => x };
    private static DashboardSessionHost Host(IDashboardSessionRecordStore store, int map = 0) => new(store, _ => new(map, 0, 4),
        combat: new((_, _) => new("1001", 7, Start.UtcDateTime), (_, _) => new(new() { Name = "Alice" }, new() { Name = "Bob" })));
    private static TrackingSessionEvent Kill(long sequence, TrackingPlayerIdentity? player = null) => Value(sequence, player) with
    { ValueKind = null, Value = 0, ReceivedAtUtc = Start.AddSeconds(sequence),
        DashboardCombat = new((int)EventCodes.Died, 200, "Enemy", 0, (player ?? Alice).CharacterName, true) };
    private static ControlledStore Store(DirectoryScope directory) => new(new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe));
    private static DashboardSessionLifecycle Lifecycle(ControlledStore store, int map = 0) => new(Host(store, map), Context());

    [TestCaseSource(nameof(ValueTypes))]
    public void SharedScopesMatchTheUnmodifiedUpstreamSwitch(int type)
        => ((int)DashboardRefreshPolicy.Scope(type)).Should().Be((int)StatisticsAnalysisTool.Network.Manager.DashboardRefreshReference
            .ResolveDashboardUpdateScope((WpfEnums.ValueType)type));
    private static IEnumerable<int> ValueTypes() => Enumerable.Range(-1, 26).Concat([int.MaxValue]);

    [TestCase(false)] [TestCase(true)]
    public async Task EntireResetOrLogoutRejoinBatchForcesRefreshBeforeItsFirstPublishedSessions(bool logout)
    {
        using var directory = new DirectoryScope(); var lifecycle = Lifecycle(Store(directory), map: 7); await lifecycle.StartAsync(Now);
        TrackingPacketSnapshot snapshot;
        if (!logout) snapshot = Snapshot(Join(1, Bob), Kill(2, Bob), Join(3), Kill(4), Join(5), Kill(6));
        else
        {
            var joined = new TrackingCharacterLifecycleEvent(1, 1, Start.AddSeconds(1), TrackingCharacterLifecycleKind.Joined, 1, Alice, new("1001", "1001"));
            var ended = new TrackingCharacterLifecycleEvent(2, 3, Start.AddSeconds(3), TrackingCharacterLifecycleKind.LogoutConfirmed, 1, Alice, new("1001", "1001"));
            var rejoined = new TrackingCharacterLifecycleEvent(3, 4, Start.AddSeconds(4), TrackingCharacterLifecycleKind.Joined, 3, Alice, new("1001", "1001"));
            snapshot = Snapshot(Join(1) with { CaptureSequence = 1 }, Kill(2) with { CaptureSequence = 2 },
                Join(3) with { CaptureSequence = 4 }, Kill(4) with { CaptureSequence = 5 }) with
            { CharacterLifecycleEvents = [joined, ended, rejoined], LatestCharacterLifecycleEvent = rejoined,
                LatestCharacterLifecycleSequence = 3, LatestCaptureSequence = 5 };
        }
        var result = await lifecycle.ApplyAsync(snapshot, Now, resetOnMapChange: !logout);
        result.Host.Files.Should().HaveCount(2); result.Host.FullRefreshVersion.Should().Be(1);
        result.LastRefreshScopes.Should().Be(DashboardUpdateScope.All); result.PendingScopes.Should().Be(DashboardUpdateScope.None);
        result.RefreshDueAtUtc.Should().BeNull(); result.Statistics!.Combat!.KillCount.Should().Be(logout ? 2 : 1);
        result.Statistics.Combat.KnockoutCount.Should().Be(logout ? 0 : 1);
        await lifecycle.ApplyAsync(snapshot, Now, resetOnMapChange: !logout); lifecycle.Current.Host.FullRefreshVersion.Should().Be(1);
    }

    [Test]
    public async Task RepairCountersUpdateImmediatelyWhileRichEconomyWaitsForItsTimer()
    {
        using var directory = new DirectoryScope(); var lifecycle = Lifecycle(Store(directory)); await lifecycle.StartAsync(Now);
        var repair = Value(2) with { ValueKind = null, Value = 0, ReceivedAtUtc = Start.AddSeconds(2), DashboardEconomy = new([new(7, 123.9)]) };
        await lifecycle.ApplyAsync(Snapshot(Join(1), repair), Now);
        var before = lifecycle.Current.Statistics!.Economy!; before.RepairCounters.Today.Should().Be(123); before.Values.RepairCosts.Should().Be(0);
        await lifecycle.RefreshAsync(Now.AddMilliseconds(500)); lifecycle.Current.Statistics!.Economy!.Values.RepairCosts.Should().Be(123.9);
        lifecycle.Current.LastRefreshScopes.Should().Be(DashboardUpdateScope.Economy);
    }

    [Test]
    public async Task RefreshRequestDoesNotInventDirtyScopesAndSeriesChangesKeepOtherSections()
    {
        using var directory = new DirectoryScope(); var lifecycle = Lifecycle(Store(directory)); await lifecycle.StartAsync(Now);
        var initial = lifecycle.Current.Statistics!;
        await lifecycle.ScheduleRefreshAsync(Now); lifecycle.Current.PendingScopes.Should().Be(DashboardUpdateScope.None);
        await lifecycle.RefreshAsync(Now.AddSeconds(1)); lifecycle.Current.Statistics.Should().BeEquivalentTo(initial);
        var selected = new HashSet<int> { 0 };
        await lifecycle.ConfigureAsync(new(DashboardTimeBuckets.Default, SelectedSeries: selected), Now, chartOnly: true); selected.Add(1);
        lifecycle.Current.LastRefreshScopes.Should().Be(DashboardUpdateScope.Chart); lifecycle.Current.Statistics!.Series.Should().ContainSingle();
        lifecycle.Current.Statistics.Economy.Should().BeEquivalentTo(initial.Economy);
        await lifecycle.RefreshAsync(Now.AddMinutes(1), chartOnly: true); lifecycle.Current.Statistics.Series.Should().ContainSingle();
        await lifecycle.ConfigureAsync(new(new(24, DashboardChartRangeUnit.Hour)), Now, chartOnly: true);
        lifecycle.Current.LastRefreshScopes.Should().Be(DashboardUpdateScope.All);
    }

    [Test]
    public async Task LifecyclePublishesDefensiveMobsRowsAndRetainsTheirIdentityAcrossUnrelatedAndHashSkippedRefreshes()
    {
        using var directory = new DirectoryScope(); var catalog = new DashboardMobCatalog([new() { UniqueName = "A", Fame = 100 }]);
        var context = Context() with { Mobs = new(() => catalog, TimeZoneInfo.Utc, () => CultureInfo.InvariantCulture,
            () => CultureInfo.InvariantCulture, () => "en-US", x => x, x => x) };
        var lifecycle = new DashboardSessionLifecycle(Host(Store(directory)), context); await lifecycle.StartAsync(Now);
        var id = lifecycle.Current.Mobs!.Rows[0].Id;
        await lifecycle.MobRowAsync(id, expanded: true, select: true, details: DashboardMobDetailGroup.Overview);
        var snapshot = lifecycle.Current; snapshot.Mobs!.Rows[0].Item.OverviewStats.Count.Should().Be(8);
        ((IList<DashboardMobDetail>)snapshot.Mobs.Rows[0].Item.OverviewStats)[0] = new("bad", "bad");
        lifecycle.Current.Mobs!.Rows[0].Item.OverviewStats[0].Name.Should().Be("FAME");
        await lifecycle.RefreshAsync(Now, chartOnly: true); lifecycle.Current.Mobs.Rows[0].Id.Should().Be(id);
        await lifecycle.RefreshAsync(Now, force: true); lifecycle.Current.Mobs.Rows[0].IsExpanded.Should().BeTrue();
        lifecycle.Current.Mobs.SelectedRowId.Should().Be(id);
        await lifecycle.MobsAsync("a", "", ""); lifecycle.Current.Mobs.Rows[0].Id.Should().NotBe(id);
        lifecycle.Current.Mobs.Rows[0].Item.OverviewStats.Should().BeEmpty(); lifecycle.Current.Mobs.SelectedRowId.Should().BeNull();
    }

    [Test]
    public async Task PruningKeepsTheHistoricalPrefixWhenEarlierLiveRowsExpire()
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var host = Host(store, map: 7); await host.LoadAsync(Now, retentionDays: 0);
        await host.ApplyAsync(Snapshot(Join(1, Bob), Kill(2, Bob), Join(3), Kill(4)), Now);
        await host.DeleteAsync(host.Current.Files.First().Session.Id); // historical prefix contains one surviving kill
        await host.ApplyAsync(Snapshot(Kill(5) with { ReceivedAtUtc = Start.AddDays(-1) }, Kill(6)), Now);
        host.Current.HistoricalEntryCounts!.Values.Single().Should().Be(1);
        await host.ApplyAsync(Snapshot(Kill(7) with { ReceivedAtUtc = Start.AddDays(2).AddMinutes(1) }), Now.AddDays(2));
        host.Current.Files.Single().Entries.Should().ContainSingle(); host.Current.HistoricalEntryCounts!.Values.Single().Should().Be(0);
    }

    [Test]
    public void ScheduleCoalescesWithoutRestartAndNullRangeRetainsDirtyBits()
    {
        var schedule = new DashboardRefreshSchedule(); schedule.Take(true).Should().Be(DashboardUpdateScope.All);
        schedule.Mark(DashboardUpdateScope.Combat); schedule.Schedule(Now); schedule.Schedule(Now.AddMilliseconds(400));
        schedule.DueAtUtc.Should().Be(Now.AddMilliseconds(500)); schedule.IsDue(Now.AddMilliseconds(499)).Should().BeFalse();
        schedule.IsDue(Now.AddMilliseconds(500)).Should().BeTrue();
        schedule.Take(false).Should().Be(DashboardUpdateScope.None); schedule.Pending.Should().Be(DashboardUpdateScope.Combat);
        schedule.DueAtUtc.Should().BeNull(); schedule.Mark(DashboardUpdateScope.Chart);
        schedule.Take(true).Should().Be(DashboardUpdateScope.Chart | DashboardUpdateScope.Combat);
        schedule.Take(true).Should().Be(DashboardUpdateScope.None);
    }

    [Test]
    public async Task IngestionDelaysOnlyDirtySectionsChartForceConsumesPendingAndHeartbeatOnlyChangesTime()
    {
        using var directory = new DirectoryScope(); var lifecycle = Lifecycle(Store(directory)); await lifecycle.StartAsync(Now);
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        lifecycle.Current.Statistics!.Summaries.Single(x => x.ValueType == 0).Metric.Value.Should().Be(0);
        lifecycle.Current.PendingScopes.Should().Be(DashboardRefreshPolicy.Scope(0));
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2), Value(3, kind: TrackingSessionValueKind.ReSpec)), Now.AddMilliseconds(300));
        lifecycle.Current.RefreshDueAtUtc.Should().Be(Now.AddMilliseconds(500));
        await lifecycle.RefreshAsync(Now.AddMilliseconds(499)); lifecycle.Current.PendingScopes.Should().NotBe(DashboardUpdateScope.None);
        var ready = await lifecycle.RefreshAsync(Now.AddMilliseconds(500));
        ready.LastRefreshScopes.Should().Be(DashboardRefreshPolicy.Scope(0) | DashboardRefreshPolicy.Scope(1));
        ready.Statistics!.Summaries.Single(x => x.ValueType == 0).Metric.Value.Should().Be(10);
        var combat = ready.Statistics.Combat;
        await lifecycle.HeartbeatAsync(Now.AddMinutes(1));
        lifecycle.Current.Statistics!.Combat.Should().BeEquivalentTo(combat);
        lifecycle.Current.Statistics.Summaries.Should().BeEquivalentTo(ready.Statistics.Summaries);
        lifecycle.Current.Statistics.SessionTime.Value.Should().BeGreaterThan(ready.Statistics.SessionTime.Value);
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2), Value(3, kind: TrackingSessionValueKind.ReSpec), Kill(4)), Now.AddMinutes(1));
        var forced = await lifecycle.RefreshAsync(Now.AddMinutes(1), chartOnly: true);
        forced.LastRefreshScopes.Should().Be(DashboardUpdateScope.Chart | DashboardUpdateScope.Combat);
        forced.Statistics!.Combat!.KillCount.Should().Be(1); forced.PendingScopes.Should().Be(DashboardUpdateScope.None);
    }

    [Test]
    public async Task MissingRangeKeepsPendingUntilASelectedRangeReturns()
    {
        using var directory = new DirectoryScope(); var lifecycle = Lifecycle(Store(directory)); await lifecycle.StartAsync(Now);
        await lifecycle.ConfigureAsync(new(null), Now); await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        await lifecycle.RefreshAsync(Now.AddSeconds(1)); lifecycle.Current.PendingScopes.Should().Be(DashboardUpdateScope.All);
        lifecycle.Current.RefreshDueAtUtc.Should().BeNull();
        var result = await lifecycle.ConfigureAsync(new(DashboardTimeBuckets.Default), Now.AddSeconds(1));
        result.PendingScopes.Should().Be(DashboardUpdateScope.None); result.Statistics!.Summaries[0].Metric.Value.Should().Be(10);
    }

    [Test]
    public async Task OrdinarySavePermitsIngestionAndOnlyAcknowledgesItsOwnVersion()
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var lifecycle = Lifecycle(store); await lifecycle.StartAsync(Now);
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2)), Now); store.BlockNext = true;
        var save = lifecycle.SaveAsync(); await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2), Value(3)), Now).WaitAsync(TimeSpan.FromSeconds(5));
            await lifecycle.RefreshAsync(Now.AddSeconds(1));
            lifecycle.Current.Statistics!.Summaries[0].Metric.Value.Should().Be(20);
        }
        finally { store.Release.TrySetResult(); }
        (await save).Should().BeTrue(); lifecycle.Current.Host.DirtySessionIds.Should().ContainSingle();
        (await store.Inner.LoadAsync()).Files.Single().Entries.Should().ContainSingle();
        (await lifecycle.SaveAsync()).Should().BeTrue(); lifecycle.Current.Host.DirtySessionIds.Should().BeEmpty();
        (await store.Inner.LoadAsync()).State!.Replay.LastSequence.Should().Be(3);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task FailedOrCancelledShutdownQuiescesThenRetriesWithoutEndingTheSession(bool cancelled)
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var lifecycle = Lifecycle(store); await lifecycle.StartAsync(Now);
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        var active = lifecycle.Current.Host.ActiveSession;
        if (cancelled)
        {
            store.BlockNext = true; using var token = new CancellationTokenSource(); var stopping = lifecycle.StopAsync(token.Token);
            await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); token.Cancel();
            await ((Func<Task>)(async () => await stopping)).Should().ThrowAsync<OperationCanceledException>();
        }
        else { store.FailNext = true; (await lifecycle.StopAsync()).Should().BeFalse(); }
        lifecycle.Current.Status.Should().Be(DashboardLifecycleStatus.Stopping); lifecycle.Current.RefreshDueAtUtc.Should().BeNull();
        (await lifecycle.ResetAsync(Now)).Should().BeFalse(); (await lifecycle.SelectAsync(null, Now)).Should().BeFalse();
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2), Value(3)), Now); lifecycle.Current.Host.Files.Single().Entries.Should().ContainSingle();
        (await lifecycle.StopAsync()).Should().BeTrue(); (await lifecycle.StopAsync()).Should().BeTrue();
        lifecycle.Current.Status.Should().Be(DashboardLifecycleStatus.Stopped); lifecycle.Current.Host.ActiveSession.Should().Be(active);
        var disk = await store.Inner.LoadAsync(); disk.Files.Single().Session.EndedAtUtc.Should().BeNull();
        var restarted = Lifecycle(Store(directory)); await restarted.StartAsync(Now.AddHours(1));
        restarted.Current.Host.ActiveSession.Should().BeNull(); restarted.Current.Host.Files.Single().Session.EndedAtUtc.Should().Be(Start.AddSeconds(2).UtcDateTime);
    }

    [Test]
    public async Task ShutdownWaitsForPriorSaveAndIncludesIngestionBeforeItsQuiescence()
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var lifecycle = Lifecycle(store); await lifecycle.StartAsync(Now);
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2)), Now); store.BlockNext = true;
        var first = lifecycle.SaveAsync(); await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2), Value(3)), Now);
        var stop = lifecycle.StopAsync(); lifecycle.Current.Status.Should().Be(DashboardLifecycleStatus.Stopping); stop.IsCompleted.Should().BeFalse();
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2), Value(3), Value(4)), Now);
        store.Release.TrySetResult(); (await first).Should().BeTrue(); (await stop).Should().BeTrue();
        (await store.Inner.LoadAsync()).Files.Single().Entries.Should().HaveCount(2);
        lifecycle.Current.Host.DirtySessionIds.Should().BeEmpty();
    }

    [Test]
    public async Task MapCallbacksReserveBeforeFailureRespectMainCharacterAndStrictFifteenMinutes()
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var shared = new DashboardMapSaveGate();
        var lifecycle = new DashboardSessionLifecycle(Host(store), Context(), shared); await lifecycle.StartAsync(Now);
        await lifecycle.ApplyAsync(Snapshot(Join(1), Value(2)), Now);
        (await lifecycle.MapChangedAsync(Now, allowedByMainCharacter: false)).Should().BeFalse(); store.FailNext = true;
        (await lifecycle.MapChangedAsync(Now)).Should().BeFalse(); store.CommitCalls.Should().Be(2);
        (await lifecycle.MapChangedAsync(Now.AddMinutes(15).AddTicks(-1))).Should().BeFalse(); store.CommitCalls.Should().Be(2);
        shared.Reserve(Now.AddMinutes(5)).Should().BeFalse();
        (await lifecycle.MapChangedAsync(Now.AddMinutes(15))).Should().BeTrue(); store.CommitCalls.Should().Be(3);
        await lifecycle.RefreshAsync(Now.AddHours(1), force: true); store.CommitCalls.Should().Be(3); // no periodic autosave
    }

    [TestCase("save")] [TestCase("end")] [TestCase("reset")] [TestCase("delete")] [TestCase("restart")]
    public async Task LiveArenaLineageFollowsActualWindowsAddVersusRebuild(string action)
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var host = Host(store, map: 7); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1, Bob), Kill(2, Bob), Join(3), Kill(4)), Now);
        var original = host.Current; original.HistoricalEntryCounts!.Values.Should().OnlyContain(x => x == 0);
        var oracle = new Wpf.DashboardStatisticsAggregator(new());
        foreach (var row in original.Files.SelectMany(x => x.Entries)) oracle.Add(Windows(row));
        switch (action)
        {
            case "save": await host.SaveAsync(); break;
            case "end": await host.EndAsync(Now); break;
            case "reset": await host.ResetAsync(Now); break;
            case "delete": await host.DeleteAsync(original.Files.First().Session.Id); break;
            case "restart": await host.SaveAsync(); host = Host(Store(directory), map: 7); await host.LoadAsync(Now); break;
        }
        var result = host.Current;
        if (action is "reset" or "delete" or "restart") oracle = new(new() { Entries = result.Files.SelectMany(x => x.Entries).Select(Windows).ToList() });
        var projected = DashboardSessionProjection.Create(result, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture,
            lootItem: _ => null, translate: x => x, areaName: x => x, translateValue: (x, _) => x).Combat!;
        var rows = oracle.GetCombatEntries(Now.AddHours(-1), Now, null, null);
        projected.KillCount.Should().Be(rows.LongCount(x => (int)x.ValueType == 18));
        projected.KnockoutCount.Should().Be(rows.LongCount(x => (int)x.ValueType == 21));
        result.Files.SelectMany(x => x.Entries).Should().OnlyContain(x => x.ValueType == 18); // records are never rewritten
    }
    private static Wpf.StatisticEntry Windows(DashboardStatisticEntry row) => new()
    { SessionId = row.SessionId, OccurredAtUtc = row.OccurredAtUtc, ValueType = (WpfEnums.ValueType)row.ValueType,
        Value = row.Value, MapType = (StatisticsAnalysisTool.Cluster.MapType)row.MapType };

    [TestCase(false)] [TestCase(true)]
    public async Task InFrameMapRebuildNormalizesEarlierSurvivorsAndKeepsLaterRowsLive(bool ordered)
    {
        using var directory = new DirectoryScope(); var host = Host(Store(directory), map: 7); await host.LoadAsync(Now);
        var events = new[] { Join(1, Bob), Kill(2, Bob), Join(3), Kill(4), Join(5), Kill(6) };
        var snapshot = Snapshot(events);
        if (ordered)
        {
            var joins = events.Where(x => x.Kind == TrackingSessionEventKind.MapChanged).Select((x, i) =>
                new TrackingCharacterLifecycleEvent(i + 1, x.Sequence, x.ObservedAt, TrackingCharacterLifecycleKind.Joined,
                    i == 0 ? 1 : 2, x.Player!, x.Zone!)).ToArray();
            snapshot = snapshot with { SessionEvents = events.Select(x => x with { CaptureSequence = x.Sequence }).ToArray(),
                CharacterLifecycleEvents = joins, LatestCharacterLifecycleEvent = joins.Last(), LatestCharacterLifecycleSequence = 3, LatestCaptureSequence = 6 };
        }
        await host.ApplyAsync(snapshot, Now, resetOnMapChange: true);
        host.Current.Files.SelectMany(x => x.Entries).Should().HaveCount(2);
        host.Current.Files.Single(x => x.Session.CharacterName == "Bob").Entries.Should().ContainSingle();
        host.Current.HistoricalEntryCounts![host.Current.Files.Single(x => x.Session.CharacterName == "Bob").Session.Id].Should().Be(1);
        host.Current.HistoricalEntryCounts[host.Current.ActiveSession!.Id].Should().Be(0);
        var combat = DashboardSessionProjection.Create(host.Current, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture,
            lootItem: _ => null, translate: x => x, areaName: x => x, translateValue: (x, _) => x).Combat!;
        (combat.KillCount, combat.KnockoutCount).Should().Be((1, 1));
    }

    [Test]
    public async Task FailedRebuildKeepsLineageAndOutOfOrderTimesCannotMoveAcrossThePrefix()
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var host = Host(store, map: 7); await host.LoadAsync(Now);
        await host.ApplyAsync(Snapshot(Join(1, Bob), Kill(2, Bob), Join(3), Kill(4)), Now);
        store.FailNext = true; (await host.DeleteAsync(host.Current.Files.First().Session.Id)).Should().BeFalse();
        host.Current.HistoricalEntryCounts!.Values.Should().OnlyContain(x => x == 0);
        await host.DeleteAsync(host.Current.Files.First().Session.Id);
        await host.ApplyAsync(Snapshot(Kill(5) with { ReceivedAtUtc = Start.AddSeconds(1) }), Now);
        var file = host.Current.Files.Single(); file.Entries.Select(x => x.OccurredAtUtc).Should().Equal(Start.AddSeconds(4).UtcDateTime, Start.AddSeconds(1).UtcDateTime);
        host.Current.HistoricalEntryCounts![file.Session.Id].Should().Be(1);
        host.Current.HistoricalEntries().Should().ContainSingle().Which.OccurredAtUtc.Should().Be(Start.AddSeconds(4).UtcDateTime);
        await host.SaveAsync(); host.Current.HistoricalEntryCounts![file.Session.Id].Should().Be(1);
    }

    [Test]
    public async Task ProjectionFailureClearsStaleImageAndForcedRetryRestoresIt()
    {
        using var directory = new DirectoryScope(); var store = Store(directory); var fail = true;
        var context = Context() with { CurrentLocalPlayerName = () => fail ? throw new InvalidOperationException("fixture projection") : "Alice" };
        var lifecycle = new DashboardSessionLifecycle(Host(store), context); await lifecycle.StartAsync(Now);
        lifecycle.Current.Status.Should().Be(DashboardLifecycleStatus.Faulted); lifecycle.Current.Statistics.Should().BeNull();
        lifecycle.Current.PendingScopes.Should().Be(DashboardUpdateScope.All);
        (await lifecycle.SaveAsync()).Should().BeTrue(); lifecycle.Current.Status.Should().Be(DashboardLifecycleStatus.Faulted);
        lifecycle.Current.Error.Should().Be("fixture projection"); fail = false;
        await lifecycle.RefreshAsync(Now, force: true); lifecycle.Current.Status.Should().Be(DashboardLifecycleStatus.Ready);
        lifecycle.Current.Statistics.Should().NotBeNull(); lifecycle.Current.Error.Should().BeNull();
        var current = lifecycle.Current; ((IList<DashboardChartSeries>)current.Statistics!.Series)[0] = new(900, []);
        lifecycle.Current.Statistics!.Series[0].ValueType.Should().Be(0);
    }

    private sealed class ControlledStore(IDashboardSessionRecordStore inner) : IDashboardSessionRecordStore
    {
        internal IDashboardSessionRecordStore Inner => inner;
        public AlbionServerLocation Server => inner.Server;
        internal bool FailNext, BlockNext;
        internal int CommitCalls;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<DashboardSessionStoreLoadResult> LoadAsync(CancellationToken cancellationToken = default) => inner.LoadAsync(cancellationToken);
        public async Task<DashboardSessionStoreWriteResult> CommitAsync(IReadOnlyList<DashboardSessionRecordFile> files,
            DashboardReplayStorageState state, Guid expectedRevision, CancellationToken cancellationToken = default)
        {
            CommitCalls++; if (FailNext) { FailNext = false; return new(false, "fixture failure"); }
            if (BlockNext) { BlockNext = false; Entered.TrySetResult(); await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken); }
            return await inner.CommitAsync(files, state, expectedRevision, cancellationToken);
        }
    }
}
