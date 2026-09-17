using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Network.Tracking;
using WindowsValueType = StatisticsAnalysisTool.Enumerations.ValueType;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSessionRecordCodecTests
{
    private static readonly JsonSerializerOptions WindowsOptions = new()
    { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    [Test]
    public void Codec_RoundTripsEveryWindowsFieldAndEnumUsingTheActualWpfModels()
    {
        var id = Guid.NewGuid();
        var start = new DateTime(2026, 10, 6, 12, 0, 0, DateTimeKind.Utc);
        var source = new StatisticSessionFile
        {
            Session = new() { Id = id, StartedAtUtc = start, EndedAtUtc = start.AddHours(1),
                CharacterName = " Alice ", ServerLocation = ServerLocation.Europe },
            Entries = Enum.GetValues<WindowsValueType>().Select((kind, index) => new StatisticEntry
            {
                SessionId = id, OccurredAtUtc = start.AddSeconds(index), ValueType = kind,
                Value = index == 0 ? double.NaN : index + 0.25,
                MapType = MapType.StaticDungeon, DungeonMode = DungeonMode.DragonArea,
                ClusterMode = ClusterMode.Mists, CityFaction = CityFaction.Bridgewatch,
                ItemIndex = 123, ItemQuantity = 2, LootAreaIndex = "loot",
                LootAreaClusterType = ClusterType.Black, LootAreaEnteredAtUtc = start,
                TreasureRarity = TreasureRarity.Legendary, ItemQuality = ItemQuality.Masterpiece,
                CombatAreaIndex = "combat", CombatAreaClusterType = ClusterType.Red,
                CombatOpponentName = "Bob", CombatLootValue = double.PositiveInfinity,
                CombatKiller = new() { Name = "Alice", EquipmentItemIndexes = [1, 3, 2], EstimatedEquipmentValue = 450.5 },
                CombatVictim = new() { Name = "Bob", EquipmentItemIndexes = [], EstimatedEquipmentValue = 1 },
                MobUniqueName = "MOB_TEST"
            }).ToList()
        };
        var encoded = JsonSerializer.Serialize(source, WindowsOptions);
        var portable = DashboardSessionRecordCodec.Deserialize(encoded);
        var roundTrip = JsonSerializer.Deserialize<StatisticSessionFile>(DashboardSessionRecordCodec.Serialize(portable), WindowsOptions)!;
        roundTrip.Should().BeEquivalentTo(source, options => options.WithStrictOrdering());
        portable.Entries.Select(x => x.ValueType).Should().Equal(Enumerable.Range(0, 23));
        using var original = JsonDocument.Parse(encoded);
        using var result = JsonDocument.Parse(DashboardSessionRecordCodec.Serialize(portable));
        result.RootElement.EnumerateObject().Select(x => x.Name).Should()
            .BeEquivalentTo(original.RootElement.EnumerateObject().Select(x => x.Name));
        result.RootElement.GetProperty("Entries")[0].EnumerateObject().Select(x => x.Name).Should()
            .BeEquivalentTo(original.RootElement.GetProperty("Entries")[0].EnumerateObject().Select(x => x.Name));
    }

    [TestCase(TrackingSessionValueKind.Fame, WindowsValueType.Fame)]
    [TestCase(TrackingSessionValueKind.ReSpec, WindowsValueType.ReSpec)]
    [TestCase(TrackingSessionValueKind.Silver, WindowsValueType.Silver)]
    [TestCase(TrackingSessionValueKind.FactionFame, WindowsValueType.FactionStanding)]
    [TestCase(TrackingSessionValueKind.FactionPoints, WindowsValueType.FactionPoints)]
    [TestCase(TrackingSessionValueKind.Might, WindowsValueType.Might)]
    [TestCase(TrackingSessionValueKind.Favor, WindowsValueType.Favor)]
    [TestCase(TrackingSessionValueKind.PaidSilverForReSpec, WindowsValueType.PaidSilverForReSpec)]
    public void ValueCodes_MatchTheActualWindowsEnums(TrackingSessionValueKind kind, WindowsValueType windows)
        => DashboardSessionRecordCodec.ValueTypeFor(kind).Should().Be((int) windows);

    [Test]
    public void Codec_PreservesFutureFieldsAndNullDefaultsAndOrdersEntriesStably()
    {
        var id = Guid.NewGuid();
        var json = $$$"""
            {"Session":{"Id":"{{{id}}}","StartedAtUtc":"2026-10-06T12:00:00Z","ServerLocation":3,"CharacterName":null,"FutureSession":7},
             "Entries":[{"SessionId":"{{{id}}}","OccurredAtUtc":"2026-10-06T12:02:00Z","ValueType":999,"Value":2,"FutureEntry":{"key":1},
                         "CombatKiller":{"Name":null,"EquipmentItemIndexes":null,"FuturePlayer":true}},
                        {"SessionId":"{{{id}}}","OccurredAtUtc":"2026-10-06T12:01:00Z","Value":1},
                        {"SessionId":"{{{id}}}","OccurredAtUtc":"2026-10-06T12:02:00Z","Value":3}],"FutureFile":"kept"}
            """;
        var file = DashboardSessionRecordCodec.Clone(DashboardSessionRecordCodec.Deserialize(json));
        file.Entries.Select(x => x.Value).Should().Equal(1, 2, 3);
        file.Entries[1].ValueType.Should().Be(999);
        file.Entries[1].ItemQuality.Should().Be(-1);
        file.Session.CharacterName.Should().BeNull();
        file.Entries[1].CombatKiller!.EquipmentItemIndexes.Should().BeNull();
        file.AdditionalProperties!["FutureFile"].GetString().Should().Be("kept");
        file.Session.AdditionalProperties!["FutureSession"].GetInt32().Should().Be(7);
        file.Entries[1].AdditionalProperties!["FutureEntry"].GetProperty("key").GetInt32().Should().Be(1);
        file.Entries[1].CombatKiller!.AdditionalProperties!["FuturePlayer"].GetBoolean().Should().BeTrue();
    }

    [TestCase("null")]
    [TestCase("{}")]
    [TestCase("{\"Session\":null}")]
    [TestCase("{not json")]
    public void Codec_RejectsMalformedHeaders(string json)
        => ((Action) (() => DashboardSessionRecordCodec.Deserialize(json))).Should().Throw<JsonException>();

    [Test]
    public void Codec_RejectsEntryOwnershipAndUnknownServerAndMatchesFilename()
    {
        var file = DashboardStorageFixtures.File();
        DashboardSessionRecordCodec.GetFileName(file.Session.Id, file.Session.StartedAtUtc).Should()
            .Be($"statistics-{file.Session.Id:N}-20261006-120000.json");
        DashboardSessionRecordCodec.IsValid(file with { Entries = [new() { SessionId = Guid.NewGuid() }] }).Should().BeFalse();
        DashboardSessionRecordCodec.IsValid(file with { Entries = null! }).Should().BeFalse();
        DashboardSessionRecordCodec.IsValid(file with { Session = file.Session with { ServerLocation = AlbionServerLocation.Unknown } }).Should().BeFalse();
    }
}
