using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class LinuxSettingsViewModelTests
{
    [Test]
    public void BuildSettings_AppliesCompleteStartupConfiguration()
    {
        var baseline = new DashboardSettings
        {
            HasCompletedFirstStartGuide = true,
            IsNavigationMenuOpen = false,
            IsGatheringActive = false,
            IsTrackingResetByMapChangeActive = true
        };
        var navigation = Enum
            .GetValues<FirstStartGuideNavigationTab>()
            .ToDictionary(
                tab => tab,
                tab => (int) tab % 2 == 0);

        var result = LinuxSettingsViewModel.BuildSettings(
            baseline,
            "pt-BR",
            " /games/Albion Online/game_x64 ",
            AlbionServerLocation.Asia,
            LinuxCaptureSetupMode.ManualHelper,
            navigation);

        result.CurrentCultureIetfLanguageTag.Should().Be("pt-BR");
        result.MainGameFolderPath.Should()
            .Be("/games/Albion Online/game_x64");
        result.StartupUserDataServerLocation.Should()
            .Be(AlbionServerLocation.Asia);
        result.HasSelectedStartupUserDataServer.Should().BeTrue();
        result.LinuxCaptureSetupMode.Should()
            .Be(LinuxCaptureSetupMode.ManualHelper);
        result.IsDashboardNaviTabActive.Should().BeTrue();
        result.IsItemSearchNaviTabActive.Should().BeFalse();
        result.IsLoggingNaviTabActive.Should().BeTrue();
        result.IsGuildTabActive.Should().BeFalse();
        result.IsDungeonsNaviTabActive.Should().BeTrue();
        result.IsDamageMeterNaviTabActive.Should().BeFalse();
        result.IsTradeMonitoringNaviTabActive.Should().BeTrue();
        result.IsGatheringNaviTabActive.Should().BeFalse();
        result.IsCraftingNaviTabActive.Should().BeTrue();
        result.IsPartyNaviTabActive.Should().BeFalse();
        result.IsStorageHistoryNaviTabActive.Should().BeTrue();
        result.IsMapHistoryNaviTabActive.Should().BeFalse();
        result.IsPlayerInformationNaviTabActive.Should().BeTrue();
        result.HasCompletedFirstStartGuide.Should().BeTrue();
        result.IsNavigationMenuOpen.Should().BeFalse();
        result.IsGatheringActive.Should().BeFalse();
        result.IsTrackingResetByMapChangeActive.Should().BeTrue();
    }

    [Test]
    public void BuildSettings_WithUnknownServer_IsRejected()
    {
        var action = () => LinuxSettingsViewModel.BuildSettings(
            new DashboardSettings(),
            "en-US",
            "/games/albion",
            AlbionServerLocation.Unknown,
            LinuxCaptureSetupMode.ManagedService,
            AllNavigationSelected());

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void BuildSettings_WithUnknownCaptureMode_UsesManagedService()
    {
        var result = LinuxSettingsViewModel.BuildSettings(
            new DashboardSettings(),
            "en-US",
            "/games/albion",
            AlbionServerLocation.Europe,
            (LinuxCaptureSetupMode) 999,
            AllNavigationSelected());

        result.LinuxCaptureSetupMode.Should()
            .Be(LinuxCaptureSetupMode.ManagedService);
    }

    [Test]
    public void NavigationTabs_MatchCurrentWindows13ConfigurableOrder()
    {
        Enum.GetValues<FirstStartGuideNavigationTab>().Should().Equal(
            FirstStartGuideNavigationTab.Dashboard,
            FirstStartGuideNavigationTab.ItemSearch,
            FirstStartGuideNavigationTab.Logging,
            FirstStartGuideNavigationTab.Guild,
            FirstStartGuideNavigationTab.Dungeons,
            FirstStartGuideNavigationTab.DamageMeter,
            FirstStartGuideNavigationTab.TradeMonitoring,
            FirstStartGuideNavigationTab.Gathering,
            FirstStartGuideNavigationTab.Crafting,
            FirstStartGuideNavigationTab.Party,
            FirstStartGuideNavigationTab.StorageHistory,
            FirstStartGuideNavigationTab.MapHistory,
            FirstStartGuideNavigationTab.PlayerInformation);
    }

    [Test]
    public void UsesManagedCaptureService_HonorsPersistedMode()
    {
        LinuxSettingsViewModel.UsesManagedCaptureService(
                LinuxCaptureSetupMode.ManagedService)
            .Should().BeTrue();
        LinuxSettingsViewModel.UsesManagedCaptureService(
                LinuxCaptureSetupMode.ManualHelper)
            .Should().BeFalse();
        LinuxSettingsViewModel.UsesManagedCaptureService(
                (LinuxCaptureSetupMode)999)
            .Should().BeTrue();
    }

    private static IReadOnlyDictionary<
        FirstStartGuideNavigationTab,
        bool> AllNavigationSelected()
    {
        return Enum.GetValues<FirstStartGuideNavigationTab>()
            .ToDictionary(tab => tab, _ => true);
    }
}
