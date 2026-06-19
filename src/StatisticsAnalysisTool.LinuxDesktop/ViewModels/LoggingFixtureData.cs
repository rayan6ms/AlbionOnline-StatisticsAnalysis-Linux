using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal static class LoggingFixtureData
{
    private const string LootHeader =
        "timestamp_utc;looted_by__alliance;looted_by__guild;"
        + "looted_by__name;item_id;item_name;quantity;"
        + "looted_from__alliance;looted_from__guild;looted_from__name";

    public static LoggingFeaturePresentation Apply(
        LoggingFeatureAdapter feature,
        string mode,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (mode is not (
                "empty" or "populated" or "gap" or "stats"
                or "comparator-imported" or "comparator-compared"
                or "comparator-filtered" or "comparator-error"
                or "comparator-saved" or "comparator-hover"
                or "comparator-info" or "comparator-many"))
        {
            throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Expected a live or Loot Comparator fixture mode.");
        }

        feature.SetTrackingOptions(new LoggingTrackingOptions(
            true,
            true,
            true,
            true,
            true,
            "Ari"), now);
        feature.SetLoggingFilters(new LoggingFilterOptions(
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            true,
            true), string.Empty, now);
        feature.SetTrackingStatus(
            TrackingSessionStatus.Capturing,
            "Deterministic Logging fixture",
            now);

        if (mode == "empty")
        {
            return feature.Current;
        }

        if (mode.StartsWith("comparator-", StringComparison.Ordinal))
        {
            return ApplyComparator(feature, mode, now);
        }

        var firstSequence = mode == "gap" ? 101L : 1L;
        var events = CreateEvents(firstSequence, now);
        return feature.Apply(new TrackingPacketSnapshot(
            now,
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = now.AddHours(-2),
            LoggingEvents = events,
            LatestLoggingEventSequence = events[^1].Sequence
        }, now);
    }

    private static LoggingFeaturePresentation ApplyComparator(
        LoggingFeatureAdapter feature,
        string mode,
        DateTimeOffset now)
    {
        var lootRows = new List<string>
        {
            LootHeader,
            LootRow(now.AddSeconds(-50), "Alice", "Blue Army",
                "Ari", "Heretic Overseer"),
            LootRow(now.AddSeconds(-40), "Bob", "Red Army",
                "Bri", "Morgana Soldier"),
            LootRow(now.AddSeconds(-30), "Charlie", "Blue Army",
                "Cai", "Bob"),
            LootRow(now.AddSeconds(-20), "Eve", string.Empty,
                string.Empty, "Keeper")
        };
        if (mode == "comparator-many")
        {
            lootRows.AddRange(Enumerable.Range(1, 80).Select(index =>
                LootRow(
                    now.AddMinutes(-index - 2),
                    $"Player {index:000}",
                    index % 2 == 0 ? "Blue Army" : "Red Army",
                    string.Empty,
                    $"Fixture Mob {index:000}")));
        }

        var lootSources = new List<LootComparatorTextSource>
        {
            new(
                "fixture-loot.csv",
                string.Join('\n', lootRows))
        };
        var chestSources = new List<LootComparatorTextSource>
        {
            new(
                "fixture-chest.csv",
                string.Join('\n',
                [
                    "Date,Player,Item,Enchantment,Quality,Amount",
                    ChestRow(now.AddSeconds(-45), "Alice"),
                    ChestRow(now.AddSeconds(-90), "Ghost"),
                    ChestRow(now.AddSeconds(10), "Donor")
                ]))
        };
        if (mode == "comparator-error")
        {
            chestSources.Add(new LootComparatorTextSource(
                "invalid-chest.csv",
                "bad,row"));
        }

        var current = feature.ApplyComparatorFixtureSources(
            lootSources,
            chestSources,
            now);
        if (mode is not ("comparator-imported" or "comparator-error"))
        {
            current = feature.Compare(now);
        }

        if (mode == "comparator-filtered")
        {
            current = feature.SetComparatorFilters(
                current.Comparator.Filters with
                {
                    ShowResolved = false,
                    ShowTier1To3 = false,
                    ShowTier4 = false,
                    ShowTier5 = false
                },
                now);
        }

        if (mode == "comparator-saved")
        {
            current = feature.SaveComparatorFixtureState(
                "Guild chest fixture",
                now);
        }

        return current;
    }

    private static string LootRow(
        DateTimeOffset timestamp,
        string player,
        string guild,
        string alliance,
        string source) =>
        $"{timestamp:O};{alliance};{guild};{player};"
        + "T6_MAIN_SWORD_FIXTURE;Fixture Sword;1;;;" + source;

    private static string ChestRow(
        DateTimeOffset timestamp,
        string player) =>
        $"{timestamp:MM/dd/yyyy HH:mm:ss},{player},Fixture Sword,0,1,1";

    private static TrackingLoggingEvent[] CreateEvents(
        long firstSequence,
        DateTimeOffset now)
    {
        var zone = new TrackingZoneIdentity("1001", string.Empty);
        return
        [
            Base(firstSequence, now.AddSeconds(-25),
                TrackingLoggingEventKind.Fame, zone) with
            {
                TotalValueInternal = 12_769_820_000,
                GainedValueInternal = 15_000_000,
                ZoneValueInternal = 15_000_000,
                PremiumValueInternal = 7_500_000,
                SatchelValueInternal = 2_160_000,
                IsBonusFactorActive = true,
                BonusFactorPercent = 12.5,
                CharacterName = "Ari"
            },
            Base(firstSequence + 1, now.AddSeconds(-20),
                TrackingLoggingEventKind.Silver, zone) with
            {
                ObjectId = 10,
                TargetObjectId = 11,
                GainedValueInternal = 18_427_500,
                GuildTaxInternal = 368_600,
                SilverContractVersion = SilverYieldCalculator.ContractVersion,
                SilverPacketTaxes = new SilverTaxAmounts(368_600, 368_600, 0),
                ClusterTaxInternal = 368_600,
                MultiplierInternal = 20_000,
                IsPremium = true,
                IsLocalPlayerAction = true,
                CharacterName = "Ari"
            },
            Base(firstSequence + 2, now.AddSeconds(-15),
                TrackingLoggingEventKind.FactionStanding, zone) with
            {
                CityFaction = 4,
                GainedValueInternal = 1_875_000,
                PremiumValueInternal = 937_500,
                TotalValueInternal = 2_812_500,
                CharacterName = "Ari"
            },
            Base(firstSequence + 3, now.AddSeconds(-10),
                TrackingLoggingEventKind.FactionPoints, zone) with
            {
                CityFaction = 4,
                GainedValueInternal = 2_800_000,
                TotalValueInternal = 4_200_000,
                CharacterName = "Ari"
            },
            Base(firstSequence + 4, now.AddSeconds(-5),
                TrackingLoggingEventKind.Loot, zone) with
            {
                ItemIndex = 9_101,
                Quantity = 3,
                EstimatedMarketValueInternal = 1_250_000_000,
                IsLootedFromMob = true,
                LootedByParty = true,
                LootedByName = "Ari",
                LootedByGuild = "Blue Army",
                LootedByAlliance = "BLUE",
                LootedFromName = "Heretic Overseer",
                LootedFromGuild = "Red Army",
                LootedFromAlliance = "RED"
            },
            Base(firstSequence + 5, now,
                TrackingLoggingEventKind.Kill, zone) with
            {
                DiedName = "Redblade",
                DiedGuild = "Red Army",
                KilledBy = "Ari",
                KilledByGuild = "Blue Army"
            }
        ];
    }

    private static TrackingLoggingEvent Base(
        long sequence,
        DateTimeOffset observedAt,
        TrackingLoggingEventKind kind,
        TrackingZoneIdentity zone) =>
        new(sequence, observedAt, kind)
        {
            Zone = zone,
            Server = AlbionServerLocation.America
        };
}
