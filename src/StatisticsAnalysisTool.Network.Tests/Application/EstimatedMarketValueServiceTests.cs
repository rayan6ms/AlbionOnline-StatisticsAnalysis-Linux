using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class EstimatedMarketValueServiceTests
{
    [Test]
    public void Apply_UsesWindowsSelectionAndPersistenceContract()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(directory, "EstimatedMarketValues.json");
            var store = new EstimatedMarketValueStore(path);
            var service = new EstimatedMarketValueService(store);
            var captureStartedAt =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var observedAt = captureStartedAt.AddYears(-2);
            var snapshot = CreateSnapshot(
                captureStartedAt,
                [
                    Market(1, observedAt, 1_000_000, TrackingItemQuality.Normal),
                    Market(2, observedAt, 2_000_000, TrackingItemQuality.Good),
                    Market(3, observedAt, 3_500_000, TrackingItemQuality.Outstanding),
                    Market(4, observedAt, 4_000_000, TrackingItemQuality.Excellent),
                    Market(5, observedAt, 10_000_000, TrackingItemQuality.Masterpiece)
                ]);
            var catalog = CreateCatalog();

            service.Apply(snapshot, ItemCatalog.Empty).Should().BeTrue();
            File.Exists(path).Should().BeFalse();
            service.Apply(snapshot, catalog).Should().BeTrue();

            service.GetNearestToAverageInternal("T4_WOOD")
                .Should().Be(3_500_000);
            service.GetNearestToAverageInternal(2715, catalog)
                .Should().Be(3_500_000);
            store.Load().Should().ContainSingle()
                .Which.Values.Should().HaveCount(5);
            new EstimatedMarketValueService(store)
                .GetNearestToAverageInternal("T4_WOOD")
                .Should().Be(3_500_000);
            File.ReadAllText(path).Should()
                .Contain("\"Name\": \"T4_WOOD\"")
                .And.Contain("\"EstValues\"")
                .And.Contain("\"TS\"")
                .And.Contain("\"MV\"")
                .And.Contain("\"Q\"");
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Load_WithMalformedData_ReturnsEmpty()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(directory, "EstimatedMarketValues.json");
            File.WriteAllText(path, "{ definitely-not-json");

            new EstimatedMarketValueStore(path).Load().Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_WithRequiredServer_IgnoresOtherServerAndUnknownEvents()
    {
        var directory = CreateTestDirectory();
        try
        {
            var service = new EstimatedMarketValueService(
                new EstimatedMarketValueStore(
                    Path.Combine(
                        directory,
                        "EstimatedMarketValues.json")));
            var captureStartedAt =
                new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var snapshot = CreateSnapshot(
                captureStartedAt,
                [
                    Market(
                        1,
                        captureStartedAt,
                        1_000_000,
                        TrackingItemQuality.Normal,
                        AlbionServerLocation.America),
                    Market(
                        2,
                        captureStartedAt.AddSeconds(1),
                        2_000_000,
                        TrackingItemQuality.Good,
                        AlbionServerLocation.Europe),
                    Market(
                        3,
                        captureStartedAt.AddSeconds(2),
                        3_000_000,
                        TrackingItemQuality.Outstanding,
                        AlbionServerLocation.Unknown)
                ]);

            service.Apply(
                    snapshot,
                    CreateCatalog(),
                    AlbionServerLocation.Europe)
                .Should().BeTrue();

            service.Entries.Should().ContainSingle()
                .Which.Values.Should().ContainSingle()
                .Which.MarketValueInternal.Should().Be(2_000_000);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TrackingEstimatedMarketValueEvent Market(
        long sequence,
        DateTimeOffset observedAt,
        long marketValueInternal,
        TrackingItemQuality quality,
        AlbionServerLocation server = AlbionServerLocation.Unknown)
    {
        return new TrackingEstimatedMarketValueEvent(
            sequence,
            observedAt,
            2715,
            marketValueInternal,
            quality,
            server);
    }

    private static TrackingPacketSnapshot CreateSnapshot(
        DateTimeOffset captureStartedAt,
        IReadOnlyList<TrackingEstimatedMarketValueEvent> events)
    {
        return new TrackingPacketSnapshot(
            captureStartedAt,
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt,
            EstimatedMarketValueEvents = events,
            LatestEstimatedMarketValueEventSequence =
                events.Max(x => x.Sequence)
        };
    }

    private static ItemCatalog CreateCatalog()
    {
        return new ItemCatalog(
        [
            new ItemCatalogEntry(
                2715,
                "T4_WOOD",
                new Dictionary<string, string>
                {
                    ["en-US"] = "Pine Logs"
                },
                4,
                0,
                "T4_WOOD",
                "wood",
                "WOOD")
        ]);
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-market-value-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
