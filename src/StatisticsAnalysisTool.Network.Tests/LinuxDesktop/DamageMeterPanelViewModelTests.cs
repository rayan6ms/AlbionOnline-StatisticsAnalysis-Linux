using Avalonia.Media;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class DamageMeterPanelViewModelTests
{
    [Test]
    public void PopulatedFixture_ProjectsWindowsSortModesAndWeaponColors()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);

            panel.ApplyFixture("populated").Should().BeTrue();

            panel.Rows.Select(x => x.Name).Should()
                .Equal("PlayerOne", "Healer", "Tank");
            panel.Rows[0].IsDamage.Should().BeTrue();
            ((ISolidColorBrush) panel.Rows[0].BarBrush).Color
                .Should().Be(Color.Parse("#FAA307"));
            panel.ClipboardText.Should().Contain(
                "1. PlayerOne: 18420(64.47%)|248.92 DPS");

            panel.SelectedSort = panel.SortOptions.Single(
                x => x.Value == DamageMeterDisplaySort.Heal);
            panel.Rows[0].Name.Should().Be("Healer");
            panel.Rows[0].IsHeal.Should().BeTrue();
            panel.Rows[0].RateText.Should().EndWith("/hps");

            panel.SelectedSort = panel.SortOptions.Single(
                x => x.Value == DamageMeterDisplaySort.TakenDamage);
            panel.Rows[0].Name.Should().Be("Tank");
            panel.Rows[0].IsTakenDamage.Should().BeTrue();
            panel.Rows[0].RateText.Should().BeEmpty();

            panel.SelectedSort = panel.SortOptions.Single(
                x => x.Value == DamageMeterDisplaySort.Name);
            panel.Rows.Select(x => x.Name).Should()
                .Equal("Healer", "PlayerOne", "Tank");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PopulatedFixture_ProjectsAllEightWindowsTopStatisticsLists()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);

            panel.ApplyFixture("populated").Should().BeTrue();
            panel.ApplyInitialView("top-stats");

            panel.SelectedLiveTabIndex.Should().Be(1);
            panel.TopSingleHits.Select(x => (x.Rank, x.PlayerName, x.Value))
                .Should().Equal(
                    (1, "PlayerOne", 9_820L),
                    (2, "Tank", 4_750L),
                    (3, "Healer", 1_300L));
            panel.TopSingleHits[0].ValueText.Should().Be("9.82K");
            panel.TopSingleHeals.Select(x => x.PlayerName)
                .Should().Equal("Healer", "PlayerOne");
            panel.TopLastHits.Select(x => x.Value)
                .Should().Equal(7, 3);
            panel.TopOverheals.Select(x => x.PlayerName)
                .Should().Equal("Healer", "PlayerOne", "Tank");
            panel.TopTakenDamage[0].ValueText.Should().Be("14.6K");
            panel.TopBurstDamageFiveSeconds.Select(x => x.Value)
                .Should().Equal(15_800, 3_500, 2_600);
            panel.TopBurstDamageTenSeconds.Select(x => x.Value)
                .Should().Equal(18_420, 6_250, 3_900);
            panel.TopAttackedTargets.Select(x => x.Value)
                .Should().Equal(12, 8, 5);

            panel.Translations.BiggestSingleHitTop5.Should()
                .Be("Biggest single hit - TOP 5");
            panel.Translations.AttackedMobsPlayersTop5.Should()
                .Be("Attacked mobs / players - TOP 5");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PopulatedFixture_ProjectsExactWindowsYourStatsContract()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);

            panel.ApplyFixture("populated").Should().BeTrue();
            panel.ApplyInitialView("your-stats");

            panel.SelectedLiveTabIndex.Should().Be(2);
            panel.YourStats.HasData.Should().BeTrue();
            panel.YourStats.TotalDamage.Should().Be("18.42K");
            panel.YourStats.TotalDps.Should().Be("249");
            panel.YourStats.PeakDpsThreeSeconds.Should().Be("3.27K");
            panel.YourStats.PeakDpsFiveSeconds.Should().Be("2.54K");
            panel.YourStats.PeakDpsTenSeconds.Should().Be("1.84K");
            panel.YourStats.BiggestHit.Should().Be("9.82K");
            panel.YourStats.PveDamage.Should().Be("12.5K");
            panel.YourStats.PvpDamage.Should().Be("5.92K");
            panel.YourStats.TotalHealing.Should().Be("3.35K");
            panel.YourStats.EffectiveHealing.Should().Be("2.84K");
            panel.YourStats.OverhealPercent.Should().Be("15.22%");
            panel.YourStats.TopHealingTargets
                .Select(x => (x.Rank, x.Name, x.ValueString))
                .Should().Equal(
                    (1, "Tank", "1.76K"),
                    (2, "PlayerOne", "840"),
                    (3, "Healer", "240"));
            panel.YourStats.DamageTaken.Should().Be("3.27K");
            panel.YourStats.Dtps.Should().Be("44");
            panel.YourStats.TopDamageTakenBySpell
                .Select(x => (x.Rank, x.Name, x.ValueString))
                .Should().Equal(
                    (1, "Mighty Blow", "1.62K"),
                    (2, "Fire Bolt", "980"),
                    (3, "Auto Attack", "670"));
            panel.YourStats.CombatTime.Should().Be("1:14");
            panel.YourStats.FightCount.Should().Be("3");
            panel.YourStats.AverageFightDuration.Should().Be("0:24");

            panel.Translations.YourStatsDamageSection.Should().Be("Damage");
            panel.Translations.HealingTargetsTopThree.Should()
                .Be("Healing Targets");
            panel.Translations.DtpsTooltip.Should().Contain(
                "incoming damage per second");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task PopulatedFixture_ProjectsAndManagesWindowsSnapshotViews()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);

            panel.ApplyInitialView("snapshots-meter");
            panel.ApplyFixture("populated").Should().BeTrue();

            panel.SelectedRootTabIndex.Should().Be(1);
            panel.SelectedSnapshotTabIndex.Should().Be(0);
            panel.Snapshots.Should().HaveCount(2);
            panel.SelectedSnapshot.Should().NotBeNull();
            panel.SelectedSnapshot!.DisplayName.Should()
                .Contain("Mardale")
                .And.NotContain(panel.Translations.Autosave);
            panel.Rows.Select(x => x.Name).Should()
                .Equal("PlayerOne", "Healer", "Tank");
            ((ISolidColorBrush) panel.Rows[0].BarBrush).Color
                .Should().Be(Color.Parse("#FAA307"));
            panel.Rows[0].Spells[0].BarPercentage.Should().Be(100);
            panel.Rows[0].Spells[0].TotalPercentage.Should()
                .BeApproximately(86.6415804327, 0.0000001);
            panel.Rows[0].Spells[1].BarPercentage.Should()
                .BeApproximately(15.4180238871, 0.0000001);
            panel.SnapshotClipboardText.Should().Contain(
                "1. PlayerOne: 18420(64.47%)|248.92 DPS");

            panel.SelectedSnapshotSort = panel.SortOptions.Single(
                x => x.Value == DamageMeterDisplaySort.TakenDamage);
            panel.Rows[0].Name.Should().Be("Tank");
            panel.Rows[0].RawValue.Should().Be(14_600);
            panel.Rows[0].IsTakenDamage.Should().BeTrue();

            panel.SelectedSnapshotTabIndex = 1;
            panel.TopSingleHits[0].PlayerName.Should().Be("PlayerOne");
            panel.TopTakenDamage[0].Value.Should().Be(14_600);

            panel.SelectedSnapshotTabIndex = 2;
            panel.YourStats.TotalDamage.Should().Be("18.42K");
            panel.YourStats.TopHealingTargets.Should().HaveCount(3);

            await panel.DeleteSelectedSnapshotAsync();

            panel.Snapshots.Should().ContainSingle();
            panel.SelectedSnapshot!.DisplayName.Should()
                .Contain(panel.Translations.Autosave);

            await panel.DeleteAllSnapshotsConfirmedAsync();

            panel.Snapshots.Should().BeEmpty();
            panel.SelectedSnapshot.Should().BeNull();
            panel.Rows.Should().BeEmpty();
            panel.CanCopySnapshot.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void DetachedLiveRows_RemainLiveWhileMainViewShowsSnapshot()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);

            panel.ApplyFixture("populated").Should().BeTrue();
            panel.ApplyInitialView("snapshots-meter");
            panel.SelectedSnapshotSort = panel.SortOptions.Single(
                x => x.Value == DamageMeterDisplaySort.TakenDamage);

            panel.Rows[0].Name.Should().Be("Tank");
            panel.LiveRows.Select(x => x.Name).Should()
                .Equal("PlayerOne", "Healer", "Tank");

            panel.SelectedSort = panel.SortOptions.Single(
                x => x.Value == DamageMeterDisplaySort.Heal);

            panel.Rows[0].Name.Should().Be("Tank");
            panel.LiveRows.Select(x => x.Name).Should()
                .Equal("Healer", "PlayerOne", "Tank");
            panel.LiveRows[0].IsHeal.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("disconnected", DamageMeterRecoveryState.Disconnected, true)]
    [TestCase("configuring", DamageMeterRecoveryState.Configuring, true)]
    [TestCase("rejected", DamageMeterRecoveryState.Rejected, true)]
    [TestCase("empty", DamageMeterRecoveryState.Synchronized, false)]
    public void RecoveryFixtures_ExposeHonestAvailability(
        string fixture,
        DamageMeterRecoveryState state,
        bool noticeVisible)
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);

            panel.ApplyFixture(fixture).Should().BeTrue();

            panel.RecoveryState.Should().Be(state);
            panel.IsRecoveryNoticeVisible.Should().Be(noticeVisible);
            panel.Rows.Should().BeEmpty();
            panel.TopSingleHits.Should().BeEmpty();
            panel.TopAttackedTargets.Should().BeEmpty();
            panel.YourStats.HasData.Should().BeFalse();
            panel.YourStats.TotalDamage.Should().Be("0");
            panel.YourStats.OverhealPercent.Should().Be("0.00%");
            panel.YourStats.TopHealingTargets.Should().BeEmpty();
            panel.YourStats.TopDamageTakenBySpell.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task CachedItemIcons_ResolveSynchronouslyAcrossLiveMobAndSnapshotRows_WithoutBlinking()
    {
        var directory = CreateTestDirectory();
        try
        {
            var cachedIcon = new DrawingImage();
            var pendingIcon = new DrawingImage();
            var pendingTcs = new TaskCompletionSource<IImage?>(TaskCreationOptions.RunContinuationsAsynchronously);

            var panel = CreatePanel(
                directory,
                itemImageResolver: (itemIndex, _) => itemIndex switch
                {
                    9_101 => Task.FromResult<IImage?>(cachedIcon),
                    9_202 => pendingTcs.Task,
                    9_303 => Task.FromResult<IImage?>(cachedIcon),
                    _ => Task.FromResult<IImage?>(null)
                },
                itemIndexResolver: uniqueName => uniqueName switch
                {
                    "T6_MAIN_SWORD_FIXTURE" => 9_101,
                    "T6_MAIN_HOLYSTAFF_FIXTURE" => 9_202,
                    "T6_MAIN_MACE_FIXTURE" => 9_303,
                    _ => null
                });

            var observedNullOnCachedRow = false;
            panel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(DamageMeterPanelViewModel.Rows)
                    or nameof(DamageMeterPanelViewModel.LiveRows))
                {
                    var playerOne = panel.Rows.FirstOrDefault(x => x.Name == "PlayerOne");
                    if (playerOne is not null && !ReferenceEquals(playerOne.ItemImage, cachedIcon))
                    {
                        observedNullOnCachedRow = true;
                    }
                }
            };

            panel.ApplyFixture("populated").Should().BeTrue();

            // Live rows: cached icons are already populated synchronously (no blank frame)
            panel.Rows.Single(x => x.Name == "PlayerOne").ItemImage.Should().BeSameAs(cachedIcon);
            panel.Rows.Single(x => x.Name == "Tank").ItemImage.Should().BeSameAs(cachedIcon);
            panel.LiveRows.Single(x => x.Name == "PlayerOne").ItemImage.Should().BeSameAs(cachedIcon);
            // Pending async icon starts null until download completes
            panel.Rows.Single(x => x.Name == "Healer").ItemImage.Should().BeNull();
            // Mob rows: cached player icons also resolve synchronously
            panel.MobRows.Should().NotBeEmpty();
            panel.MobRows[0].Players.Single(x => x.Name == "PlayerOne").ItemImage.Should().BeSameAs(cachedIcon);
            observedNullOnCachedRow.Should().BeFalse();

            // Snapshot rows: switching to snapshots also resolves cached icons synchronously
            panel.SelectedRootTabIndex = 1;
            panel.Rows.Single(x => x.Name == "PlayerOne").ItemImage.Should().BeSameAs(cachedIcon);
            observedNullOnCachedRow.Should().BeFalse();

            // Switch back to live and complete pending icon download
            panel.SelectedRootTabIndex = 0;
            var healerRow = panel.Rows.Single(x => x.Name == "Healer");
            healerRow.ItemImage.Should().BeNull();
            pendingTcs.SetResult(pendingIcon);

            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (!ReferenceEquals(healerRow.ItemImage, pendingIcon) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            healerRow.ItemImage.Should().BeSameAs(pendingIcon);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static DamageMeterPanelViewModel CreatePanel(
        string directory,
        Func<int, CancellationToken, Task<IImage?>>? itemImageResolver = null,
        Func<string, int?>? itemIndexResolver = null)
    {
        var feature = new DamageMeterFeatureAdapter(
            new CompletedCommandClient(),
            Path.Combine(directory, "DamageMeterSnapshots.json"),
            new TrackingDamageMeterPolicy(
                true,
                false,
                false,
                false,
                false));
        return new DamageMeterPanelViewModel(
            feature,
            LoadTranslations(),
            new DamageMeterPresentationSettings(false, 125),
            itemIndex => itemIndex switch
            {
                9_101 => "sword",
                9_202 => "holystaff",
                9_303 => "mace",
                _ => null
            },
            itemImageResolver ?? ((_, _) => Task.FromResult<IImage?>(null)),
            itemIndexResolver ?? (_ => null),
            CancellationToken.None,
            (_, _) => { });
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
            $"damage-meter-panel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class CompletedCommandClient
        : ICaptureSessionCommandClient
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
                "fixture command completed"));
        }
    }
}
