using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Party;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class PartyControlHeadlessTests
{
    [AvaloniaTest]
    public void PartyTab_RendersDeathAlertAndPartyBuilderTabsConditionsAndDescriptions()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "party"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(8);

                var partyControl = window.GetVisualDescendants()
                    .OfType<PartyControl>()
                    .Single();

                var innerTabs = partyControl.FindControl<TabControl>("PartyInnerTabControl");
                innerTabs.Should().NotBeNull();
                innerTabs!.ItemCount.Should().Be(2);

                innerTabs.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();

                partyControl.FindControl<TextBox>("MinimalItemPowerBox")!.Text.Should().Be("600");
                partyControl.FindControl<TextBox>("MaximumItemPowerBox")!.Text.Should().Be("900");
                partyControl.FindControl<TextBox>("MinimalBasicItemPowerBox")!.Text.Should().Be("600");
                partyControl.FindControl<TextBox>("MaximumBasicItemPowerBox")!.Text.Should().Be("900");
                partyControl.FindControl<TextBlock>("AveragePartyIpText")!.Text.Should().Be("0");
                partyControl.FindControl<TextBlock>("AveragePartyBasicIpText")!.Text.Should().Be("0");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void PartyTab_ThresholdsColorConditionsAveragesLocalStylingAndSpellToggleWorkEndToEnd()
    {
        var translations = DashboardTranslations.Load("en-US");
        var panel = new PartyPanelViewModel(translations, _ => null);

        var localGuid = Guid.NewGuid();
        var healerGuid = Guid.NewGuid();
        var tankGuid = Guid.NewGuid();

        var t8Slot = new CurrentPartyItemSlot(10, "T8_MAIN_SWORD", 8, 2); // BIP 1300
        var t4Slot = new CurrentPartyItemSlot(11, "T4_MAIN_SWORD", 4, 0); // BIP 700

        panel.Service.SyncParty(
            [
                new CurrentPartyMemberInput(
                    localGuid,
                    "LocalHero",
                    1200,
                    new CurrentPartyEquipment(MainHand: t8Slot, Head: t8Slot, Chest: t8Slot, Shoes: t8Slot, Cape: t8Slot, OffHand: t8Slot)),
                new CurrentPartyMemberInput(
                    healerGuid,
                    "AliceHealer",
                    1100,
                    new CurrentPartyEquipment(MainHand: t8Slot, Head: t8Slot, Chest: t8Slot, Shoes: t8Slot, Cape: t8Slot, OffHand: t8Slot, MainHandSpells: [1001])),
                new CurrentPartyMemberInput(
                    tankGuid,
                    "BobTank",
                    500,
                    new CurrentPartyEquipment(MainHand: t4Slot))
            ],
            localGuid,
            new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc));
        panel.Refresh();

        panel.Members.Should().HaveCount(3);
        // AveragePartyIp excludes local player: (1100 + 500) / 2 = 800
        panel.AveragePartyIp.Should().Be(800);
        panel.AveragePartyIpText.Should().Be("800");

        var localRow = panel.Members.Single(x => x.Username == "LocalHero");
        var aliceRow = panel.Members.Single(x => x.Username == "AliceHealer");
        var bobRow = panel.Members.Single(x => x.Username == "BobTank");

        // Local player is yellow, inspected by default, and hides IP (matching WPF)
        ((ISolidColorBrush)localRow.UsernameForeground).Color.Should().Be(Color.Parse("#FFF2B83B"));
        localRow.ShowUninspectedIcon.Should().BeFalse();
        localRow.ShowItemPower.Should().BeFalse();

        // Remote players: Alice IP 1100 > 900 (Green), Bob IP 500 < 600 (Red)
        ((ISolidColorBrush)aliceRow.UsernameForeground).Color.Should().Be(Color.Parse("#FFF3F6F8"));
        aliceRow.ShowUninspectedIcon.Should().BeTrue();
        aliceRow.ShowItemPower.Should().BeTrue();
        ((ISolidColorBrush)aliceRow.ItemPowerForeground).Color.Should().Be(Color.Parse("#FF64E38E"));
        ((ISolidColorBrush)bobRow.ItemPowerForeground).Color.Should().Be(Color.Parse("#FFFC6163"));

        // Adjusting MaximumItemPower to 1200 transitions Alice from AboveMaximum (Green) to Normal (Blue)
        panel.MaximumItemPowerText = "1200";
        var updatedAlice = panel.Members.Single(x => x.Username == "AliceHealer");
        ((ISolidColorBrush)updatedAlice.ItemPowerForeground).Color.Should().Be(Color.Parse("#FF78C2EE"));

        // Toggling spells expands and persists across refreshes
        updatedAlice.IsSpellsVisible.Should().BeFalse();
        panel.ToggleMemberSpells(updatedAlice);
        updatedAlice.IsSpellsVisible.Should().BeTrue();
        panel.Refresh();
        panel.Members.Single(x => x.Username == "AliceHealer").IsSpellsVisible.Should().BeTrue();
    }

    [AvaloniaTest]
    public void PartyTab_IpcCaptureReplay_TracksPartyJoinInspectionAndTriggersDeathAlert()
    {
        var translations = DashboardTranslations.Load("en-US");
        var panel = new PartyPanelViewModel(
            translations,
            id => new CurrentPartyItemSlot(id, $"T6_ITEM_{id}", 6, 0));

        var alerts = new List<string>();
        panel.DeathAlertTriggered += (_, players) => alerts.AddRange(players);

        var captureStart = new DateTimeOffset(2026, 11, 26, 16, 0, 0, TimeSpan.Zero);
        var t1 = new DateTimeOffset(2026, 11, 26, 16, 1, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 11, 26, 16, 2, 0, TimeSpan.Zero);
        var localGuid = Guid.NewGuid();
        var allyGuid = Guid.NewGuid();

        var joinSnapshot = new TrackingPacketSnapshot(t1, 3, 3, 0, [], [], [], [], [])
        {
            CaptureStartedAt = captureStart,
            LatestDashboardCombatEntityEventSequence = 3,
            DashboardCombatEntityEvents =
            [
                new TrackingDashboardCombatEntityEvent(1, 1, TrackingDashboardCombatEntityEventKind.Join)
                {
                    ReceivedAtUtc = t1,
                    ObjectId = 10,
                    CharacterGuid = localGuid,
                    Name = "LocalScout"
                },
                new TrackingDashboardCombatEntityEvent(2, 2, TrackingDashboardCombatEntityEventKind.UnsupportedMutation)
                {
                    ReceivedAtUtc = t1,
                    SourceEventCode = (int)EventCodes.PartyJoined,
                    PartyMembers =
                    [
                        new TrackingDashboardCombatPartyMember(localGuid, "LocalScout"),
                        new TrackingDashboardCombatPartyMember(allyGuid, "AllyHealer")
                    ]
                },
                new TrackingDashboardCombatEntityEvent(3, 3, TrackingDashboardCombatEntityEventKind.Inspection)
                {
                    ReceivedAtUtc = t1,
                    CharacterGuid = allyGuid,
                    EquipmentSlots = [101, 102, 103, 104, 105, 0, 106, 0, 0, 0]
                }
            ]
        };

        var replay1 = panel.ApplyCaptureSnapshot(joinSnapshot);
        replay1.ProcessedEntityEventCount.Should().Be(3);
        panel.Members.Should().HaveCount(2);

        var allyRow = panel.Members.Single(x => x.Username == "AllyHealer");
        allyRow.IsPlayerInspected.Should().BeTrue();
        allyRow.ShowUninspectedIcon.Should().BeFalse();

        // Enable death alert on AllyHealer and replay a Died combat event
        allyRow.IsDeathAlertActive = true;
        var deathSnapshot = new TrackingPacketSnapshot(t2, 4, 4, 0, [], [], [], [], [])
        {
            CaptureStartedAt = captureStart,
            LatestDashboardCombatEntityEventSequence = 3,
            LatestSessionEventSequence = 1,
            SessionEvents =
            [
                new TrackingSessionEvent(1, t2, TrackingSessionEventKind.ValueGained)
                {
                    DashboardCombat = new TrackingDashboardCombat(
                        (int)EventCodes.Died,
                        100,
                        "AllyHealer",
                        200,
                        "EnemyGanker",
                        false)
                }
            ]
        };

        var replay2 = panel.ApplyCaptureSnapshot(deathSnapshot);
        replay2.TriggeredDeathAlertPlayers.Should().Equal("AllyHealer");
        alerts.Should().Equal("AllyHealer");
    }

    private static string[] CreateIsolatedFixtureArgs(
        string directory,
        string selectedTab)
    {
        return
        [
            "--dashboard-fixture", "empty",
            "--culture", "en-US",
            "--selected-tab", selectedTab,
            "--settings", Path.Combine(directory, "settings.json"),
            "--dashboard-statistics",
            Path.Combine(directory, "dashboard-statistics.json"),
            "--gathering-history",
            Path.Combine(directory, "gathering.json"),
            "--estimated-market-values",
            Path.Combine(directory, "EstimatedMarketValues.json"),
            "--chest-history",
            Path.Combine(directory, "chest-history.json"),
            "--player-kill-death-cache",
            Path.Combine(directory, "player-kill-death.json"),
            "--guild-history",
            Path.Combine(directory, "Guild.json"),
            "--map-history",
            Path.Combine(directory, "Maphistory.json"),
            "--storage-history",
            Path.Combine(directory, "Vaults.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-party-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
