using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LoggingPanelViewModelTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 2, 12, 34, 56, TimeSpan.Zero);

    [Test]
    public void Projection_FormatsAllWindowsNotificationKindsAndKeepsEventValue()
    {
        var notifications = new[]
        {
            Notification(1, LoggingNotificationKind.Fame) with
            {
                Fame = new LoggingFameDetails(
                    12_345, 1_234, 900, 450, 116, true, 25)
            },
            Notification(2, LoggingNotificationKind.Silver) with
            {
                Silver = new LoggingSilverDetails(
                    2_345, 15, 50, 2, true)
            },
            Notification(3, LoggingNotificationKind.FactionStanding) with
            {
                Faction = new LoggingFactionDetails(4, 120, 60, 180)
            },
            Notification(4, LoggingNotificationKind.FactionPoints) with
            {
                Faction = new LoggingFactionDetails(4, 240, 120, 360)
            },
            Notification(5, LoggingNotificationKind.Loot) with
            {
                Loot = LootDetails(3, unitValue: 2_500)
            },
            Notification(6, LoggingNotificationKind.Kill) with
            {
                Kill = new LoggingKillDetails(
                    "Defeated", "Red", "Winner", "Blue")
            }
        };
        var session = Session(notifications, LoggingStatisticsSnapshot.Empty);
        var panel = CreatePanel(_ => 999_999);

        var presentation = panel.CreatePresentation(Source(session));

        presentation.Notifications.Select(row => row.Kind).Should().Equal(
            LoggingNotificationKind.Fame,
            LoggingNotificationKind.Silver,
            LoggingNotificationKind.FactionStanding,
            LoggingNotificationKind.FactionPoints,
            LoggingNotificationKind.Loot,
            LoggingNotificationKind.Kill);
        presentation.Notifications[0].Time.Should().Be(
            $"[{Now.LocalDateTime:hh:mm:ss}]");
        presentation.Notifications[0].ClusterText.Should().Be("[Mardale]");
        presentation.Notifications[0].Fame!.TotalGainedFame
            .Should().Be("1,234");
        presentation.Notifications[1].Silver!.IsPremium.Should().BeTrue();
        presentation.Notifications[1].Silver!.TotalGainedSilver
            .Should().Be("2,345.00");
        presentation.Notifications[2].Faction!.GainedPoints
            .Should().Be("120.00");
        presentation.Notifications[3].Faction!.TotalPoints
            .Should().Be("360");
        presentation.Notifications[4].Loot!.TierLevel.Should().Be("T6.2");
        presentation.Notifications[4].Loot!.QuantityText.Should().Be("3");
        presentation.Notifications[4].Loot!.UnitEstimatedMarketValue
            .Should().Be(2_500);
        presentation.Notifications[4].Loot!.EstimatedMarketValue
            .Should().Be("7.5K (each 2.5K)");
        presentation.Notifications[5].Kill!.KilledBy.Should().Be("Winner");
    }

    [TestCase("empty", "Empty", 0)]
    [TestCase("populated", "Populated", 6)]
    [TestCase("gap", "Gap", 6)]
    [TestCase("stats", "Populated", 6)]
    public void FixtureModes_DriveTheRealAdapterAndRemainDeterministic(
        string fixture,
        string expectedState,
        int expectedNotifications)
    {
        var panel = CreatePanel();

        panel.ApplyFixture(fixture, Now);
        panel.Refresh();

        panel.IsFixture.Should().BeTrue();
        panel.Current.SessionState.ToString().Should().Be(expectedState);
        panel.Current.Notifications.Should().HaveCount(expectedNotifications);
        panel.InitialContentTabIndex.Should().Be(fixture == "stats" ? 1 : 0);
        panel.Current.HasSequenceGap.Should().Be(fixture == "gap");
    }

    [TestCase("comparator-imported", "Imported", false, false)]
    [TestCase("comparator-compared", "Compared", true, false)]
    [TestCase("comparator-filtered", "Filtered", true, false)]
    [TestCase("comparator-error", "Error", false, true)]
    [TestCase("comparator-hover", "Compared", true, false)]
    [TestCase("comparator-info", "Compared", true, false)]
    [TestCase("comparator-many", "Compared", true, false)]
    public void ComparatorFixtures_DriveTheSharedAdapterState(
        string fixture,
        string expectedState,
        bool hasCompared,
        bool hasErrors)
    {
        var panel = CreatePanel(name => name == "T6_MAIN_SWORD_FIXTURE"
            ? 25_000
            : 0);

        panel.ApplyFixture(fixture, Now);

        panel.InitialTopTabIndex.Should().Be(1);
        panel.Current.ComparatorState.ToString().Should().Be(expectedState);
        panel.Current.Source.Comparator.HasCompared.Should().Be(hasCompared);
        panel.Current.HasErrors.Should().Be(hasErrors);
        panel.Current.ComparatorPlayers.Should().NotBeEmpty();
        panel.IsComparatorInfoVisible.Should().Be(fixture == "comparator-info");
        if (hasCompared)
        {
            var items = panel.Current.ComparatorPlayers
                .SelectMany(player => player.Items)
                .ToArray();
            items.Select(item => item.Status)
                .Should().Contain([
                    LootComparatorItemStatus.Resolved,
                    LootComparatorItemStatus.Lost,
                    LootComparatorItemStatus.Donated,
                    LootComparatorItemStatus.Unknown,
                    LootComparatorItemStatus.Ignored
                ]);
            items.Single(item => item.Status == LootComparatorItemStatus.Resolved)
                .Should().Match<LootComparatorItemViewModel>(item =>
                    item.OverlayColor == "#22BF57"
                    && item.OverlayOpacity == 0.4);
            items.Single(item => item.Status == LootComparatorItemStatus.Donated)
                .Should().Match<LootComparatorItemViewModel>(item =>
                    item.OverlayColor == "#2280BF"
                    && item.OverlayOpacity == 0.5);
            items.Single(item => item.Status == LootComparatorItemStatus.Lost)
                .Should().Match<LootComparatorItemViewModel>(item =>
                    item.OverlayColor == "#444F5A"
                    && item.OverlayOpacity == 0.6);
            items.First(item => item.Status == LootComparatorItemStatus.Unknown)
                .Should().Match<LootComparatorItemViewModel>(item =>
                    item.OverlayColor == "#E23B3E"
                    && item.OverlayOpacity == 0.4);
            items.Single(item => item.Status == LootComparatorItemStatus.Ignored)
                .Should().Match<LootComparatorItemViewModel>(item =>
                    item.OverlayColor == "#444F5A"
                    && item.OverlayOpacity == 0.6);
            if (fixture == "comparator-hover")
            {
                items.Single(item => item.Status == LootComparatorItemStatus.Resolved)
                    .ShowOverlay.Should().BeFalse();
            }
        }
    }

    [Test]
    public void ComparatorBindings_FilterRemoveAndClearThroughTheAdapter()
    {
        var panel = CreatePanel();
        panel.ApplyFixture("comparator-compared", Now);
        var initialPlayers = panel.Current.ComparatorPlayers.Count;

        panel.Current.StatusFilters[1].IsSelected = false;

        panel.Current.Source.Comparator.Filters.ShowResolved.Should().BeFalse();
        panel.Current.ComparatorState.Should().Be(
            LootComparatorPresentationState.Filtered);

        var player = panel.Current.ComparatorPlayers.First().PlayerName;
        panel.RemovePlayer(player);
        panel.Current.ComparatorPlayers.Should().HaveCount(initialPlayers - 1);

        panel.ClearChestLogs();
        panel.Current.Source.Comparator.ChestLogEntries.Should().BeEmpty();
        panel.ClearLootLogs();
        panel.Current.ComparatorPlayers.Should().BeEmpty();
        panel.Current.ComparatorState.Should().Be(
            LootComparatorPresentationState.Empty);
    }

    [Test]
    public async Task SavedFixtureAndCommands_UseTheRealPrivateStateStore()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"logging-panel-state-{Guid.NewGuid():N}");
        try
        {
            var confirmation = new TestConfirmationHost { Result = true };
            var adapter = new LoggingFeatureAdapter(
                new LoggingHostServices(
                    new TestFilePicker(),
                    new Utf8LoggingTextFileStore(),
                    confirmation,
                    TestClipboardHost.Instance,
                    new LocalizedLoggingHostText(key => key)),
                Now,
                new LootComparatorStateStore(directory));
            adapter.SetMetadata(FixtureCatalog, FixtureWorld, "en-US", Now);
            var panel = new LoggingPanelViewModel(
                adapter,
                LoadTranslations(),
                ResolveFixtureItem,
                _ => 0);

            panel.ApplyFixture("comparator-saved", Now);
            panel.Current.StoredStates.Should().ContainSingle();
            panel.SelectedStoredState.Should().NotBeNull();

            panel.ClearChestLogs();
            panel.ClearLootLogs();
            await panel.LoadSelectedStateAsync();
            panel.Current.ComparatorPlayers.Should().NotBeEmpty();

            await panel.DeleteSelectedStateAsync();
            panel.Current.StoredStates.Should().BeEmpty();
            confirmation.Requests.Should().Contain(request =>
                request.Kind == LoggingConfirmationKind.DeleteComparatorState);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Test]
    public void Projection_PreservesWindowsStatisticsOrderAndColors()
    {
        var ranked = new[]
        {
            new LoggingStatisticsEntry(1, "Fixture", 12_345)
            {
                Detail = "detail",
                ItemIndex = 42,
                UniqueName = "T6_MAIN_SWORD"
            }
        };
        var statistics = new LoggingStatisticsSnapshot(
            true,
            TimeSpan.FromHours(2),
            123_400,
            61_700,
            20_000,
            10_000,
            8_000,
            4_000,
            600,
            300,
            12_345,
            "Fixture",
            "detail",
            ranked,
            ranked,
            ranked,
            ranked,
            ranked,
            ranked);
        var panel = CreatePanel();

        var result = panel.CreatePresentation(
            Source(Session([], statistics))).Statistics;

        result.HasData.Should().BeTrue();
        result.TotalLootValue.Should().Be("123.4K");
        result.LootValuePerHour.Should().Be("61.7K/h");
        result.Sections.Select(section => section.Kind).Should().Equal(
            LoggingStatisticsSectionKind.LootSummary,
            LoggingStatisticsSectionKind.BestSingleLoot,
            LoggingStatisticsSectionKind.HighestKillValue,
            LoggingStatisticsSectionKind.HighestLootedValue,
            LoggingStatisticsSectionKind.MostLootedItems,
            LoggingStatisticsSectionKind.MostKills,
            LoggingStatisticsSectionKind.MostDeaths);
        result.Sections.Select(section => section.AccentColor).Should().Equal(
            "#EBA50F",
            "#EBA50F",
            "#B7B7B7",
            "#35DB6C",
            "#63B0E3",
            "#FC6163",
            "#FA7548");
        result.Sections.Skip(1).Should().OnlyContain(section =>
            section.Entries.Single().Value == "12.35K");
    }

    [Test]
    public void Refresh_ReprojectsTheAdapterAndNotifiesTheDesktopBinding()
    {
        var adapter = new LoggingFeatureAdapter(
            LoggingHostServices.CreateDormant(key => key),
            Now);
        var panel = new LoggingPanelViewModel(
            adapter,
            LoadTranslations(),
            _ => null,
            _ => 0);
        var changedProperties = new List<string?>();
        panel.PropertyChanged += (_, args) =>
            changedProperties.Add(args.PropertyName);

        adapter.SetTrackingStatus(
            TrackingSessionStatus.Capturing,
            "Live capture",
            Now.AddSeconds(1));
        panel.Refresh();

        panel.Current.TrackingStatus.Should().Be(
            TrackingSessionStatus.Capturing);
        panel.Current.TrackingMessage.Should().Be("Live capture");
        changedProperties.Should().Contain("Current");
        changedProperties.Should().Contain("SearchText");
    }

    [Test]
    public void Projection_MapsComparatorFiltersStatesErrorsAndCurrentValues()
    {
        var items = new[]
        {
            ComparatorItem(
                "T6_MAIN_SWORD", 2, LootComparatorItemStatus.Resolved),
            ComparatorItem(
                "T4_BAG", 1, LootComparatorItemStatus.Unknown) with
            {
                IsVisible = false
            }
        };
        var filters = new LootComparatorFilterOptions(
            true, true, false, true,
            true, true, true, true, true, false,
            true, true, true, true, true, true, true, true);
        var comparator = new LootComparatorSnapshot(
            [new LootComparatorPlayerSnapshot(
                "Player", "Guild", "Alliance", items, true)],
            [new LootComparatorGuildFilter("Guild", true),
                new LootComparatorGuildFilter("Other", false)],
            [new LootComparatorChestLogEntry(
                Now, "Player", "Sword", 2, 1, 2)],
            filters,
            3,
            2,
            true,
            Now);
        var selected = new LootComparatorStoredState(
            "Raid", Now, "/tmp/raid", "/tmp/raid/chest.csv",
            "/tmp/raid/loot.csv", 4, 7);
        var panel = CreatePanel(name => name == "T6_MAIN_SWORD" ? 1_000 : 500);
        var source = Source(
            Session([], LoggingStatisticsSnapshot.Empty),
            comparator,
            errors:
            [
                new LoggingFeatureError(
                    LoggingFeatureErrorKind.FileRead,
                    "bad.csv",
                    "Could not read bad.csv")
            ],
            storedStates: [selected],
            selectedStoredState: selected);

        var result = panel.CreatePresentation(source);

        result.ComparatorState.Should().Be(LootComparatorPresentationState.Compared);
        result.ComparatorPlayers.Should().ContainSingle();
        var player = result.ComparatorPlayers.Single();
        player.DisplayName.Should().Be("Player (Guild, Alliance)");
        player.TotalEstimatedMarketValue.Should().Be(2_500);
        player.TotalEstimatedMarketValueText.Should().Be("2.5K");
        player.VisibleItems.Should().ContainSingle();
        player.Items[0].OverlayColor.Should().Be("#22BF57");
        player.Items[0].OverlayOpacity.Should().Be(0.4);
        player.Items[1].OverlayColor.Should().Be("#E23B3E");
        result.StatusFilterSummary.Should().Be("Status: 3 selected");
        result.TierFilterSummary.Should().Be("Tier: 5 selected");
        result.TypeFilterSummary.Should().Be("Type: All");
        result.GuildFilterSummary.Should().Be("Guild: 1 selected");
        result.ComparatorLogCountSummary.Should().Be(
            "2 chest files | 3 loot log files");
        result.StoredStates.Should().ContainSingle();
        result.SelectedStoredState!.DirectoryPath.Should().Be("/tmp/raid");
        result.ErrorText.Should().Be("Could not read bad.csv");
        result.CanCompare.Should().BeTrue();
        result.CanSaveState.Should().BeTrue();
        result.CanLoadState.Should().BeTrue();
        result.CanDeleteState.Should().BeTrue();
    }

    [Test]
    public void LiveBindings_SearchFiltersTrackingAndPersistThroughTheAdapter()
    {
        var saved = new List<(LoggingTrackingOptions Tracking,
            LoggingFilterOptions Filters)>();
        var adapter = CreateFixtureAdapter();
        var panel = new LoggingPanelViewModel(
            adapter,
            LoadTranslations(),
            ResolveFixtureItem,
            _ => 0,
            saveSettings: (tracking, filters) =>
                saved.Add((tracking, filters)));
        panel.ApplyFixture("populated", Now);

        panel.SearchText = "Redblade";

        panel.Current.Notifications.Should().ContainSingle()
            .Which.Kind.Should().Be(LoggingNotificationKind.Kill);
        panel.Current.NotificationFilters.Single(option =>
                option.Name == "Show kills")
            .IsSelected = false;
        panel.Current.Notifications.Should().BeEmpty();
        panel.Current.Source.Session.Filters.ShowKills.Should().BeFalse();

        panel.Current.TrackingFilters[2].IsSelected = false;
        panel.Current.Source.Session.TrackingOptions.TrackFame.Should().BeFalse();
        saved.Should().HaveCount(2);
        saved[^1].Tracking.TrackFame.Should().BeFalse();
        saved[^1].Filters.ShowKills.Should().BeFalse();
    }

    [Test]
    public async Task LiveCommands_ConfirmResetExportBothFormatsAndProjectErrors()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"logging-panel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var picker = new TestFilePicker
            {
                ExportPath = Path.Combine(directory, "logging.csv")
            };
            var confirmation = new TestConfirmationHost { Result = false };
            var adapter = CreateFixtureAdapter(picker, confirmation);
            var panel = new LoggingPanelViewModel(
                adapter,
                LoadTranslations(),
                ResolveFixtureItem,
                _ => 0);
            panel.ApplyFixture("populated", Now);

            await panel.ResetAsync();
            panel.Current.Notifications.Should().HaveCount(6);

            await panel.ExportCsvAsync();
            (await File.ReadAllTextAsync(picker.ExportPath!)).Should()
                .Contain("timestamp_utc;looted_by__alliance");

            picker.ExportPath = Path.Combine(directory, "logging.json");
            await panel.ExportJsonAsync();
            (await File.ReadAllTextAsync(picker.ExportPath)).Should()
                .Contain("\"schema_version\": 2");

            picker.Failure = new InvalidOperationException(
                "fixture picker failed");
            await panel.ExportCsvAsync();
            panel.Current.HasErrors.Should().BeTrue();
            panel.Current.ErrorText.Should().Contain("fixture picker failed");

            picker.Failure = null;
            confirmation.Result = true;
            await panel.ResetAsync();
            panel.Current.Notifications.Should().BeEmpty();
            confirmation.Requests.Should().HaveCount(2);
            confirmation.Requests[^1].Kind.Should().Be(
                LoggingConfirmationKind.ResetNotifications);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static LoggingPanelViewModel CreatePanel(
        Func<string, long>? estimatedValueResolver = null)
    {
        var adapter = new LoggingFeatureAdapter(
            LoggingHostServices.CreateDormant(key => key),
            Now);
        adapter.SetMetadata(FixtureCatalog, FixtureWorld, "en-US", Now);
        return new LoggingPanelViewModel(
            adapter,
            LoadTranslations(),
            index => FixtureCatalog.TryGet(index, out var item) ? item : null,
            estimatedValueResolver ?? (_ => 0));
    }

    private static LoggingFeatureAdapter CreateFixtureAdapter(
        TestFilePicker? picker = null,
        TestConfirmationHost? confirmation = null)
    {
        var adapter = new LoggingFeatureAdapter(new LoggingHostServices(
            picker ?? new TestFilePicker(),
            new Utf8LoggingTextFileStore(),
            confirmation ?? new TestConfirmationHost(),
            TestClipboardHost.Instance,
            new LocalizedLoggingHostText(key => key)), Now);
        adapter.SetMetadata(FixtureCatalog, FixtureWorld, "en-US", Now);
        return adapter;
    }

    private static ItemCatalogEntry? ResolveFixtureItem(int index) =>
        FixtureCatalog.TryGet(index, out var item) ? item : null;

    private static ItemCatalog FixtureCatalog { get; } = new(
    [
        new ItemCatalogEntry(
            42,
            "T6_MAIN_SWORD@2",
            new Dictionary<string, string> { ["en-US"] = "Fixture Sword" },
            6,
            2,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Weapon
        },
        new ItemCatalogEntry(
            9_101,
            "T6_MAIN_SWORD_FIXTURE",
            new Dictionary<string, string> { ["en-US"] = "Fixture Sword" },
            6,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ShopCategory = "weapons",
            ItemType = ItemCatalogType.Weapon
        }
    ]);

    private static WorldCatalog FixtureWorld { get; } = new(
    [
        new WorldCatalogEntry(
            "1001",
            "Mardale",
            "OPENWORLD_RED",
            "Level01",
            "true",
            "STANDARD",
            [])
    ]);

    private static LoggingFeaturePresentation Source(
        LoggingSessionSnapshot session,
        LootComparatorSnapshot? comparator = null,
        IReadOnlyList<LoggingFeatureError>? errors = null,
        IReadOnlyList<LootComparatorStoredState>? storedStates = null,
        LootComparatorStoredState? selectedStoredState = null)
    {
        comparator ??= LootComparatorSnapshot.Empty(Now);
        return new LoggingFeaturePresentation(
            session,
            comparator,
            session.HasSequenceGap
                ? LoggingSessionPresentationState.Gap
                : session.Notifications.Count > 0
                    ? LoggingSessionPresentationState.Populated
                    : LoggingSessionPresentationState.Empty,
            comparator.HasCompared
                ? LootComparatorPresentationState.Compared
                : LootComparatorPresentationState.Empty,
            TrackingSessionStatus.Capturing,
            "Capturing",
            false,
            errors ?? [],
            storedStates ?? [],
            selectedStoredState,
            Now);
    }

    private static LoggingSessionSnapshot Session(
        IReadOnlyList<LoggingNotificationSnapshot> notifications,
        LoggingStatisticsSnapshot statistics)
    {
        return new LoggingSessionSnapshot(
            notifications,
            notifications,
            [],
            [],
            statistics,
            new LoggingTrackingOptions(true, true, false, true, true, "Main"),
            new LoggingFilterOptions(
                true, true, true, true, false, true, false, true, true),
            string.Empty,
            false,
            notifications.LastOrDefault()?.SourceSequence,
            Now);
    }

    private static LoggingNotificationSnapshot Notification(
        long sequence,
        LoggingNotificationKind kind) =>
        new(sequence, Now, kind, "Mardale");

    private static LoggingLootDetails LootDetails(int quantity, long unitValue) =>
        new(
            42,
            "T6_MAIN_SWORD@2",
            "Fixture Sword",
            6,
            2,
            LoggingLootCategory.Equipment,
            quantity,
            unitValue,
            true,
            "Player",
            "Guild",
            "Alliance",
            "Mob",
            string.Empty,
            string.Empty);

    private static LootComparatorItemSnapshot ComparatorItem(
        string uniqueName,
        int quantity,
        LootComparatorItemStatus status) =>
        new(
            Now,
            uniqueName == "T6_MAIN_SWORD" ? 42 : 43,
            quantity,
            "Player",
            "Mob",
            "Red",
            false,
            status,
            false,
            true,
            uniqueName,
            uniqueName == "T6_MAIN_SWORD" ? "Fixture Sword" : "Fixture Bag",
            uniqueName == "T6_MAIN_SWORD" ? 6 : 4,
            uniqueName == "T6_MAIN_SWORD" ? 2 : 0,
            uniqueName == "T6_MAIN_SWORD"
                ? LootComparatorItemType.Weapon
                : LootComparatorItemType.Bag);

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..",
                "..",
                "..",
                "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, "en-US");
    }

    private sealed class TestFilePicker : ILoggingFilePicker
    {
        public string? ExportPath { get; set; }
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<string>> PickImportFilesAsync(
            LoggingImportKind kind,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickExportFileAsync(
            LoggingExportFormat format,
            string suggestedFileName,
            CancellationToken cancellationToken) =>
            Failure is null
                ? Task.FromResult(ExportPath)
                : Task.FromException<string?>(Failure);
    }

    private sealed class TestConfirmationHost : ILoggingConfirmationHost
    {
        public bool Result { get; set; }
        public List<LoggingConfirmationRequest> Requests { get; } = [];

        public Task<bool> ConfirmAsync(
            LoggingConfirmationRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Result);
        }
    }

    private sealed class TestClipboardHost : ILoggingClipboardHost
    {
        public static TestClipboardHost Instance { get; } = new();

        public Task SetTextAsync(
            string text,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
