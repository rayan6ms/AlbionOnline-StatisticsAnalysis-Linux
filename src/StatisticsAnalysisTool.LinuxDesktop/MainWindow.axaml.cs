using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class MainWindow : Window
{
    private DashboardWindow? _dashboardWindow;
    private DamageMeterWindow? _damageMeterWindow;
    private DebugConsoleWindow? _debugConsoleWindow;
    private LinuxTrayIconController? _trayIconController;
    private bool _gameDataStartupStarted;
    private bool _shutdownStarted;
    private bool _shutdownCompleted;

    public MainWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
        Opened += MainWindow_Opened;
        PropertyChanged += MainWindow_PropertyChanged;
        DataContextChanged += MainWindow_DataContextChanged;
    }

    private void MainWindow_DataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            var initialIndex = MainNavigationTabs.SelectedIndex >= 0
                ? MainNavigationTabs.SelectedIndex
                : viewModel.InitialTabIndex;
            EnsureTabContent(initialIndex, viewModel);
        }
    }

    private void MainNavigationTabs_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, MainNavigationTabs)
            || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        EnsureTabContent(MainNavigationTabs.SelectedIndex, viewModel);
    }

    private void EnsureTabContent(int index, MainWindowViewModel viewModel)
    {
        if (index < 0 || index >= MainNavigationTabs.Items.Count)
        {
            return;
        }

        if (MainNavigationTabs.Items[index] is not TabItem tabItem)
        {
            return;
        }

        var unmountedAny = false;
        for (var i = 0; i < MainNavigationTabs.Items.Count; i++)
        {
            if (i == index || MainNavigationTabs.Items[i] is not TabItem otherTab || otherTab.Content is null)
            {
                continue;
            }

            DetachTabControlEvents(otherTab.Content);
            otherTab.Content = null;
            viewModel.OnMainTabDeactivated(i);
            unmountedAny = true;
        }

        viewModel.OnMainTabActivated(index);

        if (tabItem.Content is null)
        {
            tabItem.Content = index switch
            {
                0 => new DashboardControl { Name = "DashboardTabControl", DataContext = viewModel.DashboardPanel },
                1 => new ItemSearchControl { DataContext = viewModel.ItemSearchPanel },
                2 => new LoggingControl { DataContext = viewModel.LoggingPanel },
                3 => new DungeonControl { DataContext = viewModel.DungeonsPanel },
                4 => CreateDamageMeterControl(viewModel),
                5 => new TradeControl { DataContext = viewModel.TradePanel },
                6 => new GatheringControl { Name = "GatheringTabControl", DataContext = viewModel.GatheringPanel },
                7 => new CraftingControl { Name = "CraftingControl", DataContext = viewModel.CraftingPanel },
                8 => new PartyControl { Name = "PartyControl", DataContext = viewModel.PartyPanel },
                9 => new GuildControl { Name = "GuildControl", DataContext = viewModel.GuildPanel },
                10 => new StorageHistoryControl { Name = "StorageHistoryControl", DataContext = viewModel.StorageHistoryPanel },
                11 => new MapHistoryControl { Name = "MapHistoryControl", DataContext = viewModel.MapHistoryPanel },
                12 => new PlayerInformationControl { Name = "PlayerInformationControl", DataContext = viewModel.PlayerInformationPanel },
                13 => CreateDonationControl(viewModel),
                14 => new ThanksControl { Name = "ThanksControl", DataContext = viewModel.ThanksPanel },
                15 => CreateSettingsControl(viewModel),
                _ => null
            };
        }

        if (unmountedAny)
        {
            viewModel.ScheduleMemoryTrim();
        }
    }

    private void DetachTabControlEvents(object content)
    {
        switch (content)
        {
            case DamageMeterControl damageMeter:
                damageMeter.OpenExtendedDamageMeterRequested -= OpenExtendedDamageMeterRequested;
                break;
            case DonationControl donation:
                donation.ExternalLinkRequested -= DonationControl_ExternalLinkRequested;
                break;
            case SettingsControl settings:
                settings.GameFolderRequested -= SettingsGameFolder_PointerPressed;
                settings.PrepareGameDataRequested -= SettingsPrepareGameData_Click;
                settings.CheckCaptureSetupRequested -= SettingsCaptureStatus_Click;
                settings.CheckForUpdateRequested -= SettingsCheckForUpdate_Click;
                settings.OpenToolDirectoryRequested -= SettingsOpenToolDirectory_Click;
                settings.OpenUserDataDirectoryRequested -= SettingsOpenUserDataDirectory_Click;
                settings.BackupNowRequested -= SettingsBackupNow_Click;
                settings.OpenDebugConsoleRequested -= SettingsOpenDebugConsole_Click;
                settings.SaveRequested -= SettingsSave_Click;
                break;
        }

        if (content is Control control)
        {
            control.DataContext = null;
        }
    }

    private DamageMeterControl CreateDamageMeterControl(MainWindowViewModel viewModel)
    {
        var control = new DamageMeterControl { DataContext = viewModel.DamageMeterPanel };
        control.OpenExtendedDamageMeterRequested += OpenExtendedDamageMeterRequested;
        return control;
    }

    private DonationControl CreateDonationControl(MainWindowViewModel viewModel)
    {
        var control = new DonationControl { Name = "DonationsControl", DataContext = viewModel.DonationsPanel };
        control.ExternalLinkRequested += DonationControl_ExternalLinkRequested;
        return control;
    }

    private SettingsControl CreateSettingsControl(MainWindowViewModel viewModel)
    {
        var control = new SettingsControl { Name = "SettingsControl", DataContext = viewModel.SettingsPanel };
        control.GameFolderRequested += SettingsGameFolder_PointerPressed;
        control.PrepareGameDataRequested += SettingsPrepareGameData_Click;
        control.CheckCaptureSetupRequested += SettingsCaptureStatus_Click;
        control.CheckForUpdateRequested += SettingsCheckForUpdate_Click;
        control.OpenToolDirectoryRequested += SettingsOpenToolDirectory_Click;
        control.OpenUserDataDirectoryRequested += SettingsOpenUserDataDirectory_Click;
        control.BackupNowRequested += SettingsBackupNow_Click;
        control.OpenDebugConsoleRequested += SettingsOpenDebugConsole_Click;
        control.SaveRequested += SettingsSave_Click;
        return control;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_shutdownCompleted
            && DataContext is MainWindowViewModel viewModel
            && !viewModel.IsFixtureMode)
        {
            e.Cancel = true;
            if (!_shutdownStarted)
            {
                _shutdownStarted = true;
                _ = CompleteInteractiveShutdownAsync(viewModel);
            }

            return;
        }

        base.OnClosing(e);
    }

    private async Task CompleteInteractiveShutdownAsync(MainWindowViewModel viewModel)
    {
        try
        {
            Hide();
            _trayIconController?.Dispose();
            _trayIconController = null;
            _dashboardWindow?.Close();
            _damageMeterWindow?.Close();
            _debugConsoleWindow?.Close();
            await viewModel.ShutdownAsync();
        }
        catch
        {
            // Never prevent the main window from finishing shutdown.
        }
        finally
        {
            _shutdownCompleted = true;
            Dispatcher.UIThread.Post(Close);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        PropertyChanged -= MainWindow_PropertyChanged;
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.OpenExtendedDashboardWindowRequested -= OnOpenExtendedDashboardWindowRequested;
            viewModel.ShowWindowFromGameWatcherRequested -= OnGameWatcherShowWindowRequested;
            viewModel.HideWindowFromGameWatcherRequested -= OnGameWatcherHideWindowRequested;
        }

        for (var i = 0; i < MainNavigationTabs.Items.Count; i++)
        {
            if (MainNavigationTabs.Items[i] is TabItem tabItem && tabItem.Content is not null)
            {
                DetachTabControlEvents(tabItem.Content);
                tabItem.Content = null;
            }
        }

        _trayIconController?.Dispose();
        _trayIconController = null;
        _dashboardWindow?.Close();
        _damageMeterWindow?.Close();
        _debugConsoleWindow?.Close();
        if (DataContext is IDisposable disposable)
        {
            disposable.Dispose();
        }

        base.OnClosed(e);
    }

    private void MainWindow_PropertyChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty)
        {
            viewModel.SetMainWindowVisible(IsVisible && WindowState != WindowState.Minimized);
        }

        if (e.Property == WindowStateProperty
            && WindowState == WindowState.Minimized
            && _trayIconController is not null)
        {
            _trayIconController.TryHideToTray(viewModel.IsMinimizeToSystemTrayActive);
        }
    }

    private async void MainWindow_Opened(object? sender, EventArgs e)
    {
        if (_gameDataStartupStarted
            || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        _gameDataStartupStarted = true;
        viewModel.AttachLoggingHost(
            AvaloniaLoggingHostServices.Create(this, viewModel.Translations));
        viewModel.AttachTradeHost(
            AvaloniaTradeHostServices.Create(this, viewModel.Translations));
        var itemWindowClipboard = new AvaloniaItemWindowClipboardHost(this);
        if (viewModel.HasItemPresentationFixture)
        {
            viewModel.AttachItemWindowHosts(
                new AvaloniaItemWindowPresentationHost(
                    this,
                    viewModel.Translations,
                    viewModel.ItemWindowFallbackImage,
                    viewModel.ResolveItemWindowImageAsync,
                    viewModel.CloseItemWindowAsync,
                    viewModel.CopyItemWindowValueAsync,
                    ResolveItemWindowFixtureTab(viewModel.ItemWindowFixture),
                    viewModel.ItemWindowFixtureSize),
                itemWindowClipboard);
        }
        else
        {
            viewModel.AttachItemWindowClipboardHost(itemWindowClipboard);
        }
        QueueTradeFixtureDialog(viewModel);
        viewModel.OpenExtendedDashboardWindowRequested += OnOpenExtendedDashboardWindowRequested;
        viewModel.ShowWindowFromGameWatcherRequested += OnGameWatcherShowWindowRequested;
        viewModel.HideWindowFromGameWatcherRequested += OnGameWatcherHideWindowRequested;
        if (viewModel.OpenDamageMeterWindowOnStartup)
        {
            OpenDamageMeterWindow(viewModel.DamageMeterPanel);
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(viewModel.GameDataFixture))
            {
                await ShowGameDataFixtureAsync(viewModel);
                return;
            }

            if (!string.IsNullOrWhiteSpace(viewModel.ServerFixture))
            {
                await ShowServerSelectionDialogAsync(viewModel);
                return;
            }

            if (viewModel.IsDashboardFixture)
            {
                return;
            }

            if (viewModel.HasItemPresentationFixture)
            {
                await viewModel.OpenInitialItemWindowFixtureAsync();
                return;
            }

            _ = viewModel.LoadDonationsAsync(viewModel.ShutdownToken);
            _ = viewModel.InitializeDashboardHostAsync(viewModel.ShutdownToken);
            _ = viewModel.InitializeGatheringHostAsync(viewModel.ShutdownToken);
            _ = viewModel.GuildPanel.LoadFromStoreAsync(viewModel.ShutdownToken);
            _ = viewModel.MapHistoryPanel.LoadFromStoreAsync(viewModel.ShutdownToken);
            _ = viewModel.StorageHistoryPanel.LoadFromStoreAsync(viewModel.ShutdownToken);
            _ = viewModel.CraftingPanel.LoadFromStoreAsync(viewModel.ShutdownToken);
            _ = viewModel.InitializeV10DungeonAndDamageMeterStoresAsync(viewModel.ShutdownToken);
            viewModel.StartBackgroundRuntime();
            viewModel.LaunchConfiguredCompanionApp();
            InitializeSystemTray(viewModel);
            if (viewModel.OpenDebugConsoleOnStartup)
            {
                OpenDebugConsoleWindow(viewModel.DebugConsole);
            }

            if (await InitializeGameDataAsync(viewModel))
            {
                await EnsureStartupServerSelectionAsync(viewModel);
            }
        }
        catch (OperationCanceledException) when (
            viewModel.ShutdownToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (viewModel.HasItemPresentationFixture)
        {
            Console.Error.WriteLine(
                $"Item presentation fixture failed: {ex}");
            Close();
        }
        catch (Exception ex)
        {
            await ShowPreparationDialogAsync(
                viewModel,
                null,
                $"Game-data preparation failed: {ex.Message}");
            Close();
        }
    }

    private static int ResolveItemWindowFixtureTab(string? mode)
    {
        return mode?.Trim().ToLowerInvariant() switch
        {
            null or "" or "main" or "populated" => 0,
            "quality" => 1,
            "history" => 2,
            "real-money" or "realmoney" => 3,
            "information" or "info" => 4,
            _ => throw new ArgumentOutOfRangeException(
                nameof(mode),
                mode,
                "Item Window fixture must be main, quality, history, real-money, or information.")
        };
    }

    private static void QueueTradeFixtureDialog(
        MainWindowViewModel viewModel)
    {
        if (viewModel.InitialTradeFixtureDialog == TradeFixtureDialog.None)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            async () =>
            {
                try
                {
                    // Opened is raised before every X11 window manager has
                    // registered the owner. Defer fixture-only modals long
                    // enough for the real main window to become addressable.
                    await Task.Delay(
                        TimeSpan.FromMilliseconds(750),
                        viewModel.ShutdownToken);
                    await ShowTradeFixtureDialogAsync(viewModel);
                }
                catch (OperationCanceledException) when (
                    viewModel.ShutdownToken.IsCancellationRequested)
                {
                }
            },
            DispatcherPriority.Background);
    }

    private static async Task ShowTradeFixtureDialogAsync(
        MainWindowViewModel viewModel)
    {
        switch (viewModel.InitialTradeFixtureDialog)
        {
            case TradeFixtureDialog.Confirmation:
                await viewModel.TradePanel.DeleteSelectedAsync(
                    viewModel.ShutdownToken);
                break;
            case TradeFixtureDialog.ExportPicker:
                await viewModel.TradePanel.ExportFixtureCsvAsync(
                    viewModel.FixtureNow,
                    viewModel.ShutdownToken);
                break;
        }
    }

    private async Task<bool> InitializeGameDataAsync(
        MainWindowViewModel viewModel,
        bool forceSelection = false)
    {
        string? gameFolder = viewModel.ResolveGameFolder();
        string errorMessage = string.Empty;

        while (true)
        {
            if (!viewModel.HasCatalogOverride
                && (forceSelection
                    || string.IsNullOrWhiteSpace(gameFolder)
                    || !viewModel.IsValidGameFolder(gameFolder)))
            {
                gameFolder = await ShowPreparationDialogAsync(
                    viewModel,
                    gameFolder,
                    errorMessage);
                if (gameFolder is null)
                {
                    Close();
                    return false;
                }

                forceSelection = false;
            }

            LinuxGameDataResult result;
            try
            {
                result = await PrepareWithLoadingWindowAsync(
                    viewModel,
                    gameFolder);
            }
            catch (OperationCanceledException) when (
                viewModel.ShutdownToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                viewModel.ClearMainGameFolder();
                errorMessage =
                    $"Game-data preparation failed: {ex.Message}";
                gameFolder = await ShowPreparationDialogAsync(
                    viewModel,
                    gameFolder,
                    errorMessage);
                if (gameFolder is null)
                {
                    Close();
                    return false;
                }

                continue;
            }
            if (viewModel.HasCatalogOverride
                || result.IsUsable)
            {
                if (!viewModel.HasCatalogOverride
                    && !viewModel.HasGameFolderOverride
                    && !string.IsNullOrWhiteSpace(gameFolder))
                {
                    viewModel.SaveMainGameFolder(gameFolder);
                }

                return true;
            }

            viewModel.ClearMainGameFolder();
            errorMessage = result.Message;
            gameFolder = await ShowPreparationDialogAsync(
                viewModel,
                gameFolder,
                errorMessage);
            if (gameFolder is null)
            {
                Close();
                return false;
            }
        }
    }

    private async Task<bool> EnsureStartupServerSelectionAsync(
        MainWindowViewModel viewModel)
    {
        while (viewModel.RequiresStartupServerSelection)
        {
            var result = await ShowServerSelectionDialogAsync(viewModel);
            if (result is null)
            {
                Close();
                return false;
            }

            if (result.Action == ServerSelectionAction.Back)
            {
                if (!await InitializeGameDataAsync(
                        viewModel,
                        forceSelection: true))
                {
                    return false;
                }

                continue;
            }

            viewModel.SelectStartupDataServer(result.Server);
        }

        return true;
    }

    private async Task<LinuxGameDataResult> PrepareWithLoadingWindowAsync(
        MainWindowViewModel viewModel,
        string? gameFolder)
    {
        var loadingViewModel =
            new GameDataLoadingViewModel(viewModel.Translations);
        var loadingWindow = new GameDataLoadingWindow
        {
            DataContext = loadingViewModel
        };
        var progress = new Progress<double>(
            value => loadingViewModel.Progress = value);
        loadingWindow.Show(this);
        try
        {
            return await viewModel.PrepareGameDataAsync(
                gameFolder,
                progress,
                viewModel.ShutdownToken);
        }
        finally
        {
            loadingWindow.Close();
        }
    }

    private async Task<string?> ShowPreparationDialogAsync(
        MainWindowViewModel viewModel,
        string? initialPath,
        string errorMessage)
    {
        var preparationViewModel = new GameDataPreparationViewModel(
            viewModel.Translations,
            viewModel.IsValidGameFolder,
            initialPath,
            errorMessage);
        var preparationWindow = new GameDataPreparationWindow
        {
            DataContext = preparationViewModel
        };
        return await preparationWindow.ShowDialog<string?>(this);
    }

    private async Task<ServerSelectionResult?>
        ShowServerSelectionDialogAsync(MainWindowViewModel viewModel)
    {
        var selectionWindow = new ServerSelectionWindow
        {
            DataContext = new ServerSelectionViewModel(
                viewModel.Translations,
                viewModel.StartupDataServer)
        };
        return await selectionWindow.ShowDialog<ServerSelectionResult?>(this);
    }

    private async Task ShowGameDataFixtureAsync(
        MainWindowViewModel viewModel)
    {
        switch (viewModel.GameDataFixture?.Trim().ToLowerInvariant())
        {
            case "loading":
                var loading = new GameDataLoadingWindow
                {
                    DataContext =
                        new GameDataLoadingViewModel(viewModel.Translations)
                        {
                            Progress = 58
                        }
                };
                loading.Show(this);
                break;
            case "invalid":
                await ShowPreparationDialogAsync(
                    viewModel,
                    "/not/an/albion/game/folder",
                    viewModel.Translations.SelectCorrectFolder);
                break;
            case "failed":
                await ShowPreparationDialogAsync(
                    viewModel,
                    null,
                    "Game-data preparation failed: synthetic fixture failure.");
                break;
            default:
                await ShowPreparationDialogAsync(
                    viewModel,
                    null,
                    string.Empty);
                break;
        }
    }

    private async void SettingsGameFolder_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.SettingsPanel.IsBusy)
        {
            return;
        }

        e.Handled = true;
        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = viewModel.Translations
                    .SelectAlbionMainGameFolder,
                AllowMultiple = false
            });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (!viewModel.IsValidGameFolder(path))
        {
            viewModel.SettingsPanel.FailOperation(
                viewModel.Translations.SelectCorrectFolder);
            return;
        }

        viewModel.SettingsPanel.SetSelectedGameFolder(path);
    }

    private async void SettingsPrepareGameData_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.SettingsPanel.BeginOperation();
        try
        {
            if (await PrepareSettingsGameDataAsync(viewModel))
            {
                viewModel.SettingsPanel.CompleteOperation(
                    "Game data was prepared successfully. "
                    + "Press Save to keep this folder.");
            }
        }
        catch (OperationCanceledException) when (
            viewModel.ShutdownToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            viewModel.SettingsPanel.FailOperation(
                $"Game-data preparation failed: {ex.Message}");
        }
    }

    private async void SettingsCaptureStatus_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.SettingsPanel.BeginOperation();
        try
        {
            var settings = viewModel.BuildStartupSettings();
            var result = await viewModel.EnsureSettingsCaptureModeAsync(
                settings,
                viewModel.ShutdownToken);
            if (result.IsRunning)
            {
                viewModel.SettingsPanel.CompleteOperation(
                    result.Message);
            }
            else
            {
                viewModel.SettingsPanel.FailOperation(
                    result.Message);
            }
        }
        catch (OperationCanceledException) when (
            viewModel.ShutdownToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            viewModel.SettingsPanel.FailOperation(
                $"Capture service check failed: {ex.Message}");
        }
    }

    private async void SettingsCheckForUpdate_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.SettingsPanel.BeginOperation();
        try
        {
            var result = await viewModel.CheckForUpdatesNowAsync(viewModel.ShutdownToken);
            viewModel.SettingsPanel.CompleteOperation(
                string.IsNullOrWhiteSpace(result.Message)
                    ? $"Current version: {viewModel.CurrentFooterVersion.FullDisplayTag}"
                    : result.Message);

            if (result.IsUpdateAvailable)
            {
                await ShowUpdateDialogAsync(viewModel, result);
            }
        }
        catch (OperationCanceledException) when (viewModel.ShutdownToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            viewModel.SettingsPanel.FailOperation($"Update check failed: {ex.Message}");
        }
    }

    private void SettingsOpenToolDirectory_Click(
        object? sender,
        RoutedEventArgs e)
    {
        OpenDirectoryInFileManager(AppContext.BaseDirectory);
    }

    private void SettingsOpenUserDataDirectory_Click(
        object? sender,
        RoutedEventArgs e)
    {
        var dataDirectory = Path.GetDirectoryName(LinuxDesktopPaths.GetSettingsPath());
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            Directory.CreateDirectory(dataDirectory);
            OpenDirectoryInFileManager(dataDirectory);
        }
    }

    private async void SettingsBackupNow_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var dataDirectory = Path.GetDirectoryName(LinuxDesktopPaths.GetDashboardStatisticsPath())
                            ?? AppContext.BaseDirectory;
        await viewModel.SettingsPanel.CreateBackupNowAsync(dataDirectory, viewModel.ShutdownToken);
    }

    private void SettingsOpenDebugConsole_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            OpenDebugConsoleWindow(viewModel.DebugConsole);
        }
    }

    private void OpenDebugConsoleWindow(DebugConsoleViewModel viewModel)
    {
        if (_debugConsoleWindow is not null)
        {
            _debugConsoleWindow.Activate();
            return;
        }

        _debugConsoleWindow = new DebugConsoleWindow
        {
            DataContext = viewModel
        };
        _debugConsoleWindow.Closed += (_, _) =>
        {
            if (_debugConsoleWindow is { } win)
            {
                win.DataContext = null;
            }
            _debugConsoleWindow = null;
        };
        _debugConsoleWindow.Show();
    }

    private static void OpenDirectoryInFileManager(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("xdg-open", path)
            {
                UseShellExecute = false
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private async void SettingsSave_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.SettingsPanel.BeginOperation();
        try
        {
            if (!viewModel.HasCatalogOverride
                && !viewModel.IsValidGameFolder(
                    viewModel.SettingsPanel.MainGameFolderPath))
            {
                viewModel.SettingsPanel.FailOperation(
                    viewModel.Translations.SelectCorrectFolder);
                return;
            }

            if (viewModel.IsSettingsGameFolderChanged
                && !await PrepareSettingsGameDataAsync(viewModel))
            {
                return;
            }

            var settings = viewModel.BuildStartupSettings();
            var capture = await viewModel.EnsureSettingsCaptureModeAsync(
                settings,
                viewModel.ShutdownToken);
            if (!capture.IsRunning)
            {
                viewModel.SettingsPanel.FailOperation(
                    capture.Message
                    + " Install the managed helper or select the manual "
                    + "capture-helper workflow.");
                return;
            }

            if (!viewModel.ApplyStartupSettings(
                    settings,
                    out var cultureChanged))
            {
                viewModel.SettingsPanel.FailOperation(
                    "Settings could not be saved.");
                return;
            }

            var message = cultureChanged
                ? "Settings saved. Restart the application to apply the "
                  + "selected language everywhere."
                : "Settings saved.";
            viewModel.SettingsPanel.CompleteOperation(message);
        }
        catch (OperationCanceledException) when (
            viewModel.ShutdownToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            viewModel.SettingsPanel.FailOperation(
                $"Settings could not be saved: {ex.Message}");
        }
    }

    private async Task<bool> PrepareSettingsGameDataAsync(
        MainWindowViewModel viewModel)
    {
        var path = viewModel.SettingsPanel.MainGameFolderPath;
        if (!viewModel.HasCatalogOverride
            && !viewModel.IsValidGameFolder(path))
        {
            viewModel.SettingsPanel.FailOperation(
                viewModel.Translations.SelectCorrectFolder);
            return false;
        }

        var result = await PrepareWithLoadingWindowAsync(
            viewModel,
            path);
        if (viewModel.HasCatalogOverride
            || result.IsUsable)
        {
            return true;
        }

        viewModel.SettingsPanel.FailOperation(result.Message);
        return false;
    }

    private void OnOpenExtendedDashboardWindowRequested(object? sender, EventArgs e)
    {
        OpenDashboardWindow_Click(sender, new RoutedEventArgs());
    }

    private void OpenDashboardWindow_Click(object? sender, RoutedEventArgs e)
    {
        if (_dashboardWindow is not null)
        {
            _dashboardWindow.Activate();
            return;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            vm.SetExtendedDashboardWindowOpen(true);
        }

        _dashboardWindow = new DashboardWindow
        {
            DataContext = DataContext
        };
        _dashboardWindow.Closed += (_, _) =>
        {
            if (_dashboardWindow is { } win)
            {
                win.DataContext = null;
            }
            _dashboardWindow = null;
            if (DataContext is MainWindowViewModel mainVm)
            {
                mainVm.SetExtendedDashboardWindowOpen(false);
            }
        };
        _dashboardWindow.Show();
    }

    private void OpenExtendedDamageMeterRequested(
        object? sender,
        EventArgs e)
    {
        if (sender is DamageMeterControl
            {
                DataContext: DamageMeterPanelViewModel viewModel
            })
        {
            OpenDamageMeterWindow(viewModel);
        }
    }

    private void OpenDamageMeterWindow(
        DamageMeterPanelViewModel viewModel)
    {
        if (_damageMeterWindow is not null)
        {
            _damageMeterWindow.Activate();
            return;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            vm.SetDamageMeterWindowOpen(true);
        }

        _damageMeterWindow = new DamageMeterWindow
        {
            DataContext = viewModel
        };
        _damageMeterWindow.Closed += (_, _) =>
        {
            if (_damageMeterWindow is { } win)
            {
                win.DataContext = null;
            }
            _damageMeterWindow = null;
            if (DataContext is MainWindowViewModel mainVm)
            {
                mainVm.SetDamageMeterWindowOpen(false);
            }
        };
        _damageMeterWindow.Show();
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnGameWatcherShowWindowRequested(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_trayIconController is not null)
            {
                _trayIconController.RestoreFromTray();
                return;
            }

            if (!IsVisible)
            {
                Show();
            }

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
        });
    }

    private void OnGameWatcherHideWindowRequested(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_trayIconController is not null
                && _trayIconController.TryHideToTray(minimizeToTrayEnabled: true))
            {
                return;
            }

            WindowState = WindowState.Minimized;
        });
    }

    private void InitializeSystemTray(MainWindowViewModel viewModel)
    {
        if (_trayIconController is not null)
        {
            return;
        }

        var controller = new LinuxTrayIconController(
            this,
            exitApplication: () => Dispatcher.UIThread.Post(Close));
        if (controller.TryInitialize())
        {
            _trayIconController = controller;
            controller.TryStartInTray(viewModel.ShouldStartInSystemTray);
        }
        else
        {
            controller.Dispose();
        }
    }

    private void MinimizeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && _trayIconController is not null
            && _trayIconController.TryHideToTray(viewModel.IsMinimizeToSystemTrayActive))
        {
            return;
        }

        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            MaximizeButton_Click(sender, e);
            return;
        }

        BeginMoveDrag(e);
    }

    private void DonationControl_ExternalLinkRequested(object? sender, Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            OpenExternalUrl(uri);
        }
    }

    private void FooterLink_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value }
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps)
        {
            OpenExternalUrl(uri);
        }
    }

    private async void FooterVersion_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || DataContext is not MainWindowViewModel viewModel
            || !viewModel.IsFooterUpdateAvailable)
        {
            return;
        }

        e.Handled = true;
        await OpenAvailableUpdateAsync(viewModel);
    }

    private async void FooterUpdateButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || !viewModel.IsFooterUpdateAvailable)
        {
            return;
        }

        await OpenAvailableUpdateAsync(viewModel);
    }

    private async Task OpenAvailableUpdateAsync(MainWindowViewModel viewModel)
    {
        if (viewModel.LatestUpdateResult is { IsUpdateAvailable: true } update)
        {
            await ShowUpdateDialogAsync(viewModel, update);
            return;
        }

        if (viewModel.TryGetFooterUpdatePage(out var releasePage) && releasePage is not null)
        {
            OpenExternalUrl(releasePage);
        }
    }

    private async Task ShowUpdateDialogAsync(
        MainWindowViewModel viewModel,
        LinuxReleaseUpdateResult update)
    {
        var dialog = new UpdateDialogWindow(
            update,
            viewModel.CurrentFooterVersion,
            viewModel.SharedHttpClient);
        var updated = await dialog.ShowDialog<bool>(this);
        if (updated && dialog.UpdateSucceededAndShouldRestart)
        {
            await viewModel.ShutdownAsync();
            LinuxSelfUpdateService.TryRelaunchUpdatedApp(dialog.DetectedInstallMethod);
            Close();
        }
    }

    private async void CopyPartyToClipboard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var text = viewModel.PartyClipboardText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private static void OpenExternalUrl(Uri uri)
    {
        if (uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore missing desktop URL opener (xdg-open).
        }
    }
}
