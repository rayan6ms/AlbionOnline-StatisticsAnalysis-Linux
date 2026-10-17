using Avalonia.Controls;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class DungeonPanelViewModelTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void CompletedFixture_ProjectsTheWindowsUpperStatisticsContract()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "completed");

            panel.IsFixture.Should().BeTrue();
            panel.SelectedTime.Value.Should().Be(
                DungeonStatisticsTimeRange.Total);
            panel.SelectedMode.Value.Should().Be(DungeonSessionMode.Unknown);
            panel.StatisticsTitle.Should().Be("Total Overview");
            panel.EnteredText.Should().Be("3");
            panel.Metrics.Should().HaveCount(6);
            panel.Metrics[0].Total.Should().Be("271.5K");
            panel.Metrics[0].PerHour.Should().EndWith(
                $"/{panel.Translations.HourAbbreviation}");
            panel.MostValuableLootName.Should().Be("T6_MAIN_SWORD_FIXTURE");
            panel.TierFilters.Should().HaveCount(9);
            panel.LevelFilters.Should().HaveCount(6);
            panel.RandomDungeonRuns.Should().HaveCount(3);
            panel.IsTimerVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("active", "00:01:14", false)]
    [TestCase("timer-running", "00:00:42", false)]
    [TestCase("timer-safe", "00:00:00", true)]
    public void TimerFixtures_AreDeterministic(
        string fixture,
        string timerText,
        bool isSafe)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);

            panel.IsTimerVisible.Should().BeTrue();
            panel.TimerText.Should().Be(timerText);
            panel.IsTimerSafe.Should().Be(isSafe);
            panel.IsTimerRunning.Should().Be(!isSafe);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void FilteredFixture_UsesRealProjectionWithoutInventedValues()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "filtered");

            panel.SelectedTime.Value.Should().Be(
                DungeonStatisticsTimeRange.Today);
            panel.SelectedMode.Value.Should().Be(
                DungeonSessionMode.HellGate);
            panel.EnteredText.Should().Be("0");
            panel.Metrics.Select(metric => metric.Total)
                .Should().OnlyContain(value => value == "0");
            panel.ShowFightCounts.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("malformed-history", "malformed")]
    [TestCase("persistence-error", "could not be saved")]
    public void ErrorFixtures_ExposeHonestFailureState(
        string fixture,
        string expectedText)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);

            panel.HasError.Should().BeTrue();
            panel.StatusMessage.Should().ContainEquivalentOf(expectedText);
            panel.EnteredText.Should().Be("0");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PresentationSettings_CommitThroughTheFeatureAdapter()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            DungeonPresentationSettings? saved = null;
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(
                    Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 125),
                Now,
                settings =>
                {
                    saved = settings;
                    return true;
                });
            var panel = new DungeonPanelViewModel(
                adapter,
                LoadTranslations(),
                "empty",
                Now);

            panel.ToggleSoundCommand.Execute(null);
            panel.SplitterGridLength.Should().Be(
                new GridLength(125));
            panel.SplitterGridLength = new GridLength(180);

            panel.IsSoundActive.Should().BeTrue();
            panel.SplitterPosition.Should().Be(180);
            panel.SplitterGridLength.Should().Be(
                new GridLength(180));
            saved.Should().Be(new DungeonPresentationSettings(true, 180));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("random-collapsed", false, false)]
    [TestCase("random-expanded", true, false)]
    [TestCase("random-selected", false, true)]
    [TestCase("random-populated-loot", true, false)]
    public void RandomDungeonFixtures_PinLootAndSelectionStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.RandomDungeonRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            panel.CanDeleteSelected.Should().Be(isSelected);
            row.MapName.Should().Be("Mardale");
            row.TierLevel.Should().Be("T6.4");
            row.TotalValue.Should().Be("62,100");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Name.Should().Be("Fixture Sword");
            row.MostValuableLoot.Value.Should().Be("24,900");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void EmptyLootFixture_LeavesDrawerCollapsedAndToggleIsANoOp()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "random-empty-loot");
            var row = panel.RandomDungeonRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("34,800");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PopulatedLootToggle_SurvivesAProjectionRefresh()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "random-collapsed");
            var row = panel.RandomDungeonRuns.Single();

            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeTrue();

            panel.Refresh();
            panel.RandomDungeonRuns.Single().IsLootVisible.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PoiFixture_ProjectsEveryRandomDungeonNestedState()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "random-poi");
            var row = panel.RandomDungeonRuns.Should().ContainSingle().Subject;

            row.PointsOfInterest.Should().HaveCount(6);
            row.PointsOfInterest.Should().Contain(point =>
                point.ImageUri != null
                && point.ImageUri.EndsWith("chest_locked.png")
                && point.IsLockedChest);
            row.PointsOfInterest.Should().Contain(point =>
                point.BossImageUri != null
                && point.BossImageUri.EndsWith("boss.png")
                && point.BookImageUri != null
                && point.BookImageUri.EndsWith("book.png")
                && point.IsRareChest
                && point.IsBossChest
                && point.IsBookChest);
            row.PointsOfInterest.Should().Contain(point =>
                point.ImageUri != null
                && point.ImageUri.EndsWith("shrine_combat_buff.png")
                && point.IsCombatShrine);
            row.ShowKill.Should().BeTrue();
            row.KillIconUri.Should().EndWith("skull_green.png");
            row.DiedName.Should().Be("Fixture Invader");
            row.KilledBy.Should().Be("Fixture Player");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void FixtureSelection_UpdatesTheRealProjectionBoundary()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "random-collapsed");
            var row = panel.RandomDungeonRuns.Single();

            row.IsSelected = true;

            panel.CanDeleteSelected.Should().BeTrue();
            panel.RandomDungeonRuns.Single().IsSelected.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("hellgate-collapsed", false, false)]
    [TestCase("hellgate-expanded", true, false)]
    [TestCase("hellgate-selected", false, true)]
    [TestCase("hellgate-populated-loot", true, false)]
    public void HellGateFixtures_PinTheWindowsHistoryRowStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.HellGateRuns.Should().ContainSingle().Subject;

            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.RandomDungeonRuns.Should().BeEmpty();
            row.IsHellGate.Should().BeTrue();
            row.ShowFloorCount.Should().BeFalse();
            row.DisplayTierLevel.Should().Be("T7");
            row.HistoryClusterIconUri.Should().EndWith("map_white_icon.png");
            row.HistoryLocationName.Should().Be(panel.Translations.Hellgate);
            row.SecondaryMetricsWidth.Should().Be(1580);
            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            row.TotalValue.Should().Be("56,100");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Value.Should().Be("25,200");
            panel.CanDeleteSelected.Should().Be(isSelected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void HellGateEmptyLoot_LeavesTheWindowsDrawerCollapsed()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "hellgate-empty-loot");
            var row = panel.HellGateRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("28,500");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(
        "hellgate-fight-win",
        "skull_green.png",
        "Fixture Invader",
        "Fixture Player")]
    [TestCase(
        "hellgate-fight-loss",
        "skull_red.png",
        "Fixture Player",
        "Fixture Invader")]
    public void HellGateFightFixtures_ProjectWinAndLossExactly(
        string fixture,
        string icon,
        string diedName,
        string killedBy)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.HellGateRuns.Should().ContainSingle().Subject;

            row.ShowKill.Should().BeTrue();
            row.KillIconUri.Should().EndWith(icon);
            row.DiedName.Should().Be(diedName);
            row.KilledBy.Should().Be(killedBy);
            row.ShowKilledBy.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("corrupted-collapsed", false, false)]
    [TestCase("corrupted-expanded", true, false)]
    [TestCase("corrupted-selected", false, true)]
    [TestCase("corrupted-populated-loot", true, false)]
    public void CorruptedFixtures_PinTheWindowsHistoryRowStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.CorruptedRuns.Should().ContainSingle().Subject;

            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.RandomDungeonRuns.Should().BeEmpty();
            panel.HellGateRuns.Should().BeEmpty();
            row.IsCorrupted.Should().BeTrue();
            row.IsTierOnly.Should().BeTrue();
            row.ShowFloorCount.Should().BeFalse();
            row.FactionBannerUri.Should().EndWith("corrupted_banner.png");
            row.FactionBannerOpacity.Should().Be(0.25);
            row.ModeToolTip.Should().Be(panel.Translations.Corrupted);
            row.DisplayTierLevel.Should().Be("T8");
            row.HistoryClusterIconUri.Should().EndWith("map_white_icon.png");
            row.HistoryLocationName.Should().Be(panel.Translations.Corrupted);
            row.SecondaryMetricsWidth.Should().Be(180);
            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            row.TotalValue.Should().Be("70,450");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Value.Should().Be("25,300");
            panel.CanDeleteSelected.Should().Be(isSelected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void CorruptedEmptyLoot_LeavesTheWindowsDrawerCollapsed()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "corrupted-empty-loot");
            var row = panel.CorruptedRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("42,750");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(
        "corrupted-fight-win",
        "skull_green.png",
        "Fixture Invader",
        "Fixture Player")]
    [TestCase(
        "corrupted-fight-loss",
        "skull_red.png",
        "Fixture Player",
        "Fixture Invader")]
    public void CorruptedFightFixtures_ProjectTheSharedKillRowExactly(
        string fixture,
        string icon,
        string diedName,
        string killedBy)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.CorruptedRuns.Should().ContainSingle().Subject;

            row.ShowKill.Should().BeTrue();
            row.KillIconUri.Should().EndWith(icon);
            row.DiedName.Should().Be(diedName);
            row.KilledBy.Should().Be(killedBy);
            row.ShowKilledBy.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("expedition-collapsed", false, false)]
    [TestCase("expedition-expanded", true, false)]
    [TestCase("expedition-selected", false, true)]
    [TestCase("expedition-populated-loot", true, false)]
    public void ExpeditionFixtures_PinTheWindowsHistoryRowStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.ExpeditionRuns.Should().ContainSingle().Subject;

            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.RandomDungeonRuns.Should().BeEmpty();
            panel.HellGateRuns.Should().BeEmpty();
            panel.CorruptedRuns.Should().BeEmpty();
            row.IsExpedition.Should().BeTrue();
            row.IsTierOnly.Should().BeTrue();
            row.ShowFloorCount.Should().BeFalse();
            row.HasLevelImage.Should().BeFalse();
            row.FactionBannerUri.Should().EndWith("faction_unknown_banner.png");
            row.FactionBannerOpacity.Should().Be(0.25);
            row.ModeToolTip.Should().Be(panel.Translations.Expedition);
            row.DisplayTierLevel.Should().Be("T8");
            row.HistoryClusterIconUri.Should().EndWith("map_white_icon.png");
            row.HistoryLocationName.Should().Be("The Eternal Battle");
            row.SecondaryMetricsWidth.Should().Be(180);
            row.ShowMightFavor.Should().BeFalse();
            row.ShowKill.Should().BeFalse();
            row.PointsOfInterest.Should().BeEmpty();
            row.CheckPoints.Select(checkPoint => checkPoint.ObjectId)
                .Should().Equal(901, 902, 903);
            row.CheckPoints.Select(checkPoint => checkPoint.Status)
                .Should().Equal(
                    DungeonSessionCheckPointStatus.Unknown,
                    DungeonSessionCheckPointStatus.Active,
                    DungeonSessionCheckPointStatus.Done);
            row.CheckPoints.Select(checkPoint => checkPoint.Opacity)
                .Should().Equal(0.25, 1.0, 0.75);
            row.CheckPoints.Should().OnlyContain(checkPoint =>
                checkPoint.ToolTip == panel.Translations.CheckPoint);
            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            row.TotalValue.Should().Be("59,050");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Value.Should().Be("25,400");
            panel.CanDeleteSelected.Should().Be(isSelected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExpeditionEmptyLoot_LeavesTheWindowsDrawerCollapsed()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "expedition-empty-loot");
            var row = panel.ExpeditionRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("31,250");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExpeditionCheckpointFixture_PreservesProtocolOrderAndStates()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "expedition-checkpoints");
            var checkPoints = panel.ExpeditionRuns.Single().CheckPoints;

            checkPoints.Select(checkPoint => checkPoint.ObjectId)
                .Should().Equal(901, 902, 903);
            checkPoints.Select(checkPoint => checkPoint.Status)
                .Should().Equal(
                    DungeonSessionCheckPointStatus.Unknown,
                    DungeonSessionCheckPointStatus.Active,
                    DungeonSessionCheckPointStatus.Done);
            checkPoints.Select(checkPoint => checkPoint.Opacity)
                .Should().Equal(0.25, 1.0, 0.75);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExpeditionNoCheckpointsFixture_RendersAnEmptyCheckpointStrip()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "expedition-no-checkpoints");

            panel.ExpeditionRuns.Single().CheckPoints.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("mists-collapsed", false, false)]
    [TestCase("mists-expanded", true, false)]
    [TestCase("mists-selected", false, true)]
    [TestCase("mists-populated-loot", true, false)]
    public void MistsFixtures_PinTheWindowsHistoryRowStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.MistsRuns.Should().ContainSingle().Subject;

            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.RandomDungeonRuns.Should().BeEmpty();
            panel.HellGateRuns.Should().BeEmpty();
            panel.CorruptedRuns.Should().BeEmpty();
            panel.ExpeditionRuns.Should().BeEmpty();
            row.IsMists.Should().BeTrue();
            row.IsTierOnly.Should().BeTrue();
            row.ShowFloorCount.Should().BeFalse();
            row.HasLevelImage.Should().BeFalse();
            row.HasMistsRarityImage.Should().BeTrue();
            row.IsMistsEpicRarity.Should().BeTrue();
            row.FactionBannerUri.Should().EndWith("mists_banner.png");
            row.FactionBannerOpacity.Should().Be(0.25);
            row.ModeToolTip.Should().Be(panel.Translations.Mists);
            row.DisplayTierLevel.Should().Be("T7");
            row.HistoryClusterIconUri.Should().EndWith("map_black_icon.png");
            row.HistoryLocationName.Should().Be("The Willows");
            row.SecondaryMetricsWidth.Should().Be(180);
            row.ShowMightFavor.Should().BeTrue();
            row.Might.Should().Be("4.2K");
            row.Favor.Should().Be("1.8K");
            row.ShowBrecilienStanding.Should().BeTrue();
            row.BrecilienStanding.Should().Be("7.65K");
            row.BrecilienStandingPerHour.Should().Be(
                $"15.3K/{panel.Translations.HourAbbreviation}");
            row.ShowKill.Should().BeFalse();
            row.HistoryPointsOfInterest.Should().BeEmpty();
            row.CheckPoints.Should().BeEmpty();
            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            row.TotalValue.Should().Be("76,800");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Value.Should().Be("25,500");
            panel.CanDeleteSelected.Should().Be(isSelected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MistsEmptyLoot_LeavesTheWindowsDrawerCollapsed()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "mists-empty-loot");
            var row = panel.MistsRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("48,900");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(
        "mists-fight-win",
        "skull_green.png",
        "Fixture Invader",
        "Fixture Player")]
    [TestCase(
        "mists-fight-loss",
        "skull_red.png",
        "Fixture Player",
        "Fixture Invader")]
    public void MistsFightFixtures_ProjectWinAndLossExactly(
        string fixture,
        string icon,
        string diedName,
        string killedBy)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.MistsRuns.Should().ContainSingle().Subject;

            row.ShowKill.Should().BeTrue();
            row.KillIconUri.Should().EndWith(icon);
            row.DiedName.Should().Be(diedName);
            row.KilledBy.Should().Be(killedBy);
            row.ShowKilledBy.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MistsNoStanding_HidesOnlyTheIndependentStandingRow()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "mists-no-standing");
            var row = panel.MistsRuns.Should().ContainSingle().Subject;

            row.ShowMightFavor.Should().BeTrue();
            row.ShowBrecilienStanding.Should().BeFalse();
            row.BrecilienStanding.Should().Be("0");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MistsRarities_MapEveryWindowsShinyIncludingUnknown()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "mists-rarities");
            var rows = panel.MistsRuns;

            rows.Should().HaveCount(6);
            rows.Select(row => row.Run.MistsRarity).Should().Equal(
                DungeonSessionMistsRarity.Unknown,
                DungeonSessionMistsRarity.Common,
                DungeonSessionMistsRarity.Uncommon,
                DungeonSessionMistsRarity.Rare,
                DungeonSessionMistsRarity.Epic,
                DungeonSessionMistsRarity.Legendary);
            rows.Should().OnlyContain(row =>
                row.HasMistsRarityImage && row.DisplayTierLevel == "T7");
            rows.Count(row => row.IsMistsCommonRarity).Should().Be(2);
            rows.Count(row => row.IsMistsUncommonRarity).Should().Be(1);
            rows.Count(row => row.IsMistsRareRarity).Should().Be(1);
            rows.Count(row => row.IsMistsEpicRarity).Should().Be(1);
            rows.Count(row => row.IsMistsLegendaryRarity).Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("mists-dungeon-collapsed", false, false)]
    [TestCase("mists-dungeon-expanded", true, false)]
    [TestCase("mists-dungeon-selected", false, true)]
    [TestCase("mists-dungeon-populated-loot", true, false)]
    public void MistsDungeonFixtures_PinTheWindowsHistoryRowStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.MistsDungeonRuns.Should().ContainSingle().Subject;

            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.RandomDungeonRuns.Should().BeEmpty();
            panel.HellGateRuns.Should().BeEmpty();
            panel.CorruptedRuns.Should().BeEmpty();
            panel.ExpeditionRuns.Should().BeEmpty();
            panel.MistsRuns.Should().BeEmpty();
            row.IsMistsDungeon.Should().BeTrue();
            row.IsMists.Should().BeFalse();
            row.IsTierOnly.Should().BeTrue();
            row.ShowFloorCount.Should().BeFalse();
            row.HasLevelImage.Should().BeFalse();
            row.HasMistsDungeonImage.Should().BeTrue();
            row.HasMistsRarityImage.Should().BeFalse();
            row.FactionBannerUri.Should().EndWith(
                "mists_dungeon_banner.png");
            row.FactionBannerOpacity.Should().Be(0.25);
            row.ModeToolTip.Should().Be(panel.Translations.MistsDungeon);
            row.DisplayTierLevel.Should().Be("T8");
            row.HistoryClusterIconUri.Should().EndWith("map_black_icon.png");
            row.HistoryLocationName.Should().Be("Knightfall Abbey");
            row.SecondaryMetricsWidth.Should().Be(180);
            row.ShowMightFavor.Should().BeTrue();
            row.Might.Should().Be("3.9K");
            row.Favor.Should().Be("1.65K");
            row.ShowBrecilienStanding.Should().BeFalse();
            row.ShowKill.Should().BeFalse();
            row.HistoryPointsOfInterest.Should().BeEmpty();
            row.CheckPoints.Should().BeEmpty();
            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            row.TotalValue.Should().Be("72,300");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Value.Should().Be("25,600");
            panel.CanDeleteSelected.Should().Be(isSelected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MistsDungeonEmptyLoot_LeavesTheWindowsDrawerCollapsed()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "mists-dungeon-empty-loot");
            var row = panel.MistsDungeonRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("44,300");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(
        "mists-dungeon-fight-win",
        "skull_green.png",
        "Fixture Invader",
        "Fixture Player")]
    [TestCase(
        "mists-dungeon-fight-loss",
        "skull_red.png",
        "Fixture Player",
        "Fixture Invader")]
    public void MistsDungeonFightFixtures_ProjectWinAndLossExactly(
        string fixture,
        string icon,
        string diedName,
        string killedBy)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.MistsDungeonRuns.Should().ContainSingle().Subject;

            row.ShowKill.Should().BeTrue();
            row.KillIconUri.Should().EndWith(icon);
            row.DiedName.Should().Be(diedName);
            row.KilledBy.Should().Be(killedBy);
            row.ShowKilledBy.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MistsDungeonUnknownTier_PreservesCurrentUpstreamEntranceState()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "mists-dungeon-unknown-tier");
            var row = panel.MistsDungeonRuns.Should().ContainSingle().Subject;

            row.Run.Tier.Should().Be(-1);
            row.DisplayTierLevel.Should().Be("T?");
            row.HasMistsDungeonImage.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MistsDungeonNoMightFavor_CollapsesOnlyTheSecondaryValues()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(
                directory,
                "mists-dungeon-no-might-favor");
            var row = panel.MistsDungeonRuns.Should().ContainSingle().Subject;

            row.ShowMightFavor.Should().BeFalse();
            row.Might.Should().Be("0");
            row.Favor.Should().Be("0");
            row.TotalValue.Should().Be("72,300");
            row.ShowMostValuableLoot.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("abyssal-collapsed", false, false)]
    [TestCase("abyssal-expanded", true, false)]
    [TestCase("abyssal-selected", false, true)]
    [TestCase("abyssal-populated-loot", true, false)]
    public void AbyssalFixtures_PinTheWindowsHistoryRowStates(
        string fixture,
        bool isLootVisible,
        bool isSelected)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.AbyssalDepthsRuns.Should().ContainSingle().Subject;

            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.RandomDungeonRuns.Should().BeEmpty();
            panel.HellGateRuns.Should().BeEmpty();
            panel.CorruptedRuns.Should().BeEmpty();
            panel.ExpeditionRuns.Should().BeEmpty();
            panel.MistsRuns.Should().BeEmpty();
            panel.MistsDungeonRuns.Should().BeEmpty();
            row.IsAbyssalDepths.Should().BeTrue();
            row.IsTierOnly.Should().BeFalse();
            row.ShowTierLevel.Should().BeFalse();
            row.ShowFloorCount.Should().BeTrue();
            row.NumberOfFloors.Should().Be(1);
            row.HasLevelImage.Should().BeFalse();
            row.HasMistsDungeonImage.Should().BeFalse();
            row.HasMistsRarityImage.Should().BeFalse();
            row.HasAbyssalDepthsImage.Should().BeTrue();
            row.FactionBannerUri.Should().EndWith(
                "abyssal_depths_banner.png");
            row.FactionBannerOpacity.Should().Be(0.25);
            row.ModeToolTip.Should().Be(panel.Translations.AbyssalDepths);
            row.HistoryClusterIconUri.Should().EndWith("map_black_icon.png");
            row.HistoryLocationName.Should().Be("Abyssal Depths");
            row.SecondaryMetricsWidth.Should().Be(180);
            row.ShowMightFavor.Should().BeTrue();
            row.Might.Should().Be("5.2K");
            row.Favor.Should().Be("2.1K");
            row.ShowBrecilienStanding.Should().BeFalse();
            row.ShowKill.Should().BeFalse();
            row.HistoryPointsOfInterest.Should().BeEmpty();
            row.CheckPoints.Should().BeEmpty();
            row.HasLoot.Should().BeTrue();
            row.Loot.Should().HaveCount(2);
            row.IsLootVisible.Should().Be(isLootVisible);
            row.IsSelected.Should().Be(isSelected);
            row.TotalValue.Should().Be("84,500");
            row.MostValuableLoot.Should().NotBeNull();
            row.MostValuableLoot!.Value.Should().Be("25,700");
            panel.CanDeleteSelected.Should().Be(isSelected);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void AbyssalEmptyLoot_LeavesTheWindowsDrawerCollapsed()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "abyssal-empty-loot");
            var row = panel.AbyssalDepthsRuns.Should().ContainSingle().Subject;

            row.HasLoot.Should().BeFalse();
            row.ShowMostValuableLoot.Should().BeFalse();
            row.TotalValue.Should().Be("56,400");
            row.ToggleLootCommand.Execute(null);
            row.IsLootVisible.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(
        "abyssal-fight-win",
        "skull_green.png",
        "Fixture Invader",
        "Fixture Player")]
    [TestCase(
        "abyssal-fight-loss",
        "skull_red.png",
        "Fixture Player",
        "Fixture Invader")]
    public void AbyssalFightFixtures_ProjectWinAndLossExactly(
        string fixture,
        string icon,
        string diedName,
        string killedBy)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, fixture);
            var row = panel.AbyssalDepthsRuns.Should().ContainSingle().Subject;

            row.ShowKill.Should().BeTrue();
            row.KillIconUri.Should().EndWith(icon);
            row.DiedName.Should().Be(diedName);
            row.KilledBy.Should().Be(killedBy);
            row.ShowKilledBy.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void AbyssalNoMightFavor_CollapsesOnlyTheSecondaryValues()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "abyssal-no-might-favor");
            var row = panel.AbyssalDepthsRuns.Should().ContainSingle().Subject;

            row.ShowMightFavor.Should().BeFalse();
            row.Might.Should().Be("0");
            row.Favor.Should().Be("0");
            row.TotalValue.Should().Be("84,500");
            row.ShowMostValuableLoot.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void AbyssalPoiData_RemainsHiddenByTheExactWindowsTemplate()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "abyssal-poi-hidden");
            var row = panel.AbyssalDepthsRuns.Should().ContainSingle().Subject;

            row.PointsOfInterest.Should().HaveCount(6);
            row.HistoryPointsOfInterest.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static DungeonPanelViewModel CreatePanel(
        string directory,
        string fixture)
    {
        var adapter = new DungeonFeatureAdapter(
            new DungeonHistoryStore(
                Path.Combine(directory, "DungeonRuns.json")),
            new DungeonPresentationSettings(false, 125),
            Now,
            _ => true);
        return new DungeonPanelViewModel(
            adapter,
            LoadTranslations(),
            fixture,
            Now,
            mapIndex => mapIndex switch
            {
                "1001" => "Mardale",
                "4001" => "The Eternal Battle",
                "5001" => "The Willows",
                "6001" => "Knightfall Abbey",
                "7001" => "Abyssal Depths",
                _ => mapIndex
            },
            uniqueName => uniqueName == "T6_MAIN_SWORD_FIXTURE"
                ? new ItemCatalogEntry(
                    9_101,
                    uniqueName,
                    new Dictionary<string, string>
                    {
                        ["en-US"] = "Fixture Sword"
                    },
                    6,
                    0,
                    uniqueName,
                    string.Empty,
                    string.Empty)
                : null);
    }

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..",
                "..",
                "..",
                "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, "en-US");
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"asa-dungeon-panel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
