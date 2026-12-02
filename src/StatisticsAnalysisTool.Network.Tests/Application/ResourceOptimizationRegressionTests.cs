using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.ApplicationCore.Guild;
using StatisticsAnalysisTool.ApplicationCore.MapHistory;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ResourceOptimizationRegressionTests
{
    [Test]
    public async Task CurrentPlayerInformationHost_SharesInFlightLocalLookup_AndRetriesAfterFailure()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<PlayerInformationSearchEntry>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ControlledPlayerSource(gate);
        using var host = new CurrentPlayerInformationHost(
            source,
            currentDetectedServer: AlbionServerLocation.Europe);

        var first = host.LoadLocalPlayerAsync("HeroOne");
        var second = host.LoadLocalPlayerAsync("HeroOne");

        source.SearchCalls.Should().Be(1);

        gate.SetResult([CreateSearchEntry("id-1", "HeroOne")]);

        var states = await Task.WhenAll(first, second);
        source.SearchCalls.Should().Be(1);
        source.DetailCalls.Should().Be(1);
        states[0].LocalProfile!.SearchEntry.Name.Should().Be("HeroOne");
        states[1].LocalProfile!.SearchEntry.Name.Should().Be("HeroOne");

        // Verify failed lookup retries on next call instead of sticking.
        var failingSource = new FailOncePlayerSource();
        using var retryHost = new CurrentPlayerInformationHost(
            failingSource,
            currentDetectedServer: AlbionServerLocation.America);

        var failed = await retryHost.LoadLocalPlayerAsync("RetryHero");
        failed.LocalProfile.Should().BeNull();
        failed.LastError.Should().NotBeNullOrWhiteSpace();
        failingSource.SearchCalls.Should().Be(1);

        var recovered = await retryHost.LoadLocalPlayerAsync("RetryHero");
        failingSource.SearchCalls.Should().Be(2);
        recovered.LocalProfile.Should().NotBeNull();
        recovered.LocalProfile!.SearchEntry.Name.Should().Be("RetryHero");
    }

    [Test]
    public void DamageMeterRecoveryCoordinator_RecordsAndExportsCheckpointWithoutBuildingDisplayProjections()
    {
        var syncId = Guid.NewGuid();
        var coordinator = new DamageMeterRecoveryCoordinator();
        var initialSnapshot = new TrackingPacketAccumulator().CreateSnapshot(DateTimeOffset.UtcNow);
        var configured = coordinator.Configure(
            new DamageMeterRecoveryConfiguration(
                syncId,
                new TrackingDamageMeterPolicy(
                    IsTrackingActive: true,
                    OnlyDamageToPlayersCounts: false,
                    IsDamageMeterResetByMapChangeActive: false,
                    IsDamageMeterResetBeforeCombatActive: false,
                    IsSnapshotAfterMapChangeActive: true)),
            initialSnapshot,
            out _);
        configured.Should().BeTrue();

        var heroGuid = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        var mob = new TrackingCombatParticipant(200, TrackingCombatParticipantType.Mob)
        {
            Name = "Mob"
        };
        var hero = new TrackingCombatParticipant(100, TrackingCombatParticipantType.Player)
        {
            CharacterGuid = heroGuid,
            Name = "Hero",
            IsInParty = true,
            IsLocalPlayer = true
        };
        coordinator.Record(new TrackingCombatHealthEvent(
            1,
            now,
            mob,
            hero,
            -500,
            500,
            0,
            0,
            42));
        coordinator.Record(new TrackingCombatLifecycleEvent(
            1,
            now.AddSeconds(5),
            TrackingCombatLifecycleEventKind.ZoneChanged,
            1)
        {
            Zone = new TrackingZoneIdentity("4000", "4000")
        });

        var checkpoint = coordinator.ExportCheckpoint();
        checkpoint.Should().NotBeNull();
        checkpoint!.Players.Should().ContainSingle(p => p.Name == "Hero" && p.Damage == 500);
        checkpoint.AutomaticSnapshots.Should().HaveCount(1);
    }

    [Test]
    public void TrackingPacketAccumulator_SharesGatheringLocationSnapshotUntilZoneChanges()
    {
        var accumulator = new TrackingPacketAccumulator();
        var now = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 77L,
                [8] = "4000"
            }),
            now);

        accumulator.Add(
            new EventPacket((short)EventCodes.HarvestFinished, new Dictionary<byte, object>
            {
                [0] = 77L,
                [3] = 1001L,
                [4] = 500,
                [5] = 2,
                [6] = 0,
                [7] = 0
            }),
            now.AddSeconds(1));
        accumulator.Add(
            new EventPacket((short)EventCodes.HarvestFinished, new Dictionary<byte, object>
            {
                [0] = 77L,
                [3] = 1002L,
                [4] = 500,
                [5] = 3,
                [6] = 0,
                [7] = 0
            }),
            now.AddSeconds(2));

        var snapshot = accumulator.CreateSnapshot(now.AddSeconds(3));
        snapshot.GatheringEvents.Should().HaveCount(2);
        snapshot.GatheringEvents![0].Location.Should().BeSameAs(snapshot.GatheringEvents[1].Location);

        accumulator.Add(
            new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [0] = 77L,
                [8] = "4001"
            }),
            now.AddSeconds(4));
        accumulator.Add(
            new EventPacket((short)EventCodes.HarvestFinished, new Dictionary<byte, object>
            {
                [0] = 77L,
                [3] = 1003L,
                [4] = 500,
                [5] = 1,
                [6] = 0,
                [7] = 0
            }),
            now.AddSeconds(5));

        var afterMove = accumulator.CreateSnapshot(now.AddSeconds(6));
        afterMove.GatheringEvents.Should().HaveCount(3);
        afterMove.GatheringEvents![2].Location.Should().NotBeSameAs(afterMove.GatheringEvents[0].Location);
        afterMove.GatheringEvents[2].Location.JoinedMapIndexes.Should().Equal("4000", "4001");
    }

    [Test]
    public async Task SessionHosts_SkipCleanPeriodicAndShutdownSaves()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "sat-clean-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            var guildPath = Path.Combine(root, CurrentGuildStore.DefaultFileName);
            var mapPath = Path.Combine(root, CurrentMapHistoryStore.DefaultFileName);
            var storagePath = Path.Combine(root, CurrentStorageHistoryStore.DefaultFileName);

            var guildHost = new CurrentGuildSessionHost(new CurrentGuildStore(guildPath));
            await guildHost.LoadAsync();
            (await guildHost.SaveAsync()).Should().BeTrue();
            File.Exists(guildPath).Should().BeFalse("clean guild store should not write after load");

            await guildHost.AddManualEntryAsync("Vanguard", "Hero", 50, CurrentEnergyOperator.Deposit);
            (await guildHost.SaveAsync()).Should().BeTrue();
            File.Exists(guildPath).Should().BeTrue();
            var guildMtime = File.GetLastWriteTimeUtc(guildPath).AddMinutes(-5);
            File.SetLastWriteTimeUtc(guildPath, guildMtime);
            (await guildHost.StopAsync()).Should().BeTrue();
            File.GetLastWriteTimeUtc(guildPath).Should().Be(guildMtime);

            var mapHost = new CurrentMapHistorySessionHost(new CurrentMapHistoryStore(mapPath));
            await mapHost.LoadAsync();
            (await mapHost.SaveAsync()).Should().BeTrue();
            File.Exists(mapPath).Should().BeFalse("clean map history store should not write after load");

            var storageHost = new CurrentStorageHistorySessionHost(
                new CurrentStorageHistoryStore(storagePath));
            await storageHost.LoadAsync();
            (await storageHost.SaveAsync()).Should().BeTrue();
            File.Exists(storagePath).Should().BeFalse("clean storage history store should not write after load");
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
    public void TradeQueryService_WithSelection_ReusesAnalyticsAndUpdatesSelectionCounts()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var service = new TradeQueryService();
        var r1 = new TradeRecord
        {
            Id = 1,
            Ticks = now.AddHours(-2).Ticks,
            Type = TradeRecordType.InstantSell,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = 50_000 * 10_000L,
                Quantity = 1
            }
        };
        var r2 = new TradeRecord
        {
            Id = 2,
            Ticks = now.AddHours(-1).Ticks,
            Type = TradeRecordType.InstantBuy,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = 40_000 * 10_000L,
                Quantity = 1
            }
        };
        var sources = new[]
        {
            new TradeQuerySource(r1, TradeQueryMetadata.Empty),
            new TradeQuerySource(r2, TradeQueryMetadata.Empty)
        };
        var baseResult = service.Build(
            sources,
            TradeQueryOptions.CreateWindowsReset(now),
            now);

        var updated = service.WithSelection(baseResult, [1], now.AddSeconds(1));
        updated.SelectedCount.Should().Be(1);
        updated.Rows.Single(r => r.Record.Id == 1).IsSelected.Should().BeTrue();
        updated.Rows.Single(r => r.Record.Id == 2).IsSelected.Should().BeFalse();
        updated.Overview.Should().BeSameAs(baseResult.Overview);
        updated.ProfitOverTime.Should().BeSameAs(baseResult.ProfitOverTime);
        updated.ProfitByTimeOfDay.Should().BeSameAs(baseResult.ProfitByTimeOfDay);
        updated.Rankings.Should().BeSameAs(baseResult.Rankings);
        updated.LocationStatistics.Should().BeSameAs(baseResult.LocationStatistics);
    }

    private static PlayerInformationSearchEntry CreateSearchEntry(
        string id,
        string name) =>
        new(id, name, "g1", "Guild", "a1", "Ally", "AVATAR_01", "RING_01", 1000, 500, 2.0, 5, 0, 0);

    private static PlayerInformationDetails CreateDetails(
        string id,
        string name)
    {
        var emptyRegion = new PlayerInformationRegionStatistics(0, 0, 0);
        var gathering = new PlayerInformationGatheringStatistics(
            emptyRegion, emptyRegion, emptyRegion, emptyRegion, emptyRegion, emptyRegion);
        return new PlayerInformationDetails(
            id, name, "g1", "Guild", "a1", "Ally", "ALY", "AVATAR_01", "RING_01",
            1000, 500, 2.0,
            new PlayerInformationLifetimeStatistics(emptyRegion, gathering, emptyRegion, 0, null));
    }

    private sealed class ControlledPlayerSource(
        TaskCompletionSource<IReadOnlyList<PlayerInformationSearchEntry>> gate)
        : IPlayerInformationSource
    {
        public int SearchCalls { get; private set; }
        public int DetailCalls { get; private set; }

        public Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
            AlbionServerLocation server,
            string playerName,
            CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            return gate.Task;
        }

        public Task<PlayerInformationDetails> GetDetailsAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            DetailCalls++;
            return Task.FromResult(CreateDetails(playerId, "HeroOne"));
        }
    }

    private sealed class FailOncePlayerSource : IPlayerInformationSource
    {
        public int SearchCalls { get; private set; }

        public Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
            AlbionServerLocation server,
            string playerName,
            CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            if (SearchCalls == 1)
            {
                throw new HttpRequestException("transient timeout");
            }

            return Task.FromResult<IReadOnlyList<PlayerInformationSearchEntry>>([
                CreateSearchEntry("id-2", playerName)
            ]);
        }

        public Task<PlayerInformationDetails> GetDetailsAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(CreateDetails(playerId, "RetryHero"));
        }
    }
}
