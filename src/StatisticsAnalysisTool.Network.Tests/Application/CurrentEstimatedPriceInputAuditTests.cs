using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Events;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.Models.NetworkModel;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceInputAuditTests
{
    private static DiscoveredItem? Item(string family, Dictionary<byte, object> values) => family switch
    {
        "simple" => new NewSimpleItemEvent(values).Item, "equipment" => new NewEquipmentItemEvent(values).Item,
        "furniture" => new NewFurnitureItemEvent(values).Item, "journal" => new NewJournalItemEvent(values).Item,
        "trophy" => new NewKillTrophyItemEvent(values).Item, "laborer" => new NewLaborerItemEvent(values).Item,
        _ => new NewSiegeBannerItemEvent(values).Item
    };
    [TestCase("simple")] [TestCase("equipment")] [TestCase("furniture")] [TestCase("journal")] [TestCase("trophy")] [TestCase("laborer")] [TestCase("banner")]
    public void ActualCurrentNativeEventSourcesSupplyTheAddBoundaryWithoutQuantityOrMainCharacterFiltering(string family)
    {
        var item = Item(family, new() { [0] = 0L, [1] = 1, [2] = -17, [4] = 1_234_567L })!;
        item.Should().NotBeNull(); item.ItemIndex.Should().Be(1); item.Quantity.Should().Be(-17); item.EstimatedMarketValueInternal.Should().Be(1_234_567);
        ((int)item.Quality).Should().Be(family == "equipment" ? 0 : -1);
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A");
        host.Observe(item.ItemIndex, item.EstimatedMarketValueInternal, () => Now, (TrackingItemQuality)item.Quality);
        var value = host.Values[0].EstimatedMarketValues![0]; value.Timestamp.Should().Be(Now); value.MarketValueInternal.Should().Be(item.EstimatedMarketValueInternal);
    }

    [TestCase(false, 0, -1)] [TestCase(false, 1, 0)] [TestCase(false, 2, 1)] [TestCase(false, 5, 4)] [TestCase(false, 6, -1)]
    [TestCase(true, 0, -1)] [TestCase(true, 1, 0)] [TestCase(true, 2, 1)] [TestCase(true, 5, 4)] [TestCase(true, 6, -1)]
    public void NativeEquipmentStringSlotSixShiftsQualityAndDurabilityKeys(bool shifted, int quality, int expected)
    {
        var values = new Dictionary<byte, object> { [0] = 10L, [1] = 1, [4] = 1L };
        if (shifted) { values[6] = "name"; values[7] = quality; values[8] = 70_000L; }
        else { values[6] = quality; values[7] = 70_000L; }
        var item = Item("equipment", values)!; ((int)item.Quality).Should().Be(expected); item.CurrentDurability.InternalValue.Should().Be(70_000);
    }

    [TestCase("simple")] [TestCase("equipment")] [TestCase("banner")]
    public void MissingOrNonIntegralObjectIdentityDoesNotCreateNativeHandlerInput(string family)
    {
        Item(family, new() { [1] = 1, [4] = 1L }).Should().BeNull();
        Item(family, new() { [0] = "10", [1] = 1, [4] = 1L }).Should().BeNull();
        Item(family, new() { [0] = 10.0, [1] = 1, [4] = 1L }).Should().BeNull();
    }
}
