using Avalonia.Media;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LinuxV10PersistenceAndWatcherTests
{
    [Test]
    public async Task DungeonPanelViewModel_PersistsAndReloadsV10Runs_ViaCurrentDungeonSessionLifecycle()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-v10-dungeons-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var nowUtc = new DateTime(2026, 11, 26, 21, 0, 0, DateTimeKind.Utc);
            var v10StorePath = Path.Combine(tempDir, "Dungeons-v10.json");
            var legacyStorePath = Path.Combine(tempDir, "DungeonRuns.json");
            var dungeonGuid = Guid.NewGuid();

            DungeonPanelViewModel CreatePanel()
            {
                var adapter = new DungeonFeatureAdapter(
                    new DungeonHistoryStore(legacyStorePath),
                    new DungeonPresentationSettings(false, 125),
                    new DateTimeOffset(nowUtc));
                return new DungeonPanelViewModel(
                    adapter,
                    LoadTranslations(),
                    fixtureMode: null,
                    fixtureNow: new DateTimeOffset(nowUtc));
            }

            var panel = CreatePanel();
            var initialLoad = await panel.InitializeV10StoreAsync(v10StorePath, nowUtc);
            initialLoad.Should().NotBeNull();
            initialLoad!.Status.Should().Be(CurrentDungeonLoadStatus.Missing);
            panel.HasV10Lifecycle.Should().BeTrue();

            // Enter a solo random dungeon, then leave back to overworld so the run completes and persists.
            await panel.V10Lifecycle!.EnterClusterAsync(
                new CurrentDungeonClusterTransition(
                    MapType: CurrentDungeonMapType.RandomDungeon,
                    MapGuid: dungeonGuid,
                    SourceClusterIndex: "4001",
                    ClusterSourceClusterIndex: "4001",
                    SourceExitPosition: null,
                    ClusterIndex: "@RANDOMDUNGEON_SOLO_T6",
                    ClusterFile: "RANDOMDUNGEON_SOLO_T6",
                    ClusterUniqueName: "SOLO_UNDEAD_T6",
                    ClusterUniqueClusterName: "SOLO_UNDEAD_T6",
                    WorldMapDataType: "RANDOM_DUNGEON_SOLO",
                    ClusterMistsRarity: CurrentDungeonMistsRarity.Unknown,
                    ClusterTier: CurrentDungeonTier.T6,
                    MistsDungeonTier: CurrentDungeonTier.Unknown,
                    PartySize: 1,
                    IsTrackingAllowedByMainCharacter: true,
                    UtcNow: nowUtc));

            await panel.V10Lifecycle!.EnterClusterAsync(
                new CurrentDungeonClusterTransition(
                    MapType: CurrentDungeonMapType.Unknown,
                    MapGuid: null,
                    SourceClusterIndex: "4001",
                    ClusterSourceClusterIndex: "4001",
                    SourceExitPosition: null,
                    ClusterIndex: "4001",
                    ClusterFile: string.Empty,
                    ClusterUniqueName: "Mardale",
                    ClusterUniqueClusterName: "Mardale",
                    WorldMapDataType: "OPENWORLD_RED",
                    ClusterMistsRarity: CurrentDungeonMistsRarity.Unknown,
                    ClusterTier: CurrentDungeonTier.T6,
                    MistsDungeonTier: CurrentDungeonTier.Unknown,
                    PartySize: 1,
                    IsTrackingAllowedByMainCharacter: true,
                    UtcNow: nowUtc.AddMinutes(4)));

            var stopped = await panel.StopV10StoreAsync();
            stopped.Should().BeTrue();
            File.Exists(v10StorePath).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(v10StorePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            // Reload in a brand-new panel and verify the completed v10 run is restored
            var reloaded = CreatePanel();
            var loadResult = await reloaded.InitializeV10StoreAsync(v10StorePath, nowUtc.AddMinutes(5));
            loadResult.Should().NotBeNull();
            loadResult!.Status.Should().Be(CurrentDungeonLoadStatus.Loaded);
            loadResult.Runs.Should().ContainSingle();
            reloaded.V10TrackedRunsCount.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task DamageMeterPanelViewModel_PersistsAndReloadsDirectorySnapshots_WithPerContentMobData()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-v10-dm-{Guid.NewGuid():N}");
        var snapshotsDir = Path.Combine(tempDir, "DamageMeterSnapshots");
        Directory.CreateDirectory(tempDir);
        try
        {
            var nowUtc = new DateTime(2026, 11, 26, 21, 15, 0, DateTimeKind.Utc);

            DamageMeterPanelViewModel CreatePanel()
            {
                var feature = new DamageMeterFeatureAdapter(
                    new CompletedCommandClient(),
                    Path.Combine(tempDir, "DamageMeterSnapshots.json"),
                    new TrackingDamageMeterPolicy(true, false, false, false, false));
                return new DamageMeterPanelViewModel(
                    feature,
                    LoadTranslations(),
                    new DamageMeterPresentationSettings(false, 125),
                    _ => "sword",
                    (_, _) => Task.FromResult<IImage?>(null),
                    _ => null,
                    CancellationToken.None,
                    (_, _) => { },
                    zoneResolver: _ => new CurrentDamageMeterZoneContext(
                        "SOLO_UNDEAD_T6",
                        "Undead Dungeon",
                        DashboardContentType.SoloDungeon,
                        6),
                    mobMetadataResolver: (mobIndex, hp, tier) => new CurrentCombatMobMetadata(
                        mobIndex,
                        "T6_MOB_MORGANA_BOSS",
                        "Boss",
                        hp,
                        tier,
                        IsProvisional: false));
            }

            var panel = CreatePanel();
            panel.ApplyFixture("populated").Should().BeTrue();
            var initialIndex = await panel.InitializeV10SnapshotHostAsync(snapshotsDir);
            initialIndex.Should().BeEmpty();
            panel.HasV10SnapshotHost.Should().BeTrue();

            var stored = new DamageMeterStoredSnapshot
            {
                Timestamp = nowUtc,
                Location = "Undead Dungeon",
                IsAutoSave = false,
                DamageMeter =
                [
                    new DamageMeterStoredPlayer
                    {
                        Name = "PlayerOne",
                        CauserGuid = Guid.NewGuid(),
                        Damage = 18_420,
                        Dps = 250,
                        CombatTime = TimeSpan.FromSeconds(74)
                    }
                ]
            };

            var savedId = await panel.PersistV10SnapshotAsync(stored);
            savedId.Should().NotBeNull();
            File.Exists(Path.Combine(snapshotsDir, CurrentDamageMeterSnapshotStorage.IndexFileName))
                .Should().BeTrue();
            panel.V10SnapshotIndex.Should().ContainSingle(x => x.Id == savedId!.Value);

            // Reload into a fresh panel and verify index + lazy DTO hydration with MobDamageMeter & ContentSnapshots
            var reloaded = CreatePanel();
            var reloadedIndex = await reloaded.InitializeV10SnapshotHostAsync(snapshotsDir);
            reloadedIndex.Should().ContainSingle(x => x.Id == savedId!.Value);
            reloadedIndex[0].Location.Should().Be("Undead Dungeon");

            var storage = new CurrentDamageMeterSnapshotStorage(snapshotsDir);
            var dto = await storage.LoadSnapshotAsync(savedId!.Value);
            dto.Should().NotBeNull();
            dto!.DamageMeter.Should().ContainSingle(x => x.Name == "PlayerOne");
            dto.MobDamageMeter.Should().HaveCount(2);
            dto.ContentSnapshots.Should().ContainKey(DashboardContentType.SoloDungeon);
            dto.ContentSnapshots.Should().ContainKey(DashboardContentType.OpenWorld);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void LinuxGameProcessWatcherService_DetectsNativeLinuxClients_AndFiresTransitionsPerSettings()
    {
        // Process matching rules: native Linux Steam & Standalone clients match; launcher, Windows .exe, and others do not.
        LinuxGameProcessWatcherService.IsAlbionProcessMatch("Albion-Online", null).Should().BeTrue();
        LinuxGameProcessWatcherService.IsAlbionProcessMatch(
            "Albion-Online",
            "/home/user/.local/share/Steam/steamapps/common/Albion Online/game_x64/Albion-Online\0-popupwindow").Should().BeTrue();
        LinuxGameProcessWatcherService.IsAlbionProcessMatch(
            "AlbionOnline",
            "/home/user/albiononline/game_x64/Albion-Online.bin\0").Should().BeTrue();
        LinuxGameProcessWatcherService.IsAlbionProcessMatch(
            "wine64-preloader",
            "/home/user/.steam/steam/steamapps/common/Albion Online/game_x64/Albion-Online.exe\0").Should().BeFalse();
        LinuxGameProcessWatcherService.IsAlbionProcessMatch("AlbionLauncher", "/opt/albion/AlbionLauncher").Should().BeFalse();
        LinuxGameProcessWatcherService.IsAlbionProcessMatch("firefox", "/usr/bin/firefox").Should().BeFalse();

        // Transition behavior driven dynamically by Settings options
        var gameRunning = false;
        var options = new LinuxGameProcessWatcherOptions(
            OpenWithGame: true,
            HideWithGame: true,
            StartTrackingWithGame: true,
            StopTrackingWithGame: true);
        var shows = 0;
        var hides = 0;
        var starts = 0;
        var stops = 0;

        using var watcher = new LinuxGameProcessWatcherService(
            () => options,
            isGameRunningProbe: () => gameRunning,
            pollInterval: TimeSpan.FromSeconds(30));
        watcher.ShowWindowRequested += (_, _) => shows++;
        watcher.HideWindowRequested += (_, _) => hides++;
        watcher.StartTrackingRequested += (_, _) => starts++;
        watcher.StopTrackingRequested += (_, _) => stops++;

        // Initial tick: game not running -> no events
        watcher.EvaluateTick();
        shows.Should().Be(0);
        hides.Should().Be(0);
        starts.Should().Be(0);
        stops.Should().Be(0);

        // Transition false -> true: fires Show + Start once
        gameRunning = true;
        watcher.EvaluateTick();
        watcher.EvaluateTick(); // Steady-state running must not re-fire
        shows.Should().Be(1);
        starts.Should().Be(1);
        hides.Should().Be(0);
        stops.Should().Be(0);

        // Transition true -> false: fires Hide + Stop once
        gameRunning = false;
        watcher.EvaluateTick();
        watcher.EvaluateTick(); // Steady-state stopped must not re-fire
        hides.Should().Be(1);
        stops.Should().Be(1);

        // Disabling options suppresses future transitions immediately
        options = new LinuxGameProcessWatcherOptions(false, false, false, false);
        gameRunning = true;
        watcher.EvaluateTick();
        shows.Should().Be(1);
        starts.Should().Be(1);
    }

    private static DashboardTranslations LoadTranslations()
    {
        var localizationPath = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..", "..", "..", "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(localizationPath);
        return DashboardTranslations.Load(stream, "en-US");
    }

    private sealed class CompletedCommandClient : ICaptureSessionCommandClient
    {
        public Task<CaptureSessionCommandResult> SendAsync(
            CaptureSessionCommandKind kind,
            CancellationToken cancellationToken = default) =>
            SendAsync(new CaptureSessionCommand(Guid.NewGuid(), kind), cancellationToken);

        public Task<CaptureSessionCommandResult> SendAsync(
            CaptureSessionCommand command,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Completed,
                "ok"));
    }
}
