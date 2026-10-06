using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class StagedFileSaveContractTests
{
    [TestCase("success")] [TestCase("tmpdirectory")] [TestCase("readydirectory")] [TestCase("targetdirectory")] [TestCase("validatefalse")] [TestCase("validatethrow")] [TestCase("serialization")]
    public async Task CurrentWriterMatchesFrozenSourceResultsAndSurvivingArtifactsAtEverySwapPhase(string condition)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var a = Path.Combine(directory.Path, "a", "data.json"); var b = Path.Combine(directory.Path, "b", "data.json");
        foreach (var path in new[] { a, b })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (condition == "targetdirectory") Directory.CreateDirectory(path); else File.WriteAllText(path, "old");
            if (condition == "tmpdirectory") Directory.CreateDirectory(path + ".tmp"); else File.WriteAllText(path + ".tmp", "incomplete");
            if (condition == "readydirectory") Directory.CreateDirectory(path + ".ready"); else File.WriteAllText(path + ".ready", "old ready");
        }
        var events = new List<StagedFileSaveEvent>(); var logs = new List<string>(); var source = new StagedFileLoadReference(logs.Add);
        IEnumerable<int> Values() { yield return 1; if (condition == "serialization") throw new IOException("enumeration"); yield return 2; }
        bool Validate(IEnumerable<int> _) => condition == "validatethrow" ? throw new IOException("validation") : condition != "validatefalse";
        var result = await StagedFileSaveSequence.SaveAsync(Values(), a, new StagedFileLoadLocks().Get, (kind, _, _) => events.Add(kind), Validate);
        var native = await source.SaveAsync(Values(), b, Validate); result.Should().Be(native);
        result.Should().Be(condition == "success"); events.Should().ContainSingle().Which.Should().Be(condition == "success" ? StagedFileSaveEvent.Saved : condition == "validatefalse" ? StagedFileSaveEvent.Rejected : StagedFileSaveEvent.Failed);
        logs.Should().ContainSingle();
        foreach (var suffix in new[] { "", ".tmp", ".ready" })
        {
            File.Exists(a + suffix).Should().Be(File.Exists(b + suffix)); Directory.Exists(a + suffix).Should().Be(Directory.Exists(b + suffix));
            if (File.Exists(a + suffix)) File.ReadAllText(a + suffix).Should().Be(File.ReadAllText(b + suffix));
        }
        if (condition == "targetdirectory") File.Exists(a + ".ready").Should().BeTrue();
    }

    [Test]
    public async Task LockAcquisitionFailuresAreOutsideTheSourceCatchAndDisabledNativePathsDoNotAcquireIt()
    {
        var reports = 0; var source = new StagedFileLoadReference(_ => reports++);
        await ((Func<Task>)(() => StagedFileSaveSequence.SaveAsync(1, "\0", new StagedFileLoadLocks().Get, (_, _, _) => reports++))).Should().ThrowAsync<ArgumentException>();
        await ((Func<Task>)(() => source.SaveAsync(1, "\0"))).Should().ThrowAsync<ArgumentException>(); reports.Should().Be(0);
        source.Disabled = true; (await source.SaveAsync(1, "\0")).Should().BeFalse(); reports.Should().Be(1);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task ThrowingSavedOrErrorLoggerPreservesTheSourceCatchAndFinallyRelease(bool errorLogger)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var locks = new StagedFileLoadLocks(); var path = Path.Combine(directory.Path, "current.json"); var sourcePath = Path.Combine(directory.Path, "native.json");
        var events = new List<StagedFileSaveEvent>(); var logs = new List<string>();
        var source = new StagedFileLoadReference(message => { logs.Add(message); if (message.StartsWith("Saved") || errorLogger && message.StartsWith("SaveAsync failed")) throw new IOException("log"); });
        Task<bool> Current() => StagedFileSaveSequence.SaveAsync(1, path, locks.Get, (kind, _, _) => { events.Add(kind); if (kind == StagedFileSaveEvent.Saved || errorLogger && kind == StagedFileSaveEvent.Failed) throw new IOException("log"); });
        if (errorLogger) { await ((Func<Task>)Current).Should().ThrowAsync<IOException>(); await ((Func<Task>)(() => source.SaveAsync(1, sourcePath))).Should().ThrowAsync<IOException>(); }
        else { (await Current()).Should().BeFalse(); (await source.SaveAsync(1, sourcePath)).Should().BeFalse(); }
        events.Should().Equal(StagedFileSaveEvent.Saved, StagedFileSaveEvent.Failed); logs.Should().HaveCount(2); File.ReadAllText(path).Should().Be("1");
        (await StagedFileSaveSequence.SaveAsync(2, path, locks.Get, (_, _, _) => { })).Should().BeTrue();
    }

    [Test]
    public async Task SharedReadWriteLockSerializesRecoveryAndPreservesPendingLiveValueEnumeration()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var path = Path.Combine(directory.Path, "values.json"); var locks = new StagedFileLoadLocks(); var fileLock = locks.Get(path); await fileLock.WaitAsync();
        var values = new List<int> { 1 }; var saving = StagedFileSaveSequence.SaveAsync(values, path, locks.Get, (_, _, _) => { });
        saving.IsCompleted.Should().BeFalse(); values.Add(2); fileLock.Release(); (await saving.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();
        var read = await StagedFileLoadSequence.LoadAsync<List<int>>(path, locks.Get, StagedFileRead.TryLoadAsync<List<int>>, (_, _) => { }); read.Should().Equal(1, 2);
        locks.Get(Path.Combine(directory.Path, "sub", "..", "VALUES.JSON")).Should().BeSameAs(fileLock);
    }
}
