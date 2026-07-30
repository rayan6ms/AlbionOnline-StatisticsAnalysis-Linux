using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Combat;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Events;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardCombatEvidenceTests
{
    private static readonly DateTimeOffset Start = CharacterCaptureFixtures.Start;
    private static readonly Guid Alice = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931"), Bob = Guid.Parse("2a72a329-2023-443e-87dc-c15b4af86192");
    private static readonly IReadOnlyDictionary<int, long> Prices = new Dictionary<int, long> { [1] = 10, [2] = 20, [3] = 30, [4] = -40 };
    private static int[] Slots(params int[] ids) => Enumerable.Range(0, 10).Select(i => i < ids.Length ? ids[i] : 0).ToArray();
    private static DashboardCombatEvidenceProvider Provider(TrackingPacketSnapshot image,
        Func<TrackingSessionEvent, bool?>? allowed = null, Func<TrackingSessionEvent, IReadOnlyDictionary<int, long>?>? prices = null)
        => new(image, new(image.CaptureStartedAt!.Value), allowed ?? (_ => true), prices ?? (_ => Prices));
    private static TrackingSessionEvent Result(TrackingPacketSnapshot image) => image.SessionEvents.Last(x => x.DashboardCombat?.EventCode != (int)EventCodes.KilledPlayer && x.DashboardCombat is not null);
    private static int Type(TrackingSessionEvent value) => DashboardCombatRules.ResultType(value.DashboardCombat.VictimObjectId,
        value.DashboardCombat.VictimName, value.DashboardCombat.KillerObjectId, value.DashboardCombat.KillerName,
        value.DashboardCombat.IsLethal, value.Player.ObjectId, value.Player.CharacterName);
    private static DashboardCombatParticipantsEvidence? Resolve(TrackingPacketSnapshot image)
        => Provider(image).Resolve(Result(image), Type(Result(image)));

    [TestCase("byte", true)] [TestCase("short", true)] [TestCase("int", true)] [TestCase("unsupported", true)]
    [TestCase("byte", false)] [TestCase("short", false)] [TestCase("int", false)] [TestCase("unsupported", false)]
    public void EquipmentPacketTypes_MatchActualWpfDecoders(string type, bool discovery)
    {
        var f = new Fixture(); f.Join();
        object slots = type switch { "byte" => new byte[] { 1, 2, 3, 4, 0, 1, 2, 3, 4, 0 },
            "short" => new short[] { 1, -2, 3, 4, 0, 1, 2, 3, 4, 0 }, "int" => Slots(1, -2, 3, 4, 0, 1, 2, 3, 4), _ => new object[] { 1, 2 } };
        var p = new Dictionary<byte, object> { [0] = 200L, [1] = " Bob ", [7] = Bob.ToByteArray(), [discovery ? (byte)40 : (byte)2] = slots };
        var windows = discovery ? new NewCharacterEvent(p).CharacterEquipment : new CharacterEquipmentChangedEvent(p).CharacterEquipment;
        f.Event(discovery ? EventCodes.NewCharacter : EventCodes.CharacterEquipmentChanged, p);
        var raw = f.Snapshot().DashboardCombatEntityEvents.Last();
        raw.EquipmentSlots!.Where(x => x > 0).Should().Equal(windows.GetEquippedItemIndexes());
        raw.HasIncompleteEvidence.Should().BeFalse();
    }

    [Test]
    public void Changes_AcceptShortPartialArraysWhileDiscoveryNeedsTenSlots()
    {
        var f = new Fixture(); f.Join(); f.New();
        f.Event(EventCodes.CharacterEquipmentChanged, new() { [0] = 200L, [2] = new short[] { 3, 2 } }); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(3, 2); CompareOracle(image);
        f.Event(EventCodes.NewCharacter, new() { [0] = 200L, [1] = "Bob", [7] = Bob.ToByteArray(), [40] = new short[] { 1 } }); f.Result();
        Resolve(f.Snapshot()).Should().BeNull();
    }

    [TestCase(false, true, 18)] [TestCase(true, true, 19)] [TestCase(false, false, 21)] [TestCase(true, false, 22)]
    public void Results_FreezeEquipmentNamesAndIntegerPricesAtEachReceipt(bool localVictim, bool lethal, int type)
    {
        var f = new Fixture(); f.Join(); f.Equipment(100, 1, 2, 1); f.New(ids: [3, 4, 999, 3]);
        f.Result(localVictim, lethal); f.Equipment(100, 3); f.Equipment(200, 1); f.Result(localVictim, lethal);
        var image = f.Snapshot(); var proof = Provider(image); var rows = image.SessionEvents.Where(x => x.DashboardCombat is not null).ToArray();
        var first = proof.Resolve(rows[0], type)!; var second = proof.Resolve(rows[1], type)!;
        (localVictim ? first.Victim : first.Killer).EquipmentItemIndexes.Should().Equal(1, 2, 1);
        (localVictim ? first.Killer : first.Victim).EstimatedEquipmentValue.Should().Be(60);
        (localVictim ? second.Victim : second.Killer).EquipmentItemIndexes.Should().Equal(3);
        proof.Resolve(rows[0], type + 1).Should().BeNull(); proof.Resolve(rows[0] with { }, type).Should().BeNull();
        CompareOracle(image);
    }

    [Test]
    public void LeaveAndEmptyUpdates_RetainRememberedPlayerEquipmentAndInspectionDoesNotReplaceIt()
    {
        var f = new Fixture(); f.Join(); f.Equipment(100, 1); f.New(ids: [2, 3]);
        f.Event(EventCodes.Leave, new() { [0] = 200L }); f.Equipment(200); f.Equipment(100);
        f.Response(OperationCodes.GetCharacterEquipment, new() { [0] = Bob.ToByteArray(), [1] = Slots(1) }); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(2, 3);
        Resolve(image)!.Killer.EquipmentItemIndexes.Should().Equal(1); CompareOracle(image);
    }

    [Test]
    public void ProvisionalEquipment_FirstInsertionWinsAndOverridesDiscoveryEvenAfterExpiry()
    {
        var f = new Fixture(); f.Join(); f.Equipment(200, 2); f.Equipment(200, 3); f.At = Start.AddSeconds(90);
        f.New(ids: [1]); f.Result(); var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(2); CompareOracle(image);
        f.New(ids: [3]); f.Result(); Resolve(f.Snapshot())!.Victim.EquipmentItemIndexes.Should().Equal(3); CompareOracle(f.Snapshot());
    }

    [TestCase(29, true)] [TestCase(30, false)] [TestCase(59, false)] [TestCase(60, true)] [TestCase(90, false)] [TestCase(120, true)]
    public void ProvisionalCleanup_PreservesUpstreamSecondsComponentAndSelectedBeforeCleanup(int elapsed, bool retained)
    {
        var f = new Fixture(); f.Join(); f.Equipment(200, 2); f.Equipment(300, 3);
        f.At = Start.AddSeconds(elapsed); f.New(ids: [1]); f.New(id: 300, guid: Guid.NewGuid(), name: "Other", ids: [1]);
        f.Result(victimId: 300, victimName: "Other"); var image = f.Snapshot();
        Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(retained ? [3] : [1]); CompareOracle(image);
    }

    [Test]
    public void SameGuidNewId_PaNameAndObjectIdCollisionMatchWpfIndexRules()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.New(id: 201, name: "PA", ids: []);
        f.Result(victimId: 200); f.Result(victimId: 201);
        var image = f.Snapshot(); var results = image.SessionEvents.Where(x => x.DashboardCombat is not null).ToArray(); var proof = Provider(image);
        proof.Resolve(results[0], 18)!.Victim.EquipmentItemIndexes.Should().BeEmpty();
        proof.Resolve(results[1], 18)!.Victim.EquipmentItemIndexes.Should().Equal(2); CompareOracle(image);
        f.New(id: 201, guid: Guid.NewGuid(), name: "Collision", ids: [3]); f.New(id: 202, ids: [1]); f.Result(victimId: 201);
        Resolve(f.Snapshot())!.Victim.EquipmentItemIndexes.Should().Equal(3); CompareOracle(f.Snapshot());
    }

    [Test]
    public void MissingJoinInteractGuid_SetsLocalIdentityButDoesNotAddLocalEntity()
    {
        var f = new Fixture(); f.Join(interact: false); f.Equipment(100, 1); f.New(ids: [2]); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Killer.EquipmentItemIndexes.Should().BeEmpty(); CompareOracle(image);
    }

    [Test]
    public void LocalCharacterChange_RemovesStaleLocalButRemembersGuidEquipment()
    {
        var f = new Fixture(); f.Join(); f.Equipment(100, 1); f.New(ids: [2]); f.Result();
        f.Join("Later", guid: Guid.NewGuid(), id: 101); f.Result(killerId: 101, killerName: "Later");
        var image = f.Snapshot(); Resolve(image)!.Killer.EquipmentItemIndexes.Should().BeEmpty(); CompareOracle(image);
        f.Join(interact: false); f.Result(); Resolve(f.Snapshot())!.Killer.EquipmentItemIndexes.Should().BeEmpty(); // existing other local wins over LocalUserData fallback
        CompareOracle(f.Snapshot());
    }

    [TestCase(30, 2)] [TestCase(31, 3)]
    public void PendingCandidate_FreezesEarlierEquipmentAndPricesUntilStrictThirtySecondExpiry(int elapsed, int item)
    {
        var f = new Fixture(); f.Join(); f.Equipment(100, 1); f.New(ids: [2]); f.Candidate(); f.Equipment(200, 3);
        f.At = Start.AddSeconds(elapsed); f.Result(); var image = f.Snapshot();
        Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(item); CompareOracle(image);
        var proof = Provider(image, prices: value => value.DashboardCombat.EventCode == (int)EventCodes.KilledPlayer ? Prices : new Dictionary<int, long> { [3] = 999 });
        proof.Resolve(Result(image), 18)!.Victim.EstimatedEquipmentValue.Should().Be(elapsed == 30 ? 20 : 999);
    }

    [TestCase(true)] [TestCase(false)]
    public void PendingCandidate_IsConsumedBeforeUnrelatedOrRecordedResult(bool unrelated)
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Candidate(); f.Equipment(200, 3);
        f.Result(killerId: unrelated ? 300 : 100, killerName: unrelated ? "Other" : "Alice"); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(3); CompareOracle(image);
    }

    [TestCase(false)] [TestCase(null)]
    public void PendingPolicy_IsExplicitAndDeniedCandidateDoesNotOverrideEquipment(bool? allowed)
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Candidate(); f.Equipment(200, 3); f.Result(); var image = f.Snapshot();
        var result = Provider(image, _ => allowed).Resolve(Result(image), 18);
        if (allowed is null) result.Should().BeNull(); else result!.Victim.EquipmentItemIndexes.Should().Equal(3);
    }

    [Test]
    public void PendingSurvivesJoinAndDuplicateCandidateReplacesEarlierSnapshot()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Candidate(); f.Equipment(200, 3); f.Candidate(); f.Join(); f.Equipment(200, 1); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(3); CompareOracle(image);
    }

    [Test]
    public void NegativeResult_UsesNameOnlyForNonpositiveKillerIdAndRejectsAmbiguousNameOrder()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Result(localVictim: true, killerId: 0, killerName: "bOB");
        var image = f.Snapshot(); Resolve(image)!.Killer.EquipmentItemIndexes.Should().Equal(2); CompareOracle(image);
        f.Result(localVictim: true, killerId: 999); Resolve(f.Snapshot())!.Killer.EquipmentItemIndexes.Should().BeEmpty();
        f.New(id: 201, guid: Guid.NewGuid(), name: "BOB", ids: [3]); f.Result(localVictim: true, killerId: 0);
        Resolve(f.Snapshot()).Should().BeNull();
    }

    [TestCase(EventCodes.NewEquipmentItem)] [TestCase(EventCodes.ActiveSpellEffectsUpdate)]
    public void DormantWeaponInputs_PreserveEquipmentAndUncodedOldMarkersRemainUnavailable(EventCodes code)
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Result(); f.Event(code, []); f.Result(); var image = f.Snapshot();
        var rows = image.SessionEvents.Where(x => x.DashboardCombat is not null).ToArray(); var proof = Provider(image);
        proof.Resolve(rows[0], 18).Should().BeEquivalentTo(proof.Resolve(rows[1], 18));
        var old = image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.Select(x => x.Kind == TrackingDashboardCombatEntityEventKind.UnsupportedMutation
            ? x with { SourceEventCode = null } : x).ToArray() };
        Provider(old).Resolve(rows[1], 18).Should().BeNull(); CompareOracle(image);
    }

    [Test]
    public void ClusterResponsePruning_IsGatedAndReceiptAbsenceDoesNotUseObservedClock()
    {
        var f = new Fixture(); f.Join(); f.Response(OperationCodes.ChangeCluster, new() { [0] = "1001" }); f.Result(); Resolve(f.Snapshot()).Should().BeNull();
        f = new Fixture(); f.Join(); f.New(ids: [2]); f.Result(); var image = f.Snapshot();
        var noReceipt = image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.Select(x => x with { ReceivedAtUtc = null }).ToArray() };
        Resolve(noReceipt).Should().BeNull();
    }

    [Test]
    public void MissingBaselineWatermarkPrefixTailSessionHistoryOrCaptureIdentity_RemainsUnavailable()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Candidate(); f.Result(); var image = f.Snapshot(); var result = Result(image);
        new DashboardCombatEvidenceProvider(image, null, _ => true, _ => Prices).Resolve(result, 18).Should().BeNull();
        new DashboardCombatEvidenceProvider(image, new(Start.AddSeconds(1)), _ => true, _ => Prices).Resolve(result, 18).Should().BeNull();
        foreach (var invalid in new[]
        {
            image with { LatestDashboardCombatEntityEventSequence = null }, image with { CaptureStartedAt = null },
            image with { LatestCaptureSequence = null }, image with { LatestSessionEventSequence = image.LatestSessionEventSequence + 1 },
            image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.Skip(1).ToArray() },
            image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.SkipLast(1).ToArray() },
            image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.Reverse().ToArray() },
            image with { SessionEvents = image.SessionEvents.Skip(1).ToArray() },
            image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.Select(x => x with { CaptureSequence = 1 }).ToArray() }
        }) new DashboardCombatEvidenceProvider(invalid, new(Start), _ => true, _ => Prices).Resolve(result, 18).Should().BeNull();
        var absent = result with { DashboardCombat = result.DashboardCombat with { AfterDashboardCombatEntityEventSequence = null } };
        Provider(image with { SessionEvents = image.SessionEvents.Select(x => ReferenceEquals(x, result) ? absent : x).ToArray() }).Resolve(absent, 18).Should().BeNull();
        Provider(image).Resolve(result, 18).Should().NotBeNull();
    }

    [Test]
    public void CatalogAndPublication_AreFrozenReadOnlyCheckedAndExplicitlyUnavailable()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2, 2]); f.Result(); var image = f.Snapshot();
        var catalog = new Dictionary<int, long> { [2] = 20 }; var proof = Provider(image, prices: _ => catalog);
        catalog[2] = 999; proof.Resolve(Result(image), 18)!.Victim.EstimatedEquipmentValue.Should().Be(40);
        Action mutate = () => ((IList<int>)proof.Resolve(Result(image), 18)!.Victim.EquipmentItemIndexes).Add(7);
        mutate.Should().Throw<NotSupportedException>(); Provider(image, prices: _ => null).Resolve(Result(image), 18).Should().BeNull();
        Action overflow = () => Provider(image, prices: _ => new Dictionary<int, long> { [2] = long.MaxValue }); overflow.Should().Throw<OverflowException>();
        Action failed = () => Provider(image, prices: _ => throw new InvalidOperationException("catalog")); failed.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void RawLocalWhitespaceIdentity_MatchesCurrentEntityWithoutTrimming()
    {
        var f = new Fixture(); f.Join(" Alice "); f.Result(killerName: " Alice "); Resolve(f.Snapshot()).Should().NotBeNull();
    }

    [Test]
    public async Task EncodedPhotonIpc_HostAppendRetrySaveRestartAndOlderMessagesRespectFrozenProof()
    {
        var f = new Fixture(encoded: true); f.Join(); f.Equipment(100, 1); f.New(ids: [2]); f.Candidate(); f.Equipment(200, 3); f.Result();
        var image = Ipc(f.Snapshot()); var proof = Provider(image); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(2); CompareOracle(image);
        JsonSerializer.Deserialize<TrackingPacketSnapshot>(JsonSerializer.Serialize(image))!.DashboardCombatEntityEvents.Should().BeEquivalentTo(image.DashboardCombatEntityEvents);
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fail = true;
        var location = new DashboardLocationEvidenceProvider(new DashboardWorldCatalog([new("1001", "Forest", "OPENWORLD_BLACK")]), CultureInfo.InvariantCulture, x => x);
        DashboardSessionHost Host() => new(new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe),
            _ => new(0, 0, 4), combat: new((value, context) => fail ? throw new InvalidOperationException("retry") : location.ResolveLootArea(value, context), proof.Resolve));
        var host = Host(); await host.LoadAsync(Start.UtcDateTime);
        Func<Task> apply = async () => await host.ApplyAsync(image, Start.AddMinutes(1).UtcDateTime);
        await apply.Should().ThrowAsync<InvalidOperationException>(); host.Current.Files.Should().BeEmpty();
        fail = false; await apply(); await apply(); await host.SaveAsync(); var entry = host.Current.Files.Single().Entries.Should().ContainSingle().Subject;
        entry.CombatVictim!.EquipmentItemIndexes.Should().Equal(2); host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = Host(); await restarted.LoadAsync(Start.AddMinutes(1).UtcDateTime); await restarted.ApplyAsync(image, Start.AddMinutes(1).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo([entry]);
        var node = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, image)))!;
        var snapshot = node["Update"]!["Snapshot"]!.AsObject(); snapshot.Remove("DashboardCombatEntityEvents"); snapshot.Remove("LatestDashboardCombatEntityEventSequence");
        var old = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!;
        Provider(old).Resolve(Result(old), 18).Should().BeNull();
    }

    [Test]
    public async Task UnavailableProof_IsDurablyIncompleteAndCannotAmendAnAlreadyConsumedResult()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Result(); var image = f.Snapshot();
        var proof = Provider(image, prices: _ => null);
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        DashboardSessionHost Host() => new(new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe),
            _ => new(0, 0, 4), combat: new((_, _) => new("1001", 7, null), (value, type) => proof.Resolve(value, type)));
        var host = Host(); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(image, Start.AddMinutes(1).UtcDateTime);
        host.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeTrue();
        await host.SaveAsync(); proof = Provider(image); var restarted = Host(); await restarted.LoadAsync(Start.AddMinutes(1).UtcDateTime);
        await restarted.ApplyAsync(image, Start.AddMinutes(1).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEmpty(); restarted.Current.HasIncompleteContext.Should().BeTrue();
    }

    [Test]
    public void RetainedWindowLoss_AndMalformedSlotOrEnumEvidenceDoNotCertifyEmptyEquipment()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Result(); var image = f.Snapshot();
        foreach (var input in new[] { image.DashboardCombatEntityEvents.Last() with { EquipmentSlots = null },
            image.DashboardCombatEntityEvents.Last() with { EquipmentSlots = [2] },
            image.DashboardCombatEntityEvents.Last() with { Kind = (TrackingDashboardCombatEntityEventKind)999 } })
            Resolve(image with { DashboardCombatEntityEvents = [image.DashboardCombatEntityEvents[0], input] }).Should().BeNull();
        for (var i = 0; i < 8192; i++) f.Event(EventCodes.Leave, new() { [0] = 999L });
        f.Result(); image = f.Snapshot(); image.DashboardCombatEntityEvents.Should().HaveCount(8192);
        image.LatestDashboardCombatEntityEventSequence.Should().BeGreaterThan(8192); Resolve(image).Should().BeNull();
    }

    [Test]
    public void CaptureOwnsItsEquipmentArrayAndIgnoresAbsentDiscoveryIdentity()
    {
        var f = new Fixture(); f.Join(); var slots = Slots(2);
        f.Event(EventCodes.NewCharacter, new() { [0] = 200L, [1] = "Bob", [7] = Bob.ToByteArray(), [40] = slots });
        slots[0] = 999; f.Event(EventCodes.NewCharacter, new() { [0] = 200L, [1] = "Changed", [40] = Slots(3) }); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(2); CompareOracle(image);
    }

    // Actual linked result resolver, pending candidate matcher, and frozen upstream entity/cache bodies.
    internal static void CompareOracle(TrackingPacketSnapshot image,
        Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? pruning = null)
    {
        var windows = new DashboardCombatEntityReference(); var index = 0; var pending = new List<PendingPlayerKill>();
        var proof = new DashboardCombatEvidenceProvider(image, new(image.CaptureStartedAt!.Value), _ => true, _ => Prices, pruning);
        CombatPlayerSnapshot Snapshot(string name, IReadOnlyList<int>? ids)
        { var indexes = ids?.Where(x => x > 0).ToList() ?? []; return new() { Name = name ?? "", EquipmentItemIndexes = indexes, EstimatedEquipmentValue = indexes.Sum(x => Math.Max(0, Prices.GetValueOrDefault(x))) }; }
        DashboardCombatPlayerRecord Portable(CombatPlayerSnapshot player) => new() { Name = player.Name, EquipmentItemIndexes = player.EquipmentItemIndexes, EstimatedEquipmentValue = player.EstimatedEquipmentValue };
        foreach (var value in image.SessionEvents)
        {
            while (index < image.DashboardCombatEntityEvents.Count && image.DashboardCombatEntityEvents[index].CaptureSequence <= value.CaptureSequence)
            {
                var input = image.DashboardCombatEntityEvents[index++];
                windows.Apply(input, input.SourceOperationCode == (int)OperationCodes.ChangeCluster ? pruning?.Invoke(input, windows.PruneRoster()) : null);
            }
            var raw = value.DashboardCombat; if (raw is null) continue; var now = value.ReceivedAtUtc!.Value.UtcDateTime;
            if (raw.EventCode == (int)EventCodes.KilledPlayer)
            {
                if (windows.LocalUserData.UserObjectId != raw.KillerObjectId || string.IsNullOrWhiteSpace(raw.VictimName)) continue;
                pending.RemoveAll(x => now - x.OccurredAtUtc > TimeSpan.FromSeconds(30) || x.Matches(raw.VictimObjectId, raw.VictimName));
                pending.Add(new(raw.VictimObjectId, raw.VictimName, Snapshot(windows.LocalUserData.Username, windows.GetLastLocalCharacterEquipment()?.GetEquippedItemIndexes()),
                    Snapshot(raw.VictimName, windows.GetLastKnownCharacterEquipment(raw.VictimObjectId)?.GetEquippedItemIndexes()), now)); continue;
            }
            pending.RemoveAll(x => now - x.OccurredAtUtc > TimeSpan.FromSeconds(30));
            var candidate = pending.LastOrDefault(x => x.Matches(raw.VictimObjectId, raw.VictimName)); if (candidate is not null) pending.Remove(candidate);
            var result = PlayerCombatResultResolver.Resolve(raw.VictimObjectId, raw.VictimName, raw.KillerObjectId, raw.KillerName, raw.IsLethal, windows.LocalUserData.UserObjectId, windows.LocalUserData.Username);
            var type = result switch { PlayerCombatResult.Kill => 18, PlayerCombatResult.Death => 19, PlayerCombatResult.Knockout => 21, PlayerCombatResult.KnockedOut => 22, _ => -1 };
            if (type < 0) continue;
            var killer = type is 18 or 21 ? candidate?.Killer ?? Snapshot(windows.LocalUserData.Username, windows.GetLastLocalCharacterEquipment()?.GetEquippedItemIndexes())
                : Snapshot(raw.KillerName, (raw.KillerObjectId > 0 ? windows.GetLastKnownCharacterEquipment(raw.KillerObjectId) : windows.GetLastKnownCharacterEquipment(raw.KillerName))?.GetEquippedItemIndexes());
            var victim = type is 18 or 21 ? candidate?.Victim ?? Snapshot(raw.VictimName, windows.GetLastKnownCharacterEquipment(raw.VictimObjectId)?.GetEquippedItemIndexes())
                : Snapshot(windows.LocalUserData.Username, windows.GetLastLocalCharacterEquipment()?.GetEquippedItemIndexes());
            proof.Resolve(value, type).Should().BeEquivalentTo(new DashboardCombatParticipantsEvidence(Portable(killer), Portable(victim)));
        }
    }

    private static TrackingPacketSnapshot Ipc(TrackingPacketSnapshot image) => CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1,
        new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, image))).Update!.Snapshot!;
    internal sealed class Fixture(bool encoded = false)
    {
        private readonly TrackingPacketAccumulator _accumulator = new();
        public DateTimeOffset At { get; set; } = Start;
        public void Join(string name = "Alice", Guid? guid = null, long id = 100, bool interact = true)
        {
            _accumulator.SetCurrentServer(AlbionServerLocation.Europe);
            var p = new Dictionary<byte, object> { [0] = id, [1] = (guid ?? Alice).ToByteArray(), [2] = name, [8] = "1001", [65] = "1001" };
            if (interact) p[54] = Alice.ToByteArray(); Response(OperationCodes.Join, p);
        }
        public void New(long id = 200, Guid? guid = null, string name = "Bob", int[]? ids = null)
            => Event(EventCodes.NewCharacter, new() { [0] = id, [1] = name, [7] = (guid ?? Bob).ToByteArray(), [40] = Slots(ids ?? []) });
        public void Equipment(long id, params int[] ids) => Event(EventCodes.CharacterEquipmentChanged, new() { [0] = id, [2] = Slots(ids) });
        public void Candidate() => Event(EventCodes.KilledPlayer, new() { [0] = 100L, [1] = 200L, [2] = "Bob" });
        public void Result(bool localVictim = false, bool lethal = true, long? victimId = null, string? victimName = null, long? killerId = null, string? killerName = null)
            => Event(EventCodes.Died, new() { [1] = victimId ?? (localVictim ? 100L : 200L), [2] = victimName ?? (localVictim ? "Alice" : "Bob"),
                [9] = killerId ?? (localVictim ? 200L : 100L), [10] = killerName ?? (localVictim ? "Bob" : "Alice"), [17] = lethal });
        public void Event(EventCodes code, Dictionary<byte, object> p) => Add(4, (short)code, p);
        public void Response(OperationCodes code, Dictionary<byte, object> p) => Add(3, (short)code, p);
        public TrackingPacketSnapshot Snapshot() => _accumulator.CreateSnapshot(At.AddMinutes(1)) with { CaptureStartedAt = Start };
        private void Add(int type, short code, Dictionary<byte, object> p)
        {
            if (!encoded)
            { if (type == 4) _accumulator.Add(new EventPacket(code, p), At, At); else _accumulator.Add(new ResponsePacket(code, p), At, At); return; }
            var builder = ReceiverBuilder.Create(); builder.AddObserver<EventPacket>(x => _accumulator.Add(x, At, At));
            builder.AddObserver<ResponsePacket>(x => _accumulator.Add(x, At, At)); builder.Build().ReceivePacket(Photon(type, code, p));
        }
    }
    internal static byte[] Photon(int type, short code, Dictionary<byte, object> p)
    {
        var payload = new List<byte> { 0, (byte)type, 1 }; if (type == 3) payload.AddRange([0, 0, 8]);
        payload.Add((byte)(p.Count + 1)); payload.Add(type == 4 ? (byte)252 : (byte)253); Write(code);
        foreach (var (key, value) in p) { payload.Add(key); Write(value); }
        var packet = new byte[24 + payload.Count]; packet[3] = 1; packet[12] = 6;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(16, 4), 12 + payload.Count); BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(20, 4), 1);
        payload.CopyTo(packet, 24); return packet;
        void UInt(ulong number) { while (number >= 128) { payload.Add((byte)(number | 128)); number >>= 7; } payload.Add((byte)number); }
        void Int(int number) => UInt((uint)((number << 1) ^ (number >> 31)));
        void Write(object value)
        {
            switch (value)
            {
                case null: payload.Add(8); break;
                case short x: payload.Add(4); payload.AddRange(BitConverter.GetBytes(x)); break;
                case int x: payload.Add(9); Int(x); break;
                case long x: payload.Add(10); UInt((ulong)((x << 1) ^ (x >> 63))); break;
                case bool x: payload.Add(x ? (byte)28 : (byte)27); break;
                case string x: var bytes = Encoding.UTF8.GetBytes(x); payload.Add(7); UInt((uint)bytes.Length); payload.AddRange(bytes); break;
                case byte[] x: payload.Add(67); UInt((uint)x.Length); payload.AddRange(x); break;
                case int[] x: payload.Add(73); UInt((uint)x.Length); foreach (var item in x) Int(item); break;
                case string[] x: payload.Add(71); UInt((uint)x.Length); foreach (var item in x) { var textBytes = Encoding.UTF8.GetBytes(item); UInt((uint)textBytes.Length); payload.AddRange(textBytes); } break;
                case object[] x: payload.Add(23); UInt((uint)x.Length); foreach (var item in x) Write(item); break;
                default: throw new InvalidOperationException("Unsupported fixture value.");
            }
        }
    }
}
