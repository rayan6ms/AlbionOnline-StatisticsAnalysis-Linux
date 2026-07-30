using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DamageMeterSnapshotStoreTests
{
    [Test]
    public void Create_OmitsTakenOnlyPlayersAndRejectsTakenOnlySession()
    {
        var timestamp =
            new DateTimeOffset(2026, 7, 30, 15, 0, 0, TimeSpan.Zero);
        var takenOnly = new DamageMeterPlayerSnapshot(
            Guid.NewGuid(),
            "Tank",
            0,
            0,
            0,
            500,
            timestamp,
            TimeSpan.Zero,
            [],
            []);
        var damage = takenOnly with
        {
            CharacterGuid = Guid.NewGuid(),
            Name = "Damage",
            Damage = 10
        };
        var factory = new DamageMeterSnapshotFactory();

        factory.Create(
                new DamageMeterSessionSnapshot(
                    [takenOnly],
                    1,
                    1,
                    null,
                    [],
                    false),
                timestamp,
                "",
                false)
            .Should().BeNull();
        var snapshot = factory.Create(
            new DamageMeterSessionSnapshot(
                [damage, takenOnly],
                1,
                1,
                null,
                [],
                false),
            timestamp,
            "",
            false);

        snapshot!.DamageMeter.Should().ContainSingle()
            .Which.Name.Should().Be("Damage");
    }

    [Test]
    public void Create_UsesWindowsCompatibleSnapshotFields()
    {
        var playerGuid = Guid.NewGuid();
        var timestamp =
            new DateTimeOffset(2026, 7, 30, 15, 0, 10, TimeSpan.Zero);
        var equipment = new TrackingCombatEquipment(
            1234, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var player = new DamageMeterPlayerSnapshot(
            playerGuid,
            "Player",
            1500,
            300,
            100,
            75,
            timestamp.AddSeconds(-10),
            TimeSpan.FromSeconds(10),
            [],
            [
                new DamageMeterSpellSnapshot(
                    1,
                    DamageMeterContributionType.Damage,
                    1500,
                    3)
                {
                    ItemIndex = 1234
                }
            ])
        {
            Equipment = equipment
        };
        var session = new DamageMeterSessionSnapshot(
            [player],
            1,
            1,
            new TrackingZoneIdentity("T5_FOREST", "1001"),
            [],
            false)
        {
            TopStatistics = new DamageMeterTopStatisticsSnapshot(
                [new DamageMeterTopStatisticsEntry(1, "Player", 1500)],
                [],
                [],
                [],
                [],
                [],
                [],
                []),
            YourStats = DamageMeterYourStatsSnapshot.Empty
        };
        var spells = new SpellCatalog(
        [
            new SpellCatalogEntry(0, "DUMMY", "", "", "", ""),
            new SpellCatalogEntry(
                1,
                "FIRE_BOLT",
                "enemy",
                "damage",
                "",
                "")
        ]);
        var items = new ItemCatalog(
        [
            new ItemCatalogEntry(
                1234,
                "T5_MAIN_FIRESTAFF",
                new Dictionary<string, string>(),
                5,
                0,
                "",
                "",
                "")
            {
                ShopSubCategory1 = "magic"
            }
        ]);
        var factory = new DamageMeterSnapshotFactory(
            new DamageMeterMetadataResolver(
                spellCatalog: spells,
                itemCatalog: items));

        var snapshot = factory.Create(
            session,
            timestamp,
            "Forest",
            isAutoSave: true);

        snapshot.Should().NotBeNull();
        snapshot!.Timestamp.Kind.Should().Be(DateTimeKind.Utc);
        snapshot.Location.Should().Be("Forest");
        snapshot.IsAutoSave.Should().BeTrue();
        var storedPlayer = snapshot.DamageMeter.Single();
        storedPlayer.DamageInPercent.Should().Be(100);
        storedPlayer.DamagePercentage.Should().Be(100);
        storedPlayer.TakenDamage.Should().Be(75);
        storedPlayer.TakenDamageInPercent.Should().Be(100);
        storedPlayer.TakenDamagePercentage.Should().Be(100);
        storedPlayer.CauserMainHandItemUniqueName.Should()
            .Be("T5_MAIN_FIRESTAFF");
        storedPlayer.ShopSubCategory.Should().Be("magic");
        storedPlayer.Spells.Single().Should().BeEquivalentTo(
            new DamageMeterStoredSpell
            {
                SpellIndex = 1,
                ItemIndex = 1234,
                UniqueName = "FIRE_BOLT",
                DamageHealValue = 1500,
                DamageHealShortString = "1.5K",
                Target = "enemy",
                Category = "damage",
                Ticks = 3,
                DamageInPercent = 100,
                DamagePercentage = 100,
                HealthChangeType = 0
            });
    }

    [Test]
    public async Task SaveAndLoad_RoundTripsWindowsSchemaAtomically()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"damage-meter-snapshots-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "DamageMeterSnapshots.json");
        try
        {
            var expected = new DamageMeterStoredSnapshot
            {
                Timestamp = new DateTime(
                    2026, 7, 30, 15, 0, 0, DateTimeKind.Utc),
                Location = "Forest",
                IsAutoSave = true,
                DamageMeter =
                [
                    new DamageMeterStoredPlayer
                    {
                        Name = "Player",
                        CauserGuid = Guid.NewGuid(),
                        Damage = 42,
                        DamageShortString = "42",
                        Spells =
                        [
                            new DamageMeterStoredSpell
                            {
                                SpellIndex = 7,
                                DamageHealValue = 42,
                                HealthChangeType = 0
                            }
                        ]
                    }
                ]
            };
            var store = new DamageMeterSnapshotStore(path);

            await store.SaveAsync([expected]);
            var loaded = await store.LoadAsync();

            loaded.Should().BeEquivalentTo([expected]);
            File.Exists(path + ".tmp").Should().BeFalse();
            using var document = JsonDocument.Parse(
                await File.ReadAllTextAsync(path));
            var root = document.RootElement[0];
            root.TryGetProperty("DamageMeter", out _).Should().BeTrue();
            root.TryGetProperty("DamageStats", out _).Should().BeTrue();
            root.TryGetProperty("YourStats", out _).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Test]
    public async Task Load_ReadsMinimalWindowsSnapshotAndRejectsCorruptJson()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"damage-meter-windows-fixture-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "DamageMeterSnapshots.json");
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(
                path,
                """
                [{
                  "Timestamp":"2026-07-30T15:00:00Z",
                  "Location":"Forest",
                  "IsAutoSave":false,
                  "DamageMeter":[{
                    "Name":"Player",
                    "CauserGuid":"11111111-1111-1111-1111-111111111111",
                    "CombatTime":"00:00:10",
                    "Damage":10,
                    "DamageShortString":"10",
                    "Dps":1,
                    "DpsString":"1",
                    "DamageInPercent":100,
                    "DamagePercentage":100,
                    "Heal":0,
                    "HealShortString":"0",
                    "HpsString":"0",
                    "Hps":0,
                    "HealInPercent":0,
                    "HealPercentage":0,
                    "OverhealedPercentageOfTotalHealing":0,
                    "Spells":[],
                    "CauserMainHandItemUniqueName":"",
                    "ShopSubCategory":""
                  }],
                  "DamageStats":{},
                  "YourStats":{}
                }]
                """);
            var store = new DamageMeterSnapshotStore(path);

            var loaded = await store.LoadAsync();

            loaded.Should().ContainSingle();
            loaded[0].DamageMeter.Single().Damage.Should().Be(10);

            await File.WriteAllTextAsync(path, "{broken");
            (await store.LoadAsync()).Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
