using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Logging;
using StatisticsAnalysisTool.ApplicationCore.LossExplorer;
using WpfCrafting = StatisticsAnalysisTool.Crafting;
using WpfEventLogging = StatisticsAnalysisTool.EventLogging;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentLossExplorerAndLoggingV10Tests
{
    private static readonly TimeZoneInfo UtcTz = TimeZoneInfo.Utc;

    [Test]
    public void LossExplorerCache_WireFormat_InteroperatesWithWpfModels()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var wpfCache = new WpfCrafting.LossExplorerCache
        {
            CreatedUtc = now.AddDays(-2),
            LastSuccessfulSyncUtc = now,
            LastPriceSyncUtc = now.AddHours(-1),
            ObservedDays = [new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26)],
            DailyEventCounts =
            [
                new WpfCrafting.LossExplorerDailyEventCount { Day = new DateOnly(2026, 11, 26), EventCount = 42 }
            ],
            DailyItems =
            [
                new WpfCrafting.LossExplorerDailyItem
                {
                    Day = new DateOnly(2026, 11, 26),
                    ItemUniqueName = "T8_MAIN_AXE@2",
                    QualityLevel = 3,
                    EquipmentQuantity = 6,
                    InventoryQuantity = 2
                }
            ],
            RecentProcessedEvents =
            [
                new WpfCrafting.LossExplorerProcessedEvent { EventId = 90001, TimeStampUtc = now }
            ],
            Items =
            [
                new WpfCrafting.LossExplorerCachedItem
                {
                    ItemUniqueName = "T8_MAIN_AXE@2",
                    QualityLevel = 3,
                    EquipmentQuantity = 3m,
                    InventoryQuantity = 1m,
                    UnitValue = 250_000,
                    HasPrice = true
                }
            ]
        };

        var portable = JsonSerializer.Deserialize<CurrentLossExplorerCache>(
            JsonSerializer.Serialize(wpfCache));
        portable.Should().NotBeNull();
        portable!.ObservedDays.Should().Equal(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26));
        portable.DailyEventCounts.Should().ContainSingle(x => x.EventCount == 42);
        portable.DailyItems.Should().ContainSingle(x => x.ItemUniqueName == "T8_MAIN_AXE@2" && x.EquipmentQuantity == 6);
        portable.RecentProcessedEvents.Should().ContainSingle(x => x.EventId == 90001);
        portable.Items.Should().ContainSingle(x => x.UnitValue == 250_000 && x.HasPrice);

        var roundTrippedWpf = JsonSerializer.Deserialize<WpfCrafting.LossExplorerCache>(
            JsonSerializer.Serialize(portable));
        roundTrippedWpf.Should().NotBeNull();
        roundTrippedWpf!.Items.Should().ContainSingle(x =>
            x.ItemUniqueName == "T8_MAIN_AXE@2"
            && x.EquipmentQuantity == 3m
            && x.UnitValue == 250_000);
    }

    [Test]
    public void LossExplorerHistoryController_Enforces7DayRetention_Deduplicates_AndPreservesCachedPrices()
    {
        var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);
        var cache = CurrentLossExplorerHistoryController.PrepareCache(null, now, UtcTz);

        CurrentLossExplorerHistoryController.ApplyEvents(
            cache,
            [
                // Outside 7-day window (2026-11-19 < 2026-11-20) -> ignored
                new CurrentLossExplorerEvent
                {
                    EventId = 1,
                    TimeStampUtc = now.AddDays(-7),
                    EquipmentItems = [new CurrentLossExplorerEventItem { ItemUniqueName = "T4_OLD", Count = 1, QualityLevel = 1 }]
                },
                new CurrentLossExplorerEvent
                {
                    EventId = 2,
                    TimeStampUtc = now.AddDays(-1),
                    EquipmentItems = [new CurrentLossExplorerEventItem { ItemUniqueName = "T8_MAIN_AXE", Count = 2, QualityLevel = 2 }],
                    InventoryItems = [new CurrentLossExplorerEventItem { ItemUniqueName = "T8_PLANKS", Count = 10, QualityLevel = 1 }]
                },
                // Duplicate EventId -> ignored
                new CurrentLossExplorerEvent
                {
                    EventId = 2,
                    TimeStampUtc = now.AddDays(-1),
                    EquipmentItems = [new CurrentLossExplorerEventItem { ItemUniqueName = "T8_MAIN_AXE", Count = 99, QualityLevel = 2 }]
                },
                new CurrentLossExplorerEvent
                {
                    EventId = 3,
                    TimeStampUtc = now,
                    EquipmentItems = [new CurrentLossExplorerEventItem { ItemUniqueName = "T8_MAIN_AXE", Count = 4, QualityLevel = 2 }]
                }
            ],
            now,
            UtcTz);

        cache.ObservedDays.Should().Equal(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26));
        cache.DailyEventCounts.Sum(x => x.EventCount).Should().Be(2);
        cache.Items.Should().HaveCount(2);

        // 2 observed days: T8_MAIN_AXE total 6 / 2 = 3 per day; T8_PLANKS total 10 / 2 = 5 per day
        var axe = cache.Items.Single(x => x.ItemUniqueName == "T8_MAIN_AXE");
        axe.EquipmentQuantity.Should().Be(3m);
        axe.UnitValue = 500_000;
        axe.HasPrice = true;

        // Applying another event on day 2 preserves previously cached UnitValue & HasPrice
        CurrentLossExplorerHistoryController.ApplyEvents(
            cache,
            [
                new CurrentLossExplorerEvent
                {
                    EventId = 4,
                    TimeStampUtc = now.AddMinutes(5),
                    EquipmentItems = [new CurrentLossExplorerEventItem { ItemUniqueName = "T8_MAIN_AXE", Count = 2, QualityLevel = 2 }]
                }
            ],
            now.AddMinutes(5),
            UtcTz);

        var updatedAxe = cache.Items.Single(x => x.ItemUniqueName == "T8_MAIN_AXE");
        updatedAxe.EquipmentQuantity.Should().Be(4m);
        updatedAxe.UnitValue.Should().Be(500_000);
        updatedAxe.HasPrice.Should().BeTrue();
        CurrentLossExplorerHistoryController.IsValidCache(cache).Should().BeTrue();
    }

    [Test]
    public void LossExplorerQueryService_ClassifiesCraftingItems_SortsByTotalValue_AndFilters()
    {
        var cache = new CurrentLossExplorerCache
        {
            CreatedUtc = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc),
            ObservedDays = [new DateOnly(2026, 11, 26)],
            DailyEventCounts = [new CurrentLossExplorerDailyEventCount { Day = new DateOnly(2026, 11, 26), EventCount = 15 }],
            Items =
            [
                new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = "T8_MAIN_AXE@2",
                    QualityLevel = 3,
                    EquipmentQuantity = 2m,
                    InventoryQuantity = 1m,
                    UnitValue = 400_000,
                    HasPrice = true
                },
                new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = "T8_ARTEFACT_AXE",
                    QualityLevel = 1,
                    EquipmentQuantity = 0m,
                    InventoryQuantity = 3m,
                    UnitValue = 200_000,
                    HasPrice = true
                },
                new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = "T6_PLANKS@1",
                    QualityLevel = 1,
                    EquipmentQuantity = 0m,
                    InventoryQuantity = 50m,
                    UnitValue = 2_000,
                    HasPrice = true
                }
            ]
        };

        CurrentLossExplorerItemMetadata? ResolveMeta(string id) => id switch
        {
            "T8_MAIN_AXE@2" => new("Elder's Battleaxe", "melee", "axe", 8, 2),
            "T8_ARTEFACT_AXE" => new("Elder's Artefact", "artefacts", "other", 8, 0),
            "T6_PLANKS@1" => new("Bloodoak Planks", "crafting", "refinedresources", 6, 1),
            _ => null
        };

        var all = CurrentLossExplorerQueryService.Project(cache, ResolveMeta);
        all.StoredEventCount.Should().Be(15);
        all.EquipmentItems.Should().ContainSingle(x => x.ItemUniqueName == "T8_MAIN_AXE@2" && x.TotalValue == 800_000m);
        all.InventoryItems.Select(x => x.ItemUniqueName).Should().Equal(
            "T8_ARTEFACT_AXE", // 600k
            "T8_MAIN_AXE@2",   // 400k
            "T6_PLANKS@1");    // 100k
        all.CraftingItems.Select(x => x.ItemUniqueName).Should().Equal(
            "T8_ARTEFACT_AXE",
            "T6_PLANKS@1");

        var filtered = CurrentLossExplorerQueryService.Project(
            cache,
            ResolveMeta,
            new CurrentLossExplorerQueryFilter(
                SearchText: "plank",
                ShopCategory: "crafting",
                Tier: 6,
                EnchantmentLevel: 1,
                QualityLevel: 1));
        filtered.EquipmentItems.Should().BeEmpty();
        filtered.InventoryItems.Should().ContainSingle(x => x.ItemUniqueName == "T6_PLANKS@1");
        filtered.CraftingItems.Should().ContainSingle(x => x.ItemUniqueName == "T6_PLANKS@1");
    }

    [Test]
    public async Task LossExplorerService_ParsesApi_Paginates_ComputesMedianPrices_AndPersistsAtomically()
    {
        const string sampleJson = """
        [
          {
            "EventId": 1001,
            "TimeStamp": "2026-11-26T10:00:00Z",
            "Victim": {
              "Equipment": {
                "MainHand": { "Type": "T8_MAIN_AXE", "Count": 1, "Quality": 99 },
                "EmptySlot": null
              },
              "Inventory": [
                { "Type": "T8_PLANKS", "Count": 10, "Quality": 1 },
                { "Type": "", "Count": 5, "Quality": 1 },
                { "Type": "T4_BAG", "Count": 0, "Quality": 2 }
              ]
            }
          }
        ]
        """;

        var parsed = CurrentLossExplorerApiParser.ParseEventsJson(sampleJson);
        parsed.Should().ContainSingle();
        parsed[0].EventId.Should().Be(1001);
        parsed[0].EquipmentItems.Should().ContainSingle(x => x.ItemUniqueName == "T8_MAIN_AXE" && x.QualityLevel == 1);
        parsed[0].InventoryItems.Should().ContainSingle(x => x.ItemUniqueName == "T8_PLANKS" && x.Count == 10);

        CurrentLossExplorerApiParser.BuildEventsPageUrl("https://gameinfo-ams.albiononline.com/", 51, 0)
            .Should().Be("https://gameinfo-ams.albiononline.com/api/gameinfo/events?limit=51&offset=0&sort=recent");
        CurrentLossExplorerApiParser.BuildPricesUrl("https://europe.albion-online-data.com/api/v2", ["T8_MAIN_AXE@1"])
            .Should().Be("https://europe.albion-online-data.com/api/v2/stats/prices/T8_MAIN_AXE%401.json?qualities=1,2,3,4,5");

        // Median market value: prefers SellPriceMin > 0 over BuyPriceMax, averages even counts
        CurrentLossExplorerService.GetMedianMarketValue(
            [
                new CurrentLossExplorerMarketPrice("A", 1, SellPriceMin: 100, BuyPriceMax: 50),
                new CurrentLossExplorerMarketPrice("A", 1, SellPriceMin: 300, BuyPriceMax: 90),
                new CurrentLossExplorerMarketPrice("A", 1, SellPriceMin: 0, BuyPriceMax: 999)
            ]).Should().Be(200UL);

        CurrentLossExplorerService.GetMedianMarketValue(
            [
                new CurrentLossExplorerMarketPrice("A", 1, SellPriceMin: 0, BuyPriceMax: 400),
                new CurrentLossExplorerMarketPrice("A", 1, SellPriceMin: 0, BuyPriceMax: 600),
                new CurrentLossExplorerMarketPrice("A", 1, SellPriceMin: 0, BuyPriceMax: 900)
            ]).Should().Be(600UL);

        var batches = CurrentLossExplorerService.CreatePriceBatches(["ITEM_AAA", "ITEM_BBB", "ITEM_CCC"], maximumLength: 18);
        batches.Should().HaveCount(2);
        batches[0].Should().Equal("ITEM_AAA", "ITEM_BBB");
        batches[1].Should().Equal("ITEM_CCC");

        var root = Path.Combine(Path.GetTempPath(), "sat-loss-explorer-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cachePath = Path.Combine(root, CurrentLossExplorerService.CacheFileName);
            var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
            var source = new FakeLossExplorerDataSource(
                pages: [parsed],
                prices:
                [
                    new CurrentLossExplorerMarketPrice("T8_MAIN_AXE", 1, SellPriceMin: 120_000, BuyPriceMax: 100_000),
                    new CurrentLossExplorerMarketPrice("T8_MAIN_AXE", 1, SellPriceMin: 140_000, BuyPriceMax: 110_000),
                    new CurrentLossExplorerMarketPrice("T8_PLANKS", 1, SellPriceMin: 0, BuyPriceMax: 5_000)
                ]);

            var service = new CurrentLossExplorerService(source, () => now, UtcTz);
            var pagesSeen = 0;
            var batchesSeen = 0;
            var updated = await service.UpdateAsync(
                cache: null,
                cacheFilePath: cachePath,
                eventPageLoaded: p => pagesSeen = p,
                priceBatchLoaded: (b, _) => batchesSeen = b);

            pagesSeen.Should().Be(1);
            batchesSeen.Should().Be(1);
            updated.Items.Single(x => x.ItemUniqueName == "T8_MAIN_AXE").UnitValue.Should().Be(130_000UL);
            updated.Items.Single(x => x.ItemUniqueName == "T8_PLANKS").UnitValue.Should().Be(5_000UL);
            updated.LastPriceSyncUtc.Should().Be(now);

            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(cachePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            var reloaded = await service.LoadCacheAsync(cachePath);
            reloaded.Items.Should().HaveCount(2);
            reloaded.RecentProcessedEvents.Should().ContainSingle(x => x.EventId == 1001);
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
    public void EventLoggingV10_AffiliationFormatter_CombatEvents_And18ColumnCsv_MatchWpf()
    {
        foreach (var (guild, alliance) in new[]
                 {
                     ("", ""),
                     ("  ", "ALLY"),
                     ("GUILD", ""),
                     (" GUILD ", " ALLY ")
                 })
        {
            CurrentPlayerAffiliationFormatter.Format(guild, alliance)
                .Should().Be(WpfEventLogging.PlayerAffiliationFormatter.Format(guild, alliance));
        }

        var ts = new DateTime(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);
        var wpfCombat = new WpfEventLogging.LootLogCombatEvent
        {
            UtcTimestamp = ts,
            DiedName = "VictimOne",
            DiedPlayerGuild = "RedGuild",
            DiedPlayerAlliance = "RED",
            KilledByName = "KillerTwo",
            KilledByGuild = "BlueGuild",
            KilledByAlliance = "BLUE",
            ClusterName = "Astolat"
        };
        var portableCombat = new CurrentLootLogCombatEvent(
            ts, "VictimOne", "RedGuild", "RED", "KillerTwo", "BlueGuild", "BLUE", "Astolat");

        portableCombat.IsForPlayer("victimone").Should().Be(wpfCombat.IsForPlayer("victimone"));
        portableCombat.IsForPlayer("KILLERTWO").Should().Be(wpfCombat.IsForPlayer("KILLERTWO"));
        portableCombat.IsForPlayer("Stranger").Should().Be(wpfCombat.IsForPlayer("Stranger"));

        var lootRows = new[]
        {
            new CurrentLootLogV10Row(
                UtcTimestamp: ts.AddSeconds(-5),
                LootedByAlliance: "BLUE",
                LootedByGuild: "BlueGuild",
                LootedByName: "KillerTwo",
                ItemId: "T8_MAIN_AXE",
                ItemName: "Battleaxe",
                Quantity: 1,
                LootedFromAlliance: "RED",
                LootedFromGuild: "RedGuild",
                LootedFromName: "VictimOne",
                AverageEstMarketValue: 250_000,
                ClusterName: "Astolat")
        };

        var unrelatedCombat = new CurrentLootLogCombatEvent(
            ts.AddSeconds(5), "OtherVictim", "G1", "A1", "OtherKiller", "G2", "A2", "Astolat");

        var playerCsv = CurrentLootLogV10Serializer.CreatePlayerLootLogCsv(
            "KillerTwo",
            lootRows,
            [portableCombat, unrelatedCombat]);

        playerCsv.Should().StartWith(CurrentLootLogV10Serializer.LootLogHeaderV10);
        var parsedRows = CurrentLootLogV10Serializer.ParseLootLogCsv(playerCsv);
        parsedRows.Should().HaveCount(2);
        parsedRows[0].ItemId.Should().Be("T8_MAIN_AXE");
        parsedRows[1].DiedName.Should().Be("VictimOne");
        parsedRows[1].DiedPlayerAlliance.Should().Be("RED");
        parsedRows[1].KilledByAlliance.Should().Be("BLUE");

        // Backward compatibility with legacy 16-column v9.3.13 CSV
        const string legacy16Col =
            "timestamp_utc;looted_by__alliance;looted_by__guild;looted_by__name;item_id;item_name;quantity;looted_from__alliance;looted_from__guild;looted_from__name;died;died_player_guild;killed_by;killed_by_guild;average_est_market_value;cluster\n"
            + "2026-11-26T14:00:00.0000000Z;A;G;Looter;T6_BAG;Bag;1;;;Mob;;;;;10000;Martlock\n";
        var legacyParsed = CurrentLootLogV10Serializer.ParseLootLogCsv(legacy16Col);
        legacyParsed.Should().ContainSingle(x =>
            x.ItemId == "T6_BAG"
            && x.ClusterName == "Martlock"
            && x.DiedPlayerAlliance == string.Empty
            && x.KilledByAlliance == string.Empty);
    }

    private sealed class FakeLossExplorerDataSource(
        IReadOnlyList<IReadOnlyList<CurrentLossExplorerEvent>> pages,
        IReadOnlyList<CurrentLossExplorerMarketPrice> prices) : ICurrentLossExplorerDataSource
    {
        private int _pageIndex;

        public Task<IReadOnlyList<CurrentLossExplorerEvent>?> GetEventsPageAsync(
            int limit,
            int offset,
            CancellationToken cancellationToken)
        {
            if (_pageIndex >= pages.Count)
            {
                return Task.FromResult<IReadOnlyList<CurrentLossExplorerEvent>?>((IReadOnlyList<CurrentLossExplorerEvent>)[]);
            }

            return Task.FromResult<IReadOnlyList<CurrentLossExplorerEvent>?>(pages[_pageIndex++]);
        }

        public Task<IReadOnlyList<CurrentLossExplorerMarketPrice>?> GetPricesAsync(
            IReadOnlyCollection<string> itemUniqueNames,
            CancellationToken cancellationToken)
        {
            var requested = itemUniqueNames.ToHashSet(StringComparer.Ordinal);
            IReadOnlyList<CurrentLossExplorerMarketPrice> matching = prices
                .Where(x => requested.Contains(x.ItemTypeId))
                .ToList();
            return Task.FromResult<IReadOnlyList<CurrentLossExplorerMarketPrice>?>(matching);
        }
    }
}
