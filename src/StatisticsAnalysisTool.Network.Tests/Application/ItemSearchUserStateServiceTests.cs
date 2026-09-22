using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemSearchUserStateServiceTests
{
    [Test]
    public void LoadAndProjection_PreserveWindowsShapesAndMergeEstimatedValue()
    {
        using var scope = new TestDirectory();
        File.WriteAllText(
            scope.FavoritesPath,
            "[\"T4_MAIN_SWORD\",\"T4_MAIN_SWORD\",\"MISSING\"]");
        File.WriteAllText(
            scope.AlertsPath,
            "[{\"UniqueName\":\"T4_MAIN_SWORD\","
            + "\"MinSellUndercutPrice\":123456}]");
        var estimatedStore = new EstimatedMarketValueStore(
            scope.EstimatedValuesPath);
        estimatedStore.Save(
        [
            new EstimatedMarketValueEntry(
                "T4_MAIN_SWORD",
                [
                    new EstimatedMarketValuePoint(
                        new DateTime(2026, 8, 9, 10, 0, 0, DateTimeKind.Utc),
                        7_890_000,
                        TrackingItemQuality.Excellent)
                ])
        ]).Should().BeTrue();

        var service = scope.CreateService();
        var states = service.CreateItemStates(
            Catalog,
            new EstimatedMarketValueService(estimatedStore));

        states.Should().ContainKey("T4_MAIN_SWORD");
        states["T4_MAIN_SWORD"].Should().Be(new ItemSearchItemState(
            IsAlertActive: true,
            AlertMinSellPrice: 123_456,
            IsFavorite: true,
            EstimatedMarketValue: new EstimatedMarketValuePoint(
                new DateTime(2026, 8, 9, 10, 0, 0, DateTimeKind.Utc),
                7_890_000,
                TrackingItemQuality.Excellent)));
        states.Should().NotContainKey("MISSING");
    }

    [Test]
    public void Mutations_AreDurablePrivateAndWindowsCompatible()
    {
        using var scope = new TestDirectory();
        var service = scope.CreateService();

        service.SetFavorite("T4_MAIN_SWORD", true).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Applied);
        service.SetAlert("T4_MAIN_SWORD", true, 456_789).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Applied);

        JsonSerializer.Deserialize<string[]>(
                File.ReadAllText(scope.FavoritesPath))
            .Should().Equal("T4_MAIN_SWORD");
        using (var alertJson = JsonDocument.Parse(
                   File.ReadAllText(scope.AlertsPath)))
        {
            var alert = alertJson.RootElement.EnumerateArray().Single();
            alert.GetProperty("UniqueName").GetString().Should()
                .Be("T4_MAIN_SWORD");
            alert.GetProperty("MinSellUndercutPrice").GetInt32().Should()
                .Be(456_789);
        }

        var reloaded = scope.CreateService().Current;
        reloaded.FavoriteUniqueNames.Should().Contain("T4_MAIN_SWORD");
        reloaded.ActiveAlerts["T4_MAIN_SWORD"].MinSellUndercutPrice
            .Should().Be(456_789);
        if (OperatingSystem.IsLinux())
        {
            File.GetUnixFileMode(scope.FavoritesPath).Should().Be(
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.GetUnixFileMode(scope.AlertsPath).Should().Be(
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Test]
    public void Alerts_RequirePositiveThresholdAndEnforceWindowsMaximum()
    {
        using var scope = new TestDirectory();
        var service = scope.CreateService();

        service.SetAlert("T4_MAIN_SWORD", true, 0).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Rejected);
        for (var index = 0;
             index < ItemSearchUserStateService.MaximumActiveAlerts;
             index++)
        {
            service.SetAlert($"ITEM_{index}", true, index + 1).Status.Should()
                .Be(ItemSearchUserStateChangeStatus.Applied);
        }

        service.SetAlert("ONE_TOO_MANY", true, 1).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Rejected);
        service.Current.ActiveAlerts.Should().HaveCount(10);
        service.SetAlert("ITEM_0", false, 0).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Applied);
        service.SetAlert("ONE_TOO_MANY", true, 1).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Applied);
    }

    [Test]
    public void FailedSave_DoesNotPublishUnpersistedMutation()
    {
        using var scope = new TestDirectory();
        var invalidParent = Path.Combine(scope.Path, "not-a-directory");
        File.WriteAllText(invalidParent, "occupied");
        var service = new ItemSearchUserStateService(
            new ItemSearchUserStateStore(
                Path.Combine(invalidParent, "FavoriteItems.json"),
                Path.Combine(invalidParent, "ActiveAlerts.json")));

        service.SetFavorite("T4_MAIN_SWORD", true).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.SaveFailed);
        service.SetAlert("T4_MAIN_SWORD", true, 10).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.SaveFailed);
        service.Current.FavoriteUniqueNames.Should().BeEmpty();
        service.Current.ActiveAlerts.Should().BeEmpty();
    }

    [Test]
    public void MalformedFiles_FailIndependentlyToEmptyState()
    {
        using var scope = new TestDirectory();
        File.WriteAllText(scope.FavoritesPath, "not json");
        File.WriteAllText(
            scope.AlertsPath,
            "[{\"UniqueName\":\"T4_MAIN_SWORD\","
            + "\"MinSellUndercutPrice\":25}]");

        var state = scope.CreateService().Current;

        state.FavoriteUniqueNames.Should().BeEmpty();
        state.ActiveAlerts.Should().ContainKey("T4_MAIN_SWORD");
    }

    private static ItemCatalog Catalog { get; } = new(
    [
        new ItemCatalogEntry(
            10,
            "T4_MAIN_SWORD",
            new Dictionary<string, string> { ["en-US"] = "Broadsword" },
            4,
            0,
            "T4_MAIN_SWORD",
            "sword",
            string.Empty)
    ]);

    private sealed class TestDirectory : IDisposable
    {
        public TestDirectory()
        {
            Path = System.IO.Path.Combine(
                TestContext.CurrentContext.WorkDirectory,
                $"item-search-state-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }
        public string FavoritesPath => System.IO.Path.Combine(
            Path,
            "FavoriteItems.json");
        public string AlertsPath => System.IO.Path.Combine(
            Path,
            "ActiveAlerts.json");
        public string EstimatedValuesPath => System.IO.Path.Combine(
            Path,
            "EstimatedMarketValues.json");

        public ItemSearchUserStateService CreateService() => new(
            new ItemSearchUserStateStore(FavoritesPath, AlertsPath));

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
