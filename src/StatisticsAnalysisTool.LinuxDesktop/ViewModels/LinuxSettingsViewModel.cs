using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using StatisticsAnalysisTool.ApplicationCore.Settings;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record LinuxCaptureModeOption(
    LinuxCaptureSetupMode Mode,
    string Name);

internal sealed record SettingsServerTypeOption(
    CurrentServerType ServerType,
    string Name);

internal sealed record SettingsIntChoice(
    int Value,
    string Name);

internal sealed record SettingsSoundOption(
    string Identifier,
    string DisplayName,
    string? FilePath)
{
    public bool IsPlayable => !string.IsNullOrWhiteSpace(FilePath);
}

internal sealed class SettingsNotificationOption : INotifyPropertyChanged
{
    private bool _isChecked;

    public SettingsNotificationOption(string key, string name, bool isChecked)
    {
        Key = key;
        Name = name;
        _isChecked = isChecked;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; }
    public string Name { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }
}

internal sealed class LinuxSettingsViewModel : INotifyPropertyChanged
{
    private readonly DashboardTranslations _translations;
    private readonly string _defaultBackupDirectory;
    private readonly Func<string, double, AlertSoundPlaybackStatus> _soundPlayer;
    private FirstStartGuideLanguageOption _selectedLanguage;
    private FirstStartGuideServerOption _selectedServer;
    private SettingsServerTypeOption _selectedServerType;
    private LinuxCaptureModeOption _selectedCaptureMode;
    private string _mainGameFolderPath;
    private string _proxyUrlWithPort;
    private bool _isSuggestPreReleaseUpdatesActive;
    private string _anotherAppToStartPath;
    private bool _isStartWithWindowsActive;
    private bool _isStartInSystemTrayActive;
    private bool _isMinimizeToSystemTrayActive;
    private bool _isOpenWithGameActive;
    private bool _isHideWithGameActive;
    private bool _isStartTrackingWithGameActive;
    private bool _isStopTrackingWithGameActive;
    private string _albionDataProjectBaseUrlWest;
    private string _albionDataProjectBaseUrlEast;
    private string _albionDataProjectBaseUrlEurope;
    private string _packetFilter;
    private string _mainTrackingCharacterName;
    private string _playerSelectionWithSameNameInDbText;
    private SettingsSoundOption _selectedAlertSound;
    private double _alertSoundVolumePercentage;
    private SettingsSoundOption _selectedDeathAlertSound;
    private double _deathAlertSoundVolumePercentage;
    private string _debugConsoleFilter;
    private bool _isOpenDebugConsoleWhenStartingTheToolChecked;
    private SettingsIntChoice _selectedBackupInterval;
    private SettingsIntChoice _selectedMaximumNumberOfBackups;
    private string _backupStorageDirectoryPath;
    private bool _isBackupNowEnabled = true;
    private string _message = string.Empty;
    private bool _isError;
    private bool _isBusy;

    public LinuxSettingsViewModel(
        DashboardTranslations translations,
        DashboardSettings settings,
        string? fixture = null,
        string? defaultBackupDirectory = null,
        Func<string, AlertSoundPlaybackStatus>? soundPlayer = null)
    {
        _translations = translations;
        _defaultBackupDirectory = string.IsNullOrWhiteSpace(defaultBackupDirectory)
            ? LinuxDesktopPaths.GetBackupsDirectory()
            : Path.GetFullPath(defaultBackupDirectory);
        _soundPlayer = soundPlayer is not null
            ? (path, _) => soundPlayer(path)
            : (path, volume) => new LinuxAlertSoundPlayer(path, volumePercentage: volume).Play();

        LanguageOptions = CreateLanguageOptions(translations);
        _selectedLanguage = LanguageOptions.FirstOrDefault(x =>
                                string.Equals(
                                    x.CultureName,
                                    settings.CurrentCultureIetfLanguageTag,
                                    StringComparison.OrdinalIgnoreCase))
                            ?? LanguageOptions.First(x =>
                                string.Equals(
                                    x.CultureName,
                                    "en-US",
                                    StringComparison.OrdinalIgnoreCase));
        ServerOptions = CreateServerOptions(translations);
        _selectedServer = ServerOptions.FirstOrDefault(x =>
                              x.Server
                              == settings.StartupUserDataServerLocation)
                          ?? ServerOptions.Single(x =>
                              x.Server
                              == AlbionServerLocation.Europe);
        ServerTypeOptions =
        [
            new(CurrentServerType.Live, "Live"),
            new(CurrentServerType.Staging, "Staging"),
            new(CurrentServerType.Playground, "Playground")
        ];
        _selectedServerType = ServerTypeOptions.FirstOrDefault(x => x.ServerType == settings.ServerType)
                              ?? ServerTypeOptions[0];

        CaptureModeOptions =
        [
            new(
                LinuxCaptureSetupMode.ManagedService,
                "Managed capture service"),
            new(
                LinuxCaptureSetupMode.ManualHelper,
                "Manual capture helper")
        ];
        _selectedCaptureMode = CaptureModeOptions.Single(x =>
            x.Mode == NormalizeCaptureMode(
                settings.LinuxCaptureSetupMode));
        NavigationOptions = CreateNavigationOptions(
            translations,
            settings);
        NotificationOptions =
        [
            new("trade", translations.TradeLabel, settings.IsNotificationFilterTradeActive),
            new("tracking-status", translations.TrackingStatus, settings.IsNotificationTrackingStatusActive)
        ];

        _mainGameFolderPath = settings.MainGameFolderPath;
        _proxyUrlWithPort = settings.ProxyUrlWithPort ?? string.Empty;
        _isSuggestPreReleaseUpdatesActive = settings.IsSuggestPreReleaseUpdatesActive;
        _anotherAppToStartPath = settings.AnotherAppToStartPath ?? string.Empty;
        _isStartWithWindowsActive = settings.IsStartWithWindowsActive;
        _isStartInSystemTrayActive = settings.IsStartInSystemTrayActive;
        _isMinimizeToSystemTrayActive = settings.IsMinimizeToSystemTrayActive;
        _isOpenWithGameActive = settings.IsOpenWithGameActive;
        _isHideWithGameActive = settings.IsHideWithGameActive;
        _isStartTrackingWithGameActive = settings.IsStartTrackingWithGameActive;
        _isStopTrackingWithGameActive = settings.IsStopTrackingWithGameActive;
        _albionDataProjectBaseUrlWest = settings.AlbionDataProjectBaseUrlWest ?? string.Empty;
        _albionDataProjectBaseUrlEast = settings.AlbionDataProjectBaseUrlEast ?? string.Empty;
        _albionDataProjectBaseUrlEurope = settings.AlbionDataProjectBaseUrlEurope ?? string.Empty;
        _packetFilter = string.IsNullOrWhiteSpace(settings.PacketFilter)
            ? CurrentSettingsObject.DefaultPacketFilter
            : settings.PacketFilter;
        _mainTrackingCharacterName = settings.MainTrackingCharacterName ?? string.Empty;
        _playerSelectionWithSameNameInDbText = settings.ExactMatchPlayerNamesLineNumber.ToString(CultureInfo.InvariantCulture);

        AlertSoundOptions = DiscoverAlertSounds(translations);
        _selectedAlertSound = AlertSoundOptions.FirstOrDefault(x =>
                                  string.Equals(x.Identifier, settings.SelectedAlertSound, StringComparison.OrdinalIgnoreCase))
                              ?? AlertSoundOptions[0];
        _alertSoundVolumePercentage = Math.Clamp(settings.AlertSoundVolumePercentage, 0d, 100d);

        DeathAlertSoundOptions = DiscoverAlertSounds(translations);
        _selectedDeathAlertSound = DeathAlertSoundOptions.FirstOrDefault(x =>
                                       string.Equals(x.Identifier, settings.SelectedDeathAlertSound, StringComparison.OrdinalIgnoreCase))
                                   ?? DeathAlertSoundOptions[0];
        _deathAlertSoundVolumePercentage = Math.Clamp(settings.DeathAlertSoundVolumePercentage, 0d, 100d);

        _debugConsoleFilter = settings.DebugConsoleFilter ?? string.Empty;
        _isOpenDebugConsoleWhenStartingTheToolChecked = settings.IsOpenDebugConsoleWhenStartingTheToolChecked;

        BackupIntervalOptions =
        [
            new(0, translations.NoneLabel),
            new(1, "1d"),
            new(2, "2d"),
            new(7, "7d"),
            new(14, "14d"),
            new(30, "30d")
        ];
        _selectedBackupInterval = BackupIntervalOptions.FirstOrDefault(x => x.Value == settings.BackupIntervalByDays)
                                  ?? BackupIntervalOptions[1];

        MaximumNumberOfBackupsOptions =
        [
            new(1, "1"),
            new(2, "2"),
            new(3, "3"),
            new(5, "5"),
            new(10, "10"),
            new(20, "20")
        ];
        _selectedMaximumNumberOfBackups = MaximumNumberOfBackupsOptions.FirstOrDefault(x => x.Value == settings.MaximumNumberOfBackups)
                                           ?? MaximumNumberOfBackupsOptions[4];

        _backupStorageDirectoryPath = string.IsNullOrWhiteSpace(settings.BackupStorageDirectoryPath)
            ? _defaultBackupDirectory
            : settings.BackupStorageDirectoryPath;

        ResetPacketFilterCommand = new DelegateCommand(ResetPacketFilter);
        ResetPlayerSelectionLineNumberCommand = new DelegateCommand(ResetPlayerSelectionLineNumber);
        ResetBackupStorageDirectoryCommand = new DelegateCommand(ResetBackupStorageDirectory);
        PreviewAlertSoundCommand = new DelegateCommand(() => PreviewSound(SelectedAlertSound, AlertSoundVolumePercentage));
        PreviewDeathAlertSoundCommand = new DelegateCommand(() => PreviewSound(SelectedDeathAlertSound, DeathAlertSoundVolumePercentage));

        ApplyFixture(fixture);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations => _translations;
    public ObservableCollection<FirstStartGuideLanguageOption> LanguageOptions { get; }
    public ObservableCollection<FirstStartGuideServerOption> ServerOptions { get; }
    public IReadOnlyList<SettingsServerTypeOption> ServerTypeOptions { get; }
    public IReadOnlyList<LinuxCaptureModeOption> CaptureModeOptions { get; }
    public ObservableCollection<FirstStartGuideNavigationOption> NavigationOptions { get; }
    public ObservableCollection<SettingsNotificationOption> NotificationOptions { get; }
    public IReadOnlyList<SettingsSoundOption> AlertSoundOptions { get; }
    public IReadOnlyList<SettingsSoundOption> DeathAlertSoundOptions { get; }
    public IReadOnlyList<SettingsIntChoice> BackupIntervalOptions { get; }
    public IReadOnlyList<SettingsIntChoice> MaximumNumberOfBackupsOptions { get; }

    public ICommand ResetPacketFilterCommand { get; }
    public ICommand ResetPlayerSelectionLineNumberCommand { get; }
    public ICommand ResetBackupStorageDirectoryCommand { get; }
    public ICommand PreviewAlertSoundCommand { get; }
    public ICommand PreviewDeathAlertSoundCommand { get; }

    public FirstStartGuideLanguageOption SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedLanguage, value);
            }
        }
    }

    public FirstStartGuideServerOption SelectedServer
    {
        get => _selectedServer;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedServer, value);
            }
        }
    }

    public SettingsServerTypeOption SelectedServerType
    {
        get => _selectedServerType;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedServerType, value);
            }
        }
    }

    public LinuxCaptureModeOption SelectedCaptureMode
    {
        get => _selectedCaptureMode;
        set
        {
            if (value is not null
                && SetField(ref _selectedCaptureMode, value))
            {
                Message = string.Empty;
                OnPropertyChanged(nameof(CaptureSetupInstruction));
            }
        }
    }

    public string MainGameFolderPath
    {
        get => _mainGameFolderPath;
        set => SetField(
            ref _mainGameFolderPath,
            value?.Trim() ?? string.Empty);
    }

    public string ProxyUrlWithPort
    {
        get => _proxyUrlWithPort;
        set => SetField(ref _proxyUrlWithPort, value?.Trim() ?? string.Empty);
    }

    public bool IsSuggestPreReleaseUpdatesActive
    {
        get => _isSuggestPreReleaseUpdatesActive;
        set => SetField(ref _isSuggestPreReleaseUpdatesActive, value);
    }

    public string AnotherAppToStartPath
    {
        get => _anotherAppToStartPath;
        set => SetField(ref _anotherAppToStartPath, value?.Trim() ?? string.Empty);
    }

    public bool IsStartWithWindowsActive
    {
        get => _isStartWithWindowsActive;
        set => SetField(ref _isStartWithWindowsActive, value);
    }

    public bool IsStartInSystemTrayActive
    {
        get => _isStartInSystemTrayActive;
        set => SetField(ref _isStartInSystemTrayActive, value);
    }

    public bool IsMinimizeToSystemTrayActive
    {
        get => _isMinimizeToSystemTrayActive;
        set => SetField(ref _isMinimizeToSystemTrayActive, value);
    }

    public bool IsOpenWithGameActive
    {
        get => _isOpenWithGameActive;
        set => SetField(ref _isOpenWithGameActive, value);
    }

    public bool IsHideWithGameActive
    {
        get => _isHideWithGameActive;
        set => SetField(ref _isHideWithGameActive, value);
    }

    public bool IsStartTrackingWithGameActive
    {
        get => _isStartTrackingWithGameActive;
        set => SetField(ref _isStartTrackingWithGameActive, value);
    }

    public bool IsStopTrackingWithGameActive
    {
        get => _isStopTrackingWithGameActive;
        set => SetField(ref _isStopTrackingWithGameActive, value);
    }

    public string AlbionDataProjectBaseUrlWest
    {
        get => _albionDataProjectBaseUrlWest;
        set => SetField(ref _albionDataProjectBaseUrlWest, value?.Trim() ?? string.Empty);
    }

    public string AlbionDataProjectBaseUrlEast
    {
        get => _albionDataProjectBaseUrlEast;
        set => SetField(ref _albionDataProjectBaseUrlEast, value?.Trim() ?? string.Empty);
    }

    public string AlbionDataProjectBaseUrlEurope
    {
        get => _albionDataProjectBaseUrlEurope;
        set => SetField(ref _albionDataProjectBaseUrlEurope, value?.Trim() ?? string.Empty);
    }

    public string PacketFilter
    {
        get => _packetFilter;
        set => SetField(ref _packetFilter, value ?? string.Empty);
    }

    public string MainTrackingCharacterName
    {
        get => _mainTrackingCharacterName;
        set => SetField(ref _mainTrackingCharacterName, value?.Trim() ?? string.Empty);
    }

    public string PlayerSelectionWithSameNameInDbText
    {
        get => _playerSelectionWithSameNameInDbText;
        set => SetField(ref _playerSelectionWithSameNameInDbText, value?.Trim() ?? string.Empty);
    }

    public SettingsSoundOption SelectedAlertSound
    {
        get => _selectedAlertSound;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedAlertSound, value);
            }
        }
    }

    public double AlertSoundVolumePercentage
    {
        get => _alertSoundVolumePercentage;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0d, 100d));
            if (SetField(ref _alertSoundVolumePercentage, clamped))
            {
                OnPropertyChanged(nameof(AlertSoundVolumeText));
            }
        }
    }

    public string AlertSoundVolumeText => $"{AlertSoundVolumePercentage:N0}%";

    public SettingsSoundOption SelectedDeathAlertSound
    {
        get => _selectedDeathAlertSound;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedDeathAlertSound, value);
            }
        }
    }

    public double DeathAlertSoundVolumePercentage
    {
        get => _deathAlertSoundVolumePercentage;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0d, 100d));
            if (SetField(ref _deathAlertSoundVolumePercentage, clamped))
            {
                OnPropertyChanged(nameof(DeathAlertSoundVolumeText));
            }
        }
    }

    public string DeathAlertSoundVolumeText => $"{DeathAlertSoundVolumePercentage:N0}%";

    public string DebugConsoleFilter
    {
        get => _debugConsoleFilter;
        set => SetField(ref _debugConsoleFilter, value ?? string.Empty);
    }

    public bool IsOpenDebugConsoleWhenStartingTheToolChecked
    {
        get => _isOpenDebugConsoleWhenStartingTheToolChecked;
        set => SetField(ref _isOpenDebugConsoleWhenStartingTheToolChecked, value);
    }

    public SettingsIntChoice SelectedBackupInterval
    {
        get => _selectedBackupInterval;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedBackupInterval, value);
            }
        }
    }

    public SettingsIntChoice SelectedMaximumNumberOfBackups
    {
        get => _selectedMaximumNumberOfBackups;
        set
        {
            if (value is not null)
            {
                SetField(ref _selectedMaximumNumberOfBackups, value);
            }
        }
    }

    public string BackupStorageDirectoryPath
    {
        get => _backupStorageDirectoryPath;
        set => SetField(ref _backupStorageDirectoryPath, value?.Trim() ?? string.Empty);
    }

    public bool IsBackupNowEnabled
    {
        get => _isBackupNowEnabled;
        private set => SetField(ref _isBackupNowEnabled, value);
    }

    public string LanguageLabel =>
        $"{Translations.Language} ({Translations.RestartRequired})";

    public string RestartRequiredParenthesized =>
        $"({Translations.ChangeRequiresAToolRestart})";

    public string CaptureSetupInstruction =>
        SelectedCaptureMode.Mode == LinuxCaptureSetupMode.ManagedService
            ? "The installed per-user systemd service starts the narrowly "
              + "privileged capture helper automatically."
            : "The desktop will wait for an explicitly started IPC capture "
              + "helper and will not start the managed service.";

    public string Message
    {
        get => _message;
        private set
        {
            if (SetField(ref _message, value))
            {
                OnPropertyChanged(nameof(HasMessage));
                OnPropertyChanged(nameof(IsSuccess));
            }
        }
    }

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    public bool IsError
    {
        get => _isError;
        private set
        {
            if (SetField(ref _isError, value))
            {
                OnPropertyChanged(nameof(IsSuccess));
            }
        }
    }

    public bool IsSuccess => HasMessage && !IsError;

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetField(ref _isBusy, value);
    }

    public void ResetPacketFilter()
    {
        PacketFilter = CurrentSettingsObject.DefaultPacketFilter;
    }

    public void ResetPlayerSelectionLineNumber()
    {
        PlayerSelectionWithSameNameInDbText = "0";
    }

    public void ResetBackupStorageDirectory()
    {
        BackupStorageDirectoryPath = _defaultBackupDirectory;
    }

    public AlertSoundPlaybackStatus PreviewSound(SettingsSoundOption? option, double volumePercentage = 100d)
    {
        if (option is null || string.IsNullOrWhiteSpace(option.FilePath))
        {
            return AlertSoundPlaybackStatus.NotRequested;
        }

        var status = _soundPlayer(option.FilePath, volumePercentage);
        if (status == AlertSoundPlaybackStatus.Played)
        {
            CompleteOperation($"Played {option.DisplayName}.");
        }
        else if (status == AlertSoundPlaybackStatus.MissingAsset)
        {
            FailOperation($"Sound file missing: {option.DisplayName}");
        }
        else if (status == AlertSoundPlaybackStatus.NoSupportedPlayer)
        {
            FailOperation("No Linux audio player (pw-play, paplay, or aplay) is available.");
        }

        return status;
    }

    public bool CreateBackupNow(string sourceDataDirectory, out string? createdArchivePath)
    {
        createdArchivePath = null;
        var destinationDir = string.IsNullOrWhiteSpace(BackupStorageDirectoryPath)
            ? _defaultBackupDirectory
            : Path.GetFullPath(BackupStorageDirectoryPath);
        var maxBackups = SelectedMaximumNumberOfBackups.Value;

        IsBackupNowEnabled = false;
        try
        {
            var archivePath = CreateBackupArchiveCore(sourceDataDirectory, destinationDir, maxBackups);
            createdArchivePath = archivePath;
            CompleteOperation($"Backup created: {Path.GetFileName(archivePath)}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FailOperation($"Backup failed: {ex.Message}");
            return false;
        }
        finally
        {
            IsBackupNowEnabled = true;
        }
    }

    public async Task<string?> CreateBackupNowAsync(
        string sourceDataDirectory,
        CancellationToken cancellationToken = default)
    {
        var destinationDir = string.IsNullOrWhiteSpace(BackupStorageDirectoryPath)
            ? _defaultBackupDirectory
            : Path.GetFullPath(BackupStorageDirectoryPath);
        var maxBackups = SelectedMaximumNumberOfBackups.Value;

        IsBackupNowEnabled = false;
        try
        {
            var archivePath = await Task.Run(
                () => CreateBackupArchiveCore(sourceDataDirectory, destinationDir, maxBackups, cancellationToken),
                cancellationToken);
            CompleteOperation($"Backup created: {Path.GetFileName(archivePath)}");
            return archivePath;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            FailOperation($"Backup failed: {ex.Message}");
            return null;
        }
        finally
        {
            IsBackupNowEnabled = true;
        }
    }

    private static string CreateBackupArchiveCore(
        string sourceDataDirectory,
        string destinationDir,
        int maxBackups,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destinationDir);
        var archiveName = $"sat-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip";
        var archivePath = Path.Combine(destinationDir, archiveName);

        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            if (Directory.Exists(sourceDataDirectory))
            {
                var normalizedDest = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar)
                                     + Path.DirectorySeparatorChar;
                foreach (var file in Directory.EnumerateFiles(sourceDataDirectory, "*.json", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fullFile = Path.GetFullPath(file);
                    if (fullFile.StartsWith(normalizedDest, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var relative = Path.GetRelativePath(sourceDataDirectory, fullFile);
                    archive.CreateEntryFromFile(fullFile, relative, CompressionLevel.Optimal);
                }
            }
        }

        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(archivePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        PruneOldBackups(destinationDir, maxBackups);
        return archivePath;
    }

    public DashboardSettings BuildSettings(DashboardSettings baseline)
    {
        var selections = NavigationOptions.ToDictionary(
            x => x.Tab,
            x => x.IsSelected);
        var updated = BuildSettings(
            baseline,
            SelectedLanguage.CultureName,
            MainGameFolderPath,
            SelectedServer.Server,
            SelectedCaptureMode.Mode,
            selections);

        var lineNumber = short.TryParse(
            PlayerSelectionWithSameNameInDbText,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsedLine) && parsedLine >= 0
            ? parsedLine
            : (short)0;

        var tradeNotif = NotificationOptions.FirstOrDefault(x => x.Key == "trade")?.IsChecked ?? false;
        var statusNotif = NotificationOptions.FirstOrDefault(x => x.Key == "tracking-status")?.IsChecked ?? false;

        return updated with
        {
            ServerType = SelectedServerType.ServerType,
            ProxyUrlWithPort = ProxyUrlWithPort,
            IsSuggestPreReleaseUpdatesActive = IsSuggestPreReleaseUpdatesActive,
            AnotherAppToStartPath = AnotherAppToStartPath,
            IsNotificationFilterTradeActive = tradeNotif,
            IsNotificationTrackingStatusActive = statusNotif,
            IsStartWithWindowsActive = IsStartWithWindowsActive,
            IsStartInSystemTrayActive = IsStartInSystemTrayActive,
            IsMinimizeToSystemTrayActive = IsMinimizeToSystemTrayActive,
            IsOpenWithGameActive = IsOpenWithGameActive,
            IsHideWithGameActive = IsHideWithGameActive,
            IsStartTrackingWithGameActive = IsStartTrackingWithGameActive,
            IsStopTrackingWithGameActive = IsStopTrackingWithGameActive,
            AlbionDataProjectBaseUrlWest = string.IsNullOrWhiteSpace(AlbionDataProjectBaseUrlWest)
                ? baseline.AlbionDataProjectBaseUrlWest
                : AlbionDataProjectBaseUrlWest,
            AlbionDataProjectBaseUrlEast = string.IsNullOrWhiteSpace(AlbionDataProjectBaseUrlEast)
                ? baseline.AlbionDataProjectBaseUrlEast
                : AlbionDataProjectBaseUrlEast,
            AlbionDataProjectBaseUrlEurope = string.IsNullOrWhiteSpace(AlbionDataProjectBaseUrlEurope)
                ? baseline.AlbionDataProjectBaseUrlEurope
                : AlbionDataProjectBaseUrlEurope,
            PacketFilter = string.IsNullOrWhiteSpace(PacketFilter)
                ? CurrentSettingsObject.DefaultPacketFilter
                : PacketFilter.Trim(),
            MainTrackingCharacterName = MainTrackingCharacterName,
            ExactMatchPlayerNamesLineNumber = lineNumber,
            SelectedAlertSound = SelectedAlertSound.Identifier,
            AlertSoundVolumePercentage = AlertSoundVolumePercentage,
            SelectedDeathAlertSound = SelectedDeathAlertSound.Identifier,
            DeathAlertSoundVolumePercentage = DeathAlertSoundVolumePercentage,
            DebugConsoleFilter = DebugConsoleFilter,
            IsOpenDebugConsoleWhenStartingTheToolChecked = IsOpenDebugConsoleWhenStartingTheToolChecked,
            BackupIntervalByDays = SelectedBackupInterval.Value,
            MaximumNumberOfBackups = SelectedMaximumNumberOfBackups.Value,
            BackupStorageDirectoryPath = string.IsNullOrWhiteSpace(BackupStorageDirectoryPath)
                ? _defaultBackupDirectory
                : BackupStorageDirectoryPath
        };
    }

    internal static DashboardSettings BuildSettings(
        DashboardSettings baseline,
        string cultureName,
        string mainGameFolderPath,
        AlbionServerLocation server,
        LinuxCaptureSetupMode captureMode,
        IReadOnlyDictionary<FirstStartGuideNavigationTab, bool>
            navigation)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentException.ThrowIfNullOrWhiteSpace(cultureName);
        ArgumentNullException.ThrowIfNull(navigation);
        if (!AlbionServerDetectionStateMachine.IsKnown(server))
        {
            throw new ArgumentOutOfRangeException(nameof(server));
        }

        bool Selected(FirstStartGuideNavigationTab tab)
        {
            return navigation.TryGetValue(tab, out var selected)
                   && selected;
        }

        return baseline with
        {
            CurrentCultureIetfLanguageTag =
                CultureInfo.GetCultureInfo(cultureName).IetfLanguageTag,
            MainGameFolderPath = mainGameFolderPath?.Trim()
                                 ?? string.Empty,
            StartupUserDataServerLocation = server,
            HasSelectedStartupUserDataServer = true,
            LinuxCaptureSetupMode = NormalizeCaptureMode(captureMode),
            IsDashboardNaviTabActive =
                Selected(FirstStartGuideNavigationTab.Dashboard),
            IsItemSearchNaviTabActive =
                Selected(FirstStartGuideNavigationTab.ItemSearch),
            IsLoggingNaviTabActive =
                Selected(FirstStartGuideNavigationTab.Logging),
            IsGuildTabActive =
                Selected(FirstStartGuideNavigationTab.Guild),
            IsDungeonsNaviTabActive =
                Selected(FirstStartGuideNavigationTab.Dungeons),
            IsDamageMeterNaviTabActive =
                Selected(FirstStartGuideNavigationTab.DamageMeter),
            IsTradeMonitoringNaviTabActive =
                Selected(FirstStartGuideNavigationTab.TradeMonitoring),
            IsGatheringNaviTabActive =
                Selected(FirstStartGuideNavigationTab.Gathering),
            IsCraftingNaviTabActive =
                Selected(FirstStartGuideNavigationTab.Crafting),
            IsPartyNaviTabActive =
                Selected(FirstStartGuideNavigationTab.Party),
            IsStorageHistoryNaviTabActive =
                Selected(FirstStartGuideNavigationTab.StorageHistory),
            IsMapHistoryNaviTabActive =
                Selected(FirstStartGuideNavigationTab.MapHistory),
            IsPlayerInformationNaviTabActive =
                Selected(FirstStartGuideNavigationTab.PlayerInformation)
        };
    }

    internal static bool UsesManagedCaptureService(
        LinuxCaptureSetupMode mode)
    {
        return NormalizeCaptureMode(mode)
               == LinuxCaptureSetupMode.ManagedService;
    }

    public void BeginOperation()
    {
        IsBusy = true;
        Message = string.Empty;
        IsError = false;
    }

    public void CompleteOperation(string message)
    {
        IsBusy = false;
        IsError = false;
        Message = message;
        OnPropertyChanged(nameof(IsSuccess));
    }

    public void FailOperation(string message)
    {
        IsBusy = false;
        IsError = true;
        Message = message;
        OnPropertyChanged(nameof(IsSuccess));
    }

    public void SetSelectedGameFolder(string path)
    {
        MainGameFolderPath = Path.GetFullPath(path);
        Message = string.Empty;
        IsError = false;
    }

    private static void PruneOldBackups(string directory, int maxKeep)
    {
        if (maxKeep <= 0 || !Directory.Exists(directory))
        {
            return;
        }

        var archives = Directory.EnumerateFiles(directory, "sat-backup-*.zip")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Skip(maxKeep)
            .ToArray();

        foreach (var old in archives)
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static IReadOnlyList<SettingsSoundOption> DiscoverAlertSounds(
        DashboardTranslations translations)
    {
        var list = new List<SettingsSoundOption>
        {
            new(string.Empty, translations.NoneLabel, null)
        };

        var soundsDir = Path.Combine(AppContext.BaseDirectory, "Sounds");
        if (Directory.Exists(soundsDir))
        {
            foreach (var file in Directory.EnumerateFiles(soundsDir, "*.wav")
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var fileName = Path.GetFileName(file);
                list.Add(new SettingsSoundOption(fileName, Path.GetFileNameWithoutExtension(file), file));
            }
        }

        return list;
    }

    private void ApplyFixture(string? fixture)
    {
        switch (fixture?.Trim().ToLowerInvariant())
        {
            case "manual":
                _selectedCaptureMode = CaptureModeOptions.Single(x =>
                    x.Mode == LinuxCaptureSetupMode.ManualHelper);
                _mainGameFolderPath =
                    "/opt/albion-online/game_x64";
                NavigationOptions
                    .Where((_, index) => index % 3 == 1)
                    .ToList()
                    .ForEach(x => x.IsSelected = false);
                CompleteOperation(
                    "Manual helper mode is ready for an external IPC helper.");
                break;
            case "managed":
                _selectedCaptureMode = CaptureModeOptions.Single(x =>
                    x.Mode == LinuxCaptureSetupMode.ManagedService);
                _mainGameFolderPath =
                    "/opt/albion-online/game_x64";
                CompleteOperation("Capture service is running.");
                break;
        }
    }

    private static ObservableCollection<FirstStartGuideLanguageOption>
        CreateLanguageOptions(DashboardTranslations translations)
    {
        var cultures = translations.CultureNames
            .OrderBy(GetLanguageSortOrder)
            .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Select((cultureName, index) =>
            {
                var culture = CultureInfo.GetCultureInfo(cultureName);
                return new FirstStartGuideLanguageOption(
                    culture.IetfLanguageTag,
                    culture.NativeName,
                    translations.GetTranslationCoverage(cultureName),
                    translations.TranslateForCulture(
                        "LANGUAGE",
                        cultureName),
                    index % 5);
            });
        return new ObservableCollection<FirstStartGuideLanguageOption>(
            cultures);
    }

    private static ObservableCollection<FirstStartGuideServerOption>
        CreateServerOptions(DashboardTranslations translations)
    {
        return
        [
            new(
                AlbionServerLocation.America,
                translations.AmericaServer),
            new(AlbionServerLocation.Asia, translations.AsiaServer),
            new(
                AlbionServerLocation.Europe,
                translations.EuropeServer)
        ];
    }

    private static ObservableCollection<FirstStartGuideNavigationOption>
        CreateNavigationOptions(
            DashboardTranslations translations,
            DashboardSettings settings)
    {
        return
        [
            Create(FirstStartGuideNavigationTab.Dashboard,
                settings.IsDashboardNaviTabActive),
            Create(FirstStartGuideNavigationTab.ItemSearch,
                settings.IsItemSearchNaviTabActive),
            Create(FirstStartGuideNavigationTab.Logging,
                settings.IsLoggingNaviTabActive),
            Create(FirstStartGuideNavigationTab.Guild,
                settings.IsGuildTabActive),
            Create(FirstStartGuideNavigationTab.Dungeons,
                settings.IsDungeonsNaviTabActive),
            Create(FirstStartGuideNavigationTab.DamageMeter,
                settings.IsDamageMeterNaviTabActive),
            Create(FirstStartGuideNavigationTab.TradeMonitoring,
                settings.IsTradeMonitoringNaviTabActive),
            Create(FirstStartGuideNavigationTab.Gathering,
                settings.IsGatheringNaviTabActive),
            Create(FirstStartGuideNavigationTab.Crafting,
                settings.IsCraftingNaviTabActive),
            Create(FirstStartGuideNavigationTab.Party,
                settings.IsPartyNaviTabActive),
            Create(FirstStartGuideNavigationTab.StorageHistory,
                settings.IsStorageHistoryNaviTabActive),
            Create(FirstStartGuideNavigationTab.MapHistory,
                settings.IsMapHistoryNaviTabActive),
            Create(FirstStartGuideNavigationTab.PlayerInformation,
                settings.IsPlayerInformationNaviTabActive)
        ];

        FirstStartGuideNavigationOption Create(
            FirstStartGuideNavigationTab tab,
            bool selected)
        {
            return new FirstStartGuideNavigationOption(
                tab,
                GetNavigationName(translations, tab),
                selected);
        }
    }

    private static string GetNavigationName(
        DashboardTranslations translations,
        FirstStartGuideNavigationTab tab)
    {
        return tab switch
        {
            FirstStartGuideNavigationTab.Dashboard =>
                translations.Dashboard,
            FirstStartGuideNavigationTab.ItemSearch =>
                translations.ItemSearch,
            FirstStartGuideNavigationTab.Logging =>
                translations.Logging,
            FirstStartGuideNavigationTab.Guild => translations.Guild,
            FirstStartGuideNavigationTab.Dungeons =>
                translations.Dungeons,
            FirstStartGuideNavigationTab.DamageMeter =>
                translations.DamageMeter,
            FirstStartGuideNavigationTab.TradeMonitoring =>
                translations.TradeMonitoring,
            FirstStartGuideNavigationTab.Gathering =>
                translations.Gathering,
            FirstStartGuideNavigationTab.Crafting =>
                translations.Crafting,
            FirstStartGuideNavigationTab.Party => translations.Party,
            FirstStartGuideNavigationTab.StorageHistory =>
                translations.StorageHistory,
            FirstStartGuideNavigationTab.MapHistory =>
                translations.MapHistory,
            FirstStartGuideNavigationTab.PlayerInformation =>
                translations.PlayerInformation,
            _ => string.Empty
        };
    }

    private static int GetLanguageSortOrder(string cultureName)
    {
        return cultureName.ToUpperInvariant() switch
        {
            "EN-US" => 0,
            "DE-DE" => 1,
            _ => 2
        };
    }

    private static LinuxCaptureSetupMode NormalizeCaptureMode(
        LinuxCaptureSetupMode mode)
    {
        return mode is LinuxCaptureSetupMode.ManagedService
            or LinuxCaptureSetupMode.ManualHelper
            ? mode
            : LinuxCaptureSetupMode.ManagedService;
    }

    private bool SetField<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
    }
}
