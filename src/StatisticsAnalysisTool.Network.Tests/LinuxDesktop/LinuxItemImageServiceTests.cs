using Avalonia.Headless.NUnit;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LinuxItemImageServiceTests
{
    [AvaloniaTest]
    public async Task Download_UsesOfficialRenderUriAndPersistsPrivateCache()
    {
        var directory = CreateTestDirectory();
        try
        {
            var imageBytes = await File.ReadAllBytesAsync(ResolveFixtureImage());
            var handler = new ImageHandler(imageBytes);
            using var client = new HttpClient(handler);
            var service = new LinuxItemImageService(
                client,
                directory,
                allowDownloads: true);

            var image = await service.GetAsync(Item, CancellationToken.None);

            image.Should().NotBeNull();
            handler.Requests.Should().ContainSingle()
                .Which.Should().Be(Item.RenderUri);
            var cachedPath = Path.Combine(directory, "T4_BAG.png");
            File.Exists(cachedPath).Should().BeTrue();
            service.GetCachedImageCount().Should().Be(1);
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(cachedPath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            using var offlineClient = new HttpClient(new RejectingHandler());
            var offline = new LinuxItemImageService(
                offlineClient,
                directory,
                allowDownloads: false);
            (await offline.GetAsync(Item, CancellationToken.None)).Should()
                .NotBeNull("the deterministic cache must work offline");

            // After loading once into memory, subsequent hits complete synchronously from LRU cache.
            var cachedHitTask = offline.GetAsync(Item, CancellationToken.None);
            cachedHitTask.IsCompletedSuccessfully.Should().BeTrue();
            cachedHitTask.Result.Should().NotBeNull();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task DisabledDownloads_MissingAndUnsafeNamesRemainEmpty()
    {
        var directory = CreateTestDirectory();
        try
        {
            using var client = new HttpClient(new RejectingHandler());
            var service = new LinuxItemImageService(
                client,
                directory,
                allowDownloads: false);

            (await service.GetAsync(Item, CancellationToken.None)).Should()
                .BeNull();
            (await service.GetAsync(
                    Item with { UniqueName = "../escape" },
                    CancellationToken.None))
                .Should().BeNull();
            service.GetCachedImageCount().Should().Be(0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static ItemCatalogEntry Item { get; } = new(
        10,
        "T4_BAG",
        new Dictionary<string, string> { ["en-US"] = "Adept's Bag" },
        4,
        0,
        "T4_BAG",
        "bag",
        string.Empty);

    private static string ResolveFixtureImage() => Path.GetFullPath(
        Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..",
            "..",
            "..",
            "..",
            "StatisticsAnalysisTool",
            "Assets",
            "bag.png"));

    private static string CreateTestDirectory()
    {
        var path = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            $"item-images-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class ImageHandler(byte[] imageBytes) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(
                System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(imageBytes)
            });
        }
    }

    private sealed class RejectingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new AssertionException("No HTTP request was expected.");
    }
}
