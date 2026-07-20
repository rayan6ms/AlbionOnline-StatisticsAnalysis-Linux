using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

[TestFixture]
public sealed class TradeRecordStoreTests
{
    [Test]
    public async Task LoadAsync_ReportsMissingFromTheExplicitPath()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        var store = new TradeRecordStore(path);

        var result = await store.LoadAsync();

        store.FilePath.Should().Be(Path.GetFullPath(path));
        result.Status.Should().Be(TradeRecordLoadStatus.Missing);
        result.Records.Should().BeEmpty();
        result.ErrorMessage.Should().BeNull();
    }

    [Test]
    public async Task SaveAndLoadAsync_RoundTripsThroughThePortableCodec()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "private", "trades.json");
        var records = new[]
        {
            Record(1, TradeRecordType.Mail) with
            {
                ClusterIndex = "3005",
                MailContent = new TradeMailContent
                {
                    Quantity = 2,
                    UniqueItemName = "T5_BAG",
                    InternalTotalPriceWithoutTax = 12_345,
                    TaxRate = 4.0
                }
            },
            Record(2, TradeRecordType.InstantBuy) with
            {
                ItemIndex = 42,
                InstantBuySellContent = new TradeInstantBuySellContent
                {
                    InternalUnitPrice = 5_000,
                    Quantity = 3
                }
            }
        };
        var store = new TradeRecordStore(path);

        var saved = await store.SaveAsync(records);
        var loaded = await new TradeRecordStore(path).LoadAsync();

        saved.Status.Should().Be(TradeRecordSaveStatus.Saved);
        loaded.Status.Should().Be(TradeRecordLoadStatus.Loaded);
        loaded.Records.Should().BeEquivalentTo(
            records,
            options => options.WithStrictOrdering());
        TradeRecordCodec.Deserialize(await File.ReadAllTextAsync(path))
            .Records.Should().BeEquivalentTo(
                records,
                options => options.WithStrictOrdering());
        File.Exists(path + ".tmp").Should().BeFalse();

        if (OperatingSystem.IsLinux())
        {
            File.GetUnixFileMode(Path.GetDirectoryName(path)!).Should().Be(
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute);
            File.GetUnixFileMode(path).Should().Be(
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Test]
    public async Task LoadAsync_RecoversValidTemporaryFileBeforePrimary()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        await File.WriteAllTextAsync(
            path,
            TradeRecordCodec.Serialize([Record(1)]));
        await File.WriteAllTextAsync(
            path + ".tmp",
            TradeRecordCodec.Serialize([Record(2)]));

        var result = await new TradeRecordStore(path).LoadAsync();

        result.Status.Should().Be(
            TradeRecordLoadStatus.RecoveredTemporaryFile);
        result.Records.Should().ContainSingle()
            .Which.Id.Should().Be(2);
        File.Exists(path + ".tmp").Should().BeFalse();
        TradeRecordCodec.Deserialize(await File.ReadAllTextAsync(path))
            .Records.Should().ContainSingle()
            .Which.Id.Should().Be(2);
    }

    [Test]
    public async Task LoadAsync_DeletesMalformedTemporaryAndKeepsValidPrimary()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        var primary = TradeRecordCodec.Serialize([Record(7)]);
        await File.WriteAllTextAsync(path, primary);
        await File.WriteAllTextAsync(path + ".tmp", "[{not json");

        var result = await new TradeRecordStore(path).LoadAsync();

        result.Status.Should().Be(TradeRecordLoadStatus.Loaded);
        result.Records.Should().ContainSingle()
            .Which.Id.Should().Be(7);
        File.Exists(path + ".tmp").Should().BeFalse();
        (await File.ReadAllTextAsync(path)).Should().Be(primary);
    }

    [Test]
    public async Task LoadAsync_QuarantinesMalformedPrimaryWithExplicitStatus()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        const string malformed = "[{broken";
        await File.WriteAllTextAsync(path, malformed);

        var result = await new TradeRecordStore(path).LoadAsync();

        result.Status.Should().Be(TradeRecordLoadStatus.CorruptPrimary);
        result.Records.Should().BeEmpty();
        result.CorruptBackupPath.Should().NotBeNull();
        File.Exists(path).Should().BeFalse();
        File.Exists(result.CorruptBackupPath).Should().BeTrue();
        (await File.ReadAllTextAsync(result.CorruptBackupPath!))
            .Should().Be(malformed);
        Path.GetFileName(result.CorruptBackupPath).Should()
            .MatchRegex("^trades\\.json\\.corrupt\\.[0-9]{14}(\\.[0-9]+)?$");
    }

    [Test]
    public async Task LoadAsync_ReportsCodecMigrationAndDeduplication()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        await File.WriteAllTextAsync(
            path,
            """
            [
              {
                "Id": 9,
                "Ticks": 1,
                "Type": 1,
                "MailContent": {
                  "InternalTotalPrice": 100,
                  "InternalUnitPrice": 50
                }
              },
              { "Id": 9, "Ticks": 2, "Type": 1 }
            ]
            """);

        var result = await new TradeRecordStore(path).LoadAsync();

        result.Status.Should().Be(TradeRecordLoadStatus.Loaded);
        result.MigratedLegacyProperties.Should().BeTrue();
        result.DuplicateCount.Should().Be(1);
        result.Records.Should().ContainSingle();
        result.Records[0].MailContent!
            .InternalTotalPriceWithoutTax.Should().Be(100);
    }

    [Test]
    public async Task SaveAsync_QuarantinesMalformedPrimaryBeforeReplacement()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        await File.WriteAllTextAsync(path, "not-json");

        var result = await new TradeRecordStore(path)
            .SaveAsync([Record(10)]);

        result.Status.Should().Be(TradeRecordSaveStatus.Saved);
        Directory.GetFiles(directory.Path, "trades.json.corrupt.*")
            .Should().ContainSingle();
        var loaded = await new TradeRecordStore(path).LoadAsync();
        loaded.Status.Should().Be(TradeRecordLoadStatus.Loaded);
        loaded.Records.Should().ContainSingle()
            .Which.Id.Should().Be(10);
    }

    [Test]
    public async Task SaveAsync_LeavesValidatedTemporaryFileForRecoveryWhenReplacementFails()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        Directory.CreateDirectory(path);
        var store = new TradeRecordStore(path);

        var result = await store.SaveAsync([Record(11)]);

        result.Status.Should().Be(TradeRecordSaveStatus.Failed);
        Directory.Exists(path).Should().BeTrue();
        File.Exists(store.TemporaryFilePath).Should().BeTrue();
        TradeRecordCodec.Deserialize(
                await File.ReadAllTextAsync(store.TemporaryFilePath))
            .Records.Should().ContainSingle()
            .Which.Id.Should().Be(11);
    }

    [Test]
    public async Task ConcurrentStoreInstances_ProduceOneCompleteAtomicFile()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "trades.json");
        var saves = Enumerable.Range(1, 32)
            .Select(index => new TradeRecordStore(path)
                .SaveAsync([Record(index)]));

        var results = await Task.WhenAll(saves);
        var loaded = await new TradeRecordStore(path).LoadAsync();

        results.Should().OnlyContain(
            result => result.Status == TradeRecordSaveStatus.Saved);
        loaded.Status.Should().Be(TradeRecordLoadStatus.Loaded);
        loaded.Records.Should().ContainSingle();
        loaded.Records[0].Id.Should().BeInRange(1, 32);
        File.Exists(path + ".tmp").Should().BeFalse();
    }

    private static TradeRecord Record(
        long id,
        TradeRecordType type = TradeRecordType.ManualBuy)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = id * 10,
            Type = type,
            Description = $"trade-{id}"
        };
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"trade-record-store-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
