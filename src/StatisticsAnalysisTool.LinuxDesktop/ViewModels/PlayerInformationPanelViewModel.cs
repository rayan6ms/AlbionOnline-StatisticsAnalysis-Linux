using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.DamageMeter;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class PlayerProfileCardViewModel : INotifyPropertyChanged
{
    private IImage? _avatarBitmap;
    private IImage? _avatarRingBitmap;

    public static PlayerProfileCardViewModel Empty(DashboardTranslations translations) =>
        new(null, translations);

    public PlayerProfileCardViewModel(
        CurrentPlayerInformationProfile? profile,
        DashboardTranslations translations,
        Func<string, CancellationToken, Task<IImage?>>? avatarImageResolver = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(translations);
        Translations = translations;
        var culture = translations.Culture;

        if (profile is null || !profile.HasData)
        {
            HasData = false;
            return;
        }

        HasData = true;
        var d = profile.Details;
        var s = profile.SearchEntry;
        var l = d.LifetimeStatistics;

        Name = d.Name;
        Id = d.Id;
        GuildName = string.IsNullOrWhiteSpace(d.GuildName) ? "-" : d.GuildName;
        AllianceName = string.IsNullOrWhiteSpace(d.AllianceName) ? "-" : d.AllianceName;
        ServerName = profile.ServerName;
        Avatar = string.IsNullOrWhiteSpace(d.Avatar) ? "-" : d.Avatar;
        AvatarRing = string.IsNullOrWhiteSpace(d.AvatarRing) ? "-" : d.AvatarRing;
        AvatarImageUrl = profile.AvatarImageUrl;
        AvatarRingImageUrl = profile.AvatarRingImageUrl;
        TimestampText = profile.TimestampUtc.ToLocalTime().ToString("g", culture);

        KillFameText = Short(d.KillFame, culture);
        DeathFameText = Short(d.DeathFame, culture);
        FameRatioText = string.Format(culture, "{0:N2}", d.FameRatio);
        TotalKillsText = string.Format(culture, "{0:N0}", s.TotalKills ?? 0UL);
        GvgKillsText = string.Format(culture, "{0:N0}", s.GvgKills ?? 0UL);
        GvgWonText = string.Format(culture, "{0:N0}", s.GvgWon ?? 0UL);

        PveRoyalText = Short(l.Pve.Royal, culture);
        PveOutlandsText = Short(l.Pve.Outlands, culture);
        PveHellgateText = Short(l.Pve.Hellgate, culture);
        PveTotalText = Short(l.Pve.Total, culture);
        CrystalLeagueText = Short(l.CrystalLeague, culture);

        GatheringAllTotalText = Short(l.Gathering.All.Total, culture);
        FiberRoyalText = Short(l.Gathering.Fiber.Royal, culture);
        FiberOutlandsText = Short(l.Gathering.Fiber.Outlands, culture);
        FiberTotalText = Short(l.Gathering.Fiber.Total, culture);

        HideRoyalText = Short(l.Gathering.Hide.Royal, culture);
        HideOutlandsText = Short(l.Gathering.Hide.Outlands, culture);
        HideTotalText = Short(l.Gathering.Hide.Total, culture);

        OreRoyalText = Short(l.Gathering.Ore.Royal, culture);
        OreOutlandsText = Short(l.Gathering.Ore.Outlands, culture);
        OreTotalText = Short(l.Gathering.Ore.Total, culture);

        RockRoyalText = Short(l.Gathering.Rock.Royal, culture);
        RockOutlandsText = Short(l.Gathering.Rock.Outlands, culture);
        RockTotalText = Short(l.Gathering.Rock.Total, culture);

        WoodRoyalText = Short(l.Gathering.Wood.Royal, culture);
        WoodOutlandsText = Short(l.Gathering.Wood.Outlands, culture);
        WoodTotalText = Short(l.Gathering.Wood.Total, culture);

        if (avatarImageResolver is not null && !cancellationToken.IsCancellationRequested)
        {
            _avatarBitmap = ResolveAvatar(AvatarImageUrl, avatarImageResolver, img => AvatarBitmap = img, cancellationToken);
            _avatarRingBitmap = ResolveAvatar(AvatarRingImageUrl, avatarImageResolver, img => AvatarRingBitmap = img, cancellationToken);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }
    public bool HasData { get; }
    public string Name { get; } = string.Empty;
    public string Id { get; } = string.Empty;
    public string GuildName { get; } = "-";
    public string AllianceName { get; } = "-";
    public string ServerName { get; } = string.Empty;
    public string Avatar { get; } = "-";
    public string AvatarRing { get; } = "-";
    public string AvatarImageUrl { get; } = string.Empty;
    public string AvatarRingImageUrl { get; } = string.Empty;
    public string TimestampText { get; } = string.Empty;

    public IImage? AvatarBitmap
    {
        get => _avatarBitmap;
        private set
        {
            if (ReferenceEquals(_avatarBitmap, value))
            {
                return;
            }

            _avatarBitmap = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvatarBitmap)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasAvatarBitmap)));
        }
    }

    public bool HasAvatarBitmap => _avatarBitmap is not null;

    public IImage? AvatarRingBitmap
    {
        get => _avatarRingBitmap;
        private set
        {
            if (ReferenceEquals(_avatarRingBitmap, value))
            {
                return;
            }

            _avatarRingBitmap = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvatarRingBitmap)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasAvatarRingBitmap)));
        }
    }

    public bool HasAvatarRingBitmap => _avatarRingBitmap is not null;

    public string KillFameText { get; } = "0";
    public string DeathFameText { get; } = "0";
    public string FameRatioText { get; } = "0.00";
    public string TotalKillsText { get; } = "0";
    public string GvgKillsText { get; } = "0";
    public string GvgWonText { get; } = "0";

    public string PveRoyalText { get; } = "0";
    public string PveOutlandsText { get; } = "0";
    public string PveHellgateText { get; } = "0";
    public string PveTotalText { get; } = "0";
    public string CrystalLeagueText { get; } = "0";
    public string GatheringAllTotalText { get; } = "0";

    public string FiberRoyalText { get; } = "0";
    public string FiberOutlandsText { get; } = "0";
    public string FiberTotalText { get; } = "0";
    public string HideRoyalText { get; } = "0";
    public string HideOutlandsText { get; } = "0";
    public string HideTotalText { get; } = "0";
    public string OreRoyalText { get; } = "0";
    public string OreOutlandsText { get; } = "0";
    public string OreTotalText { get; } = "0";
    public string RockRoyalText { get; } = "0";
    public string RockOutlandsText { get; } = "0";
    public string RockTotalText { get; } = "0";
    public string WoodRoyalText { get; } = "0";
    public string WoodOutlandsText { get; } = "0";
    public string WoodTotalText { get; } = "0";

    private static IImage? ResolveAvatar(
        string imageUrl,
        Func<string, CancellationToken, Task<IImage?>> resolver,
        Action<IImage> apply,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        var loadTask = resolver(imageUrl, cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            return loadTask.Result;
        }

        _ = AwaitAvatarAsync(loadTask, apply, cancellationToken);
        return null;
    }

    private static async Task AwaitAvatarAsync(
        Task<IImage?> loadTask,
        Action<IImage> apply,
        CancellationToken cancellationToken)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is null || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                apply(image);
            }
            else
            {
                Dispatcher.UIThread.Post(() => apply(image));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static string Short(double value, CultureInfo culture) =>
        CurrentDamageMeterYourStatsFactory.FormatShortNumber(value, culture);
}

internal sealed class PlayerInformationPanelViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly DashboardTranslations _translations;
    private readonly CurrentPlayerInformationHost _host;
    private readonly Func<string, CancellationToken, Task<IImage?>>? _avatarImageResolver;
    private readonly CancellationToken _cancellationToken;
    private string _searchText = string.Empty;
    private CurrentPlayerInformationServerOption _selectedSearchServer;
    private int _selectedPlayerTabIndex;
    private bool _isSearchInProgress;
    private bool _isSearchResultOpen;
    private PlayerProfileCardViewModel _searchedProfile;
    private PlayerProfileCardViewModel _localProfile;
    private string? _lastError;

    public PlayerInformationPanelViewModel(
        DashboardTranslations translations,
        IPlayerInformationSource source,
        AlbionServerLocation currentDetectedServer = AlbionServerLocation.Unknown,
        AlbionServerLocation startupServer = AlbionServerLocation.Europe,
        ICurrentPlayerInformationAvatarSource? avatarSource = null,
        TimeSpan? searchDelay = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<string, CancellationToken, Task<IImage?>>? avatarImageResolver = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(translations);
        ArgumentNullException.ThrowIfNull(source);

        _translations = translations;
        _avatarImageResolver = avatarImageResolver;
        _cancellationToken = cancellationToken;
        SearchServers =
        [
            new(AlbionServerLocation.America, translations.AmericaServer),
            new(AlbionServerLocation.Asia, translations.AsiaServer),
            new(AlbionServerLocation.Europe, translations.EuropeServer)
        ];

        _host = new CurrentPlayerInformationHost(
            source,
            avatarSource: avatarSource,
            currentDetectedServer: currentDetectedServer,
            startupServer: startupServer,
            utcNow: utcNow,
            resolveServerName: ResolveServerName,
            searchDelay: searchDelay);

        var initial = _host.GetState();
        _selectedSearchServer = SearchServers.FirstOrDefault(
                                    x => x.ServerLocation == initial.SelectedSearchServer)
                                ?? SearchServers[2];
        _searchedProfile = PlayerProfileCardViewModel.Empty(translations);
        _localProfile = PlayerProfileCardViewModel.Empty(translations);
        ApplyState(initial);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations => _translations;
    public IReadOnlyList<CurrentPlayerInformationServerOption> SearchServers { get; }
    public ObservableCollection<PlayerInformationSearchEntry> SearchSuggestions { get; } = [];

    public string SearchText
    {
        get => _searchText;
        set => SetField(ref _searchText, value ?? string.Empty);
    }

    public CurrentPlayerInformationServerOption SelectedSearchServer
    {
        get => _selectedSearchServer;
        set
        {
            if (value is null || ReferenceEquals(_selectedSearchServer, value))
            {
                return;
            }

            _selectedSearchServer = value;
            OnPropertyChanged();
            ApplyState(_host.SelectSearchServer(value.ServerLocation));
        }
    }

    public int SelectedPlayerTabIndex
    {
        get => _selectedPlayerTabIndex;
        set
        {
            var clamped = value == 1 ? 1 : 0;
            if (_selectedPlayerTabIndex == clamped)
            {
                return;
            }

            _selectedPlayerTabIndex = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSearchedPlayerTabSelected));
            OnPropertyChanged(nameof(IsLocalPlayerTabSelected));
            OnPropertyChanged(nameof(IsSearchInputEnabled));
            ApplyState(_host.SelectTab(clamped));
        }
    }

    public bool IsSearchedPlayerTabSelected => SelectedPlayerTabIndex == 0;
    public bool IsLocalPlayerTabSelected => SelectedPlayerTabIndex == 1;
    public bool IsSearchInputEnabled => IsSearchedPlayerTabSelected && !IsSearchInProgress;

    public bool IsSearchInProgress
    {
        get => _isSearchInProgress;
        private set
        {
            if (SetField(ref _isSearchInProgress, value))
            {
                OnPropertyChanged(nameof(IsSearchInputEnabled));
            }
        }
    }

    public bool IsSearchResultOpen
    {
        get => _isSearchResultOpen;
        set => SetField(ref _isSearchResultOpen, value);
    }

    public PlayerProfileCardViewModel SearchedProfile
    {
        get => _searchedProfile;
        private set => SetField(ref _searchedProfile, value);
    }

    public PlayerProfileCardViewModel LocalProfile
    {
        get => _localProfile;
        private set => SetField(ref _localProfile, value);
    }

    public string? LastError
    {
        get => _lastError;
        private set => SetField(ref _lastError, value);
    }

    public async Task UpdateSearchTextAsync(
        string? searchText,
        CancellationToken cancellationToken = default)
    {
        SearchText = searchText ?? string.Empty;
        if (SelectedPlayerTabIndex != 0)
        {
            SelectedPlayerTabIndex = 0;
        }

        IsSearchInProgress = SearchText.Trim().Length >= CurrentPlayerInformationV10Rules.MinimumSearchTextLength;
        var state = await _host.UpdateSearchSuggestionsAsync(SearchText, cancellationToken);
        ApplyState(state);
    }

    public async Task SelectSearchSuggestionAsync(
        PlayerInformationSearchEntry? entry,
        CancellationToken cancellationToken = default)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.Id))
        {
            return;
        }

        IsSearchResultOpen = false;
        IsSearchInProgress = true;
        var state = await _host.LoadSearchedPlayerAsync(entry, cancellationToken);
        ApplyState(state);
    }

    public void CancelSearch()
    {
        ApplyState(_host.CancelSearch());
    }

    public async Task LoadLocalPlayerAsync(
        string? playerName,
        int exactMatchLineNumber = 0,
        CancellationToken cancellationToken = default)
    {
        var state = await _host.LoadLocalPlayerAsync(
            playerName,
            exactMatchLineNumber,
            cancellationToken);
        ApplyState(state);
    }

    public async Task OnDetectedServerChangedAsync(
        AlbionServerLocation newServer,
        int exactMatchLineNumber = 0,
        CancellationToken cancellationToken = default)
    {
        var state = await _host.OnDetectedServerChangedAsync(
            newServer,
            exactMatchLineNumber,
            cancellationToken);
        ApplyState(state);
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private void ApplyState(CurrentPlayerInformationHostState state)
    {
        var serverOption = SearchServers.FirstOrDefault(
            x => x.ServerLocation == state.SelectedSearchServer);
        if (serverOption is not null && !ReferenceEquals(_selectedSearchServer, serverOption))
        {
            _selectedSearchServer = serverOption;
            OnPropertyChanged(nameof(SelectedSearchServer));
        }

        if (_selectedPlayerTabIndex != state.SelectedPlayerTabIndex)
        {
            _selectedPlayerTabIndex = state.SelectedPlayerTabIndex;
            OnPropertyChanged(nameof(SelectedPlayerTabIndex));
            OnPropertyChanged(nameof(IsSearchedPlayerTabSelected));
            OnPropertyChanged(nameof(IsLocalPlayerTabSelected));
        }

        IsSearchInProgress = state.IsSearchInProgress;
        IsSearchResultOpen = state.IsSearchResultOpen;

        SearchSuggestions.Clear();
        foreach (var suggestion in state.SearchSuggestions)
        {
            SearchSuggestions.Add(suggestion);
        }

        if (!Equals(_lastSearchedProfile, state.SearchedProfile))
        {
            _lastSearchedProfile = state.SearchedProfile;
            SearchedProfile = new PlayerProfileCardViewModel(
                state.SearchedProfile,
                _translations,
                _avatarImageResolver,
                _cancellationToken);
        }

        if (!Equals(_lastLocalProfile, state.LocalProfile))
        {
            _lastLocalProfile = state.LocalProfile;
            LocalProfile = new PlayerProfileCardViewModel(
                state.LocalProfile,
                _translations,
                _avatarImageResolver,
                _cancellationToken);
        }

        LastError = state.LastError;
    }

    private CurrentPlayerInformationProfile? _lastSearchedProfile;
    private CurrentPlayerInformationProfile? _lastLocalProfile;

    private string ResolveServerName(AlbionServerLocation server) => server switch
    {
        AlbionServerLocation.America => _translations.AmericaServer,
        AlbionServerLocation.Asia => _translations.AsiaServer,
        AlbionServerLocation.Europe => _translations.EuropeServer,
        _ => string.Empty
    };

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
