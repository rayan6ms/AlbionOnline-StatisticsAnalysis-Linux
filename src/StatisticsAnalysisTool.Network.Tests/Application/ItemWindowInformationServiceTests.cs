using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemWindowInformationServiceTests
{
    private static readonly ItemWindowInformationMetadata Metadata = new(
        "equipment",
        "armor",
        "2.5",
        99.5,
        true,
        true);

    [TestCase(ItemCatalogType.Weapon)]
    [TestCase(ItemCatalogType.Equipment)]
    public void Create_ProjectsEveryCombatEquipmentField(
        ItemCatalogType itemType)
    {
        var projection = ItemWindowInformationService.Create(
            itemType,
            Metadata);

        projection.IsAvailable.Should().BeTrue();
        projection.ShopCategory.Should().Be("equipment");
        projection.ShopSubCategory1.Should().Be("armor");
        projection.Durability.Should().Be(99.5);
        projection.CanBeOvercharged.Should().BeTrue();
        projection.ShowInMarketplace.Should().BeTrue();
        projection.Weight.Should().Be("2.5");
    }

    [TestCase(ItemCatalogType.Mount)]
    [TestCase(ItemCatalogType.Furniture)]
    public void Create_ProjectsDurabilityAndMarketplaceWithoutOvercharge(
        ItemCatalogType itemType)
    {
        var projection = ItemWindowInformationService.Create(
            itemType,
            Metadata);

        projection.Durability.Should().Be(99.5);
        projection.CanBeOvercharged.Should().BeNull();
        projection.ShowInMarketplace.Should().BeTrue();
    }

    [Test]
    public void Create_ProjectsFarmableMarketplaceOnly()
    {
        var projection = ItemWindowInformationService.Create(
            ItemCatalogType.Farmable,
            Metadata);

        projection.Durability.Should().Be(0);
        projection.CanBeOvercharged.Should().BeNull();
        projection.ShowInMarketplace.Should().BeTrue();
    }

    [Test]
    public void Create_TransformationWeaponIgnoresExistingCombatFields()
    {
        var projection = ItemWindowInformationService.Create(
            ItemCatalogType.TransformationWeapon,
            Metadata);

        projection.IsAvailable.Should().BeTrue();
        projection.Durability.Should().Be(0);
        projection.CanBeOvercharged.Should().BeNull();
        projection.ShowInMarketplace.Should().BeNull();
        projection.Weight.Should().Be("2.5");
    }

    [Test]
    public void Create_ProjectsOnlyCommonFieldsForRemainingWindowsFamilies()
    {
        ItemCatalogType[] itemTypes =
        [
            ItemCatalogType.Simple,
            ItemCatalogType.Consumable,
            ItemCatalogType.ConsumableFromInventory,
            ItemCatalogType.Journal,
            ItemCatalogType.LabourerContract,
            ItemCatalogType.Hideout,
            ItemCatalogType.CrystalLeague,
            ItemCatalogType.KillTrophy,
            ItemCatalogType.TrackingItem
        ];

        foreach (var itemType in itemTypes)
        {
            var projection = ItemWindowInformationService.Create(
                itemType,
                Metadata);
            projection.IsAvailable.Should().BeTrue();
            projection.ShopCategory.Should().Be("equipment");
            projection.ShopSubCategory1.Should().Be("armor");
            projection.Weight.Should().Be("2.5");
            projection.Durability.Should().Be(0);
            projection.CanBeOvercharged.Should().BeNull();
            projection.ShowInMarketplace.Should().BeNull();
        }
    }

    [TestCase(ItemCatalogType.Unknown)]
    [TestCase(ItemCatalogType.MountSkin)]
    public void Create_LeavesUnsupportedWindowsFamiliesUnavailable(
        ItemCatalogType itemType)
    {
        var projection = ItemWindowInformationService.Create(
            itemType,
            Metadata);

        projection.Should().BeEquivalentTo(
            ItemWindowInformationService.Create(itemType, null));
        projection.IsAvailable.Should().BeFalse();
    }

    [Test]
    public void Create_RequiresCurrentInformationMetadata()
    {
        var entry = new ItemCatalogEntry(
            1,
            "T4_MAIN_SWORD",
            new Dictionary<string, string>(),
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Weapon
        };

        ItemWindowInformationService.Create(entry).IsAvailable.Should()
            .BeFalse();
        ItemWindowInformationService.Create((ItemCatalogEntry?) null)
            .IsAvailable.Should().BeFalse();
    }
}
