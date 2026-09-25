using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LoggingSessionServiceTests
{
    [Test]
    public void WindowsDefaults_PreserveTrackingAndFilterGates()
    {
        var service = CreateService();

        service.Record(Fame(1, At(1)));
        service.Record(Silver(2, At(2)));
        service.Record(Faction(3, At(3), standing: true, city: 0));
        service.Record(Faction(4, At(4), standing: false, city: 0));
        service.Record(Loot(5, At(5), itemIndex: 1));
        service.Record(Loot(
            6,
            At(6),
            itemIndex: 2,
            fromMob: true));
        var result = service.Record(Kill(7, At(7)));

        result.TrackingOptions.Should().Be(
            LoggingTrackingOptions.WindowsDefaults);
        result.Filters.Should().Be(LoggingFilterOptions.WindowsDefaults);
        result.Notifications.Select(entry => entry.Kind).Should().Equal(
            LoggingNotificationKind.Loot,
            LoggingNotificationKind.FactionStanding);
        result.VisibleNotifications.Should().ContainSingle()
            .Which.Kind.Should().Be(LoggingNotificationKind.Loot);
        result.ExportEntries.Should().ContainSingle();
        result.Statistics.TotalFactionPoints.Should().Be(30);
        result.Statistics.TotalLootValue.Should().Be(250);
    }

    [Test]
    public void Record_ImplementsWindowsValuesDedupFiltersRankingsAndExports()
    {
        var service = CreateService();
        service.SetTrackingOptions(AllTracking("PlayerOne"), At(0));
        service.SetFilters(AllFilters, observedAt: At(0));

        service.Record(Fame(1, At(1)) with
        {
            IsBonusFactorActive = true,
            BonusFactorPercent = 50
        });
        service.Record(Silver(2, At(2)));
        service.Record(Silver(3, At(3)) with
        {
            ObjectId = 200,
            TargetObjectId = 201,
            GainedValueInternal = 2_000_000,
            GuildTaxInternal = 1,
            SilverContractVersion = SilverYieldCalculator.ContractVersion,
            SilverPacketTaxes = new SilverTaxAmounts(1, 1, 0),
            ClusterTaxInternal = 1,
            IsLocalPlayerAction = false,
            IsPartyPlayerAction = true
        });
        service.Record(Faction(4, At(4), standing: true, city: 0));
        service.Record(Faction(5, At(5), standing: false, city: 3));
        service.Record(Loot(6, At(6), itemIndex: 1));
        service.Record(Loot(7, At(7), itemIndex: 1) with
        {
            LootedByName = "Someone else"
        });
        service.Record(Loot(
            8,
            At(8),
            itemIndex: 2,
            quantity: 1,
            lootedBy: "Party",
            lootedFrom: "Mob",
            fromMob: true));
        service.Record(Kill(9, At(9)) with
        {
            DiedName = "Victim",
            KilledBy = "PlayerOne"
        });
        var result = service.Refresh(At(3_601));

        result.Notifications.Should().HaveCount(8);
        result.VisibleNotifications.Should().HaveCount(8);
        result.ExportEntries.Should().HaveCount(3);
        result.TopLooters.Should().Equal(
            new LoggingTopLooter("PlayerOne", 2, 1),
            new LoggingTopLooter("Party", 1, 1));

        var silver = result.Notifications
            .Where(entry => entry.Kind == LoggingNotificationKind.Silver)
            .OrderBy(entry => entry.SourceSequence)
            .Select(entry => entry.Silver!)
            .ToArray();
        silver[0].TotalGainedSilver.Should().Be(81);
        silver[0].ClusterTax.Should().Be(9);
        silver[0].ClusterBonus.Should().BeApproximately(18, 0.0001);
        silver[0].PremiumBonus.Should().BeApproximately(27, 0.0001);
        silver[1].TotalGainedSilver.Should().Be(162);
        silver[1].ClusterTax.Should().Be(18);

        var fame = result.Notifications.Single(entry =>
            entry.Kind == LoggingNotificationKind.Fame).Fame!;
        fame.TotalGainedFame.Should().Be(160);

        var statistics = result.Statistics;
        statistics.SessionDuration.Should().Be(TimeSpan.FromHours(1));
        statistics.TotalLootValue.Should().Be(300);
        statistics.LootValuePerHour.Should().Be(300);
        statistics.TotalFame.Should().Be(160);
        statistics.TotalSilver.Should().Be(243);
        statistics.TotalFactionPoints.Should().Be(70);
        statistics.BestSingleLootValue.Should().Be(125);
        statistics.BestSingleLootName.Should().Be("Fixture Sword");
        statistics.BestSingleLoots[0].Detail.Should().Be("PlayerOne");
        statistics.HighestKillValues.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new LoggingStatisticsEntry(
                1,
                "Victim",
                250)
            {
                Detail = "PlayerOne"
            });
        statistics.HighestLootedValues.Select(entry => entry.Name)
            .Should().Equal("PlayerOne", "Party");
        statistics.MostLootedItems.Select(entry => entry.Value)
            .Should().Equal(1, 1);
        statistics.MostKills.Should().ContainSingle()
            .Which.Name.Should().Be("PlayerOne");
        statistics.MostDeaths.Should().ContainSingle()
            .Which.Name.Should().Be("Victim");

        service.SetFilters(AllFilters with
        {
            ShowEquipmentLoot = false,
            ShowLootFromMob = false
        }, "victim", At(3_602));
        service.Current.VisibleNotifications.Should().ContainSingle()
            .Which.Kind.Should().Be(LoggingNotificationKind.Kill);
        service.SetFilters(AllFilters, "fixture sword", At(3_603));
        service.Current.VisibleNotifications.Should().ContainSingle()
            .Which.Loot!.Category.Should().Be(LoggingLootCategory.Equipment);

        var csv = service.ExportCsv();
        csv.Should().StartWith(
            "timestamp_utc;looted_by__alliance;looted_by__guild;");
        csv.Split(Environment.NewLine).Should().HaveCount(4);
        csv.Should().Contain(";T4_SWORD;Fixture Sword;2;");
        csv.Should().Contain(
            ";Victim;Other Guild;PlayerOne;Guild;;Mardale");

        using var json = JsonDocument.Parse(service.ExportJson(At(4_000)));
        json.RootElement.GetProperty("schema_version").GetInt32()
            .Should().Be(2);
        var entries = json.RootElement.GetProperty("entries");
        entries.GetArrayLength().Should().Be(3);
        entries[0].GetProperty("type").GetString().Should().Be("loot");
        entries[0].GetProperty("loot").GetProperty("item")
            .GetProperty("id").GetString()
            .Should().Be("T4_SWORD");
        entries[2].GetProperty("type").GetString().Should().Be("kill");
        entries[2].GetProperty("cluster").GetString().Should().Be("Mardale");
    }

    [Test]
    public void TrackingOptions_PreserveExactMainCharacterPartyAndMobRules()
    {
        var service = CreateService();
        service.SetTrackingOptions(AllTracking("PlayerOne") with
        {
            TrackPartyLootOnly = true,
            TrackMobLoot = false,
            TrackKills = false
        }, At(0));

        service.Record(Fame(1, At(1)) with { CharacterName = "playerone" });
        service.Record(Fame(2, At(2)) with { CharacterName = string.Empty });
        service.Record(Loot(3, At(3), itemIndex: 1) with
        {
            LootedByParty = false,
            LootedFromParty = false
        });
        service.Record(Loot(4, At(4), itemIndex: 1) with
        {
            LootedByParty = true,
            LootedFromParty = false
        });
        service.Record(Loot(5, At(7), itemIndex: 2, fromMob: true) with
        {
            LootedByParty = true
        });
        var result = service.Record(Kill(6, At(8)));

        result.Notifications.Should().HaveCount(2);
        result.Notifications.Select(entry => entry.Kind).Should().Equal(
            LoggingNotificationKind.Loot,
            LoggingNotificationKind.Fame);
        result.Statistics.TotalFame.Should().Be(160);
    }

    [Test]
    public void Apply_DeduplicatesDetectsGapsAndRebasesOnCaptureRestart()
    {
        var service = CreateService();
        service.SetTrackingOptions(AllTracking(), At(0));
        var capture = At(0);
        var first = Kill(1, At(1));
        var second = Kill(2, At(2));

        service.Apply(Snapshot(At(2), capture, 2, first, second));
        service.Apply(Snapshot(At(3), capture, 2, first, second));
        service.Current.Notifications.Should().HaveCount(2);

        service.Apply(Snapshot(At(4), capture, 4, Kill(4, At(4))));
        service.Current.HasSequenceGap.Should().BeTrue();
        service.Current.LastLoggingEventSequence.Should().Be(4);

        var nextCapture = At(100);
        service.Apply(Snapshot(
            At(101),
            nextCapture,
            1,
            Kill(1, At(101))));
        service.Current.HasSequenceGap.Should().BeFalse();
        service.Current.Notifications.Should().ContainSingle();
        service.Current.LastLoggingEventSequence.Should().Be(1);

        service.Reset(At(102));
        service.Current.Notifications.Should().BeEmpty();
        service.Current.LastLoggingEventSequence.Should().Be(1);
        service.Record(Kill(2, At(103)));
        service.Current.HasSequenceGap.Should().BeFalse();

        var missingRetention = CreateService();
        missingRetention.Apply(Snapshot(At(5), capture, 5));
        missingRetention.Current.HasSequenceGap.Should().BeTrue();
    }

    [Test]
    public void Apply_BoundsNotificationsAndExportsAtWindowsLimits()
    {
        var service = CreateService();
        var events = Enumerable.Range(1, 5_001)
            .Select(sequence => Loot(
                sequence,
                At(sequence * 3),
                itemIndex: 1))
            .ToArray();

        var result = service.Apply(Snapshot(
            At(15_003),
            At(0),
            5_001,
            events));

        result.Notifications.Should().HaveCount(4_000);
        result.Notifications[0].SourceSequence.Should().Be(5_001);
        result.Notifications[^1].SourceSequence.Should().Be(1_002);
        result.ExportEntries.Should().HaveCount(5_000);
        result.ExportEntries[0].ObservedAt.Should().Be(At(6));
    }

    [Test]
    public void HostAndIpcFixture_ProduceEquivalentStateAndExports()
    {
        var host = new LoggingHostSession(At(0));
        var ipc = new LoggingSessionService(At(0));
        Configure(host, At(0));
        Configure(ipc, At(0));
        var sourceEvents = new[]
        {
            Fame(0, At(1)),
            Loot(0, At(2), itemIndex: 1),
            Kill(0, At(3))
        };

        foreach (var loggingEvent in sourceEvents)
        {
            host.Record(loggingEvent);
        }

        var ipcEvents = sourceEvents
            .Select((loggingEvent, index) => loggingEvent with
            {
                Sequence = index + 1
            })
            .ToArray();
        var ipcResult = ipc.Apply(Snapshot(
            At(3),
            At(0),
            3,
            ipcEvents));

        host.Current.Should().BeEquivalentTo(ipcResult);
        host.ExportCsv().Should().Be(ipc.ExportCsv());
        host.ExportJson(At(4)).Should().Be(ipc.ExportJson(At(4)));
    }

    private static LoggingSessionService CreateService()
    {
        var service = new LoggingSessionService(At(0));
        Configure(service, At(0), useWindowsDefaults: true);
        return service;
    }

    private static void Configure(
        LoggingSessionService service,
        DateTimeOffset at,
        bool useWindowsDefaults = false)
    {
        service.SetItemCatalog(ItemCatalogFixture, at);
        service.SetWorldCatalog(WorldCatalogFixture, at);
        service.SetCulture("en-US", at);
        if (!useWindowsDefaults)
        {
            service.SetTrackingOptions(AllTracking(), at);
            service.SetFilters(AllFilters, observedAt: at);
        }
    }

    private static void Configure(LoggingHostSession host, DateTimeOffset at)
    {
        host.SetItemCatalog(ItemCatalogFixture, at);
        host.SetWorldCatalog(WorldCatalogFixture, at);
        host.SetCulture("en-US", at);
        host.SetTrackingOptions(AllTracking(), at);
        host.SetFilters(AllFilters, observedAt: at);
    }

    private static LoggingTrackingOptions AllTracking(
        string mainCharacterName = "")
    {
        return new LoggingTrackingOptions(
            false,
            true,
            true,
            true,
            true,
            mainCharacterName);
    }

    private static LoggingFilterOptions AllFilters { get; } = new(
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true,
        true);

    private static ItemCatalog ItemCatalogFixture { get; } = new(
    [
        new ItemCatalogEntry(
            1,
            "T4_SWORD",
            new Dictionary<string, string> { ["en-US"] = "Fixture Sword" },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Weapon
        },
        new ItemCatalogEntry(
            2,
            "T4_POTION",
            new Dictionary<string, string> { ["en-US"] = "Fixture Potion" },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Consumable
        },
        new ItemCatalogEntry(
            3,
            "T4_TRASH",
            new Dictionary<string, string>(),
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
    ]);

    private static WorldCatalog WorldCatalogFixture { get; } = new(
    [
        new WorldCatalogEntry(
            "T6_ZONE",
            "Mardale",
            "OPENWORLD_BLACK",
            string.Empty,
            string.Empty,
            string.Empty,
            [])
    ]);

    private static TrackingLoggingEvent Fame(long sequence, DateTimeOffset at)
    {
        return Base(sequence, at, TrackingLoggingEventKind.Fame) with
        {
            TotalValueInternal = 10_000_000,
            GainedValueInternal = 1_000_000,
            ZoneValueInternal = 1_000_000,
            PremiumValueInternal = 500_000,
            SatchelValueInternal = 100_000,
            CharacterName = "PlayerOne"
        };
    }

    private static TrackingLoggingEvent Silver(
        long sequence,
        DateTimeOffset at)
    {
        return Base(sequence, at, TrackingLoggingEventKind.Silver) with
        {
            ObjectId = 100,
            TargetObjectId = 101,
            GainedValueInternal = 1_000_000,
            GuildTaxInternal = 100_000,
            SilverContractVersion = SilverYieldCalculator.ContractVersion,
            SilverPacketTaxes = new SilverTaxAmounts(90_000, 100_000, 0),
            ClusterTaxInternal = 90_000,
            MultiplierInternal = 15_000,
            IsPremium = true,
            IsLocalPlayerAction = true,
            CharacterName = "PlayerOne"
        };
    }

    private static TrackingLoggingEvent Faction(
        long sequence,
        DateTimeOffset at,
        bool standing,
        int city)
    {
        return Base(
            sequence,
            at,
            standing
                ? TrackingLoggingEventKind.FactionStanding
                : TrackingLoggingEventKind.FactionPoints) with
        {
            CityFaction = city,
            GainedValueInternal = standing ? 300_000 : 400_000,
            PremiumValueInternal = 150_000,
            TotalValueInternal = 2_000_000,
            CharacterName = "PlayerOne"
        };
    }

    private static TrackingLoggingEvent Loot(
        long sequence,
        DateTimeOffset at,
        int itemIndex,
        int quantity = 2,
        string lootedBy = "PlayerOne",
        string lootedFrom = "Victim",
        bool fromMob = false)
    {
        return Base(sequence, at, TrackingLoggingEventKind.Loot) with
        {
            ItemIndex = itemIndex,
            Quantity = quantity,
            EstimatedMarketValueInternal = itemIndex == 1
                ? 1_250_000
                : 500_000,
            IsLootedFromMob = fromMob,
            LootedByParty = true,
            LootedByName = lootedBy,
            LootedByGuild = "Guild",
            LootedByAlliance = "Alliance",
            LootedFromName = lootedFrom,
            LootedFromGuild = "Other Guild",
            LootedFromAlliance = "Other Alliance"
        };
    }

    private static TrackingLoggingEvent Kill(long sequence, DateTimeOffset at)
    {
        return Base(sequence, at, TrackingLoggingEventKind.Kill) with
        {
            DiedName = "Victim",
            DiedGuild = "Other Guild",
            KilledBy = "PlayerOne",
            KilledByGuild = "Guild"
        };
    }

    private static TrackingLoggingEvent Base(
        long sequence,
        DateTimeOffset at,
        TrackingLoggingEventKind kind)
    {
        return new TrackingLoggingEvent(sequence, at, kind)
        {
            Zone = new TrackingZoneIdentity("T6_ZONE", string.Empty),
            Server = AlbionServerLocation.America
        };
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset createdAt,
        DateTimeOffset captureStartedAt,
        long latestSequence,
        params TrackingLoggingEvent[] events)
    {
        return new TrackingPacketSnapshot(
            createdAt,
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt,
            LoggingEvents = events,
            LatestLoggingEventSequence = latestSequence
        };
    }

    private static DateTimeOffset At(int seconds)
    {
        return new DateTimeOffset(
            2026,
            8,
            1,
            12,
            0,
            0,
            TimeSpan.Zero).AddSeconds(seconds);
    }
}
