using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using StatisticsAnalysisTool.ApplicationCore.FirstStart;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class FirstStartGuideLanguageOption
{
    public FirstStartGuideLanguageOption(
        string cultureName,
        string nativeName,
        double coverage,
        string bannerText,
        int colorIndex)
    {
        CultureName = cultureName;
        DisplayText = $"{nativeName} ({coverage:N2}%)";
        BannerText = bannerText;
        ColorIndex = colorIndex;
        Color = colorIndex switch
        {
            0 => "#7DC4F2",
            1 => "#63B0E3",
            2 => "#3498DB",
            3 => "#2280BF",
            _ => "#185D8B"
        };
    }

    public string CultureName { get; }
    public string DisplayText { get; }
    public string BannerText { get; }
    public int ColorIndex { get; }
    public string Color { get; }
}

internal sealed record FirstStartGuideServerOption(
    AlbionServerLocation Server,
    string Name);

internal enum FirstStartGuideNavigationTab
{
    Dashboard,
    ItemSearch,
    Logging,
    Guild,
    Dungeons,
    DamageMeter,
    TradeMonitoring,
    Gathering,
    Crafting,
    Party,
    StorageHistory,
    MapHistory,
    PlayerInformation
}

internal sealed class FirstStartGuideNavigationOption
    : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _name;

    public FirstStartGuideNavigationOption(
        FirstStartGuideNavigationTab tab,
        string name,
        bool isSelected)
    {
        Tab = tab;
        _name = name;
        _isSelected = isSelected;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public FirstStartGuideNavigationTab Tab { get; }
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value)
            {
                return;
            }

            _name = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
}

internal sealed record FirstStartGuideStepIndicator(
    bool IsActive,
    bool IsCompleted)
{
    public string Fill => IsActive
        ? "#63B0E3"
        : IsCompleted
            ? "#185D8B"
            : "#444F5A";
}

internal sealed class FirstStartGuideViewModel : INotifyPropertyChanged
{
    private readonly DashboardSettingsStore _settingsStore;
    private readonly LinuxItemCatalogService _itemCatalogService;
    private readonly Func<CancellationToken,
        Task<CaptureServiceActivationResult>> _ensureCaptureServiceAsync;
    private readonly bool _isFixture;
    private readonly FirstStartGuideWorkflow _workflow;
    private DashboardSettings _settings;
    private DashboardTranslations _translations;
    private FirstStartGuideLanguageOption _selectedLanguage;
    private FirstStartGuideServerOption _selectedServer;
    private string _errorMessage = string.Empty;
    private string _captureServiceText = string.Empty;
    private bool _isBusy;

    public FirstStartGuideViewModel(
        string settingsPath,
        string? fixtureStep = null,
        string? cultureOverride = null)
        : this(
            settingsPath,
            fixtureStep,
            cultureOverride,
            new LinuxItemCatalogService(),
            new CaptureServiceManager().EnsureStartedAsync)
    {
    }

    internal FirstStartGuideViewModel(
        string settingsPath,
        string? fixtureStep,
        string? cultureOverride,
        LinuxItemCatalogService itemCatalogService,
        Func<CancellationToken,
            Task<CaptureServiceActivationResult>> ensureCaptureServiceAsync)
    {
        _settingsStore = new DashboardSettingsStore(settingsPath);
        _settings = _settingsStore.Load();
        _itemCatalogService = itemCatalogService;
        _ensureCaptureServiceAsync = ensureCaptureServiceAsync;
        _isFixture = !string.IsNullOrWhiteSpace(fixtureStep);
        _translations = DashboardTranslations.Load(
            cultureOverride
            ?? _settings.CurrentCultureIetfLanguageTag);

        LanguageOptions = CreateLanguageOptions(_translations);
        _selectedLanguage = LanguageOptions.FirstOrDefault(x =>
                                string.Equals(
                                    x.CultureName,
                                    _translations.CultureName,
                                    StringComparison.OrdinalIgnoreCase))
                            ?? LanguageOptions.First();

        ServerOptions = CreateServerOptions(_translations);
        _selectedServer = ServerOptions.FirstOrDefault(x =>
                              x.Server
                              == _settings.StartupUserDataServerLocation)
                          ?? ServerOptions.Single(x =>
                              x.Server == AlbionServerLocation.Europe);

        var resolvedGameFolder = _isFixture
            ? "/home/user/.local/share/Steam/steamapps/common/Albion Online"
            : _itemCatalogService.FindGameFolder(
                _settings.MainGameFolderPath);
        if (!_isFixture
            && resolvedGameFolder is null
            && !string.IsNullOrWhiteSpace(_settings.MainGameFolderPath))
        {
            resolvedGameFolder = _itemCatalogService.FindGameFolder(null);
        }

        var initialStep = ParseFixtureStep(fixtureStep);
        _workflow = new FirstStartGuideWorkflow(
            _selectedLanguage.CultureName,
            resolvedGameFolder ?? _settings.MainGameFolderPath,
            _selectedServer.Server,
            NormalizeCaptureSetupMode(
                _settings.LinuxCaptureSetupMode),
            initialStep);
        NavigationOptions = CreateNavigationOptions(
            _translations,
            _settings);
        RefreshStepState();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? Completed;

    public ObservableCollection<FirstStartGuideLanguageOption>
        LanguageOptions { get; }
    public ObservableCollection<FirstStartGuideServerOption>
        ServerOptions { get; private set; }
    public ObservableCollection<FirstStartGuideNavigationOption>
        NavigationOptions { get; }
    public ObservableCollection<FirstStartGuideStepIndicator>
        StepIndicators { get; } = [];

    public DashboardTranslations Translations => _translations;
    public string WindowTitle => Translations.FirstStartGuideTitle;
    public string BackButtonText => Translations.FirstStartGuideBack;
    public string NextButtonText => Translations.FirstStartGuideNext;
    public string FinishButtonText => Translations.FirstStartGuideFinish;
    public string SelectFolderButtonText =>
        Translations.SelectMainGameFolder;
    public string StepCounterText =>
        $"{_workflow.CurrentStepNumber} / {FirstStartGuideWorkflow.StepCount}";
    public FirstStartGuideStep CurrentStep => _workflow.CurrentStep;
    public bool IsBackEnabled => _workflow.CanMoveBack && !IsBusy;
    public bool IsNextEnabled =>
        !IsBusy
        && _workflow.ValidateCurrentStep(
            IsValidGameFolder)
        == FirstStartGuideValidationError.None;
    public bool IsNextVisible => !_workflow.IsFinalStep;
    public bool IsFinishVisible => _workflow.IsFinalStep;
    public bool IsLanguageStep =>
        CurrentStep == FirstStartGuideStep.Language;
    public bool IsGameFolderStep =>
        CurrentStep == FirstStartGuideStep.GameFolder;
    public bool IsServerStep =>
        CurrentStep == FirstStartGuideStep.Server;
    public bool IsCaptureSetupStep =>
        CurrentStep == FirstStartGuideStep.CaptureSetup;
    public bool IsNavigationStep =>
        CurrentStep == FirstStartGuideStep.Navigation;
    public bool IsDonationStep =>
        CurrentStep == FirstStartGuideStep.Donation;

    public string CurrentStepTitle => CurrentStep switch
    {
        FirstStartGuideStep.Language => Translations.Language,
        FirstStartGuideStep.GameFolder =>
            Translations.SelectAlbionMainGameFolder,
        FirstStartGuideStep.Server => Translations.FirstStartServerTitle,
        FirstStartGuideStep.CaptureSetup =>
            Translations.FirstStartTrackingTitle,
        FirstStartGuideStep.Navigation =>
            Translations.NavigationTabVisibility,
        FirstStartGuideStep.Donation => Translations.WhyDonate,
        _ => WindowTitle
    };

    public string CurrentStepDescription => CurrentStep switch
    {
        FirstStartGuideStep.Language =>
            Translations.FirstStartLanguageDescription,
        FirstStartGuideStep.GameFolder =>
            Translations.SelectCorrectAlbionMainGameFolder,
        FirstStartGuideStep.Server =>
            Translations.FirstStartServerDescription,
        FirstStartGuideStep.CaptureSetup =>
            "Choose how the Linux capture helper should be started. "
            + "Packet capture remains outside the unprivileged desktop app.",
        FirstStartGuideStep.Navigation =>
            Translations.FirstStartNavigationDescription,
        _ => string.Empty
    };

    public FirstStartGuideLanguageOption SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedLanguage))
            {
                return;
            }

            _selectedLanguage = value;
            _workflow.CultureName = value.CultureName;
            ApplyLanguage(value.CultureName);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNextEnabled));
        }
    }

    public FirstStartGuideServerOption SelectedServer
    {
        get => _selectedServer;
        set
        {
            if (value is null || value == _selectedServer)
            {
                return;
            }

            _selectedServer = value;
            _workflow.Server = value.Server;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNextEnabled));
        }
    }

    public string MainGameFolderPath
    {
        get => _workflow.GameFolder;
        set
        {
            var path = value ?? string.Empty;
            if (string.Equals(
                    path,
                    _workflow.GameFolder,
                    StringComparison.Ordinal))
            {
                return;
            }

            _workflow.GameFolder = path;
            ErrorMessage = string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNextEnabled));
        }
    }

    public bool IsManagedServiceSelected
    {
        get => _workflow.CaptureSetupMode
               == LinuxCaptureSetupMode.ManagedService;
        set
        {
            if (value)
            {
                SelectCaptureSetupMode(
                    LinuxCaptureSetupMode.ManagedService);
            }
        }
    }

    public bool IsManualHelperSelected
    {
        get => _workflow.CaptureSetupMode
               == LinuxCaptureSetupMode.ManualHelper;
        set
        {
            if (value)
            {
                SelectCaptureSetupMode(
                    LinuxCaptureSetupMode.ManualHelper);
            }
        }
    }

    public string CaptureSetupInstruction =>
        IsManagedServiceSelected
            ? "The installed per-user systemd service starts the narrowly "
              + "privileged capture helper automatically."
            : "Start the IPC capture helper before the desktop. From this "
              + "checkout, use scripts/linux-probe-live.sh.";

    public string CaptureServiceText
    {
        get => _captureServiceText;
        private set
        {
            if (SetField(ref _captureServiceText, value))
            {
                OnPropertyChanged(nameof(CaptureServiceDisplayText));
            }
        }
    }

    public string CaptureServiceDisplayText =>
        string.IsNullOrWhiteSpace(CaptureServiceText)
            ? "The service will be checked when you continue."
            : CaptureServiceText;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetField(ref _errorMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsBackEnabled));
                OnPropertyChanged(nameof(IsNextEnabled));
            }
        }
    }

    public string StandaloneLauncherTitle =>
        Translations.StandaloneLauncher;
    public string StandaloneLauncherMessage =>
        Translations.StandaloneLauncherMessage;
    public string SteamLauncherTitle => Translations.SteamLauncher;
    public string SteamLauncherMessage =>
        Translations.SteamLauncherMessage;
    public string DonationDescription => Translations.WhyDonateDescription;

    public string PayPalUrl =>
        "https://www.paypal.com/donate/?hosted_button_id=N6T3CWXYNGHKC";
    public string KofiUrl => "https://Ko-fi.com/triky313";
    public string PatreonUrl => "https://www.patreon.com/triky313";
    public string GitHubSponsorsUrl =>
        "https://github.com/sponsors/Triky313";

    public void SelectFolder(string path)
    {
        if (IsValidGameFolder(path))
        {
            MainGameFolderPath = Path.GetFullPath(path);
            return;
        }

        ErrorMessage = Translations.SelectCorrectFolder;
    }

    public void Back()
    {
        if (IsBusy)
        {
            return;
        }

        _workflow.MoveBack();
        ErrorMessage = string.Empty;
        RefreshStepState();
    }

    public async Task<bool> NextAsync(
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        ErrorMessage = string.Empty;
        var validation = _workflow.ValidateCurrentStep(
            IsValidGameFolder);
        if (validation != FirstStartGuideValidationError.None)
        {
            ErrorMessage = GetValidationMessage(validation);
            return false;
        }

        if (CurrentStep == FirstStartGuideStep.CaptureSetup
            && IsManagedServiceSelected)
        {
            IsBusy = true;
            try
            {
                var result = await _ensureCaptureServiceAsync(
                    cancellationToken);
                CaptureServiceText = result.Message;
                if (!result.IsRunning)
                {
                    ErrorMessage = result.Message
                        + " Install the managed helper or select the manual "
                        + "capture-helper workflow.";
                    return false;
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        if (!SaveCurrentStep())
        {
            return false;
        }

        _workflow.TryMoveNext(IsValidGameFolder);
        RefreshStepState();
        return true;
    }

    public async Task<bool> FinishAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_workflow.IsFinalStep
            || !await NextAsync(cancellationToken))
        {
            return false;
        }

        _settings = _settings with
        {
            HasCompletedFirstStartGuide = true,
            HasSelectedStartupUserDataServer = true
        };
        if (!_settingsStore.Save(_settings))
        {
            ErrorMessage = "The first-start settings could not be saved.";
            return false;
        }

        Completed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool SaveCurrentStep()
    {
        _settings = CurrentStep switch
        {
            FirstStartGuideStep.Language => _settings with
            {
                CurrentCultureIetfLanguageTag =
                    _selectedLanguage.CultureName
            },
            FirstStartGuideStep.GameFolder => _settings with
            {
                MainGameFolderPath =
                    Path.GetFullPath(MainGameFolderPath)
            },
            FirstStartGuideStep.Server => _settings with
            {
                StartupUserDataServerLocation = _selectedServer.Server,
                HasSelectedStartupUserDataServer = true
            },
            FirstStartGuideStep.CaptureSetup => _settings with
            {
                LinuxCaptureSetupMode =
                    _workflow.CaptureSetupMode
                    ?? LinuxCaptureSetupMode.ManagedService
            },
            FirstStartGuideStep.Navigation =>
                ApplyNavigationSettings(_settings),
            _ => _settings
        };

        if (_settingsStore.Save(_settings))
        {
            return true;
        }

        ErrorMessage = "The first-start settings could not be saved.";
        return false;
    }

    private DashboardSettings ApplyNavigationSettings(
        DashboardSettings settings)
    {
        bool Selected(FirstStartGuideNavigationTab tab)
        {
            return NavigationOptions.Single(x => x.Tab == tab).IsSelected;
        }

        return settings with
        {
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

    private void ApplyLanguage(string cultureName)
    {
        _translations = DashboardTranslations.Load(cultureName);
        var selectedServer = _selectedServer.Server;
        ServerOptions = CreateServerOptions(_translations);
        _selectedServer = ServerOptions.Single(x =>
            x.Server == selectedServer);
        foreach (var option in NavigationOptions)
        {
            option.Name = GetNavigationName(_translations, option.Tab);
        }

        CultureInfo.DefaultThreadCurrentCulture = _translations.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = _translations.Culture;
        CultureInfo.CurrentCulture = _translations.Culture;
        CultureInfo.CurrentUICulture = _translations.Culture;
        RaiseLocalizedProperties();
    }

    private void SelectCaptureSetupMode(LinuxCaptureSetupMode mode)
    {
        if (_workflow.CaptureSetupMode == mode)
        {
            return;
        }

        _workflow.CaptureSetupMode = mode;
        CaptureServiceText = string.Empty;
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(IsManagedServiceSelected));
        OnPropertyChanged(nameof(IsManualHelperSelected));
        OnPropertyChanged(nameof(CaptureSetupInstruction));
        OnPropertyChanged(nameof(IsNextEnabled));
    }

    private string GetValidationMessage(
        FirstStartGuideValidationError error)
    {
        return error switch
        {
            FirstStartGuideValidationError.LanguageRequired =>
                Translations.FirstStartLanguageValidation,
            FirstStartGuideValidationError.GameFolderInvalid =>
                Translations.SelectCorrectFolder,
            FirstStartGuideValidationError.ServerRequired =>
                Translations.FirstStartServerValidation,
            FirstStartGuideValidationError.CaptureSetupRequired =>
                Translations.FirstStartTrackingValidation,
            _ => string.Empty
        };
    }

    private void RefreshStepState()
    {
        StepIndicators.Clear();
        for (var index = 0;
             index < FirstStartGuideWorkflow.StepCount;
             index++)
        {
            StepIndicators.Add(new FirstStartGuideStepIndicator(
                index == (int) CurrentStep,
                index < (int) CurrentStep));
        }

        OnPropertyChanged(nameof(CurrentStep));
        OnPropertyChanged(nameof(StepCounterText));
        OnPropertyChanged(nameof(CurrentStepTitle));
        OnPropertyChanged(nameof(CurrentStepDescription));
        OnPropertyChanged(nameof(IsBackEnabled));
        OnPropertyChanged(nameof(IsNextEnabled));
        OnPropertyChanged(nameof(IsNextVisible));
        OnPropertyChanged(nameof(IsFinishVisible));
        OnPropertyChanged(nameof(IsLanguageStep));
        OnPropertyChanged(nameof(IsGameFolderStep));
        OnPropertyChanged(nameof(IsServerStep));
        OnPropertyChanged(nameof(IsCaptureSetupStep));
        OnPropertyChanged(nameof(IsNavigationStep));
        OnPropertyChanged(nameof(IsDonationStep));
    }

    private void RaiseLocalizedProperties()
    {
        OnPropertyChanged(nameof(Translations));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(BackButtonText));
        OnPropertyChanged(nameof(NextButtonText));
        OnPropertyChanged(nameof(FinishButtonText));
        OnPropertyChanged(nameof(SelectFolderButtonText));
        OnPropertyChanged(nameof(CurrentStepTitle));
        OnPropertyChanged(nameof(CurrentStepDescription));
        OnPropertyChanged(nameof(ServerOptions));
        OnPropertyChanged(nameof(SelectedServer));
        OnPropertyChanged(nameof(StandaloneLauncherTitle));
        OnPropertyChanged(nameof(StandaloneLauncherMessage));
        OnPropertyChanged(nameof(SteamLauncherTitle));
        OnPropertyChanged(nameof(SteamLauncherMessage));
        OnPropertyChanged(nameof(DonationDescription));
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

    private static FirstStartGuideStep ParseFixtureStep(
        string? fixtureStep)
    {
        return fixtureStep?.Trim().ToLowerInvariant() switch
        {
            "game-folder" => FirstStartGuideStep.GameFolder,
            "server" => FirstStartGuideStep.Server,
            "capture" => FirstStartGuideStep.CaptureSetup,
            "navigation" => FirstStartGuideStep.Navigation,
            "donation" => FirstStartGuideStep.Donation,
            _ => FirstStartGuideStep.Language
        };
    }

    private static LinuxCaptureSetupMode NormalizeCaptureSetupMode(
        LinuxCaptureSetupMode mode)
    {
        return mode is LinuxCaptureSetupMode.ManagedService
            or LinuxCaptureSetupMode.ManualHelper
            ? mode
            : LinuxCaptureSetupMode.ManagedService;
    }

    private bool IsValidGameFolder(string path)
    {
        return _isFixture
            ? !string.IsNullOrWhiteSpace(path)
            : _itemCatalogService.IsValidGameFolder(path);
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
