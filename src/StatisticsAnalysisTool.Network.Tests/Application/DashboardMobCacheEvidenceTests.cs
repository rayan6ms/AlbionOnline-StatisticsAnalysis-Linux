using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Events;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Fixture = StatisticsAnalysisTool.Network.Tests.Application.DashboardCombatEvidenceTests.Fixture;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture, NonParallelizable]
public class DashboardMobCacheEvidenceTests
{
    private static readonly DateTimeOffset Start = CharacterCaptureFixtures.Start;
    private static DateTime Now => Start.UtcDateTime;
    [SetUp] public async Task SetUp()
    {
        GameData.FixtureJson = JsonSerializer.Serialize(new[] { new DashboardMobDefinition { UniqueName = "Wolf" }, new DashboardMobDefinition { UniqueName = "Bear" } });
        await MobsData.LoadDataAsync(); MobCacheReferenceDateTime.ReadUtc = () => Utilities.Clock;
    }
    [TearDown] public void TearDown() { GameData.FixtureJson = "[]"; MobCacheReferenceDateTime.ReadUtc = () => Utilities.Clock; }
    private static void Mob(Fixture f, long id = 200, int index = 16) => f.Event(EventCodes.NewMob, new() { [0] = id, [1] = index, [13] = 50, [14] = 100 });
    private static void Damage(Fixture f, long id = 200, long causer = 100, bool health = false)
    { var p = new Dictionary<byte, object> { [0] = id, [2] = -10, [6] = causer }; if (health) p[3] = 20; f.Event(EventCodes.HealthUpdate, p); }
    private static void Leave(Fixture f, long id = 200) => f.Event(EventCodes.Leave, new() { [0] = id });
    private static TrackingSessionEvent[] Rows(TrackingPacketSnapshot image) => image.SessionEvents.Where(x => x.DashboardMobs is not null).ToArray();
    private static DashboardMobCacheHandlerEvidence Frame(TrackingDashboardMobCacheEvent input, IReadOnlyList<DashboardMobCacheEntry> roster,
        DateTime? sourceUtc = null, bool allowed = true, long? local = 100, long? fallback = 101,
        Func<int, IReadOnlyList<DashboardMobContributionEvidence>>? contributions = null)
    {
        var clock = sourceUtc ?? input.ReceivedAtUtc!.Value.UtcDateTime;
        var ids = roster.Select(x => x.ObjectId).Concat(input.Batch?.Observations.SelectMany(x => new[] { x.ObjectId ?? 0, x.CauserId }) ?? [])
            .Append(input.ObjectId ?? 0).Distinct().ToArray();
        var clocks = new Dictionary<DashboardMobCacheClock, DateTime>();
        foreach (var id in ids)
        foreach (var phase in Enum.GetValues<DashboardMobCacheClockPhase>())
        {
            clocks[new(phase, id)] = clock;
            for (var i = 0; i < (input.Batch?.Observations.Count ?? 0); i++)
            { clocks[new(phase, id, i)] = clock; for (var j = 0; j < 2; j++) clocks[new(phase, id, i, j)] = clock; }
        }
        var health = input.EventCode is (int)EventCodes.HealthUpdate or (int)EventCodes.HealthUpdates
            ? Enumerable.Range(0, input.Batch?.Observations.Count ?? 0).Select(i => new DashboardMobHealthEvidence(allowed, local, fallback, contributions?.Invoke(i) ?? [])).ToArray() : [];
        return new(Start, input.CaptureSequence, clocks, health) { ClusterKey = "A", DiscoveryAllowed = allowed,
            ResolvedMobUniqueName = input.Batch?.Observations.FirstOrDefault()?.MobIndex switch { 16 => "Wolf", 17 => "Bear", _ => "UNKNOWN_MOB" } };
    }
    private static DashboardMobsEvidenceProvider Provider(TrackingPacketSnapshot image,
        Func<TrackingDashboardMobCacheEvent, IReadOnlyList<DashboardMobCacheEntry>, DashboardMobCacheHandlerEvidence?>? source = null)
        => new(image, new(Start), source ?? ((input, roster) => Frame(input, roster)));
    private static void Matches(DashboardMobCache actual, DashboardMobCacheReference expected)
        => actual.Snapshot().OrderBy(x => x.ObjectId).Should().Equal(expected.Snapshot().OrderBy(x => x.ObjectId));

    [TestCase(15)] [TestCase(16)] [TestCase(17)] [TestCase(18)] [TestCase(-16)] [TestCase(int.MinValue)] [TestCase(int.MaxValue)]
    public void PositionalDiscoveryNameMatchesActualMobsDataOffsetAndResolverWithoutSortingOrHpGuess(int index)
    {
        var catalog = new DashboardMobCatalog([new() { UniqueName = "Wolf" }, new() { UniqueName = "Bear" }]);
        var source = new StatisticsAnalysisTool.DamageMeter.MobDataResolver().Resolve(new NewMobEvent(new() { [1] = index, [14] = 999 }));
        catalog.DiscoveryName(index).Should().Be(source.UniqueName);
    }

    [TestCase(null)] [TestCase("")] [TestCase("  ")] [TestCase(" Wolf ")]
    public async Task DiscoveryCatalogNamesRetainRawWhitespaceAndKnownUnknownFallback(string? name)
    {
        var rows = new[] { new DashboardMobDefinition { UniqueName = name }, new DashboardMobDefinition { UniqueName = "Wolf" } };
        var catalog = new DashboardMobCatalog(rows); GameData.FixtureJson = JsonSerializer.Serialize(rows); await MobsData.LoadDataAsync();
        catalog.DiscoveryName(16).Should().Be(new StatisticsAnalysisTool.DamageMeter.MobDataResolver().Resolve(new NewMobEvent(new() { [1] = 16 })).UniqueName);
        catalog.DiscoveryName(17).Should().Be("Wolf"); rows[1].UniqueName = "Changed"; catalog.DiscoveryName(17).Should().Be("Wolf");
    }

    [TestCase("byte")] [TestCase("short")] [TestCase("int")] [TestCase("long")] [TestCase("float")] [TestCase("double")] [TestCase("string")]
    public void Discovery_CaptureAndCacheMatchActualDecoderAndFrozenSource(string type)
    {
        object health = type switch { "byte" => (byte)50, "short" => (short)50, "int" => 50, "long" => 50L, "float" => 50f, "double" => 50d, _ => "50" };
        var p = new Dictionary<byte, object> { [0] = -5L, [1] = 16, [13] = health, [14] = 100 };
        var decoded = new NewMobEvent(p); var f = new Fixture(); f.Event(EventCodes.NewMob, p);
        var input = f.Snapshot().DashboardMobCacheEvents.Single(); input.DiscoveryHealth.Should().Be(decoded.HitPoints);
        var cache = new DashboardMobCache(); cache.Discover(-5, decoded.MobIndex, decoded.HitPoints, decoded.HitPointsMax, "Wolf", "A", Now);
        var windows = new DashboardMobCacheReference(); Utilities.Clock = Now; windows.TrackNewMob(decoded); Matches(cache, windows);
    }

    [TestCase(-110000000L)] [TestCase(-1L)] [TestCase(0L)] [TestCase(1L)]
    public void RecentlyLeft_StrictTenSecondBoundaryAndLookupExpiryMatchFrozenSource(long ticks)
    {
        var cache = new DashboardMobCache(); var windows = new DashboardMobCacheReference(); Utilities.Clock = Now;
        cache.Discover(200, 16, 50, 100, "Wolf", "A", Now); windows.TrackNewMob(new(new() { [0] = 200L, [1] = 16, [13] = 50, [14] = 100 }));
        cache.Leave(200, () => Now, _ => Now); windows.RemoveKnownMob(200); Matches(cache, windows);
        Utilities.Clock = Now.AddSeconds(10).AddTicks(ticks);
        (cache.Lookup(200, _ => Utilities.Clock) is not null).Should().Be(windows.GetKnownMobOrDefault(200) is not null); Matches(cache, windows);
    }

    [Test]
    public void UnknownLeaveDoesNotRefreshOrCleanup_AndClearCombatEventsPreservesKnownMobs()
    {
        var cache = new DashboardMobCache(); var windows = new DashboardMobCacheReference(); Utilities.Clock = Now;
        foreach (var id in new long[] { 200, 201 })
        { cache.Discover(id, 16, 50, 100, "Wolf", "A", Now); windows.TrackNewMob(new(new() { [0] = id, [1] = 16, [13] = 50, [14] = 100 })); }
        cache.Leave(200, () => Now, _ => Now); windows.RemoveKnownMob(200); Utilities.Clock = Now.AddMinutes(1);
        cache.Leave(202, () => throw new InvalidOperationException(), _ => throw new InvalidOperationException()); windows.RemoveKnownMob(202); Matches(cache, windows);
        cache.ClearRecentlyLeft(); windows.ClearCombatEvents(); Matches(cache, windows); cache.Snapshot().Single().ObjectId.Should().Be(201);
        cache.ChangeCluster(); windows.OnClusterChanged(); Matches(cache, windows); cache.Snapshot().Should().BeEmpty();
    }

    [TestCase("A", true)] [TestCase("B", false)]
    public void RediscoveryAndProvisionalUpgradePreserveFirstSeenOnlyWithinExactCluster(string cluster, bool retained)
    {
        var cache = new DashboardMobCache(); var windows = new DashboardMobCacheReference(); Utilities.Clock = Now;
        windows.SetPlayers(100, true, 200, false); windows.AddHealthContribution(StatisticsAnalysisTool.DamageMeter.CombatEventValueType.Damage,
            100, 200, 10, 0, StatisticsAnalysisTool.Models.DashboardContentType.OpenWorld);
        cache.CreateProvisional(200, "A", Now); Matches(cache, windows);
        Utilities.Clock = Now.AddSeconds(1); windows.ClusterKey = cluster; windows.TrackNewMob(new(new() { [0] = 200L, [1] = 17, [13] = 30, [14] = 150 }));
        cache.Discover(200, 17, 30, 150, "Bear", cluster, Utilities.Clock); Matches(cache, windows);
        cache.Snapshot().Single().FirstSeenUtc.Should().Be(retained ? Now : Utilities.Clock);
    }

    [TestCase(null)] [TestCase("")] [TestCase("Bob")] [TestCase("@MOB")] [TestCase("prefix@MOB_suffix")]
    [TestCase("@mob_Wolf")] [TestCase("@Mob_Wolf")] [TestCase(" @MOB_Wolf ")] [TestCase("UNKNOWN_MOB")]
    public void LootBodyClassifierMatchesUnchangedUpstreamAndDefaultCombatLootLookup(string? name)
    {
        var expected = MobController.IsMob(name!); DashboardLootRules.IsMobBody(name!).Should().Be(expected);
        var row = new TrackingDashboardLootCandidate(10, 5, 1, 2, 100000) { LootedFromName = name! };
        var value = new TrackingSessionEvent(1, Start, TrackingSessionEventKind.ValueGained) { ReceivedAtUtc = Start, DashboardLoot = new([row]) };
        var resolved = new DashboardLootEntryProvider((_, _) => new("A", 7, Now)).ResolveBatch(value, new(0, 0, 4), true)!;
        resolved.Entries.Single().Value.Should().Be(20);
        resolved.HasIncompleteCombatEvidence.Should().Be(name is null);
        resolved.CombatLoot.Count.Should().Be(name is not null && !expected && !string.IsNullOrWhiteSpace(name) ? 1 : 0);
    }

    [TestCase(100L, true)] [TestCase(101L, true)] [TestCase(102L, false)]
    public void KillAttributionUsesLocalUserOrFallbackEntityWithoutBorrowingSnapshotPlayer(long causer, bool accepted)
    {
        var f = new Fixture(); f.Join(id: 999); Mob(f); Damage(f, causer: causer); var image = f.Snapshot();
        Provider(image).ResolveKills(Rows(image).Last()).Should().Equal(accepted ? ["Wolf"] : []);
    }

    [TestCase(-1L, true)] [TestCase(0L, true)] [TestCase(1L, false)]
    public void LeaveKillUsesAttestedPredicateClockInsteadOfPacketReceipt(long ticks, bool accepted)
    {
        var f = new Fixture(); f.Join(); Mob(f); Leave(f); f.At = Start.AddMinutes(5); Damage(f); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) => Frame(input, roster,
            sourceUtc: input.EventCode == (int)EventCodes.HealthUpdate ? Now.AddSeconds(10).AddTicks(ticks) : Now));
        proof.ResolveKills(Rows(image).Last()).Should().Equal(accepted ? ["Wolf"] : []);
    }

    [TestCase(-1L, true)] [TestCase(0L, true)] [TestCase(1L, false)]
    public void KillBeforeContributionKeepsPendingDespiteProvisionalEntryAndConfirmsAtStrictTwoSeconds(long ticks, bool accepted)
    {
        var f = new Fixture(); f.Join(); Damage(f); f.At = Start.AddSeconds(2).AddTicks(ticks); Mob(f); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) =>
        {
            if (input.EventCode == (int)EventCodes.NewMob) roster.Single().Should().Be(new DashboardMobCacheEntry(200, 0, "A", null, 0, 0, Now, Now, true));
            return Frame(input, roster, contributions: _ => [new(0, 10, true, false)]);
        });
        proof.ResolveKills(Rows(image)[0]).Should().BeEmpty(); proof.ResolveKills(Rows(image)[1]).Should().Equal(accepted ? ["Wolf"] : []);
    }

    [TestCase(true)] [TestCase(false)]
    public void ContributionPlayerLookupTakesPriorityOverUnknownMobSynthesis(bool targetPlayer)
    {
        var windows = new DashboardMobCacheReference(); Utilities.Clock = Now; windows.SetPlayers(100, true, 200, targetPlayer);
        windows.AddHealthContribution(StatisticsAnalysisTool.DamageMeter.CombatEventValueType.Damage, 100, 200, 10, 0,
            StatisticsAnalysisTool.Models.DashboardContentType.OpenWorld);
        var f = new Fixture(); f.Join(); Damage(f); f.Join(); var image = f.Snapshot();
        Provider(image, (input, roster) =>
        {
            if (input.Sequence == 3) { roster.Count.Should().Be(targetPlayer ? 0 : 1); roster.Should().Equal(windows.Snapshot()); }
            return Frame(input, roster, contributions: _ => [new(0, 10, true, targetPlayer)]);
        });
    }

    [Test]
    public void PositiveHealthRowsAndConvertedSparseCountAreCapturedWithoutInventingKillRows()
    {
        var f = new Fixture(); f.Join(); f.Event(EventCodes.HealthUpdates, new() { [0] = 200L,
            [2] = new object[] { 10, null!, -10 }, [6] = new long[] { 100, 100, 100 } });
        var image = f.Snapshot(); image.DashboardMobCacheEvents.Last().Batch.Observations.Select(x => x.HealthChange).Should().Equal(10, 0, -10);
        Rows(image).Single().DashboardMobs.Observations.Should().HaveCount(1);
        Provider(image, (input, roster) => Frame(input, roster, contributions: i => i == 0 ? [new(1, 10, true, false)] : []))
            .ResolveKills(Rows(image).Single()).Should().BeEmpty();
    }

    [Test]
    public void SeparateLookupAndContributionClocksCanExpireTheLeftEntryAfterKillAndCreateProvisional()
    {
        var f = new Fixture(); f.Join(); Mob(f); Leave(f); f.At = Start.AddSeconds(10); Damage(f); f.Join(); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) =>
        {
            if (input.Sequence == 5) roster.Single().IsProvisional.Should().BeTrue();
            var frame = Frame(input, roster, contributions: _ => [new(0, 10, true, false)]);
            if (input.EventCode != (int)EventCodes.HealthUpdate) return frame;
            var clocks = frame.Clocks.ToDictionary(x => x.Key, x => x.Value);
            clocks[new(DashboardMobCacheClockPhase.ContributionTarget, 200, 0, 0)] = Now.AddSeconds(10).AddTicks(1);
            return frame with { Clocks = clocks };
        });
        proof.ResolveKills(Rows(image).Last()).Should().Equal("Wolf");
    }

    [TestCase("before")] [TestCase("after")] [TestCase("cluster")]
    public void ExplicitClearCombatEventsAndClusterResetInvalidateRecentEntriesWithoutClearingKillState(string action)
    {
        var f = new Fixture(); f.Join(); Mob(f); Damage(f, health: true); Leave(f);
        if (action == "cluster") f.Response(OperationCodes.ChangeCluster, new() { [0] = "B" }); else f.Join();
        Damage(f, causer: 102); Mob(f); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) => Frame(input, roster) with
        { ClearRecentlyLeftBefore = action == "before" && input.Sequence == 5, ClearRecentlyLeftAfter = action == "after" && input.Sequence == 5 });
        proof.ResolveKills(Rows(image)[^2]).Should().BeEmpty(); proof.ResolveKills(Rows(image).Last()).Should().Equal("Wolf");
    }

    [TestCase("before")] [TestCase("after")] [TestCase("health")]
    public void AuxiliaryUiAndSnapshotReadsAreDestructiveAndNeverRecreatedFromLaterClock(string phase)
    {
        var f = new Fixture(); f.Join(); Mob(f); Leave(f);
        if (phase == "health") f.Event(EventCodes.HealthUpdate, new() { [0] = 200L, [2] = 10, [6] = 100L }); else f.Join();
        Damage(f); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) =>
        {
            var frame = Frame(input, roster, sourceUtc: input.Sequence == 5 ? Now.AddSeconds(10) : Now);
            if (input.Sequence != 4) return frame;
            var read = new DashboardMobCacheRead(200, Now.AddSeconds(11));
            return phase switch { "before" => frame with { BeforeReads = [read] }, "after" => frame with { AfterReads = [read] },
                _ => frame with { Health = [frame.Health[0] with { AfterContributions = [read] }] } };
        });
        proof.ResolveKills(Rows(image).Last()).Should().BeEmpty();
    }

    [Test]
    public void KnownInvalidMetadataDoesNotReplacePendingAndDisabledDiscoveryStillResetsDamageDedup()
    {
        var f = new Fixture(); f.Join(); Damage(f); f.At = Start.AddSeconds(1); Damage(f);
        f.At = Start.AddSeconds(2).AddTicks(1); Mob(f); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) => Frame(input, roster, contributions: _ => [new(0, 10, true, false)]));
        proof.ResolveKills(Rows(image).Last()).Should().BeEmpty(); // second hit saw provisional metadata, so pending was not refreshed
        f = new Fixture(); f.Join(); Mob(f); Damage(f, health: true); Mob(f, index: 17); Damage(f, causer: 102); image = f.Snapshot();
        Provider(image, (input, roster) => Frame(input, roster, allowed: input.Sequence != 4)).ResolveKills(Rows(image).Last()).Should().BeEmpty();
    }

    [Test]
    public void ObservationBudgetAndMalformedDiscoveryExposeIncompleteSourceWithoutUnboundedRetention()
    {
        var f = new Fixture(); f.Join(); var changes = Enumerable.Repeat(1, 11000).ToArray();
        for (var i = 0; i < 3; i++) f.Event(EventCodes.HealthUpdates, new() { [0] = 200L, [2] = changes });
        var image = f.Snapshot(); image.DashboardMobCacheEvents.Sum(x => x.Batch?.Observations.Count ?? 0).Should().BeLessThanOrEqualTo(32768);
        image.DashboardMobCacheEvents[0].Sequence.Should().BeGreaterThan(1);
        f = new Fixture(); f.Join(); f.Event(EventCodes.NewMob, new() { [0] = 200L, [13] = double.NaN }); Damage(f); image = f.Snapshot();
        image.DashboardMobCacheEvents.Single(x => x.EventCode == (int)EventCodes.NewMob).HasIncompleteEvidence.Should().BeTrue();
        Action serialize = () => JsonSerializer.Serialize(image.DashboardMobCacheEvents); serialize.Should().NotThrow();
        Provider(image).ResolveKills(Rows(image).Last()).Should().BeNull();
    }

    [TestCase("source")] [TestCase("restart")] [TestCase("sequence")] [TestCase("clock")] [TestCase("local-kind")]
    [TestCase("health-count")] [TestCase("null-contributions")] [TestCase("wrong-contribution")] [TestCase("order")]
    public void MissingOrMalformedSourceProofLeavesEarlierResultsFrozenAndSubsequentProofUnavailable(string shape)
    {
        var f = new Fixture(); f.Join(); Mob(f); Damage(f); Leave(f); Damage(f); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) =>
        {
            var frame = Frame(input, roster); if (input.Sequence != 5) return frame;
            return shape switch
            {
                "source" => null, "restart" => frame with { CaptureStartedAt = Start.AddSeconds(1) },
                "sequence" => frame with { CaptureSequence = 0 }, "clock" => frame with { Clocks = new Dictionary<DashboardMobCacheClock, DateTime>() },
                "local-kind" => frame with { Clocks = frame.Clocks.ToDictionary(x => x.Key, x => DateTime.SpecifyKind(x.Value, DateTimeKind.Local)) },
                "health-count" => frame with { Health = [] }, "null-contributions" => frame with { Health = [new(true, 100, 101, null!)] },
                "wrong-contribution" => frame with { Health = [new(true, 100, 101, [new(0, 9, true, false)])] },
                _ => frame with { Health = [new(true, 100, 101, [new(2, 10, false, true), new(0, 10, true, false)])] }
            };
        });
        proof.ResolveKills(Rows(image)[1]).Should().Equal("Wolf"); proof.ResolveKills(Rows(image)[2]).Should().BeNull();
    }

    [Test]
    public void PrefixWatermarkReceiptAndBaselineGapsAreUnavailableAndCallbackRosterIsImmutable()
    {
        var f = new Fixture(); f.Join(); Mob(f); Damage(f); var image = f.Snapshot();
        new DashboardMobsEvidenceProvider(image, null, (input, roster) => Frame(input, roster)).ResolveKills(Rows(image).Last()).Should().BeNull();
        Provider(image with { DashboardMobCacheEvents = image.DashboardMobCacheEvents.Skip(1).ToArray() }).ResolveKills(Rows(image).Last()).Should().BeNull();
        Provider(image with { DashboardMobCacheEvents = image.DashboardMobCacheEvents.Select(x => x with { ReceivedAtUtc = null }).ToArray() }).ResolveKills(Rows(image).Last()).Should().BeNull();
        Provider(image, (input, roster) => Frame(input, roster) with { ResolvedMobUniqueName = null }).ResolveKills(Rows(image).Last()).Should().BeNull();
        var row = Rows(image).Last(); var old = row with { DashboardMobs = row.DashboardMobs with { AfterDashboardMobCacheEventSequence = null } };
        Provider(image with { SessionEvents = image.SessionEvents.Select(x => ReferenceEquals(x, row) ? old : x).ToArray() }).ResolveKills(old).Should().BeNull();
        var proof = Provider(image, (input, roster) => { Action mutate = () => ((IList<DashboardMobCacheEntry>)roster).Clear(); mutate.Should().Throw<NotSupportedException>(); return Frame(input, roster); });
        proof.ResolveKills(row).Should().Equal("Wolf"); proof.ResolveKills(row with { }).Should().BeNull();
    }

    [Test]
    public void PublishedKillsNeverConsultLaterCatalogAndPolicyOrAllowResultMutation()
    {
        var f = new Fixture(); f.Join(); Mob(f); Damage(f); var image = f.Snapshot(); var name = "Wolf"; var calls = 0;
        var proof = Provider(image, (input, roster) => { calls++; return Frame(input, roster) with { ResolvedMobUniqueName = name }; });
        var before = calls; name = "Borrowed latest name"; var result = proof.ResolveKills(Rows(image).Last())!;
        result.Should().Equal("Wolf"); proof.ResolveKills(Rows(image).Last()).Should().Equal("Wolf"); calls.Should().Be(before);
        Action mutate = () => ((IList<string>)result).Clear(); mutate.Should().Throw<NotSupportedException>();
    }

    [Test]
    public void CaptureRetentionAndLiveCacheCapacityExposeLossInsteadOfCertifyingPartialState()
    {
        var f = new Fixture(); f.Join(); for (var i = 0; i < 8192; i++) Leave(f, i); var image = f.Snapshot();
        image.DashboardMobCacheEvents.Should().HaveCount(8192); image.DashboardMobCacheEvents[0].Sequence.Should().Be(2);
        Mob(f); Damage(f); image = f.Snapshot(); Provider(image).ResolveKills(Rows(image).Last()).Should().BeNull();
        var cache = new DashboardMobCache(); for (var i = 0; i < 8192; i++) cache.CreateProvisional(i, "A", Now);
        Action over = () => cache.CreateProvisional(8192, "A", Now); over.Should().Throw<Exception>(); cache.Snapshot().Should().HaveCount(8192);
    }

    [Test]
    public async Task EncodedCaptureIpcHostRetryRepeatSaveRestartAndOldMessagesUseFrozenCacheProof()
    {
        var f = new Fixture(encoded: true); f.Join(); Damage(f); f.At = Start.AddSeconds(1); Mob(f); var raw = f.Snapshot();
        var image = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, raw))).Update!.Snapshot!;
        JsonSerializer.Deserialize<TrackingPacketSnapshot>(JsonSerializer.Serialize(image))!.DashboardMobCacheEvents.Should().BeEquivalentTo(image.DashboardMobCacheEvents);
        Action failure = () => Provider(image, (_, _) => throw new InvalidOperationException("phase")); failure.Should().Throw<InvalidOperationException>();
        var proof = Provider(image, (input, roster) => Frame(input, roster, contributions: _ => [new(0, 10, true, false)]));
        using var dir = new DashboardStorageFixtures.DirectoryScope(); var fail = true;
        DashboardSessionHost Host() => new(new DashboardSessionRecordStore(dir.Path, AlbionServerLocation.Europe), _ => new(0, 0, 4),
            mobs: new(value => fail ? throw new InvalidOperationException("retry") : proof.ResolveKills(value)));
        var host = Host(); await host.LoadAsync(Now); Func<Task> attempt = () => host.ApplyAsync(image, Now.AddMinutes(1)); await attempt.Should().ThrowAsync<InvalidOperationException>();
        fail = false; await host.ApplyAsync(image, Now.AddMinutes(1)); await host.ApplyAsync(image, Now.AddMinutes(1)); await host.SaveAsync();
        var entry = host.Current.Files.Single().Entries.Single(); entry.MobUniqueName.Should().Be("Wolf"); host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = Host(); await restarted.LoadAsync(Now.AddMinutes(1)); await restarted.ApplyAsync(image, Now.AddMinutes(1));
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo(new[] { entry });
        var node = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, image)))!;
        node["Update"]!["Snapshot"]!.AsObject().Remove("DashboardMobCacheEvents"); node["Update"]!["Snapshot"]!.AsObject().Remove("LatestDashboardMobCacheEventSequence");
        var old = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!; Provider(old).ResolveKills(Rows(old).Last()).Should().BeNull();
    }
}
