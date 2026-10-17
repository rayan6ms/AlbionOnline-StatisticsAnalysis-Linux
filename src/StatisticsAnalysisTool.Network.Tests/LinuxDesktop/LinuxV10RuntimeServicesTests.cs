using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LinuxV10RuntimeServicesTests
{
    [Test]
    public async Task LinuxCombatMetadataService_ExtractsAndCachesDashboardMobCatalog_AlongsideMobCatalog()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-dash-mobs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var mobCachePath = Path.Combine(tempDir, "mobs-modified.json");
            var spellCachePath = Path.Combine(tempDir, "spells.xml");
            var extractor = new StubCombatMetadataExtractor(
                rawMobsJson: """
                {
                  "Mobs": {
                    "Mob": [
                      {
                        "@uniquename": "UNDEAD_SKELETON",
                        "@tier": "6",
                        "@mobtypecategory": "standard",
                        "@faction": "UNDEAD",
                        "@attacktype": "melee",
                        "@hitpointsmax": "1400",
                        "@fame": "850"
                      },
                      {
                        "@uniquename": "KEEPER_AXETHROWER",
                        "@tier": "7",
                        "@mobtypecategory": "veteran",
                        "@faction": "KEEPER",
                        "@attacktype": "ranged",
                        "@hitpointsmax": "2800",
                        "@fame": "1900"
                      }
                    ]
                  }
                }
                """,
                rawSpellsXml: """<spells><activespell uniquename="SPELL_A" /></spells>""");

            var service = new LinuxCombatMetadataService(extractor);
            var refreshed = await service.PrepareAsync(
                mobCatalogOverride: null,
                spellCatalogOverride: null,
                gameFolder: tempDir,
                defaultMobCatalogPath: mobCachePath,
                defaultSpellCatalogPath: spellCachePath);

            refreshed.State.Should().Be(LinuxCombatMetadataState.Refreshed);
            refreshed.MobCatalog.Count.Should().Be(2);
            refreshed.DashboardMobCatalog.Should().NotBeNull();
            refreshed.DashboardMobCatalog!.HasDashboardMetadata.Should().BeTrue();
            refreshed.DashboardMobCatalog.Entries.Should().HaveCount(2);

            var dashboardMobCachePath = Path.Combine(tempDir, "dashboard-mobs.json");
            File.Exists(dashboardMobCachePath).Should().BeTrue();

            // Subsequent cached load restores DashboardMobCatalog from dashboard-mobs.json without re-extracting
            extractor.SetUpToDate();
            var cached = await service.PrepareAsync(
                mobCatalogOverride: null,
                spellCatalogOverride: null,
                gameFolder: tempDir,
                defaultMobCatalogPath: mobCachePath,
                defaultSpellCatalogPath: spellCachePath);

            cached.State.Should().Be(LinuxCombatMetadataState.Current);
            cached.DashboardMobCatalog.Should().NotBeNull();
            cached.DashboardMobCatalog!.Entries.Should().HaveCount(2);
            cached.DashboardMobCatalog.Entries[1].UniqueName.Should().Be("KEEPER_AXETHROWER");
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
    public async Task GatheringPanelViewModel_BindsWitnessedCurrentGatheringPriceTimeline_AndPersistsRecovery()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-gather-timeline-{Guid.NewGuid():N}");
        var gatheringDir = Path.Combine(tempDir, "Gathering");
        var userDataRoot = Path.Combine(tempDir, "UserData-v10");
        Directory.CreateDirectory(tempDir);
        try
        {
            var nowUtc = new DateTime(2026, 11, 26, 19, 0, 0, DateTimeKind.Utc);
            var catalog = new ItemCatalog(
            [
                new ItemCatalogEntry(
                    201,
                    "T6_WOOD",
                    new Dictionary<string, string> { ["EN-US"] = "Master's Bloodoak Logs" },
                    6,
                    0,
                    string.Empty,
                    "wood",
                    "wood")
            ]);

            using (var panel = new GatheringPanelViewModel(
                       LoadTranslations(),
                       utcNow: () => nowUtc,
                       timeZone: TimeZoneInfo.Utc))
            {
                panel.SetCatalogs(catalog, WorldCatalog.Empty);
                await panel.InitializeHostAsync(AlbionServerLocation.America, gatheringDir, userDataRoot);
                panel.HasActivePriceTimeline.Should().BeTrue();

                await panel.SaveDurableStateAsync(nowUtc);
            }

            var timelineFile = Path.Combine(userDataRoot, "UserData-AMERICA", "gathering-price-timeline-v1.json");
            File.Exists(timelineFile).Should().BeTrue();

            using var reloaded = new GatheringPanelViewModel(
                LoadTranslations(),
                utcNow: () => nowUtc,
                timeZone: TimeZoneInfo.Utc);
            reloaded.SetCatalogs(catalog, WorldCatalog.Empty);
            await reloaded.InitializeHostAsync(AlbionServerLocation.America, gatheringDir, userDataRoot);
            reloaded.HasActivePriceTimeline.Should().BeTrue();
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
    public async Task LinuxBackgroundRuntimeService_ExecutesGlobalSave_LossExplorer_And_AlertPoll_WithSoundTrigger()
    {
        var nowUtc = new DateTime(2026, 11, 26, 19, 30, 0, DateTimeKind.Utc);
        var savedFeatures = new List<TrackingSaveFeature>();
        var settingsSaved = 0;
        var favoritesSaved = 0;
        var lossRefreshes = 0;
        var soundPlayed = 0;

        var participants = GlobalSaveFanOut.TrackingOrder.ToDictionary(
            feature => feature,
            feature => new GlobalSaveParticipant(
                Save: (_, _) => { savedFeatures.Add(feature); return Task.CompletedTask; },
                Quiesce: _ => Task.CompletedTask,
                Stop: (_, _) => { savedFeatures.Add(feature); return Task.CompletedTask; }));

        var coordinator = new GlobalSaveCoordinator(
            participants,
            new GlobalSaveServices(
                SaveSettings: _ => { settingsSaved++; return Task.CompletedTask; },
                IsUserDataAvailable: () => true,
                SaveFavorites: _ => { favoritesSaved++; return Task.CompletedTask; },
                NotifySaved: () => { },
                LogMissingService: _ => { }));

        var catalog = new ItemCatalog(
        [
            new ItemCatalogEntry(
                101,
                "T8_2H_CLAYMORE@2",
                new Dictionary<string, string> { ["EN-US"] = "Elder's Claymore" },
                8,
                2,
                string.Empty,
                "sword",
                string.Empty)
        ]);

        var detailsPanel = new ItemDetailsPanelViewModel(
            LoadTranslations(),
            fallbackIcon: null,
            clock: () => new DateTimeOffset(nowUtc),
            priceFetcher: (uniqueName, _, _) => Task.FromResult<IReadOnlyList<ItemWindowMarketPrice>>(
            [
                new ItemWindowMarketPrice(
                    ItemTypeId: uniqueName,
                    City: "Caerleon",
                    QualityLevel: 1,
                    SellPriceMin: 150_000,
                    SellPriceMinDate: nowUtc.AddMinutes(-2),
                    SellPriceMax: 160_000,
                    SellPriceMaxDate: nowUtc.AddMinutes(-2),
                    BuyPriceMin: 135_000,
                    BuyPriceMinDate: nowUtc.AddMinutes(-2),
                    BuyPriceMax: 140_000,
                    BuyPriceMaxDate: nowUtc.AddMinutes(-2))
            ]));
        detailsPanel.SetCatalog(catalog);
        detailsPanel.SelectItem(catalog.Entries[0]);
        detailsPanel.AlertTriggered += ev =>
        {
            if (ev.PlaySound)
            {
                soundPlayed++;
            }
        };
        detailsPanel.IsAlertSoundEnabled = true;
        detailsPanel.PriceAlertThresholdText = "200000";
        detailsPanel.TogglePriceAlert().Should().Be(CurrentAlertActivationResult.Success);

        using var runtime = new LinuxBackgroundRuntimeService(
            globalSave: (utc, ct) => coordinator.SaveAsync(utc, ct),
            lossExplorerRefresh: _ => { lossRefreshes++; return Task.CompletedTask; },
            alertPoll: async ct => (await detailsPanel.EvaluateAllActiveAlertsAsync(ct)).Count,
            utcNow: () => nowUtc);

        var saveOutcome = await runtime.RunGlobalSaveTickAsync();
        await runtime.RunLossExplorerTickAsync();
        var triggeredCount = await runtime.RunAlertPollTickAsync();

        saveOutcome.Should().Be(GlobalSaveOutcome.Completed);
        savedFeatures.Should().HaveCount(GlobalSaveFanOut.TrackingOrder.Count);
        settingsSaved.Should().Be(1);
        favoritesSaved.Should().Be(1);
        lossRefreshes.Should().Be(1);
        triggeredCount.Should().Be(1);
        soundPlayed.Should().Be(1);
        runtime.CompletedGlobalSaveTicks.Should().Be(1);
        runtime.CompletedLossExplorerTicks.Should().Be(1);
        runtime.CompletedAlertPollTicks.Should().Be(1);
        runtime.TotalTriggeredAlerts.Should().Be(1);

        var stopOutcome = await coordinator.StopAsync(nowUtc.AddSeconds(5));
        stopOutcome.Should().Be(GlobalSaveOutcome.Completed);
        coordinator.Status.Should().Be(GlobalSaveStatus.Stopped);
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

    private sealed class StubCombatMetadataExtractor(string rawMobsJson, string rawSpellsXml) : ICombatMetadataExtractor
    {
        private bool _sourceNewer = true;

        public void SetUpToDate() => _sourceNewer = false;

        public bool IsMobSourceNewer(string catalogPath, string gameFolder) => _sourceNewer;

        public bool IsSpellSourceNewer(string catalogPath, string gameFolder) => _sourceNewer;

        public async Task ExtractAsync(string gameFolder, string? mobOutputPath, string? spellOutputPath)
        {
            if (!string.IsNullOrWhiteSpace(mobOutputPath))
            {
                await File.WriteAllTextAsync(mobOutputPath, rawMobsJson).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(spellOutputPath))
            {
                await File.WriteAllTextAsync(spellOutputPath, rawSpellsXml).ConfigureAwait(false);
            }
        }
    }
}
