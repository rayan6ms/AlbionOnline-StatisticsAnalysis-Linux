using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class UpdateDialogWindow : Window
{
    private readonly LinuxReleaseUpdateResult? _update;
    private readonly LinuxSelfUpdateService? _selfUpdateService;
    private readonly LinuxInstallMethod _installMethod;
    private CancellationTokenSource? _updateCts;
    private bool _isUpdating;

    public UpdateDialogWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
    }

    internal UpdateDialogWindow(
        LinuxReleaseUpdateResult update,
        FooterVersionInfo currentVersion,
        HttpClient httpClient,
        LinuxInstallMethod? installMethodOverride = null) : this()
    {
        _update = update ?? throw new ArgumentNullException(nameof(update));
        _selfUpdateService = new LinuxSelfUpdateService(httpClient);
        _installMethod = installMethodOverride ?? LinuxSelfUpdateService.DetectInstallMethod();

        var currentTag = currentVersion.FullDisplayTag;
        var nextTag = update.LatestReleaseVersion?.DisplayTag
                      ?? update.ReleaseTag
                      ?? (update.ReleaseVersion is not null ? $"v{LinuxReleaseVersion.FormatBaseVersion(update.ReleaseVersion)}" : "latest");
        VersionSummaryText.Text = $"{currentTag}  →  {nextTag}";
        InstallMethodText.Text = $"Detected install: {LinuxSelfUpdateService.DescribeInstallMethod(_installMethod)}";

        var matchedAsset = LinuxSelfUpdateService.SelectAsset(_installMethod, update.SafeAssets);
        if (matchedAsset is not null)
        {
            AssetSizeBadgeText.Text = matchedAsset.SizeBytes > 0
                ? $"{matchedAsset.SizeBytes / (1024.0 * 1024.0):F1} MB"
                : Path.GetExtension(matchedAsset.Name);
            StatusText.Text = $"Ready to download and install {matchedAsset.Name} (SHA-256 verified).";
            UpdateNowButton.IsEnabled = true;
            UpdateNowButton.IsVisible = true;
        }
        else
        {
            AssetSizeBadgeText.Text = "Manual";
            StatusText.Text = _installMethod == LinuxInstallMethod.Manual
                ? "Automatic update is available for .rpm, .deb, .AppImage, and tarball installs. Open the release page to download manually."
                : $"No matching {LinuxSelfUpdateService.DescribeInstallMethod(_installMethod)} asset was attached to this release yet.";
            UpdateNowButton.IsEnabled = false;
            UpdateNowButton.IsVisible = false;
        }

        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(update.ReleaseNotes)
            ? update.Message
            : update.ReleaseNotes.Trim();
    }

    public bool UpdateSucceededAndShouldRestart { get; private set; }
    internal LinuxInstallMethod DetectedInstallMethod => _installMethod;

    protected override void OnClosed(EventArgs e)
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = null;
        base.OnClosed(e);
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private async void UpdateNowButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isUpdating || _update is null || _selfUpdateService is null)
        {
            return;
        }

        _isUpdating = true;
        UpdateNowButton.IsEnabled = false;
        LaterButton.Content = "Cancel";
        DownloadProgressBar.IsVisible = true;
        DownloadProgressBar.IsIndeterminate = true;
        StatusText.Text = "Starting update download…";

        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var progress = new Progress<LinuxUpdateProgress>(updateProgress =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                StatusText.Text = updateProgress.Status;
                if (updateProgress.Fraction is { } fraction)
                {
                    DownloadProgressBar.IsIndeterminate = false;
                    DownloadProgressBar.Value = Math.Clamp(fraction * 100.0, 0.0, 100.0);
                }
                else
                {
                    DownloadProgressBar.IsIndeterminate = true;
                }
            });
        });

        try
        {
            var outcome = await _selfUpdateService
                .DownloadAndInstallAsync(_update, _installMethod, progress, _updateCts.Token)
                .ConfigureAwait(true);
            StatusText.Text = outcome.Message;
            if (outcome.Succeeded && outcome.ShouldRestartAndExit)
            {
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = 100;
                UpdateSucceededAndShouldRestart = true;
                Close(true);
                return;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Update failed: {ex.Message}";
        }
        finally
        {
            _isUpdating = false;
            DownloadProgressBar.IsVisible = false;
            DownloadProgressBar.IsIndeterminate = false;
            LaterButton.Content = "Later";
            UpdateNowButton.IsEnabled = true;
        }
    }

    private void OpenReleasePageButton_Click(object? sender, RoutedEventArgs e)
    {
        var uri = _update?.ReleasePage ?? new Uri(LinuxReleaseUpdateService.ReleasesPageUrl);
        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not open browser: {ex.Message}";
            }
        }
    }

    private void LaterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isUpdating)
        {
            _updateCts?.Cancel();
            return;
        }

        Close(false);
    }
}
