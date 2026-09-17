using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSettingsStoreTests
{
    [Test]
    public void SaveAndLoad_RoundTripsMapResetSettingAtomically()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var store = new DashboardSettingsStore(path);

            store.Save(new DashboardSettings
            {
                CurrentCultureIetfLanguageTag = "pt-BR",
                HasCompletedFirstStartGuide = true,
                MainGameFolderPath = "/games/Albion Online",
                StartupUserDataServerLocation =
                    AlbionServerLocation.Asia,
                HasSelectedStartupUserDataServer = true,
                LinuxCaptureSetupMode =
                    LinuxCaptureSetupMode.ManualHelper,
                IsNavigationMenuOpen = false,
                IsDashboardNaviTabActive = false,
                IsItemSearchNaviTabActive = false,
                IsLoggingNaviTabActive = false,
                IsGuildTabActive = false,
                IsDungeonsNaviTabActive = false,
                IsDamageMeterNaviTabActive = false,
                IsTradeMonitoringNaviTabActive = false,
                IsTradeMonitoringActive = false,
                IsPlayerTradeMonitoringActive = false,
                IgnoreMailsWithZeroValues = true,
                DeleteTradesOlderThanSpecifiedDays = 30,
                TradeMonitoringMarketTaxRate = 6.5,
                TradeMonitoringMarketTaxSetupRate = 3.25,
                TradeMonitoringGridSplitterPosition = 167,
                IsGatheringNaviTabActive = false,
                IsCraftingNaviTabActive = false,
                IsPartyNaviTabActive = false,
                IsStorageHistoryNaviTabActive = false,
                IsMapHistoryNaviTabActive = false,
                IsPlayerInformationNaviTabActive = false,
                IsDamageMeterTrackingActive = false,
                OnlyDamageToPlayersCounts = true,
                IsDamageMeterResetByMapChangeActive = true,
                IsDamageMeterResetBeforeCombatActive = true,
                IsSnapshotAfterMapChangeActive = true,
                ShortDamageMeterToClipboard = true,
                DamageMeterGridSplitterPosition = 173,
                IsDungeonClosedSoundActive = true,
                DungeonsGridSplitterPosition = 181,
                IsGatheringActive = false,
                AutoDeleteGatheringStats =
                    GatheringAutoDelete.DeleteAfter14Days,
                IsTrackingResetByMapChangeActive = true,
                IsKillDeathStatsVisible = false,
                IsLootedChestsStatsVisible = false,
                IsReSpecStatsVisible = false,
                IsRepairCostsStatsVisible = false,
                IsActivityChartVisible = false,
                IsTrackingPartyLootOnly = true,
                IsTrackingSilver = true,
                IsTrackingFame = true,
                IsTrackingMobLoot = true,
                IsTrackingKill = true,
                MainTrackingCharacterName = "Ari",
                IsMainTrackerFilterFame = true,
                IsMainTrackerFilterSilver = true,
                IsMainTrackerFilterFaction = true,
                IsMainTrackerFilterEquipmentLoot = false,
                IsMainTrackerFilterConsumableLoot = false,
                IsMainTrackerFilterSimpleLoot = false,
                IsMainTrackerFilterUnknownLoot = false,
                IsLootFromMobShown = true,
                IsMainTrackerFilterKill = true,
                ItemWindowLocationFilters =
                [
                    new(
                        ItemWindowMarketLocation.CaerleonMarket,
                        false),
                    new(
                        ItemWindowMarketLocation.SmugglersDen,
                        true)
                ],
                ItemWindowMainQualitySelection = 5,
                ItemWindowHistoryQualitySelection = 3,
                ItemWindowRefreshRateMilliseconds = 25_000,
                IsOpenItemWindowInNewWindowChecked = false,
                AlbionDataProjectBaseUrlWest = "https://west.example/v2/",
                AlbionDataProjectBaseUrlEast = "https://east.example/v2/",
                AlbionDataProjectBaseUrlEurope = "https://eu.example/v2/"
            }).Should().BeTrue();
            var loaded = store.Load();

            loaded.CurrentCultureIetfLanguageTag.Should().Be("pt-BR");
            loaded.HasCompletedFirstStartGuide.Should().BeTrue();
            loaded.MainGameFolderPath.Should().Be("/games/Albion Online");
            loaded.StartupUserDataServerLocation.Should()
                .Be(AlbionServerLocation.Asia);
            loaded.HasSelectedStartupUserDataServer.Should().BeTrue();
            loaded.LinuxCaptureSetupMode.Should().Be(
                LinuxCaptureSetupMode.ManualHelper);
            loaded.IsNavigationMenuOpen.Should().BeFalse();
            loaded.IsDashboardNaviTabActive.Should().BeFalse();
            loaded.IsItemSearchNaviTabActive.Should().BeFalse();
            loaded.IsLoggingNaviTabActive.Should().BeFalse();
            loaded.IsGuildTabActive.Should().BeFalse();
            loaded.IsDungeonsNaviTabActive.Should().BeFalse();
            loaded.IsDamageMeterNaviTabActive.Should().BeFalse();
            loaded.IsTradeMonitoringNaviTabActive.Should().BeFalse();
            loaded.IsTradeMonitoringActive.Should().BeFalse();
            loaded.IsPlayerTradeMonitoringActive.Should().BeFalse();
            loaded.IgnoreMailsWithZeroValues.Should().BeTrue();
            loaded.DeleteTradesOlderThanSpecifiedDays.Should().Be(30);
            loaded.TradeMonitoringMarketTaxRate.Should().Be(6.5);
            loaded.TradeMonitoringMarketTaxSetupRate.Should().Be(3.25);
            loaded.TradeMonitoringGridSplitterPosition.Should().Be(167);
            loaded.IsGatheringNaviTabActive.Should().BeFalse();
            loaded.IsCraftingNaviTabActive.Should().BeFalse();
            loaded.IsPartyNaviTabActive.Should().BeFalse();
            loaded.IsStorageHistoryNaviTabActive.Should().BeFalse();
            loaded.IsMapHistoryNaviTabActive.Should().BeFalse();
            loaded.IsPlayerInformationNaviTabActive.Should().BeFalse();
            loaded.IsDamageMeterTrackingActive.Should().BeFalse();
            loaded.OnlyDamageToPlayersCounts.Should().BeTrue();
            loaded.IsDamageMeterResetByMapChangeActive.Should().BeTrue();
            loaded.IsDamageMeterResetBeforeCombatActive.Should().BeTrue();
            loaded.IsSnapshotAfterMapChangeActive.Should().BeTrue();
            loaded.ShortDamageMeterToClipboard.Should().BeTrue();
            loaded.DamageMeterGridSplitterPosition.Should().Be(173);
            loaded.IsDungeonClosedSoundActive.Should().BeTrue();
            loaded.DungeonsGridSplitterPosition.Should().Be(181);
            loaded.IsGatheringActive.Should().BeFalse();
            loaded.AutoDeleteGatheringStats.Should().Be(
                GatheringAutoDelete.DeleteAfter14Days);
            loaded.IsTrackingResetByMapChangeActive.Should().BeTrue();
            loaded.IsKillDeathStatsVisible.Should().BeFalse();
            loaded.IsLootedChestsStatsVisible.Should().BeFalse();
            loaded.IsReSpecStatsVisible.Should().BeFalse();
            loaded.IsRepairCostsStatsVisible.Should().BeFalse();
            loaded.IsActivityChartVisible.Should().BeFalse();
            loaded.IsTrackingPartyLootOnly.Should().BeTrue();
            loaded.IsTrackingSilver.Should().BeTrue();
            loaded.IsTrackingFame.Should().BeTrue();
            loaded.IsTrackingMobLoot.Should().BeTrue();
            loaded.IsTrackingKill.Should().BeTrue();
            loaded.MainTrackingCharacterName.Should().Be("Ari");
            loaded.IsMainTrackerFilterFame.Should().BeTrue();
            loaded.IsMainTrackerFilterSilver.Should().BeTrue();
            loaded.IsMainTrackerFilterFaction.Should().BeTrue();
            loaded.IsMainTrackerFilterEquipmentLoot.Should().BeFalse();
            loaded.IsMainTrackerFilterConsumableLoot.Should().BeFalse();
            loaded.IsMainTrackerFilterSimpleLoot.Should().BeFalse();
            loaded.IsMainTrackerFilterUnknownLoot.Should().BeFalse();
            loaded.IsLootFromMobShown.Should().BeTrue();
            loaded.IsMainTrackerFilterKill.Should().BeTrue();
            loaded.ItemWindowLocationFilters.Should().Equal(
                new ItemWindowLocationFilterState(
                    ItemWindowMarketLocation.CaerleonMarket,
                    false),
                new ItemWindowLocationFilterState(
                    ItemWindowMarketLocation.SmugglersDen,
                    true));
            loaded.ItemWindowMainQualitySelection.Should().Be(5);
            loaded.ItemWindowHistoryQualitySelection.Should().Be(3);
            loaded.ItemWindowRefreshRateMilliseconds.Should().Be(25_000);
            loaded.IsOpenItemWindowInNewWindowChecked.Should().BeFalse();
            loaded.AlbionDataProjectBaseUrlWest.Should().Be(
                "https://west.example/v2/");
            loaded.AlbionDataProjectBaseUrlEast.Should().Be(
                "https://east.example/v2/");
            loaded.AlbionDataProjectBaseUrlEurope.Should().Be(
                "https://eu.example/v2/");
            File.ReadAllText(path).Should()
                .Contain("\"AutoDeleteGatheringStats\": 3");
            Directory.GetFiles(directory, "*.tmp").Should().BeEmpty();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Load_WithMalformedFile_ReturnsSafeDefaults()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, "{not-json");
            var store = new DashboardSettingsStore(path);

            var loaded = store.Load();

            loaded.CurrentCultureIetfLanguageTag.Should().Be("en-US");
            loaded.HasCompletedFirstStartGuide.Should().BeFalse();
            loaded.MainGameFolderPath.Should().BeEmpty();
            loaded.StartupUserDataServerLocation.Should()
                .Be(AlbionServerLocation.Europe);
            loaded.HasSelectedStartupUserDataServer.Should().BeFalse();
            loaded.LinuxCaptureSetupMode.Should().Be(
                LinuxCaptureSetupMode.ManagedService);
            loaded.IsNavigationMenuOpen.Should().BeTrue();
            loaded.IsDashboardNaviTabActive.Should().BeTrue();
            loaded.IsItemSearchNaviTabActive.Should().BeTrue();
            loaded.IsLoggingNaviTabActive.Should().BeTrue();
            loaded.IsGuildTabActive.Should().BeTrue();
            loaded.IsDungeonsNaviTabActive.Should().BeTrue();
            loaded.IsDamageMeterNaviTabActive.Should().BeTrue();
            loaded.IsTradeMonitoringNaviTabActive.Should().BeTrue();
            loaded.IsTradeMonitoringActive.Should().BeTrue();
            loaded.IsPlayerTradeMonitoringActive.Should().BeTrue();
            loaded.IgnoreMailsWithZeroValues.Should().BeFalse();
            loaded.DeleteTradesOlderThanSpecifiedDays.Should().Be(0);
            loaded.TradeMonitoringMarketTaxRate.Should().Be(4);
            loaded.TradeMonitoringMarketTaxSetupRate.Should().Be(2.5);
            loaded.TradeMonitoringGridSplitterPosition.Should().Be(125);
            loaded.IsGatheringNaviTabActive.Should().BeTrue();
            loaded.IsCraftingNaviTabActive.Should().BeTrue();
            loaded.IsPartyNaviTabActive.Should().BeTrue();
            loaded.IsStorageHistoryNaviTabActive.Should().BeTrue();
            loaded.IsMapHistoryNaviTabActive.Should().BeTrue();
            loaded.IsPlayerInformationNaviTabActive.Should().BeTrue();
            loaded.IsDamageMeterTrackingActive.Should().BeTrue();
            loaded.OnlyDamageToPlayersCounts.Should().BeFalse();
            loaded.IsDamageMeterResetByMapChangeActive.Should().BeFalse();
            loaded.IsDamageMeterResetBeforeCombatActive.Should().BeFalse();
            loaded.IsSnapshotAfterMapChangeActive.Should().BeFalse();
            loaded.ShortDamageMeterToClipboard.Should().BeFalse();
            loaded.DamageMeterGridSplitterPosition.Should().Be(125);
            loaded.IsDungeonClosedSoundActive.Should().BeFalse();
            loaded.DungeonsGridSplitterPosition.Should().Be(125);
            loaded.IsGatheringActive.Should().BeTrue();
            loaded.AutoDeleteGatheringStats.Should().Be(
                GatheringAutoDelete.NeverDelete);
            loaded.IsTrackingResetByMapChangeActive.Should().BeFalse();
            loaded.IsKillDeathStatsVisible.Should().BeTrue();
            loaded.IsLootedChestsStatsVisible.Should().BeTrue();
            loaded.IsReSpecStatsVisible.Should().BeTrue();
            loaded.IsRepairCostsStatsVisible.Should().BeTrue();
            loaded.IsActivityChartVisible.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Load_WithLegacyOpenWorldNavigationSetting_IgnoresRetiredKeyAndPreservesOtherSettings()
    {
        var directory = CreateTestDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(
                path,
                """
                {
                  "CurrentCultureIetfLanguageTag": "de-DE",
                  "HasCompletedFirstStartGuide": true,
                  "IsTradeMonitoringNaviTabActive": false,
                  "IsOpenWorldNaviTabActive": false,
                  "IsGatheringNaviTabActive": false
                }
                """);
            var store = new DashboardSettingsStore(path);

            var loaded = store.Load();

            loaded.CurrentCultureIetfLanguageTag.Should().Be("de-DE");
            loaded.HasCompletedFirstStartGuide.Should().BeTrue();
            loaded.IsTradeMonitoringNaviTabActive.Should().BeFalse();
            loaded.IsGatheringNaviTabActive.Should().BeFalse();
            loaded.IsDashboardNaviTabActive.Should().BeTrue();

            store.Save(loaded).Should().BeTrue();
            File.ReadAllText(path).Should()
                .NotContain("IsOpenWorldNaviTabActive");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
