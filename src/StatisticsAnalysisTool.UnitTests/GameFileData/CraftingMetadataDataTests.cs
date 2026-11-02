using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.GameFileData;
using StatisticsAnalysisTool.GameFileData.Models;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.ItemsJsonModel;

namespace StatisticsAnalysisTool.UnitTests.GameFileData;

[TestFixture]
public sealed class CraftingMetadataDataTests
{
    private List<WorldJsonObject>? _previousWorldData;

    [SetUp]
    public void SetUp()
    {
        _previousWorldData = WorldData.MapData;
        WorldData.MapData =
        [
            new WorldJsonObject
            {
                Index = "3003",
                UniqueName = "Bridgewatch",
                Type = "PLAYERCITY_SAFEAREA",
                File = "CITY"
            },
            new WorldJsonObject
            {
                Index = "OUT-1",
                UniqueName = "Outlands",
                Type = "OPENPVP_BLACK",
                File = "T5_FR_OUT_Q2"
            }
        ];
    }

    [TearDown]
    public void TearDown()
    {
        WorldData.MapData = _previousWorldData;
    }

    [Test]
    public void CraftingLocationData_DelegatesWindowsLocationRules()
    {
        using var scope = CraftingLocationData.UseLocationsForTests(
        [
            new CraftingModifierLocationObject
            {
                ClusterId = "3003",
                CraftingBonus = new CraftingModifierBonusObject
                {
                    Value = "0.18"
                },
                CraftingModifier =
                [
                    new CraftingModifierObject
                    {
                        Name = "bow",
                        Value = "0.15"
                    }
                ]
            },
            new CraftingModifierLocationObject
            {
                Continent = "OUTLANDS",
                Biome = "FOREST",
                ClusterQuality = "Q2",
                CraftingModifier =
                [
                    new CraftingModifierObject
                    {
                        Name = "bow",
                        Value = "0.06"
                    }
                ]
            }
        ]);
        var item = new Item
        {
            UniqueName = "T4_MAIN_BOW",
            FullItemInformation = new Weapon
            {
                CraftingCategory = "bow"
            }
        };

        var locations = CraftingLocationData.GetCraftingLocations(item);

        locations.Select(location => location.ClusterId).Should().Equal(
            "3003",
            "OUT-1");
        locations[0].TotalProductionBonusPercent.Should().Be(33m);
        locations[1].MatchingModifierPercent.Should().Be(6m);
        CraftingLocationData.GetExpectedReturnRatePercent(15m, true)
            .Should().Be(42.53m);
    }

    [Test]
    public void HideoutData_DelegatesPowerLevelParsingAndFiltering()
    {
        using var scope = HideoutData.UsePowerLevelsForTests(
        [
            new HideoutPowerLevelObject
            {
                Level = "2",
                GeneralistCraftingBonus = "0.06",
                SpecialistCraftingBonus = "0.0375"
            },
            new HideoutPowerLevelObject
            {
                Level = "10",
                GeneralistCraftingBonus = "0.50",
                SpecialistCraftingBonus = "0.50"
            }
        ]);

        var options = HideoutData.GetHideoutBonusOptions();

        options.Should().HaveCount(2);
        options[1].Level.Should().Be(2);
        options[1].GeneralistBonusPercent.Should().Be(6m);
        options[1].SpecialistBonusPercent.Should().Be(3.75m);
        options[1].GetBonusPercent(true).Should().Be(9.75m);
    }
}
