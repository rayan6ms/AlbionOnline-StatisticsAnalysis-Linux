using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemsMetadataCatalogTests
{
    private const string SampleRawItemsJson = """
    {
      "items": {
        "simpleitem": [
          {
            "@uniquename": "T6_METALBAR",
            "@tier": "6",
            "@weight": "1.2",
            "@itemvalue": "128"
          },
          {
            "@uniquename": "T6_METALBAR_LEVEL2@2",
            "@tier": "6",
            "@enchantmentlevel": "2",
            "@weight": "1.2",
            "@itemvalue": "512"
          },
          {
            "@uniquename": "T6_LEATHER",
            "@tier": "6",
            "@weight": "0.9",
            "@itemvalue": "128"
          },
          {
            "@uniquename": "T6_LEATHER_LEVEL2@2",
            "@tier": "6",
            "@enchantmentlevel": "2",
            "@weight": "0.9",
            "@itemvalue": "512"
          }
        ],
        "weapon": [
          {
            "@uniquename": "T4_MAIN_SWORD",
            "@tier": "4",
            "@weight": "2.0",
            "@itempower": "700",
            "@attacktype": "physical",
            "@attackdamage": "60",
            "@attackspeed": "1.0",
            "@attackrange": "3",
            "@craftingcategory": "sword",
            "craftingspelllist": {
              "craftspell": [
                { "@uniquename": "HEROIC_STRIKE" },
                { "@uniquename": "PASSIVE_DEEP_CUTS", "@slots": "passive" }
              ]
            },
            "craftingrequirements": {
              "@amountcrafted": "1",
              "craftresource": [
                { "@uniquename": "T6_METALBAR", "@count": 16 },
                { "@uniquename": "T6_LEATHER", "@count": 8 }
              ]
            }
          },
          {
            "@uniquename": "T6_MAIN_SWORD",
            "@tier": "6",
            "@weight": "2.4",
            "@itempower": "900",
            "@attacktype": "physical",
            "@attackdamage": "84",
            "@attackspeed": "1.1",
            "@attackrange": "3",
            "@craftingcategory": "sword",
            "craftingspelllist": {
              "@reference": "T4_MAIN_SWORD",
              "craftspell": { "@uniquename": "MIGHTY_BLOW" }
            },
            "craftingrequirements": [
              {
                "@amountcrafted": "1",
                "craftresource": [
                  { "@uniquename": "T6_METALBAR", "@count": 16 },
                  { "@uniquename": "T6_LEATHER", "@count": 8 }
                ]
              }
            ],
            "enchantments": {
              "enchantment": [
                {
                  "@enchantmentlevel": "2",
                  "@itempower": "1100",
                  "craftingrequirements": {
                    "@amountcrafted": "1",
                    "craftresource": [
                      { "@uniquename": "T6_METALBAR_LEVEL2@2", "@count": 16, "@enchantmentlevel": "2" },
                      { "@uniquename": "T6_LEATHER_LEVEL2@2", "@count": 8, "@enchantmentlevel": "2" }
                    ]
                  }
                }
              ]
            }
          }
        ],
        "equipmentitem": {
          "@uniquename": "T6_ARMOR_PLATE_SET1",
          "@tier": "6",
          "@weight": "6.5",
          "@itempower": "900",
          "@physicalarmor": "312",
          "@magicresistance": "240",
          "@hitpointsmax": "220",
          "@craftingcategory": "plate_armor",
          "craftingrequirements": {
            "@amountcrafted": "1",
            "craftresource": { "@uniquename": "T6_METALBAR", "@count": 16 }
          }
        },
        "mount": {
          "@uniquename": "T6_MOUNT_HORSE",
          "@tier": "6",
          "@weight": "12",
          "@itempower": "900",
          "@mounthitpointsmax": "850",
          "@mounthitpointsregeneration": "12",
          "mountspelllist": {
            "mountspell": { "@uniquename": "GALLOP" }
          }
        },
        "consumableitem": {
          "@uniquename": "T6_POTION_HEAL",
          "@tier": "6",
          "@weight": "0.5",
          "@consumespell": "POTION_HEAL_BASE",
          "craftingrequirements": {
            "@amountcrafted": "5",
            "craftresource": { "@uniquename": "T6_LEATHER", "@count": 4 }
          },
          "enchantments": {
            "enchantment": {
              "@enchantmentlevel": "1",
              "@consumespell": "POTION_HEAL_E1"
            }
          }
        },
        "trackingitem": {
          "@uniquename": "T6_TRACKING_TOOL",
          "@tier": "6",
          "@itempower": "900",
          "@findtrackspell": "FIND_TRACK",
          "@trackingtimereduction": "0.15",
          "@trackingfamebonus": "0.20"
        }
      }
    }
    """;

    [Test]
    public void ParseRawItemsJson_ProducesCraftingRecipes_AndItemDetailsStatsAndSpells()
    {
        var catalog = ItemsMetadataCatalog.Parse(SampleRawItemsJson);

        // Crafting metadata includes base AND synthetic @2 enchanted variant
        catalog.CraftingMetadata.Should().ContainKey("T6_MAIN_SWORD");
        catalog.CraftingMetadata.Should().ContainKey("T6_MAIN_SWORD@2");
        catalog.CraftingMetadata.Should().ContainKey("T6_ARMOR_PLATE_SET1");
        catalog.CraftingMetadata.Should().ContainKey("T6_POTION_HEAL");

        var resolver = new CurrentCraftingRecipeResolver();
        var baseSword = catalog.CraftingMetadata["T6_MAIN_SWORD"];
        baseSword.ItemValue.Should().Be(3072d);

        var enchantedSword = catalog.CraftingMetadata["T6_MAIN_SWORD@2"];
        enchantedSword.ItemValue.Should().Be(12288d);
        resolver.IsCraftable(enchantedSword).Should().BeTrue();
        resolver.GetAmountCrafted(enchantedSword).Should().Be(1);
        var resources = resolver.GetResources(
            enchantedSword,
            key => catalog.CraftingMetadata.TryGetValue(key, out var item) ? item : null);
        resources.Should().HaveCount(2);
        resources.Should().Contain(r => r.UniqueName == "T6_METALBAR_LEVEL2@2" && r.QuantityPerRun == 16 && Math.Abs(r.UnitWeight - 1.2) < 0.001);
        resources.Should().Contain(r => r.UniqueName == "T6_LEATHER_LEVEL2@2" && r.QuantityPerRun == 8);

        resolver.GetAmountCrafted(catalog.CraftingMetadata["T6_POTION_HEAL"]).Should().Be(5);

        // Item Details resolver: inherited spells, enchanted ItemPower, stats across Weapon/Equipment/Mount/Consumable/Tracking
        var infoResolver = new CurrentItemInformationResolver(catalog.ItemDetailsMetadata);
        var t6SwordMeta = catalog.ItemDetailsMetadata.Single(m => m.UniqueName == "T6_MAIN_SWORD");
        infoResolver.GetItemPower(t6SwordMeta, enchantmentLevel: 0).Should().Be(900d);
        infoResolver.GetItemPower(t6SwordMeta, enchantmentLevel: 2).Should().Be(1100d);

        var swordSpells = infoResolver.GetSpells(t6SwordMeta, enchantmentLevel: 2);
        swordSpells.ActiveSpellUniqueNames.Should().Equal("HEROIC_STRIKE", "MIGHTY_BLOW");
        swordSpells.PassiveSpellUniqueNames.Should().Equal("PASSIVE_DEEP_CUTS");

        var swordStats = infoResolver.GetStats(t6SwordMeta, enchantmentLevel: 2);
        swordStats.Should().Contain(s => s.TranslationKey == "ITEM_POWER" && s.Value == 1100d);
        swordStats.Should().Contain(s => s.FallbackName == "Attack Damage" && s.Value == 84d);

        var armorMeta = catalog.ItemDetailsMetadata.Single(m => m.UniqueName == "T6_ARMOR_PLATE_SET1");
        infoResolver.GetStats(armorMeta, 0).Should().Contain(s => s.FallbackName == "Physical Armor" && s.Value == 312d);

        var mountMeta = catalog.ItemDetailsMetadata.Single(m => m.UniqueName == "T6_MOUNT_HORSE");
        infoResolver.GetSpells(mountMeta, 0).ActiveSpellUniqueNames.Should().Equal("GALLOP");
        infoResolver.GetStats(mountMeta, 0).Should().Contain(s => s.FallbackName == "Mount Health" && s.Value == 850d);

        var potionMeta = catalog.ItemDetailsMetadata.Single(m => m.UniqueName == "T6_POTION_HEAL");
        infoResolver.GetSpells(potionMeta, enchantmentLevel: 0).ActiveSpellUniqueNames.Should().Equal("POTION_HEAL_BASE");
        infoResolver.GetSpells(potionMeta, enchantmentLevel: 1).ActiveSpellUniqueNames.Should().Equal("POTION_HEAL_E1");

        var trackMeta = catalog.ItemDetailsMetadata.Single(m => m.UniqueName == "T6_TRACKING_TOOL");
        infoResolver.GetSpells(trackMeta, 0).ActiveSpellUniqueNames.Should().Equal("FIND_TRACK");
        infoResolver.GetStats(trackMeta, 0).Should().Contain(s => s.FallbackName == "Tracking Fame Bonus" && Math.Abs(s.Value - 0.20) < 0.001);
    }

    [Test]
    public async Task SaveCacheAsync_AndLinuxItemsMetadataService_RoundTripsAtomicallyAndHandlesStaleness()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"items-meta-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var cachePath = Path.Combine(directory, "items-metadata.json");
            var fakeExtractor = new FakeItemsMetadataExtractor(SampleRawItemsJson)
            {
                SourceNewer = true
            };
            var service = new LinuxItemsMetadataService(fakeExtractor);

            // First call extracts raw items.json and persists compact 0600 items-metadata.json
            var refreshed = await service.PrepareAsync(
                catalogOverride: null,
                gameFolder: "/fake/albion",
                defaultCatalogPath: cachePath);
            refreshed.State.Should().Be(LinuxItemsMetadataState.Refreshed);
            refreshed.Catalog.CraftingMetadata.Should().ContainKey("T6_MAIN_SWORD@2");
            refreshed.Catalog.ItemDetailsMetadata.Should().HaveCount(6);
            File.Exists(cachePath).Should().BeTrue();
            fakeExtractor.ExtractCount.Should().Be(1);

            // Second call with up-to-date cache loads directly without re-extracting
            fakeExtractor.SourceNewer = false;
            var current = await service.PrepareAsync(
                catalogOverride: null,
                gameFolder: "/fake/albion",
                defaultCatalogPath: cachePath);
            current.State.Should().Be(LinuxItemsMetadataState.Current);
            current.Catalog.CraftingMetadata.Should().ContainKey("T6_MAIN_SWORD@2");
            current.Catalog.CraftingMetadata["T6_MAIN_SWORD"].ItemValue.Should().Be(3072d);
            current.Catalog.CraftingMetadata["T6_MAIN_SWORD@2"].ItemValue.Should().Be(12288d);
            current.Catalog.ItemDetailsMetadata.Should().HaveCount(6);
            fakeExtractor.ExtractCount.Should().Be(1);

            // Extraction failure falls back cleanly to previous cache
            fakeExtractor.SourceNewer = true;
            fakeExtractor.ShouldThrow = true;
            var fallback = await service.PrepareAsync(
                catalogOverride: null,
                gameFolder: "/fake/albion",
                defaultCatalogPath: cachePath);
            fallback.State.Should().Be(LinuxItemsMetadataState.Cached);
            fallback.Catalog.CraftingMetadata.Should().ContainKey("T6_MAIN_SWORD@2");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FakeItemsMetadataExtractor(string rawItemsJson) : IItemsMetadataExtractor
    {
        public bool SourceNewer { get; set; }
        public bool ShouldThrow { get; set; }
        public int ExtractCount { get; private set; }

        public bool IsSourceNewer(string catalogPath, string gameFolder) => SourceNewer;

        public async Task ExtractRawItemsJsonAsync(string gameFolder, string outputPath)
        {
            ExtractCount++;
            if (ShouldThrow)
            {
                throw new IOException("Simulated extraction error");
            }

            await File.WriteAllTextAsync(outputPath, rawItemsJson);
        }
    }
}
