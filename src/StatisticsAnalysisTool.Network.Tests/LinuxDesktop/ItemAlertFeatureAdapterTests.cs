using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class ItemAlertFeatureAdapterTests
{
    [Test]
    public async Task Adapter_PlaysDeactivatesPersistsAndPresentsCatalogItem()
    {
        using var scope = new StateScope();
        var state = scope.CreateState();
        state.SetAlert("T4_MAIN_SWORD", true, 100).Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Applied);
        var sound = new RecordingSound();
        var presentation = new RecordingPresentation();
        var published = 0;
        var adapter = new ItemAlertFeatureAdapter(
            state,
            Catalog(),
            sound,
            presentation,
            _ => published++);
        var definition = new ItemAlertDefinition("T4_MAIN_SWORD", 100);
        var match = new ItemAlertMatch(definition, Price("Caerleon"));

        await adapter.PlaySoundAsync(match, CancellationToken.None);
        await adapter.DeactivateAsync(definition, CancellationToken.None);
        await adapter.ShowWindowAsync(match, CancellationToken.None);

        sound.Calls.Should().Be(1);
        adapter.LastDeactivation!.Status.Should()
            .Be(ItemSearchUserStateChangeStatus.Applied);
        state.Current.ActiveAlerts.Should().BeEmpty();
        scope.CreateState().Current.ActiveAlerts.Should().BeEmpty();
        published.Should().Be(1);
        presentation.Notifications.Should().ContainSingle().Which.Item
            .UniqueName.Should().Be("T4_MAIN_SWORD");
        presentation.Notifications.Single().MarketPrice.City.Should()
            .Be("Caerleon");
    }

    [Test]
    public async Task MissingCatalogItem_DoesNotInventAnAlertWindow()
    {
        using var scope = new StateScope();
        var presentation = new RecordingPresentation();
        var adapter = new ItemAlertFeatureAdapter(
            scope.CreateState(),
            ItemCatalog.Empty,
            new RecordingSound(),
            presentation);
        var definition = new ItemAlertDefinition("UNKNOWN", 100);

        await adapter.ShowWindowAsync(
            new ItemAlertMatch(definition, Price("Thetford")),
            CancellationToken.None);

        presentation.Notifications.Should().BeEmpty();
    }

    [Test]
    public void LinuxSoundPlayer_UsesFallbackOrderAndExactConfiguredPath()
    {
        var path = Path.GetTempFileName();
        try
        {
            var launches = new List<(string, IReadOnlyList<string>)>();
            var player = new LinuxAlertSoundPlayer(
                path,
                (command, arguments) =>
                {
                    launches.Add((command, arguments.ToArray()));
                    return command == "paplay";
                });

            player.Play().Should().Be(AlertSoundPlaybackStatus.Played);

            launches.Select(value => value.Item1).Should().Equal(
                "pw-play",
                "paplay");
            launches.Last().Item2.Should().Equal(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void LinuxSoundPlayer_ReportsMissingAssetWithoutLaunching()
    {
        var launches = 0;
        var player = new LinuxAlertSoundPlayer(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav"),
            (_, _) =>
            {
                launches++;
                return true;
            });

        player.Play().Should().Be(AlertSoundPlaybackStatus.MissingAsset);
        launches.Should().Be(0);
    }

    private static ItemCatalog Catalog() => new(
    [
        new ItemCatalogEntry(
            1,
            "T4_MAIN_SWORD",
            new Dictionary<string, string> { ["en-US"] = "Broadsword" },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
    ]);

    private static ItemWindowMarketPrice Price(string city) => new(
        "T4_MAIN_SWORD",
        city,
        1,
        99,
        DateTime.UtcNow,
        0,
        default,
        0,
        default,
        0,
        default);

    private sealed class RecordingSound : IItemAlertSoundHost
    {
        public int Calls { get; private set; }

        public Task PlayAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPresentation : IItemAlertPresentationHost
    {
        public List<ItemAlertDesktopNotification> Notifications { get; } = [];

        public Task ShowAsync(
            ItemAlertDesktopNotification notification,
            CancellationToken cancellationToken)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }
    }

    private sealed class StateScope : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            $"item-alert-adapter-{Guid.NewGuid():N}");

        public ItemSearchUserStateService CreateState() => new(
            new ItemSearchUserStateStore(
                Path.Combine(_directory, "FavoriteItems.json"),
                Path.Combine(_directory, "ActiveAlerts.json")));

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }
}
