using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceAcquisitionTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceReplayTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentGatheringPriceTimelineLifecycleTests
{
    private static ItemCatalogEntry[] RawEntries() =>
    [
        new ItemCatalogEntry(50, "WOOD", new Dictionary<string, string>(), 4, 0, "", "wood", "")
            { GatheringMetadata = new("wood", "7"), ItemType = ItemCatalogType.Simple },
        new ItemCatalogEntry(51, "FISH", new Dictionary<string, string>(), 4, 0, "", "", "")
            { GatheringMetadata = new("", "11"), ItemType = ItemCatalogType.Simple }
    ];

    private static GatheringItemCatalog GatheringCatalog() => new(new(RawEntries()), CultureInfo.InvariantCulture);

    private static GatheringProjectionContext ProjectionContext() => new(
        TimeZoneInfo.Utc,
        CultureInfo.GetCultureInfo("en-US"),
        name => name == "WOOD" ? "wood" : null,
        (index, _, instance) => $"{index} {instance}",
        _ => GatheringClusterType.Black,
        "All",
        "No data",
        "Other");

    private static void AddHarvest(CharacterCaptureFixtures capture, long resource = 20, int item = 50, DateTimeOffset? at = null)
    {
        var t = at ?? capture.Next();
        capture.Add(4, (short)EventCodes.HarvestFinished,
            new() { [0] = 100L, [3] = resource, [4] = item, [5] = 3 }, t, t);
    }

    private static void AddPrice(CharacterCaptureFixtures capture, int index, long value, DateTimeOffset? at = null)
    {
        var t = at ?? capture.Next();
        capture.Add(4, (short)EventCodes.NewSimpleItem,
            new() { [0] = 800L, [1] = index, [4] = value }, t, t);
    }

    private static GlobalSaveCoordinator GlobalCoordinator(GatheringSessionLifecycle gathering)
    {
        var participants = GlobalSaveFanOut.TrackingOrder.ToDictionary(
            feature => feature,
            feature => feature == TrackingSaveFeature.Gathering
                ? SessionGlobalSaveParticipants.Gathering(gathering)
                : new GlobalSaveParticipant((_, _) => Task.CompletedTask, _ => Task.CompletedTask, (_, _) => Task.CompletedTask));
        return new(participants, new(
            _ => Task.CompletedTask,
            () => true,
            _ => Task.CompletedTask,
            () => { },
            _ => { }));
    }

    [Test]
    public async Task Store_PersistsAtomicallyWithPrivatePermissionsPreservesPriorOnFaultAndRejectsMalformedOrSymlinks()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var store = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe);

        // Absent file returns empty cleanly without creating directories.
        var initial = await store.LoadAsync();
        initial.Recovery.Should().BeNull();
        initial.Error.Should().BeNull();
        Directory.Exists(store.Scope.Directory).Should().BeFalse();

        var timeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 120_000, at: Target.AddSeconds(2));
        await timeline.AcquireAsync(capture.Snapshot());
        var rec1 = await timeline.CaptureRecoveryAsync();

        var write1 = await store.SaveAsync(rec1);
        write1.Succeeded.Should().BeTrue();
        var filePath = Path.Combine(store.Scope.Directory, CurrentGatheringPriceTimelineStore.StateName);
        File.Exists(filePath).Should().BeTrue();
        Directory.GetFiles(store.Scope.Directory, "*.tmp").Should().BeEmpty();
        if (OperatingSystem.IsLinux())
        {
            File.GetUnixFileMode(store.Scope.Directory).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.GetUnixFileMode(filePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        // Fault during second save preserves rec1 intact on disk.
        AddPrice(capture, 50, 500_000, at: Target.AddSeconds(3));
        await timeline.AcquireAsync(capture.Snapshot());
        var rec2 = await timeline.CaptureRecoveryAsync();
        var failing = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe, _ => throw new IOException("disk full"));
        var write2 = await failing.SaveAsync(rec2);
        write2.Succeeded.Should().BeFalse();
        write2.Error.Should().Contain("disk full");

        var loaded = await store.LoadAsync();
        loaded.Error.Should().BeNull();
        loaded.Recovery!.Checkpoint.LastSequence.Should().Be(1);

        // Envelope validation rejects wrong server scope without overwriting disk.
        var badScope = await store.SaveAsync(rec2 with { Scope = paths.ForServer(AlbionServerLocation.Asia) });
        badScope.Succeeded.Should().BeFalse();
        (await store.LoadAsync()).Recovery!.Checkpoint.LastSequence.Should().Be(1);

        // Malformed JSON on disk surfaces an error without destroying the file.
        await File.WriteAllTextAsync(filePath, "{ invalid json");
        var malformed = await store.LoadAsync();
        malformed.Recovery.Should().BeNull();
        malformed.Error.Should().NotBeNullOrWhiteSpace();
        (await File.ReadAllTextAsync(filePath)).Should().Be("{ invalid json");

        // Symlink file rejected on both load and save.
        File.Delete(filePath);
        var realTarget = Path.Combine(dir.Path, "target.json");
        await File.WriteAllTextAsync(realTarget, "{}");
        File.CreateSymbolicLink(filePath, realTarget);
        (await store.LoadAsync()).Error.Should().Contain("symbolic links");
        (await store.SaveAsync(rec1)).Error.Should().Contain("symbolic links");
    }

    [Test]
    public async Task Lifecycle_AppliesWitnessedTimelineUpdatesStatisticsAndSurvivesFullRestart()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var scope = paths.ForServer(AlbionServerLocation.Europe);

        // Seal a pre-capture prefix for WOOD = 100_000 (integer unit value = 10).
        var pre = new CurrentEstimatedPriceAcquisition(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        var woodSeed = Event() with { Input = Event().Input with { Item = Event().Input.Item! with { ItemIndex = 50, MarketValueInternal = 100_000 } } };
        await pre.AcquireAsync(Snapshot(woodSeed));
        var seed = await pre.SealForTimelineAsync(Target);

        var timeline1 = await CurrentGatheringPriceTimeline.FromSeedAsync(paths, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now), seed);
        var timelineStore = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe);
        var recordStore = new GatheringSessionRecordStore(scope.Directory, AlbionServerLocation.Europe);
        var life1 = new GatheringSessionLifecycle(recordStore, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: timeline1, timelineStore: timelineStore);

        (await life1.StartAsync(Target.UtcDateTime)).Status.Should().Be(GatheringLifecycleStatus.Ready);

        // Older capture before seed target is blocked with WaitingForPriceBaseline and zero consumption.
        var tooOld = new CharacterCaptureFixtures { CaptureStartedAt = Target.AddHours(-1) };
        tooOld.Join(at: Target.AddHours(-1).AddSeconds(1));
        AddHarvest(tooOld, resource: 10, item: 50, at: Target.AddHours(-1).AddSeconds(2));
        var blocked = await life1.ApplyAsync(tooOld.Snapshot(), Target.UtcDateTime);
        blocked.Status.Should().Be(GatheringLifecycleStatus.WaitingForPriceBaseline);
        blocked.Host.Rows.Should().BeEmpty();

        // Target capture: Harvest #1 (3 units * 10 = 30), then price rises to 200_000 (unit 20), then Harvest #2 (3 * 20 = 60).
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddHarvest(capture, resource: 20, item: 50, at: Target.AddSeconds(2));
        AddPrice(capture, 50, 200_000, at: Target.AddSeconds(3));
        AddHarvest(capture, resource: 21, item: 50, at: Target.AddSeconds(4));

        var applied1 = await life1.ApplyAsync(capture.Snapshot(), Target.AddSeconds(5).UtcDateTime);
        applied1.Status.Should().Be(GatheringLifecycleStatus.Ready);
        applied1.Host.HasIncompleteContext.Should().BeFalse();
        applied1.Host.Rows.Select(x => x.EstimatedMarketValueInternal).Should().Equal(100_000L, 200_000L);
        applied1.Statistics!.TotalValue.Should().Be(90); // 3*10 + 3*20

        // Simulate full process restart: brand-new fresh timeline & lifecycle load persisted recovery automatically!
        var timeline2 = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        var life2 = new GatheringSessionLifecycle(
            new GatheringSessionRecordStore(scope.Directory, AlbionServerLocation.Europe),
            GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: timeline2,
            timelineStore: new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe));

        (await life2.StartAsync(Target.AddSeconds(6).UtcDateTime)).Status.Should().Be(GatheringLifecycleStatus.Ready);
        timeline2.Checkpoint.CaptureStartedAt.Should().Be(Target);
        timeline2.Checkpoint.LastSequence.Should().Be(1);

        // New harvest in the same capture after restart inherits restored price 200_000 without needing old price events!
        AddHarvest(capture, resource: 22, item: 50, at: Target.AddSeconds(7));
        var snapAfterRestart = capture.Snapshot() with { CurrentEstimatedPriceEvents = [] };
        var applied2 = await life2.ApplyAsync(snapAfterRestart, Target.AddSeconds(8).UtcDateTime);
        applied2.Status.Should().Be(GatheringLifecycleStatus.Ready);
        applied2.Host.HasIncompleteContext.Should().BeFalse();
        applied2.Host.Rows.Should().HaveCount(3);
        applied2.Host.Rows[2].EstimatedMarketValueInternal.Should().Be(200_000L);
        applied2.Statistics!.TotalValue.Should().Be(150); // 30 + 60 + 60
    }

    [Test]
    public async Task Lifecycle_TimelineSaveFailureBlocksHostCommitAndRetrySucceedsWithoutRewitnessing()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var scope = paths.ForServer(AlbionServerLocation.Europe);
        var failTimeline = true;
        var witnessCalls = 0;

        var timeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => { witnessCalls++; return true; }, (_, _) => { }, (_, _, _) => { }, () => Now));
        var timelineStore = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe,
            _ => { if (failTimeline) throw new IOException("timeline disk fault"); });
        var recordStore = new GatheringSessionRecordStore(scope.Directory, AlbionServerLocation.Europe);
        var life = new GatheringSessionLifecycle(recordStore, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: timeline, timelineStore: timelineStore);

        (await life.StartAsync(Target.UtcDateTime)).Status.Should().Be(GatheringLifecycleStatus.Ready);
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 300_000, at: Target.AddSeconds(2));
        AddHarvest(capture, resource: 20, item: 50, at: Target.AddSeconds(3));
        var snap = capture.Snapshot();

        // Timeline save fails -> lifecycle faults and GatheringSessionHost does NOT commit!
        var failed = await life.ApplyAsync(snap, Target.AddSeconds(4).UtcDateTime);
        failed.Status.Should().Be(GatheringLifecycleStatus.Faulted);
        failed.Error.Should().Contain("timeline disk fault");
        failed.Host.Rows.Should().BeEmpty();
        witnessCalls.Should().Be(1);

        // Retry after disk clears -> timeline saves without re-executing witnessed callbacks, and host commits cleanly!
        failTimeline = false;
        var recovered = await life.ApplyAsync(snap, Target.AddSeconds(5).UtcDateTime);
        recovered.Status.Should().Be(GatheringLifecycleStatus.Ready);
        recovered.Error.Should().BeNull();
        recovered.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(300_000L);
        witnessCalls.Should().Be(1);
    }

    [Test]
    public async Task Lifecycle_PrerequisiteFailureAndPartialMutationPersistStateSafelyAcrossRestart()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var scope = paths.ForServer(AlbionServerLocation.Europe);
        var throwVault = true;
        var throwClock = false;

        var timeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { if (throwVault) throw new IOException("vault down"); }, (_, _, _) => { },
                () => { if (throwClock) throw new IOException("clock fault"); return Now; }));
        var timelineStore = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe);
        var recordStore = new GatheringSessionRecordStore(scope.Directory, AlbionServerLocation.Europe);
        var life = new GatheringSessionLifecycle(recordStore, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: timeline, timelineStore: timelineStore);
        await life.StartAsync(Target.UtcDateTime);

        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 150_000, at: Target.AddSeconds(2));
        AddHarvest(capture, resource: 20, item: 50, at: Target.AddSeconds(3));
        var snap1 = capture.Snapshot();

        Func<Task> vaultFail = () => life.ApplyAsync(snap1, Target.AddSeconds(4).UtcDateTime);
        await vaultFail.Should().ThrowAsync<IOException>();
        life.Current.Host.Rows.Should().BeEmpty(); // host did not advance on partial snapshot

        throwVault = false;
        var afterVault = await life.ApplyAsync(snap1, Target.AddSeconds(5).UtcDateTime);
        afterVault.Status.Should().Be(GatheringLifecycleStatus.Ready);
        afterVault.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(0); // seq 1 failed vault -> NotCalled

        // Clock fault -> RequiresRecovery persisted durably so restart cannot clear it!
        throwClock = true;
        AddPrice(capture, 50, 250_000, at: Target.AddSeconds(6));
        Func<Task> clockFail = () => life.ApplyAsync(capture.Snapshot(), Target.AddSeconds(7).UtcDateTime);
        await clockFail.Should().ThrowAsync<IOException>();
        life.Current.Status.Should().Be(GatheringLifecycleStatus.Faulted);

        var restartedTimeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        var restartedLife = new GatheringSessionLifecycle(
            new GatheringSessionRecordStore(scope.Directory, AlbionServerLocation.Europe),
            GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: restartedTimeline,
            timelineStore: new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe));
        var started = await restartedLife.StartAsync(Target.AddSeconds(8).UtcDateTime);
        restartedTimeline.Checkpoint.RequiresRecovery.Should().BeTrue();
        started.Status.Should().Be(GatheringLifecycleStatus.WaitingForPriceBaseline);
        var blocked = await restartedLife.ApplyAsync(capture.Snapshot(), Target.AddSeconds(9).UtcDateTime);
        blocked.Status.Should().Be(GatheringLifecycleStatus.Faulted);
    }

    [Test]
    public async Task GlobalSaveCoordinator_CoordinatesTimelineSaveQuiescenceAndRetryableShutdown()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var scope = paths.ForServer(AlbionServerLocation.Europe);
        var failTimelineSave = false;

        var timeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        var timelineStore = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe,
            _ => { if (failTimelineSave) throw new IOException("shutdown disk error"); });
        var recordStore = new GatheringSessionRecordStore(scope.Directory, AlbionServerLocation.Europe);
        var life = new GatheringSessionLifecycle(recordStore, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: timeline, timelineStore: timelineStore);
        await life.StartAsync(Target.UtcDateTime);

        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 400_000, at: Target.AddSeconds(2));
        AddHarvest(capture, resource: 20, item: 50, at: Target.AddSeconds(3));
        await life.ApplyAsync(capture.Snapshot(), Target.AddSeconds(4).UtcDateTime);

        var coordinator = GlobalCoordinator(life);
        (await coordinator.SaveAsync(Target.AddSeconds(5).UtcDateTime)).Should().Be(GlobalSaveOutcome.Completed);

        // Timeline save failure during GlobalSaveCoordinator.StopAsync keeps both Stopping for retry, and quiesces timeline!
        failTimelineSave = true;
        Func<Task> firstStop = () => coordinator.StopAsync(Target.AddSeconds(6).UtcDateTime);
        await firstStop.Should().ThrowAsync<SessionSaveIncompleteException>();
        timeline.IsQuiesced.Should().BeTrue();
        life.Current.Status.Should().Be(GatheringLifecycleStatus.Stopping);
        coordinator.Status.Should().Be(GlobalSaveStatus.Stopping);
        Func<Task> acquireAfterQuiesce = () => timeline.AcquireAsync(capture.Snapshot());
        await acquireAfterQuiesce.Should().ThrowAsync<InvalidOperationException>();

        // Retry shutdown succeeds cleanly and marks Stopped!
        failTimelineSave = false;
        (await coordinator.StopAsync(Target.AddSeconds(7).UtcDateTime)).Should().Be(GlobalSaveOutcome.Completed);
        life.Current.Status.Should().Be(GatheringLifecycleStatus.Stopped);
        coordinator.Status.Should().Be(GlobalSaveStatus.Stopped);
    }

    [Test]
    public async Task ServerSwitch_IsolatesTimelineStoresAndPricesPerServerScope()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var lifecycles = new Dictionary<AlbionServerLocation, GatheringSessionLifecycle>();

        GatheringSessionLifecycle Create(ServerUserDataScope scope)
        {
            var t = new CurrentGatheringPriceTimeline(paths, scope.Server, RawEntries(), () => true,
                new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
            var ts = new CurrentGatheringPriceTimelineStore(paths, scope.Server);
            var rs = new GatheringSessionRecordStore(scope.Directory, scope.Server);
            return new(rs, GatheringCatalog, _ => null, ProjectionContext(), currentPriceTimeline: t, timelineStore: ts);
        }

        var switcher = new ServerUserDataTransitionCoordinator(paths, AlbionServerLocation.Europe, new(
            scope => Directory.CreateDirectory(scope.Directory),
            async (scope, now, ct) =>
            {
                if (lifecycles.TryGetValue(scope.Server, out var active))
                    await ServerUserDataGlobalSaveAdapter.SaveAsync(GlobalCoordinator(active), now, ct);
            },
            async (scope, now, ct) =>
            {
                var next = Create(scope);
                (await next.StartAsync(now, cancellationToken: ct)).Status.Should().Be(GatheringLifecycleStatus.Ready);
                lifecycles[scope.Server] = next;
            },
            (_, _) => Task.CompletedTask,
            (_, _) => Task.CompletedTask,
            failure => throw failure.Exception));

        await switcher.SyncCurrentServerAsync(() => AlbionServerLocation.Europe, Target.UtcDateTime);
        var euCapture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        euCapture.Join(at: Target.AddSeconds(1));
        AddPrice(euCapture, 50, 111_000, at: Target.AddSeconds(2));
        AddHarvest(euCapture, resource: 20, item: 50, at: Target.AddSeconds(3));
        await lifecycles[AlbionServerLocation.Europe].ApplyAsync(euCapture.Snapshot(), Target.AddSeconds(4).UtcDateTime);

        // Switch Europe -> Asia: Europe saves durably, Asia starts with its own isolated timeline store!
        await switcher.DetectedServerChangedAsync(AlbionServerLocation.Asia, Target.AddSeconds(5).UtcDateTime);
        var asiaCapture = new CharacterCaptureFixtures { CaptureStartedAt = Target.AddSeconds(10) };
        asiaCapture.Join(server: AlbionServerLocation.Asia, at: Target.AddSeconds(11));
        AddPrice(asiaCapture, 50, 777_000, at: Target.AddSeconds(12));
        AddHarvest(asiaCapture, resource: 30, item: 50, at: Target.AddSeconds(13));
        await lifecycles[AlbionServerLocation.Asia].ApplyAsync(asiaCapture.Snapshot(), Target.AddSeconds(14).UtcDateTime);

        lifecycles[AlbionServerLocation.Europe].Current.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(111_000L);
        lifecycles[AlbionServerLocation.Asia].Current.Host.Rows.Single().EstimatedMarketValueInternal.Should().Be(777_000L);
        File.Exists(Path.Combine(paths.ForServer(AlbionServerLocation.Europe).Directory, CurrentGatheringPriceTimelineStore.StateName)).Should().BeTrue();
        File.Exists(Path.Combine(paths.ForServer(AlbionServerLocation.Asia).Directory, CurrentGatheringPriceTimelineStore.StateName)).Should().BeTrue();
    }

    [Test]
    public async Task Lifecycle_GuardsRejectMisconfiguredStoresMalformedRecoveryAndLegacyBaselineMixing()
    {
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var paths = new IsolatedServerUserDataPaths(dir.Path);
        var euScope = paths.ForServer(AlbionServerLocation.Europe);
        var euRecords = new GatheringSessionRecordStore(euScope.Directory, AlbionServerLocation.Europe);
        var euTimeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Europe, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        var euTimelineStore = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Europe);
        var asiaTimelineStore = new CurrentGatheringPriceTimelineStore(paths, AlbionServerLocation.Asia);

        Action storeWithoutTimeline = () => _ = new GatheringSessionLifecycle(euRecords, GatheringCatalog, _ => null, ProjectionContext(),
            timelineStore: euTimelineStore);
        storeWithoutTimeline.Should().Throw<ArgumentException>();

        Action wrongStoreScope = () => _ = new GatheringSessionLifecycle(euRecords, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: euTimeline, timelineStore: asiaTimelineStore);
        wrongStoreScope.Should().Throw<ArgumentException>();

        var asiaTimeline = new CurrentGatheringPriceTimeline(paths, AlbionServerLocation.Asia, RawEntries(), () => true,
            new(_ => true, (_, _) => { }, (_, _, _) => { }, () => Now));
        Action wrongServerTimeline = () => _ = new GatheringSessionLifecycle(euRecords, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: asiaTimeline);
        wrongServerTimeline.Should().Throw<ArgumentException>();

        var life = new GatheringSessionLifecycle(euRecords, GatheringCatalog, _ => null, ProjectionContext(),
            currentPriceTimeline: euTimeline, timelineStore: euTimelineStore);
        Func<Task> legacyBaseline = () => life.StartAsync(Target.UtcDateTime, new(AlbionServerLocation.Europe, Target, []));
        await legacyBaseline.Should().ThrowAsync<InvalidOperationException>();

        // Malformed persisted timeline recovery faults StartAsync cleanly without loading Gathering rows.
        Directory.CreateDirectory(euScope.Directory);
        await File.WriteAllTextAsync(Path.Combine(euScope.Directory, CurrentGatheringPriceTimelineStore.StateName), "not json");
        var faulted = await life.StartAsync(Target.UtcDateTime);
        faulted.Status.Should().Be(GatheringLifecycleStatus.Faulted);
        faulted.Error.Should().NotBeNullOrWhiteSpace();
    }
}
