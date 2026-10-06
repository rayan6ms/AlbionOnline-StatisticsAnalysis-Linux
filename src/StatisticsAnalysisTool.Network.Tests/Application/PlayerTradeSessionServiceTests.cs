using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class PlayerTradeSessionServiceTests
{
    private static readonly DateTimeOffset CaptureStartedAt =
        new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Record_CorrelatesLatestRevisionInWindowsOrderAndRecordsOneActivity()
    {
        var tradeSession = new TradeSessionService();
        var nextGuid = 0;
        var service = new PlayerTradeSessionService(
            tradeSession,
            () => Guid.Parse($"00000000-0000-0000-0000-{++nextGuid:D12}"));
        var context = Context(
            localPlayerName: "PlayerOne",
            locationKind: PlayerTradeLocationKind.Hideout,
            instanceName: "Guild | Home",
            mainClusterIndex: "T5_FOREST");

        service.Record(Invite(1, 42, "PlayerOne"), context);
        service.Record(Update(2, 42, revision: 5) with
        {
            PartnerItems =
            [
                new TrackingPlayerTradeItem(101, 2),
                new TrackingPlayerTradeItem(102, 3)
            ],
            LocalItems = [new TrackingPlayerTradeItem(201, 4)],
            PartnerSilverInternal = 50_000,
            LocalSilverInternal = 25_000
        }, context);
        service.Record(Update(3, 42, revision: 4) with
        {
            PartnerItems = [new TrackingPlayerTradeItem(999, 99)]
        }, context);
        service.Record(Update(4, 42, revision: 5) with
        {
            PartnerItems =
            [
                new TrackingPlayerTradeItem(101, 9),
                new TrackingPlayerTradeItem(102, 3)
            ],
            LocalItems = [new TrackingPlayerTradeItem(201, 4)],
            PartnerSilverInternal = 50_000,
            LocalSilverInternal = 25_000
        }, context);
        var result = service.Record(
            Lifecycle(
                5,
                TrackingPlayerTradeEventKind.Finished,
                42,
                CaptureStartedAt.AddMinutes(1)),
            context);

        result.GeneratedRecords.Should().HaveCount(5);
        result.AcceptedRecords.Should().Equal(result.GeneratedRecords);
        result.GeneratedRecords.Select(record => record.ItemIndex)
            .Should().Equal(101, 102, 201, -1, -1);
        result.GeneratedRecords.Select(record => record.Type).Should().Equal(
            TradeRecordType.PlayerTradeIncoming,
            TradeRecordType.PlayerTradeIncoming,
            TradeRecordType.PlayerTradeOutgoing,
            TradeRecordType.PlayerTradeIncoming,
            TradeRecordType.PlayerTradeOutgoing);
        result.GeneratedRecords.Select(record => record.Ticks)
            .Should().Equal(Enumerable.Range(0, 5).Select(index =>
                CaptureStartedAt.AddMinutes(1).UtcDateTime.Ticks + index));
        result.GeneratedRecords.Select(record => record.Id)
            .Should().Equal(result.GeneratedRecords.Select(record =>
                record.Ticks));
        result.GeneratedRecords.Should().OnlyContain(record =>
            record.ClusterIndex
            == "PLAYER_TRADE_HIDEOUT|Guild%20%7C%20Home|T5_FOREST"
            && record.PlayerTradeContent!.PartnerName == string.Empty);
        result.GeneratedRecords[0].PlayerTradeContent.Should().Match<
            TradePlayerContent>(content =>
            !content.IsSilver && content.Quantity == 9);
        result.GeneratedRecords[3].PlayerTradeContent.Should().Match<
            TradePlayerContent>(content =>
            content.IsSilver
            && content.Quantity == 1
            && content.InternalSilver == 50_000);
        result.PersistenceRequest.Should().NotBeNull();
        result.PersistenceRequest!.Threshold.Should().Be(10);
        result.Snapshot.TradeSession.PendingPersistenceActivityCount
            .Should().Be(1);
        result.Snapshot.ActiveTradeCount.Should().Be(0);
    }

    [Test]
    public void Record_PreservesGatesRevisionReplacementAndTerminalRemoval()
    {
        var tradeSession = new TradeSessionService();
        var service = new PlayerTradeSessionService(tradeSession);
        var active = Context();
        var disabled = active with { IsPlayerTradeMonitoringActive = false };

        service.Record(Invite(1, 10, "Partner"), disabled)
            .Snapshot.ActiveTradeCount.Should().Be(0);
        service.Record(Update(2, 10, 1), disabled)
            .Snapshot.ActiveTradeCount.Should().Be(0);
        service.Record(Update(3, 10, 1) with
        {
            LocalItems = [new TrackingPlayerTradeItem(100, 1)]
        }, active).Snapshot.ActiveTradeCount.Should().Be(1);
        service.Record(Invite(4, 10, "Partner"), active);
        service.Record(
            Lifecycle(5, TrackingPlayerTradeEventKind.Cancelled, 10),
            disabled).Snapshot.ActiveTradeCount.Should().Be(0);
        service.Record(Invite(6, 11, "Partner"), active);

        var missingUpdate = service.Record(
            Lifecycle(7, TrackingPlayerTradeEventKind.Finished, 11),
            active);

        missingUpdate.GeneratedRecords.Should().BeEmpty();
        missingUpdate.PersistenceRequest.Should().BeNull();
        missingUpdate.Snapshot.ActiveTradeCount.Should().Be(0);
        tradeSession.Current.Records.Should().BeEmpty();
    }

    [Test]
    public void Apply_DeduplicatesReportsOverflowAndRebasesOnCaptureRestart()
    {
        var service = new PlayerTradeSessionService(new TradeSessionService());
        var context = Context();
        var first = Snapshot(
            CaptureStartedAt,
            latest: 3,
            Invite(2, 20, "Partner"),
            Update(3, 20, 1));

        var firstResult = service.Apply(first, context);
        var duplicate = service.Apply(first, context);

        firstResult.Snapshot.HasSequenceGap.Should().BeTrue();
        firstResult.Snapshot.ActiveTradeCount.Should().Be(1);
        duplicate.GeneratedRecords.Should().BeEmpty();
        duplicate.Snapshot.LatestEventSequence.Should().Be(3);

        var restarted = service.Apply(
            Snapshot(
                CaptureStartedAt.AddMinutes(1),
                latest: 1,
                Invite(1, 30, "Next")),
            context);

        restarted.Snapshot.HasSequenceGap.Should().BeFalse();
        restarted.Snapshot.LatestEventSequence.Should().Be(1);
        restarted.Snapshot.ActiveTradeCount.Should().Be(1);
        restarted.Snapshot.CaptureStartedAt.Should()
            .Be(CaptureStartedAt.AddMinutes(1));
    }

    [Test]
    public void Apply_HasEquivalentStateForDirectAndIpcSnapshots()
    {
        var snapshot = Snapshot(
            CaptureStartedAt,
            latest: 3,
            Invite(1, 50, "Partner"),
            Update(2, 50, 2) with
            {
                PartnerItems = [new TrackingPlayerTradeItem(123, 7)],
                LocalSilverInternal = 99_000
            },
            Lifecycle(
                3,
                TrackingPlayerTradeEventKind.Finished,
                50,
                CaptureStartedAt.AddSeconds(3)));
        var update = new TrackingSessionUpdate(
            CaptureStartedAt.AddSeconds(4),
            TrackingSessionStatus.Capturing,
            snapshot,
            "trade");
        var ipcSnapshot = CaptureIpcProtocol.Deserialize(
                CaptureIpcProtocol.SerializeUpdate(1, update))
            .Update!.Snapshot!;
        var direct = new PlayerTradeSessionService(
            new TradeSessionService(),
            () => Guid.Empty);
        var ipc = new PlayerTradeSessionService(
            new TradeSessionService(),
            () => Guid.Empty);

        var directResult = direct.Apply(snapshot, Context());
        var ipcResult = ipc.Apply(ipcSnapshot, Context());

        ipcResult.Should().BeEquivalentTo(directResult);
    }

    [Test]
    public void Record_RecordsPersistenceActivityEvenWhenWholeBatchIsDuplicate()
    {
        var tradeSession = new TradeSessionService();
        var service = new PlayerTradeSessionService(
            tradeSession,
            () => Guid.Empty);
        var context = Context();
        var finishedAt = CaptureStartedAt.AddSeconds(10);

        CompleteSingleItemTrade(service, context, 1, 60, finishedAt);
        var duplicate = CompleteSingleItemTrade(
            service,
            context,
            4,
            61,
            finishedAt);

        duplicate.GeneratedRecords.Should().ContainSingle();
        duplicate.AcceptedRecords.Should().BeEmpty();
        duplicate.PersistenceRequest.Should().NotBeNull();
        tradeSession.Current.Records.Should().ContainSingle();
        tradeSession.Current.PendingPersistenceActivityCount.Should().Be(2);
    }

    [Test]
    public void CaptureAccumulator_BoundsTheRetainedLifecycleStream()
    {
        var accumulator = new TrackingPacketAccumulator(
            maximumRetainedPlayerTradeEvents: 3);
        for (var index = 1; index <= 4; index++)
        {
            accumulator.Add(new EventPacket(
                (short) EventCodes.PlayerTradeCancel,
                new Dictionary<byte, object> { { 0, (long) index } }),
                CaptureStartedAt.AddTicks(index));
        }

        var snapshot = accumulator.CreateSnapshot();

        snapshot.PlayerTradeEvents.Should().HaveCount(3);
        snapshot.PlayerTradeEvents[0].Sequence.Should().Be(2);
        snapshot.PlayerTradeEvents[^1].Sequence.Should().Be(4);
        snapshot.LatestPlayerTradeEventSequence.Should().Be(4);
    }

    [Test]
    public void CaptureAccumulator_PreservesInvitationEventRawFields()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.Add(new EventPacket(
            (short) EventCodes.InvitationPlayerTrade,
            new Dictionary<byte, object>
            {
                { 0, 7001L },
                { 1, "Partner" },
                { 2, "Partner Guild" },
                { 6, 8001L }
            }), CaptureStartedAt);

        accumulator.CreateSnapshot().PlayerTradeEvents.Should()
            .ContainSingle().Which.Should().Match<TrackingPlayerTradeEvent>(
                tradeEvent =>
                    tradeEvent.Kind
                    == TrackingPlayerTradeEventKind.Invitation
                    && tradeEvent.TradeId == 8001
                    && tradeEvent.PartnerObjectId == 7001
                    && tradeEvent.PartnerName == "Partner"
                    && tradeEvent.PartnerGuildName == "Partner Guild"
                    && tradeEvent.ObservedAt == CaptureStartedAt);
    }

    [TestCase(
        PlayerTradeLocationKind.Normal,
        "Ignored",
        "T6_STEPPE",
        "T6_STEPPE")]
    [TestCase(
        PlayerTradeLocationKind.Island,
        "My Island | Home",
        "T6_STEPPE",
        "PLAYER_TRADE_ISLAND|My%20Island%20%7C%20Home|T6_STEPPE")]
    [TestCase(
        PlayerTradeLocationKind.Hideout,
        "Guild Home",
        "T6_STEPPE",
        "PLAYER_TRADE_HIDEOUT|Guild%20Home|T6_STEPPE")]
    public void CreateLocationClusterIndex_PreservesWindowsEncoding(
        PlayerTradeLocationKind kind,
        string instanceName,
        string mainClusterIndex,
        string expected)
    {
        var context = Context(
            locationKind: kind,
            instanceName: instanceName,
            mainClusterIndex: mainClusterIndex);

        PlayerTradeSessionService.CreateLocationClusterIndex(context)
            .Should().Be(expected);
    }

    private static PlayerTradeCorrelationResult CompleteSingleItemTrade(
        PlayerTradeSessionService service,
        PlayerTradeCorrelationContext context,
        long firstSequence,
        long tradeId,
        DateTimeOffset finishedAt)
    {
        service.Record(Invite(firstSequence, tradeId, "Partner"), context);
        service.Record(Update(firstSequence + 1, tradeId, 1) with
        {
            PartnerItems = [new TrackingPlayerTradeItem(321, 2)]
        }, context);
        return service.Record(
            Lifecycle(
                firstSequence + 2,
                TrackingPlayerTradeEventKind.Finished,
                tradeId,
                finishedAt),
            context);
    }

    private static PlayerTradeCorrelationContext Context(
        string localPlayerName = "PlayerOne",
        PlayerTradeLocationKind locationKind =
            PlayerTradeLocationKind.Normal,
        string instanceName = "",
        string mainClusterIndex = "T5_FOREST")
    {
        return new PlayerTradeCorrelationContext(
            true,
            true,
            localPlayerName,
            mainClusterIndex,
            locationKind,
            instanceName);
    }

    private static TrackingPlayerTradeEvent Invite(
        long sequence,
        long tradeId,
        string partnerName)
    {
        return new TrackingPlayerTradeEvent(
            sequence,
            CaptureStartedAt.AddSeconds(sequence),
            TrackingPlayerTradeEventKind.Invitation,
            tradeId)
        {
            PartnerName = partnerName
        };
    }

    private static TrackingPlayerTradeEvent Update(
        long sequence,
        long tradeId,
        long revision)
    {
        return new TrackingPlayerTradeEvent(
            sequence,
            CaptureStartedAt.AddSeconds(sequence),
            TrackingPlayerTradeEventKind.Update,
            tradeId)
        {
            Revision = revision
        };
    }

    private static TrackingPlayerTradeEvent Lifecycle(
        long sequence,
        TrackingPlayerTradeEventKind kind,
        long tradeId,
        DateTimeOffset? observedAt = null)
    {
        return new TrackingPlayerTradeEvent(
            sequence,
            observedAt ?? CaptureStartedAt.AddSeconds(sequence),
            kind,
            tradeId);
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset captureStartedAt,
        long latest,
        params TrackingPlayerTradeEvent[] events)
    {
        return new TrackingPacketSnapshot(
            captureStartedAt.AddSeconds(30),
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
            PlayerTradeEvents = events,
            LatestPlayerTradeEventSequence = latest
        };
    }
}
