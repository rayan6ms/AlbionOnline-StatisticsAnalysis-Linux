using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.Settings;
using StatisticsAnalysisTool.Network.Tracking;
using WpfAutoDeleteGatheringStats = StatisticsAnalysisTool.Gathering.AutoDeleteGatheringStats;
using WpfDonationType = StatisticsAnalysisTool.Enumerations.DonationType;
using WpfNetworkDeviceSettingsObject = StatisticsAnalysisTool.Common.UserSettings.NetworkDeviceSettingsObject;
using WpfPacketProviderKind = StatisticsAnalysisTool.Network.PacketProviders.PacketProviderKind;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentSettingsAndDonationsV10Tests
{
    [Test]
    public void WpfOracle_EnumsAndNetworkDeviceWire_MatchExactly()
    {
        Enum.GetNames<CurrentDonationType>()
            .Should().Equal(Enum.GetNames<WpfDonationType>());
        Enum.GetValues<CurrentDonationType>().Select(x => (int)x)
            .Should().Equal(Enum.GetValues<WpfDonationType>().Select(x => (int)x));

        Enum.GetNames<CurrentPacketProviderKind>()
            .Should().Equal(Enum.GetNames<WpfPacketProviderKind>());
        Enum.GetValues<CurrentPacketProviderKind>().Select(x => (int)x)
            .Should().Equal(Enum.GetValues<WpfPacketProviderKind>().Select(x => (int)x));

        Enum.GetNames<CurrentServerType>()
            .Should().Equal(Enum.GetNames<ServerType>());
        Enum.GetValues<CurrentServerType>().Select(x => (int)x)
            .Should().Equal(Enum.GetValues<ServerType>().Select(x => (int)x));

        Enum.GetNames<CurrentAutoDeleteGatheringStats>()
            .Should().Equal(Enum.GetNames<WpfAutoDeleteGatheringStats>());
        Enum.GetValues<CurrentAutoDeleteGatheringStats>().Select(x => (int)x)
            .Should().Equal(Enum.GetValues<WpfAutoDeleteGatheringStats>().Select(x => (int)x));

        var wpfDevice = new WpfNetworkDeviceSettingsObject
        {
            Identifier = "eth0",
            Name = "Ethernet",
            IsSelected = false
        };
        var portable = JsonSerializer.Deserialize<CurrentNetworkDeviceSettingsObject>(
            JsonSerializer.Serialize(wpfDevice));
        portable.Should().NotBeNull();
        portable!.Identifier.Should().Be("eth0");
        portable.Name.Should().Be("Ethernet");
        portable.IsSelected.Should().BeFalse();
    }

    [Test]
    public async Task SettingsRulesAndStore_Validate_MigrateLegacyServer_RecoverCorruptJson_AndPersistAtomically()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-settings-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var settingsPath = Path.Combine(root, CurrentSettingsStore.DefaultFileName);
            var backupsDir = Path.Combine(root, "Backups");
            var store = new CurrentSettingsStore(settingsPath, backupsDir);

            // Validation & window geometry rules
            var invalidNaN = new CurrentSettingsObject { MainWindowHeight = double.NaN };
            CurrentSettingsRules.ValidateSettings(invalidNaN).Should().BeFalse();
            (await store.SaveAsync(invalidNaN)).Should().BeFalse();

            var invalidNegativeCol = new CurrentSettingsObject { ItemSearchNameColumnWidth = -1 };
            CurrentSettingsRules.ValidateSettings(invalidNegativeCol).Should().BeFalse();

            var windowSettings = new CurrentSettingsObject();
            CurrentSettingsRules.SetWindowSettings(windowSettings, isMaximized: false, double.PositiveInfinity, 1280, 100, 50);
            windowSettings.MainWindowHeight.Should().Be(0);
            windowSettings.MainWindowWidth.Should().Be(1280);
            CurrentSettingsRules.SetWindowSettings(windowSettings, isMaximized: true, 900, 1600, 0, 0);
            windowSettings.MainWindowMaximized.Should().BeTrue();
            windowSettings.MainWindowWidth.Should().Be(1280); // preserved non-maximized bounds

            // Missing file creates defaults with 0600 permissions
            var created = await store.LoadAsync();
            created.RecoveredFromInvalidFile.Should().BeFalse();
            created.Settings.BackupStorageDirectoryPath.Should().Be(backupsDir);
            created.Settings.StartupUserDataServerLocation.Should().Be(AlbionServerLocation.Europe);
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(settingsPath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            // Legacy ServerLocation migration + retired IsOpenWorldNaviTabActive ignored + custom JSON name preserved
            await File.WriteAllTextAsync(
                settingsPath,
                """
                {
                  "ServerLocation": "WEST",
                  "IsOpenWorldNaviTabActive": true,
                  "LossExplorer": true,
                  "Bm": true,
                  "ItemWindowMainTabLocationFilters": [
                    { "Location": 3003, "IsChecked": true }
                  ]
                }
                """);

            var migrated = await store.LoadAsync();
            migrated.RecoveredFromInvalidFile.Should().BeFalse();
            migrated.LegacyServerLocation.Should().Be(AlbionServerLocation.America);
            migrated.Settings.StartupUserDataServerLocation.Should().Be(AlbionServerLocation.America);
            migrated.Settings.LossExplorer.Should().BeTrue();
            migrated.Settings.Bm.Should().BeTrue();
            migrated.Settings.ItemDetailsLocationFilters.Should().ContainSingle(x => x.Location == 3003 && x.IsChecked);

            // Corrupt JSON recovers defaults cleanly
            await File.WriteAllTextAsync(settingsPath, "{ invalid json");
            var recovered = await store.LoadAsync();
            recovered.RecoveredFromInvalidFile.Should().BeTrue();
            recovered.Settings.StartupUserDataServerLocation.Should().Be(AlbionServerLocation.Europe);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public void DonationsProjectorAndThanksCatalog_GroupRankClassify_AndExposeExactLinks()
    {
        CurrentDonation.ClassifyDonationType(isRealMoney: false, silverAmount: 50_000, 0)
            .Should().Be(CurrentDonationType.Toad);
        CurrentDonation.ClassifyDonationType(isRealMoney: false, silverAmount: 1_000_000, 0)
            .Should().Be(CurrentDonationType.Snake);
        CurrentDonation.ClassifyDonationType(isRealMoney: false, silverAmount: 1_000_000_000, 0)
            .Should().Be(CurrentDonationType.Mammoth);
        CurrentDonation.ClassifyDonationType(isRealMoney: false, silverAmount: 5_000_000_000, 0)
            .Should().Be(CurrentDonationType.AncientMammoth);
        CurrentDonation.ClassifyDonationType(isRealMoney: true, 0, realMoneyAmount: 1_000)
            .Should().Be(CurrentDonationType.DireWolf);
        CurrentDonation.ClassifyDonationType(isRealMoney: true, 0, realMoneyAmount: 99_999)
            .Should().Be(CurrentDonationType.Toad);

        var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);
        var donations = new[]
        {
            new CurrentDonation { Contributor = "Alice", Server = "EU", Amount = 10_000_000, Timestamp = now.AddDays(-2) },
            new CurrentDonation { Contributor = "Alice", Server = "EU", Amount = 5_000_000, Timestamp = now.AddMonths(-2) },
            new CurrentDonation { Contributor = "Bob", Server = "ASIA", Amount = 12_000_000, Timestamp = now.AddDays(-1) },
            new CurrentDonation { Contributor = "Anonymously", Server = "US", IsDonationRealMoney = true, RealMoneyAmount = 500, Timestamp = now.AddDays(-3) },
            new CurrentDonation { Contributor = "Carol", Server = "EU", IsDonationRealMoney = true, RealMoneyAmount = 25, Timestamp = now.AddDays(-4) },
            new CurrentDonation { Contributor = "Dave", Server = "US", IsDonationRealMoney = true, RealMoneyAmount = 75, Timestamp = now.AddMonths(-1) }
        };

        var snapshot = CurrentDonationsProjector.Project(donations, now);
        snapshot.TopDonationsAllTime.Should().HaveCount(2);
        snapshot.TopDonationsAllTime[0].Contributor.Should().Be("Alice");
        snapshot.TopDonationsAllTime[0].Amount.Should().Be(15_000_000);
        snapshot.TopDonationsAllTime[0].Placement.Should().Be(1);
        snapshot.TopDonationsAllTime[0].ServerTranslationKey.Should().Be("EUROPE_SERVER");

        snapshot.TopDonationsThisMonth.Should().HaveCount(2);
        snapshot.TopDonationsThisMonth[0].Contributor.Should().Be("Bob");
        snapshot.TopDonationsThisMonth[0].ServerTranslationKey.Should().Be("ASIA_SERVER");
        snapshot.MonthlySilverDonationAmount.Should().Be(22_000_000);
        snapshot.MonthlySilverDonationGoal.Should().Be(27_000_000);

        // Named real-money donors sort BEFORE "Anonymously" even when anonymous gave more
        snapshot.TopRealMoneyDonations.Select(x => x.Contributor)
            .Should().Equal("Dave", "Carol", "Anonymously");
        snapshot.TopRealMoneyDonations.Select(x => x.Placement).Should().Equal(1, 2, 3);
        snapshot.MonthlyRealMoneyDonationAmount.Should().Be(525d);
        snapshot.MonthlyRealMoneyDonationGoal.Should().Be(100d);

        CurrentDonationsProjector.PatreonUrl.Should().Contain("patreon.com/triky313");
        CurrentDonationsProjector.KofiDonationUrl.Should().Contain("Ko-fi.com/triky313");
        CurrentDonationsProjector.GitHubSponsorsUrl.Should().Contain("github.com/sponsors/Triky313");
        CurrentThanksCatalog.Contributors.Should().HaveCount(9);
        CurrentThanksCatalog.Contributors[0].Name.Should().Be("Rhaegaryn");
        CurrentThanksCatalog.Contributors[^1].Name.Should().Be("Draxhut");
    }
}
