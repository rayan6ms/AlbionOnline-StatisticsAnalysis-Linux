using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class SpellCatalogTests
{
    [Test]
    public async Task LoadAsync_PreservesExactWindowsWireIndexOrder()
    {
        await using var stream = XmlStream(ValidSpells);

        var catalog = await SpellCatalog.LoadAsync(stream);

        catalog.Count.Should().Be(4);
        catalog.Entries.Select(entry => entry.Index)
            .Should().Equal(0, 1, 2, 3);
        catalog.Entries.Select(entry => entry.UniqueName)
            .Should().Equal(
                "PASSIVE_FIXTURE",
                "ACTIVE_CHANNEL_FIXTURE",
                "ACTIVE_CHANNEL_FIXTURE",
                "TOGGLE_FIXTURE");
        catalog.GetByIndexOrDefault(1)!.Target.Should().Be("enemy");
        catalog.GetByIndexOrDefault(2)!.Category.Should().Be("damage");
        catalog.GetByIndexOrDefault(4).Should().BeNull();
    }

    [Test]
    public async Task Localization_UsesKeysAndWindowsFallback()
    {
        await using var stream = XmlStream(ValidSpells);
        var catalog = await SpellCatalog.LoadAsync(stream);

        catalog.ResolveLocalizedName(
                "ACTIVE_CHANNEL_FIXTURE",
                key => key == "@SPELL_ACTIVE"
                    ? "Active Fixture"
                    : key)
            .Should().Be("Active Fixture");
        catalog.ResolveLocalizedDescription(
                "ACTIVE_CHANNEL_FIXTURE",
                key => key == "@SPELL_ACTIVE_DESC"
                    ? "Description"
                    : key)
            .Should().Be("Description");
        catalog.ResolveLocalizedName(
                "TOGGLE_FIXTURE",
                key => key)
            .Should().Be("TOGGLE_FIXTURE");
        catalog.ResolveLocalizedName(
                "MISSING",
                key => key)
            .Should().Be("MISSING");
    }

    [Test]
    public void FromElements_RejectsUnknownRootChild()
    {
        var elements = System.Xml.Linq.XDocument.Parse(
                "<spells><unexpected /></spells>")
            .Root!
            .Elements();

        var action = () => SpellCatalog.FromElements(elements);

        action.Should().Throw<FormatException>();
    }

    [Test]
    public async Task LoadAsync_RejectsEmptyCatalog()
    {
        await using var stream = XmlStream(
            "<spells><colortag tag=\"fixture\" /></spells>");

        var action = async () => await SpellCatalog.LoadAsync(stream);

        await action.Should().ThrowAsync<InvalidDataException>();
    }

    private const string ValidSpells =
        """
        <spells>
          <colortag tag="[dmg]" colorformat="[red]" />
          <passivespell
              uniquename="PASSIVE_FIXTURE"
              namelocatag="@SPELL_PASSIVE" />
          <activespell
              uniquename="ACTIVE_CHANNEL_FIXTURE"
              target="enemy"
              category="damage"
              namelocatag="@SPELL_ACTIVE"
              descriptionlocatag="@SPELL_ACTIVE_DESC">
            <channelingspell />
          </activespell>
          <togglespell uniquename="TOGGLE_FIXTURE" target="self" />
        </spells>
        """;

    private static MemoryStream XmlStream(string xml)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(xml));
    }
}
