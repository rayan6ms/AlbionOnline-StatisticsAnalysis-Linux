using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class DamageMeterV10HeadlessTests
{
    [AvaloniaTest]
    public void DamageMeterControl_RendersV10Layout_MobMode_ContentFilter_TopStats_AndSettingsTab()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);
            panel.ApplyFixture("populated").Should().BeTrue();

            var control = new DamageMeterControl
            {
                DataContext = panel
            };
            var window = new Window
            {
                Width = 1280,
                Height = 820,
                Content = control
            };
            window.Show();
            control.Measure(new Size(1280, 820));
            control.Arrange(new Rect(0, 0, 1280, 820));

            // 1. Live -> Meter defaults to Player mode with 7 sort options including Mob
            panel.SortOptions.Select(x => x.Value).Should().Contain(DamageMeterDisplaySort.Mob);
            panel.ContentFilterOptions.Count.Should().BeGreaterThan(10);
            panel.IsPlayerMode.Should().BeTrue();
            panel.IsMobMode.Should().BeFalse();
            panel.Rows.Should().HaveCount(3);
            panel.MobRows.Should().HaveCount(2);

            // 2. Switch Display to Mob and filter by Content type
            panel.SelectedSort = panel.SortOptions.Single(x => x.Value == DamageMeterDisplaySort.Mob);
            panel.IsMobMode.Should().BeTrue();
            panel.IsPlayerMode.Should().BeFalse();
            panel.MobRows.Select(x => x.ContentType)
                .Should().Contain([DashboardContentType.OpenWorld, DashboardContentType.SoloDungeon]);

            panel.SelectedContentFilter = panel.ContentFilterOptions
                .Single(x => x.ContentType == DashboardContentType.SoloDungeon);
            panel.MobRows.Should().ContainSingle();
            panel.MobRows[0].ContentType.Should().Be(DashboardContentType.SoloDungeon);
            panel.MobRows[0].Players.Should().HaveCount(3);
            panel.MobRows[0].IsExpanded.Should().BeFalse();
            panel.MobRows[0].ToggleExpandedCommand.Execute(null);
            panel.MobRows[0].IsExpanded.Should().BeTrue();

            // 3. Switch to Live -> Top Stats and verify v10 highlights, rankings, damage types, and top spells
            panel.SelectedLiveTabIndex = 1;
            control.Measure(new Size(1280, 820));
            control.Arrange(new Rect(0, 0, 1280, 820));

            panel.HighlightBiggestHit.PlayerName.Should().Be("PlayerOne");
            panel.HighlightBiggestHit.ValueText.Should().Be("9.82K");
            panel.HighlightTopHealer.PlayerName.Should().Be("Healer");
            panel.HighlightTopDamageTaken.PlayerName.Should().Be("Tank");
            panel.TrackedFightCountText.Should().Be("3");
            panel.TrackedFightDurationText.Should().Be("1:14");
            panel.TopTotalDamage.Should().HaveCount(3);
            panel.TopEffectiveHealing.Should().HaveCount(3);
            panel.TopMobKillContribution.Should().HaveCount(2);
            panel.DamageTypeTotals.Select(x => x.DamageType)
                .Should().Equal(CurrentDamageType.Physical, CurrentDamageType.Magic, CurrentDamageType.True);
            panel.DamageTypeTotals[0].Value.Should().Be(17_820);
            panel.TopDamageSpellsLeftColumn.Should().HaveCount(5);
            panel.TopDamageSpellsLeftColumn[0].SpellName.Should().Be("Mighty Blow");

            // 4. Switch to Live -> Settings (new 4th inner tab)
            panel.ApplyInitialView("settings");
            panel.SelectedRootTabIndex.Should().Be(0);
            panel.SelectedLiveTabIndex.Should().Be(3);
            control.Measure(new Size(1280, 820));
            control.Arrange(new Rect(0, 0, 1280, 820));

            // 5. Switch to Snapshots -> Mob mode + Content filter
            panel.SelectedRootTabIndex = 1;
            panel.SelectedSnapshotSort = panel.SortOptions.Single(x => x.Value == DamageMeterDisplaySort.Mob);
            panel.IsSnapshotMobMode.Should().BeTrue();
            panel.SnapshotMobRows.Should().HaveCount(2);
            panel.SelectedSnapshotContentFilter = panel.ContentFilterOptions
                .Single(x => x.ContentType == DashboardContentType.OpenWorld);
            panel.SnapshotMobRows.Should().ContainSingle();
            panel.SnapshotMobRows[0].MapName.Should().Be("Mardale");

            window.Close();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void LiveCaptureReplay_PopulatesV10MobRows_DamageByType_AndTopDamageSpells()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);
            var start = new DateTimeOffset(2026, 11, 26, 19, 0, 0, TimeSpan.Zero);
            var playerGuid = Guid.Parse("12345678-1234-1234-1234-1234567890ab");
            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.Europe);

            accumulator.Add(
                new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
                {
                    [0] = 10L,
                    [1] = playerGuid.ToByteArray(),
                    [2] = "PlayerOne",
                    [8] = "4001",
                    [54] = playerGuid.ToByteArray()
                }),
                start,
                start);

            accumulator.Add(
                new EventPacket((short)EventCodes.CharacterEquipmentChanged, new Dictionary<byte, object>
                {
                    [0] = 10L,
                    [2] = new[] { 9101, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
                }),
                start.AddSeconds(1),
                start.AddSeconds(1));

            accumulator.Add(
                new EventPacket((short)EventCodes.NewMob, new Dictionary<byte, object>
                {
                    [0] = 5001L,
                    [1] = 200,
                    [13] = 9500f,
                    [14] = 9500f
                }),
                start.AddSeconds(1),
                start.AddSeconds(1));

            accumulator.Add(
                new EventPacket((short)EventCodes.HealthUpdate, new Dictionary<byte, object>
                {
                    [0] = 5001L,
                    [2] = -4200f,
                    [3] = 5300f,
                    [4] = (byte)1, // Physical
                    [5] = (byte)1,
                    [6] = 10L,
                    [7] = (short)101
                }),
                start.AddSeconds(2),
                start.AddSeconds(2));

            accumulator.Add(
                new EventPacket((short)EventCodes.HealthUpdate, new Dictionary<byte, object>
                {
                    [0] = 5001L,
                    [2] = -5300f,
                    [3] = 0f,
                    [4] = (byte)2, // Magic
                    [5] = (byte)1,
                    [6] = 10L,
                    [7] = (short)202
                }),
                start.AddSeconds(4),
                start.AddSeconds(4));

            accumulator.Add(
                new EventPacket((short)EventCodes.HealthUpdate, new Dictionary<byte, object>
                {
                    [0] = 10L,
                    [2] = 1500f,
                    [3] = 3000f,
                    [4] = (byte)2,
                    [5] = (byte)1,
                    [6] = 10L,
                    [7] = (short)303
                }),
                start.AddSeconds(5),
                start.AddSeconds(5));

            var snapshot = accumulator.CreateSnapshot(start.AddSeconds(6)) with
            {
                CaptureStartedAt = start
            };

            var replay = panel.ApplyCaptureSnapshot(snapshot);
            replay.ProcessedMobCacheEventCount.Should().BeGreaterThanOrEqualTo(2);
            replay.ProcessedLifecycleEventCount.Should().BeGreaterThanOrEqualTo(2);
            replay.ProcessedHealthEventCount.Should().Be(3);

            panel.MobRows.Should().ContainSingle();
            panel.MobRows[0].Damage.Should().Be(9500);
            panel.MobRows[0].Name.Should().Contain("Morgana");
            panel.MobRows[0].ContentType.Should().Be(DashboardContentType.OpenWorld);
            panel.MobRows[0].Players.Should().ContainSingle();
            panel.MobRows[0].Players[0].Name.Should().Be("PlayerOne");
            panel.MobRows[0].Players[0].Spells.Should().HaveCount(2);

            panel.TopTotalDamage.Should().ContainSingle();
            panel.TopTotalDamage[0].Value.Should().Be(9500);
            panel.TopEffectiveHealing.Should().ContainSingle();
            panel.TopEffectiveHealing[0].Value.Should().Be(1500);
            panel.TopMobKillContribution.Should().ContainSingle();
            panel.TopMobKillContribution[0].Value.Should().Be(1);

            panel.DamageTypeTotals.Single(x => x.DamageType == CurrentDamageType.Physical).Value.Should().Be(4200);
            panel.DamageTypeTotals.Single(x => x.DamageType == CurrentDamageType.Magic).Value.Should().Be(5300);
            panel.TopDamageSpellsLeftColumn.Select(x => x.SpellName)
                .Should().Equal("Firestorm", "Heroic Cleave");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static DamageMeterPanelViewModel CreatePanel(string directory)
    {
        var feature = new DamageMeterFeatureAdapter(
            new CompletedCommandClient(),
            Path.Combine(directory, "DamageMeterSnapshots.json"),
            new TrackingDamageMeterPolicy(true, false, false, false, false));
        return new DamageMeterPanelViewModel(
            feature,
            LoadTranslations(),
            new DamageMeterPresentationSettings(false, 125),
            itemIndex => itemIndex switch
            {
                9101 => "sword",
                9202 => "holystaff",
                9303 => "mace",
                _ => null
            },
            (_, _) => Task.FromResult<IImage?>(null),
            _ => null,
            CancellationToken.None,
            (_, _) => { },
            zoneResolver: zone => new CurrentDamageMeterZoneContext(
                zone?.MapIndex ?? "4001",
                "Mardale",
                DashboardContentType.OpenWorld,
                6),
            mobMetadataResolver: (mobIndex, hp, tier) => new CurrentCombatMobMetadata(
                mobIndex,
                "T6_MOB_MORGANA_BOSS",
                "Boss",
                hp,
                tier,
                IsProvisional: false),
            spellNameResolver: index => index switch
            {
                101 => "Heroic Cleave",
                202 => "Firestorm",
                303 => "Holy Flash",
                _ => null
            });
    }

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..",
                "..",
                "..",
                "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, "en-US");
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"damage-meter-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class CompletedCommandClient : ICaptureSessionCommandClient
    {
        public Task<CaptureSessionCommandResult> SendAsync(
            CaptureSessionCommandKind kind,
            CancellationToken cancellationToken = default)
        {
            return SendAsync(
                new CaptureSessionCommand(Guid.NewGuid(), kind),
                cancellationToken);
        }

        public Task<CaptureSessionCommandResult> SendAsync(
            CaptureSessionCommand command,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Completed,
                "ok"));
        }
    }
}
