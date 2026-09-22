using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Wpf = StatisticsAnalysisTool.Common;
using WpfSettings = StatisticsAnalysisTool.Common.UserSettings.SettingsController;
using WpfTracking = StatisticsAnalysisTool.Network.Manager.TrackingController;
using WpfNotification = StatisticsAnalysisTool.Notification.SatNotificationManager;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture, NonParallelizable]
public class GlobalSaveContractTests
{
    internal static DateTime Now => CharacterCaptureFixtures.Start.AddMinutes(5).UtcDateTime;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    internal static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal static Dictionary<TrackingSaveFeature, GlobalSaveParticipant> Participants(Func<TrackingSaveFeature, Task>? save = null)
        => GlobalSaveFanOut.TrackingOrder.ToDictionary(x => x, x => new GlobalSaveParticipant(
            (_, _) => save?.Invoke(x) ?? Task.CompletedTask, _ => Task.CompletedTask, (_, _) => Task.CompletedTask));
    internal static GlobalSaveServices Services(Func<CancellationToken, Task>? settings = null, Func<bool>? available = null,
        Func<CancellationToken, Task>? favorites = null, Action? notify = null, Action<KeyNotFoundException>? log = null)
        => new(settings ?? (_ => Task.CompletedTask), available ?? (() => true), favorites ?? (_ => Task.CompletedTask),
            notify ?? (() => { }), log ?? (_ => { }));

    private static Task FanOut(Dictionary<TrackingSaveFeature, Func<Task>> saves, bool reference)
        => reference ? new TrackingSaveReference(saves).SaveDataAsync() : GlobalSaveFanOut.SaveTrackingAsync(saves);

    [Test]
    public async Task InvocationOrderAndConcurrentCompletionMatchTheCompleteFrozenWpfBody()
    {
        foreach (var reference in new[] { false, true })
        {
            var invoked = new List<TrackingSaveFeature>(); var gates = GlobalSaveFanOut.TrackingOrder.Select(_ => Gate()).ToArray();
            var saves = GlobalSaveFanOut.TrackingOrder.Select((feature, index) => (feature, index)).ToDictionary(x => x.feature,
                x => (Func<Task>)(() => { invoked.Add(x.feature); return gates[x.index].Task; }));
            var pending = FanOut(saves, reference); invoked.Should().Equal(GlobalSaveFanOut.TrackingOrder);
            for (var index = gates.Length - 1; index > 0; index--) gates[index].SetResult();
            pending.IsCompleted.Should().BeFalse(); gates[0].SetResult(); await pending.WaitAsync(Timeout);
        }
    }

    private static IEnumerable<TestCaseData> FailureCases() => GlobalSaveFanOut.TrackingOrder.SelectMany(feature => new[]
    { new TestCaseData(feature, false), new TestCaseData(feature, true) });

    [TestCaseSource(nameof(FailureCases))]
    public async Task SynchronousThrowStopsLaterInvocationButFaultedTasksStillJoinAllSaves(TrackingSaveFeature broken, bool synchronous)
    {
        foreach (var reference in new[] { false, true })
        {
            var invoked = new List<TrackingSaveFeature>(); var release = Gate(); var failure = new IOException("fixture failure");
            var saves = GlobalSaveFanOut.TrackingOrder.ToDictionary(x => x, x => (Func<Task>)(() =>
            {
                invoked.Add(x);
                if (x == broken) { if (synchronous) throw failure; return Task.FromException(failure); }
                return synchronous ? Task.CompletedTask : release.Task;
            }));
            var pending = FanOut(saves, reference);
            invoked.Should().Equal(synchronous ? GlobalSaveFanOut.TrackingOrder.Take((int)broken + 1) : GlobalSaveFanOut.TrackingOrder);
            if (!synchronous) pending.IsCompleted.Should().BeFalse();
            release.TrySetResult();
            var thrown = await ((Func<Task>)(() => pending.WaitAsync(Timeout))).Should().ThrowAsync<IOException>();
            thrown.Which.Should().BeSameAs(failure);
        }
    }

    [Test]
    public async Task NullTaskIsRejectedAfterAllFactoriesAreInvokedLikeWpfWhenAll()
    {
        foreach (var reference in new[] { false, true })
        {
            var invoked = new List<TrackingSaveFeature>();
            var saves = GlobalSaveFanOut.TrackingOrder.ToDictionary(x => x, x => (Func<Task>)(() =>
            { invoked.Add(x); return x == TrackingSaveFeature.Dashboard ? null! : Task.CompletedTask; }));
            await ((Func<Task>)(() => FanOut(saves, reference))).Should().ThrowAsync<ArgumentException>();
            invoked.Should().Equal(GlobalSaveFanOut.TrackingOrder);
        }
    }

    [TestCaseSource(nameof(Features))]
    public void EveryCurrentParticipantMustBeExplicit(TrackingSaveFeature missing)
    {
        var participants = Participants(); participants.Remove(missing);
        ((Action)(() => new GlobalSaveCoordinator(participants, Services()))).Should().Throw<ArgumentException>();
    }
    private static IEnumerable<TrackingSaveFeature> Features() => GlobalSaveFanOut.TrackingOrder;

    [Test]
    public async Task ConstructorOwnsItsParticipantSetAndRequiresUtcBeforeAdmission()
    {
        var participants = Participants(); var coordinator = new GlobalSaveCoordinator(participants, Services()); participants.Clear();
        (await coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        ((Action)(() => coordinator.SaveAsync(DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)))).Should().Throw<ArgumentException>();
    }

    private static void SetWpf(Func<Task> tracking, Action? settings = null, Action? favorites = null,
        Func<Task>? notification = null, bool available = true)
    {
        Wpf.AppDataPaths.IsUserDataAvailable = available; WpfSettings.SaveAction = settings ?? (() => { });
        Wpf.ItemController.SaveFavorites = favorites ?? (() => { });
        var tracker = new WpfTracking { SaveDataAction = tracking };
        var notifications = new WpfNotification { Notify = notification ?? (() => Task.CompletedTask) };
        Wpf.ServiceLocator.ResolveService = type => type == typeof(WpfTracking) ? tracker : notifications;
    }

    [TearDown]
    public void ClearSourceHosts() => SetWpf(() => Task.CompletedTask);

    [Test]
    public async Task ActualCriticalDataSkipsUnavailableUserDataButSavesSettingsAndDoesNotAwaitNotification()
    {
        var settings = 0; var favorites = 0; var tracking = 0; var notifications = 0; var release = Gate();
        SetWpf(() => { tracking++; return Task.CompletedTask; }, () => settings++, () => favorites++,
            () => { notifications++; return release.Task; }, available: false);
        await Wpf.CriticalData.SaveAsync().WaitAsync(Timeout);
        settings.Should().Be(1); favorites.Should().Be(0); tracking.Should().Be(0); notifications.Should().Be(1);
        Wpf.CriticalData.GetStatus().Should().Be(StatisticsAnalysisTool.Enumerations.SaveOnClosing.Done); release.SetResult();

        var coordinator = new GlobalSaveCoordinator(Participants(_ => { tracking++; return Task.CompletedTask; }),
            Services(_ => { settings++; return Task.CompletedTask; }, () => false,
                _ => { favorites++; return Task.CompletedTask; }, () => notifications++));
        await coordinator.SaveAsync(Now); settings.Should().Be(2); notifications.Should().Be(2); tracking.Should().Be(0); favorites.Should().Be(0);
    }

    [Test]
    public async Task UnavailableDirectSaveHasAnExplicitDiagnosticWhileCriticalSkipStillMatchesWpf()
    {
        var settings = 0; var favorites = 0; var tracking = 0; var notifications = 0;
        SetWpf(() => { tracking++; return Task.CompletedTask; }, () => settings++, () => favorites++,
            () => { notifications++; return Task.CompletedTask; }, available: false);
        await Wpf.CriticalData.SaveUserDataAsync().WaitAsync(Timeout);
        settings.Should().Be(0); favorites.Should().Be(0); tracking.Should().Be(0); notifications.Should().Be(0);
        await Wpf.CriticalData.SaveAsync().WaitAsync(Timeout);
        settings.Should().Be(1); favorites.Should().Be(0); tracking.Should().Be(0); notifications.Should().Be(1);

        settings = favorites = tracking = notifications = 0;
        var coordinator = new GlobalSaveCoordinator(Participants(_ => { tracking++; return Task.CompletedTask; }),
            Services(_ => { settings++; return Task.CompletedTask; }, () => false,
                _ => { favorites++; return Task.CompletedTask; }, () => notifications++));
        (await coordinator.SaveUserDataAsync(Now).WaitAsync(Timeout)).Should().Be(GlobalSaveOutcome.UserDataUnavailable);
        coordinator.Status.Should().Be(GlobalSaveStatus.NotStarted);
        settings.Should().Be(0); favorites.Should().Be(0); tracking.Should().Be(0); notifications.Should().Be(0);
        (await coordinator.SaveAsync(Now).WaitAsync(Timeout)).Should().Be(GlobalSaveOutcome.Completed);
        coordinator.Status.Should().Be(GlobalSaveStatus.Done);
        settings.Should().Be(1); favorites.Should().Be(0); tracking.Should().Be(0); notifications.Should().Be(1);
    }

    [Test]
    public async Task CriticalOverlapIsSuppressedButDirectServerSwitchUserDataBypassesTheWrapper()
    {
        var entered = Gate(); var release = Gate(); var tracking = 0; var favorites = 0; var notifications = 0;
        SetWpf(() => { Interlocked.Increment(ref tracking); entered.TrySetResult(); return release.Task; },
            favorites: () => Interlocked.Increment(ref favorites), notification: () => { notifications++; return Task.CompletedTask; });
        var first = Wpf.CriticalData.SaveAsync(); await entered.Task.WaitAsync(Timeout);
        try
        {
            await Wpf.CriticalData.SaveAsync().WaitAsync(Timeout); tracking.Should().Be(1);
            var direct = Wpf.CriticalData.SaveUserDataAsync(); tracking.Should().Be(2);
            release.TrySetResult(); await Task.WhenAll(first, direct).WaitAsync(Timeout);
        }
        finally { release.TrySetResult(); await first.WaitAsync(Timeout); }
        favorites.Should().Be(2); notifications.Should().Be(1);

        entered = Gate(); release = Gate(); tracking = 0;
        var coordinator = new GlobalSaveCoordinator(Participants(_ =>
        { tracking++; entered.TrySetResult(); return release.Task; }), Services());
        first = coordinator.SaveAsync(Now); await entered.Task.WaitAsync(Timeout);
        (await coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Suppressed);
        var userData = coordinator.SaveUserDataAsync(Now); tracking.Should().Be(24);
        release.SetResult(); await Task.WhenAll(first, userData).WaitAsync(Timeout); coordinator.Status.Should().Be(GlobalSaveStatus.Done);
    }

    [TestCase("lookup")] [TestCase("io")] [TestCase("cancel")] [TestCase("notification")]
    public async Task ActualCriticalDataAndCoordinatorCatchOnlyLookupFailuresAndAlwaysLeaveRunningStatus(string kind)
    {
        Exception failure = kind is "lookup" or "notification" ? new KeyNotFoundException("fixture")
            : kind == "cancel" ? new OperationCanceledException() : new IOException("fixture");
        var notifications = 0; var logs = 0;
        SetWpf(() => kind == "notification" ? Task.CompletedTask : Task.FromException(failure),
            notification: () => { notifications++; throw failure; });
        var source = Wpf.CriticalData.SaveAsync();
        if (kind is "lookup" or "notification") await source.WaitAsync(Timeout);
        else await ((Func<Task>)(() => source.WaitAsync(Timeout))).Should().ThrowAsync<Exception>().Where(x => failure.GetType().IsInstanceOfType(x));
        Wpf.CriticalData.GetStatus().Should().Be(StatisticsAnalysisTool.Enumerations.SaveOnClosing.Done);
        notifications.Should().Be(kind == "notification" ? 1 : 0);

        var coordinator = new GlobalSaveCoordinator(Participants(_ => kind == "notification" ? Task.CompletedTask : Task.FromException(failure)),
            Services(notify: () => throw failure, log: _ => logs++));
        var portable = coordinator.SaveAsync(Now);
        if (kind is "lookup" or "notification") (await portable).Should().Be(GlobalSaveOutcome.KeyNotFoundHandled);
        else await ((Func<Task>)(() => portable)).Should().ThrowAsync<Exception>().Where(x => failure.GetType().IsInstanceOfType(x));
        logs.Should().Be(kind is "lookup" or "notification" ? 1 : 0); coordinator.Status.Should().Be(GlobalSaveStatus.Done);
    }

    [Test]
    public async Task FailedSettingsStillWaitsForUserDataAndFavoritesBeforePropagating()
    {
        var release = Gate(); var settingsFailed = Gate(); var favorites = 0; var notifications = 0;
        SetWpf(() => release.Task, () => { settingsFailed.SetResult(); throw new IOException("settings"); },
            () => favorites++, () => { notifications++; return Task.CompletedTask; });
        var source = Wpf.CriticalData.SaveAsync(); await settingsFailed.Task.WaitAsync(Timeout); source.IsCompleted.Should().BeFalse();
        release.SetResult(); await ((Func<Task>)(() => source)).Should().ThrowAsync<IOException>();
        favorites.Should().Be(1); notifications.Should().Be(0);

        release = Gate(); var coordinator = new GlobalSaveCoordinator(Participants(_ => release.Task),
            Services(_ => Task.FromException(new IOException("settings"))));
        var portable = coordinator.SaveAsync(Now); portable.IsCompleted.Should().BeFalse(); release.SetResult();
        await ((Func<Task>)(() => portable)).Should().ThrowAsync<IOException>();
    }

    [Test]
    public async Task DirectUserDataLookupFailureIsNotCaughtOrNotified()
    {
        SetWpf(() => Task.FromException(new KeyNotFoundException()));
        await ((Func<Task>)(() => Wpf.CriticalData.SaveUserDataAsync())).Should().ThrowAsync<KeyNotFoundException>();
        var coordinator = new GlobalSaveCoordinator(Participants(_ => Task.FromException(new KeyNotFoundException())), Services());
        await ((Func<Task>)(() => coordinator.SaveUserDataAsync(Now))).Should().ThrowAsync<KeyNotFoundException>();
        coordinator.Status.Should().Be(GlobalSaveStatus.NotStarted);
    }

    [Test]
    public void SharedMapReservationMatchesFrozenSourceAtStrictBoundaryAndFailedOrNullAction()
    {
        var source = new RateLimitedSaveReference(); var gate = new GlobalMapSaveGate(); var invoked = 0;
        var times = new[] { Now, Now.AddMinutes(1), Now.AddMinutes(15).AddTicks(-1), Now.AddMinutes(15), Now.AddMinutes(14), Now.AddMinutes(30) };
        foreach (var time in times)
        {
            source.ClockUtc = time; var before = invoked; source.Run(() => invoked++);
            gate.Reserve(time).Should().Be(invoked != before);
        }
        source.ClockUtc = Now.AddMinutes(45);
        ((Action)(() => source.Run(() => throw new IOException()))).Should().Throw<IOException>(); gate.Reserve(source.ClockUtc).Should().BeTrue();
        source.ClockUtc = Now.AddMinutes(46); source.Run(() => invoked++); gate.Reserve(source.ClockUtc).Should().BeFalse();
        source.ClockUtc = Now.AddMinutes(60); source.Run(null); gate.Reserve(source.ClockUtc).Should().BeTrue();
        source.ClockUtc = Now.AddMinutes(61); var last = invoked; source.Run(() => invoked++); invoked.Should().Be(last);
        gate.Reserve(source.ClockUtc).Should().BeFalse();
    }

    [Test]
    public async Task MapSuppressionConsumesReservationBeforeCriticalAdmissionAndManualSaveDoesNotReserve()
    {
        var release = Gate(); var gate = new GlobalMapSaveGate();
        var coordinator = new GlobalSaveCoordinator(Participants(_ => release.Task), Services(), gate);
        (await coordinator.MapChangedAsync(Now, allowedByMainCharacter: false)).Should().Be(GlobalSaveOutcome.Suppressed);
        var manual = coordinator.SaveAsync(Now);
        (await coordinator.MapChangedAsync(Now)).Should().Be(GlobalSaveOutcome.Suppressed);
        release.SetResult(); await manual;
        (await coordinator.MapChangedAsync(Now.AddMinutes(15).AddTicks(-1))).Should().Be(GlobalSaveOutcome.Suppressed);
        (await coordinator.MapChangedAsync(Now.AddMinutes(15))).Should().Be(GlobalSaveOutcome.Completed);
        (await coordinator.SaveAsync(Now.AddMinutes(16))).Should().Be(GlobalSaveOutcome.Completed);
        (await coordinator.MapChangedAsync(Now.AddMinutes(16))).Should().Be(GlobalSaveOutcome.Suppressed);
    }

    [Test]
    public async Task ShutdownOffersEveryQuiescenceEvenOnSynchronousFailureAndRetryRemainsQuiesced()
    {
        var participants = Participants(); var seen = new List<TrackingSaveFeature>(); var fail = true;
        foreach (var feature in GlobalSaveFanOut.TrackingOrder)
            participants[feature] = participants[feature] with { Quiesce = _ =>
            { seen.Add(feature); if (fail && feature == TrackingSaveFeature.Vault) throw new IOException("quiesce"); return Task.CompletedTask; } };
        var coordinator = new GlobalSaveCoordinator(participants, Services());
        await ((Func<Task>)(() => coordinator.StopAsync(Now))).Should().ThrowAsync<IOException>();
        seen.Should().Equal(GlobalSaveFanOut.TrackingOrder); coordinator.Status.Should().Be(GlobalSaveStatus.Stopping);
        (await coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Suppressed);
        fail = false; (await coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        (await coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed); seen.Should().HaveCount(24);
    }

    [Test]
    public async Task ShutdownDrainsEarlierInvokedWritesAfterSynchronousFanOutFailureAndThenRetries()
    {
        var release = Gate(); var stopped = 0; var participants = Participants(feature => feature switch
        {
            TrackingSaveFeature.Vault => release.Task,
            TrackingSaveFeature.Trade => throw new IOException("synchronous invocation"),
            _ => Task.CompletedTask
        });
        foreach (var feature in GlobalSaveFanOut.TrackingOrder)
            participants[feature] = participants[feature] with { Stop = (_, _) => { stopped++; return Task.CompletedTask; } };
        var coordinator = new GlobalSaveCoordinator(participants, Services());
        await ((Func<Task>)(() => coordinator.SaveAsync(Now))).Should().ThrowAsync<IOException>();
        var stop = coordinator.StopAsync(Now); stop.IsCompleted.Should().BeFalse(); stopped.Should().Be(0);
        release.SetException(new IOException("earlier asynchronous failure"));
        (await stop.WaitAsync(Timeout)).Should().Be(GlobalSaveOutcome.Completed); stopped.Should().Be(12);
    }

    [Test]
    public async Task CancellationBeforeShutdownAdmissionDoesNotQuiesceParticipants()
    {
        var quiesced = 0; var participants = Participants();
        foreach (var feature in GlobalSaveFanOut.TrackingOrder)
            participants[feature] = participants[feature] with { Quiesce = _ => { quiesced++; return Task.CompletedTask; } };
        var coordinator = new GlobalSaveCoordinator(participants, Services());
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        ((Action)(() => coordinator.StopAsync(Now, cancellation.Token))).Should().Throw<OperationCanceledException>();
        coordinator.Status.Should().Be(GlobalSaveStatus.NotStarted); quiesced.Should().Be(0);
        (await coordinator.SaveAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
    }

    [Test]
    public async Task ConcurrentCriticalAdmissionIsAtomicInTheIsolatedCoordinator()
    {
        var start = Gate(); var issued = Gate(); var release = Gate(); var count = 0; var invocations = 0;
        var coordinator = new GlobalSaveCoordinator(Participants(_ => { Interlocked.Increment(ref invocations); return release.Task; }), Services());
        var callers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            await start.Task; var save = coordinator.SaveAsync(Now);
            if (Interlocked.Increment(ref count) == 4) issued.SetResult();
            return await save;
        })).ToArray();
        start.SetResult(); await issued.Task.WaitAsync(Timeout); invocations.Should().Be(12);
        coordinator.Status.Should().Be(GlobalSaveStatus.Running); release.SetResult();
        var results = await Task.WhenAll(callers).WaitAsync(Timeout);
        results.Count(x => x == GlobalSaveOutcome.Completed).Should().Be(1);
        results.Count(x => x == GlobalSaveOutcome.Suppressed).Should().Be(3);
    }

    [Test]
    public async Task SynchronousSettingsFailureIsScheduledLikeTheSourceAndDoesNotPreventUserDataInvocation()
    {
        var invocations = 0;
        var coordinator = new GlobalSaveCoordinator(Participants(_ => { invocations++; return Task.CompletedTask; }),
            Services(_ => throw new IOException("settings action")));
        await ((Func<Task>)(() => coordinator.SaveAsync(Now))).Should().ThrowAsync<IOException>();
        invocations.Should().Be(12); coordinator.Status.Should().Be(GlobalSaveStatus.Done);
    }

    [Test]
    public async Task CallerSharedMapReservationSpansCoordinatorInstances()
    {
        var gate = new GlobalMapSaveGate(); var first = new GlobalSaveCoordinator(Participants(), Services(), gate);
        var second = new GlobalSaveCoordinator(Participants(), Services(), gate);
        (await first.MapChangedAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        (await second.MapChangedAsync(Now.AddMinutes(1))).Should().Be(GlobalSaveOutcome.Suppressed);
        (await second.SaveAsync(Now.AddMinutes(1))).Should().Be(GlobalSaveOutcome.Completed);
        (await second.MapChangedAsync(Now.AddMinutes(15))).Should().Be(GlobalSaveOutcome.Completed);
    }

    [Test]
    public async Task HandledShutdownLookupFailureKeepsTheCoordinatorStoppingUntilSuccessfulRetry()
    {
        var fail = true; var logs = 0; var participants = Participants();
        participants[TrackingSaveFeature.Vault] = participants[TrackingSaveFeature.Vault] with
        { Stop = (_, _) => fail ? Task.FromException(new KeyNotFoundException()) : Task.CompletedTask };
        var coordinator = new GlobalSaveCoordinator(participants, Services(log: _ => logs++));
        (await coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.KeyNotFoundHandled);
        coordinator.Status.Should().Be(GlobalSaveStatus.Stopping); logs.Should().Be(1);
        fail = false; (await coordinator.StopAsync(Now)).Should().Be(GlobalSaveOutcome.Completed);
        coordinator.Status.Should().Be(GlobalSaveStatus.Stopped);
    }

    [Test]
    public async Task ShutdownRetryDrainsAlreadyInvokedFinalWritesAfterSynchronousInvocationFailure()
    {
        var release = Gate(); var fail = true; var invocations = 0; var participants = Participants();
        participants[TrackingSaveFeature.Vault] = participants[TrackingSaveFeature.Vault] with
        { Stop = (_, _) => { invocations++; return release.Task; } };
        participants[TrackingSaveFeature.Trade] = participants[TrackingSaveFeature.Trade] with
        { Stop = (_, _) => fail ? throw new IOException("final invocation") : Task.CompletedTask };
        var coordinator = new GlobalSaveCoordinator(participants, Services());
        await ((Func<Task>)(() => coordinator.StopAsync(Now))).Should().ThrowAsync<IOException>();
        fail = false; var retry = coordinator.StopAsync(Now); retry.IsCompleted.Should().BeFalse(); invocations.Should().Be(1);
        release.SetResult(); (await retry.WaitAsync(Timeout)).Should().Be(GlobalSaveOutcome.Completed); invocations.Should().Be(2);
    }
}
