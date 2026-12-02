using System.Net;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LinuxReleaseUpdateServiceTests
{
    [Test]
    public async Task CheckAsync_NewerLinuxBundle_ReturnsTrustedUpdate()
    {
        using var client = CreateClient(
            """
            {
              "tag_name": "v9.4.0",
              "html_url": "https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/tag/v9.4.0",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "albion-statistics-analysis-v9.4.0-linux-x64.tar.gz" }
              ]
            }
            """);
        var service = new LinuxReleaseUpdateService(client);

        var result = await service.CheckAsync(new Version(9, 3, 11));

        result.Status.Should().Be(
            LinuxReleaseUpdateStatus.Available);
        result.IsUpdateAvailable.Should().BeTrue();
        result.ReleaseVersion.Should().Be(new Version(9, 4, 0));
        result.ReleasePage.Should().Be(
            new Uri(
                "https://github.com/rayan6ms/"
                + "AlbionOnline-StatisticsAnalysis-Linux/releases/tag/v9.4.0"));
    }

    [Test]
    public async Task CheckAsync_WindowsOnlyRelease_DoesNotOfferLinuxUpdate()
    {
        using var client = CreateClient(
            """
            {
              "tag_name": "v9.4.0",
              "html_url": "https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/tag/v9.4.0",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "AlbionOnline-StatisticsAnalysis.exe" }
              ]
            }
            """);
        var service = new LinuxReleaseUpdateService(client);

        var result = await service.CheckAsync(new Version(9, 3, 11));

        result.Status.Should().Be(LinuxReleaseUpdateStatus.Current);
        result.IsUpdateAvailable.Should().BeFalse();
        result.Message.Should().Contain("no Linux bundle");
    }

    [Test]
    public async Task CheckAsync_UntrustedReleasePage_IsUnavailable()
    {
        using var client = CreateClient(
            """
            {
              "tag_name": "v9.4.0",
              "html_url": "https://example.com/releases/tag/v9.4.0",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "albion-statistics-analysis-v9.4.0-linux-x64.tar.gz" }
              ]
            }
            """);
        var service = new LinuxReleaseUpdateService(client);

        var result = await service.CheckAsync(new Version(9, 3, 11));

        result.Status.Should().Be(
            LinuxReleaseUpdateStatus.Unavailable);
        result.ReleasePage.Should().BeNull();
    }

    [Test]
    public async Task CheckAsync_HttpFailure_IsUnavailable()
    {
        using var client = new HttpClient(
            new StatusHttpMessageHandler(
                HttpStatusCode.ServiceUnavailable));
        var service = new LinuxReleaseUpdateService(client);

        var result = await service.CheckAsync(new Version(9, 3, 11));

        result.Status.Should().Be(
            LinuxReleaseUpdateStatus.Unavailable);
        result.IsUpdateAvailable.Should().BeFalse();
        result.Message.Should().Contain("503");
    }

    [TestCase("9.3.11", "v9.3.11")]
    [TestCase("9.3.11+02e6801b", "v9.3.11")]
    [TestCase("v10.0.1", "v10.0.1")]
    [TestCase("10.0.6-linux.4", "v10.0.6-linux.4")]
    [TestCase("10.0.6-linux.10+abcdef", "v10.0.6-linux.10")]
    public void FooterVersion_Parse_IncludesLinuxRevisionWhenPresent(
        string informationalVersion,
        string expected)
    {
        var version = FooterVersionInfo.Parse(informationalVersion);

        version.DisplayText.Should().Be(expected);
    }

    [Test]
    public void FooterVersion_Parse_PreservesLinuxRevision()
    {
        var version = FooterVersionInfo.Parse("10.0.6-linux.4+abcdef");

        version.Version.Should().Be(new Version(10, 0, 6));
        version.LinuxRevision.Should().Be(4);
        version.DisplayText.Should().Be("v10.0.6-linux.4");
        version.FullDisplayTag.Should().Be("v10.0.6-linux.4");
    }

    [Test]
    public async Task CheckAsync_NewerLinuxRevisionSameUpstreamVersion_ReturnsUpdateAvailable()
    {
        using var client = CreateClient(
            """
            {
              "tag_name": "v10.0.6-linux.4",
              "html_url": "https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/tag/v10.0.6-linux.4",
              "body": "Added Linux one-click updater.",
              "draft": false,
              "prerelease": false,
              "assets": [
                {
                  "name": "albion-statistics-analysis-10.0.6-0.linux.4.x86_64.rpm",
                  "size": 88000000,
                  "browser_download_url": "https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/albion-statistics-analysis-10.0.6-0.linux.4.x86_64.rpm"
                },
                {
                  "name": "untrusted.rpm",
                  "size": 123,
                  "browser_download_url": "https://evil.example.com/untrusted.rpm"
                }
              ]
            }
            """);
        var service = new LinuxReleaseUpdateService(client);

        var result = await service.CheckAsync(new LinuxReleaseVersion(new Version(10, 0, 6), 3));

        result.Status.Should().Be(LinuxReleaseUpdateStatus.Available);
        result.IsUpdateAvailable.Should().BeTrue();
        result.LatestReleaseVersion.Should().Be(new LinuxReleaseVersion(new Version(10, 0, 6), 4));
        result.ReleaseNotes.Should().Be("Added Linux one-click updater.");
        result.SafeAssets.Should().ContainSingle(a => a.Name.EndsWith(".rpm", StringComparison.Ordinal));
    }

    [Test]
    public async Task CheckAsync_SameLinuxRevision_ReturnsCurrent()
    {
        using var client = CreateClient(
            """
            {
              "tag_name": "v10.0.6-linux.4",
              "html_url": "https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/tag/v10.0.6-linux.4",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "albion-statistics-analysis-10.0.6-0.linux.4.x86_64.rpm" }
              ]
            }
            """);
        var service = new LinuxReleaseUpdateService(client);

        var result = await service.CheckAsync(new LinuxReleaseVersion(new Version(10, 0, 6), 4));

        result.Status.Should().Be(LinuxReleaseUpdateStatus.Current);
        result.IsUpdateAvailable.Should().BeFalse();
    }

    [Test]
    public void LinuxSelfUpdateService_DetectsInstallMethodsAndSelectsMatchingAsset()
    {
        LinuxSelfUpdateService.DetectInstallMethod(
                appImageEnv: string.Empty,
                executablePath: "/usr/lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop",
                probeCommand: (cmd, _) => cmd == "rpm")
            .Should().Be(LinuxInstallMethod.Rpm);

        LinuxSelfUpdateService.DetectInstallMethod(
                appImageEnv: string.Empty,
                executablePath: "/usr/lib/albion-statistics-analysis/desktop/StatisticsAnalysisTool.LinuxDesktop",
                probeCommand: (cmd, _) => cmd == "dpkg")
            .Should().Be(LinuxInstallMethod.Deb);

        LinuxSelfUpdateService.DetectInstallMethod(
                appImageEnv: string.Empty,
                executablePath: "/usr/local/lib/albion-statistics-analysis/releases/v10.0.6-linux.3/desktop/StatisticsAnalysisTool.LinuxDesktop")
            .Should().Be(LinuxInstallMethod.Tarball);

        var assets = new[]
        {
            new LinuxReleaseAsset("albion-statistics-analysis-10.0.6-0.linux.4.x86_64.rpm", new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/a.rpm"), 100),
            new LinuxReleaseAsset("albion-statistics-analysis_10.0.6.linux.4_amd64.deb", new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/a.deb"), 100),
            new LinuxReleaseAsset("AlbionOnline-StatisticsAnalysis-v10.0.6-linux.4-x86_64.AppImage", new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/a.AppImage"), 100),
            new LinuxReleaseAsset("albion-statistics-analysis-v10.0.6-linux.4-linux-x64.tar.gz", new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/a.tar.gz"), 100),
        };

        LinuxSelfUpdateService.SelectAsset(LinuxInstallMethod.Rpm, assets)!.Name.Should().EndWith(".rpm");
        LinuxSelfUpdateService.SelectAsset(LinuxInstallMethod.Deb, assets)!.Name.Should().EndWith(".deb");
        LinuxSelfUpdateService.SelectAsset(LinuxInstallMethod.AppImage, assets)!.Name.Should().EndWith(".AppImage");
        LinuxSelfUpdateService.SelectAsset(LinuxInstallMethod.Tarball, assets)!.Name.Should().EndWith("-linux-x64.tar.gz");
        LinuxSelfUpdateService.SelectAsset(LinuxInstallMethod.Manual, assets).Should().BeNull();
    }

    [Test]
    public async Task LinuxSelfUpdateService_DownloadAndInstallAsync_RejectsSha256Mismatch()
    {
        var assetUrl = new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/pkg.rpm");
        var sumsUrl = new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/v10.0.6-linux.4/SHA256SUMS");
        var badHash = new string('0', 64);

        using var client = new HttpClient(new MapHttpMessageHandler(new Dictionary<Uri, string>
        {
            [assetUrl] = "tampered-rpm-bytes",
            [sumsUrl] = $"{badHash}  pkg.rpm\n"
        }));
        var updater = new LinuxSelfUpdateService(client);
        var update = new LinuxReleaseUpdateResult(
            LinuxReleaseUpdateStatus.Available,
            new Version(10, 0, 6),
            new Version(10, 0, 6),
            new Uri("https://github.com/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/tag/v10.0.6-linux.4"),
            "Update available",
            Assets:
            [
                new LinuxReleaseAsset("pkg.rpm", assetUrl, 18),
                new LinuxReleaseAsset("SHA256SUMS", sumsUrl, 80)
            ]);

        var outcome = await updater.DownloadAndInstallAsync(update, LinuxInstallMethod.Rpm);

        outcome.Succeeded.Should().BeFalse();
        outcome.ShouldRestartAndExit.Should().BeFalse();
        outcome.Message.Should().Contain("SHA-256 checksum mismatch");
    }

    private sealed class MapHttpMessageHandler(Dictionary<Uri, string> responses)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null && responses.TryGetValue(request.RequestUri, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static HttpClient CreateClient(string json)
    {
        return new HttpClient(new StubHttpMessageHandler(json))
        {
            BaseAddress = new Uri("https://api.github.com")
        };
    }

    private sealed class StubHttpMessageHandler(string json)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            request.RequestUri.Should().Be(
                new Uri(LinuxReleaseUpdateService.LatestReleaseApiUrl));
            request.Headers.UserAgent.Should().NotBeEmpty();
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        json,
                        Encoding.UTF8,
                        "application/json")
                });
        }
    }

    private sealed class StatusHttpMessageHandler(HttpStatusCode statusCode)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                new HttpResponseMessage(statusCode));
        }
    }
}
