using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class StagedFileLoadContractTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string Incomplete = "Deleted incomplete temporary file for {file}.";
    private const string Promoted = "Recovered completed temporary file and promoted to {file}.";
    private const string BadReady = "Temporary file recovery failed for {file}, deleted completed temporary file.";
    private const string Current = "Loaded user data file. Server={Server}, File={File}";
    private const string Default = "User data file was not loaded. Returning default. Server={Server}, File={File}";
    private static string Message(StagedFileLoadEvent kind) => kind switch
    { StagedFileLoadEvent.DeletedIncomplete => Incomplete, StagedFileLoadEvent.PromotedReady => Promoted,
        StagedFileLoadEvent.DeletedBadReady => BadReady, StagedFileLoadEvent.LoadedCurrent => Current, _ => Default };
    internal static async Task<List<string>?> Read(string path, StagedFileLoadLocks locks)
        => await StagedFileLoadSequence.LoadAsync(path, locks.Get, StagedFileRead.TryLoadAsync<List<string>>, (_, _) => { });
    private static string? Json(string state) => state switch
    { "missing" => null, "valid" => "[\"A\",null,\"A\",\"B@1\"]", "empty" => "[]", "null" => "null", "malformed" => "[", "mixed" => "[\"A\",42]", _ => throw new ArgumentException(state) };
    private static IEnumerable<TestCaseData> RecoveryCases() => new[] { "missing", "valid", "empty", "null", "malformed", "mixed" }
        .SelectMany(current => new[] { "missing", "valid", "null", "malformed", "mixed" }.SelectMany(ready => new[] { false, true }.Select(tmp => new TestCaseData(current, ready, tmp))));

    [TestCaseSource(nameof(RecoveryCases))]
    public async Task RecoveryAndJsonFailureMatrixMatchesTheCompleteFrozenLoader(string current, string ready, bool temporary)
    {
        var results = new List<(string Values, string Files, string Events)>();
        foreach (var source in new[] { true, false })
        {
            using var fixture = new Files(); fixture.Write("", Json(current)); fixture.Write(".ready", Json(ready)); fixture.Write(".tmp", temporary ? "partial" : null);
            var events = new List<string>(); var reference = new StagedFileLoadReference(events.Add); var locks = new StagedFileLoadLocks();
            var values = source ? await reference.LoadAsync<List<string>>(fixture.Path) : await StagedFileLoadSequence.LoadAsync(fixture.Path, locks.Get,
                StagedFileRead.TryLoadAsync<List<string>>, (kind, _) => events.Add(Message(kind)));
            results.Add((JsonSerializer.Serialize(values), fixture.Image(), string.Join("|", events)));
            File.Exists(fixture.Path + ".tmp").Should().BeFalse(); File.Exists(fixture.Path + ".ready").Should().BeFalse();
        }
        results[1].Should().Be(results[0]);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task ValidationRejectionFallsBackAndThrowPreservesReadyWithGateReleased(bool throwing)
    {
        foreach (var source in new[] { true, false })
        {
            using var fixture = new Files(); fixture.Write("", "[\"current\"]"); fixture.Write(".ready", "[\"ready\"]");
            var events = new List<string>(); var reference = new StagedFileLoadReference(events.Add); var locks = new StagedFileLoadLocks();
            var checks = new List<string>(); bool Validate(List<string> value) { checks.Add(value[0]); if (throwing) throw new IOException("validation"); return value[0] != "ready"; }
            Task<List<string>> Load(Func<List<string>, bool>? validator) => source ? reference.LoadAsync(fixture.Path, validator!) : StagedFileLoadSequence.LoadAsync(fixture.Path,
                locks.Get, StagedFileRead.TryLoadAsync<List<string>>, (kind, _) => events.Add(Message(kind)), validator);
            if (throwing)
            {
                await ((Func<Task>)(() => Load(Validate))).Should().ThrowAsync<IOException>(); File.Exists(fixture.Path + ".ready").Should().BeTrue();
                (await Load(null).WaitAsync(Timeout)).Should().Equal("ready"); checks.Should().Equal("ready");
            }
            else { (await Load(Validate)).Should().Equal("current"); checks.Should().Equal("ready", "current"); events.Should().Equal(BadReady, Current); }
        }
    }

    [TestCase("directory")] [TestCase("promotion")]
    public async Task DirectoryAndPromotionFailuresPropagateAndAllowRetry(string failure)
    {
        foreach (var source in new[] { true, false })
        {
            using var fixture = new Files(); var path = fixture.Path;
            if (failure == "directory") { File.WriteAllText(path, "parent"); path = System.IO.Path.Combine(path, "favorites.json"); }
            else { Directory.CreateDirectory(path); File.WriteAllText(path + ".ready", "[\"ready\"]"); }
            var reference = new StagedFileLoadReference(_ => { }); var locks = new StagedFileLoadLocks();
            Task<List<string>> Load() => source ? reference.LoadAsync<List<string>>(path) : StagedFileLoadSequence.LoadAsync(path, locks.Get, StagedFileRead.TryLoadAsync<List<string>>, (_, _) => { });
            await ((Func<Task>)(() => Load())).Should().ThrowAsync<IOException>();
            if (failure == "directory") File.Delete(fixture.Path); else Directory.Delete(path);
            var values = await Load().WaitAsync(Timeout); values.Should().Equal(failure == "directory" ? [] : new[] { "ready" });
        }
    }

    [TestCase(Incomplete)] [TestCase(Promoted)] [TestCase(BadReady)] [TestCase(Current)] [TestCase(Default)]
    public async Task EveryReporterFailureRetainsEarlierFileEffectsAndReleasesGate(string failingEvent)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            using var fixture = new Files();
            if (failingEvent == Incomplete) fixture.Write(".tmp", "partial");
            if (failingEvent == Promoted) fixture.Write(".ready", "[\"ready\"]");
            if (failingEvent == BadReady) fixture.Write(".ready", "[");
            if (failingEvent == Current) fixture.Write("", "[\"current\"]");
            var failing = true; void Report(string message) { if (failing && message == failingEvent) throw new IOException("logger"); }
            var reference = new StagedFileLoadReference(Report); var locks = new StagedFileLoadLocks();
            Task<List<string>> Load() => source ? reference.LoadAsync<List<string>>(fixture.Path) : StagedFileLoadSequence.LoadAsync(fixture.Path, locks.Get,
                StagedFileRead.TryLoadAsync<List<string>>, (kind, _) => Report(Message(kind)));
            await ((Func<Task>)(() => Load())).Should().ThrowAsync<IOException>(); images.Add(fixture.Image());
            failing = false; await Load().WaitAsync(Timeout);
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task ReadFailureOrDirectoryAtCurrentPathFallsBackToNewList(bool directory)
    {
        foreach (var source in new[] { true, false })
        {
            using var fixture = new Files();
            if (directory) Directory.CreateDirectory(fixture.Path); else fixture.Write("", "[\"locked\"]");
            using var held = directory ? null : new FileStream(fixture.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var values = source ? await new StagedFileLoadReference(_ => { }).LoadAsync<List<string>>(fixture.Path) : await Read(fixture.Path, new());
            values.Should().BeEmpty();
        }
    }

    [Test]
    public async Task DisabledSourcePathSkipsLocksDirectoriesAndRecoveryAndGenericFloatingPointReadIsRetained()
    {
        using var fixture = new Files(); var path = System.IO.Path.Combine(fixture.Root, "absent", "favorites.json");
        var events = new List<string>(); var source = new StagedFileLoadReference(events.Add) { Disabled = true };
        (await source.LoadAsync<List<string>>(path)).Should().BeEmpty(); Directory.Exists(System.IO.Path.GetDirectoryName(path)).Should().BeFalse();
        events.Should().ContainSingle(); events[0].Should().StartWith("Skipped user data load");
        fixture.Write("", "{\"Value\":\"NaN\"}"); source.Disabled = false;
        (await source.LoadAsync<FloatValue>(fixture.Path)).Value.Should().Be(double.NaN);
        (await StagedFileLoadSequence.LoadAsync(fixture.Path, new StagedFileLoadLocks().Get, StagedFileRead.TryLoadAsync<FloatValue>, (_, _) => { })).Value.Should().Be(double.NaN);
    }

    [Test]
    public async Task SharedLocksUseFullPathCaseInsensitiveKeysAndSerializeLoadsWithoutRewritingActualPaths()
    {
        using var fixture = new Files(); fixture.Write("", "[\"A\"]"); var locks = new StagedFileLoadLocks();
        locks.Get(fixture.Path).Should().BeSameAs(locks.Get(fixture.Path.ToUpperInvariant()));
        locks.Get(fixture.Path).Should().BeSameAs(locks.Get(System.IO.Path.Combine(fixture.Root, ".", "favorites.json")));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var reads = 0;
        var first = StagedFileLoadSequence.LoadAsync(fixture.Path, locks.Get, async path =>
        { reads++; path.Should().Be(fixture.Path); entered.SetResult(); await release.Task.WaitAsync(Timeout); return (true, new List<string> { "first" }); }, (_, _) => { });
        await entered.Task.WaitAsync(Timeout);
        var second = StagedFileLoadSequence.LoadAsync(fixture.Path, locks.Get, path =>
        { reads++; return Task.FromResult((true, new List<string> { "second" })); }, (_, _) => { });
        reads.Should().Be(1); release.SetResult(); await first.WaitAsync(Timeout); (await second.WaitAsync(Timeout)).Should().Equal("second"); reads.Should().Be(2);
    }

    public sealed class FloatValue { public double Value { get; set; } }
    private sealed class Files : IDisposable
    {
        internal string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "item-favorites-" + Guid.NewGuid().ToString("N"));
        internal string Path => System.IO.Path.Combine(Root, "favorites.json");
        internal Files() => Directory.CreateDirectory(Root);
        internal void Write(string suffix, string? value) { if (value is not null) File.WriteAllText(Path + suffix, value); }
        internal string Image() => string.Join("|", new[] { "", ".tmp", ".ready" }.Select(x => File.Exists(Path + x) ? File.ReadAllText(Path + x) : "<missing>"));
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
