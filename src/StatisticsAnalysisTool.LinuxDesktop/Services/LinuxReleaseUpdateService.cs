using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxReleaseUpdateStatus
{
    Current,
    Available,
    Unavailable
}

internal sealed record LinuxReleaseUpdateResult(
    LinuxReleaseUpdateStatus Status,
    Version CurrentVersion,
    Version? ReleaseVersion,
    Uri? ReleasePage,
    string Message)
{
    public bool IsUpdateAvailable =>
        Status == LinuxReleaseUpdateStatus.Available;
}

internal sealed record FooterVersionInfo(
    Version Version,
    string DisplayText)
{
    public static FooterVersionInfo Current
    {
        get
        {
            var assembly = typeof(FooterVersionInfo).Assembly;
            var informationalVersion = assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            return Parse(informationalVersion);
        }
    }

    internal static FooterVersionInfo Parse(string? informationalVersion)
    {
        var value = informationalVersion?
            .Split('+', 2, StringSplitOptions.TrimEntries)[0]
            .Trim()
            .TrimStart('v', 'V');
        var version = System.Version.TryParse(value, out var parsed)
            ? parsed
            : new Version(0, 0, 0);
        var displayVersion = version.Revision >= 0
            ? version.ToString(4)
            : version.Build >= 0
                ? version.ToString(3)
                : version.ToString(2);
        return new FooterVersionInfo(
            version,
            $"v{displayVersion}");
    }
}

internal sealed class LinuxReleaseUpdateService
{
    internal const string LatestReleaseApiUrl =
        "https://api.github.com/repos/rayan6ms/"
        + "AlbionOnline-StatisticsAnalysis-Linux/releases/latest";
    internal const string ReleasesPageUrl =
        "https://github.com/rayan6ms/"
        + "AlbionOnline-StatisticsAnalysis-Linux/releases";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public LinuxReleaseUpdateService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<LinuxReleaseUpdateResult> CheckAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                LatestReleaseApiUrl);
            request.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue(
                    "application/vnd.github+json"));
            request.Headers.UserAgent.ParseAdd(
                "AlbionStatisticsAnalysis-Linux/1.0");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

            using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Unavailable(
                    currentVersion,
                    $"Update check returned HTTP "
                    + $"{(int) response.StatusCode}.");
            }

            await using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            var release = await JsonSerializer
                .DeserializeAsync<GitHubReleaseResponse>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                .ConfigureAwait(false);
            if (release is null
                || release.Draft
                || release.Prerelease
                || !TryParseReleaseVersion(
                    release.TagName,
                    out var releaseVersion)
                || !TryGetTrustedReleasePage(
                    release.HtmlUrl,
                    out var releasePage))
            {
                return Unavailable(
                    currentVersion,
                    "The latest release metadata was not usable.");
            }

            var hasLinuxAsset = release.Assets?.Any(x =>
                x.Name is { } name
                && (name.EndsWith("-linux-x64.tar.gz", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase)))
                == true;
            if (releaseVersion <= currentVersion || !hasLinuxAsset)
            {
                return new LinuxReleaseUpdateResult(
                    LinuxReleaseUpdateStatus.Current,
                    currentVersion,
                    releaseVersion,
                    releasePage,
                    hasLinuxAsset
                        ? "This Linux build is current."
                        : "The latest upstream release has no Linux bundle.");
            }

            return new LinuxReleaseUpdateResult(
                LinuxReleaseUpdateStatus.Available,
                currentVersion,
                releaseVersion,
                releasePage,
                $"Linux update {releaseVersion} is available.");
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            return Unavailable(currentVersion, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException
                                       or IOException
                                       or JsonException
                                       or NotSupportedException)
        {
            return Unavailable(currentVersion, ex.Message);
        }
    }

    private static LinuxReleaseUpdateResult Unavailable(
        Version currentVersion,
        string message)
    {
        return new LinuxReleaseUpdateResult(
            LinuxReleaseUpdateStatus.Unavailable,
            currentVersion,
            null,
            null,
            message);
    }

    private static bool TryParseReleaseVersion(
        string? tagName,
        out Version version)
    {
        var normalized = tagName?
            .Trim()
            .TrimStart('v', 'V')
            .Split('-', 2, StringSplitOptions.TrimEntries)[0];
        return Version.TryParse(normalized, out version!);
    }

    private static bool TryGetTrustedReleasePage(
        string? value,
        out Uri? releasePage)
    {
        releasePage = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(
                uri.Host,
                "github.com",
                StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith(
                "/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        releasePage = uri;
        return true;
    }

    private sealed class GitHubReleaseResponse
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; init; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; init; }

        [JsonPropertyName("draft")]
        public bool Draft { get; init; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; init; }

        [JsonPropertyName("assets")]
        public IReadOnlyList<GitHubReleaseAsset>? Assets { get; init; }
    }

    private sealed class GitHubReleaseAsset
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }
}
