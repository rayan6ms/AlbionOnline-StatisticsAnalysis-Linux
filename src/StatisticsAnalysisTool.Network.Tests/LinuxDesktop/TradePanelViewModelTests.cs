using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class TradePanelViewModelTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 4, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ItemWindowRequest_UsesSharedCanonicalItemContract()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = await CreatePanel(directory, CreateTypedRecords());
            var itemRow = panel.Current.Rows.First(row => row.Item is not null);

            TradePanelViewModel.TryCreateItemWindowRequest(
                    itemRow,
                    ItemWindowOpenMode.OpenNewWindow,
                    out var request)
                .Should().BeTrue();

            request!.Item.Should().Be(new ItemReference(
                itemRow.Item!.Index,
                itemRow.Item.UniqueName));
            request.OpenMode.Should().Be(ItemWindowOpenMode.OpenNewWindow);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Projection_CoversEveryWindowsRowKindAndFilterContract()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = await CreatePanel(directory, CreateTypedRecords());

            panel.Current.State.Should().Be(TradePanelState.Populated);
            panel.Current.Rows.Select(row => row.Kind).Should().Equal(
                TradeRowKind.PlayerTradeOutgoing,
                TradeRowKind.PlayerTradeIncoming,
                TradeRowKind.Crafting,
                TradeRowKind.ManualBuy,
                TradeRowKind.ManualSell,
                TradeRowKind.InstantBuy,
                TradeRowKind.InstantSell,
                TradeRowKind.MailBuyExpired,
                TradeRowKind.MailSellExpired,
                TradeRowKind.MailSellFinished,
                TradeRowKind.MailBuyFinished);
            panel.Current.Rows.Should().OnlyContain(row =>
                !string.IsNullOrWhiteSpace(row.TimestampText)
                && !string.IsNullOrWhiteSpace(row.TypeDescription));
            panel.Current.Rows.Single(row => row.Id == 7).Location
                .Should().Be(TradeMarketLocation.BlackMarket);
            panel.Current.Rows.Single(row => row.Id == 7).LocationColor
                .Should().Be("#FF95233F");
            panel.Current.Rows.Single(row => row.Id == 2).TypeColor
                .Should().Be("#FF35DB6C");
            panel.Current.Rows.Single(row => row.Id == 3).TypeColor
                .Should().Be("#FF10602B");
            panel.Current.Rows.Single(row => row.Id == 4).TypeColor
                .Should().Be("#FFB52F31");
            panel.Current.Rows.Single(row => row.Id == 9).TypeColor
                .Should().Be("#FFFA7548");
            panel.Current.Rows.Single(row => row.Id == 11).IsSilver
                .Should().BeTrue();
            panel.Current.Rows.Single(row => row.Id == 11).PartnerName
                .Should().Be("Fixture Partner");

            panel.Current.TierOptions.Select(option => option.Value)
                .Should().Equal(0, 1, 2, 3, 4, 5, 6, 7, 8);
            panel.Current.LevelOptions.Select(option => option.Value)
                .Should().Equal(-1, 0, 1, 2, 3, 4);
            panel.Current.LocationOptions.Select(option => option.Value)
                .Should().Equal(
                    TradeMarketLocation.Unknown,
                    TradeMarketLocation.BlackMarket,
                    TradeMarketLocation.MartlockMarket,
                    TradeMarketLocation.ThetfordMarket,
                    TradeMarketLocation.FortSterlingMarket,
                    TradeMarketLocation.LymhurstMarket,
                    TradeMarketLocation.BridgewatchMarket,
                    TradeMarketLocation.CaerleonMarket,
                    TradeMarketLocation.BrecilienMarket,
                    TradeMarketLocation.SmugglersDen);
            panel.Current.AggregationOptions.Select(option => option.Value)
                .Should().Equal(
                    TradeProfitTimeAggregation.Hour,
                    TradeProfitTimeAggregation.Day,
                    TradeProfitTimeAggregation.Week,
                    TradeProfitTimeAggregation.Month,
                    TradeProfitTimeAggregation.Year);
            panel.Current.TimeOfDayMode.Should().Be(
                TradeTimeOfDayChartMode.Heatmap);
            panel.Current.TimeOfDayMetric.Should().Be(
                TradeTimeOfDayMetric.NetProfit);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task AnalyticsProjection_UsesSharedResultsAndWpfFormatting()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = await CreatePanel(directory, CreateTypedRecords());
            var source = panel.Current.Source.Projection;

            panel.Current.OverviewPeriods.Select(period => period.Period)
                .Should().Equal(
                    TradeOverviewPeriod.Today,
                    TradeOverviewPeriod.ThisWeek,
                    TradeOverviewPeriod.LastWeek,
                    TradeOverviewPeriod.Month,
                    TradeOverviewPeriod.LastMonth,
                    TradeOverviewPeriod.Year,
                    TradeOverviewPeriod.Total);
            panel.Current.OverviewPeriods
                .Single(period => period.Period == TradeOverviewPeriod.Total)
                .NetProfit.Should().Be(source.Overview[TradeOverviewPeriod.Total]
                    .NetProfit);
            panel.Current.MostExpensiveSale!.RecordId.Should().Be(
                source.Overview.MostExpensiveSale!.Record.Id);
            panel.Current.MostExpensivePurchase!.RecordId.Should().Be(
                source.Overview.MostExpensivePurchase!.Record.Id);
            panel.Current.ProfitOverTime.Select(point => point.NetProfit)
                .Should().Equal(source.ProfitOverTime.Points.Select(point =>
                    point.NetProfit));
            panel.Current.ProfitOverTime.Count(point =>
                    !string.IsNullOrEmpty(point.AxisLabel))
                .Should().BeLessThanOrEqualTo(11);
            panel.Current.ProfitByTimeOfDayHeatmap.Should().HaveCount(
                source.ProfitByTimeOfDay.HeatmapPoints.Count);
            panel.Current.ProfitByTimeOfDayHourly.Should().HaveCount(24);
            panel.Current.ProfitByTimeOfDayHourly[0].Tooltip
                .Should().Contain("00:00 - 01:00")
                .And.Contain(panel.Current.Text.NetProfit)
                .And.Contain(panel.Current.Text.Sold)
                .And.Contain(panel.Current.Text.Bought)
                .And.Contain(panel.Current.Text.Tax);

            var roi = panel.Current.Rankings.Roi.First();
            roi.HighlightText.Should().Contain(" % (")
                .And.Contain(" | ");
            panel.Current.Rankings.Profit.Select(entry => entry.Rank)
                .Should().BeInAscendingOrder();
            panel.Current.Rankings.Loss.Select(entry => entry.Rank)
                .Should().BeInAscendingOrder();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task FiltersSelectionManualAndSettingsDrivePresentationState()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = await CreatePanel(directory, CreateTypedRecords());

            await panel.SetSearchAsync("Fixture Sword");
            panel.Current.State.Should().Be(TradePanelState.Filtered);
            panel.Current.CurrentCount.Should().BeLessThan(
                panel.Current.TotalCount);

            var visibleId = panel.Current.Rows[0].Id;
            await panel.SetRowSelectedAsync(visibleId, true);
            panel.Current.State.Should().Be(TradePanelState.Selected);
            panel.Current.SelectedCount.Should().Be(1);
            panel.Current.CanDeleteSelected.Should().BeTrue();

            await panel.SetAggregationAsync(TradeProfitTimeAggregation.Year);
            await panel.ResetFiltersAsync();
            panel.Current.Source.Projection.Options.SearchText.Should().BeEmpty();
            panel.Current.Source.Projection.Options.ProfitTimeAggregation
                .Should().Be(TradeProfitTimeAggregation.Year);
            panel.Current.SelectedCount.Should().Be(1);

            var manual = await panel.AddManualAsync(
                TradeRecordType.ManualSell,
                123_456,
                "Presentation fixture");
            manual.WasAccepted.Should().BeTrue();
            panel.Current.Rows.Should().Contain(row =>
                row.Kind == TradeRowKind.ManualSell
                && row.Description == "Presentation fixture"
                && row.TotalPrice == "123,456");

            await panel.UpdateSettingsAsync(new TradeSettingsViewModel(
                false,
                false,
                true,
                30,
                6.5,
                3));
            panel.Current.Settings.Should().Be(new TradeSettingsViewModel(
                false,
                false,
                true,
                30,
                6.5,
                3));

            panel.SetTimeOfDayPresentation(
                TradeTimeOfDayChartMode.HourlyBars,
                TradeTimeOfDayMetric.TradeCount);
            panel.Current.TimeOfDayMode.Should().Be(
                TradeTimeOfDayChartMode.HourlyBars);
            panel.Current.TimeOfDayMetric.Should().Be(
                TradeTimeOfDayMetric.TradeCount);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ExportBusySuccessFailureCancellationAndServerSwitchAreVisible()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory, CreateTypedRecords());
            var panel = CreatePanel(adapter);
            var blockingPicker = new BlockingFilePicker();
            adapter.AttachHost(Host(blockingPicker));
            using var cancellation = new CancellationTokenSource();
            var pending = panel.ExportCsvAsync(cancellation.Token);
            await WaitUntilAsync(() => adapter.Current.Commands.IsBusy);
            panel.Refresh();
            panel.Current.State.Should().Be(TradePanelState.Busy);
            panel.Current.CanExport.Should().BeFalse();
            cancellation.Cancel();
            await FluentActions.Awaiting(() => pending)
                .Should().ThrowAsync<OperationCanceledException>();
            panel.Refresh();
            panel.Current.IsBusy.Should().BeFalse();

            var exportPath = Path.Combine(directory, "trades.csv");
            adapter.AttachHost(Host(new FixedFilePicker(exportPath)));
            var exported = await panel.ExportCsvAsync();
            exported.Status.Should().Be(TradeFeatureExportStatus.Exported);
            panel.Current.LastExportPath.Should().Be(exportPath);
            panel.Current.LastExportRecordCount.Should().Be(
                CreateTypedRecords().Count);
            panel.Current.LastExportedAt.Should().NotBeNull();

            adapter.AttachHost(Host(
                new FixedFilePicker(Path.Combine(directory, "failed.csv")),
                new ThrowingFileStore()));
            var failed = await panel.ExportCsvAsync();
            failed.Status.Should().Be(TradeFeatureExportStatus.Failed);
            panel.Current.State.Should().Be(TradePanelState.Error);
            panel.Current.ErrorMessage.Should().Contain("failed.csv");

            var switched = await adapter.SwitchServerAsync(
                AlbionServerLocation.Europe,
                Now.AddMinutes(2));
            switched.WasSwitched.Should().BeTrue();
            panel.Refresh();
            panel.Current.Source.ActiveServer.Should().Be(
                AlbionServerLocation.Europe);
            panel.Current.State.Should().Be(TradePanelState.Empty);
            panel.Current.TotalCount.Should().Be(0);
            panel.Current.LastExportPath.Should().BeNull();

            await adapter.SwitchServerAsync(
                AlbionServerLocation.America,
                Now.AddMinutes(3));
            panel.Refresh();
            panel.Current.TotalCount.Should().Be(CreateTypedRecords().Count);
            panel.Current.State.Should().Be(TradePanelState.Populated);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<TradePanelViewModel> CreatePanel(
        string directory,
        IReadOnlyList<TradeRecord> records)
    {
        return CreatePanel(await CreateAdapter(directory, records));
    }

    private static TradePanelViewModel CreatePanel(TradeFeatureAdapter adapter)
    {
        return new TradePanelViewModel(
            adapter,
            LoadTranslations(),
            uniqueName => FixtureCatalog.TryGet(uniqueName, out var item)
                ? item
                : null);
    }

    private static async Task<TradeFeatureAdapter> CreateAdapter(
        string directory,
        IReadOnlyList<TradeRecord> records)
    {
        var save = await new TradeRecordStore(PathFor(
                directory,
                AlbionServerLocation.America))
            .SaveAsync(records);
        save.Status.Should().Be(TradeRecordSaveStatus.Saved);
        var adapter = await TradeFeatureAdapter.CreateAsync(
            AlbionServerLocation.America,
            server => new TradeRecordStore(PathFor(directory, server)),
            observedAt: Now);
        await adapter.SetProjectionMetadataAsync(
            FixtureCatalog,
            FixtureWorld,
            "en-US",
            LoadTranslations().Translate,
            Now);
        return adapter;
    }

    private static IReadOnlyList<TradeRecord> CreateTypedRecords()
    {
        return new[]
        {
            Mail(1, "MARKETPLACE_BUYORDER_FINISHED_SUMMARY"),
            Mail(2, "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"),
            Mail(3, "MARKETPLACE_SELLORDER_EXPIRED_SUMMARY"),
            Mail(4, "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY"),
            Instant(5, TradeRecordType.InstantSell),
            Instant(6, TradeRecordType.InstantBuy),
            Instant(7, TradeRecordType.ManualSell, "Fixture manual sale"),
            Instant(8, TradeRecordType.ManualBuy, "Fixture manual buy"),
            Instant(9, TradeRecordType.Crafting, "Fixture craft"),
            Player(10, TradeRecordType.PlayerTradeIncoming, false),
            Player(11, TradeRecordType.PlayerTradeOutgoing, true)
        };
    }

    private static TradeRecord Mail(long id, string mailType) => new()
    {
        Id = id,
        Ticks = Now.UtcDateTime.AddMinutes(id).Ticks,
        Type = TradeRecordType.Mail,
        ItemIndex = 42,
        ClusterIndex = id == 2 ? "0007" : "3005",
        MailTypeText = mailType,
        MailContent = new TradeMailContent
        {
            UsedQuantity = 2,
            Quantity = 3,
            UniqueItemName = "T6_MAIN_SWORD@2",
            InternalTotalPriceWithoutTax = id * 1_000_000,
            InternalUnitPricePaidWithOverpayment = id * 600_000,
            InternalTotalDistanceFee = id * 10_000,
            TaxRate = 4,
            TaxSetupRate = 2.5
        }
    };

    private static TradeRecord Instant(
        long id,
        TradeRecordType type,
        string? description = null) => new()
    {
        Id = id,
        Ticks = Now.UtcDateTime.AddMinutes(id).Ticks,
        Type = type,
        ItemIndex = 42,
        ClusterIndex = id == 7 ? "3003" : "0007",
        Description = description,
        InstantBuySellContent = new TradeInstantBuySellContent
        {
            InternalUnitPrice = id * 100_000,
            InternalDistanceFee = 10_000,
            Quantity = 2,
            TaxRate = 4
        }
    };

    private static TradeRecord Player(
        long id,
        TradeRecordType type,
        bool isSilver) => new()
    {
        Id = id,
        Ticks = Now.UtcDateTime.AddMinutes(id).Ticks,
        Type = type,
        ItemIndex = isSilver ? 0 : 43,
        ClusterIndex = "5003",
        PlayerTradeContent = new TradePlayerContent
        {
            PartnerName = "Fixture Partner",
            Direction = type == TradeRecordType.PlayerTradeIncoming
                ? TradePlayerDirection.Incoming
                : TradePlayerDirection.Outgoing,
            IsSilver = isSilver,
            Quantity = isSilver ? 0 : 4,
            InternalSilver = isSilver ? 5_000_000 : 0
        }
    };

    private static TradeHostServices Host(
        ITradeFilePicker picker,
        ITradeTextFileStore? fileStore = null) => new(
        picker,
        fileStore ?? new Utf8TradeTextFileStore(),
        new DecliningConfirmationHost(),
        new LocalizedTradeHostText(key => key));

    private static string PathFor(
        string directory,
        AlbionServerLocation server) =>
        LinuxDesktopPaths.GetTradeRecordsPath(directory, server);

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        var timeout = DateTime.UtcNow.AddSeconds(5);
        while (!predicate())
        {
            if (DateTime.UtcNow >= timeout)
            {
                throw new TimeoutException("Condition was not reached.");
            }

            await Task.Delay(10);
        }
    }

    private static string CreateTestDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"trade-panel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            string.Empty),
        new ItemCatalogEntry(
            43,
            "T4_BAG",
            new Dictionary<string, string> { ["en-US"] = "Fixture Bag" },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
    ]);

    private static WorldCatalog FixtureWorld { get; } = new(
    [
        new WorldCatalogEntry("0007", "Thetford", string.Empty, string.Empty,
            string.Empty, string.Empty, []),
        new WorldCatalogEntry("3005", "Caerleon", string.Empty, string.Empty,
            string.Empty, string.Empty, []),
        new WorldCatalogEntry("5003", "Brecilien", string.Empty, string.Empty,
            string.Empty, string.Empty, [])
    ]);

    private sealed class FixedFilePicker(string path) : ITradeFilePicker
    {
        public Task<string?> PickCsvExportFileAsync(
            string suggestedFileName,
            CancellationToken cancellationToken) => Task.FromResult<string?>(path);
    }

    private sealed class BlockingFilePicker : ITradeFilePicker
    {
        public async Task<string?> PickCsvExportFileAsync(
            string suggestedFileName,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    private sealed class DecliningConfirmationHost : ITradeConfirmationHost
    {
        public Task<bool> ConfirmAsync(
            TradeConfirmationRequest request,
            CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class ThrowingFileStore : ITradeTextFileStore
    {
        public Task WriteUtf8Async(
            string path,
            string content,
            CancellationToken cancellationToken) =>
            Task.FromException(new IOException("Fixture export failure."));
    }
}
