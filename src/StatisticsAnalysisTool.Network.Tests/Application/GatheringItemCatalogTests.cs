using System.Globalization;
using System.Reflection;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticAnalysisTool.Extractor;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringItemCatalogTests
{
    private static ItemCatalogEntry Entry(int index, string name, string? fame = "17", string? category = "wood",
        ItemCatalogType type = ItemCatalogType.Simple) => new(index, name, new Dictionary<string, string>(), 4, 0, "", "wood", "")
        { ItemType = type, GatheringMetadata = new(category, fame) };

    [Test]
    public void Lookup_ExactNamesWinAndCleanFallbackUsesFirstSourceWithoutCleaningTheQuery()
    {
        var first = Entry(1, "RESOURCE@2"); var second = Entry(2, "RESOURCE@1"); var exact = Entry(3, "RESOURCE");
        var fallback = new GatheringItemCatalog(new([first, second]), CultureInfo.InvariantCulture);
        fallback.Resolve("RESOURCE").Should().BeSameAs(first);
        fallback.Resolve("RESOURCE@1").Should().BeSameAs(second);
        fallback.Resolve("RESOURCE@3").Should().BeNull(); fallback.Resolve("resource").Should().BeNull();
        new GatheringItemCatalog(new([first, second, exact]), CultureInfo.InvariantCulture)
            .Resolve("RESOURCE").Should().BeSameAs(exact);
    }

    [TestCase("en-US", "1,234", 1234)]
    [TestCase("de-DE", "1.234", 1234)]
    [TestCase("en-US", "12.0", 12)]
    [TestCase("en-US", "12.5", 0)]
    [TestCase("en-US", "-7", -7)]
    [TestCase("en-US", "2147483648", 0)]
    [TestCase("en-US", null, 0)]
    [TestCase("en-US", "invalid", 0)]
    public void Fame_UsesOnlySimpleItemAndExplicitCulture(string culture, string? raw, int expected)
    {
        var adapter = new GatheringItemCatalog(new([Entry(1, "ITEM", raw), Entry(2, "EQUIP", raw, type: ItemCatalogType.Equipment)]),
            CultureInfo.GetCultureInfo(culture));
        adapter.Resolve(1)!.GainedFame.Should().Be(expected); adapter.Resolve(2)!.GainedFame.Should().Be(0);
    }

    [Test]
    public async Task Load_PreservesRawCategoryAndValidatesEveryEntryWithoutChangingLegacyClassification()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""
            [{"Index":1,"UniqueName":"ITEM","ItemType":"simpleitem","GatheringSchemaVersion":1,
              "ShopSubCategory2":" Wood ","FameValue":"18"},
             {"Index":2,"UniqueName":"LEGACY","ItemType":"simpleitem","FameValue":"99"}]
            """));
        var catalog = await ItemCatalog.LoadAsync(stream);
        var adapter = new GatheringItemCatalog(catalog, CultureInfo.InvariantCulture);
        catalog.TryGet(1, out var item).Should().BeTrue(); item!.GatheringCategory.Should().Be(GatheringResourceCategory.Wood);
        adapter.Category("ITEM").Should().Be(" Wood "); adapter.Resolve(1)!.GainedFame.Should().Be(18);
        adapter.Resolve(2).Should().BeNull(); adapter.IsReady.Should().BeFalse();
        GatheringStatisticsMath.Classify(adapter.Category("ITEM"), false).Should().Be(GatheringResourceType.Unknown);
    }

    [Test]
    public async Task Extractor_ExportsFameForSimpleItemsAndTheirEnchantmentsWithRawCategories()
    {
        var assembly = typeof(Extractor).Assembly;
        var itemData = assembly.GetType("StatisticAnalysisTool.Extractor.ItemData", true)!;
        using var localization = (IDisposable) Activator.CreateInstance(assembly.GetType("StatisticAnalysisTool.Extractor.LocalizationData", true)!)!;
        using var output = new MemoryStream();
        output.Write(Encoding.UTF8.GetBytes("[" + Environment.NewLine));
        var xml = """
            <items>
              <simpleitem uniquename="T4_WOOD" famevalue="37" shopsubcategory2=" Wood ">
                <enchantments><enchantment enchantmentlevel="1" /></enchantments>
              </simpleitem>
              <equipmentitem uniquename="T4_EQUIP" famevalue="999" />
              <journalitem uniquename="T4_JOURNAL" />
            </items>
            """;
        itemData.GetMethod("ExtractFromByteArray", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [Encoding.UTF8.GetBytes(xml), output, localization]);
        await using var input = new MemoryStream(output.ToArray());
        var catalog = await ItemCatalog.LoadAsync(input); catalog.HasGatheringMetadata.Should().BeTrue();
        var adapter = new GatheringItemCatalog(catalog, CultureInfo.InvariantCulture);
        adapter.Resolve(1)!.GainedFame.Should().Be(37); adapter.Resolve(2)!.GainedFame.Should().Be(37);
        adapter.Resolve(3)!.GainedFame.Should().Be(0); adapter.Category("T4_WOOD@1").Should().Be(" Wood ");
        catalog.Count.Should().Be(6); // base/enchantment/equipment/journal/empty/full
    }
}
