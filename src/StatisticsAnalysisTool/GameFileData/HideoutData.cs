using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Crafting;
using StatisticsAnalysisTool.GameFileData.Models;
using StatisticsAnalysisTool.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.GameFileData;

public static class HideoutData
{
    public const string SourceFileName = "hideouts.json";
    public const string ModifiedFileName = "hideouts-modified.json";

    public static List<HideoutPowerLevelObject> PowerLevels { get; private set; } = [];
    private static HideoutPowerLevelCatalog _catalog =
        HideoutPowerLevelCatalog.Empty;

    public static async Task<bool> LoadDataAsync()
    {
        var data = await GameData.LoadDataAsync<HideoutPowerLevelObject, HideoutsRootObject>(
            SourceFileName,
            ModifiedFileName,
            new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip
            }
        ).ConfigureAwait(false);

        PowerLevels = data;
        _catalog = CreateCatalog(data);
        return data.Count >= 0;
    }

    public static CraftingHideoutBonusOption[] GetHideoutBonusOptions()
    {
        var options = new List<CraftingHideoutBonusOption>
        {
            new()
            {
                Name = LocalizationController.Translation("NONE"),
                Level = 0
            }
        }
        ;

        options.AddRange(_catalog.CraftingPowerLevels
            .Select(powerLevel => new CraftingHideoutBonusOption
            {
                Name = LocalizationController.Translation("LEVEL")
                       + " " + powerLevel.ParsedLevel,
                Level = powerLevel.ParsedLevel,
                GeneralistBonusPercent =
                    powerLevel.GeneralistBonusPercent,
                SpecialistBonusPercent =
                    powerLevel.SpecialistBonusPercent
            }));

        return options.ToArray();
    }

    internal static IDisposable UsePowerLevelsForTests(List<HideoutPowerLevelObject> powerLevels)
    {
        var previousPowerLevels = PowerLevels;
        var previousCatalog = _catalog;
        PowerLevels = powerLevels ?? [];
        _catalog = CreateCatalog(PowerLevels);
        return new HideoutDataScope(
            previousPowerLevels,
            previousCatalog);
    }

    private static HideoutPowerLevelCatalog CreateCatalog(
        IEnumerable<HideoutPowerLevelObject> levels)
    {
        return new HideoutPowerLevelCatalog(levels.Select(level =>
            new HideoutPowerLevel(
                level.Level ?? string.Empty,
                level.GeneralistCraftingBonus ?? string.Empty,
                level.SpecialistCraftingBonus ?? string.Empty)));
    }

    private sealed class HideoutDataScope(
        List<HideoutPowerLevelObject> previousPowerLevels,
        HideoutPowerLevelCatalog previousCatalog) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            PowerLevels = previousPowerLevels;
            _catalog = previousCatalog;
            _isDisposed = true;
        }
    }
}
