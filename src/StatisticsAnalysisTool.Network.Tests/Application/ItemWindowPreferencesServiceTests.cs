using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemWindowPreferencesServiceTests
{
    [Test]
    public void CreateStartupState_DefaultsEveryLocationAndRuntimeChoice()
    {
        var startup = ItemWindowPreferencesService.CreateStartupState(
            null,
            StringComparer.Ordinal);

        startup.LocationFilters.Should().HaveCount(14);
        startup.LocationFilters.Should().OnlyContain(filter =>
            filter.IsChecked);
        startup.LocationFilters.Select(filter => filter.ParameterName)
            .Should().BeInAscendingOrder(StringComparer.Ordinal);
        startup.MainQualitySelection.Should().Be(ItemWindowQuality.Normal);
        startup.HistoryQualitySelection.Should().Be(ItemWindowQuality.Normal);
        startup.IsAutomaticRefreshActiveAfterInitialRefresh.Should().BeTrue();
    }

    [Test]
    public void CreateStartupState_OverlaysLocationsButIgnoresStoredQualities()
    {
        var preferences = new ItemWindowPreferences(
            [
                new(
                    ItemWindowMarketLocation.CaerleonMarket,
                    false),
                new(
                    ItemWindowMarketLocation.CaerleonMarket,
                    true),
                new(
                    ItemWindowMarketLocation.SmugglersDen,
                    false),
                new(ItemWindowMarketLocation.Unknown, false)
            ],
            (int) ItemWindowQuality.Masterpiece,
            (int) ItemWindowQuality.Outstanding);

        var startup = ItemWindowPreferencesService.CreateStartupState(
            preferences,
            StringComparer.Ordinal);

        startup.LocationFilters.Single(filter => filter.Location
                == ItemWindowMarketLocation.CaerleonMarket)
            .IsChecked.Should().BeTrue(
                "the final duplicate is the current Windows overlay value");
        startup.LocationFilters.Single(filter => filter.Location
                == ItemWindowMarketLocation.SmugglersDen)
            .IsChecked.Should().BeFalse();
        startup.LocationFilters.Should().NotContain(filter =>
            filter.Location == ItemWindowMarketLocation.Unknown);
        startup.MainQualitySelection.Should().Be(ItemWindowQuality.Normal,
            "the stored Main quality is currently ignored on every open");
        startup.HistoryQualitySelection.Should().Be(ItemWindowQuality.Normal,
            "the stored History quality is currently ignored on every open");
    }

    [Test]
    public void Capture_PreservesCloseTimeOrderAndCurrentQualityFields()
    {
        var preferences = ItemWindowPreferencesService.Capture(
            [
                new(
                    ItemWindowMarketLocation.SmugglersDen,
                    false),
                new(
                    ItemWindowMarketLocation.CaerleonMarket,
                    true)
            ],
            ItemWindowQuality.Excellent,
            ItemWindowQuality.Good);

        preferences.LocationFilters.Should().Equal(
            new ItemWindowLocationFilterState(
                ItemWindowMarketLocation.SmugglersDen,
                false),
            new ItemWindowLocationFilterState(
                ItemWindowMarketLocation.CaerleonMarket,
                true));
        preferences.MainQualitySelection.Should().Be(4);
        preferences.HistoryQualitySelection.Should().Be(2);
    }

    [Test]
    public void Capture_NullLocationsProducesAnEmptyDurableOverlay()
    {
        var preferences = ItemWindowPreferencesService.Capture(
            null,
            ItemWindowQuality.Normal,
            ItemWindowQuality.Normal);

        preferences.LocationFilters.Should().BeEmpty();
        ItemWindowPreferencesService.CreateStartupState(preferences)
            .LocationFilters.Should().OnlyContain(filter => filter.IsChecked);
    }
}
