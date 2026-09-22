using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemCatalogTests
{
    [Test]
    public void DamageMeterResolver_NormalizesEnchantedPotionToBaseItem()
    {
        var items = new ItemCatalog(
        [
            new ItemCatalogEntry(
                100,
                "T4_POTION_HEAL",
                new Dictionary<string, string>(),
                4,
                0,
                "",
                "",
                "")
            {
                SlotType = "potion"
            },
            new ItemCatalogEntry(
                101,
                "T4_POTION_HEAL@1",
                new Dictionary<string, string>(),
                4,
                1,
                "",
                "",
                "")
            {
                SlotType = "potion"
            }
        ]);
        var spells = new SpellCatalog(
        [
            new SpellCatalogEntry(0, "DUMMY", "", "", "", ""),
            new SpellCatalogEntry(
                1, "POTION_HEAL", "", "", "", "")
        ]);
        var resolver = new DamageMeterMetadataResolver(
            spellCatalog: spells,
            itemCatalog: items);

        var itemIndex = resolver.ResolveSpellItemIndex(
            1,
            new TrackingCombatEquipment(
                0, 0, 0, 0, 0, 0, 0, 0, 101, 0));

        itemIndex.Should().Be(100);
    }

    [Test]
    public async Task LoadAsync_PreservesCurrentIndexedMetadataAndFallbacks()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            """
            [
              {
                "Index": "101",
                "UniqueName": "T4_WOOD",
                "LocalizedNames": {
                  "EN-US": "Pine Logs",
                  "PT-BR": "Toras de Pinheiro"
                },
                "Tier": "4",
                "EnchantmentLevel": "0",
                "UiSprite": "T4_WOOD",
                "ShopCategory": "resources",
                "ShopSubCategory1": "resources",
                "ShopSubCategory2": "wood",
                "ShopSubCategory3": "logs",
                "SlotType": "mainhand",
                "ResourceType": "WOOD",
                "ItemType": "weapon",
                "InformationSchemaVersion": "1",
                "Weight": "3.5",
                "Durability": "42.5",
                "CanBeOvercharged": true,
                "ShowInMarketplace": true
              },
              {
                "Index": "102",
                "UniqueName": "T5_ORE@2",
                "LocalizedNames": {
                  "EN-US": "Titanium Steel Bar"
                },
                "Tier": "5",
                "EnchantmentLevel": "2",
                "ShopSubCategory2": "ore"
              },
              {
                "Index": "103",
                "UniqueName": "T4_FIBER",
                "ShopSubCategory2": "fiber"
              },
              {
                "Index": "104",
                "UniqueName": "T4_HIDE",
                "ShopSubCategory2": "hide"
              },
              {
                "Index": "105",
                "UniqueName": "T4_ROCK",
                "ShopSubCategory2": "rock"
              },
              {
                "Index": "106",
                "UniqueName": "T4_UNKNOWN"
              },
              {
                "Index": "0",
                "UniqueName": "INVALID"
              }
            ]
            """));

        var catalog = await ItemCatalog.LoadAsync(stream);

        catalog.Count.Should().Be(6);
        catalog.TryGet(101, out var wood).Should().BeTrue();
        wood!.GetLocalizedName("pt-br").Should().Be("Toras de Pinheiro");
        wood.GetLocalizedName("de-DE").Should().Be("Pine Logs");
        wood.GatheringCategory.Should().Be(GatheringResourceCategory.Wood);
        wood.ShopCategory.Should().Be("resources");
        wood.ShopSubCategory1.Should().Be("resources");
        wood.ShopSubCategory3.Should().Be("logs");
        wood.SlotType.Should().Be("mainhand");
        wood.ItemType.Should().Be(ItemCatalogType.Weapon);
        catalog.HasLoggingTypeMetadata.Should().BeTrue();
        catalog.HasEquipmentMetadata.Should().BeTrue();
        catalog.HasItemSearchMetadata.Should().BeTrue();
        catalog.HasItemWindowInformationMetadata.Should().BeTrue();
        wood.ItemWindowInformation.Should().BeEquivalentTo(
            new ItemWindowInformationMetadata(
                "resources",
                "resources",
                "3.5",
                42.5,
                true,
                true));
        catalog.Entries.Select(x => x.Index).Should()
            .Equal(101, 102, 103, 104, 105, 106);
        catalog.TryGet("T4_WOOD", out var woodByName).Should().BeTrue();
        woodByName.Should().BeSameAs(wood);
        wood.TierLevel.Should().Be("T4.0");
        wood.RenderUri.AbsoluteUri.Should().EndWith("/T4_WOOD");
        catalog.TryGetByLocalizedName(
                "toras de pinheiro",
                0,
                out var localizedWood)
            .Should().BeTrue();
        localizedWood.Should().BeSameAs(wood);
        catalog.TryGetByLocalizedName(
                "Toras de Pinheiro",
                1,
                out _)
            .Should().BeFalse();

        catalog.TryGet(102, out var enchantedOre).Should().BeTrue();
        enchantedOre!.GetLocalizedName("pt-BR")
            .Should().Be("Titanium Steel Bar");
        enchantedOre.GatheringCategory.Should()
            .Be(GatheringResourceCategory.Ore);
        enchantedOre.TierLevel.Should().Be("T5.2");

        catalog.TryGet(103, out var fiber).Should().BeTrue();
        fiber!.GatheringCategory.Should().Be(GatheringResourceCategory.Fiber);
        fiber.GetLocalizedName("en-US").Should().Be("T4_FIBER");
        catalog.TryGet(104, out var hide).Should().BeTrue();
        hide!.GatheringCategory.Should().Be(GatheringResourceCategory.Hide);
        catalog.TryGet(105, out var rock).Should().BeTrue();
        rock!.GatheringCategory.Should().Be(GatheringResourceCategory.Rock);
        catalog.TryGet(106, out var unknown).Should().BeTrue();
        unknown!.GatheringCategory.Should()
            .Be(GatheringResourceCategory.Unknown);
        ItemCatalogEntry.ClassifyGatheringResource(
                null,
                hasBeenFished: true)
            .Should().Be(GatheringResourceCategory.Fishing);
        ItemCatalogEntry.ClassifyItemType("consumableitem")
            .Should().Be(ItemCatalogType.Consumable);
        ItemCatalogEntry.ClassifyItemType("equipmentitem")
            .Should().Be(ItemCatalogType.Equipment);
        ItemCatalogEntry.ClassifyItemType("not-an-item-type")
            .Should().Be(ItemCatalogType.Unknown);
    }

    [Test]
    public async Task LoadAsync_RejectsMalformedOrUnusableCatalogs()
    {
        await using var malformed =
            new MemoryStream(Encoding.UTF8.GetBytes("{ broken"));
        await using var unusable =
            new MemoryStream(Encoding.UTF8.GetBytes(
                """[{"Index":"0","UniqueName":""}]"""));

        var malformedAction = async () =>
            await ItemCatalog.LoadAsync(malformed);
        var unusableAction = async () =>
            await ItemCatalog.LoadAsync(unusable);

        await malformedAction.Should().ThrowAsync<System.Text.Json.JsonException>();
        await unusableAction.Should().ThrowAsync<InvalidDataException>();
    }
}
