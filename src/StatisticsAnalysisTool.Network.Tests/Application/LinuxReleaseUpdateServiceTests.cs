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
    public void FooterVersion_Parse_UsesWindowsDisplayShape(
        string informationalVersion,
        string expected)
    {
        var version = FooterVersionInfo.Parse(informationalVersion);

        version.DisplayText.Should().Be(expected);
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
