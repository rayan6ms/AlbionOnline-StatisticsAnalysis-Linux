using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using static StatisticsAnalysisTool.Network.Tests.Application.GlobalSaveContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class UserDataLoadContractTests
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    internal static string Name(TrackingLoadFeature feature) => feature switch
    { TrackingLoadFeature.Dashboard => "statistics-*.json", TrackingLoadFeature.Crafting => "Craftings.json", _ => feature + ".json" };
    internal static UserDataLoadLabels Labels() => new(() => "favorites.json", () => "alerts.json", () => "prices.json");
    internal static Dictionary<TrackingLoadFeature, TrackingLoadTask> Tasks(Func<TrackingLoadFeature, Task> load)
        => TrackingLoadFanOut.Order.ToDictionary(x => x, x => new TrackingLoadTask(Name(x), () => load(x)));
    private static Task Tracking(Dictionary<TrackingLoadFeature, TrackingLoadTask> tasks, bool source, Action<double, string>? report)
        => source ? new TrackingLoadReference(tasks).LoadDataAsync(report!, 20, 84) : TrackingLoadFanOut.LoadAsync(tasks, report, 20, 84);

    [TestCase(false)] [TestCase(true)]
    public async Task ExactInvocationReverseCompletionAndDuplicateLabelsMatchFrozenSource(bool duplicateLabels)
    {
        var traces = new List<List<(double, string)>>();
        foreach (var source in new[] { true, false })
        {
            var invoked = new List<TrackingLoadFeature>(); var gates = TrackingLoadFanOut.Order.Select(_ => Gate()).ToArray();
            var tasks = Tasks(x => { invoked.Add(x); return gates[(int)x].Task; });
            if (duplicateLabels) foreach (var feature in TrackingLoadFanOut.Order.Where(x => x is not (TrackingLoadFeature.Dashboard or TrackingLoadFeature.Crafting)))
                tasks[feature] = tasks[feature] with { Name = "duplicate.json" };
            var trace = new List<(double, string)>(); var completed = new SemaphoreSlim(0); traces.Add(trace);
            var pending = Tracking(tasks, source, (value, name) => { trace.Add((value, name)); completed.Release(); });
            invoked.Should().Equal(TrackingLoadFanOut.Order); await completed.WaitAsync().WaitAsync(Timeout);
            for (var index = gates.Length - 1; index >= 0; index--)
            {
                if (index == 0) pending.IsCompleted.Should().BeFalse();
                gates[index].SetResult(); await completed.WaitAsync().WaitAsync(Timeout);
            }
            await pending.WaitAsync(Timeout); trace.Should().HaveCount(13);
            trace[0].Should().Be((20, duplicateLabels ? "duplicate.json" : Name(TrackingLoadFeature.EstimatedMarketValue)));
            trace.Last().Item1.Should().Be(84);
        }
        traces[1].Should().Equal(traces[0]);
    }

    private static IEnumerable<TestCaseData> Failures() => TrackingLoadFanOut.Order.SelectMany(x => new[]
        { new TestCaseData(x, "sync"), new TestCaseData(x, "fault"), new TestCaseData(x, "null") });
    [TestCaseSource(nameof(Failures))]
    public async Task EveryFactoryStillStartsAndFinallyReportsEvenForSynchronousFaultOrNullTask(TrackingLoadFeature broken, string kind)
    {
        var traces = new List<List<(double, string)>>();
        foreach (var source in new[] { true, false })
        {
            var invoked = new List<TrackingLoadFeature>(); var trace = new List<(double, string)>(); traces.Add(trace);
            var tasks = Tasks(feature =>
            {
                invoked.Add(feature);
                if (feature != broken) return Task.CompletedTask;
                if (kind == "sync") throw new IOException("load");
                return kind == "null" ? null! : Task.FromException(new IOException("load"));
            });
            await ((Func<Task>)(() => Tracking(tasks, source, (value, name) => trace.Add((value, name))))).Should().ThrowAsync<Exception>();
            invoked.Should().Equal(TrackingLoadFanOut.Order); trace.Should().HaveCount(13); trace.Last().Item1.Should().Be(84);
        }
        traces[1].Should().Equal(traces[0]);
    }

    [TestCase(0)] [TestCase(1)] [TestCase(5)] [TestCase(12)]
    public async Task ProgressFailuresMatchSourceIncludingInitialAdmissionAndFinallyExceptions(int failAt)
    {
        foreach (var source in new[] { true, false })
        {
            var calls = 0; var invoked = new List<TrackingLoadFeature>();
            var pending = Tracking(Tasks(x => { invoked.Add(x); return Task.CompletedTask; }), source,
                (_, _) => { if (calls++ == failAt) throw new IOException("progress"); });
            await ((Func<Task>)(() => pending)).Should().ThrowAsync<IOException>();
            invoked.Should().HaveCount(failAt == 0 ? 0 : 12); calls.Should().Be(failAt == 0 ? 1 : 13);
        }
    }

    [Test]
    public async Task ABlockedProgressCallbackDoesNotLockOutOtherCompletionsAndCanDeliverOutOfOrderLikeSource()
    {
        foreach (var source in new[] { true, false })
        {
            var gates = TrackingLoadFanOut.Order.Select(_ => Gate()).ToArray(); var entered = Gate(); var finished = Gate();
            using var release = new ManualResetEventSlim(false); var delivered = new System.Collections.Concurrent.ConcurrentQueue<double>();
            var pending = Tracking(Tasks(feature => gates[(int)feature].Task), source, (value, _) =>
            {
                if (value == 20 + 64d / 12) { entered.SetResult(); release.Wait(Timeout).Should().BeTrue(); }
                delivered.Enqueue(value); if (value == 84) finished.SetResult();
            });
            try
            {
                gates[0].SetResult(); await entered.Task.WaitAsync(Timeout);
                for (var i = 1; i < gates.Length; i++) gates[i].SetResult();
                await finished.Task.WaitAsync(Timeout); pending.IsCompleted.Should().BeFalse();
            }
            finally { release.Set(); }
            await pending.WaitAsync(Timeout); delivered.Last().Should().Be(20 + 64d / 12);
        }
    }

    [TestCaseSource(nameof(Features))]
    public async Task AllTrackingLoadParticipantsMustBeExplicit(TrackingLoadFeature missing)
    {
        var tasks = Tasks(_ => Task.CompletedTask); tasks.Remove(missing);
        await ((Func<Task>)(() => TrackingLoadFanOut.LoadAsync(tasks))).Should().ThrowAsync<ArgumentException>();
    }
    private static IEnumerable<TrackingLoadFeature> Features() => TrackingLoadFanOut.Order;

    [TestCase(false, false, false)] [TestCase(false, false, true)] [TestCase(false, true, false)] [TestCase(false, true, true)]
    [TestCase(true, false, false)] [TestCase(true, false, true)] [TestCase(true, true, false)] [TestCase(true, true, true)]
    public async Task EntireWorkflowAndSixteenStepProgressMatchFrozenSource(bool available, bool tracking, bool progress)
    {
        var source = new FlowFixture { Available = available, TrackingAvailable = tracking };
        var shared = new FlowFixture { Available = available, TrackingAvailable = tracking };
        await source.Run(true, progress); await shared.Run(false, progress);
        shared.Calls.Should().Equal(source.Calls); shared.Progress.Should().Equal(source.Progress);
        if (available && progress) shared.Progress.Last().Should().Be((84, "prices.json"));
        if (available && tracking && progress)
        { shared.Progress.Should().HaveCount(17); shared.Progress[2].Should().Be((28, Name(TrackingLoadFeature.EstimatedMarketValue))); shared.Progress[^2].Item1.Should().Be(80); }
    }
    private static IEnumerable<TestCaseData> FlowFailures() => new[] { "reset", "favorites", "stop", "alerts", "tracking", "prices", "items", "logging", "loaded" }
        .SelectMany(x => new[] { new TestCaseData(x, false), new TestCaseData(x, true) });
    [TestCaseSource(nameof(FlowFailures))]
    public async Task OuterFailureAndCancellationPreservePartialChangesAndSkipTrailingPhases(string phase, bool cancellation)
    {
        var source = new FlowFixture { Broken = phase, Cancel = cancellation }; var shared = new FlowFixture { Broken = phase, Cancel = cancellation };
        await ((Func<Task>)(() => source.Run(true))).Should().ThrowAsync<Exception>();
        await ((Func<Task>)(() => shared.Run(false))).Should().ThrowAsync<Exception>();
        shared.Calls.Should().Equal(source.Calls); shared.Progress.Should().Equal(source.Progress);
        shared.Calls.Last().Should().Be(phase);
    }

    [Test]
    public async Task LabelsAndTrackingAvailabilityAreReadAtTheirSourcePhases()
    {
        foreach (var source in new[] { true, false })
        {
            var flow = new FlowFixture(); var favorite = "before"; var alert = "before"; var prices = "before";
            flow.Labels = new(() => favorite, () => alert, () => prices);
            flow.Before = name => { if (name == "reset") favorite = "favorites"; if (name == "stop") alert = "alerts";
                if (name == "alerts") flow.TrackingAvailable = false; if (name == "prices") prices = "after-prices"; };
            await flow.Run(source);
            flow.Progress.Should().Equal((20, "favorites"), (24, "alerts"), (80, "before"), (84, "after-prices"));
            flow.Calls.Should().NotContain("tracking");
        }
    }

    [Test]
    public async Task AwaitedFavoriteAndBackfillContinuationsKeepTheCallerSynchronizationContext()
    {
        foreach (var source in new[] { true, false })
        {
            var flow = new FlowFixture(); var gate = Gate(); var context = new InlineContext(); var previous = SynchronizationContext.Current;
            flow.Favorites = () => gate.Task;
            flow.Before = name => { if (name is "stop" or "prices" or "items") SynchronizationContext.Current.Should().BeSameAs(context); };
            Task pending;
            try { SynchronizationContext.SetSynchronizationContext(context); pending = flow.Run(source); }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            gate.SetResult(); await pending.WaitAsync(Timeout); context.Posts.Should().BeGreaterThan(0);
        }
    }
    private sealed class InlineContext : SynchronizationContext
    {
        internal int Posts;
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Increment(ref Posts); var previous = Current;
            try { SetSynchronizationContext(this); callback(state); } finally { SetSynchronizationContext(previous); }
        }
    }

    private sealed class FlowFixture
    {
        internal bool Available = true, TrackingAvailable = true, Cancel;
        internal string? Broken;
        internal readonly List<string> Calls = [];
        internal readonly List<(double, string)> Progress = [];
        internal Action<string>? Before;
        internal Func<Task>? Favorites;
        internal UserDataLoadLabels Labels = UserDataLoadContractTests.Labels();
        private void Call(string name)
        {
            Calls.Add(name); Before?.Invoke(name);
            if (name == Broken) { if (Cancel) throw new OperationCanceledException(name); throw new IOException(name); }
        }
        private Task Load(string name) { Call(name); return name == "favorites" ? Favorites?.Invoke() ?? Task.CompletedTask : Task.CompletedTask; }
        internal Task Run(bool source, bool progress = true)
        {
            var actions = new UserDataLoadActions(() => Available, () => Call("unavailable"), () => Call("loading"),
                () => Call("reset"), () => Load("favorites"), () => Call("stop"), () => Load("alerts"), () => TrackingAvailable,
                (report, start, end) => { Call("tracking"); return TrackingLoadFanOut.LoadAsync(Tasks(_ => Task.CompletedTask), report, start, end); },
                () => Load("prices"), () => Call("items"), () => Call("logging"), () => Call("loaded"));
            Action<double, string>? report = progress ? (value, name) => Progress.Add((value, name)) : null;
            return source ? new UserDataLoadReference(actions, Labels).LoadUserDataForActiveServerAsync(report!, 20, 84)
                : UserDataLoadSequence.LoadAsync(actions, Labels, report, 20, 84);
        }
    }
}
