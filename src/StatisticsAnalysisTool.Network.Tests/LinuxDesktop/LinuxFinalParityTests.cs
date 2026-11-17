using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LinuxFinalParityTests
{
    [AvaloniaTest]
    public void DebugConsoleWindow_RendersFiltersPausesResetsAndBoundsEntries()
    {
        var translations = LoadTranslations();
        var vm = new DebugConsoleViewModel(translations, initialFilter: "IPC");
        var window = new DebugConsoleWindow { DataContext = vm };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            vm.Append("IPC", "Connected to capture-v2.sock");
            vm.Append("ALERT", "Price threshold matched");
            vm.Append("SAVE", "Global save completed");
            Dispatcher.UIThread.RunJobs();

            // Initial filter "IPC" only passes IPC entry
            vm.TotalEntryCount.Should().Be(3);
            vm.FilteredEntries.Should().ContainSingle(x => x.Category == "IPC");

            // Broaden filter to IPC + ALERT
            vm.FilterText = "IPC, ALERT";
            Dispatcher.UIThread.RunJobs();
            vm.FilteredEntries.Should().HaveCount(2);

            // Pause ignores incoming entries until resumed
            vm.StopCommand.Execute(null);
            vm.IsCapturing.Should().BeFalse();
            vm.Append("IPC", "Ignored while paused");
            vm.TotalEntryCount.Should().Be(3);

            vm.StartCommand.Execute(null);
            vm.IsCapturing.Should().BeTrue();
            vm.Append("IPC", "Captured after resume");
            vm.TotalEntryCount.Should().Be(4);
            vm.BuildClipboardText().Should().Contain("Captured after resume");

            // Reset clears both filtered and stored entries
            vm.ResetCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            vm.TotalEntryCount.Should().Be(0);
            vm.FilteredEntries.Should().BeEmpty();
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTest]
    public async Task PlayerInformation_FallsBackToDeathsAndKillsAvatars_AndHydratesRemoteBitmaps()
    {
        var handler = new StubHttpHandler(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/deaths", StringComparison.Ordinal))
            {
                return JsonResponse("""[{"Victim":{"Avatar":"AVATAR_05","AvatarRing":"RING_02"}}]""");
            }

            if (path.EndsWith("/kills", StringComparison.Ordinal))
            {
                return JsonResponse("""[{"Killer":{"Avatar":"AVATAR_99","AvatarRing":"RING_09"}}]""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var client = new AlbionPlayerInformationClient(http);

        var deathAvatar = await client.GetLatestDeathAvatarAsync(AlbionServerLocation.Europe, "player-1");
        deathAvatar.Should().NotBeNull();
        deathAvatar!.Avatar.Should().Be("AVATAR_05");
        deathAvatar.AvatarRing.Should().Be("RING_02");

        var killAvatar = await client.GetLatestKillAvatarAsync(AlbionServerLocation.Europe, "player-1");
        killAvatar.Should().NotBeNull();
        killAvatar!.Avatar.Should().Be("AVATAR_99");
        killAvatar.AvatarRing.Should().Be("RING_09");

        var avatarImg = new StubImage();
        var ringImg = new StubImage();
        var profile = new CurrentPlayerInformationProfile(
            DateTimeOffset.UtcNow,
            AlbionServerLocation.Europe,
            "Europe",
            new PlayerInformationSearchEntry(
                "player-1", "Hero", string.Empty, string.Empty, string.Empty, string.Empty,
                "AVATAR_05", "RING_02", 1000, 100, 10, 5, 0, 0),
            new PlayerInformationDetails(
                "player-1", "Hero", string.Empty, "GuildA", string.Empty, "ALLY", "ALY",
                "AVATAR_05", "RING_02", 1000, 100, 10,
                new PlayerInformationLifetimeStatistics(
                    new PlayerInformationRegionStatistics(100, 50, 50, 0),
                    new PlayerInformationGatheringStatistics(
                        new(0, 0, 0, 0), new(0, 0, 0, 0), new(0, 0, 0, 0),
                        new(0, 0, 0, 0), new(0, 0, 0, 0), new(0, 0, 0, 0)),
                    new PlayerInformationRegionStatistics(0, 0, 0, 0),
                    0,
                    DateTimeOffset.UtcNow)));

        var card = new PlayerProfileCardViewModel(
            profile,
            LoadTranslations(),
            avatarImageResolver: (url, _) => Task.FromResult<IImage?>(
                url.Contains("RING_02", StringComparison.Ordinal) ? ringImg : avatarImg));

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while ((!card.HasAvatarBitmap || !card.HasAvatarRingBitmap) && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(15);
        }

        card.HasAvatarBitmap.Should().BeTrue();
        card.HasAvatarRingBitmap.Should().BeTrue();
        ReferenceEquals(card.AvatarBitmap, avatarImg).Should().BeTrue();
        ReferenceEquals(card.AvatarRingBitmap, ringImg).Should().BeTrue();
    }

    [AvaloniaTest]
    public void MainWindow_MountsAllSixteenLiveTabs_WithoutFixturePlaceholderGates()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-main-live-tabs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "settings.json");
            var vm = new MainWindowViewModel(
            [
                "--settings", settingsPath,
                "--dashboard-fixture", "empty"
            ]);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var mainTabs = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                mainTabs.ItemCount.Should().Be(16);

                var tabItems = mainTabs.Items.OfType<TabItem>().ToArray();
                tabItems[0].Content.Should().BeOfType<DashboardControl>();
                tabItems[1].Content.Should().BeNull("inactive tabs mount lazily on first visit to reduce startup RAM");

                mainTabs.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                tabItems[1].Content.Should().BeOfType<ItemSearchControl>();
                tabItems[0].Content.Should().BeNull("switching away from a tab should unmount its visual tree to keep RAM low");

                mainTabs.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();
                tabItems[2].Content.Should().BeOfType<LoggingControl>();
                tabItems[1].Content.Should().BeNull();

                mainTabs.SelectedIndex = 3;
                Dispatcher.UIThread.RunJobs();
                tabItems[3].Content.Should().BeOfType<DungeonControl>();
                tabItems[2].Content.Should().BeNull();

                mainTabs.SelectedIndex = 5;
                Dispatcher.UIThread.RunJobs();
                tabItems[5].Content.Should().BeOfType<TradeControl>();
                tabItems.Count(t => t.Content is not null).Should().Be(1,
                    "only the active tab should remain mounted in memory at any time");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class StubImage : IImage
    {
        public Size Size => new(64, 64);
        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect) { }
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
}
