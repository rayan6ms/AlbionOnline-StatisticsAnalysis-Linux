using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Events;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Fixture = StatisticsAnalysisTool.Network.Tests.Application.DashboardCombatEvidenceTests.Fixture;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardCombatPartyPruningTests
{
    private static readonly DateTimeOffset Start = CharacterCaptureFixtures.Start;
    private static readonly Guid Alice = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931"), Bob = Guid.Parse("2a72a329-2023-443e-87dc-c15b4af86192"), Carol = Guid.Parse("115688a0-d23e-4c76-95cd-b3f97103dca0");
    private static TrackingSessionEvent Last(TrackingPacketSnapshot image) => image.SessionEvents.Last(x => x.DashboardCombat is not null);
    private static int Type(TrackingSessionEvent x) => DashboardCombatRules.ResultType(x.DashboardCombat.VictimObjectId, x.DashboardCombat.VictimName,
        x.DashboardCombat.KillerObjectId, x.DashboardCombat.KillerName, x.DashboardCombat.IsLethal, x.Player.ObjectId, x.Player.CharacterName);
    private static DashboardCombatEvidenceProvider Provider(TrackingPacketSnapshot image,
        Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? prune = null)
        => new(image, new(Start), _ => true, _ => new Dictionary<int, long> { [1] = 10, [2] = 20, [3] = 30 }, prune);
    private static DashboardCombatParticipantsEvidence? Resolve(TrackingPacketSnapshot image,
        Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? prune = null)
        => Provider(image, prune).Resolve(Last(image), Type(Last(image)));
    private static void Group(Fixture f, params (Guid Guid, string Name)[] members)
        => f.Event(EventCodes.PartyJoined, new() { [8] = members.SelectMany(x => x.Guid.ToByteArray()).ToArray(), [9] = members.Select(x => x.Name).ToArray() });
    private static void Joined(Fixture f, Guid guid, string name = "Bob") => f.Event(EventCodes.PartyPlayerJoined, new() { [1] = guid.ToByteArray(), [2] = name });
    private static void Left(Fixture f, Guid guid) => f.Event(EventCodes.PartyPlayerLeft, new() { [1] = guid.ToByteArray() });
    private static void Change(Fixture f) => f.Response(OperationCodes.ChangeCluster, new() { [0] = "1001" });
    private static DashboardCombatPruningEvidence Facts(TrackingDashboardCombatEntityEvent input,
        IReadOnlyList<DashboardCombatPruneParticipant> roster, long damage = 0, long? updated = null, long? clock = null)
        => new(Start, input.CaptureSequence, roster.Select(x => new DashboardCombatPruneFact(x.CharacterGuid, updated ?? Start.UtcTicks, damage,
            clock ?? input.ReceivedAtUtc!.Value.UtcTicks)).ToArray());
    private static void Compare(TrackingPacketSnapshot image,
        Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? prune = null)
        => DashboardCombatEvidenceTests.CompareOracle(image, prune);

    [TestCase("packed")] [TestCase("objects")] [TestCase("compact-invalid")] [TestCase("trailing-bytes")]
    [TestCase("duplicates")] [TestCase("empty-guid")] [TestCase("missing")] [TestCase("old-fields")]
    public void PartyJoined_UsesActualWpfEightNineDecoderAndPreservesRawDictionaryOrder(string shape)
    {
        object guids = Bob.ToByteArray().Concat(Carol.ToByteArray()).ToArray(); object names = new[] { " Bob ", "Carol" };
        if (shape == "objects") guids = new object[] { Bob.ToByteArray(), Carol.ToByteArray() };
        if (shape == "compact-invalid") { guids = new object[] { "bad", Bob.ToByteArray(), Carol.ToByteArray() }; names = new object[] { " Bob ", 7 }; }
        if (shape == "trailing-bytes") guids = ((byte[])guids).Concat(new byte[] { 1, 2, 3 }).ToArray();
        if (shape == "duplicates") { guids = Bob.ToByteArray().Concat(Bob.ToByteArray()).ToArray(); names = new[] { "First", "Last" }; }
        if (shape == "empty-guid") { guids = Guid.Empty.ToByteArray().Concat(Bob.ToByteArray()).ToArray(); names = new[] { "Blank", "  " }; }
        var p = new Dictionary<byte, object> { [8] = guids, [9] = names };
        if (shape == "missing") p.Remove(9);
        if (shape == "old-fields") p = new() { [4] = guids, [5] = names };
        var windows = new PartyJoinedEvent(p); var f = new Fixture(); f.Join(); f.Event(EventCodes.PartyJoined, p);
        var raw = f.Snapshot().DashboardCombatEntityEvents.Last();
        raw.PartyMembers!.Select(x => (x.CharacterGuid, x.Name)).Should().Equal(windows.PartyUsers.Select(x => (x.Key, x.Value)));
        raw.SourceEventCode.Should().Be((int)EventCodes.PartyJoined); raw.Kind.Should().Be(TrackingDashboardCombatEntityEventKind.UnsupportedMutation);
        raw.HasIncompleteEvidence.Should().BeFalse();
    }

    [TestCase(" Bob ")] [TestCase("")] [TestCase("  ")] [TestCase(7)] [TestCase(null)]
    public void IndividualPartyDecode_MatchesWpfDefaultsAndStringOnlyName(object? name)
    {
        var p = new Dictionary<byte, object> { [1] = new byte[] { 1, 2 }, [2] = name! };
        var windows = new PartyPlayerJoinedEvent(p); var f = new Fixture(); f.Join(); f.Event(EventCodes.PartyPlayerJoined, p);
        var raw = f.Snapshot().DashboardCombatEntityEvents.Last(); raw.CharacterGuid.Should().Be(windows.UserGuid); raw.Name.Should().Be(windows.Username);
        f.Result(); Compare(f.Snapshot());
    }

    [Test]
    public void GroupSynthesis_DoesNotRenameKnownEntitiesAndPreservesIdEquipmentAndPartyFlags()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); Group(f, (Bob, "Renamed"), (Carol, "Carol")); f.Result();
        var image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(2); Compare(image);
        Change(f); f.Result(localVictim: true, killerId: 0, killerName: "Bob"); image = f.Snapshot();
        DashboardCombatPruningEvidence Prune(TrackingDashboardCombatEntityEvent input, IReadOnlyList<DashboardCombatPruneParticipant> roster)
        {
            roster.Single(x => x.CharacterGuid == Bob).Should().Be(new DashboardCombatPruneParticipant(Bob, 200, "Bob", false, true));
            roster.Single(x => x.CharacterGuid == Alice).IsInParty.Should().BeFalse();
            roster.Single(x => x.CharacterGuid == Carol).ObjectId.Should().BeNull();
            return Facts(input, roster);
        }
        Resolve(image, Prune)!.Killer.EquipmentItemIndexes.Should().Equal(2); Compare(image, Prune);
    }

    [Test]
    public void IndividualSynthesis_PreservesEquipmentAndInheritedIdWithoutConsumingProvisionalEquipment()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.New(guid: Carol, name: "Carol", ids: [3]); f.New(id: 201, guid: Carol, name: "Carol");
        f.Equipment(200, 1); Joined(f, Bob, "Renamed"); f.Result(victimName: "Renamed"); var image = f.Snapshot();
        Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(2); Compare(image);
        f.New(name: "PA"); f.Result(victimName: "Renamed"); image = f.Snapshot(); Resolve(image)!.Victim.EquipmentItemIndexes.Should().Equal(1); Compare(image);
    }

    [Test]
    public void IndividualJoinCanDemoteLocalSubtype_WhileRememberedLocalGuidEquipmentSurvivesPruning()
    {
        var f = new Fixture(); f.Join(); f.Equipment(100, 1); f.New(ids: [2]); Joined(f, Alice, "Alice");
        f.Event(EventCodes.PartyDisbanded, []); f.At = Start.AddMinutes(3); Change(f); f.Result(); var image = f.Snapshot();
        DashboardCombatPruningEvidence Prune(TrackingDashboardCombatEntityEvent input, IReadOnlyList<DashboardCombatPruneParticipant> roster)
        {
            roster.Single(x => x.CharacterGuid == Alice).IsLocalPlayer.Should().BeFalse();
            roster.Should().OnlyContain(x => !x.IsInParty); return Facts(input, roster);
        }
        Resolve(image, Prune)!.Killer.EquipmentItemIndexes.Should().Equal(1); Compare(image, Prune);
    }

    [Test]
    public void EmptyGuidLeaveWithoutLocalEntity_UsesWpfDefaultLocalKeyAndResetsParty()
    {
        var f = new Fixture(); Joined(f, Bob); Left(f, Guid.Empty); f.Join(interact: false);
        Change(f); f.Result(); var image = f.Snapshot();
        DashboardCombatPruningEvidence Prune(TrackingDashboardCombatEntityEvent input, IReadOnlyList<DashboardCombatPruneParticipant> roster)
        { roster.Single().IsInParty.Should().BeFalse(); return Facts(input, roster); }
        Resolve(image, Prune).Should().NotBeNull(); Compare(image, Prune);
    }

    [TestCase("other", false)] [TestCase("local", false)] [TestCase("disband", false)] [TestCase("missing", true)]
    public void PartyLeaveAndDisband_RespectLocalResetAndNonlocalMembership(string action, bool retained)
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); Group(f, (Alice, "Alice"), (Bob, "Bob"));
        if (action == "other") Left(f, Bob); else if (action == "local") Left(f, Alice);
        else if (action == "disband") f.Event(EventCodes.PartyDisbanded, []); else f.Event(EventCodes.PartyPlayerLeft, []);
        f.At = Start.AddMinutes(3); Change(f); f.Result(localVictim: true, killerId: 0); var image = f.Snapshot();
        DashboardCombatPruningEvidence Prune(TrackingDashboardCombatEntityEvent input, IReadOnlyList<DashboardCombatPruneParticipant> roster)
        {
            roster.Single(x => x.CharacterGuid == Bob).IsInParty.Should().Be(retained);
            roster.Single(x => x.CharacterGuid == Alice).IsInParty.Should().BeTrue(); return Facts(input, roster);
        }
        Resolve(image, Prune)!.Killer.EquipmentItemIndexes.Should().Equal(retained ? [2] : []); Compare(image, Prune);
    }

    [TestCase(-1, true)] [TestCase(0, true)] [TestCase(1, false)]
    public void Pruning_StrictTwoMinuteTickBoundaryAndEveryNonlocalIdInvalidation(long boundaryOffset, bool retained)
    {
        var f = new Fixture(); f.Join(); f.Equipment(100, 1); f.New(ids: [2]); f.Result();
        f.At = Start.AddMinutes(2).AddTicks(boundaryOffset); Change(f); f.Result(); f.Result(localVictim: true, killerId: 0);
        var image = f.Snapshot(); var proof = Provider(image, (input, roster) => Facts(input, roster));
        var results = image.SessionEvents.Where(x => x.DashboardCombat is not null).ToArray();
        proof.Resolve(results[0], 18)!.Victim.EquipmentItemIndexes.Should().Equal(2);
        proof.Resolve(results[1], 18)!.Victim.EquipmentItemIndexes.Should().BeEmpty();
        proof.Resolve(results[2], 19)!.Killer.EquipmentItemIndexes.Should().Equal(retained ? [2] : []);
        proof.Resolve(results[2], 19)!.Victim.EquipmentItemIndexes.Should().Equal(1); Compare(image, (input, roster) => Facts(input, roster));
    }

    [TestCase(-1, false)] [TestCase(0, false)] [TestCase(1, true)] [TestCase(long.MaxValue, true)]
    public void Pruning_DamagePredicateIsSignedLongAndDoesNotPreventIdInvalidation(long damage, bool retained)
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.At = Start.AddMinutes(3); Change(f); f.Result(); f.Result(localVictim: true, killerId: 0);
        var image = f.Snapshot(); var proof = Provider(image, (input, roster) => Facts(input, roster, damage));
        Resolve(image, (input, roster) => Facts(input, roster, damage))!.Killer.EquipmentItemIndexes.Should().Equal(retained ? [2] : []);
        var kill = image.SessionEvents.First(x => x.DashboardCombat is not null); proof.Resolve(kill, 18)!.Victim.EquipmentItemIndexes.Should().BeEmpty();
        Compare(image, (input, roster) => Facts(input, roster, damage));
    }

    [Test]
    public void PrunedGuidRememberedEquipment_SurvivesRemovalAndPartySynthesisAndRediscovery()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.At = Start.AddMinutes(3); Change(f); f.New(ids: []); f.Result();
        var image = f.Snapshot(); Resolve(image, (input, roster) => Facts(input, roster))!.Victim.EquipmentItemIndexes.Should().Equal(2);
        Compare(image, (input, roster) => Facts(input, roster));
        f.At = Start.AddMinutes(6); Change(f); Joined(f, Bob); f.Result(localVictim: true, killerId: 0); image = f.Snapshot();
        Resolve(image, (input, roster) => Facts(input, roster))!.Killer.EquipmentItemIndexes.Should().Equal(2); Compare(image, (input, roster) => Facts(input, roster));
    }

    [Test]
    public void PostPruneUnknownId_StagesEquipmentUntilRediscoveryAndPendingResultKeepsEarlierSnapshot()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Candidate(); f.At = Start.AddSeconds(1); Change(f); f.Equipment(200, 3);
        f.New(ids: [1]); f.Result(); f.Result(); var image = f.Snapshot(); var proof = Provider(image, (input, roster) => Facts(input, roster));
        var results = image.SessionEvents.Where(x => x.DashboardCombat?.EventCode == (int)EventCodes.Died).ToArray();
        proof.Resolve(results[0], 18)!.Victim.EquipmentItemIndexes.Should().Equal(2);
        proof.Resolve(results[1], 18)!.Victim.EquipmentItemIndexes.Should().Equal(3); Compare(image, (input, roster) => Facts(input, roster));
    }

    [Test]
    public void PruneFacts_ShortCircuitClockForLocalPartyOrPositiveDamageAndNeverInferAgeFromReceipt()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); Joined(f, Bob); f.At = Start.AddMinutes(3); Change(f); f.Result(localVictim: true, killerId: 0);
        var image = f.Snapshot(); Resolve(image, (input, roster) => new(Start, input.CaptureSequence,
            roster.Select(x => new DashboardCombatPruneFact(x.CharacterGuid, DateTime.MaxValue.Ticks, 0, null)).ToArray()))!.Killer.EquipmentItemIndexes.Should().Equal(2);
        f = new Fixture(); f.Join(); f.New(ids: [2]); f.At = Start.AddMinutes(3); Change(f); f.Result(localVictim: true, killerId: 0); image = f.Snapshot();
        Resolve(image, (input, roster) => Facts(input, roster, updated: Start.AddMinutes(3).UtcTicks))!.Killer.EquipmentItemIndexes.Should().Equal(2);
        Compare(image, (input, roster) => Facts(input, roster, updated: Start.AddMinutes(3).UtcTicks));
    }

    [Test]
    public void SeparatePredicateClockReads_CanStraddleBoundaryWithoutUsingOneSnapshotClock()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.New(id: 201, guid: Carol, name: "Carol", ids: [3]); Change(f);
        f.Result(localVictim: true, killerId: 0); f.Result(localVictim: true, killerId: 0, killerName: "Carol"); var image = f.Snapshot();
        var proof = Provider(image, (input, roster) => new(Start, input.CaptureSequence, roster.Select(x => new DashboardCombatPruneFact(x.CharacterGuid,
            Start.UtcTicks, 0, Start.AddMinutes(2).UtcTicks + (x.CharacterGuid == Carol ? 1 : 0))).ToArray()));
        var results = image.SessionEvents.Where(x => x.DashboardCombat is not null).ToArray();
        proof.Resolve(results[0], 19)!.Killer.EquipmentItemIndexes.Should().Equal(2); proof.Resolve(results[1], 19)!.Killer.EquipmentItemIndexes.Should().BeEmpty();
    }

    [TestCase("missing")] [TestCase("extra")] [TestCase("duplicate")] [TestCase("capture")]
    [TestCase("clock")] [TestCase("negative-ticks")] [TestCase("overflow")] [TestCase("null")] [TestCase("restart")]
    public void MissingOrMalformedPruneFacts_PreserveEarlierProofAndGateSubsequentResults(string shape)
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); f.Result(); Change(f); f.Result(); var image = f.Snapshot();
        DashboardCombatPruningEvidence? Prune(TrackingDashboardCombatEntityEvent input, IReadOnlyList<DashboardCombatPruneParticipant> roster)
        {
            var facts = Facts(input, roster);
            return shape switch
            {
                "missing" => facts with { Entities = facts.Entities.Skip(1).ToArray() },
                "extra" => facts with { Entities = facts.Entities.Append(new(Guid.NewGuid(), Start.UtcTicks, 0, Start.UtcTicks)).ToArray() },
                "duplicate" => facts with { Entities = [facts.Entities[0], facts.Entities[0]] },
                "capture" => facts with { CaptureSequence = facts.CaptureSequence - 1 },
                "restart" => facts with { CaptureStartedAt = Start.AddSeconds(-1) },
                "clock" => facts with { Entities = facts.Entities.Select(x => x with { PredicateUtcTicks = null }).ToArray() },
                "negative-ticks" => facts with { Entities = facts.Entities.Select(x => x with { LastUpdateTicks = -1 }).ToArray() },
                "overflow" => facts with { Entities = facts.Entities.Select(x => x with { LastUpdateTicks = DateTime.MaxValue.Ticks }).ToArray() }, _ => null
            };
        }
        var proof = Provider(image, Prune); var results = image.SessionEvents.Where(x => x.DashboardCombat is not null).ToArray();
        proof.Resolve(results[0], 18).Should().NotBeNull(); proof.Resolve(results[1], 18).Should().BeNull();
    }

    [Test]
    public void PruneCallbackRoster_IsImmutableAndExceptionsRemainRetryableBeforeHostPublication()
    {
        var f = new Fixture(); f.Join(); f.New(ids: [2]); Change(f); f.Result(); var image = f.Snapshot();
        Action failure = () => Provider(image, (_, _) => throw new InvalidOperationException("source phase")); failure.Should().Throw<InvalidOperationException>();
        var proof = Provider(image, (input, roster) =>
        {
            Action mutate = () => ((IList<DashboardCombatPruneParticipant>)roster).Clear(); mutate.Should().Throw<NotSupportedException>(); return Facts(input, roster);
        });
        proof.Resolve(Last(image), 18).Should().NotBeNull();
    }

    [Test]
    public void ActualTimestampSetters_RefreshEquipmentInteractAndListReplacementButNotPartyDamageOrListMutation()
    {
        var windows = new DashboardCombatEntityReference(); var f = new Fixture(); f.Join(); f.New(ids: [2]);
        foreach (var input in f.Snapshot().DashboardCombatEntityEvents) windows.Apply(input);
        var entity = windows.GetEntity(Bob).Value; var original = entity.LastUpdate;
        entity.Name = "Changed"; entity.ObjectId = 201; entity.IsInParty = true; entity.Damage = 100; entity.Heal = 100; entity.TakenDamage = 100;
        entity.CombatTimes.Add(new(Start.UtcDateTime)); entity.LastUpdate.Should().Be(original);
        // A completed AddEntity recreates the actual timestamp-bearing model; receipt clock is neutral.
        f.At = Start.AddSeconds(1); f.New(ids: [3]); windows.Apply(f.Snapshot().DashboardCombatEntityEvents.Last());
        entity = windows.GetEntity(Bob).Value; entity.LastUpdate.Should().Be(Start.AddSeconds(1).UtcTicks);
        entity.SeedLastUpdate(original); entity.CharacterEquipment = new(); entity.LastUpdate.Should().Be(Start.AddSeconds(1).UtcTicks);
        entity.SeedLastUpdate(original); entity.InteractGuid = Guid.Empty; entity.LastUpdate.Should().Be(Start.AddSeconds(1).UtcTicks);
        entity.SeedLastUpdate(original); entity.CombatTimes = []; entity.LastUpdate.Should().Be(Start.AddSeconds(1).UtcTicks);
    }

    [Test]
    public void PartyMemberBudgetAndOldUnsupportedMessages_RemainUnavailableWithoutGuessing()
    {
        var f = new Fixture(); f.Join(); var members = Enumerable.Range(0, 8192).Select(i => new Guid(i + 1, 0, 0, new byte[8])).ToArray();
        f.Event(EventCodes.PartyJoined, new() { [8] = members.SelectMany(x => x.ToByteArray()).ToArray(), [9] = members.Select(_ => "Member").ToArray() });
        f.Snapshot().DashboardCombatEntityEvents.Last().PartyMembers.Should().HaveCount(8192);
        Group(f, (Bob, "Bob")); f.Result(); var image = f.Snapshot(); Resolve(image).Should().BeNull();
        f = new Fixture(); f.Join(); Group(f, (Bob, "Bob")); f.Result(); image = f.Snapshot();
        var old = image with { DashboardCombatEntityEvents = image.DashboardCombatEntityEvents.Select(x => x.Kind == TrackingDashboardCombatEntityEventKind.UnsupportedMutation
            ? x with { SourceEventCode = null, PartyMembers = null } : x).ToArray() }; Resolve(old).Should().BeNull();
    }

    [Test]
    public void OversizedOrMalformedPartyEvidence_RemainsUnavailable()
    {
        var f = new Fixture(); f.Join(); Group(f, (Bob, "Bob")); f.Result(); var image = f.Snapshot();
        foreach (var invalid in new[] { image.DashboardCombatEntityEvents[1] with { PartyMembers = null },
            image.DashboardCombatEntityEvents[1] with { PartyMembers = [new(Bob, "Bob"), new(Bob, "Again")] },
            image.DashboardCombatEntityEvents[1] with { SourceOperationCode = (int)OperationCodes.ChangeCluster } })
            Resolve(image with { DashboardCombatEntityEvents = [image.DashboardCombatEntityEvents[0], invalid] }).Should().BeNull();
        var guids = new byte[16 * 8193]; f = new Fixture(); f.Join();
        f.Event(EventCodes.PartyJoined, new() { [8] = guids, [9] = new[] { "Bob" } }); f.Result();
        f.Snapshot().DashboardCombatEntityEvents.Last().HasIncompleteEvidence.Should().BeTrue(); Resolve(f.Snapshot()).Should().BeNull();
    }

    [Test]
    public async Task EncodedPartyAndPruning_IpcHostAppendSaveRepeatRestartUseFrozenCurrentState()
    {
        var f = new Fixture(encoded: true); Change(f); f.Join(); f.New(ids: [2]); Group(f, (Alice, "Alice"), (Bob, "Bob"));
        f.At = Start.AddMinutes(3); Change(f); f.Result(); f.New(id: 201, ids: []); f.Result(victimId: 201);
        Left(f, Bob); f.At = Start.AddMinutes(6); Change(f); f.Result(localVictim: true, killerId: 0);
        var image = CaptureIpcProtocol.Deserialize(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, f.Snapshot()))).Update!.Snapshot!;
        var proof = Provider(image, (input, roster) => Facts(input, roster)); Compare(image, (input, roster) => Facts(input, roster));
        JsonSerializer.Deserialize<TrackingPacketSnapshot>(JsonSerializer.Serialize(image))!.DashboardCombatEntityEvents.Should().BeEquivalentTo(image.DashboardCombatEntityEvents);
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        DashboardSessionHost Host() => new(new DashboardSessionRecordStore(directory.Path, AlbionServerLocation.Europe), _ => new(0, 0, 4),
            combat: new((_, _) => new("1001", 7, null), proof.Resolve));
        var host = Host(); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(image, Start.AddMinutes(7).UtcDateTime);
        await host.ApplyAsync(image, Start.AddMinutes(7).UtcDateTime); await host.SaveAsync();
        var rows = host.Current.Files.SelectMany(x => x.Entries).ToArray(); rows.Should().HaveCount(3);
        rows[0].CombatVictim!.EquipmentItemIndexes.Should().BeEmpty(); rows[1].CombatVictim!.EquipmentItemIndexes.Should().Equal(2);
        rows[2].CombatKiller!.EquipmentItemIndexes.Should().BeEmpty(); host.Current.HasIncompleteContext.Should().BeFalse();
        var restarted = Host(); await restarted.LoadAsync(Start.AddMinutes(7).UtcDateTime); await restarted.ApplyAsync(image, Start.AddMinutes(7).UtcDateTime);
        restarted.Current.Files.SelectMany(x => x.Entries).Should().BeEquivalentTo(rows);
        var node = JsonNode.Parse(CaptureIpcProtocol.SerializeUpdate(1, new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, image)))!;
        foreach (var input in node["Update"]!["Snapshot"]!["DashboardCombatEntityEvents"]!.AsArray())
        { input!.AsObject().Remove("SourceEventCode"); input.AsObject().Remove("SourceOperationCode"); input.AsObject().Remove("PartyMembers"); }
        var old = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!;
        Provider(old, (input, roster) => Facts(input, roster)).Resolve(Last(old), 19).Should().BeNull();
    }
}
