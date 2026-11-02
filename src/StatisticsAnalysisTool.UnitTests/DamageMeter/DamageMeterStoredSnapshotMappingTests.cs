using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.DamageMeter;
using StatisticsAnalysisTool.Enumerations;

namespace StatisticsAnalysisTool.Tests.DamageMeter;

[TestFixture]
public class DamageMeterStoredSnapshotMappingTests
{
    [Test]
    public void Mapping_RoundTripsCurrentWindowsSnapshotSchema()
    {
        var snapshot = new DamageMeterSnapshot
        {
            Timestamp = new DateTime(
                2026,
                7,
                30,
                12,
                0,
                0,
                DateTimeKind.Utc),
            Location = "Fixture Zone",
            IsAutoSave = true,
            DamageMeter =
            [
                new DamageMeterSnapshotFragment
                {
                    Name = "Player",
                    CauserGuid = Guid.Parse(
                        "11111111-1111-1111-1111-111111111111"),
                    CombatTime = TimeSpan.FromSeconds(10),
                    Damage = 1500,
                    Dps = 150,
                    DamageInPercent = 100,
                    DamagePercentage = 100,
                    Heal = 300,
                    Hps = 30,
                    HealInPercent = 100,
                    HealPercentage = 100,
                    OverhealedPercentageOfTotalHealing = 25,
                    TakenDamage = 75,
                    TakenDamageInPercent = 100,
                    TakenDamagePercentage = 100,
                    CauserMainHandItemUniqueName =
                        "T5_MAIN_FIRESTAFF",
                    ShopSubCategory = "magic",
                    Spells =
                    [
                        new SpellsSnapshotFragment
                        {
                            SpellIndex = 321,
                            ItemIndex = 1234,
                            UniqueName = "FIRE_BOLT",
                            DamageHealValue = 1500,
                            DamageHealShortString = "1.5K",
                            Target = "enemy",
                            Category = "damage",
                            Ticks = 3,
                            DamageInPercent = 100,
                            DamagePercentage = 100,
                            HealthChangeType =
                                HealthChangeType.Damage
                        }
                    ]
                }
            ],
            DamageStats = new DamageStatsSnapshot
            {
                TopSingleHits =
                [
                    new DamageStatsEntry
                    {
                        Rank = 1,
                        PlayerName = "Player",
                        Value = 1500
                    }
                ]
            },
            YourStats = new DamageMeterYourStatsSnapshot
            {
                HasData = true,
                TotalDamage = "1.5K",
                TotalDps = "150",
                FightCount = "1"
            }
        };

        var stored =
            DamageMeterStoredSnapshotMapping.ToStored(snapshot);
        var roundTrip =
            DamageMeterStoredSnapshotMapping.ToWindows(stored);

        roundTrip.Timestamp.Should().Be(snapshot.Timestamp);
        roundTrip.Location.Should().Be(snapshot.Location);
        roundTrip.IsAutoSave.Should().BeTrue();
        roundTrip.DamageMeter.Should().BeEquivalentTo(
            snapshot.DamageMeter,
            options => options.Excluding(x =>
                x.SpellsContainerVisibility));
        roundTrip.DamageStats.Should().BeEquivalentTo(
            snapshot.DamageStats);
        roundTrip.YourStats.Should().BeEquivalentTo(
            snapshot.YourStats);
    }
}
