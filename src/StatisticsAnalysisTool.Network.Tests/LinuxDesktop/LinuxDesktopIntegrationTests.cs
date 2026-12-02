using Avalonia;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Party;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LinuxDesktopIntegrationTests
{
    [Test]
    public void LinuxAutostartService_CreatesEscapedDesktopEntry_WithStartInTray_AndRemovesOnDisable()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-autostart-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var entryPath = Path.Combine(tempDir, "autostart", "albion-statistics-analysis.desktop");
            var launched = new List<string>();
            var service = new LinuxAutostartService(
                desktopEntryPath: entryPath,
                executablePathProvider: () => "/opt/Albion Stats/albion-statistics-analysis",
                externalLauncher: path => { launched.Add(path); return true; });

            service.IsEnabled().Should().BeFalse();

            service.SetEnabled(enabled: true, startInTray: true).Should().BeTrue();
            service.IsEnabled().Should().BeTrue();

            var content = File.ReadAllText(entryPath);
            content.Should().Contain("[Desktop Entry]");
            content.Should().Contain("Exec=\"/opt/Albion Stats/albion-statistics-analysis\" --start-in-tray");
            content.Should().Contain("X-GNOME-Autostart-enabled=true");
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(entryPath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            // Updating without start-in-tray overwrites atomically
            service.SetEnabled(enabled: true, startInTray: false).Should().BeTrue();
            File.ReadAllText(entryPath).Should().NotContain("--start-in-tray");

            // Disabling removes entry cleanly and is idempotent
            service.SetEnabled(enabled: false).Should().BeTrue();
            service.IsEnabled().Should().BeFalse();
            service.SetEnabled(enabled: false).Should().BeTrue();

            // Companion app launcher only launches existing rooted paths
            service.TryLaunchConfiguredCompanionApp("relative/path").Should().BeFalse();
            service.TryLaunchConfiguredCompanionApp(Path.Combine(tempDir, "missing-app")).Should().BeFalse();

            var companionPath = Path.Combine(tempDir, "companion.sh");
            File.WriteAllText(companionPath, "#!/bin/sh\n");
            service.TryLaunchConfiguredCompanionApp(companionPath).Should().BeTrue();
            launched.Should().ContainSingle().Which.Should().Be(companionPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void LinuxAlertSoundPlayer_ResolvesBundledPathsSafely_AndScalesVolumeForLinuxPlayers()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-sounds-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var wavPath = Path.Combine(tempDir, "deathalert1.wav");
            File.WriteAllBytes(wavPath, [0x52, 0x49, 0x46, 0x46]);

            LinuxAlertSoundPlayer.ResolveBundledSoundPath("../etc/passwd", "alert1.wav", tempDir)
                .Should().BeNull();
            LinuxAlertSoundPlayer.ResolveBundledSoundPath("deathalert1.wav", "alert1.wav", tempDir)
                .Should().Be(wavPath);
            LinuxAlertSoundPlayer.ResolveBundledSoundPath(string.Empty, "deathalert1.wav", tempDir)
                .Should().Be(wavPath);

            var calls = new List<(string Command, IReadOnlyList<string> Args)>();
            var player = new LinuxAlertSoundPlayer(
                soundPath: wavPath,
                launch: (cmd, args) =>
                {
                    calls.Add((cmd, args));
                    return cmd == "paplay";
                });

            // 0% volume skips playback cleanly
            player.Play(wavPath, volumePercentage: 0d).Should().Be(AlertSoundPlaybackStatus.NotRequested);
            calls.Should().BeEmpty();

            // 50% volume passes --volume 0.50 to pw-play and --volume 32768 to paplay
            player.Play(wavPath, volumePercentage: 50d).Should().Be(AlertSoundPlaybackStatus.Played);
            calls.Should().HaveCount(2);
            calls[0].Command.Should().Be("pw-play");
            calls[0].Args.Should().Equal("--volume", "0.50", wavPath);
            calls[1].Command.Should().Be("paplay");
            calls[1].Args.Should().Equal("--volume", "32768", wavPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void LinuxTrayIconController_ManagesMinimizeStartRestoreAndExit_SafelyWhenUnavailable()
    {
        var visible = true;
        var showCalls = 0;
        var hideCalls = 0;
        var exitCalls = 0;

        using var controller = new LinuxTrayIconController(
            showWindow: () => { visible = true; showCalls++; },
            hideWindow: () => { visible = false; hideCalls++; },
            exitApplication: () => exitCalls++,
            isWindowVisible: () => visible);

        // Headless / unavailable tray must never hide the window
        controller.IsTrayAvailable.Should().BeFalse();
        controller.TryHideToTray(minimizeToTrayEnabled: true).Should().BeFalse();
        controller.TryStartInTray(shouldStartInTray: true).Should().BeFalse();
        visible.Should().BeTrue();
        hideCalls.Should().Be(0);

        // Once tray is available, minimize/start/toggle/restore/exit behave deterministically
        controller.MarkAvailableForTesting();
        controller.TryHideToTray(minimizeToTrayEnabled: false).Should().BeFalse();
        controller.TryHideToTray(minimizeToTrayEnabled: true).Should().BeTrue();
        controller.IsHiddenInTray.Should().BeTrue();
        visible.Should().BeFalse();
        hideCalls.Should().Be(1);

        controller.ToggleWindowVisibility();
        controller.IsHiddenInTray.Should().BeFalse();
        visible.Should().BeTrue();
        showCalls.Should().Be(1);

        controller.TryStartInTray(shouldStartInTray: true).Should().BeTrue();
        controller.IsHiddenInTray.Should().BeTrue();
        visible.Should().BeFalse();

        controller.RestoreFromTray();
        controller.IsHiddenInTray.Should().BeFalse();
        visible.Should().BeTrue();
        showCalls.Should().Be(2);

        controller.RequestExit();
        exitCalls.Should().Be(1);
    }

    [AvaloniaTest]
    public async Task AsyncItemIconHydration_UpdatesGatheringCraftingStorageAndPartyRows()
    {
        var translations = LoadTranslations();
        var fallbackIcon = new StubImage();
        var hydratedIcon = new StubImage();

        var woodEntry = new ItemCatalogEntry(
            201,
            "T6_WOOD",
            new Dictionary<string, string> { ["EN-US"] = "Bloodoak Logs" },
            6,
            0,
            string.Empty,
            "wood",
            "wood")
        {
            ShopCategory = "resources",
            ShopSubCategory1 = "wood",
            ItemType = ItemCatalogType.Simple
        };
        var plankEntry = new ItemCatalogEntry(
            202,
            "T6_PLANKS",
            new Dictionary<string, string> { ["EN-US"] = "Bloodoak Planks" },
            6,
            0,
            string.Empty,
            "planks",
            "planks")
        {
            ShopCategory = "resources",
            ShopSubCategory1 = "planks",
            ItemType = ItemCatalogType.Simple
        };
        var swordEntry = new ItemCatalogEntry(
            203,
            "T6_MAIN_SWORD",
            new Dictionary<string, string> { ["EN-US"] = "Master's Broadsword" },
            6,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ShopCategory = "melee",
            ShopSubCategory1 = "sword",
            ItemType = ItemCatalogType.Weapon,
            SlotType = "mainhand"
        };

        var catalog = new ItemCatalog([woodEntry, plankEntry, swordEntry]);
        Task<IImage?> ResolveByEntry(ItemCatalogEntry entry, CancellationToken _) =>
            Task.FromResult<IImage?>(hydratedIcon);
        Task<IImage?> ResolveByIndex(int index, CancellationToken _) =>
            Task.FromResult<IImage?>(index > 0 ? hydratedIcon : null);

        // 1. Gathering panel rows + hero icons
        var nowUtc = new DateTime(2026, 11, 26, 20, 0, 0, DateTimeKind.Utc);
        using var gathering = new GatheringPanelViewModel(
            translations,
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc,
            itemImageResolver: ResolveByEntry,
            fallbackIcon: fallbackIcon);
        gathering.SetCatalogs(catalog, WorldCatalog.Empty);
        var sessionId = Guid.NewGuid();
        var row = new GatheringSessionRow
        {
            Timestamp = nowUtc.AddMinutes(-5).Ticks,
            SessionId = sessionId,
            CharacterName = "Hero",
            UniqueItemName = "T6_WOOD",
            GainedStandardAmount = 10,
            GainedBonusAmount = 2,
            GainedPremiumBonusAmount = 3,
            GainedFame = 120,
            MiningProcesses = 1,
            ClusterIndex = "0001",
            MapType = GatheringMapType.Unknown,
            EstimatedMarketValueInternal = 1_000L * 10_000L,
            HasBeenFished = false
        };
        gathering.ApplyHostSnapshot(
            new GatheringSessionHostSnapshot(
                [row],
                [
                    new GatheringSessionChoice(null, string.Empty, null, null, false, false),
                    new GatheringSessionChoice(sessionId, "Hero", nowUtc.AddMinutes(-10), null, true, false)
                ],
                sessionId,
                null,
                false,
                false,
                false,
                null),
            nowUtc);

        await WaitUntilAsync(() => ReferenceEquals(gathering.BestResourceIcon, hydratedIcon));
        ReferenceEquals(gathering.BestResourceIcon, hydratedIcon).Should().BeTrue();
        ReferenceEquals(gathering.MostGatheredIcon, hydratedIcon).Should().BeTrue();
        gathering.TopGatheredResources.Should().ContainSingle(x => ReferenceEquals(x.Icon, hydratedIcon));
        gathering.RecentGatherings.Should().ContainSingle(x => ReferenceEquals(x.Icon, hydratedIcon));
        gathering.WoodTab.Rows.Should().ContainSingle(x => ReferenceEquals(x.Icon, hydratedIcon));

        // 2. Crafting & Black Market rows
        var craftingMeta = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase)
        {
            ["T6_MAIN_SWORD"] = new CurrentCraftingItemMetadata(
                UniqueName: "T6_MAIN_SWORD",
                Tier: 6,
                EnchantmentLevel: 0,
                ItemType: ItemCatalogType.Weapon,
                CraftingCategory: "sword",
                Weight: 2.5,
                ItemValue: 1000,
                CraftingRequirements:
                [
                    new CurrentCraftingRequirements(
                        AmountCrafted: "1",
                        CraftResources: [new CurrentCraftResourceRequirement("T6_PLANKS", 16)])
                ]),
            ["T6_PLANKS"] = new CurrentCraftingItemMetadata(
                UniqueName: "T6_PLANKS",
                Tier: 6,
                EnchantmentLevel: 0,
                ItemType: ItemCatalogType.Simple,
                Weight: 0.5,
                ItemValue: 100)
        };
        var crafting = new CraftingPanelViewModel(
            translations,
            fallbackIcon: fallbackIcon,
            itemImageResolver: ResolveByEntry);
        crafting.SetGameData(
            catalog,
            WorldCatalog.Empty,
            CraftingModifierCatalog.Empty,
            HideoutPowerLevelCatalog.Empty,
            craftingMeta);
        crafting.ItemSearchText = "Broadsword";

        await WaitUntilAsync(() => crafting.ItemSearchResults.Any(x => ReferenceEquals(x.Icon, hydratedIcon)));
        crafting.SelectItemSearchResult(crafting.ItemSearchResults[0]);
        await WaitUntilAsync(() => crafting.Resources.Any(x => ReferenceEquals(x.Icon, hydratedIcon)));
        crafting.Resources.Should().ContainSingle(x => ReferenceEquals(x.Icon, hydratedIcon));
        await WaitUntilAsync(() => crafting.BlackMarket.FilteredItems.Any(x => ReferenceEquals(x.Icon, hydratedIcon)));
        crafting.BlackMarket.FilteredItems.Should().OnlyContain(x => ReferenceEquals(x.Icon, hydratedIcon));

        // 3. Storage History container & search rows
        var storage = new StorageHistoryPanelViewModel(
            translations,
            resolveZone: _ => new CurrentStorageZoneMetadata("Caerleon", "0001", CurrentDungeonMapType.Unknown),
            resolveItemMetadata: idx => idx == 203
                ? new CurrentVaultItemMetadata("Master's Broadsword", 6, 0, 1000, 100, 2.5, 50_000)
                : null,
            fallbackItemImage: fallbackIcon,
            resolveItemImageAsync: ResolveByIndex);
        storage.Service.LoadFromDtos(
        [
            new CurrentVaultDto
            {
                Location = "Caerleon",
                MapType = CurrentDungeonMapType.Unknown,
                VaultContainer =
                [
                    new CurrentVaultContainerDto
                    {
                        Guid = Guid.NewGuid(),
                        Name = "Main Tab",
                        LastUpdate = nowUtc,
                        Items = [new CurrentContainerItemDto { ItemIndex = 203, Quantity = 2 }]
                    }
                ]
            }
        ]);
        storage.Refresh();
        storage.SearchText = "Broadsword";
        await WaitUntilAsync(() => storage.ContainerItems.Any(x => ReferenceEquals(x.Icon, hydratedIcon)));
        storage.ContainerItems.Should().ContainSingle(x => ReferenceEquals(x.Icon, hydratedIcon));
        storage.SearchResults.Should().ContainSingle(x => ReferenceEquals(x.Icon, hydratedIcon));

        // 4. Party member equipment slot icons
        var swordSlot = new CurrentPartyItemSlot(203, "T6_MAIN_SWORD", 6, 0, IsWeapon: true);
        var party = new PartyPanelViewModel(
            translations,
            resolveItemSlot: idx => idx == 203 ? swordSlot : null,
            fallbackImage: fallbackIcon,
            resolveItemImageAsync: ResolveByIndex);
        var memberGuid = Guid.NewGuid();
        party.Service.SyncParty(
            [
                new CurrentPartyMemberInput(
                    memberGuid,
                    "TankPlayer",
                    1200,
                    new CurrentPartyEquipment(MainHand: swordSlot))
            ],
            localPlayerGuid: null,
            observedUtc: nowUtc);
        party.Refresh();

        await WaitUntilAsync(() => party.Members.Any(x => ReferenceEquals(x.MainHandIcon, hydratedIcon)));
        party.Members.Should().ContainSingle(x => ReferenceEquals(x.MainHandIcon, hydratedIcon));
    }

    [AvaloniaTest]
    public async Task CachedIcons_ResolveSynchronouslyWithoutFallbackFlash_AcrossPanels()
    {
        var translations = LoadTranslations();
        var fallbackIcon = new StubImage();
        var cachedIcon = new StubImage();
        var asyncIcon = new StubImage();
        var pendingTcs = new TaskCompletionSource<IImage?>(TaskCreationOptions.RunContinuationsAsynchronously);

        var woodEntry = new ItemCatalogEntry(
            201,
            "T6_WOOD",
            new Dictionary<string, string> { ["EN-US"] = "Bloodoak Logs" },
            6,
            0,
            "wood",
            "wood",
            "wood")
        {
            ShopCategory = "resources",
            ShopSubCategory1 = "wood",
            ItemType = ItemCatalogType.Simple
        };
        var plankEntry = new ItemCatalogEntry(
            202,
            "T6_PLANKS",
            new Dictionary<string, string> { ["EN-US"] = "Bloodoak Planks" },
            6,
            0,
            "planks",
            "planks",
            "planks")
        {
            ShopCategory = "resources",
            ShopSubCategory1 = "planks",
            ItemType = ItemCatalogType.Simple
        };
        var swordEntry = new ItemCatalogEntry(
            203,
            "T6_MAIN_SWORD",
            new Dictionary<string, string> { ["EN-US"] = "Master's Broadsword" },
            6,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ShopCategory = "melee",
            ShopSubCategory1 = "sword",
            ItemType = ItemCatalogType.Weapon,
            SlotType = "mainhand"
        };

        var catalog = new ItemCatalog([woodEntry, plankEntry, swordEntry]);
        Task<IImage?> ResolveCachedEntry(ItemCatalogEntry _, CancellationToken __) =>
            Task.FromResult<IImage?>(cachedIcon);
        Task<IImage?> ResolveCachedIndex(int index, CancellationToken __) =>
            Task.FromResult<IImage?>(index > 0 ? cachedIcon : null);

        var nowUtc = new DateTime(2026, 11, 26, 20, 0, 0, DateTimeKind.Utc);

        // 1. Gathering: hero icons & list rows must never flash fallback on refresh
        using var gathering = new GatheringPanelViewModel(
            translations,
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc,
            itemImageResolver: ResolveCachedEntry,
            fallbackIcon: fallbackIcon);
        gathering.SetCatalogs(catalog, WorldCatalog.Empty);
        var gatheringFallbackFlashes = 0;
        gathering.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GatheringPanelViewModel.BestResourceIcon)
                && ReferenceEquals(gathering.BestResourceIcon, fallbackIcon))
            {
                gatheringFallbackFlashes++;
            }

            if (e.PropertyName == nameof(GatheringPanelViewModel.MostGatheredIcon)
                && ReferenceEquals(gathering.MostGatheredIcon, fallbackIcon))
            {
                gatheringFallbackFlashes++;
            }
        };
        gathering.TopGatheredResources.CollectionChanged += (_, _) =>
        {
            foreach (var r in gathering.TopGatheredResources)
            {
                if (ReferenceEquals(r.Icon, fallbackIcon))
                {
                    gatheringFallbackFlashes++;
                }
            }
        };
        gathering.RecentGatherings.CollectionChanged += (_, _) =>
        {
            foreach (var r in gathering.RecentGatherings)
            {
                if (ReferenceEquals(r.Icon, fallbackIcon))
                {
                    gatheringFallbackFlashes++;
                }
            }
        };

        var sessionId = Guid.NewGuid();
        var gRow = new GatheringSessionRow
        {
            Timestamp = nowUtc.AddMinutes(-5).Ticks,
            SessionId = sessionId,
            CharacterName = "Hero",
            UniqueItemName = "T6_WOOD",
            GainedStandardAmount = 10,
            GainedBonusAmount = 2,
            GainedPremiumBonusAmount = 3,
            GainedFame = 120,
            MiningProcesses = 1,
            ClusterIndex = "0001",
            MapType = GatheringMapType.Unknown,
            EstimatedMarketValueInternal = 1_000L * 10_000L,
            HasBeenFished = false
        };
        var gSnap = new GatheringSessionHostSnapshot(
            [gRow],
            [
                new GatheringSessionChoice(null, string.Empty, null, null, false, false),
                new GatheringSessionChoice(sessionId, "Hero", nowUtc.AddMinutes(-10), null, true, false)
            ],
            sessionId,
            null,
            false,
            false,
            false,
            null);
        gathering.ApplyHostSnapshot(gSnap, nowUtc);
        gathering.ApplyHostSnapshot(gSnap, nowUtc.AddSeconds(5));

        gatheringFallbackFlashes.Should().Be(0);
        ReferenceEquals(gathering.BestResourceIcon, cachedIcon).Should().BeTrue();
        ReferenceEquals(gathering.MostGatheredIcon, cachedIcon).Should().BeTrue();
        gathering.TopGatheredResources.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));
        gathering.RecentGatherings.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));
        gathering.WoodTab.Rows.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));

        // 2. Crafting & Black Market: cached icons populated synchronously before collections publish
        var craftingMeta = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase)
        {
            ["T6_MAIN_SWORD"] = new CurrentCraftingItemMetadata(
                UniqueName: "T6_MAIN_SWORD",
                Tier: 6,
                EnchantmentLevel: 0,
                ItemType: ItemCatalogType.Weapon,
                CraftingCategory: "sword",
                Weight: 2.5,
                ItemValue: 1000,
                CraftingRequirements:
                [
                    new CurrentCraftingRequirements(
                        AmountCrafted: "1",
                        CraftResources: [new CurrentCraftResourceRequirement("T6_PLANKS", 16)])
                ]),
            ["T6_PLANKS"] = new CurrentCraftingItemMetadata(
                UniqueName: "T6_PLANKS",
                Tier: 6,
                EnchantmentLevel: 0,
                ItemType: ItemCatalogType.Simple,
                Weight: 0.5,
                ItemValue: 100)
        };
        var crafting = new CraftingPanelViewModel(
            translations,
            fallbackIcon: fallbackIcon,
            itemImageResolver: ResolveCachedEntry);
        crafting.SetGameData(
            catalog,
            WorldCatalog.Empty,
            CraftingModifierCatalog.Empty,
            HideoutPowerLevelCatalog.Empty,
            craftingMeta);
        crafting.BlackMarket.FilteredItems.Should().OnlyContain(x => ReferenceEquals(x.Icon, cachedIcon));

        crafting.ItemSearchText = "Broadsword";
        crafting.ItemSearchResults.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));
        crafting.SelectItemSearchResult(crafting.ItemSearchResults[0]);
        crafting.Resources.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));

        // 3. Storage History: container & search rows populated synchronously before Add
        var storage = new StorageHistoryPanelViewModel(
            translations,
            resolveZone: _ => new CurrentStorageZoneMetadata("Caerleon", "0001", CurrentDungeonMapType.Unknown),
            resolveItemMetadata: idx => idx == 203
                ? new CurrentVaultItemMetadata("Master's Broadsword", 6, 0, 1000, 100, 2.5, 50_000)
                : null,
            fallbackItemImage: fallbackIcon,
            resolveItemImageAsync: ResolveCachedIndex);
        var storageFallbackFlashes = 0;
        storage.ContainerItems.CollectionChanged += (_, _) =>
        {
            foreach (var item in storage.ContainerItems)
            {
                if (ReferenceEquals(item.Icon, fallbackIcon))
                {
                    storageFallbackFlashes++;
                }
            }
        };
        storage.Service.LoadFromDtos(
        [
            new CurrentVaultDto
            {
                Location = "Caerleon",
                MapType = CurrentDungeonMapType.Unknown,
                VaultContainer =
                [
                    new CurrentVaultContainerDto
                    {
                        Guid = Guid.NewGuid(),
                        Name = "Main Tab",
                        LastUpdate = nowUtc,
                        Items = [new CurrentContainerItemDto { ItemIndex = 203, Quantity = 2 }]
                    }
                ]
            }
        ]);
        storage.Refresh();
        storage.SearchText = "Broadsword";

        storageFallbackFlashes.Should().Be(0);
        storage.ContainerItems.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));
        storage.SearchResults.Should().ContainSingle(x => ReferenceEquals(x.Icon, cachedIcon));

        // 4. Party: equipment slot icons populated synchronously on refresh
        var swordSlot = new CurrentPartyItemSlot(203, "T6_MAIN_SWORD", 6, 0, IsWeapon: true);
        var party = new PartyPanelViewModel(
            translations,
            resolveItemSlot: idx => idx == 203 ? swordSlot : null,
            fallbackImage: fallbackIcon,
            resolveItemImageAsync: ResolveCachedIndex);
        party.Service.SyncParty(
            [
                new CurrentPartyMemberInput(
                    Guid.NewGuid(),
                    "TankPlayer",
                    1200,
                    new CurrentPartyEquipment(MainHand: swordSlot))
            ],
            localPlayerGuid: null,
            observedUtc: nowUtc);
        party.Refresh();
        party.Members.Should().ContainSingle(x => ReferenceEquals(x.MainHandIcon, cachedIcon));

        // 5. Item Search & Item Details: cached icons resolve synchronously even when another row is pending
        var itemSearch = new ItemSearchPanelViewModel(
            translations,
            fallbackIcon,
            fixtureMode: null,
            fixtureNow: new DateTimeOffset(nowUtc),
            openItemWindow: _ => Task.CompletedTask,
            resolveImage: (entry, _) => entry.UniqueName == "T6_WOOD"
                ? pendingTcs.Task
                : Task.FromResult<IImage?>(cachedIcon));
        itemSearch.SetCatalog(catalog);

        itemSearch.Rows.Single(x => x.Result.Metadata.UniqueName == "T6_WOOD").Image.Should().BeSameAs(fallbackIcon);
        itemSearch.Rows.Single(x => x.Result.Metadata.UniqueName == "T6_PLANKS").Image.Should().BeSameAs(cachedIcon);
        itemSearch.Rows.Single(x => x.Result.Metadata.UniqueName == "T6_MAIN_SWORD").Image.Should().BeSameAs(cachedIcon);

        var detailsFallbackFlashes = 0;
        itemSearch.ItemDetails.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ItemDetailsPanelViewModel.Icon)
                && ReferenceEquals(itemSearch.ItemDetails.Icon, fallbackIcon))
            {
                detailsFallbackFlashes++;
            }
        };
        itemSearch.ItemDetails.SelectItem(swordEntry);
        detailsFallbackFlashes.Should().Be(0);
        itemSearch.ItemDetails.Icon.Should().BeSameAs(cachedIcon);

        pendingTcs.SetResult(asyncIcon);
        await WaitUntilAsync(() => ReferenceEquals(
            itemSearch.Rows.Single(x => x.Result.Metadata.UniqueName == "T6_WOOD").Image,
            asyncIcon));

        // 6. Player Information avatar: cached avatar resolves synchronously in constructor
        var zeroRegion = new PlayerInformationRegionStatistics(0, 0, 0);
        var profile = new CurrentPlayerInformationProfile(
            new DateTimeOffset(nowUtc),
            AlbionServerLocation.Europe,
            "Europe",
            new PlayerInformationSearchEntry("p1", "Hero", "g1", "Guild", "a1", "Ally", "AVATAR_01", "RING_01", 1000, 100, 10, 0, 0, 0),
            new PlayerInformationDetails(
                "p1",
                "Hero",
                "g1",
                "Guild",
                "a1",
                "Ally",
                "ALY",
                "AVATAR_01",
                "RING_01",
                1000,
                100,
                10,
                new PlayerInformationLifetimeStatistics(
                    zeroRegion,
                    new PlayerInformationGatheringStatistics(
                        zeroRegion,
                        zeroRegion,
                        zeroRegion,
                        zeroRegion,
                        zeroRegion,
                        zeroRegion),
                    zeroRegion,
                    0,
                    null)));
        var card = new PlayerProfileCardViewModel(
            profile,
            translations,
            avatarImageResolver: (_, _) => Task.FromResult<IImage?>(cachedIcon));
        card.AvatarBitmap.Should().BeSameAs(cachedIcon);
        card.AvatarRingBitmap.Should().BeSameAs(cachedIcon);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(15);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private sealed class StubImage : IImage
    {
        public Size Size => new(32, 32);
        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect) { }
    }

    private static DashboardTranslations LoadTranslations()
    {
        var localizationPath = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..", "..", "..", "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(localizationPath);
        return DashboardTranslations.Load(stream, "en-US");
    }
}
