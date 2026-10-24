using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class TradeFeatureAdapterTests
{
    private static readonly DateTimeOffset CaptureStartedAt =
        new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task Startup_ManualMutationSaveAndRestartUseActiveServerStore()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);

            adapter.Current.ActiveServer.Should().Be(
                AlbionServerLocation.America);
            adapter.Current.LoadStatus.Should().Be(
                TradeRecordLoadStatus.Missing);
            adapter.Current.IsAvailable.Should().BeTrue();

            var manual = await adapter.AddManualAsync(
                new ManualTradeCommand(
                    TradeRecordType.ManualSell,
                    125_000,
                    "Test sale"));
            manual.WasAccepted.Should().BeTrue();
            manual.Snapshot.Session.Records.Should().ContainSingle();

            (await adapter.SaveAsync()).Status.Should().Be(
                TradeRecordSaveStatus.Saved);
            var restarted = await CreateAdapter(directory);
            restarted.Current.LoadStatus.Should().Be(
                TradeRecordLoadStatus.Loaded);
            restarted.Current.Session.Records.Should().ContainSingle()
                .Which.Description.Should().Be("Test sale");

            var id = restarted.Current.Session.Records.Single().Id;
            (await restarted.RemoveByIdsAsync([id]))
                .RemovedRecordCount.Should().Be(1);
            (await restarted.ClearAsync()).Changed.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ApplySnapshot_CorrelatesPlayerTradeWithExactHideoutLocationOnce()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var snapshot = PlayerTradeSnapshot(
                CaptureStartedAt,
                1,
                tradeId: 42,
                sequence: 1,
                partnerItemIndex: 321);

            var first = await adapter.ApplySnapshotAsync(
                snapshot,
                AlbionServerLocation.America);
            var replay = await adapter.ApplySnapshotAsync(
                snapshot,
                AlbionServerLocation.America);

            first.AcceptedRecords.Should().ContainSingle();
            first.AcceptedRecords[0].ClusterIndex.Should().Be(
                "PLAYER_TRADE_HIDEOUT|Guild%20%7C%20Home|T5_FOREST");
            replay.AcceptedRecords.Should().BeEmpty();
            replay.Snapshot.Session.Records.Should().ContainSingle();
            replay.Snapshot.PlayerTrades.LatestEventSequence.Should().Be(3);
            replay.Snapshot.HasSequenceGap.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ApplySnapshot_ConsumesEveryTradeStreamAndSurfacesGaps()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var snapshot = EmptySnapshot(CaptureStartedAt) with
            {
                PlayerTradeEvents =
                [
                    new TrackingPlayerTradeEvent(
                        2,
                        CaptureStartedAt.AddSeconds(2),
                        TrackingPlayerTradeEventKind.Cancelled,
                        1)
                ],
                LatestPlayerTradeEventSequence = 2,
                TradeMailEvents =
                [
                    new TrackingTradeMailEvent(
                        2,
                        CaptureStartedAt.AddSeconds(2),
                        TrackingTradeMailEventKind.Metadata,
                        1)
                ],
                LatestTradeMailEventSequence = 2,
                MarketEvents =
                [
                    new TrackingMarketEvent(
                        2,
                        CaptureStartedAt.AddSeconds(2),
                        TrackingMarketEventKind.ResetAll)
                ],
                LatestMarketEventSequence = 2,
                BuildingTradeEvents =
                [
                    new TrackingBuildingTradeEvent(
                        2,
                        CaptureStartedAt.AddSeconds(2),
                        TrackingBuildingTradeEventKind.BuildingInfosReset)
                ],
                LatestBuildingTradeEventSequence = 2
            };

            var result = await adapter.HandleSessionUpdateAsync(
                new TrackingSessionUpdate(
                    snapshot.CreatedAt,
                    TrackingSessionStatus.Capturing,
                    snapshot),
                AlbionServerLocation.America);

            result.Snapshot.TrackingStatus.Should().Be(
                TrackingSessionStatus.Capturing);
            result.Snapshot.HasSequenceGap.Should().BeTrue();
            result.Snapshot.PlayerTrades.LatestEventSequence.Should().Be(2);
            result.Snapshot.TradeMails.LatestEventSequence.Should().Be(2);
            result.Snapshot.MarketTrades.LatestEventSequence.Should().Be(2);
            result.Snapshot.BuildingTrades.LatestEventSequence.Should().Be(2);
            (await adapter.ApplySnapshotAsync(
                    snapshot,
                    AlbionServerLocation.America))
                .AcceptedRecords.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ApplySnapshot_CaptureRestartResetsReplayPositionsSafely()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var first = PlayerTradeSnapshot(
                CaptureStartedAt,
                1,
                tradeId: 1,
                sequence: 1,
                partnerItemIndex: 101);
            var restartedAt = CaptureStartedAt.AddHours(1);
            var restarted = PlayerTradeSnapshot(
                restartedAt,
                2,
                tradeId: 2,
                sequence: 1,
                partnerItemIndex: 202);

            (await adapter.ApplySnapshotAsync(
                    first,
                    AlbionServerLocation.America))
                .AcceptedRecords.Should().ContainSingle();
            var result = await adapter.ApplySnapshotAsync(
                restarted,
                AlbionServerLocation.America);

            result.AcceptedRecords.Should().ContainSingle()
                .Which.ItemIndex.Should().Be(202);
            result.Snapshot.Session.Records.Should().HaveCount(2);
            result.Snapshot.CaptureStartedAt.Should().Be(restartedAt);
            result.Snapshot.HasSequenceGap.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ServerSwitch_IsTransactionalIsolatedAndDoesNotReplayRetainedEvents()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var america = PlayerTradeSnapshot(
                CaptureStartedAt,
                1,
                tradeId: 11,
                sequence: 1,
                partnerItemIndex: 101);
            (await adapter.ApplySnapshotAsync(
                    america,
                    AlbionServerLocation.America))
                .AcceptedRecords.Should().ContainSingle();

            var toEurope = await adapter.SwitchServerAsync(
                AlbionServerLocation.Europe);
            toEurope.WasSwitched.Should().BeTrue();
            toEurope.SourceSaveStatus.Should().Be(
                TradeRecordSaveStatus.Saved);
            toEurope.Snapshot.Session.Records.Should().BeEmpty();

            (await adapter.ApplySnapshotAsync(
                    america,
                    AlbionServerLocation.Europe))
                .AcceptedRecords.Should().BeEmpty();
            var europe = PlayerTradeSnapshot(
                CaptureStartedAt,
                2,
                tradeId: 22,
                sequence: 4,
                partnerItemIndex: 202);
            (await adapter.ApplySnapshotAsync(
                    europe,
                    AlbionServerLocation.Europe))
                .AcceptedRecords.Should().ContainSingle();

            (await adapter.SwitchServerAsync(
                    AlbionServerLocation.America))
                .Snapshot.Session.Records.Should().ContainSingle()
                .Which.ItemIndex.Should().Be(101);
            (await new TradeRecordStore(PathFor(
                    directory,
                    AlbionServerLocation.Europe))
                .LoadAsync()).Records.Should().ContainSingle()
                .Which.ItemIndex.Should().Be(202);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ServerSwitch_PreservesSourceWhenSaveOrTargetLoadFails()
    {
        var sourceFailureDirectory = CreateTestDirectory();
        var targetFailureDirectory = CreateTestDirectory();
        try
        {
            var sourceFailure = await CreateAdapter(sourceFailureDirectory);
            Directory.CreateDirectory(PathFor(
                sourceFailureDirectory,
                AlbionServerLocation.America));

            var failedSave = await sourceFailure.SwitchServerAsync(
                AlbionServerLocation.Asia);
            failedSave.WasSwitched.Should().BeFalse();
            failedSave.SourceSaveStatus.Should().Be(
                TradeRecordSaveStatus.Failed);
            failedSave.Snapshot.ActiveServer.Should().Be(
                AlbionServerLocation.America);

            var blocker = Path.Combine(targetFailureDirectory, "blocker");
            File.WriteAllText(blocker, "not a directory");
            TradeRecordStore Factory(AlbionServerLocation server) =>
                new(server == AlbionServerLocation.Asia
                    ? Path.Combine(blocker, "Trades.json")
                    : PathFor(targetFailureDirectory, server));
            var targetFailure = await TradeFeatureAdapter.CreateAsync(
                AlbionServerLocation.America,
                Factory);

            var failedLoad = await targetFailure.SwitchServerAsync(
                AlbionServerLocation.Asia);
            failedLoad.WasSwitched.Should().BeFalse();
            failedLoad.SourceSaveStatus.Should().Be(
                TradeRecordSaveStatus.Saved);
            failedLoad.TargetLoadStatus.Should().Be(
                TradeRecordLoadStatus.Failed);
            failedLoad.Snapshot.ActiveServer.Should().Be(
                AlbionServerLocation.America);
        }
        finally
        {
            Directory.Delete(sourceFailureDirectory, recursive: true);
            Directory.Delete(targetFailureDirectory, recursive: true);
        }
    }

    [Test]
    public async Task PersistenceAcknowledgesOnlyAfterAtomicSaveSucceeds()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var path = PathFor(directory, AlbionServerLocation.America);
            Directory.CreateDirectory(path);
            var firstTen = PlayerTradeBatch(
                CaptureStartedAt,
                firstTradeNumber: 1,
                tradeCount: 10,
                firstSequence: 1);

            var failed = await adapter.ApplySnapshotAsync(
                firstTen,
                AlbionServerLocation.America);
            failed.PersistenceAttempted.Should().BeTrue();
            failed.Snapshot.SaveStatus.Should().Be(
                TradeRecordSaveStatus.Failed);
            failed.Snapshot.Session.PendingPersistenceActivityCount
                .Should().Be(10);

            Directory.Delete(path);
            var eleventh = PlayerTradeBatch(
                CaptureStartedAt,
                firstTradeNumber: 11,
                tradeCount: 1,
                firstSequence: 31);
            var recovered = await adapter.ApplySnapshotAsync(
                eleventh,
                AlbionServerLocation.America);

            recovered.PersistenceAttempted.Should().BeTrue();
            recovered.Snapshot.SaveStatus.Should().Be(
                TradeRecordSaveStatus.Saved);
            recovered.Snapshot.Session.PendingPersistenceActivityCount
                .Should().Be(0);
            (await new TradeRecordStore(path).LoadAsync()).Records
                .Should().HaveCount(11);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Startup_ReportsTemporaryRecoveryAndCorruptQuarantine()
    {
        var recoveryDirectory = CreateTestDirectory();
        var corruptDirectory = CreateTestDirectory();
        try
        {
            var recoveryPath = PathFor(
                recoveryDirectory,
                AlbionServerLocation.America);
            var store = new TradeRecordStore(recoveryPath);
            (await store.SaveAsync([PersistedRecord(1)])).Status.Should().Be(
                TradeRecordSaveStatus.Saved);
            File.Move(recoveryPath, store.TemporaryFilePath);

            var recovered = await CreateAdapter(recoveryDirectory);
            recovered.Current.LoadStatus.Should().Be(
                TradeRecordLoadStatus.RecoveredTemporaryFile);
            recovered.Current.Session.Records.Should().ContainSingle();

            var corruptPath = PathFor(
                corruptDirectory,
                AlbionServerLocation.America);
            Directory.CreateDirectory(Path.GetDirectoryName(corruptPath)!);
            File.WriteAllText(corruptPath, "{broken-json");
            var corrupt = await CreateAdapter(corruptDirectory);

            corrupt.Current.LoadStatus.Should().Be(
                TradeRecordLoadStatus.CorruptPrimary);
            corrupt.Current.IsAvailable.Should().BeTrue();
            corrupt.Current.Session.Records.Should().BeEmpty();
            corrupt.Current.CorruptBackupPath.Should().NotBeNull();
            File.Exists(corrupt.Current.CorruptBackupPath).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(recoveryDirectory, recursive: true);
            Directory.Delete(corruptDirectory, recursive: true);
        }
    }

    [Test]
    public async Task Startup_LoadFailureKeepsFeatureUnavailableAndDataUntouched()
    {
        var directory = CreateTestDirectory();
        try
        {
            var blocker = Path.Combine(directory, "blocker");
            File.WriteAllText(blocker, "not a directory");
            var adapter = await TradeFeatureAdapter.CreateAsync(
                AlbionServerLocation.America,
                _ => new TradeRecordStore(
                    Path.Combine(blocker, "Trades.json")));

            adapter.Current.LoadStatus.Should().Be(
                TradeRecordLoadStatus.Failed);
            adapter.Current.IsAvailable.Should().BeFalse();
            (await adapter.AddManualAsync(new ManualTradeCommand(
                    TradeRecordType.ManualBuy,
                    1,
                    "blocked")))
                .WasAccepted.Should().BeFalse();
            (await adapter.ApplySnapshotAsync(
                    PlayerTradeSnapshot(
                        CaptureStartedAt,
                        1,
                        1,
                        1,
                        101),
                    AlbionServerLocation.America))
                .AcceptedRecords.Should().BeEmpty();
            (await adapter.SaveAsync()).Status.Should().Be(
                TradeRecordSaveStatus.Failed);
            adapter.Current.Session.Records.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Projection_IsAvailableEmptyAndRefreshesFromTypedRecords()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);

            adapter.Current.Projection.Rows.Should().BeEmpty();
            adapter.Current.Projection.TotalCount.Should().Be(0);
            adapter.Current.Projection.Options.Should().Be(
                TradeQueryOptions.CreateWindowsReset(
                    CaptureStartedAt.UtcDateTime));

            var applied = await adapter.ApplySnapshotAsync(
                PlayerTradeSnapshot(
                    CaptureStartedAt,
                    1,
                    tradeId: 42,
                    sequence: 1,
                    partnerItemIndex: 321),
                AlbionServerLocation.America);

            applied.Snapshot.Projection.Rows.Should().ContainSingle();
            applied.Snapshot.Projection.TotalCount.Should().Be(1);
            applied.Snapshot.Projection.Rows[0].Metadata.ItemName
                .Should().BeEmpty();
            applied.Snapshot.Projection.Rows[0].Metadata.LocationName
                .Should().Contain("HIDEOUT");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Projection_MetadataFiltersAndServerSwitchStayIsolated()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            await adapter.ApplySnapshotAsync(
                PlayerTradeSnapshot(
                    CaptureStartedAt,
                    1,
                    tradeId: 42,
                    sequence: 1,
                    partnerItemIndex: 321),
                AlbionServerLocation.America);
            var items = new ItemCatalog([
                new ItemCatalogEntry(
                    321,
                    "T4_MAIN_AXE@2",
                    new Dictionary<string, string>
                    {
                        ["en-US"] = "Adept's Axe"
                    },
                    4,
                    2,
                    string.Empty,
                    string.Empty,
                    string.Empty)
            ]);
            var worlds = new WorldCatalog([
                new WorldCatalogEntry(
                    "T5_FOREST",
                    "Forest Cross",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    [])
            ]);

            var metadata = await adapter.SetProjectionMetadataAsync(
                items,
                worlds,
                "en-US",
                key => key,
                CaptureStartedAt.AddMinutes(2));
            var filtered = await adapter.UpdateProjectionAsync(
                metadata.Projection.Options with
                {
                    SearchText = "adept's axe",
                    Tier = 4,
                    EnchantmentLevel = 2,
                    SelectedRecordIds = Array.AsReadOnly(new long[]
                    {
                        metadata.Session.Records.Single().Id
                    })
                },
                CaptureStartedAt.AddMinutes(3));

            filtered.Projection.Rows.Should().ContainSingle();
            filtered.Projection.Rows[0].Metadata.ItemName
                .Should().Be("Adept's Axe");
            filtered.Projection.Rows[0].Metadata.LocationName.Should().Be(
                "HIDEOUT - Guild | Home (Forest Cross)");

            var europe = await adapter.SwitchServerAsync(
                AlbionServerLocation.Europe,
                CaptureStartedAt.AddMinutes(4));
            europe.Snapshot.Projection.Rows.Should().BeEmpty();
            europe.Snapshot.Projection.Options.SearchText.Should().Be(
                "adept's axe");
            europe.Snapshot.Projection.Options.SelectedRecordIds
                .Should().BeEmpty();

            var america = await adapter.SwitchServerAsync(
                AlbionServerLocation.America,
                CaptureStartedAt.AddMinutes(5));
            america.Snapshot.Projection.Rows.Should().ContainSingle();
            america.Snapshot.Projection.Rows[0].Metadata.ItemName
                .Should().Be("Adept's Axe");
            america.Snapshot.Projection.SelectedCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Projection_LatestRequestWinsAndCancellationDoesNotPublish()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var initial = adapter.Current.Projection.Options;
            var first = adapter.UpdateProjectionAsync(initial with
            {
                SearchText = "first"
            });
            var second = adapter.UpdateProjectionAsync(initial with
            {
                SearchText = "second"
            });

            await second;
            try
            {
                await first;
            }
            catch (OperationCanceledException)
            {
                // Expected when the second request supersedes before publish.
            }

            adapter.Current.Projection.Options.SearchText.Should().Be(
                "second");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var action = async () => await adapter.UpdateProjectionAsync(
                initial with { SearchText = "must-not-publish" },
                cancellationToken: canceled.Token);

            await action.Should().ThrowAsync<OperationCanceledException>();
            adapter.Current.Projection.Options.SearchText.Should().Be(
                "second");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Commands_SelectVisibleResetAndDeleteMatchWpfScopes()
    {
        var directory = CreateTestDirectory();
        try
        {
            await SeedAsync(directory,
            [
                CommandRecord(1, "visible one"),
                CommandRecord(2, "hidden"),
                CommandRecord(3, "visible three")
            ]);
            var adapter = await CreateAdapter(directory);
            var options = adapter.Current.Projection.Options with
            {
                SearchText = "visible",
                SelectedRecordIds = Array.AsReadOnly(new long[] { 1, 2 }),
                ProfitTimeAggregation = TradeProfitTimeAggregation.Year
            };
            await adapter.UpdateProjectionAsync(options, CaptureStartedAt);

            var selected = await adapter.ToggleVisibleSelectionAsync(
                CaptureStartedAt.AddMinutes(1));
            selected.SelectedVisibleRows.Should().BeTrue();
            selected.Snapshot.Projection.SelectedCount.Should().Be(2);
            selected.Snapshot.Projection.Options.SelectedRecordIds
                .Should().BeEquivalentTo([1L, 2L, 3L]);

            var deselected = await adapter.ToggleVisibleSelectionAsync(
                CaptureStartedAt.AddMinutes(2));
            deselected.SelectedVisibleRows.Should().BeFalse();
            deselected.Snapshot.Projection.SelectedCount.Should().Be(0);
            deselected.Snapshot.Projection.Options.SelectedRecordIds
                .Should().Equal(2L);

            var reselected = await adapter.ToggleVisibleSelectionAsync(
                CaptureStartedAt.AddMinutes(3));
            reselected.Snapshot.Projection.Options.SelectedRecordIds
                .Should().BeEquivalentTo([1L, 2L, 3L]);
            adapter.AttachHost(Host(
                confirmation: new FakeTradeConfirmationHost(true)));
            var deleted = await adapter.DeleteSelectedVisibleAsync(
                CaptureStartedAt.AddMinutes(4));

            deleted.WasConfirmed.Should().BeTrue();
            deleted.RemovedRecordCount.Should().Be(2);
            deleted.Snapshot.Session.Records.Select(x => x.Id)
                .Should().Equal(2L);
            deleted.Snapshot.Projection.Rows.Should().BeEmpty();
            deleted.Snapshot.Projection.Options.SelectedRecordIds
                .Should().Equal(2L);
            deleted.Snapshot.Commands.IsSelectAllActive.Should().BeFalse();

            var reset = await adapter.ResetFiltersAsync(
                CaptureStartedAt.AddMinutes(5));
            reset.Projection.Rows.Should().ContainSingle()
                .Which.Record.Id.Should().Be(2);
            reset.Projection.SelectedCount.Should().Be(1);
            reset.Projection.Options.SearchText.Should().BeEmpty();
            reset.Projection.Options.From.Should().Be(new DateTime(2017, 1, 1));
            reset.Projection.Options.ProfitTimeAggregation.Should().Be(
                TradeProfitTimeAggregation.Year);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task DeleteDecline_PreservesRecordsAndFlipsWpfToggleState()
    {
        var directory = CreateTestDirectory();
        try
        {
            await SeedAsync(directory, [CommandRecord(1, "selected")]);
            var adapter = await CreateAdapter(directory);
            await adapter.ToggleVisibleSelectionAsync();
            adapter.AttachHost(Host(
                confirmation: new FakeTradeConfirmationHost(false)));

            var result = await adapter.DeleteSelectedVisibleAsync();

            result.WasConfirmed.Should().BeFalse();
            result.RemovedRecordCount.Should().Be(0);
            result.Snapshot.Session.Records.Should().ContainSingle();
            result.Snapshot.Projection.SelectedCount.Should().Be(1);
            result.Snapshot.Commands.IsSelectAllActive.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task EmptyCommands_StillConfirmAndExportTheHeaderLikeWpf()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = await CreateAdapter(directory);
            var confirmation = new FakeTradeConfirmationHost(true);
            var fileStore = new CapturingTradeTextFileStore();
            adapter.AttachHost(Host(
                picker: new FakeTradeFilePicker("empty.csv"),
                fileStore: fileStore,
                confirmation: confirmation));

            var deleted = await adapter.DeleteSelectedVisibleAsync();

            deleted.WasConfirmed.Should().BeTrue();
            deleted.RemovedRecordCount.Should().Be(0);
            deleted.Snapshot.Commands.IsSelectAllActive.Should().BeTrue();
            confirmation.Requests.Should().ContainSingle()
                .Which.Kind.Should().Be(
                    TradeConfirmationKind.DeleteSelectedTrades);

            var exported = await adapter.ExportCsvAsync();

            exported.Status.Should().Be(TradeFeatureExportStatus.Exported);
            exported.RecordCount.Should().Be(0);
            fileStore.Content.Should().StartWith(TradeCsvExportService.Header);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Export_UsesAllRecordsDespiteFiltersAndWritesExactBom()
    {
        var directory = CreateTestDirectory();
        try
        {
            var exportPath = Path.Combine(directory, "trade export.csv");
            await SeedAsync(directory,
            [
                CommandRecord(1, "visible"),
                CommandRecord(2, "hidden;raw")
            ]);
            var adapter = await CreateAdapter(directory);
            await adapter.UpdateProjectionAsync(
                adapter.Current.Projection.Options with
                {
                    SearchText = "visible",
                    SelectedRecordIds = Array.AsReadOnly(new long[] { 1 })
                });
            var picker = new FakeTradeFilePicker(exportPath);
            adapter.AttachHost(Host(
                picker: picker,
                fileStore: new Utf8TradeTextFileStore()));
            var exportTime = new DateTimeOffset(
                2026, 8, 4, 13, 2, 3, TimeSpan.Zero);

            var result = await adapter.ExportCsvAsync(exportTime);

            result.Status.Should().Be(TradeFeatureExportStatus.Exported);
            result.RecordCount.Should().Be(2);
            picker.SuggestedFileName.Should().Be(
                "trades-2026-08-04-01-02-03utc");
            var bytes = await File.ReadAllBytesAsync(exportPath);
            bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
            var content = System.Text.Encoding.UTF8.GetString(bytes[3..]);
            content.Should().StartWith(TradeCsvExportService.Header);
            content.Should().Contain("visible");
            content.Should().Contain("hidden;raw");
            result.Snapshot.Commands.LastExportPath.Should().Be(exportPath);
            result.Snapshot.Commands.LastExportRecordCount.Should().Be(2);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Export_CancelFailureAndCancellationAreDeterministic()
    {
        var directory = CreateTestDirectory();
        try
        {
            await SeedAsync(directory, [CommandRecord(1, "one")]);
            var adapter = await CreateAdapter(directory);
            adapter.AttachHost(Host(
                picker: new FakeTradeFilePicker(null)));
            (await adapter.ExportCsvAsync()).Status.Should().Be(
                TradeFeatureExportStatus.Cancelled);
            adapter.Current.Commands.IsBusy.Should().BeFalse();
            adapter.Current.Commands.ErrorMessage.Should().BeNull();

            var failedPath = Path.Combine(directory, "failed.csv");
            adapter.AttachHost(Host(
                picker: new FakeTradeFilePicker(failedPath),
                fileStore: new ThrowingTradeTextFileStore()));
            var failed = await adapter.ExportCsvAsync();
            failed.Status.Should().Be(TradeFeatureExportStatus.Failed);
            failed.Snapshot.Commands.ErrorMessage.Should().Contain(
                "Exportar CSV");
            failed.Snapshot.Commands.ErrorMessage.Should().Contain(
                "failed.csv");
            failed.Snapshot.Commands.IsBusy.Should().BeFalse();

            using var cancellation = new CancellationTokenSource();
            adapter.AttachHost(Host(
                picker: new BlockingTradeFilePicker()));
            var pending = adapter.ExportCsvAsync(
                cancellationToken: cancellation.Token);
            await WaitUntilAsync(() => adapter.Current.Commands.IsBusy);
            cancellation.Cancel();
            var action = async () => await pending;
            await action.Should().ThrowAsync<OperationCanceledException>();
            adapter.Current.Commands.IsBusy.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Export_FollowsTransactionalActiveServerOnly()
    {
        var directory = CreateTestDirectory();
        try
        {
            await new TradeRecordStore(PathFor(
                    directory,
                    AlbionServerLocation.America))
                .SaveAsync([CommandRecord(1, "america")]);
            await new TradeRecordStore(PathFor(
                    directory,
                    AlbionServerLocation.Europe))
                .SaveAsync([CommandRecord(2, "europe")]);
            var adapter = await CreateAdapter(directory);
            var fileStore = new CapturingTradeTextFileStore();
            adapter.AttachHost(Host(
                picker: new FakeTradeFilePicker("/tmp/trades.csv"),
                fileStore: fileStore));

            await adapter.ExportCsvAsync();
            fileStore.Content.Should().Contain("america");
            fileStore.Content.Should().NotContain("europe");

            (await adapter.SwitchServerAsync(AlbionServerLocation.Europe))
                .WasSwitched.Should().BeTrue();
            await adapter.ExportCsvAsync();
            fileStore.Content.Should().Contain("europe");
            fileStore.Content.Should().NotContain("america");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Task<TradeFeatureAdapter> CreateAdapter(string directory)
    {
        return TradeFeatureAdapter.CreateAsync(
            AlbionServerLocation.America,
            server => new TradeRecordStore(PathFor(directory, server)),
            observedAt: CaptureStartedAt);
    }

    private static async Task SeedAsync(
        string directory,
        IReadOnlyList<TradeRecord> records)
    {
        var result = await new TradeRecordStore(PathFor(
                directory,
                AlbionServerLocation.America))
            .SaveAsync(records);
        result.Status.Should().Be(TradeRecordSaveStatus.Saved);
    }

    private static TradeRecord CommandRecord(long id, string description)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = CaptureStartedAt.UtcDateTime.Ticks + id,
            Type = TradeRecordType.ManualSell,
            Description = description,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = id * 10_000,
                Quantity = 1
            }
        };
    }

    private static TradeHostServices Host(
        ITradeFilePicker? picker = null,
        ITradeTextFileStore? fileStore = null,
        ITradeConfirmationHost? confirmation = null)
    {
        return new TradeHostServices(
            picker ?? new FakeTradeFilePicker(null),
            fileStore ?? new CapturingTradeTextFileStore(),
            confirmation ?? new FakeTradeConfirmationHost(false),
            new LocalizedTradeHostText(key => key switch
            {
                "EXPORT_TRADES_AS_CSV" => "Exportar CSV",
                "ERROR_GENERAL_ERROR" => "ERRO: Erro geral.",
                _ => key
            }));
    }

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

    private static string PathFor(
        string directory,
        AlbionServerLocation server)
    {
        return LinuxDesktopPaths.GetTradeRecordsPath(directory, server);
    }

    private static TrackingPacketSnapshot PlayerTradeSnapshot(
        DateTimeOffset captureStartedAt,
        int tradeNumber,
        long tradeId,
        long sequence,
        int partnerItemIndex)
    {
        var events = CompleteTrade(
            captureStartedAt,
            tradeNumber,
            tradeId,
            sequence,
            partnerItemIndex);
        return TradeSnapshot(captureStartedAt, events);
    }

    private static TrackingPacketSnapshot PlayerTradeBatch(
        DateTimeOffset captureStartedAt,
        int firstTradeNumber,
        int tradeCount,
        long firstSequence)
    {
        var events = Enumerable.Range(firstTradeNumber, tradeCount)
            .SelectMany((tradeNumber, index) => CompleteTrade(
                captureStartedAt,
                tradeNumber,
                tradeNumber,
                firstSequence + index * 3,
                1_000 + tradeNumber))
            .ToArray();
        return TradeSnapshot(captureStartedAt, events);
    }

    private static TrackingPlayerTradeEvent[] CompleteTrade(
        DateTimeOffset captureStartedAt,
        int tradeNumber,
        long tradeId,
        long sequence,
        int partnerItemIndex)
    {
        return
        [
            new TrackingPlayerTradeEvent(
                sequence,
                captureStartedAt.AddSeconds(sequence),
                TrackingPlayerTradeEventKind.Invitation,
                tradeId)
            {
                PartnerName = $"Partner {tradeNumber}"
            },
            new TrackingPlayerTradeEvent(
                sequence + 1,
                captureStartedAt.AddSeconds(sequence + 1),
                TrackingPlayerTradeEventKind.Update,
                tradeId)
            {
                Revision = 1,
                PartnerItems =
                [
                    new TrackingPlayerTradeItem(partnerItemIndex, 1)
                ]
            },
            new TrackingPlayerTradeEvent(
                sequence + 2,
                captureStartedAt.AddSeconds(sequence + 2),
                TrackingPlayerTradeEventKind.Finished,
                tradeId)
        ];
    }

    private static TrackingPacketSnapshot TradeSnapshot(
        DateTimeOffset captureStartedAt,
        IReadOnlyList<TrackingPlayerTradeEvent> events)
    {
        return EmptySnapshot(captureStartedAt) with
        {
            PlayerTradeEvents = events,
            LatestPlayerTradeEventSequence = events.Max(x => x.Sequence),
            CurrentPlayer = new TrackingPlayerIdentity(
                "PlayerOne",
                AlbionServerLocation.America),
            CurrentZone = new TrackingZoneIdentity(
                "@HIDEOUT@home",
                "T5_FOREST")
            {
                InstanceName = "Guild | Home"
            }
        };
    }

    private static TrackingPacketSnapshot EmptySnapshot(
        DateTimeOffset captureStartedAt)
    {
        return new TrackingPacketSnapshot(
            captureStartedAt.AddMinutes(1),
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt
        };
    }

    private static TradeRecord PersistedRecord(long id)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = CaptureStartedAt.UtcDateTime.Ticks + id,
            Type = TradeRecordType.ManualBuy,
            Description = "Recovered",
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = 10_000,
                Quantity = 1
            }
        };
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"trade-feature-adapter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class FakeTradeFilePicker(string? path)
        : ITradeFilePicker
    {
        public string? SuggestedFileName { get; private set; }

        public Task<string?> PickCsvExportFileAsync(
            string suggestedFileName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SuggestedFileName = suggestedFileName;
            return Task.FromResult(path);
        }
    }

    private sealed class BlockingTradeFilePicker : ITradeFilePicker
    {
        public async Task<string?> PickCsvExportFileAsync(
            string suggestedFileName,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    private sealed class FakeTradeConfirmationHost(bool result)
        : ITradeConfirmationHost
    {
        public List<TradeConfirmationRequest> Requests { get; } = [];

        public Task<bool> ConfirmAsync(
            TradeConfirmationRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(result);
        }
    }

    private sealed class CapturingTradeTextFileStore : ITradeTextFileStore
    {
        public string Content { get; private set; } = string.Empty;

        public Task WriteUtf8Async(
            string path,
            string content,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Content = content;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingTradeTextFileStore : ITradeTextFileStore
    {
        public Task WriteUtf8Async(
            string path,
            string content,
            CancellationToken cancellationToken)
        {
            throw new IOException("disk full");
        }
    }
}
