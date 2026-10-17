using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LoggingFeatureAdapterTests
{
    private const string LootHeader =
        "timestamp_utc;looted_by__alliance;looted_by__guild;"
        + "looted_by__name;item_id;item_name;quantity;"
        + "looted_from__alliance;looted_from__guild;looted_from__name";

    [Test]
    public void Adapter_ConsumesRetainedSnapshotsAndReportsGapState()
    {
        var adapter = CreateAdapter();
        adapter.SetTrackingOptions(AllTracking, At(0));
        adapter.SetLoggingFilters(AllFilters, string.Empty, At(0));
        adapter.SetTrackingStatus(
            TrackingSessionStatus.Capturing,
            "Capturing.",
            At(1));

        var current = adapter.Apply(Snapshot(
            At(2),
            latestSequence: 2,
            Kill(2, At(2))));

        current.TrackingStatus.Should().Be(TrackingSessionStatus.Capturing);
        current.IsTrackingConnected.Should().BeTrue();
        current.Session.Notifications.Should().ContainSingle();
        current.SessionState.Should().Be(
            LoggingSessionPresentationState.Gap);
        current.Session.IsComplete.Should().BeFalse();
    }

    [Test]
    public async Task FileCommands_ProjectImportedComparedFilteredAndErrorStates()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var lootPath = Path.Combine(directory, "loot.csv");
            var invalidChestPath = Path.Combine(directory, "invalid.csv");
            var chestPath = Path.Combine(directory, "chest.csv");
            await File.WriteAllTextAsync(
                lootPath,
                LootHeader + "\n"
                + $"{At(10):O};;Guild;Alice;1;Fixture Sword;1;;;Victim");
            await File.WriteAllTextAsync(invalidChestPath, "bad,row");
            await File.WriteAllTextAsync(
                chestPath,
                "Date,Player,Item,Enchantment,Quality,Amount\n"
                + "08/02/2026 12:00:15,Alice,Fixture Sword,0,1,1");
            var picker = new FakeFilePicker();
            var adapter = CreateAdapter(picker: picker);

            picker.ImportPaths = [lootPath];
            var imported = await adapter.ImportLootLogFilesAsync(At(20));
            imported.ComparatorState.Should().Be(
                LootComparatorPresentationState.Imported);
            imported.Comparator.LootLogFileCount.Should().Be(1);

            picker.ImportPaths = [invalidChestPath];
            var failed = await adapter.ImportChestFilesAsync(At(21));
            failed.ComparatorState.Should().Be(
                LootComparatorPresentationState.Error);
            failed.Errors.Should().ContainSingle()
                .Which.Kind.Should().Be(
                    LoggingFeatureErrorKind.InvalidChestLog);
            failed.Errors[0].Message.Should().Be(
                "Invalid Chest-Log file skipped: invalid.csv");

            picker.ImportPaths = [chestPath];
            var recovered = await adapter.ImportChestFilesAsync(At(22));
            recovered.Errors.Should().BeEmpty();
            recovered.ComparatorState.Should().Be(
                LootComparatorPresentationState.Imported);

            var compared = adapter.Compare(At(23));
            compared.ComparatorState.Should().Be(
                LootComparatorPresentationState.Compared);
            compared.Comparator.HasCompared.Should().BeTrue();

            var filtered = adapter.SetComparatorFilters(
                LootComparatorFilterOptions.WindowsDefaults with
                {
                    ShowResolved = false
                },
                At(24));
            filtered.ComparatorState.Should().Be(
                LootComparatorPresentationState.Filtered);

            adapter.RemovePlayer("Alice", At(25));
            adapter.ClearChestLogs(At(26));
            var empty = adapter.ClearLootLogs(At(27));
            empty.ComparatorState.Should().Be(
                LootComparatorPresentationState.Empty);
            empty.Comparator.Players.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Import_ContinuesPastFileReadFailureAndLocalizesIt()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var lootPath = Path.Combine(directory, "loot.csv");
            var missingPath = Path.Combine(directory, "missing.csv");
            await File.WriteAllTextAsync(
                lootPath,
                LootHeader + "\n"
                + $"{At(10):O};;Guild;Alice;1;Fixture Sword;1;;;Victim");
            var picker = new FakeFilePicker
            {
                ImportPaths = [missingPath, lootPath]
            };
            var adapter = CreateAdapter(picker: picker);

            var result = await adapter.ImportLootLogFilesAsync(At(20));

            result.Comparator.LootLogFileCount.Should().Be(1);
            result.Comparator.LootLogItemCount.Should().Be(1);
            result.ComparatorState.Should().Be(
                LootComparatorPresentationState.Error);
            result.Errors.Should().ContainSingle()
                .Which.Should().Match<LoggingFeatureError>(error =>
                    error.Kind == LoggingFeatureErrorKind.FileRead
                    && error.SourceName == "missing.csv"
                    && error.Message.Contains("missing.csv"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task Reset_IsCommittedOnlyAfterHostConfirmation()
    {
        var confirmation = new FakeConfirmationHost();
        var adapter = CreateAdapter(confirmation: confirmation);
        adapter.SetTrackingOptions(AllTracking, At(0));
        adapter.Apply(Snapshot(At(1), 1, Kill(1, At(1))));
        var request = new LoggingConfirmationRequest(
            LoggingConfirmationKind.ResetNotifications,
            "Reset",
            "Are you sure?");

        confirmation.Result = false;
        var rejected = await adapter.ResetAsync(request, At(2));
        rejected.Session.Notifications.Should().ContainSingle();

        confirmation.Result = true;
        var accepted = await adapter.ResetAsync(request, At(3));
        accepted.Session.Notifications.Should().BeEmpty();
        accepted.SessionState.Should().Be(
            LoggingSessionPresentationState.Empty);
        confirmation.Requests.Should().Equal(request, request);
    }

    [Test]
    public async Task ExportAndClipboard_UseHostBoundariesAndWindowsUtf8Bom()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var exportPath = Path.Combine(directory, "logging.csv");
            var picker = new FakeFilePicker { ExportPath = exportPath };
            var clipboard = new FakeClipboardHost();
            var adapter = CreateAdapter(
                picker: picker,
                clipboard: clipboard);
            adapter.SetTrackingOptions(AllTracking, At(0));
            adapter.Apply(Snapshot(At(1), 1, Kill(1, At(1))));

            var exported = await adapter.ExportAsync(
                LoggingExportFormat.Csv,
                At(2));
            var bytes = await File.ReadAllBytesAsync(exportPath);

            exported.Errors.Should().BeEmpty();
            bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
            (await File.ReadAllTextAsync(exportPath)).Should().Contain(
                "timestamp_utc;looted_by__alliance");
            picker.SuggestedFileName.Should().Be(
                "log-2026-08-02-12-00-02utc.csv");

            await adapter.CopyExportAsync(
                LoggingExportFormat.Json,
                At(3));
            clipboard.Text.Should().Contain("\"schema_version\": 2");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PastedChestErrors_UseTheLocalizedTextMessage()
    {
        var adapter = CreateAdapter();

        var result = await adapter.ImportChestTextAsync("not chest data");

        result.ComparatorState.Should().Be(
            LootComparatorPresentationState.Error);
        result.Errors.Should().ContainSingle();
        result.Errors[0].Message.Should().Be(
            "Invalid chest log text was not loaded.");
    }

    [Test]
    public async Task DialogFailure_ReturnsDeterministicErrorAndClearsBusyState()
    {
        var picker = new FakeFilePicker
        {
            Failure = new InvalidOperationException("picker unavailable")
        };
        var adapter = CreateAdapter(picker: picker);

        var result = await adapter.ImportChestFilesAsync();

        result.IsBusy.Should().BeFalse();
        result.ComparatorState.Should().Be(
            LootComparatorPresentationState.Error);
        result.Errors.Should().ContainSingle()
            .Which.Kind.Should().Be(
                LoggingFeatureErrorKind.HostOperation);
        result.Errors[0].Message.Should().Contain("picker unavailable");
    }

    [Test]
    public async Task StoredStateCommands_SaveLoadConfirmReplaceAndDelete()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var lootPath = Path.Combine(directory, "loot.csv");
            var chestPath = Path.Combine(directory, "chest.csv");
            await WriteComparatorFilesAsync(
                lootPath,
                chestPath,
                "SavedPlayer",
                At(10));
            var picker = new FakeFilePicker();
            var confirmation = new FakeConfirmationHost();
            var stateStore = new LootComparatorStateStore(
                Path.Combine(directory, "states"));
            var adapter = CreateAdapter(
                picker,
                confirmation,
                stateStore: stateStore);
            picker.ImportPaths = [lootPath];
            await adapter.ImportLootLogFilesAsync(At(20));
            picker.ImportPaths = [chestPath];
            await adapter.ImportChestFilesAsync(At(21));

            var saved = await adapter.SaveStateAsync(
                "  Guild Chest  ",
                At(22));

            saved.StoredStates.Should().ContainSingle()
                .Which.Name.Should().Be("Guild Chest");
            saved.SelectedStoredState.Should().NotBeNull();
            saved.CanLoadState.Should().BeTrue();
            saved.CanDeleteState.Should().BeTrue();

            adapter.ClearChestLogs(At(23));
            adapter.ClearLootLogs(At(24));
            var request = new LoggingConfirmationRequest(
                LoggingConfirmationKind.ReplaceComparatorState,
                "Load",
                "Replace?");
            var loaded = await adapter.LoadSelectedStateAsync(request, At(25));
            loaded.Comparator.Players.Should().ContainSingle()
                .Which.PlayerName.Should().Be("SavedPlayer");
            loaded.Comparator.ChestLogEntries.Should().ContainSingle();
            confirmation.Requests.Should().BeEmpty();

            var oldLootPath = Path.Combine(directory, "old-loot.csv");
            var oldChestPath = Path.Combine(directory, "old-chest.csv");
            await WriteComparatorFilesAsync(
                oldLootPath,
                oldChestPath,
                "OldPlayer",
                At(40));
            adapter.ClearChestLogs(At(41));
            adapter.ClearLootLogs(At(42));
            picker.ImportPaths = [oldLootPath];
            await adapter.ImportLootLogFilesAsync(At(43));

            confirmation.Result = false;
            var rejected = await adapter.LoadSelectedStateAsync(
                request,
                At(44));
            rejected.Comparator.Players.Should().ContainSingle()
                .Which.PlayerName.Should().Be("OldPlayer");

            confirmation.Result = true;
            var replaced = await adapter.LoadSelectedStateAsync(
                request,
                At(45));
            replaced.Comparator.Players.Should().ContainSingle()
                .Which.PlayerName.Should().Be("SavedPlayer");

            confirmation.Result = false;
            var deleteRequest = request with
            {
                Kind = LoggingConfirmationKind.DeleteComparatorState,
                Title = "Delete"
            };
            (await adapter.DeleteSelectedStateAsync(deleteRequest, At(46)))
                .StoredStates.Should().ContainSingle();
            confirmation.Result = true;
            var deleted = await adapter.DeleteSelectedStateAsync(
                deleteRequest,
                At(47));
            deleted.StoredStates.Should().BeEmpty();
            deleted.SelectedStoredState.Should().BeNull();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task CorruptStoredState_DoesNotReplaceCurrentLogs()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var lootPath = Path.Combine(directory, "loot.csv");
            var chestPath = Path.Combine(directory, "chest.csv");
            await WriteComparatorFilesAsync(
                lootPath,
                chestPath,
                "SavedPlayer",
                At(10));
            var picker = new FakeFilePicker();
            var confirmation = new FakeConfirmationHost { Result = true };
            var stateStore = new LootComparatorStateStore(
                Path.Combine(directory, "states"));
            var adapter = CreateAdapter(
                picker,
                confirmation,
                stateStore: stateStore);
            picker.ImportPaths = [lootPath];
            await adapter.ImportLootLogFilesAsync(At(20));
            var saved = await adapter.SaveStateAsync("Corrupt", At(21));
            await File.WriteAllTextAsync(
                saved.SelectedStoredState!.LootLogFilePath,
                "invalid loot log");

            var result = await adapter.LoadSelectedStateAsync(
                new LoggingConfirmationRequest(
                    LoggingConfirmationKind.ReplaceComparatorState,
                    "Load",
                    "Replace?"),
                At(22));

            result.Comparator.Players.Should().ContainSingle()
                .Which.PlayerName.Should().Be("SavedPlayer");
            result.ComparatorState.Should().Be(
                LootComparatorPresentationState.Error);
            result.Errors.Should().ContainSingle()
                .Which.Kind.Should().Be(LoggingFeatureErrorKind.StateLoad);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static LoggingFeatureAdapter CreateAdapter(
        FakeFilePicker? picker = null,
        FakeConfirmationHost? confirmation = null,
        FakeClipboardHost? clipboard = null,
        LootComparatorStateStore? stateStore = null)
    {
        var adapter = new LoggingFeatureAdapter(
            new LoggingHostServices(
                picker ?? new FakeFilePicker(),
                new Utf8LoggingTextFileStore(),
                confirmation ?? new FakeConfirmationHost(),
                clipboard ?? new FakeClipboardHost(),
                new LocalizedLoggingHostText(key => key)),
            At(0),
            stateStore);
        adapter.SetMetadata(Catalog, WorldCatalog.Empty, "en-US", At(0));
        return adapter;
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset createdAt,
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
            CaptureStartedAt = At(0),
            LoggingEvents = events,
            LatestLoggingEventSequence = latestSequence
        };
    }

    private static TrackingLoggingEvent Kill(
        long sequence,
        DateTimeOffset observedAt)
    {
        return new TrackingLoggingEvent(
            sequence,
            observedAt,
            TrackingLoggingEventKind.Kill)
        {
            DiedName = "Victim",
            DiedGuild = "Other Guild",
            KilledBy = "PlayerOne",
            KilledByGuild = "Guild",
            Server = AlbionServerLocation.America
        };
    }

    private static LoggingTrackingOptions AllTracking { get; } = new(
        false,
        true,
        true,
        true,
        true,
        string.Empty);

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

    private static ItemCatalog Catalog { get; } = new(
    [
        new ItemCatalogEntry(
            1,
            "T4_SWORD",
            new Dictionary<string, string>
            {
                ["en-US"] = "Fixture Sword"
            },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Weapon,
            ShopCategory = "weapons",
            ShopSubCategory1 = "sword"
        }
    ]);

    private static DateTimeOffset At(int seconds) =>
        new DateTimeOffset(
            2026,
            8,
            2,
            12,
            0,
            0,
            TimeSpan.Zero).AddSeconds(seconds);

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"logging-adapter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task WriteComparatorFilesAsync(
        string lootPath,
        string chestPath,
        string playerName,
        DateTimeOffset lootAt)
    {
        await File.WriteAllTextAsync(
            lootPath,
            LootHeader + "\n"
            + $"{lootAt:O};;Guild;{playerName};1;Fixture Sword;1;;;Victim");
        await File.WriteAllTextAsync(
            chestPath,
            "Date,Player,Item,Enchantment,Quality,Amount\n"
            + $"{lootAt.AddSeconds(5):MM/dd/yyyy HH:mm:ss},{playerName},"
            + "Fixture Sword,0,1,1");
    }

    private sealed class FakeFilePicker : ILoggingFilePicker
    {
        public IReadOnlyList<string> ImportPaths { get; set; } = [];
        public string? ExportPath { get; set; }
        public Exception? Failure { get; set; }
        public string SuggestedFileName { get; private set; } = string.Empty;

        public Task<IReadOnlyList<string>> PickImportFilesAsync(
            LoggingImportKind kind,
            CancellationToken cancellationToken)
        {
            return Failure is null
                ? Task.FromResult(ImportPaths)
                : Task.FromException<IReadOnlyList<string>>(Failure);
        }

        public Task<string?> PickExportFileAsync(
            LoggingExportFormat format,
            string suggestedFileName,
            CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                return Task.FromException<string?>(Failure);
            }

            SuggestedFileName = suggestedFileName;
            return Task.FromResult(ExportPath);
        }
    }

    private sealed class FakeConfirmationHost : ILoggingConfirmationHost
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

    private sealed class FakeClipboardHost : ILoggingClipboardHost
    {
        public string Text { get; private set; } = string.Empty;

        public Task SetTextAsync(
            string text,
            CancellationToken cancellationToken)
        {
            Text = text;
            return Task.CompletedTask;
        }
    }
}
