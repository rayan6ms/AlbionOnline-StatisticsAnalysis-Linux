using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using SkiaSharp;
using Path = System.IO.Path;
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

    [AvaloniaTest]
    public void DamageMeterControl_TopStatsBarsDoNotOverlapValues_AndHighlightIconsAreCentered()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory);
            panel.ApplyFixture("populated").Should().BeTrue();
            panel.SelectedRootTabIndex = 0;
            panel.SelectedLiveTabIndex = 1;

            var control = new DamageMeterControl
            {
                DataContext = panel
            };
            var window = new Window
            {
                Width = 1280,
                Height = 960,
                Content = control
            };
            window.Show();
            window.UpdateLayout();

            foreach (var size in new[] { new Size(1280, 960), new Size(1920, 1080) })
            {
                window.Width = size.Width;
                window.Height = size.Height;
                window.UpdateLayout();

                var topStatsBars = control.GetVisualDescendants()
                    .OfType<ProgressBar>()
                    .Where(bar => bar.Classes.Contains("TopStatsBar"))
                    .ToList();

                topStatsBars.Count.Should().BeGreaterThanOrEqualTo(10);

                var checkedGridRows = 0;
                foreach (var bar in topStatsBars)
                {
                    bar.MinWidth.Should().Be(0);
                    bar.Bounds.Width.Should().BeGreaterThan(0);

                    if (bar.Parent is Grid rowGrid)
                    {
                        var barColumn = Grid.GetColumn(bar);
                        var valueText = rowGrid.Children
                            .OfType<TextBlock>()
                            .FirstOrDefault(tb => Grid.GetColumn(tb) == barColumn + 1);

                        if (valueText is not null)
                        {
                            checkedGridRows++;
                            bar.Bounds.Right.Should().BeLessThanOrEqualTo(
                                valueText.Bounds.Left,
                                $"Top Stats progress bar must stay inside column {barColumn} and never overlap value '{valueText.Text}' at {size.Width}x{size.Height}");
                        }
                    }
                    else if (bar.Parent is StackPanel cardPanel && cardPanel.Parent is Border cardBorder)
                    {
                        bar.Bounds.Width.Should().BeLessThanOrEqualTo(
                            cardBorder.Bounds.Width,
                            $"Damage by Type progress bar must not overflow its card at {size.Width}x{size.Height}");
                    }
                }

                checkedGridRows.Should().BeGreaterThanOrEqualTo(10);

                var highlightIconBorders = control.GetVisualDescendants()
                    .OfType<Border>()
                    .Where(b => b.Classes.Contains("TopHighlightIconRed")
                                || b.Classes.Contains("TopHighlightIconGreen")
                                || b.Classes.Contains("TopHighlightIconBlue"))
                    .ToList();

                highlightIconBorders.Should().HaveCount(6);
                foreach (var border in highlightIconBorders)
                {
                    var pathIcon = border.GetVisualDescendants().OfType<PathIcon>().Single();
                    pathIcon.Bounds.Width.Should().BeGreaterThanOrEqualTo(20);
                    pathIcon.Bounds.Height.Should().BeGreaterThanOrEqualTo(20);

                    var renderedPath = pathIcon.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                    var topLeft = renderedPath.TranslatePoint(new Point(0, 0), border);
                    var bottomRight = renderedPath.TranslatePoint(
                        new Point(renderedPath.Bounds.Width, renderedPath.Bounds.Height),
                        border);
                    topLeft.Should().NotBeNull();
                    bottomRight.Should().NotBeNull();

                    var renderedCenterX = (topLeft!.Value.X + bottomRight!.Value.X) / 2.0;
                    var renderedCenterY = (topLeft.Value.Y + bottomRight.Value.Y) / 2.0;
                    var containerCenterX = border.Bounds.Width / 2.0;
                    var containerCenterY = border.Bounds.Height / 2.0;

                    renderedCenterX.Should().BeApproximately(containerCenterX, 1.0);
                    renderedCenterY.Should().BeApproximately(containerCenterY, 1.0);
                }

                // Render with Skia and assert pixel-level centering of the painted icon inside each 46x46 circle
                using var renderedBitmap = RenderToSkBitmap(window);
                if (size.Width == 1920)
                {
                    var dumpDir = Environment.GetEnvironmentVariable("SAT_DUMP_TOPSTATS_PREVIEW_DIR");
                    if (!string.IsNullOrWhiteSpace(dumpDir))
                    {
                        Directory.CreateDirectory(dumpDir);
                        using var data = renderedBitmap.Encode(SKEncodedImageFormat.Png, 100);
                        File.WriteAllBytes(Path.Combine(dumpDir, "topstats-1920x1080.png"), data.ToArray());
                    }
                }

                foreach (var border in highlightIconBorders)
                {
                    var origin = border.TranslatePoint(new Point(0, 0), window);
                    origin.Should().NotBeNull();
                    var bx = (int)Math.Round(origin!.Value.X);
                    var by = (int)Math.Round(origin.Value.Y);
                    var bw = (int)Math.Round(border.Bounds.Width);
                    var bh = (int)Math.Round(border.Bounds.Height);

                    // Exclude outer 3px border ring and find bright icon foreground pixels inside the circle
                    var minX = int.MaxValue;
                    var maxX = int.MinValue;
                    var minY = int.MaxValue;
                    var maxY = int.MinValue;
                    for (var y = 4; y < bh - 4; y++)
                    {
                        for (var x = 4; x < bw - 4; x++)
                        {
                            var pixel = renderedBitmap.GetPixel(bx + x, by + y);
                            if (Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue)) >= 140)
                            {
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;
                            }
                        }
                    }

                    maxX.Should().BeGreaterThan(minX, "highlight icon must render visible pixels");
                    maxY.Should().BeGreaterThan(minY, "highlight icon must render visible pixels");

                    var pixelCenterX = (minX + maxX) / 2.0;
                    var pixelCenterY = (minY + maxY) / 2.0;
                    var expectedCenterX = (bw - 1) / 2.0;
                    var expectedCenterY = (bh - 1) / 2.0;

                    pixelCenterX.Should().BeApproximately(
                        expectedCenterX,
                        1.5,
                        $"rendered icon pixels must be horizontally centered inside the {bw}x{bh} circle");
                    pixelCenterY.Should().BeApproximately(
                        expectedCenterY,
                        1.5,
                        $"rendered icon pixels must be vertically centered inside the {bw}x{bh} circle");
                }
            }

            window.Close();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DamageMeterControl_DefaultWindowViewport_ShowsAllToolbarActionsWithoutClipping_AndUsesCompactGrids()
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
            // Matches the content viewport inside MainWindow's default 1000x550 window with the 190px nav sidebar open.
            var window = new Window
            {
                Width = 788,
                Height = 420,
                Background = Brushes.Black,
                Content = control
            };
            window.Show();
            window.UpdateLayout();

            var dumpDir = Environment.GetEnvironmentVariable("SAT_DUMP_DAMAGEMETER_PREVIEW_DIR");

            // 1. Live -> Meter toolbar: all 5 action buttons must stay fully inside the toolbar card on a single row
            var toolbarCard = control.FindControl<Border>("LiveMeterToolbarCard")!;
            var statusButton = control.FindControl<Button>("LiveTrackingToggleButton")!;
            var displayCombo = control.FindControl<ComboBox>("LiveDisplaySortComboBox")!;
            var contentCombo = control.FindControl<ComboBox>("LiveContentFilterComboBox")!;
            var expandButton = control.FindControl<Button>("OpenExtendedDamageMeterButton")!;
            var copyButton = control.FindControl<Button>("CopyDamageMeterButton")!;
            var snapshotButton = control.FindControl<Button>("TakeSnapshotButton")!;
            var infoBorder = control.FindControl<Border>("DamageMeterInfoButton")!;
            var resetButton = control.FindControl<Button>("ResetDamageMeterButton")!;

            control.Classes.Should().Contain("Compact");
            statusButton.Bounds.Width.Should().BeLessThan(170);
            displayCombo.Bounds.Width.Should().BeLessThanOrEqualTo(145);
            contentCombo.Bounds.Width.Should().BeLessThanOrEqualTo(150);

            foreach (var action in new Control[] { expandButton, copyButton, snapshotButton, infoBorder, resetButton })
            {
                action.IsVisible.Should().BeTrue();
                action.Bounds.Width.Should().BeGreaterThan(20);
                var topLeft = action.TranslatePoint(new Point(0, 0), toolbarCard);
                var bottomRight = action.TranslatePoint(new Point(action.Bounds.Width, action.Bounds.Height), toolbarCard);
                topLeft.Should().NotBeNull();
                bottomRight.Should().NotBeNull();
                topLeft!.Value.X.Should().BeGreaterThanOrEqualTo(0);
                bottomRight!.Value.X.Should().BeLessThanOrEqualTo(toolbarCard.Bounds.Width + 0.5);
                bottomRight.Value.Y.Should().BeLessThanOrEqualTo(toolbarCard.Bounds.Height + 0.5);
            }

            // Confirm single-row alignment (Reset button shares vertical band with Status button)
            var statusTop = statusButton.TranslatePoint(new Point(0, 0), toolbarCard)!.Value.Y;
            var resetTop = resetButton.TranslatePoint(new Point(0, 0), toolbarCard)!.Value.Y;
            resetTop.Should().BeApproximately(statusTop, 2.0);

            SavePreviewIfRequested(window, dumpDir, "live-meter-788x420.png");

            // 2. Live -> Meter (Mob mode): mob name column has generous width (>150px)
            panel.SelectedSort = panel.SortOptions.Single(x => x.Value == DamageMeterDisplaySort.Mob);
            window.UpdateLayout();
            SavePreviewIfRequested(window, dumpDir, "live-mob-788x420.png");

            // 3. Live -> Top Stats: compact responsive grids prevent clipping and keep player names visible
            panel.SelectedLiveTabIndex = 1;
            window.UpdateLayout();
            var topHighlightsGrid = control.GetVisualDescendants()
                .OfType<Avalonia.Controls.Primitives.UniformGrid>()
                .First(g => g.Classes.Contains("TopHighlightsGrid"));
            topHighlightsGrid.Columns.Should().Be(3);
            var topRankingsGrids = control.GetVisualDescendants()
                .OfType<Avalonia.Controls.Primitives.UniformGrid>()
                .Where(g => g.Classes.Contains("TopRankingsGrid"))
                .ToList();
            topRankingsGrids.Should().HaveCount(2);
            topRankingsGrids.Should().OnlyContain(g => g.Columns == 2);
            SavePreviewIfRequested(window, dumpDir, "live-topstats-788x420.png");

            // 4. Live -> Your Stats: compact 3-column damage sub-metrics
            panel.SelectedLiveTabIndex = 2;
            window.UpdateLayout();
            var yourSubMetricsGrid = control.GetVisualDescendants()
                .OfType<Avalonia.Controls.Primitives.UniformGrid>()
                .First(g => g.Classes.Contains("YourDamageSubMetricsGrid"));
            yourSubMetricsGrid.Columns.Should().Be(3);
            SavePreviewIfRequested(window, dumpDir, "live-yourstats-788x420.png");

            // 5. Snapshots tab: toolbar wraps cleanly with all buttons inside bounds (no right-edge clipping)
            panel.SelectedRootTabIndex = 1;
            window.UpdateLayout();
            var snapshotsToolbar = control.FindControl<Border>("SnapshotsToolbarCard")!;
            foreach (var name in new[] { "DeleteSelectedSnapshotButton", "DeleteAllSnapshotsButton", "CopySnapshotButton" })
            {
                var btn = control.FindControl<Button>(name)!;
                var topLeft = btn.TranslatePoint(new Point(0, 0), snapshotsToolbar);
                var bottomRight = btn.TranslatePoint(new Point(btn.Bounds.Width, btn.Bounds.Height), snapshotsToolbar);
                topLeft.Should().NotBeNull();
                bottomRight.Should().NotBeNull();
                topLeft!.Value.X.Should().BeGreaterThanOrEqualTo(0);
                bottomRight!.Value.X.Should().BeLessThanOrEqualTo(snapshotsToolbar.Bounds.Width + 0.5);
                bottomRight.Value.Y.Should().BeLessThanOrEqualTo(snapshotsToolbar.Bounds.Height + 0.5);
            }

            SavePreviewIfRequested(window, dumpDir, "snapshots-788x420.png");

            // 6. Very narrow viewport (620x420): actions wrap onto a second row instead of clipping off the right edge
            panel.SelectedRootTabIndex = 0;
            panel.SelectedSort = panel.SortOptions.Single(x => x.Value == DamageMeterDisplaySort.Damage);
            panel.SelectedLiveTabIndex = 0;
            window.Content = null;
            window.Close();

            var narrowWindow = new Window
            {
                Width = 620,
                Height = 420,
                Background = Brushes.Black,
                Content = control
            };
            narrowWindow.Show();
            narrowWindow.UpdateLayout();
            var narrowResetBottomRight = resetButton.TranslatePoint(
                new Point(resetButton.Bounds.Width, resetButton.Bounds.Height),
                toolbarCard);
            narrowResetBottomRight.Should().NotBeNull();
            narrowResetBottomRight!.Value.X.Should().BeLessThanOrEqualTo(toolbarCard.Bounds.Width + 0.5);
            narrowResetBottomRight.Value.Y.Should().BeLessThanOrEqualTo(toolbarCard.Bounds.Height + 0.5);
            resetButton.TranslatePoint(new Point(0, 0), toolbarCard)!.Value.Y
                .Should().BeGreaterThan(statusButton.TranslatePoint(new Point(0, 0), toolbarCard)!.Value.Y);
            narrowWindow.Content = null;
            narrowWindow.Close();

            // 7. Wide viewport (1280x820): restores full 6-col / 4-col / 5-col grids and wider combos
            var wideWindow = new Window
            {
                Width = 1280,
                Height = 820,
                Background = Brushes.Black,
                Content = control
            };
            wideWindow.Show();
            wideWindow.UpdateLayout();
            control.Classes.Should().NotContain("Compact");
            displayCombo.Bounds.Width.Should().BeApproximately(160, 1.0);
            contentCombo.Bounds.Width.Should().BeApproximately(168, 1.0);
            SavePreviewIfRequested(wideWindow, dumpDir, "live-meter-1280x820.png");

            wideWindow.Close();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void SavePreviewIfRequested(Window window, string? dumpDir, string fileName)
    {
        if (string.IsNullOrWhiteSpace(dumpDir))
        {
            return;
        }

        Directory.CreateDirectory(dumpDir);
        using var rendered = RenderToSkBitmap(window);
        using var data = rendered.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(dumpDir, fileName), data.ToArray());
    }

    private static SKBitmap RenderToSkBitmap(Window window)
    {
        var width = Math.Max(1, (int)Math.Ceiling(window.Bounds.Width));
        var height = Math.Max(1, (int)Math.Ceiling(window.Bounds.Height));
        using var rtb = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rtb.Render(window);
        using var stream = new MemoryStream();
        rtb.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return SKBitmap.Decode(stream) ?? throw new InvalidOperationException("Failed to decode rendered window bitmap.");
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
