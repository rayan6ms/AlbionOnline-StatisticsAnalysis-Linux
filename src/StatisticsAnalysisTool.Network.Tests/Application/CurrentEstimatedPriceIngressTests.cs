using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Events;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceIngressTests
{
    internal static readonly EventCodes[] Families = [EventCodes.NewSimpleItem, EventCodes.NewEquipmentItem,
        EventCodes.NewFurnitureItem, EventCodes.NewJournalItem, EventCodes.NewKillTrophyItem,
        EventCodes.NewLaborerItem, EventCodes.NewSiegeBannerItem];
    internal static Dictionary<byte, object> Parameters() => new() { [0] = 0L, [1] = 1, [2] = -17, [4] = 1_234_567L };
    internal static CurrentPriceHandlerEvidence Proof(EventCodes family, DateTimeOffset? clock, bool allowed = true)
        => family == EventCodes.NewSiegeBannerItem
            ? new(CurrentPricePhaseOutcome.NotRequired, null, CurrentPricePhaseOutcome.NotRequired, CurrentPricePhaseOutcome.NotRequired, clock)
            : new(CurrentPricePhaseOutcome.Succeeded, allowed,
                allowed ? CurrentPricePhaseOutcome.Succeeded : CurrentPricePhaseOutcome.NotRequired,
                family == EventCodes.NewEquipmentItem ? CurrentPricePhaseOutcome.Succeeded : CurrentPricePhaseOutcome.NotRequired, clock);
    internal static DiscoveredItem? Native(EventCodes family, Dictionary<byte, object> p) => family switch
    {
        EventCodes.NewSimpleItem => new NewSimpleItemEvent(p).Item,
        EventCodes.NewEquipmentItem => new NewEquipmentItemEvent(p).Item,
        EventCodes.NewFurnitureItem => new NewFurnitureItemEvent(p).Item,
        EventCodes.NewJournalItem => new NewJournalItemEvent(p).Item,
        EventCodes.NewKillTrophyItem => new NewKillTrophyItemEvent(p).Item,
        EventCodes.NewLaborerItem => new NewLaborerItemEvent(p).Item,
        _ => new NewSiegeBannerItemEvent(p).Item
    };
    internal static Task Handler(CurrentPriceHandlerReference source, EventCodes family, Dictionary<byte, object> p) => family switch
    {
        EventCodes.NewSimpleItem => source.Simple(new(p)), EventCodes.NewEquipmentItem => source.Equipment(new(p)),
        EventCodes.NewFurnitureItem => source.Furniture(new(p)), EventCodes.NewJournalItem => source.Journal(new(p)),
        EventCodes.NewKillTrophyItem => source.KillTrophy(new(p)), EventCodes.NewLaborerItem => source.Laborer(new(p)),
        _ => source.SiegeBanner(new(p))
    };
    private static IEnumerable<TestCaseData> Conversions()
    {
        object?[] values = [null, (byte)0, (byte)255, (sbyte)-1, short.MinValue, short.MaxValue,
            (ushort)32_768, ushort.MaxValue, int.MinValue, int.MaxValue, (uint)1, uint.MaxValue,
            (long)int.MinValue - 1, (long)int.MaxValue + 1, long.MinValue, long.MaxValue,
            (ulong)1, 10f, 10d, 10m, "10", true, '1', new object(), (int)5];
        foreach (var family in Families)
            for (var i = 0; i < values.Length; i++)
                yield return new TestCaseData(family, values[i]).SetName($"CurrentDiscovery_{family}_NativeConversion_{i}");
    }
    [TestCaseSource(nameof(Conversions))]
    public void EveryRelevantSlotKeepsExactNativeIntegralConversions(EventCodes family, object? value)
    {
        foreach (var key in new byte[] { 0, 1, 2, 4, 5, 6, 7 })
        {
            var p = Parameters(); p[key] = value!;
            Compare(family, p);
            if (family == EventCodes.NewEquipmentItem)
            {
                p = Parameters(); p[6] = "shift"; p[key == 6 ? (byte)7 : key == 7 ? (byte)8 : key] = value!;
                Compare(family, p);
            }
        }
    }
    private static void Compare(EventCodes family, Dictionary<byte, object> p)
    {
        var source = Native(family, p);
        var current = CurrentEstimatedPriceIngress.Parse(new((short)family, p))!;
        if (source is null) { current.Item.Should().BeNull(); current.Outcome.Should().NotBe(CurrentPriceDiscoveryOutcome.Discovered); return; }
        current.Outcome.Should().Be(CurrentPriceDiscoveryOutcome.Discovered);
        var item = current.Item!;
        item.ObjectId.Should().Be(source.ObjectId); item.ItemIndex.Should().Be(source.ItemIndex);
        item.Quantity.Should().Be(source.Quantity); item.MarketValueInternal.Should().Be(source.EstimatedMarketValueInternal);
        ((int)item.Quality).Should().Be((int)source.Quality); item.DurabilityInternal.Should().Be(source.CurrentDurability.InternalValue);
        item.Spells.Should().BeEquivalentTo(source.SpellDictionary);
        if (family == EventCodes.NewEquipmentItem)
            current.BlackMarketValueInternal.Should().Be(new NewEquipmentItemEvent(p).EstimatedBlackMarketValueInternal);
    }
    private static IEnumerable<TestCaseData> SpellInputs()
    {
        object?[] values = [null, new byte[] { 0, 255 }, new short[] { -1, 123 }, new int[] { int.MinValue, int.MaxValue },
            new long[] { 1 }, new object[] { 1 }, new int[0], "ignored", new int[,] { { 1 } }];
        for (var i = 0; i < values.Length; i++)
            foreach (var shifted in new[] { false, true }) yield return new TestCaseData(values[i], shifted).SetName($"CurrentEquipmentSpells_{i}_{shifted}");
    }
    [TestCaseSource(nameof(SpellInputs))]
    public void EquipmentSpellsAndConstructorFailuresPrecedeItemCreation(object? value, bool shifted)
    {
        var p = Parameters(); if (shifted) p[6] = "shift"; p[shifted ? (byte)9 : (byte)8] = value!;
        Compare(EventCodes.NewEquipmentItem, p);
        if (value is null)
            CurrentEstimatedPriceIngress.Parse(new((short)EventCodes.NewEquipmentItem, p))!.Outcome.Should().Be(CurrentPriceDiscoveryOutcome.ConstructorFailed);
        p.Remove(0); Compare(EventCodes.NewEquipmentItem, p);
    }
    [TestCaseSource(nameof(Families))]
    public void NullParameterDictionaryKeepsCaughtNativeConstructorFailure(EventCodes family)
    {
        Native(family, null!).Should().BeNull();
        CurrentEstimatedPriceIngress.Parse(new((short)family, null!))!.Outcome.Should().Be(CurrentPriceDiscoveryOutcome.ConstructorFailed);
    }
    [TestCaseSource(nameof(Families))]
    public async Task MainCharacterFalseSkipsOnlyVaultAndStillReachesPriceAdd(EventCodes family)
    {
        var source = new CurrentPriceHandlerReference(); source.trackingController.Policy = () => false;
        await Handler(source, family, Parameters());
        source.Trace.Should().Contain("price").And.NotContain("vault");
        CurrentEstimatedPriceIngress.Eligibility(family, Proof(family, null, false)).Should().Be(CurrentPriceHandlerEligibility.Reached);
        if (family == EventCodes.NewEquipmentItem) source.Trace.IndexOf("equipment").Should().BeLessThan(source.Trace.IndexOf("price"));
    }
    [TestCaseSource(nameof(Families))]
    public async Task NativeNullItemsNeverReachThePriceCallAndBannerReturnsNormally(EventCodes family)
    {
        var source = new CurrentPriceHandlerReference(); var p = Parameters(); p.Remove(0);
        if (family == EventCodes.NewSiegeBannerItem) await Handler(source, family, p);
        else
        {
            Func<Task> run = () => Handler(source, family, p); await run.Should().ThrowAsync<NullReferenceException>();
            source.trackingController.VaultController.Items.Clear(); source.trackingController.VaultController.Items.Add(Native(family, Parameters())!);
            await run.Should().ThrowAsync<NullReferenceException>();
        }
        source.Trace.Should().NotContain("price");
    }
    [TestCaseSource(nameof(Families))]
    public async Task PrecedingPhaseFailuresBlockAddButLaterFailuresRetainIt(EventCodes family)
    {
        if (family == EventCodes.NewSiegeBannerItem) return;
        foreach (var phase in new[] { "policy", "vault", "equipment", "loot" })
        {
            if (phase == "equipment" && family != EventCodes.NewEquipmentItem) continue;
            var source = new CurrentPriceHandlerReference();
            Action fail = () => throw new IOException(phase);
            if (phase == "policy") source.trackingController.Policy = () => throw new IOException(phase);
            if (phase == "vault") source.trackingController.VaultController.Before = fail;
            if (phase == "equipment") source.trackingController.EntityController.Before = fail;
            if (phase == "loot") source.trackingController.LootController.Before = fail;
            Func<Task> run = () => Handler(source, family, Parameters()); await run.Should().ThrowAsync<IOException>();
            source.Trace.Contains("price").Should().Be(phase == "loot");
            var proof = Proof(family, null);
            proof = phase switch
            {
                "policy" => proof with { CharacterPolicy = CurrentPricePhaseOutcome.Failed, MainCharacterAllowed = null,
                    Vault = CurrentPricePhaseOutcome.NotRequired, Equipment = CurrentPricePhaseOutcome.NotRequired },
                "vault" => proof with { Vault = CurrentPricePhaseOutcome.Failed, Equipment = CurrentPricePhaseOutcome.NotRequired },
                "equipment" => proof with { Equipment = CurrentPricePhaseOutcome.Failed }, _ => proof
            };
            CurrentEstimatedPriceIngress.Eligibility(family, proof).Should().Be(phase == "loot" ? CurrentPriceHandlerEligibility.Reached : CurrentPriceHandlerEligibility.Blocked);
        }
    }
    [TestCase(false)] [TestCase(true)]
    public void EncodedCaptureRetainsAllSevenAttemptsAndDistinctEventTimeServerAndClocks(bool encoded)
    {
        var capture = new CharacterCaptureFixtures(encoded: encoded); capture.Join(); var at = capture.Next();
        foreach (var family in Families) capture.Add(4, (short)family, Parameters(), at, at.AddSeconds(10));
        var shifted = Parameters(); shifted[6] = "shift"; shifted[7] = 5; shifted[8] = 70_000L; shifted[9] = new int[] { 10, 20 };
        capture.Add(4, (short)EventCodes.NewEquipmentItem, shifted, at.AddSeconds(1));
        var missing = Parameters(); missing.Remove(0); capture.Add(4, (short)EventCodes.NewSimpleItem, missing, at.AddSeconds(2));
        var snapshot = capture.Snapshot();
        snapshot.CurrentEstimatedPriceEvents.Should().HaveCount(9); snapshot.LatestCurrentEstimatedPriceSequence.Should().Be(9);
        snapshot.CurrentEstimatedPriceEvents.Take(7).Select(x => x.Input.Family).Should().Equal(Families);
        snapshot.CurrentEstimatedPriceEvents.Should().OnlyContain(x => x.Server == AlbionServerLocation.Europe && x.HandlerEvidence == null);
        snapshot.CurrentEstimatedPriceEvents[0].ObservedAt.Should().Be(at);
        snapshot.CurrentEstimatedPriceEvents[0].ReceivedAt.Should().Be(at.AddSeconds(10));
        snapshot.CurrentEstimatedPriceEvents[7].ReceivedAt.Should().BeNull();
        snapshot.CurrentEstimatedPriceEvents[7].Input.Item!.Quality.Should().Be(TrackingItemQuality.Masterpiece);
        snapshot.CurrentEstimatedPriceEvents[7].Input.Item!.Spells.Should().HaveCount(2);
        snapshot.CurrentEstimatedPriceEvents[8].Input.Outcome.Should().Be(CurrentPriceDiscoveryOutcome.MissingObjectIdentity);
        // The observer captures all seven item families (including NewSiegeBannerItem) and applies shifted equipment quality.
        snapshot.EstimatedMarketValueEvents.Should().HaveCount(9);
        snapshot.EstimatedMarketValueEvents[^2].Quality.Should().Be(TrackingItemQuality.Masterpiece);
        capture.Accumulator.SetCurrentServer(AlbionServerLocation.Asia);
        capture.Snapshot().CurrentEstimatedPriceEvents[0].Server.Should().Be(AlbionServerLocation.Europe);
    }
    [Test]
    public void CurrentAttemptSurvivesALaterLegacyParserFailureAndOwnsItsSpellCopy()
    {
        var accumulator = new TrackingPacketAccumulator(); var p = Parameters(); var spells = new int[] { 10, 20 }; p[8] = spells;
        accumulator.Add(new EventPacket((short)EventCodes.NewEquipmentItem, p)); spells[0] = 99;
        accumulator.CreateSnapshot().CurrentEstimatedPriceEvents[0].Input.Item!.Spells![0].Should().Be(10);
        Action run = () => accumulator.Add(new EventPacket((short)EventCodes.NewSimpleItem, null!));
        run.Should().Throw<Exception>();
        accumulator.CreateSnapshot().CurrentEstimatedPriceEvents.Should().HaveCount(2);
        accumulator.CreateSnapshot().CurrentEstimatedPriceEvents[1].Input.Outcome.Should().Be(CurrentPriceDiscoveryOutcome.ConstructorFailed);
    }
    [Test]
    public void BoundedStreamCountsRejectedAttemptsAndReceiptDefaultDoesNotCreatePriceClockProof()
    {
        var accumulator = new TrackingPacketAccumulator(maximumRetainedCurrentPriceEvents: 2);
        for (var i = 0; i < 5; i++) accumulator.Add(new EventPacket((short)EventCodes.NewSiegeBannerItem, []));
        accumulator.Add(new EventPacket((short)EventCodes.UpdateFame, new() { [2] = 1L }));
        var snapshot = accumulator.CreateSnapshot(); snapshot.LatestCurrentEstimatedPriceSequence.Should().Be(5);
        snapshot.CurrentEstimatedPriceEvents.Select(x => x.Sequence).Should().Equal(4, 5);
        snapshot.CurrentEstimatedPriceEvents.Should().OnlyContain(x => x.ReceivedAt == x.ObservedAt && x.HandlerEvidence == null);
        CurrentEstimatedPriceIngress.Parse(new((short)EventCodes.UpdateFame, [])).Should().BeNull();
        foreach (var maximum in new[] { 0, 16_385 })
        { Action create = () => _ = new TrackingPacketAccumulator(maximumRetainedCurrentPriceEvents: maximum); create.Should().Throw<ArgumentOutOfRangeException>(); }
    }
}
