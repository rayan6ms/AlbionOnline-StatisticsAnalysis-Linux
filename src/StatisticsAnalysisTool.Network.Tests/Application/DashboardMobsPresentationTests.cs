using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.Localization;
using StatisticsAnalysisTool.Common.UserSettings;
using Wpf = StatisticsAnalysisTool.Models;

namespace StatisticsAnalysisTool.Network.Tests.Application;

public partial class DashboardMobsTests
{
    private static DashboardMobsPresentation Presentation(Func<DashboardMobCatalog> catalog) => new(new(catalog, TimeZoneInfo.Local,
        () => CultureInfo.CurrentCulture, () => CultureInfo.DefaultThreadCurrentCulture ?? CultureInfo.CurrentCulture,
        () => SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag, LocalizationController.Translation, LocalizationController.GameTranslation));

    [TestCase("value")] [TestCase("type")] [TestCase("case")]
    public async Task HashIgnoresValueTypeAndNameCaseAndRetainsRowIdentityExpansionAndSelection(string change)
    {
        var catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "A" }); var rows = new[] { Entry() };
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics(rows.Select(Windows).ToArray(), [], 2); actual.Update(rows, [], 2);
        var old = expected.VisibleMobs[0]; old.IsExpanded = true;
        var id = actual.Current!.Rows[0].Id; actual.Expand(id, true); actual.Select(id);
        var changed = rows.Select(x => change switch { "value" => x with { Value = 77 }, "type" => x with { ValueType = 18 }, _ => x with { MobUniqueName = "a" } }).ToArray();
        expected.UpdateStatistics(changed.Select(Windows).ToArray(), [], 2); actual.Update(changed, [], 2).Should().BeFalse();
        expected.VisibleMobs[0].Should().BeSameAs(old); actual.Current!.Rows[0].Id.Should().Be(id);
        actual.Current.Rows[0].IsExpanded.Should().BeTrue(); actual.Current.SelectedRowId.Should().Be(id);
        Matches(actual.Current.Statistics, expected);
    }

    [TestCase("range")] [TestCase("session")] [TestCase("time")] [TestCase("previous")]
    public async Task ChangedStatisticsRecreateRowsAndClearSelectionAndExpansion(string change)
    {
        var catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "A" }); var rows = new[] { Entry() };
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics(rows.Select(Windows).ToArray(), [], 2); actual.Update(rows, [], 2);
        var old = expected.VisibleMobs[0]; old.IsExpanded = true; var id = actual.Current!.Rows[0].Id; actual.Expand(id, true); actual.Select(id);
        var changed = rows.Select(x => change switch { "session" => x with { SessionId = Guid.NewGuid() },
            "time" => x with { OccurredAtUtc = x.OccurredAtUtc.AddTicks(1) }, _ => x }).ToArray();
        var previous = change == "previous" ? new[] { Entry() } : Array.Empty<DashboardStatisticEntry>(); var hours = change == "range" ? 3 : 2;
        expected.UpdateStatistics(changed.Select(Windows).ToArray(), previous.Select(Windows).ToArray(), hours);
        actual.Update(changed, previous, hours).Should().BeTrue();
        expected.VisibleMobs[0].Should().NotBeSameAs(old); expected.VisibleMobs[0].IsExpanded.Should().BeFalse();
        actual.Current!.Rows[0].Id.Should().NotBe(id); actual.Current.Rows[0].IsExpanded.Should().BeFalse(); actual.Current.SelectedRowId.Should().BeNull();
        Matches(actual.Current.Statistics, expected);
    }

    [Test]
    public async Task SameCountCatalogReplacementStaysStaleUntilLocalizationInvalidation()
    {
        var catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "A", NameLocatag = "@A", MobTypeCategory = "normal" });
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics([Windows(Entry())], [], 2); actual.Update([Entry()], [], 2);
        var id = actual.Current!.Rows[0].Id;
        catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "B", MobTypeCategory = "boss" });
        expected.UpdateStatistics([Windows(Entry())], [], 2); actual.Update([Entry()], [], 2).Should().BeFalse();
        actual.Current!.Rows[0].Id.Should().Be(id); actual.Current.Statistics.VisibleMobs[0].UniqueName.Should().Be("A");
        expected.RefreshLocalization(); actual.RefreshLocalization(); Matches(actual.Current.Statistics, expected);
        actual.Current.Rows[0].Item.UniqueName.Should().Be("B"); actual.Current.Statistics.MostKilledMob.UniqueName.Should().Be("A");
        expected.UpdateStatistics([Windows(Entry())], [], 2); actual.Update([Entry()], [], 2).Should().BeTrue();
        Matches(actual.Current.Statistics, expected);
    }

    [TestCase("duplicate")] [TestCase("blank")] [TestCase("empty")]
    public async Task RawCountMismatchForcesRepeatedRebuildAndNormalizesInvalidFilters(string kind)
    {
        var definitions = kind switch { "duplicate" => new DashboardMobDefinition[] { new() { UniqueName = "A" }, new() { UniqueName = "a" } },
            "blank" => [new() { UniqueName = "A" }, new() { UniqueName = " " }], _ => [] };
        var catalog = await Catalog(definitions); var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics([], [], 2); actual.Update([], [], 2);
        expected.SelectedMobTypeCategory = "missing"; actual.SetFilters("", "missing", "");
        expected.UpdateStatistics([], [], 2); actual.Update([], [], 2).Should().BeTrue();
        Matches(actual.Current!.Statistics, expected); actual.Current.Statistics.SelectedMobTypeCategory.Should().Be("");
    }

    [Test]
    public async Task SetterEqualityAndInvalidFilterNormalizationMatchWindowsAndFreshRowsClearExpansion()
    {
        var catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "A", MobTypeCategory = "normal", Faction = "heretic" });
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics([Windows(Entry())], [], 2); actual.Update([Entry()], [], 2);
        expected.SelectedMobTypeCategory = "NORMAL"; actual.SetFilters("", "NORMAL", "");
        var id = actual.Current!.Rows[0].Id; actual.Expand(id, true); actual.Select(id);
        expected.SelectedMobTypeCategory = "normal"; actual.SetFilters("", "normal", "").Should().BeFalse();
        actual.Current.Rows[0].Id.Should().Be(id); actual.Current.Statistics.SelectedMobTypeCategory.Should().Be("NORMAL");
        expected.SearchText = "a"; actual.SetFilters("a", "NORMAL", ""); actual.Current.Rows[0].IsExpanded.Should().BeFalse(); actual.Current.SelectedRowId.Should().BeNull();
        expected.SelectedMobTypeCategory = "missing"; actual.SetFilters("a", "missing", "");
        actual.Current.Statistics.SelectedMobTypeCategory.Should().Be("missing"); actual.Current.Rows.Should().BeEmpty();
        expected.RefreshLocalization(); actual.RefreshLocalization(); actual.Current.Statistics.SelectedMobTypeCategory.Should().Be("");
        Matches(actual.Current.Statistics, expected);
    }

    [Test]
    public async Task CachedSearchAndSortNamesDifferFromFreshRowNamesUntilLocalizationRefreshAndCardsRemainStale()
    {
        LocalizationController.GameTranslate = x => x == "@A" ? "Alpha" : x == "@B" ? "Bravo" : x;
        var catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "A", NameLocatag = "@A" }, new() { UniqueName = "B", NameLocatag = "@B" });
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics([Windows(Entry())], [], 2); actual.Update([Entry()], [], 2);
        LocalizationController.GameTranslate = x => x == "@A" ? "Zulu" : x == "@B" ? "Aardvark" : x;
        expected.SearchText = "Alpha"; actual.SetFilters("Alpha", "", "");
        actual.Current!.Rows.Should().ContainSingle().Which.Item.MobName.Should().Be("Zulu"); Matches(actual.Current.Statistics, expected);
        expected.RefreshLocalization(); actual.RefreshLocalization(); actual.Current.Rows.Should().BeEmpty();
        actual.Current.Statistics.MostKilledMob.MobName.Should().Be("Alpha"); Matches(actual.Current.Statistics, expected);
        expected.UpdateStatistics([Windows(Entry())], [], 2); actual.Update([Entry()], [], 2); Matches(actual.Current.Statistics, expected);
        actual.Current.Statistics.MostKilledMob.MobName.Should().Be("Zulu");
    }

    [Test]
    public async Task DetailGroupsLazilyFreezeTheirFirstCultureAndTranslationIndependently()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US"); SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = "en-US";
        var catalog = await Catalog(new DashboardMobDefinition() { UniqueName = "A", Fame = 1234, AttackDamage = 1234, AggroRadius = 1.25 });
        var expected = new Wpf.BindingModel.DashboardMobsBindings(); var actual = Presentation(() => catalog);
        expected.UpdateStatistics([], [], 2); actual.Update([], [], 2); var row = expected.VisibleMobs[0]; var id = actual.Current!.Rows[0].Id;
        var overview = row.OverviewStats; actual.Details(id, DashboardMobDetailGroup.Overview).Should().BeEquivalentTo(overview);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); SettingsController.CurrentSettings.CurrentCultureIetfLanguageTag = "de-DE";
        actual.Details(id, DashboardMobDetailGroup.Overview).Should().BeEquivalentTo(row.OverviewStats); // cached English group
        actual.Details(id, DashboardMobDetailGroup.Combat).Should().BeEquivalentTo(row.CombatStats); // first request German
        var combat = actual.Details(id, DashboardMobDetailGroup.Combat);
        LocalizationController.Translate = x => "custom " + x;
        actual.Details(id, DashboardMobDetailGroup.Combat).Should().BeSameAs(combat);
        actual.Details(id, DashboardMobDetailGroup.Aggro).Should().BeEquivalentTo(row.AggroStats);
        actual.RefreshLocalization(); actual.Current.Rows[0].Id.Should().NotBe(id);
        actual.Details(id, DashboardMobDetailGroup.Spawn).Should().BeNull();
    }
}
