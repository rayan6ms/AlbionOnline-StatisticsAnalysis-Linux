using System.Diagnostics;
using FluentAssertions;
using NUnit.Framework;
using StatisticAnalysisTool.Extractor;
using StatisticAnalysisTool.Extractor.Enums;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
[Explicit("Requires a local Albion Online installation on the host.")]
public sealed class LocalAlbionGameDataVerificationTests
{
    [Test]
    public async Task RealInstalledAlbionClient_ExtractsAndHydratesAllEightV10Catalogs()
    {
        var gameFolder = FindInstalledAlbionFolder();
        if (gameFolder is null)
        {
            Assert.Ignore("No local Albion Online installation found on this host.");
            return;
        }

        TestContext.Progress.WriteLine($"Using local Albion Online folder: {gameFolder}");

        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"sat-real-albion-extract-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var indexedItemsPath = Path.Combine(tempRoot, "indexedItems.json");
            var worldPath = Path.Combine(tempRoot, "world-modified.json");
            var mobPath = Path.Combine(tempRoot, "mobs-modified.json");
            var spellPath = Path.Combine(tempRoot, "spells.xml");
            var mistsPath = Path.Combine(tempRoot, "mists-modified.json");
            var craftingModPath = Path.Combine(tempRoot, "craftingmodifiers-modified.json");
            var hideoutPath = Path.Combine(tempRoot, "hideouts-modified.json");
            var itemsMetaPath = Path.Combine(tempRoot, "items-metadata.json");

            var sw = Stopwatch.StartNew();

            var itemService = new LinuxItemCatalogService();
            var itemResult = await itemService.PrepareAsync(
                catalogOverride: null,
                gameFolderOverride: gameFolder,
                defaultCatalogOverride: indexedItemsPath);
            TestContext.Progress.WriteLine(
                $"[ItemCatalog] {itemResult.State} count={itemResult.Catalog.Count:N0} ({sw.ElapsedMilliseconds} ms): {itemResult.Message}");
            itemResult.State.Should().Be(LinuxItemCatalogState.Refreshed);
            itemResult.Catalog.Count.Should().BeGreaterThan(5_000);
            itemResult.Catalog.Entries.Should().Contain(x => x.UniqueName == "T4_MAIN_SWORD");
            itemResult.Catalog.Entries.Should().Contain(x => x.UniqueName == "T4_WOOD");

            sw.Restart();
            var worldService = new LinuxWorldCatalogService();
            var worldResult = await worldService.PrepareAsync(
                catalogOverride: null,
                gameFolder: gameFolder,
                defaultCatalogPath: worldPath);
            TestContext.Progress.WriteLine(
                $"[WorldCatalog] {worldResult.State} count={worldResult.Catalog.Count:N0} ({sw.ElapsedMilliseconds} ms): {worldResult.Message}");
            worldResult.State.Should().Be(LinuxWorldCatalogState.Refreshed);
            worldResult.Catalog.Count.Should().BeGreaterThan(200);

            sw.Restart();
            var combatService = new LinuxCombatMetadataService();
            var combatResult = await combatService.PrepareAsync(
                mobCatalogOverride: null,
                spellCatalogOverride: null,
                gameFolder: gameFolder,
                defaultMobCatalogPath: mobPath,
                defaultSpellCatalogPath: spellPath);
            TestContext.Progress.WriteLine(
                $"[CombatMetadata] {combatResult.State} mobs={combatResult.MobCatalog.Count:N0} "
                + $"dashboardMobs={combatResult.DashboardMobCatalog?.Entries.Count ?? 0:N0} "
                + $"hasDashboardMeta={combatResult.DashboardMobCatalog?.HasDashboardMetadata} "
                + $"spells={combatResult.SpellCatalog.Count:N0} ({sw.ElapsedMilliseconds} ms): {combatResult.Message}");
            combatResult.State.Should().Be(LinuxCombatMetadataState.Refreshed);
            combatResult.MobCatalog.Count.Should().BeGreaterThan(500);
            combatResult.SpellCatalog.Count.Should().BeGreaterThan(500);
            combatResult.DashboardMobCatalog.Should().NotBeNull();
            combatResult.DashboardMobCatalog!.Entries.Count.Should().BeGreaterThan(500);
            combatResult.DashboardMobCatalog.HasDashboardMetadata.Should().BeTrue();

            sw.Restart();
            var mistsService = new LinuxMistsCatalogService();
            var mistsResult = await mistsService.PrepareAsync(
                catalogOverride: null,
                gameFolder: gameFolder,
                defaultCatalogPath: mistsPath);
            TestContext.Progress.WriteLine(
                $"[MistsCatalog] {mistsResult.State} count={mistsResult.Catalog.Count:N0} ({sw.ElapsedMilliseconds} ms): {mistsResult.Message}");
            mistsResult.State.Should().Be(LinuxMistsCatalogState.Refreshed);
            mistsResult.Catalog.Count.Should().BeGreaterThan(5);

            sw.Restart();
            var craftingModService = new LinuxCraftingMetadataService();
            var craftingModResult = await craftingModService.PrepareAsync(
                craftingModifiersOverride: null,
                hideoutOverride: null,
                gameFolder: gameFolder,
                defaultCraftingModifiersPath: craftingModPath,
                defaultHideoutPath: hideoutPath);
            TestContext.Progress.WriteLine(
                $"[CraftingMetadata] {craftingModResult.State} mods={craftingModResult.CraftingModifiers.Count:N0} "
                + $"hideouts={craftingModResult.HideoutPowerLevels.Count:N0} ({sw.ElapsedMilliseconds} ms): {craftingModResult.Message}");
            craftingModResult.State.Should().Be(LinuxCraftingMetadataState.Refreshed);
            craftingModResult.CraftingModifiers.Count.Should().BeGreaterThan(0);

            sw.Restart();
            var itemsMetaService = new LinuxItemsMetadataService();
            var itemsMetaResult = await itemsMetaService.PrepareAsync(
                catalogOverride: null,
                gameFolder: gameFolder,
                defaultCatalogPath: itemsMetaPath);
            TestContext.Progress.WriteLine(
                $"[ItemsMetadata] {itemsMetaResult.State} crafting={itemsMetaResult.Catalog.CraftingMetadata.Count:N0} "
                + $"details={itemsMetaResult.Catalog.ItemDetailsMetadata.Count:N0} ({sw.ElapsedMilliseconds} ms): {itemsMetaResult.Message}");
            itemsMetaResult.State.Should().Be(LinuxItemsMetadataState.Refreshed);
            itemsMetaResult.Catalog.CraftingMetadata.Count.Should().BeGreaterThan(5_000);
            itemsMetaResult.Catalog.ItemDetailsMetadata.Count.Should().BeGreaterThan(2_000);

            // Verify real recipe resolution on an iconic enchanted weapon.
            var recipeResolver = new CurrentCraftingRecipeResolver();
            itemsMetaResult.Catalog.CraftingMetadata.TryGetValue("T4_MAIN_SWORD@1", out var swordCrafting)
                .Should().BeTrue();
            swordCrafting.Should().NotBeNull();
            recipeResolver.IsCraftable(swordCrafting).Should().BeTrue();
            swordCrafting!.CraftingRequirements.Should().NotBeEmpty();
            swordCrafting.ItemValue.Should().BeGreaterThan(0);

            var swordDetails = itemsMetaResult.Catalog.ItemDetailsMetadata
                .FirstOrDefault(x => string.Equals(x.UniqueName, "T4_MAIN_SWORD", StringComparison.OrdinalIgnoreCase));
            swordDetails.Should().NotBeNull();
            swordDetails!.ItemPower.Should().NotBeNullOrWhiteSpace();
            swordDetails.CraftSpells.Should().NotBeNullOrEmpty();

            // Verify warm cached reload for both new v10.0.6 caches.
            sw.Restart();
            var combatCached = await combatService.PrepareAsync(
                mobCatalogOverride: null,
                spellCatalogOverride: null,
                gameFolder: gameFolder,
                defaultMobCatalogPath: mobPath,
                defaultSpellCatalogPath: spellPath);
            combatCached.State.Should().Be(LinuxCombatMetadataState.Current);
            combatCached.DashboardMobCatalog.Should().NotBeNull();
            combatCached.DashboardMobCatalog!.Entries.Count.Should().Be(combatResult.DashboardMobCatalog.Entries.Count);

            var itemsMetaCached = await itemsMetaService.PrepareAsync(
                catalogOverride: null,
                gameFolder: gameFolder,
                defaultCatalogPath: itemsMetaPath);
            itemsMetaCached.State.Should().Be(LinuxItemsMetadataState.Current);
            itemsMetaCached.Catalog.CraftingMetadata.Count.Should().Be(itemsMetaResult.Catalog.CraftingMetadata.Count);
            itemsMetaCached.Catalog.ItemDetailsMetadata.Count.Should().Be(itemsMetaResult.Catalog.ItemDetailsMetadata.Count);
            TestContext.Progress.WriteLine($"[WarmCacheReload] succeeded in {sw.ElapsedMilliseconds} ms.");
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static string? FindInstalledAlbionFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Environment.GetEnvironmentVariable("ALBION_GAME_FOLDER") ?? string.Empty,
            Path.Combine(home, ".local/share/Steam/steamapps/common/Albion Online"),
            Path.Combine(home, ".steam/steam/steamapps/common/Albion Online"),
            Path.Combine(home, "albiononline")
        ];

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate)
                && Directory.Exists(candidate)
                && Extractor.IsValidMainGameFolder(candidate, ServerType.Live))
            {
                return candidate;
            }
        }

        return null;
    }
}
