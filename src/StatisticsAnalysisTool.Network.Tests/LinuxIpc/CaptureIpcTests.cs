using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxIpc;

[TestFixture]
[Platform("Linux")]
[SupportedOSPlatform("linux")]
public class CaptureIpcTests
{
    [Test]
    public void Protocol_RoundTripsCurrentSessionUpdate()
    {
        var update = CreateUpdate("round-trip");

        var json = CaptureIpcProtocol.SerializeUpdate(42, update);
        var result = CaptureIpcProtocol.Deserialize(json);

        result.ProtocolVersion.Should().Be(CaptureIpcProtocol.CurrentVersion);
        result.Kind.Should().Be(CaptureIpcMessageKind.SessionUpdate);
        result.Sequence.Should().Be(42);
        result.Update.Should().BeEquivalentTo(update);
        var roundTrippedUpdate = result.Update!;
        var roundTrippedSnapshot = roundTrippedUpdate.Snapshot!;
        roundTrippedSnapshot.DetectedServer.Should()
            .Be(AlbionServerLocation.America);
        roundTrippedSnapshot.CurrentPlayer.ObjectId.Should().Be(1562);
        roundTrippedSnapshot.CurrentZone.WorldMapDataType.Should()
            .Be("MISTS_T7_EPIC");
        roundTrippedSnapshot.CurrentZone.InstanceName.Should()
            .Be("Guild | Home");
        roundTrippedSnapshot.CurrentZone.MistsRarity.Should()
            .Be(TrackingMistsRarity.Epic);
        roundTrippedSnapshot.EstimatedMarketValueEvents
            .Should().ContainSingle();
        roundTrippedSnapshot.GatheringEvents.Should().ContainSingle()
            .Which.EstimatedMarketValueInternal.Should().Be(1_250_000);
        roundTrippedSnapshot.CombatHealthEvents.Should().ContainSingle()
            .Which.Causer.CharacterGuid.Should().Be(
                Guid.Parse("2793d74e-c37e-4b84-b08a-90c0e6090819"));
        roundTrippedSnapshot.CombatLifecycleEvents.Should().ContainSingle()
            .Which.Zone.Should().Be(
                JoinZone("T5_FOREST_RED", "1001"));
        roundTrippedSnapshot.DungeonEvents.Should().HaveCount(7);
        roundTrippedSnapshot.DungeonEvents.Select(dungeonEvent =>
                dungeonEvent.Kind)
            .Should().Equal(
                TrackingDungeonEventKind.PointOfInterestDiscovered,
                TrackingDungeonEventKind.PointOfInterestOpened,
                TrackingDungeonEventKind.LocalPlayerLootedItem,
                TrackingDungeonEventKind.MobDiscovered,
                TrackingDungeonEventKind.PlayerDied,
                TrackingDungeonEventKind.ExpeditionCheckPointUpdated,
                TrackingDungeonEventKind.BrecilienStandingGained);
        roundTrippedSnapshot.DungeonEvents[2].Should().Match<
            TrackingDungeonEvent>(dungeonEvent =>
            dungeonEvent.ObjectId == 2716
            && dungeonEvent.ContainerObjectId == 4769
            && dungeonEvent.ItemIndex == 2715
            && dungeonEvent.Quantity == 2
            && dungeonEvent.EstimatedMarketValueInternal == 1_250_000);
        roundTrippedSnapshot.DungeonEvents[4].Should().Match<
            TrackingDungeonEvent>(dungeonEvent =>
            dungeonEvent.LocalPlayerName == "PlayerOne"
            && dungeonEvent.DiedName == "Opponent"
            && dungeonEvent.KilledBy == "PlayerOne");
        roundTrippedSnapshot.DungeonEvents[5].CheckPointStatus.Should()
            .Be(TrackingDungeonCheckPointStatus.Active);
        roundTrippedSnapshot.DungeonEvents[6].StandingPointsInternal.Should()
            .Be(11_575_080);
        roundTrippedSnapshot.LatestDungeonEventSequence.Should().Be(7);
        roundTrippedSnapshot.LoggingEvents.Select(loggingEvent =>
                loggingEvent.Kind)
            .Should().Equal(
                TrackingLoggingEventKind.Fame,
                TrackingLoggingEventKind.FactionStanding,
                TrackingLoggingEventKind.Kill);
        roundTrippedSnapshot.LatestLoggingEventSequence.Should().Be(3);
        roundTrippedSnapshot.PlayerTradeEvents.Should().HaveCount(4);
        roundTrippedSnapshot.PlayerTradeEvents.Select(tradeEvent =>
                tradeEvent.Kind)
            .Should().Equal(
                TrackingPlayerTradeEventKind.Invitation,
                TrackingPlayerTradeEventKind.Update,
                TrackingPlayerTradeEventKind.Cancelled,
                TrackingPlayerTradeEventKind.Finished);
        roundTrippedSnapshot.PlayerTradeEvents[1].Should().Match<
            TrackingPlayerTradeEvent>(tradeEvent =>
            tradeEvent.TradeId == 9001
            && tradeEvent.Revision == 3
            && tradeEvent.LocalSilverInternal == 20_000
            && tradeEvent.PartnerSilverInternal == 30_000
            && tradeEvent.LocalItems.Count == 1
            && tradeEvent.LocalItems[0]
                == new TrackingPlayerTradeItem(2715, 2)
            && tradeEvent.PartnerItems.Count == 1
            && tradeEvent.PartnerItems[0]
                == new TrackingPlayerTradeItem(2716, 1));
        roundTrippedSnapshot.LatestPlayerTradeEventSequence.Should().Be(4);
        roundTrippedSnapshot.TradeMailEvents.Should().HaveCount(2);
        roundTrippedSnapshot.TradeMailEvents.Select(mailEvent =>
                mailEvent.Kind)
            .Should().Equal(
                TrackingTradeMailEventKind.Metadata,
                TrackingTradeMailEventKind.Content);
        roundTrippedSnapshot.TradeMailEvents[0].Should().Match<
            TrackingTradeMailEvent>(mailEvent =>
            mailEvent.MailId == 9101
            && mailEvent.Guid
                == Guid.Parse("dadb8203-2403-4e8f-a039-37726423b20e")
            && mailEvent.Subject == "Bridgewatch Market"
            && mailEvent.MailTypeText
                == "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"
            && mailEvent.MailTicks == 638923248000000000L);
        roundTrippedSnapshot.TradeMailEvents[1].Content.Should()
            .Be("2|T6_MAIN_SWORD|900000|450000");
        roundTrippedSnapshot.LatestTradeMailEventSequence.Should().Be(2);
        roundTrippedSnapshot.MarketEvents.Should().HaveCount(2);
        roundTrippedSnapshot.MarketEvents.Select(marketEvent =>
                marketEvent.Kind)
            .Should().Equal(
                TrackingMarketEventKind.OffersSnapshot,
                TrackingMarketEventKind.Buy);
        roundTrippedSnapshot.MarketEvents[0].AuctionEntriesJson.Should()
            .ContainSingle().Which.Should().Contain("T6_MAIN_SWORD");
        roundTrippedSnapshot.MarketEvents[1].Should().Match<
            TrackingMarketEvent>(marketEvent =>
            marketEvent.AuctionId == 9201
            && marketEvent.Amount == 2
            && marketEvent.ClusterIndex == "1001");
        roundTrippedSnapshot.LatestMarketEventSequence.Should().Be(2);
        roundTrippedSnapshot.BuildingTradeEvents.Should().HaveCount(4);
        roundTrippedSnapshot.BuildingTradeEvents.Select(buildingEvent =>
                buildingEvent.Kind)
            .Should().Equal(
                TrackingBuildingTradeEventKind.BuildingInfosReset,
                TrackingBuildingTradeEventKind.Registered,
                TrackingBuildingTradeEventKind.ActionStarted,
                TrackingBuildingTradeEventKind.ActionFinished);
        roundTrippedSnapshot.BuildingTradeEvents[0].Should().Match<
            TrackingBuildingTradeEvent>(buildingEvent =>
            buildingEvent.LocalUserObjectId == 1562
            && buildingEvent.ClusterIndex == "1001");
        roundTrippedSnapshot.BuildingTradeEvents[2].Should().Match<
            TrackingBuildingTradeEvent>(buildingEvent =>
            buildingEvent.BuildingObjectId == 442
            && buildingEvent.InternalTotalPrice == 530_000
            && buildingEvent.ActionType == 2);
        roundTrippedSnapshot.LatestBuildingTradeEventSequence.Should().Be(4);
        roundTrippedSnapshot.DamageMeterRecoveryCheckpoint.Should()
            .NotBeNull();
        roundTrippedSnapshot.DamageMeterRecoveryCheckpoint!.Players
            .Should().ContainSingle()
            .Which.Damage.Should().Be(13);
        roundTrippedSnapshot.DamageMeterRecoveryCheckpoint.Players
            .Single().BiggestHit.Should().Be(13);
        roundTrippedSnapshot.DamageMeterRecoveryCheckpoint.Players
            .Single().RecentDamageEvents.Should().ContainSingle()
            .Which.Value.Should().Be(13);
        roundTrippedSnapshot.DamageMeterRecoveryCheckpoint
            .LocalPlayerObjectId.Should().Be(1562);
        roundTrippedSnapshot.DamageMeterRecoveryCheckpoint
            .YourStatsObjects.Should().ContainSingle()
            .Which.BiggestHit.Should().Be(13);
    }

    [Test]
    public void Protocol_RejectsAnIncompatibleVersion()
    {
        var json = CaptureIpcProtocol
            .SerializeUpdate(1, CreateUpdate("version"))
            .Replace(
                $"\"ProtocolVersion\":{CaptureIpcProtocol.CurrentVersion}",
                "\"ProtocolVersion\":999",
                StringComparison.Ordinal);

        var action = () => CaptureIpcProtocol.Deserialize(json);

        action.Should()
            .Throw<CaptureIpcVersionException>()
            .Which.ActualVersion.Should().Be(999);
    }

    [Test]
    public void Protocol_DefaultsPlayerTradeStreamWhenOlderV2PeerOmitsIt()
    {
        var root = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(
            1,
            CreateUpdate("older-v2")))!.AsObject();
        var snapshot = root["Update"]!["Snapshot"]!.AsObject();
        snapshot.Remove("PlayerTradeEvents");
        snapshot.Remove("LatestPlayerTradeEventSequence");

        var result = CaptureIpcProtocol.Deserialize(root.ToJsonString());

        result.Update!.Snapshot!.PlayerTradeEvents.Should().BeEmpty();
        result.Update.Snapshot.LatestPlayerTradeEventSequence.Should().BeNull();
    }

    [Test]
    public void Protocol_DefaultsTradeMailStreamWhenOlderV2PeerOmitsIt()
    {
        var root = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(
            1,
            CreateUpdate("older-v2-mail")))!.AsObject();
        var snapshot = root["Update"]!["Snapshot"]!.AsObject();
        snapshot.Remove("TradeMailEvents");
        snapshot.Remove("LatestTradeMailEventSequence");

        var result = CaptureIpcProtocol.Deserialize(root.ToJsonString());

        result.Update!.Snapshot!.TradeMailEvents.Should().BeEmpty();
        result.Update.Snapshot.LatestTradeMailEventSequence.Should().BeNull();
    }

    [Test]
    public void Protocol_DefaultsMarketStreamWhenOlderV2PeerOmitsIt()
    {
        var root = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(
            1,
            CreateUpdate("older-v2-market")))!.AsObject();
        var snapshot = root["Update"]!["Snapshot"]!.AsObject();
        snapshot.Remove("MarketEvents");
        snapshot.Remove("LatestMarketEventSequence");

        var result = CaptureIpcProtocol.Deserialize(root.ToJsonString());

        result.Update!.Snapshot!.MarketEvents.Should().BeEmpty();
        result.Update.Snapshot.LatestMarketEventSequence.Should().BeNull();
    }

    [Test]
    public void Protocol_DefaultsBuildingTradeStreamWhenOlderV2PeerOmitsIt()
    {
        var root = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(
            1,
            CreateUpdate("older-v2-building-trade")))!.AsObject();
        var snapshot = root["Update"]!["Snapshot"]!.AsObject();
        snapshot.Remove("BuildingTradeEvents");
        snapshot.Remove("LatestBuildingTradeEventSequence");

        var result = CaptureIpcProtocol.Deserialize(root.ToJsonString());

        result.Update!.Snapshot!.BuildingTradeEvents.Should().BeEmpty();
        result.Update.Snapshot.LatestBuildingTradeEventSequence
            .Should().BeNull();
    }

    [Test]
    public void Protocol_RoundTripsTypedCommandAndResultEnvelopes()
    {
        var synchronizationId = Guid.NewGuid();
        var command = new CaptureSessionCommand(
            Guid.NewGuid(),
            CaptureSessionCommandKind.ConfigureDamageMeterRecovery)
        {
            DamageMeterConfiguration =
                new DamageMeterRecoveryConfiguration(
                    synchronizationId,
                    new TrackingDamageMeterPolicy(
                        true,
                        false,
                        true,
                        false,
                        true))
        };
        var commandMessage = CaptureIpcProtocol.Deserialize(
            CaptureIpcProtocol.SerializeCommand(7, command));
        var commandResult = new CaptureSessionCommandResult(
            command.CommandId,
            CaptureSessionCommandStatus.Completed,
            "stopped");
        var resultMessage = CaptureIpcProtocol.Deserialize(
            CaptureIpcProtocol.SerializeCommandResult(8, commandResult));

        commandMessage.Kind.Should().Be(CaptureIpcMessageKind.Command);
        commandMessage.Command.Should().Be(command);
        commandMessage.Command!.DamageMeterConfiguration!.Policy
            .IsDamageMeterResetByMapChangeActive.Should().BeTrue();
        resultMessage.Kind.Should().Be(CaptureIpcMessageKind.CommandResult);
        resultMessage.CommandResult.Should().Be(commandResult);
    }

    [Test]
    public async Task ClientAndServer_AuthenticatePeerAndAcknowledgeCommandsIdempotently()
    {
        var testDirectory = CreatePrivateTestDirectory();
        var socketPath = Path.Combine(testDirectory, CaptureIpcPaths.SocketFileName);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var handlerCalls = 0;
        var server = CaptureIpcServer.Start(
            socketPath,
            () => CreateUpdate("command-ready"),
            TimeSpan.FromMilliseconds(25),
            (command, _) =>
            {
                Interlocked.Increment(ref handlerCalls);
                return Task.FromResult(new CaptureSessionCommandResult(
                    command.CommandId,
                    CaptureSessionCommandStatus.Completed,
                    "acknowledged"));
            });
        await using var asyncServer = server;
        var serverTask = server.RunAsync(cancellation.Token);
        var client = new CaptureIpcClient(
            socketPath,
            TimeSpan.FromMilliseconds(25),
            TimeSpan.FromSeconds(2));
        var service = new TrackingSessionService(client);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Updated += (_, update) =>
        {
            if (update.Status == TrackingSessionStatus.Capturing)
            {
                connected.TrySetResult();
            }
        };
        var clientTask = service.RunAsync(cancellation.Token);

        try
        {
            await connected.Task.WaitAsync(cancellation.Token);
            var command = new CaptureSessionCommand(
                Guid.NewGuid(),
                CaptureSessionCommandKind.StopCapture);

            var first = await client.SendAsync(command, cancellation.Token);
            var duplicate = await client.SendAsync(command, cancellation.Token);

            first.Status.Should().Be(CaptureSessionCommandStatus.Completed);
            duplicate.Should().Be(first);
            handlerCalls.Should().Be(1);
        }
        finally
        {
            await cancellation.CancelAsync();
            await clientTask;
            await serverTask;
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Test]
    public async Task ClientAndServer_ExecuteSimultaneousDuplicateCommandOnlyOnce()
    {
        var testDirectory = CreatePrivateTestDirectory();
        var socketPath = Path.Combine(testDirectory, CaptureIpcPaths.SocketFileName);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var releaseHandler = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlerCalls = 0;
        await using var server = CaptureIpcServer.Start(
            socketPath,
            () => CreateUpdate("command-ready"),
            TimeSpan.FromMilliseconds(25),
            async (command, token) =>
            {
                Interlocked.Increment(ref handlerCalls);
                await releaseHandler.Task.WaitAsync(token);
                return new CaptureSessionCommandResult(
                    command.CommandId,
                    CaptureSessionCommandStatus.Completed,
                    "acknowledged");
            });
        var serverTask = server.RunAsync(cancellation.Token);
        var firstClient = new CaptureIpcClient(
            socketPath,
            TimeSpan.FromMilliseconds(25),
            TimeSpan.FromSeconds(2));
        var secondClient = new CaptureIpcClient(
            socketPath,
            TimeSpan.FromMilliseconds(25),
            TimeSpan.FromSeconds(2));
        var firstService = new TrackingSessionService(firstClient);
        var secondService = new TrackingSessionService(secondClient);
        var firstConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnFirstUpdate(object? _, TrackingSessionUpdate update)
        {
            if (update.Status == TrackingSessionStatus.Capturing)
            {
                firstConnected.TrySetResult();
            }
        }

        void OnSecondUpdate(object? _, TrackingSessionUpdate update)
        {
            if (update.Status == TrackingSessionStatus.Capturing)
            {
                secondConnected.TrySetResult();
            }
        }

        firstService.Updated += OnFirstUpdate;
        secondService.Updated += OnSecondUpdate;
        var firstReadTask = firstService.RunAsync(cancellation.Token);
        var secondReadTask = secondService.RunAsync(cancellation.Token);

        try
        {
            await Task.WhenAll(firstConnected.Task, secondConnected.Task)
                .WaitAsync(cancellation.Token);
            var command = new CaptureSessionCommand(
                Guid.NewGuid(),
                CaptureSessionCommandKind.StopCapture);
            var first = firstClient.SendAsync(command, cancellation.Token);
            var second = secondClient.SendAsync(command, cancellation.Token);
            await Task.Delay(50, cancellation.Token);
            handlerCalls.Should().Be(1);
            releaseHandler.TrySetResult();

            var results = await Task.WhenAll(first, second);

            results.Should().OnlyContain(x => x.Status == CaptureSessionCommandStatus.Completed);
            handlerCalls.Should().Be(1);
        }
        finally
        {
            releaseHandler.TrySetResult();
            await cancellation.CancelAsync();
            await Task.WhenAll(firstReadTask, secondReadTask, serverTask);
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Test]
    public async Task Server_RejectsClientWithUnauthorizedUserId()
    {
        var testDirectory = CreatePrivateTestDirectory();
        var socketPath = Path.Combine(testDirectory, CaptureIpcPaths.SocketFileName);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var server = CaptureIpcServer.Start(
            socketPath,
            () => CreateUpdate("must-not-be-delivered"),
            TimeSpan.FromHours(1),
            authorizedClientUserId: uint.MaxValue);
        var serverTask = server.RunAsync(cancellation.Token);
        var client = new CaptureIpcClient(socketPath, TimeSpan.FromHours(1));
        await using var updates = client.ReadAllAsync(cancellation.Token).GetAsyncEnumerator();

        try
        {
            (await updates.MoveNextAsync()).Should().BeTrue();
            updates.Current.Status.Should().Be(TrackingSessionStatus.Connecting);
            (await updates.MoveNextAsync()).Should().BeTrue();
            updates.Current.Status.Should().Be(TrackingSessionStatus.Disconnected);
        }
        finally
        {
            await cancellation.CancelAsync();
            await serverTask;
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Test]
    public async Task Client_WhenHelperIsAbsent_ReportsStableFriendlyStatus()
    {
        var socketPath = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-missing-{Guid.NewGuid():N}",
            CaptureIpcPaths.SocketFileName);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var client = new CaptureIpcClient(socketPath, TimeSpan.FromHours(1));
        await using var updates = client.ReadAllAsync(cancellation.Token).GetAsyncEnumerator();

        (await updates.MoveNextAsync()).Should().BeTrue();
        updates.Current.Status.Should().Be(TrackingSessionStatus.Connecting);
        (await updates.MoveNextAsync()).Should().BeTrue();
        updates.Current.Status.Should().Be(TrackingSessionStatus.Disconnected);
        updates.Current.Message.Should().Be("Capture helper is not running");
    }

    [Test]
    public async Task Client_SendWhenHelperIsAbsent_ReturnsDisconnected()
    {
        var socketPath = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-missing-{Guid.NewGuid():N}",
            CaptureIpcPaths.SocketFileName);
        var client = new CaptureIpcClient(socketPath);

        var result = await client.SendAsync(CaptureSessionCommandKind.StartCapture);

        result.Status.Should().Be(CaptureSessionCommandStatus.Disconnected);
    }

    [Test]
    public async Task Client_ReconnectsAndReceivesUpdatesAfterServerRestart()
    {
        var testDirectory = CreatePrivateTestDirectory();
        var socketPath = Path.Combine(testDirectory, CaptureIpcPaths.SocketFileName);

        using var testCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var currentUpdate = CreateUpdate("first");
        var client = new CaptureIpcClient(socketPath, TimeSpan.FromMilliseconds(25));
        await using var updates = client.ReadAllAsync(testCancellation.Token).GetAsyncEnumerator();

        try
        {
            await using (var firstServer = CaptureIpcServer.Start(
                             socketPath,
                             () => currentUpdate,
                             TimeSpan.FromHours(1)))
            {
                using var firstServerCancellation = new CancellationTokenSource();
                var firstServerTask = firstServer.RunAsync(firstServerCancellation.Token);

                var first = await ReadUntilAsync(
                    updates,
                    x => x.Status == TrackingSessionStatus.Capturing,
                    testCancellation.Token);
                first.Message.Should().Be("first");

                currentUpdate = CreateUpdate("published");
                await firstServer.PublishCurrentAsync(testCancellation.Token);
                var published = await ReadUntilAsync(
                    updates,
                    x => x.Status == TrackingSessionStatus.Capturing && x.Message == "published",
                    testCancellation.Token);
                published.Message.Should().Be("published");

                firstServerCancellation.Cancel();
                await firstServerTask;
            }

            var disconnected = await ReadUntilAsync(
                updates,
                x => x.Status == TrackingSessionStatus.Disconnected,
                testCancellation.Token);
            disconnected.Status.Should().Be(TrackingSessionStatus.Disconnected);

            currentUpdate = CreateUpdate("second");
            await using (var secondServer = CaptureIpcServer.Start(
                             socketPath,
                             () => currentUpdate,
                             TimeSpan.FromHours(1)))
            {
                using var secondServerCancellation = new CancellationTokenSource();
                var secondServerTask = secondServer.RunAsync(secondServerCancellation.Token);

                var second = await ReadUntilAsync(
                    updates,
                    x => x.Status == TrackingSessionStatus.Capturing && x.Message == "second",
                    testCancellation.Token);
                second.Message.Should().Be("second");

                secondServerCancellation.Cancel();
                await secondServerTask;
            }
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Test]
    public async Task DamageMeterFeatureAdapter_ReconfiguresAcrossRealIpcRestart()
    {
        var testDirectory = CreatePrivateTestDirectory();
        var socketPath = Path.Combine(
            testDirectory,
            CaptureIpcPaths.SocketFileName);
        var snapshotPath = Path.Combine(
            testDirectory,
            "DamageMeterSnapshots.json");
        using var testCancellation =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var baseUpdate = CreateUpdate("damage-meter-feature");
        var update = baseUpdate;
        var coordinator = new DamageMeterRecoveryCoordinator();
        var configureCalls = 0;
        Exception? adapterFailure = null;

        Task<CaptureSessionCommandResult> HandleCommand(
            CaptureSessionCommand command,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (command.Kind
                != CaptureSessionCommandKind
                    .ConfigureDamageMeterRecovery
                || command.DamageMeterConfiguration is not { }
                    configuration)
            {
                return Task.FromResult(
                    new CaptureSessionCommandResult(
                        command.CommandId,
                        CaptureSessionCommandStatus.Rejected,
                        "Unexpected fixture command."));
            }

            Interlocked.Increment(ref configureCalls);
            var succeeded = coordinator.Configure(
                configuration,
                update.Snapshot!,
                out var message);
            if (succeeded)
            {
                var checkpoint =
                    coordinator.ExportCheckpoint()! with
                    {
                        LatestHealthSequence = 32769,
                        LatestLifecycleSequence = 8193
                    };
                update = update with
                {
                    Message = "damage-meter-overflow",
                    Snapshot = update.Snapshot! with
                    {
                        CombatHealthEvents = [],
                        LatestCombatHealthEventSequence = 32769,
                        CombatLifecycleEvents = [],
                        LatestCombatLifecycleEventSequence = 8193,
                        DamageMeterRecoveryCheckpoint = checkpoint
                    }
                };
            }

            return Task.FromResult(
                new CaptureSessionCommandResult(
                    command.CommandId,
                    succeeded
                        ? CaptureSessionCommandStatus.Completed
                        : CaptureSessionCommandStatus.Rejected,
                    message));
        }

        var client = new CaptureIpcClient(
            socketPath,
            TimeSpan.FromMilliseconds(25),
            TimeSpan.FromSeconds(2));
        var adapter = new DamageMeterFeatureAdapter(
            client,
            snapshotPath,
            new TrackingDamageMeterPolicy(
                true,
                false,
                false,
                false,
                false));
        await adapter.SetMetadataAsync(
            MobCatalog.Empty,
            SpellCatalog.Empty,
            ItemCatalog.Empty,
            key => key,
            cancellationToken: testCancellation.Token);
        var session = new TrackingSessionService(client);
        session.Updated += (_, sessionUpdate) =>
        {
            _ = ApplyAdapterUpdateAsync(sessionUpdate);
            return;

            async Task ApplyAdapterUpdateAsync(
                TrackingSessionUpdate current)
            {
                try
                {
                    await adapter.HandleSessionUpdateAsync(
                        current,
                        cancellationToken: testCancellation.Token);
                }
                catch (OperationCanceledException) when (
                    testCancellation.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    adapterFailure = ex;
                }
            }
        };
        var clientTask = session.RunAsync(testCancellation.Token);

        try
        {
            await using (var firstServer = CaptureIpcServer.Start(
                             socketPath,
                             () => update,
                             TimeSpan.FromMilliseconds(25),
                             HandleCommand))
            {
                using var serverCancellation =
                    new CancellationTokenSource();
                var serverTask = firstServer.RunAsync(
                    serverCancellation.Token);
                await WaitUntilAsync(
                    () => adapter.RecoveryState
                          == DamageMeterRecoveryState.Synchronized
                          && adapter.Current.LatestSequence == 32769
                          && adapter.Current.LatestLifecycleSequence
                          == 8193,
                    testCancellation.Token);
                configureCalls.Should().Be(1);
                adapter.Current.HasSequenceGap.Should().BeFalse();
                adapter.Current.Players.Single().Damage.Should().Be(13);
                adapterFailure.Should().BeNull();
                serverCancellation.Cancel();
                await serverTask;
            }

            await WaitUntilAsync(
                () => adapter.RecoveryState
                      == DamageMeterRecoveryState.Disconnected,
                testCancellation.Token);

            coordinator = new DamageMeterRecoveryCoordinator();
            update = baseUpdate;
            await using (var secondServer = CaptureIpcServer.Start(
                             socketPath,
                             () => update,
                             TimeSpan.FromMilliseconds(25),
                             HandleCommand))
            {
                using var serverCancellation =
                    new CancellationTokenSource();
                var serverTask = secondServer.RunAsync(
                    serverCancellation.Token);
                await WaitUntilAsync(
                    () => adapter.RecoveryState
                          == DamageMeterRecoveryState.Synchronized
                          && Volatile.Read(ref configureCalls) == 2
                          && adapter.Current.LatestSequence == 32769
                          && adapter.Current.LatestLifecycleSequence
                          == 8193,
                    testCancellation.Token);
                adapter.Current.HasSequenceGap.Should().BeFalse();
                adapter.Current.Players.Single().Damage.Should().Be(13);
                adapterFailure.Should().BeNull();
                serverCancellation.Cancel();
                await serverTask;
            }
        }
        finally
        {
            testCancellation.Cancel();
            await clientTask;
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    private static string CreatePrivateTestDirectory()
    {
        var testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-ipc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        File.SetUnixFileMode(
            testDirectory,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return testDirectory;
    }

    private static TrackingSessionUpdate CreateUpdate(string message)
    {
        var captureStartedAt = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var characterGuid = Guid.Parse("2793d74e-c37e-4b84-b08a-90c0e6090819");
        var interactGuid =
            Guid.Parse("07f2dbfb-fdf0-46c3-a874-46a39c50b1e1");
        var containerGuid =
            Guid.Parse("2c8f4c65-8d35-4398-afba-5ba5beae7c70");
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.America);
        accumulator.Add(new EventPacket((short) EventCodes.UpdateFame, new Dictionary<byte, object>
        {
            { 2, 20_000L }
        }), captureStartedAt.AddSeconds(1));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.ChangeCluster,
            new Dictionary<byte, object>
            {
                { 0, "T5_FOREST_RED" },
                { 1, "MISTS_T7_EPIC" },
                { 2, "Guild | Home" },
                { 3, new byte[] { 42, 3 } }
            }),
            captureStartedAt.AddSeconds(1.5));
        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            { 0, 1562L },
            { 1, characterGuid.ToByteArray() },
            { 2, "PlayerOne" },
            { 8, "T5_FOREST_RED" },
            { 54, interactGuid.ToByteArray() },
            { 64, new float[] { 12.5f, -8.25f } },
            { 65, "1001" }
        }), captureStartedAt.AddSeconds(2));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateFactionStanding,
            new Dictionary<byte, object>
            {
                { 0, 2 },
                { 1, 150_000L }
            }),
            captureStartedAt.AddSeconds(2.5));
        accumulator.Add(new EventPacket((short) EventCodes.NewLootChest, new Dictionary<byte, object>
        {
            { 0, 4769 },
            { 3, "KEEPER_SOLO_BOOKCHEST_STANDARD" }
        }), captureStartedAt.AddSeconds(3));
        accumulator.Add(new EventPacket((short) EventCodes.UpdateLootChest, new Dictionary<byte, object>
        {
            { 0, 4769 },
            { 3, characterGuid.ToByteArray() }
        }), captureStartedAt.AddSeconds(4));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewSimpleItem,
            new Dictionary<byte, object>
            {
                { 0, 2716L },
                { 1, 2715 },
                { 2, 2 },
                { 4, 1_250_000L }
            }), captureStartedAt.AddSeconds(4.5));
        accumulator.Add(new EventPacket(
            (short) EventCodes.AttachItemContainer,
            new Dictionary<byte, object>
            {
                { 0, 4769L },
                { 1, containerGuid.ToByteArray() },
                { 3, new long[] { 2716 } }
            }), captureStartedAt.AddSeconds(4.6));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.InventoryMoveItem,
            new Dictionary<byte, object>
            {
                { 0, 0 },
                { 1, containerGuid.ToByteArray() },
                { 4, interactGuid.ToByteArray() }
            }), captureStartedAt.AddSeconds(4.7));
        accumulator.Add(new RequestPacket((short) OperationCodes.RegisterToObject, new Dictionary<byte, object>
        {
            { 0, 442L }
        }), captureStartedAt.AddSeconds(5));
        accumulator.Add(new RequestPacket((short) OperationCodes.ActionOnBuildingStart, new Dictionary<byte, object>
        {
            { 1, 442L },
            { 2, 2 },
            { 4, 530_000L }
        }), captureStartedAt.AddSeconds(6));
        accumulator.Add(new EventPacket((short) EventCodes.ActionOnBuildingFinished, new Dictionary<byte, object>
        {
            { 0, 1562L },
            { 2, 442L },
            { 4, 2 }
        }), captureStartedAt.AddSeconds(7));
        accumulator.Add(new EventPacket(
            (short) EventCodes.HarvestFinished,
            new Dictionary<byte, object>
            {
                { 0, 1562L },
                { 3, 420L },
                { 4, 2715 },
                { 5, 3 },
                { 6, 1 },
                { 7, 2 },
                { 8, 7 }
            }),
            captureStartedAt.AddSeconds(7.5));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewMob,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 1, 42 }
            }),
            captureStartedAt.AddSeconds(7.6));
        accumulator.Add(new EventPacket(
            (short) EventCodes.Died,
            new Dictionary<byte, object>
            {
                { 2, "Opponent" },
                { 10, "PlayerOne" }
            }),
            captureStartedAt.AddSeconds(7.61));
        accumulator.Add(new EventPacket(
            (short) EventCodes.NewExpeditionCheckPoint,
            new Dictionary<byte, object>
            {
                { 0, 200L },
                { 2, (short) 1 }
            }),
            captureStartedAt.AddSeconds(7.62));
        accumulator.Add(new EventPacket(
            (short) EventCodes.UpdateStanding,
            new Dictionary<byte, object>
            {
                { 0, 11_575_080L }
            }),
            captureStartedAt.AddSeconds(7.63));
        accumulator.Add(new EventPacket(
            (short) EventCodes.HealthUpdate,
            new Dictionary<byte, object>
            {
                { 0, 900L },
                { 2, -12.5d },
                { 3, 87.5d },
                { 6, 1562L },
                { 7, (short)321 }
            }),
            captureStartedAt.AddSeconds(7.7));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.InviteToPlayerTrade,
            new Dictionary<byte, object>
            {
                { 0, 8001L },
                { 1, "Partner" },
                { 6, 9001L }
            }),
            captureStartedAt.AddSeconds(7.71));
        accumulator.Add(new EventPacket(
            (short) EventCodes.PlayerTradeUpdate,
            new Dictionary<byte, object>
            {
                { 0, 9001L },
                { 1, 3L },
                { 2, 20_000L },
                { 4, 30_000L },
                { 8, new[] { 2715 } },
                { 15, new[] { 2 } },
                { 18, new[] { 2716 } },
                { 25, new[] { 0 } }
            }),
            captureStartedAt.AddSeconds(7.72));
        accumulator.Add(new EventPacket(
            (short) EventCodes.PlayerTradeCancel,
            new Dictionary<byte, object> { { 0, 9002L } }),
            captureStartedAt.AddSeconds(7.73));
        accumulator.Add(new EventPacket(
            (short) EventCodes.PlayerTradeFinished,
            new Dictionary<byte, object> { { 0, 9001L } }),
            captureStartedAt.AddSeconds(7.74));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.GetMailInfos,
            new Dictionary<byte, object>
            {
                {
                    0,
                    Guid.Parse("dadb8203-2403-4e8f-a039-37726423b20e")
                        .ToByteArray()
                },
                { 3, new long[] { 9101 } },
                { 7, new[] { "Bridgewatch Market" } },
                {
                    11,
                    new[]
                    {
                        "MARKETPLACE_SELLORDER_FINISHED_SUMMARY"
                    }
                },
                { 12, new long[] { 638923248000000000L } }
            }),
            captureStartedAt.AddSeconds(7.75));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.ReadMail,
            new Dictionary<byte, object>
            {
                { 0, 9101L },
                { 1, "2|T6_MAIN_SWORD|900000|450000" }
            }),
            captureStartedAt.AddSeconds(7.76));
        accumulator.Add(new ResponsePacket(
            (short) OperationCodes.AuctionGetOffers,
            new Dictionary<byte, object>
            {
                {
                    0,
                    new[]
                    {
                        "{\"Id\":9201,\"UnitPriceSilver\":450000,"
                        + "\"TotalDistanceFee\":12000,\"Amount\":2,"
                        + "\"ItemTypeId\":\"T6_MAIN_SWORD\"}"
                    }
                }
            }),
            captureStartedAt.AddSeconds(7.77));
        accumulator.Add(new RequestPacket(
            (short) OperationCodes.AuctionBuyOffer,
            new Dictionary<byte, object>
            {
                { 1, 2 },
                { 2, 9201L }
            }),
            captureStartedAt.AddSeconds(7.78));
        var snapshot = accumulator.CreateSnapshot(captureStartedAt.AddSeconds(8)) with
        {
            CaptureStartedAt = captureStartedAt
        };
        var recoveryId =
            Guid.Parse("bc0f65de-7f87-48ac-934d-25772ecda7db");
        var recovery = new DamageMeterSessionService();
        recovery.SetRecoverySynchronization(recoveryId);
        recovery.Apply(snapshot);
        snapshot = snapshot with
        {
            DamageMeterRecoveryCheckpoint =
                recovery.ExportRecoveryCheckpoint(recoveryId)
        };
        return new TrackingSessionUpdate(
            DateTimeOffset.UtcNow,
            TrackingSessionStatus.Capturing,
            snapshot,
            message)
        {
            SupportsLifecycleCommands = true,
            SupportsDamageMeterRecoveryCommands = true
        };
    }

    private static async Task<TrackingSessionUpdate> ReadUntilAsync(
        IAsyncEnumerator<TrackingSessionUpdate> updates,
        Func<TrackingSessionUpdate, bool> predicate,
        CancellationToken cancellationToken)
    {
        while (await updates.MoveNextAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (predicate(updates.Current))
            {
                return updates.Current;
            }
        }

        throw new AssertionException("The IPC update stream ended before the expected state was observed.");
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(
                TimeSpan.FromMilliseconds(20),
                cancellationToken);
        }
    }

    private static TrackingZoneIdentity JoinZone(string mapIndex, string source)
        => new(mapIndex, source)
        {
            JoinParentClusters = new TrackingJoinParentClusters(source, string.Empty)
        };
}
