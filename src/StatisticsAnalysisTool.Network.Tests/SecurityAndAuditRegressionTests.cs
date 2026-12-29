using Avalonia.Headless.NUnit;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.MapHistory;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.Protocol18;

namespace StatisticsAnalysisTool.Network.Tests;

[TestFixture]
public sealed class SecurityAndAuditRegressionTests
{
    [Test]
    public void Protocol18Deserializer_RejectsOversizedArrayLengthBeforeAllocation()
    {
        // Type 67 (ByteArray) with varint length = int.MaxValue (0xFF 0xFF 0xFF 0xFF 0x07) and no payload bytes.
        byte[] crafted = [67, 0xFF, 0xFF, 0xFF, 0xFF, 0x07];

        Action act = () => Protocol18Deserializer.Deserialize(crafted);

        act.Should().Throw<EndOfStreamException>();
    }

    [Test]
    public void Protocol18Deserializer_RejectsExcessiveNestingWithoutStackOverflow()
    {
        // 100 nested 1-element ObjectArrays (type 23, len 1) -> exceeds MaxRecursionDepth (64).
        var crafted = new byte[201];
        for (var i = 0; i < 100; i++)
        {
            crafted[i * 2] = 23;
            crafted[i * 2 + 1] = 1;
        }
        crafted[200] = 8; // Null leaf

        Action act = () => Protocol18Deserializer.Deserialize(crafted);

        act.Should().Throw<InvalidDataException>();
    }

    [Test]
    public void CurrentStorageHistoryService_OpeningOneBankTabPreservesUnopenedPersistedTabs()
    {
        var tab1 = Guid.NewGuid();
        var tab2 = Guid.NewGuid();
        var t0 = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var t1 = t0.AddHours(1);

        var service = new CurrentStorageHistoryService();
        service.LoadFromDtos(
        [
            new CurrentVaultDto
            {
                Location = "Martlock",
                MainLocationIndex = "3008",
                MapType = CurrentDungeonMapType.Unknown,
                VaultContainer =
                [
                    new CurrentVaultContainerDto
                    {
                        Guid = tab1,
                        Name = "Tab 1",
                        Icon = "bank",
                        LastUpdate = t0,
                        Items = [new CurrentContainerItemDto { ItemIndex = 1001, Quantity = 5 }]
                    },
                    new CurrentVaultContainerDto
                    {
                        Guid = tab2,
                        Name = "Tab 2",
                        Icon = "bank",
                        LastUpdate = t0,
                        Items = [new CurrentContainerItemDto { ItemIndex = 2002, Quantity = 99 }]
                    }
                ]
            }
        ]);

        // After restart/zone reset, _internalContainers is empty; open only Tab 1.
        service.SetOrAddCurrentVault(
            new CurrentVaultInfoEvent(
                100,
                "BANK@A@B@C@D",
                [tab1, tab2],
                ["Tab 1", "Tab 2"],
                ["bank", "bank"],
                [1, 2],
                IsGuildVault: false),
            uniqueClusterName: "Martlock",
            mainLocationIndex: "3008",
            mapType: CurrentDungeonMapType.Unknown);
        service.AddDiscoveredItem(new CurrentDiscoveredVaultItem(10, 1001, 7, 0));
        service.AddContainer(new CurrentItemContainerSnapshot(tab1, t1, [10]));

        var vault = service.Vaults.Single(v => v.Location == "Martlock");
        var updatedTab1 = vault.Containers.Single(c => c.Guid == tab1);
        var preservedTab2 = vault.Containers.Single(c => c.Guid == tab2);

        updatedTab1.Items.Should().ContainSingle(i => i.ItemIndex == 1001 && i.Quantity == 7);
        preservedTab2.Items.Should().ContainSingle(i => i.ItemIndex == 2002 && i.Quantity == 99);
        preservedTab2.LastUpdate.Should().Be(t0);
    }

    [Test]
    public void CurrentMapHistoryCaptureAdapter_ClearsStaleDungeonMetadataOnReturnToOpenWorld()
    {
        var service = new CurrentMapHistoryService();
        var adapter = new CurrentMapHistoryCaptureAdapter(service);
        var dungeonGuid = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

        var enterDungeon = new TrackingPacketSnapshot(t0, 1, 1, 0, [], [], [], [], [])
        {
            LatestSessionEventSequence = 1,
            SessionEvents =
            [
                new TrackingSessionEvent(1, t0, TrackingSessionEventKind.MapChanged)
                {
                    Zone = new TrackingZoneIdentity($"@RANDOMDUNGEON@{dungeonGuid}", "3008")
                    {
                        InstanceName = "T6_KEEPER_SOLO",
                        WorldMapDataType = "DUNGEON"
                    }
                }
            ]
        };
        adapter.Apply(enterDungeon);
        service.Entries.First().MapType.Should().Be(CurrentDungeonMapType.RandomDungeon);
        service.Entries.First().Guid.Should().Be(dungeonGuid);

        var returnOpenWorld = new TrackingPacketSnapshot(t0.AddMinutes(5), 2, 2, 0, [], [], [], [], [])
        {
            LatestSessionEventSequence = 2,
            SessionEvents =
            [
                new TrackingSessionEvent(2, t0.AddMinutes(5), TrackingSessionEventKind.MapChanged)
                {
                    Zone = new TrackingZoneIdentity("3008", "3008")
                }
            ]
        };
        adapter.Apply(returnOpenWorld);

        var latest = service.Entries.First();
        latest.Index.Should().Be("3008");
        latest.Guid.Should().BeNull();
        latest.InstanceName.Should().BeEmpty();
        latest.MapType.Should().Be(CurrentDungeonMapType.Unknown);
    }

    [Test]
    public void CurrentDamageMeterCaptureAdapter_ResetBeforeCombat_DoesNotWipeMidFightWhenOnlyOnePartyMemberDropsCombat()
    {
        var tracker = new CurrentDamageStatsTracker();
        var adapter = new CurrentDamageMeterCaptureAdapter(tracker);
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

        var p1Identity = new TrackingCombatParticipant(101, TrackingCombatParticipantType.Player)
        {
            Name = "Tank",
            CharacterGuid = p1,
            IsInParty = true
        };
        var p2Identity = new TrackingCombatParticipant(102, TrackingCombatParticipantType.Player)
        {
            Name = "Dps",
            CharacterGuid = p2,
            IsInParty = true
        };
        var mobIdentity = new TrackingCombatParticipant(500, TrackingCombatParticipantType.Mob)
        {
            Name = "Mob"
        };

        var snap = new TrackingPacketSnapshot(t0, 1, 1, 0, [], [], [], [], [])
        {
            LatestCombatHealthEventSequence = 1,
            LatestCombatLifecycleEventSequence = 4,
            CombatLifecycleEvents =
            [
                new TrackingCombatLifecycleEvent(1, t0, TrackingCombatLifecycleEventKind.CombatStateChanged, 0)
                {
                    Participant = p1Identity,
                    InActiveCombat = true
                },
                new TrackingCombatLifecycleEvent(2, t0.AddSeconds(1), TrackingCombatLifecycleEventKind.CombatStateChanged, 0)
                {
                    Participant = p2Identity,
                    InActiveCombat = true
                },
                // Only p2 drops combat while p1 is still fighting; p2 then re-enters combat.
                new TrackingCombatLifecycleEvent(3, t0.AddSeconds(3), TrackingCombatLifecycleEventKind.CombatStateChanged, 1)
                {
                    Participant = p2Identity,
                    InActiveCombat = false
                },
                new TrackingCombatLifecycleEvent(4, t0.AddSeconds(4), TrackingCombatLifecycleEventKind.CombatStateChanged, 1)
                {
                    Participant = p2Identity,
                    InActiveCombat = true
                }
            ],
            CombatHealthEvents =
            [
                new TrackingCombatHealthEvent(1, t0.AddSeconds(2), mobIdentity, p1Identity, -500, 100, 0, 0, 10)
            ]
        };

        adapter.Apply(snap, resetBeforeCombat: true);

        adapter.SnapshotContentPlayers(DashboardContentType.Others)
            .Should().ContainSingle(x => x.CharacterGuid == p1 && x.Damage == 500);
    }

    [Test]
    public void ItemAlertEvaluationService_IgnoresZeroSellPrice()
    {
        var now = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        var alert = new ItemAlertDefinition("T4_BAG", 5_000);
        var prices = new[]
        {
            new ItemWindowMarketPrice(
                "T4_BAG",
                "Martlock",
                1,
                0,
                now.UtcDateTime,
                0,
                now.UtcDateTime,
                0,
                now.UtcDateTime,
                0,
                now.UtcDateTime)
        };

        ItemAlertEvaluationService.FindFirstMatch(alert, prices, now).Should().BeNull();
    }

    [Test]
    public void CurrentCraftingRules_ClassifiesBasicShieldsAsWarriorJournal()
    {
        CurrentCraftingRules.GetCraftingJournalType("T6_OFF_SHIELD", "offhand")
            .Should().Be(CurrentCraftingJournalType.JournalWarrior);
    }

    [Test]
    public void LinuxGameProcessWatcherService_DetectsProtonWindowsExeAndBackslashPaths()
    {
        LinuxGameProcessWatcherService.IsAlbionProcessMatch(
            "Albion-Online.e",
            @"Z:\home\user\.local\share\Steam\steamapps\common\Albion Online\game_x64\Albion-Online.exe")
            .Should().BeTrue();
        LinuxGameProcessWatcherService.IsAlbionProcessMatch(
            "Albion-Online.e",
            @"C:\Albion\Albion-Online-Launcher.exe")
            .Should().BeFalse();
    }

    [AvaloniaTest]
    public void MapHistoryEntryViewModel_ToggleSelection_UpdatesCanCopySelectedImmediately()
    {
        var translations = DashboardTranslations.Load("en-US");
        var panel = new MapHistoryPanelViewModel(translations);
        panel.Service.SetJoinClusterInformation("3008", "3008", null, CurrentDungeonMapType.Unknown, true);
        panel.Refresh();

        panel.CanCopySelected.Should().BeFalse();
        var notifications = new List<string?>();
        panel.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        panel.Entries[0].ToggleSelection();

        panel.Entries[0].IsSelectedInMapHistory.Should().BeTrue();
        panel.CanCopySelected.Should().BeTrue();
        notifications.Should().Contain(nameof(MapHistoryPanelViewModel.CanCopySelected));
    }
}
