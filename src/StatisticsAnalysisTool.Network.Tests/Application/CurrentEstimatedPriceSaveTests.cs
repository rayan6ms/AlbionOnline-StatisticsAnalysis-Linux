using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Native = StatisticsAnalysisTool.EstimatedMarketValue;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceSaveTests
{
    [TestCase(true)] [TestCase(false)]
    public async Task NativeSaveLogsNormallyAfterEitherFileResultAndCurrentAdapterCanObserveThatResult(bool written)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var host = Host(paths.ForServer(AlbionServerLocation.Europe), "A"); var calls = new List<string>(); var nativeCalls = new List<string>();
        host.Observe(1, 123_456, () => Now); var source = new EstimatedPriceReference(Items("A"), () => { nativeCalls.Add("filename"); return "prices"; }, _ => Task.FromResult(new List<Native.EstimatedMarketValueDto>())) { UtcNow = () => Now };
        source.Add(1, 123_456); source.EnsureDirectory = () => { nativeCalls.Add("ensure"); return true; };
        source.Write = (values, path) => { nativeCalls.Add(path + ":" + JsonSerializer.Serialize(values)); return Task.FromResult(written); }; source.Saved = () => nativeCalls.Add("saved");
        var result = await host.SaveAsync(() => { calls.Add("ensure"); return true; }, () => { calls.Add("filename"); return "prices"; },
            (values, path) => { calls.Add(path + ":" + JsonSerializer.Serialize(values)); return Task.FromResult(written); }, () => calls.Add("saved"));
        await source.SaveInFileAsync(); result.Should().Be(written); calls.Should().Equal(nativeCalls);
    }

    [TestCase("unavailable")] [TestCase("ensure")] [TestCase("filename")] [TestCase("write")] [TestCase("saved")]
    public async Task SourceSavePhaseFailuresAndUnavailableDirectoryPreserveOrderingWithoutExtraCallbacks(string fault)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A"); host.Observe(1, 1, () => Now);
        foreach (var native in new[] { false, true })
        {
            var calls = new List<string>();
            void Phase(string name) { calls.Add(name); if (fault == name) throw new IOException(name); }
            var source = new EstimatedPriceReference(Items("A"), () => { Phase("filename"); return "prices"; }, _ => Task.FromResult(new List<Native.EstimatedMarketValueDto>()))
            { UtcNow = () => Now, EnsureDirectory = () => { Phase("ensure"); return fault != "unavailable"; },
                Write = (_, _) => { Phase("write"); return Task.FromResult(true); }, Saved = () => Phase("saved") };
            source.Add(1, 1);
            Func<Task> save = native ? source.SaveInFileAsync : async () => { await host.SaveAsync(() => { Phase("ensure"); return fault != "unavailable"; },
                () => { Phase("filename"); return "prices"; }, (_, _) => { Phase("write"); return Task.FromResult(true); }, () => Phase("saved")); };
            if (fault == "unavailable") { await save(); calls.Should().Equal("ensure"); }
            else { await save.Should().ThrowAsync<IOException>(); calls.Last().Should().Be(fault); }
        }
    }

    [TestCase("update")] [TestCase("append")] [TestCase("replaceCollection")] [TestCase("replaceQualityList")]
    public async Task SaveCopiesOuterReferencesButDefersRowAndQualityMappingUntilFileEnumeration(string mutation)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A", "B");
        host.Observe(1, 10_000, () => Now); var source = new EstimatedPriceReference(Items("A", "B"), () => "prices", _ => Task.FromResult(new List<Native.EstimatedMarketValueDto>())) { UtcNow = () => Now }; source.Add(1, 10_000);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); string? json = null, nativeJson = null;
        source.Write = async (values, _) => { await gate.Task; nativeJson = JsonSerializer.Serialize(values); return true; };
        var saving = host.SaveAsync(() => true, () => "prices", async (values, _) => { await gate.Task; json = JsonSerializer.Serialize(values); return true; }, () => { });
        var nativeSaving = source.SaveInFileAsync();
        if (mutation == "update") { host.Observe(1, 20_000, () => Now.AddSeconds(1)); source.UtcNow = () => Now.AddSeconds(1); source.Add(1, 20_000); }
        else if (mutation == "append") { host.Observe(2, 30_000, () => Now); source.Add(2, 30_000); }
        else if (mutation == "replaceCollection") { await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row("B", 40_000) })); source.Values = new([Native.EstimatesMarketValueMapping.Mapping(CurrentEstimatedPriceContractTests.Native([Row("B", 40_000)])[0])]); }
        else { host.Values[0].EstimatedMarketValues = CurrentEstimatedMarketValueMapping.Mapping(Row("A", 50_000)).EstimatedMarketValues; source.Values[0].EstimatedMarketValues = Native.EstimatesMarketValueMapping.Mapping(CurrentEstimatedPriceContractTests.Native([Row("A", 50_000)])[0]).EstimatedMarketValues; }
        gate.SetResult(); await Task.WhenAll(saving, nativeSaving).WaitAsync(TimeSpan.FromSeconds(10)); json.Should().Be(nativeJson);
        var image = JsonSerializer.Deserialize<List<CurrentEstimatedMarketValueDto>>(json!)!; image.Should().ContainSingle().Which.UniqueItemName.Should().Be("A");
        image[0].EstimatedMarketValueDtos![0].MarketValueInternal.Should().Be(mutation == "update" ? 20_000 : mutation == "replaceQualityList" ? 50_000 : 10_000);
    }

    [TestCase("nullquality")] [TestCase("nulllist")]
    public async Task MappingFailureInsideTheRealStagedWriterReturnsFalseAndStillRunsSourceSavedLogging(string fault)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var host = Host(paths.ForServer(AlbionServerLocation.Europe), "A"); host.Observe(1, 1, () => Now);
        var source = new EstimatedPriceReference(Items("A"), () => Path.Combine(directory.Path, "native.json"), _ => Task.FromResult(new List<Native.EstimatedMarketValueDto>())) { UtcNow = () => Now }; source.Add(1, 1);
        if (fault == "nullquality") { host.Values[0].EstimatedMarketValues!.Add(null!); source.Values[0].EstimatedMarketValues.Add(null!); }
        else { host.Values[0].EstimatedMarketValues = null; source.Values[0].EstimatedMarketValues = null; }
        var saved = 0; var nativeSaved = 0; var fileSource = new StagedFileLoadReference(_ => { }); source.Write = (values, path) => fileSource.SaveAsync(values, path); source.Saved = () => nativeSaved++;
        var participant = new CurrentEstimatedPriceSaveParticipant(paths, host, () => true, () => "prices.json", new(), (_, _, _) => { }, () => saved++);
        (await participant.SaveAsync()).Should().BeFalse(); await source.SaveInFileAsync(); saved.Should().Be(1); nativeSaved.Should().Be(1);
        File.Exists(Path.Combine(host.Scope.Directory, "prices.json.tmp")).Should().BeTrue(); File.Exists(Path.Combine(directory.Path, "native.json.tmp")).Should().BeTrue();
        File.Exists(Path.Combine(host.Scope.Directory, "prices.json")).Should().BeFalse();
    }

    [Test]
    public async Task SavedCallbackKeepsCallerSynchronizationContextAfterTheFileAwait()
    {
        foreach (var native in new[] { false, true })
        {
            using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A");
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); var context = new InlineContext(); var previous = SynchronizationContext.Current; Task saving;
            Action saved = () => SynchronizationContext.Current.Should().BeSameAs(context);
            var source = new EstimatedPriceReference(Items("A"), () => "prices", _ => Task.FromResult(new List<Native.EstimatedMarketValueDto>())) { Write = (_, _) => gate.Task, Saved = saved };
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                saving = native ? source.SaveInFileAsync() : host.SaveAsync(() => true, () => "prices", (_, _) => gate.Task, saved);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            gate.SetResult(false); await saving.WaitAsync(TimeSpan.FromSeconds(10)); context.Posts.Should().BeGreaterThan(0);
        }
    }
    private sealed class InlineContext : SynchronizationContext
    {
        internal int Posts;
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Posts++; var previous = Current;
            try { SetSynchronizationContext(this); callback(state); } finally { SetSynchronizationContext(previous); }
        }
    }

    [TestCase("../prices.json")] [TestCase("/tmp/prices.json")] [TestCase("")] [TestCase(" ")] [TestCase(".")] [TestCase("..")]
    public async Task ScopedParticipantRejectsUnsafeFilenameBeforeWriting(string name)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var host = Host(paths.ForServer(AlbionServerLocation.Europe), "A"); var reports = 0;
        var participant = new CurrentEstimatedPriceSaveParticipant(paths, host, () => true, () => name, new(), (_, _, _) => reports++, () => reports++);
        await ((Func<Task>)(() => participant.SaveAsync())).Should().ThrowAsync<ArgumentException>(); reports.Should().Be(0);
    }

    [TestCase("foreign")] [TestCase("unknown")]
    public void ForeignOwnerIsRejectedBeforeReadinessOrFilename(string kind)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var scope = paths.ForServer(AlbionServerLocation.Europe);
        scope = kind == "foreign" ? scope with { Directory = directory.Path } : scope with { Server = AlbionServerLocation.Unknown };
        Action create = () => _ = new CurrentEstimatedPriceSaveParticipant(paths, Host(scope, "A"), () => throw new AssertionException("ready"), () => throw new AssertionException("filename"), new(), (_, _, _) => { }, () => { }); create.Should().Throw<ArgumentException>();
    }

    [Test]
    public async Task UnreadyAndPreCanceledParticipantsDoNotReadFilenameAndServersSaveIndependentCurrentSchemas()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path); var locks = new StagedFileLoadLocks(); var ready = false; var filenames = 0;
        var a = Host(paths.ForServer(AlbionServerLocation.Europe), "A"); var b = Host(paths.ForServer(AlbionServerLocation.Asia), "A"); a.Observe(1, 10_000, () => Now); b.Observe(1, 20_000, () => Now);
        var participant = new CurrentEstimatedPriceSaveParticipant(paths, a, () => ready, () => { filenames++; return "prices.json"; }, locks, (_, _, _) => { }, () => { });
        (await participant.SaveAsync()).Should().BeFalse(); await ((Func<Task>)(() => participant.SaveAsync(new(true)))).Should().ThrowAsync<OperationCanceledException>(); filenames.Should().Be(0);
        ready = true; var other = new CurrentEstimatedPriceSaveParticipant(paths, b, () => true, () => "prices.json", locks, (_, _, _) => { }, () => { });
        await Task.WhenAll(participant.SaveAsync(), other.SaveAsync());
        (await Read(Path.Combine(a.Scope.Directory, "prices.json"), locks))[0].EstimatedMarketValueDtos![0].MarketValueInternal.Should().Be(10_000);
        (await Read(Path.Combine(b.Scope.Directory, "prices.json"), locks))[0].EstimatedMarketValueDtos![0].MarketValueInternal.Should().Be(20_000);
    }
}
