using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Trade;

namespace StatisticsAnalysisTool.Network.Tests.Trade;

[TestFixture]
public sealed class TradeSessionServiceTests
{
    [Test]
    public void Seed_PreservesStoreOrderWithoutReapplyingLiveRules()
    {
        var source = new[]
        {
            Record(2, ticks: 20),
            Record(1, ticks: 10),
            Record(2, ticks: 20)
        };
        var service = new TradeSessionService();

        var snapshot = service.Seed(new TradeRecordStoreLoadResult(
            source,
            TradeRecordLoadStatus.Loaded));
        source[0] = Record(99);

        snapshot.Records.Select(record => record.Id)
            .Should().Equal(2, 1, 2);
        snapshot.Revision.Should().Be(1);
        ((IList<TradeRecord>)snapshot.Records).IsReadOnly.Should().BeTrue();
        var mutate = () => ((IList<TradeRecord>)snapshot.Records)[0] =
            Record(100);
        mutate.Should().Throw<NotSupportedException>();
    }

    [Test]
    public void Seed_DoesNotResetRecentOrPersistenceActivityState()
    {
        var service = new TradeSessionService();
        var first = Record(1, ticks: DateTime.UnixEpoch.Ticks) with
        {
            Guid = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            ItemIndex = 9
        };
        service.Add(first);
        service.RecordPersistenceActivity(10);
        service.Seed(new TradeRecordStoreLoadResult(
            [Record(2, ticks: 20)],
            TradeRecordLoadStatus.Loaded));

        var result = service.Add(first with
        {
            Ticks = first.Ticks
                    + TradeSessionService.RecentDuplicateWindowTicks
        });

        result.Status.Should().Be(TradeRecordAddStatus.RecentDuplicate);
        result.Snapshot.Records.Select(record => record.Id).Should().Equal(2);
        result.Snapshot.PendingPersistenceActivityCount.Should().Be(1);
    }

    [Test]
    public void Add_DistinguishesAcceptedAndPersistentDuplicate()
    {
        var service = new TradeSessionService();
        var record = Record(1, ticks: 10);

        var accepted = service.Add(record);
        var duplicate = service.Add(record with { Guid = Guid.NewGuid() });

        accepted.Status.Should().Be(TradeRecordAddStatus.Accepted);
        duplicate.Status.Should().Be(
            TradeRecordAddStatus.PersistentDuplicate);
        duplicate.Snapshot.Should().BeSameAs(accepted.Snapshot);
        service.Current.Records.Should().ContainSingle();
    }

    [Test]
    public void Add_UsesPositiveMailIdForLiveEquivalence()
    {
        var service = new TradeSessionService();
        service.Add(Record(1, TradeRecordType.Mail, ticks: 10));

        var positiveDuplicate = service.Add(
            Record(1, TradeRecordType.Mail, ticks: FarAfter(10)));
        var firstZero = service.Add(
            Record(0, TradeRecordType.Mail, ticks: FarAfter(20)));
        var secondZero = service.Add(
            Record(0, TradeRecordType.Mail, ticks: FarAfter(FarAfter(20))));

        positiveDuplicate.Status.Should().Be(
            TradeRecordAddStatus.PersistentDuplicate);
        firstZero.Status.Should().Be(TradeRecordAddStatus.Accepted);
        secondZero.Status.Should().Be(TradeRecordAddStatus.Accepted);
        service.Current.Records.Should().HaveCount(3);
    }

    [Test]
    public void Add_UsesExactNullablePlayerPayloadEquivalence()
    {
        var service = new TradeSessionService();
        var first = PlayerRecord(
            4,
            FarAfter(10),
            new TradePlayerContent
            {
                Direction = TradePlayerDirection.Incoming,
                IsSilver = false
            });
        service.Add(first);

        var duplicate = service.Add(first with
        {
            Ticks = FarAfter(20),
            Guid = Guid.NewGuid()
        });
        var missingPayload = service.Add(first with
        {
            Ticks = FarAfter(30),
            Guid = Guid.NewGuid(),
            PlayerTradeContent = null
        });

        duplicate.Status.Should().Be(
            TradeRecordAddStatus.PersistentDuplicate);
        missingPayload.Status.Should().Be(TradeRecordAddStatus.Accepted);
        service.Current.Records.Should().HaveCount(2);
    }

    [Test]
    public void Add_UsesIdItemAndTicksForOtherTypes()
    {
        var service = new TradeSessionService();
        var first = Record(8, ticks: 80) with { ItemIndex = 42 };
        service.Add(first);

        var duplicate = service.Add(first with { Guid = Guid.NewGuid() });
        var differentTicks = service.Add(first with
        {
            Ticks = FarAfter(80),
            Guid = Guid.NewGuid()
        });

        duplicate.Status.Should().Be(
            TradeRecordAddStatus.PersistentDuplicate);
        differentTicks.Status.Should().Be(TradeRecordAddStatus.Accepted);
    }

    [TestCase(TradeSessionService.RecentDuplicateWindowTicks)]
    [TestCase(-TradeSessionService.RecentDuplicateWindowTicks)]
    public void Add_SuppressesSameRecentIdentityAtInclusiveBoundary(
        long offset)
    {
        var service = new TradeSessionService();
        var first = Record(1, ticks: DateTime.UnixEpoch.Ticks) with
        {
            Guid = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            ItemIndex = 9
        };
        service.Add(first);

        var result = service.Add(first with
        {
            Ticks = first.Ticks + offset
        });

        result.Status.Should().Be(TradeRecordAddStatus.RecentDuplicate);
        service.Current.Records.Should().ContainSingle();
    }

    [Test]
    public void Add_AcceptsSameIdentityOutsideRecentBoundary()
    {
        var service = new TradeSessionService();
        var first = Record(1, ticks: DateTime.UnixEpoch.Ticks) with
        {
            Guid = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            ItemIndex = 9
        };
        service.Add(first);

        var result = service.Add(first with
        {
            Ticks = first.Ticks
                    + TradeSessionService.RecentDuplicateWindowTicks
                    + 1
        });

        result.Status.Should().Be(TradeRecordAddStatus.Accepted);
    }

    [Test]
    public void Add_UsesLiveIdentityWithoutChangingPersistenceShape()
    {
        var service = new TradeSessionService();
        var persisted = Record(1, ticks: DateTime.UnixEpoch.Ticks) with
        {
            Guid = Guid.Empty,
            ItemIndex = 0
        };
        var liveGuid =
            Guid.Parse("33333333-3333-3333-3333-333333333333");
        var identity = new TradeLiveIdentity(
            persisted.Id,
            persisted.Ticks,
            persisted.Type,
            42,
            liveGuid,
            null,
            null);
        service.Add(persisted, identity);

        var recentRecord = persisted with
        {
            Ticks = persisted.Ticks
                    + TradeSessionService.RecentDuplicateWindowTicks
        };
        var result = service.Add(
            recentRecord,
            identity with { Ticks = recentRecord.Ticks });

        result.Status.Should().Be(TradeRecordAddStatus.RecentDuplicate);
        service.Current.Records.Should().ContainSingle()
            .Which.Should().Be(persisted);
    }

    [Test]
    public void PersistentDuplicate_DoesNotChangeRecentComparisonRecord()
    {
        var service = new TradeSessionService();
        var first = Record(1, ticks: DateTime.UnixEpoch.Ticks) with
        {
            Guid = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            ItemIndex = 9
        };
        service.Add(first);
        service.Add(first with
        {
            Guid = Guid.Parse("22222222-2222-2222-2222-222222222222")
        }).Status.Should().Be(TradeRecordAddStatus.PersistentDuplicate);

        var result = service.Add(first with
        {
            Ticks = first.Ticks
                    + TradeSessionService.RecentDuplicateWindowTicks
        });

        result.Status.Should().Be(TradeRecordAddStatus.RecentDuplicate);
    }

    [Test]
    public void AcceptedComparison_BecomesTheNextRecentBaseline()
    {
        var service = new TradeSessionService();
        var first = Record(1, ticks: DateTime.UnixEpoch.Ticks) with
        {
            Guid = Guid.Parse("11111111-1111-1111-1111-111111111111")
        };
        service.Add(first);
        service.Add(Record(2, ticks: first.Ticks + 1));

        var result = service.Add(first with { Ticks = first.Ticks + 2 });

        result.Status.Should().Be(TradeRecordAddStatus.Accepted);
    }

    [Test]
    public void RemoveOlderThan_UsesStrictWindowsTickBoundary()
    {
        var now = new DateTime(
            2026,
            8,
            2,
            12,
            0,
            0,
            DateTimeKind.Utc);
        var service = Seed(
            Record(1, ticks: now.AddDays(-7).Ticks - 1),
            Record(2, ticks: now.AddDays(-7).Ticks),
            Record(3, ticks: now.AddDays(-6).Ticks));

        var result = service.RemoveOlderThan(7, now);

        result.RemovedRecords.Select(record => record.Id).Should().Equal(1);
        result.Snapshot.Records.Select(record => record.Id)
            .Should().Equal(2, 3);
        service.RemoveOlderThan(0, now).Changed.Should().BeFalse();
        service.RemoveOlderThan(-1, now).Changed.Should().BeFalse();
    }

    [Test]
    public void RemoveByIds_RemovesEveryMatchAndPreservesOrder()
    {
        var service = Seed(
            Record(1, TradeRecordType.ManualBuy, ticks: 10),
            Record(2, ticks: 20),
            Record(1, TradeRecordType.Mail, ticks: 30),
            Record(3, ticks: 40));

        var result = service.RemoveByIds([1, 99]);

        result.RemovedRecords.Select(record => record.Ticks)
            .Should().Equal(10, 30);
        result.Snapshot.Records.Select(record => record.Id)
            .Should().Equal(2, 3);
    }

    [Test]
    public void ClearAndNoOpMutations_OnlyPublishRealChanges()
    {
        var service = Seed(Record(1));
        service.RecordPersistenceActivity(10);
        var beforeNoOp = service.Current;

        service.RemoveByIds([99]).Snapshot.Should().BeSameAs(beforeNoOp);
        var cleared = service.Clear();
        var afterClear = service.Current;
        var secondClear = service.Clear();

        cleared.Changed.Should().BeTrue();
        afterClear.Records.Should().BeEmpty();
        afterClear.PendingPersistenceActivityCount.Should().Be(1);
        secondClear.Changed.Should().BeFalse();
        secondClear.Snapshot.Should().BeSameAs(afterClear);
    }

    [Test]
    public void PersistenceCadence_UsesCallerThresholdAndFailureRetry()
    {
        var service = new TradeSessionService();
        TradePersistenceRequest request = null!;
        for (var index = 0; index < 9; index++)
        {
            request = service.RecordPersistenceActivity(20);
            request.ShouldSave.Should().BeFalse();
        }

        request = service.RecordPersistenceActivity(10);
        request.ShouldSave.Should().BeTrue();
        request.Snapshot.PendingPersistenceActivityCount.Should().Be(10);

        var retry = service.RecordPersistenceActivity(10);
        retry.ShouldSave.Should().BeTrue();
        retry.Snapshot.PendingPersistenceActivityCount.Should().Be(11);
    }

    [Test]
    public void PersistenceAcknowledgement_DoesNotEraseNewerActivity()
    {
        var service = new TradeSessionService();
        var first = service.RecordPersistenceActivity(1);
        var newer = service.RecordPersistenceActivity(1);

        var afterFirstSave = service.AcknowledgePersistence(
            first.ThroughActivitySequence);
        var afterSecondSave = service.AcknowledgePersistence(
            newer.ThroughActivitySequence);

        afterFirstSave.PendingPersistenceActivityCount.Should().Be(1);
        afterSecondSave.PendingPersistenceActivityCount.Should().Be(0);
        service.AcknowledgePersistence(first.ThroughActivitySequence)
            .Should().BeSameAs(afterSecondSave);
    }

    [Test]
    public void OneBatchActivityDoesNotCountEveryAcceptedRecord()
    {
        var service = new TradeSessionService();
        service.Add(Record(1));
        service.Add(Record(2));
        service.Add(Record(3));

        var request = service.RecordPersistenceActivity(10);

        request.Snapshot.Records.Should().HaveCount(3);
        request.Snapshot.PendingPersistenceActivityCount.Should().Be(1);
        request.ShouldSave.Should().BeFalse();
    }

    [Test]
    public void ConcurrentEquivalentAdds_AcceptExactlyOneRecord()
    {
        var service = new TradeSessionService();
        var record = Record(1);
        var results = new TradeRecordAddResult[64];

        Parallel.For(
            0,
            results.Length,
            index => results[index] = service.Add(record));

        results.Count(result => result.WasAccepted).Should().Be(1);
        results.Count(result =>
                result.Status == TradeRecordAddStatus.PersistentDuplicate)
            .Should().Be(63);
        service.Current.Records.Should().ContainSingle();
    }

    [Test]
    public void ConcurrentActivities_AreSequencedWithoutLoss()
    {
        var service = new TradeSessionService();
        var requests = new TradePersistenceRequest[100];

        Parallel.For(
            0,
            requests.Length,
            index => requests[index] =
                service.RecordPersistenceActivity(100));

        requests.Select(request => request.ThroughActivitySequence)
            .Should().OnlyHaveUniqueItems()
            .And.BeEquivalentTo(Enumerable.Range(1, 100).Select(x => (long)x));
        service.Current.PendingPersistenceActivityCount.Should().Be(100);
        requests.Should().ContainSingle(request => request.ShouldSave);
    }

    [Test]
    public void Add_RejectsNonPersistedRecordTypes()
    {
        var service = new TradeSessionService();

        var action = () => service.Add(new TradeRecord
        {
            Type = TradeRecordType.Unknown
        });

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static TradeSessionService Seed(params TradeRecord[] records)
    {
        var service = new TradeSessionService();
        service.Seed(new TradeRecordStoreLoadResult(
            records,
            TradeRecordLoadStatus.Loaded));
        return service;
    }

    private static TradeRecord PlayerRecord(
        long id,
        long ticks,
        TradePlayerContent? content)
    {
        return Record(id, TradeRecordType.PlayerTradeIncoming, ticks) with
        {
            ItemIndex = 7,
            PlayerTradeContent = content
        };
    }

    private static TradeRecord Record(
        long id,
        TradeRecordType type = TradeRecordType.ManualBuy,
        long? ticks = null)
    {
        return new TradeRecord
        {
            Id = id,
            Ticks = ticks ?? id * 10,
            Type = type,
            Guid = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            Description = $"trade-{id}"
        };
    }

    private static long FarAfter(long ticks)
    {
        return ticks
               + TradeSessionService.RecentDuplicateWindowTicks
               + 1;
    }
}
