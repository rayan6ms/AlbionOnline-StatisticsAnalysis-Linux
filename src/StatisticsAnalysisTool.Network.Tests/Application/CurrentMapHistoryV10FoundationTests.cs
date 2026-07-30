using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.MapHistory;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using WpfCluster = StatisticsAnalysisTool.Cluster;
using WpfEnums = StatisticsAnalysisTool.Enumerations;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentMapHistoryV10FoundationTests
{
    [Test]
    public void EnumsAndClusterInfoDto_InteroperateWithWpfContracts()
    {
        ((int)CurrentClusterMode.Unknown).Should().Be((int)WpfEnums.ClusterMode.Unknown);
        ((int)CurrentClusterMode.SafeArea).Should().Be((int)WpfEnums.ClusterMode.SafeArea);
        ((int)CurrentClusterMode.Yellow).Should().Be((int)WpfEnums.ClusterMode.Yellow);
        ((int)CurrentClusterMode.Red).Should().Be((int)WpfEnums.ClusterMode.Red);
        ((int)CurrentClusterMode.Black).Should().Be((int)WpfEnums.ClusterMode.Black);
        ((int)CurrentClusterMode.AvalonTunnel).Should().Be((int)WpfEnums.ClusterMode.AvalonTunnel);
        ((int)CurrentClusterMode.Island).Should().Be((int)WpfEnums.ClusterMode.Island);
        ((int)CurrentClusterMode.Mists).Should().Be((int)WpfEnums.ClusterMode.Mists);

        ((int)CurrentAvalonTunnelType.TunnelBlackLow).Should().Be((int)WpfEnums.AvalonTunnelType.TunnelBlackLow);
        ((int)CurrentAvalonTunnelType.TunnelRoyal).Should().Be((int)WpfEnums.AvalonTunnelType.TunnelRoyal);
        ((int)CurrentAvalonTunnelType.TunnelHideout).Should().Be((int)WpfEnums.AvalonTunnelType.TunnelHideout);

        var entered = new DateTime(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);
        var mapGuid = Guid.NewGuid();
        var wpfDto = new WpfCluster.ClusterInfoDto
        {
            Entered = entered,
            MapType = WpfCluster.MapType.RandomDungeon,
            Guid = mapGuid,
            Index = "4201",
            InstanceName = "DungeonInst",
            WorldMapDataType = "RANDOM_DUNGEON",
            DungeonInformation = [1, 2, 4],
            MistsDungeonTier = WpfEnums.Tier.T7,
            RandomDungeonTier = WpfEnums.Tier.T8,
            RandomDungeonLevel = 3,
            MainClusterIndex = "4000",
            MapHistoryNote = "Boss chest"
        };

        var portable = JsonSerializer.Deserialize<CurrentClusterInfoDto>(
            JsonSerializer.Serialize(wpfDto));
        portable.Should().NotBeNull();
        portable!.Entered.Should().Be(entered);
        portable.MapType.Should().Be(CurrentDungeonMapType.RandomDungeon);
        portable.Guid.Should().Be(mapGuid);
        portable.RandomDungeonTier.Should().Be(CurrentDungeonTier.T8);
        portable.RandomDungeonLevel.Should().Be(3);
        portable.MainClusterIndex.Should().Be("4000");
        portable.MapHistoryNote.Should().Be("Boss chest");

        var roundTrippedWpf = JsonSerializer.Deserialize<WpfCluster.ClusterInfoDto>(
            JsonSerializer.Serialize(portable));
        roundTrippedWpf.Should().NotBeNull();
        roundTrippedWpf!.RandomDungeonTier.Should().Be(WpfEnums.Tier.T8);
        roundTrippedWpf.MapHistoryNote.Should().Be("Boss chest");
    }

    [Test]
    public void ClusterRules_ResolveTier_ClusterMode_AvalonTunnel_AndHistoryStrings()
    {
        CurrentClusterRules.ResolveTierFromFile("WORLD_T7_BLACK.xml").Should().Be(CurrentDungeonTier.T7);
        CurrentClusterRules.ResolveTierFromFile("WORLD_UNKNOWN.xml").Should().Be(CurrentDungeonTier.Unknown);

        CurrentClusterRules.ResolveClusterMode("TUNNEL_BLACK_HIGH").Should().Be(CurrentClusterMode.AvalonTunnel);
        CurrentClusterRules.ResolveAvalonTunnelType("TUNNEL_BLACK_HIGH")
            .Should().Be(CurrentAvalonTunnelType.TunnelBlackHigh);
        CurrentClusterRules.ResolveClusterMode("PLAYERCITY_CAERLEON").Should().Be(CurrentClusterMode.SafeArea);
        CurrentClusterRules.ResolveClusterMode("OPENPVP_BLACK_5").Should().Be(CurrentClusterMode.Black);
        CurrentClusterRules.ResolveClusterMode("MISTS_SOLO").Should().Be(CurrentClusterMode.Mists);

        CurrentClusterRules.ResolveMistsRarity([0, 4]).Should().Be(CurrentDungeonMistsRarity.Legendary);
        CurrentClusterRules.ResolveMistsRarity([0, 3]).Should().Be(CurrentDungeonMistsRarity.Epic);
        CurrentClusterRules.ResolveMistsRarity(null).Should().Be(CurrentDungeonMistsRarity.Unknown);
    }

    [Test]
    public void MapHistoryService_TracksTransitions_UpdatesRandomDungeon_AndFormatsChronologicalClipboard()
    {
        var service = new CurrentMapHistoryService();
        var t0 = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var dungeonGuid = Guid.NewGuid();
        var dragonGuid = Guid.NewGuid();

        CurrentWorldClusterMetadata? ResolveWorld(string idx) => idx switch
        {
            "4000" => new("Astolat", "Astolat", "OPENPVP_BLACK_4", "WORLD_T8_BLACK.xml"),
            "5000" => new("Quietus-Olm", "Quietus-Olm", "TUNNEL_BLACK_MEDIUM", "WORLD_T6_ROAD.xml"),
            _ => null
        };

        // 1. Open world black zone -> Avalon road: snapshot location before change preserves "Astolat"
        service.ChangeClusterInformation(
            CurrentDungeonMapType.Unknown, null, "4000", string.Empty, string.Empty, null, "4000",
            ResolveWorld, observedUtc: t0);
        var first = service.SetJoinClusterInformation(
            "4000", "4000", null, CurrentDungeonMapType.Unknown, isTrackingAllowed: true,
            ResolveWorld, observedUtc: t0);
        first.Tier.Should().Be(CurrentDungeonTier.T8);
        first.TierRomanString.Should().Be("VIII");
        first.ClusterMode.Should().Be(CurrentClusterMode.Black);
        first.MapHistoryClipboardName.Should().Be("Astolat");

        service.ChangeClusterInformation(
            CurrentDungeonMapType.Unknown, null, "5000", string.Empty, string.Empty, null, "5000",
            ResolveWorld, observedUtc: t0.AddMinutes(2));
        var road = service.SetJoinClusterInformation(
            "5000", "5000", null, CurrentDungeonMapType.Unknown, isTrackingAllowed: true,
            ResolveWorld, observedUtc: t0.AddMinutes(2));
        service.SnapshotLocationBeforeClusterChange.Should().Be("Astolat");
        road.ClusterMode.Should().Be(CurrentClusterMode.AvalonTunnel);
        road.AvalonTunnelType.Should().Be(CurrentAvalonTunnelType.TunnelBlackMedium);
        road.ClusterHistoryString3.Should().Be("TunnelBlackMedium");

        // 2. Random dungeon entered from Astolat
        service.ChangeClusterInformation(
            CurrentDungeonMapType.RandomDungeon, dungeonGuid, "DUNGEON_1", string.Empty, string.Empty, null, "4000",
            ResolveWorld, observedUtc: t0.AddMinutes(5));
        service.SetJoinClusterInformation(
            "DUNGEON_1", "4000", dungeonGuid, CurrentDungeonMapType.RandomDungeon, isTrackingAllowed: true,
            ResolveWorld, observedUtc: t0.AddMinutes(5));

        service.UpdateCurrentRandomDungeonInformation(CurrentDungeonTier.T8, 3).Should().BeTrue();
        service.CurrentCluster.HasRandomDungeonLevelIcon.Should().BeTrue();
        service.CurrentCluster.MapHistoryClipboardName.Should().Be("Astolat (T8.3 Dungeon)");

        // 3. Dragon Area (Ancient Lands) entered from Astolat
        service.ChangeClusterInformation(
            CurrentDungeonMapType.DragonArea, dragonGuid, "DRAGON_1", string.Empty, string.Empty, null, "4000",
            ResolveWorld, observedUtc: t0.AddMinutes(15));
        var third = service.SetJoinClusterInformation(
            "DRAGON_1", "4000", dragonGuid, CurrentDungeonMapType.DragonArea, isTrackingAllowed: true,
            ResolveWorld, observedUtc: t0.AddMinutes(15));
        third.MapHistoryClipboardName.Should().Be("Astolat (Ancient Lands)");

        // Entries are newest-first: [0]=DragonArea, [1]=RandomDungeon, [2]=AvalonRoad, [3]=Astolat
        service.Entries.Should().HaveCount(4);
        service.SetNote(1, "  Purple chest  ").Should().BeTrue();
        service.ToggleSelection(0).Should().BeTrue(); // newest (t0 + 15m)
        service.ToggleSelection(1).Should().BeTrue(); // middle (t0 + 5m)
        service.ToggleSelection(3).Should().BeTrue(); // oldest (t0)

        // Clipboard joins selected entries in chronological Entered ASC order with " -> "
        service.FormatSelectedForClipboard()
            .Should().Be("Astolat -> Astolat (T8.3 Dungeon) [Purple chest] -> Astolat (Ancient Lands)");
    }

    [Test]
    public async Task MapHistoryStoreAndHost_TrimOverLimitOnLoad_PersistAtomically_AndIntegrateWithGlobalSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-maphistory-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            var filePath = Path.Combine(root, CurrentMapHistoryStore.DefaultFileName);
            var store = new CurrentMapHistoryStore(filePath);
            var baseTime = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

            // Seed 1,005 entries on disk -> LoadAsync trims to 1,000 and persists trimmed file
            var seedDtos = Enumerable.Range(0, 1005)
                .Select(i => new CurrentClusterInfoDto
                {
                    Entered = baseTime.AddSeconds(-i),
                    Index = $"MAP_{i}",
                    MainClusterIndex = $"MAP_{i}",
                    MapType = CurrentDungeonMapType.Unknown
                })
                .ToList();
            (await store.SaveAsync(seedDtos)).Should().BeTrue();

            var host = new CurrentMapHistorySessionHost(store);
            var loaded = await host.LoadAsync();
            loaded.Should().HaveCount(CurrentMapHistoryService.MaxEnteredCluster);
            (await store.LoadAsync()).Should().HaveCount(CurrentMapHistoryService.MaxEnteredCluster);

            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(filePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            // ClearAsync empties both memory and disk
            (await host.ClearAsync()).Should().BeTrue();
            (await host.GetEntriesAsync()).Should().BeEmpty();
            (await store.LoadAsync()).Should().BeEmpty();

            await host.SetJoinClusterInformationAsync(
                "4000", "4000", null, CurrentDungeonMapType.Unknown, isTrackingAllowed: true,
                observedUtc: baseTime.AddMinutes(10));

            var participant = SessionGlobalSaveParticipants.MapHistory(host);
            await participant.Save(baseTime.AddMinutes(10), CancellationToken.None);
            await participant.Quiesce(CancellationToken.None);

            // Post-quiesce mutations are rejected
            (await host.SetJoinClusterInformationAsync(
                "9999", "9999", null, CurrentDungeonMapType.Unknown, isTrackingAllowed: true,
                observedUtc: baseTime.AddMinutes(11))).Should().BeNull();

            await participant.Stop(baseTime.AddMinutes(12), CancellationToken.None);

            var reloadedHost = new CurrentMapHistorySessionHost(new CurrentMapHistoryStore(filePath));
            var finalEntries = await reloadedHost.LoadAsync();
            finalEntries.Should().ContainSingle(x => x.Index == "4000");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
