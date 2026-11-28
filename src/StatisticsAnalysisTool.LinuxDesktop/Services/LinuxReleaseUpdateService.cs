using System.Globalization;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal enum LinuxReleaseUpdateStatus
{
    Current,
    Available,
    Unavailable
}

internal sealed record LinuxReleaseAsset(
    string Name,
    Uri DownloadUrl,
    long SizeBytes);

internal sealed partial record LinuxReleaseVersion(
    Version BaseVersion,
    int LinuxRevision) : IComparable<LinuxReleaseVersion>
{
    [GeneratedRegex(@"^linux\.(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinuxRevisionPattern();

    public string DisplayTag
    {
        get
        {
            var baseText = FormatBaseVersion(BaseVersion);
            return LinuxRevision > 0
                ? $"v{baseText}-linux.{LinuxRevision}"
                : $"v{baseText}";
        }
    }

    public int CompareTo(LinuxReleaseVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var baseCmp = Normalize(BaseVersion).CompareTo(Normalize(other.BaseVersion));
        return baseCmp != 0
            ? baseCmp
            : LinuxRevision.CompareTo(other.LinuxRevision);
    }

    public static bool operator >(LinuxReleaseVersion left, LinuxReleaseVersion right) =>
        left.CompareTo(right) > 0;

    public static bool operator <(LinuxReleaseVersion left, LinuxReleaseVersion right) =>
        left.CompareTo(right) < 0;

    public static bool operator >=(LinuxReleaseVersion left, LinuxReleaseVersion right) =>
        left.CompareTo(right) >= 0;

    public static bool operator <=(LinuxReleaseVersion left, LinuxReleaseVersion right) =>
        left.CompareTo(right) <= 0;

    internal static bool TryParse(string? raw, out LinuxReleaseVersion version)
    {
        version = new LinuxReleaseVersion(new Version(0, 0, 0), 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var withoutMetadata = raw
            .Split('+', 2, StringSplitOptions.TrimEntries)[0]
            .Trim()
            .TrimStart('v', 'V');
        var dashParts = withoutMetadata.Split('-', 2, StringSplitOptions.TrimEntries);
        if (!Version.TryParse(dashParts[0], out var baseVersion))
        {
            return false;
        }

        var linuxRev = 0;
        if (dashParts.Length == 2 && !string.IsNullOrWhiteSpace(dashParts[1]))
        {
            var match = LinuxRevisionPattern().Match(dashParts[1]);
            if (match.Success
                && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedRev))
            {
                linuxRev = parsedRev;
            }
        }

        version = new LinuxReleaseVersion(baseVersion, linuxRev);
        return true;
    }

    internal static string FormatBaseVersion(Version version) =>
        version.Revision >= 0
            ? version.ToString(4)
            : version.Build >= 0
                ? version.ToString(3)
                : version.ToString(2);

    private static Version Normalize(Version v) =>
        new(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));
}

internal sealed record LinuxReleaseUpdateResult(
    LinuxReleaseUpdateStatus Status,
    Version CurrentVersion,
    Version? ReleaseVersion,
    Uri? ReleasePage,
    string Message,
    LinuxReleaseVersion? CurrentReleaseVersion = null,
    LinuxReleaseVersion? LatestReleaseVersion = null,
    string? ReleaseTag = null,
    string? ReleaseNotes = null,
    IReadOnlyList<LinuxReleaseAsset>? Assets = null)
{
    public bool IsUpdateAvailable =>
        Status == LinuxReleaseUpdateStatus.Available;

    public IReadOnlyList<LinuxReleaseAsset> SafeAssets =>
        Assets ?? [];
}

internal sealed record FooterVersionInfo(
    Version Version,
    string DisplayText,
    int LinuxRevision = 0)
{
    public LinuxReleaseVersion ReleaseVersion => new(Version, LinuxRevision);

    public string FullDisplayTag => ReleaseVersion.DisplayTag;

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
        if (LinuxReleaseVersion.TryParse(informationalVersion, out var parsed))
        {
            return new FooterVersionInfo(
                parsed.BaseVersion,
                $"v{LinuxReleaseVersion.FormatBaseVersion(parsed.BaseVersion)}",
                parsed.LinuxRevision);
        }

        var fallback = new Version(0, 0, 0);
        return new FooterVersionInfo(fallback, $"v{fallback.ToString(3)}", 0);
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

    public Task<LinuxReleaseUpdateResult> CheckAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        return CheckAsync(new LinuxReleaseVersion(currentVersion, 0), cancellationToken);
    }

    public async Task<LinuxReleaseUpdateResult> CheckAsync(
        LinuxReleaseVersion currentVersion,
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
                || !LinuxReleaseVersion.TryParse(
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

            var rawAssets = release.Assets ?? [];
            var hasLinuxAsset = rawAssets.Any(x =>
                x.Name is { } name
                && IsLinuxPackageAssetName(name));

            var trustedAssets = new List<LinuxReleaseAsset>();
            foreach (var asset in rawAssets)
            {
                if (!string.IsNullOrWhiteSpace(asset.Name)
                    && TryGetTrustedAssetDownloadUri(asset.BrowserDownloadUrl, out var downloadUri)
                    && downloadUri is not null)
                {
                    trustedAssets.Add(new LinuxReleaseAsset(
                        asset.Name.Trim(),
                        downloadUri,
                        Math.Max(0L, asset.Size)));
                }
            }

            if (releaseVersion <= currentVersion || !hasLinuxAsset)
            {
                return new LinuxReleaseUpdateResult(
                    LinuxReleaseUpdateStatus.Current,
                    currentVersion.BaseVersion,
                    releaseVersion.BaseVersion,
                    releasePage,
                    hasLinuxAsset
                        ? $"This Linux build ({currentVersion.DisplayTag}) is up to date."
                        : "The latest upstream release has no Linux bundle.",
                    CurrentReleaseVersion: currentVersion,
                    LatestReleaseVersion: releaseVersion,
                    ReleaseTag: release.TagName?.Trim(),
                    ReleaseNotes: release.Body,
                    Assets: trustedAssets);
            }

            return new LinuxReleaseUpdateResult(
                LinuxReleaseUpdateStatus.Available,
                currentVersion.BaseVersion,
                releaseVersion.BaseVersion,
                releasePage,
                $"Linux update {releaseVersion.DisplayTag} is available.",
                CurrentReleaseVersion: currentVersion,
                LatestReleaseVersion: releaseVersion,
                ReleaseTag: release.TagName?.Trim() ?? releaseVersion.DisplayTag,
                ReleaseNotes: release.Body,
                Assets: trustedAssets);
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

    internal static bool IsLinuxPackageAssetName(string name) =>
        name.EndsWith("-linux-x64.tar.gz", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase);

    internal static bool TryGetTrustedAssetDownloadUri(
        string? value,
        out Uri? downloadUri)
    {
        downloadUri = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(
                uri.Host,
                "github.com",
                StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith(
                "/rayan6ms/AlbionOnline-StatisticsAnalysis-Linux/releases/download/",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        downloadUri = uri;
        return true;
    }

    private static LinuxReleaseUpdateResult Unavailable(
        LinuxReleaseVersion currentVersion,
        string message)
    {
        return new LinuxReleaseUpdateResult(
            LinuxReleaseUpdateStatus.Unavailable,
            currentVersion.BaseVersion,
            null,
            null,
            message,
            CurrentReleaseVersion: currentVersion);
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

        [JsonPropertyName("body")]
        public string? Body { get; init; }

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

        [JsonPropertyName("size")]
        public long Size { get; init; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; init; }
    }
}
