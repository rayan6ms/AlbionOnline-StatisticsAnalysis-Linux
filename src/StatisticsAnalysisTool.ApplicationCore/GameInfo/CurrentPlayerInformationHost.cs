using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.GameInfo;

public sealed record CurrentPlayerInformationAvatarFallback(
    string? Avatar,
    string? AvatarRing);

public interface ICurrentPlayerInformationAvatarSource
{
    Task<CurrentPlayerInformationAvatarFallback?> GetLatestDeathAvatarAsync(
        AlbionServerLocation server,
        string playerId,
        CancellationToken cancellationToken = default);

    Task<CurrentPlayerInformationAvatarFallback?> GetLatestKillAvatarAsync(
        AlbionServerLocation server,
        string playerId,
        CancellationToken cancellationToken = default);
}

public sealed record CurrentPlayerInformationServerOption(
    AlbionServerLocation ServerLocation,
    string DisplayName);

public sealed record CurrentPlayerInformationProfile(
    DateTimeOffset TimestampUtc,
    AlbionServerLocation ServerLocation,
    string ServerName,
    PlayerInformationSearchEntry SearchEntry,
    PlayerInformationDetails Details)
{
    public bool HasData => !string.IsNullOrWhiteSpace(Details?.Id);
    public string AvatarImageUrl => CurrentPlayerInformationV10Rules.GetAvatarAssetUrl(Details?.Avatar);
    public string AvatarRingImageUrl => CurrentPlayerInformationV10Rules.GetAvatarAssetUrl(Details?.AvatarRing);
}

public sealed record CurrentPlayerInformationHostState(
    AlbionServerLocation SelectedSearchServer,
    int SelectedPlayerTabIndex,
    bool IsSearchInProgress,
    bool IsSearchResultOpen,
    IReadOnlyList<PlayerInformationSearchEntry> SearchSuggestions,
    CurrentPlayerInformationProfile? SearchedProfile,
    CurrentPlayerInformationProfile? LocalProfile,
    string? LastError)
{
    public bool IsSearchedPlayerTabSelected => SelectedPlayerTabIndex == 0;
    public bool IsLocalPlayerTabSelected => SelectedPlayerTabIndex == 1;
    public bool IsSearchInputEnabled => IsSearchedPlayerTabSelected && !IsSearchInProgress;
}

public static class CurrentPlayerInformationV10Rules
{
    public const int MinimumSearchTextLength = 3;
    public const string AvatarAssetBaseUrl = "https://www.albiondatabase.com/icons/avatars/";
    public static readonly TimeSpan DefaultSearchDelay = TimeSpan.FromMilliseconds(250);

    public static bool IsKnownServer(AlbionServerLocation server) =>
        server is AlbionServerLocation.America
            or AlbionServerLocation.Asia
            or AlbionServerLocation.Europe;

    public static AlbionServerLocation ResolveInitialSearchServer(
        AlbionServerLocation currentServer,
        AlbionServerLocation startupServer)
    {
        if (IsKnownServer(currentServer))
        {
            return currentServer;
        }

        return IsKnownServer(startupServer)
            ? startupServer
            : AlbionServerLocation.Europe;
    }

    public static string GetAvatarAssetUrl(string? identifier)
    {
        return string.IsNullOrWhiteSpace(identifier)
            ? string.Empty
            : $"{AvatarAssetBaseUrl}{Uri.EscapeDataString(identifier)}.png";
    }

    public static string DefaultServerName(AlbionServerLocation server) => server switch
    {
        AlbionServerLocation.America => "America",
        AlbionServerLocation.Asia => "Asia",
        AlbionServerLocation.Europe => "Europe",
        _ => string.Empty
    };

    public static PlayerInformationDetails ApplyAvatarFallback(
        PlayerInformationDetails details,
        string? fallbackAvatar,
        string? fallbackAvatarRing)
    {
        ArgumentNullException.ThrowIfNull(details);
        var avatar = string.IsNullOrWhiteSpace(details.Avatar)
            ? fallbackAvatar ?? string.Empty
            : details.Avatar;
        var avatarRing = string.IsNullOrWhiteSpace(details.AvatarRing)
            ? fallbackAvatarRing ?? string.Empty
            : details.AvatarRing;
        return details with { Avatar = avatar, AvatarRing = avatarRing };
    }

    public static bool HasCompleteAvatar(PlayerInformationDetails details) =>
        !string.IsNullOrWhiteSpace(details.Avatar)
        && !string.IsNullOrWhiteSpace(details.AvatarRing);
}

public sealed class CurrentPlayerInformationHost : IDisposable
{
    private readonly object _sync = new();
    private readonly IPlayerInformationSource _source;
    private readonly ICurrentPlayerInformationAvatarSource? _avatarSource;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<AlbionServerLocation, string> _resolveServerName;
    private readonly TimeSpan _searchDelay;

    private AlbionServerLocation _currentDetectedServer;
    private AlbionServerLocation _selectedSearchServer;
    private int _selectedPlayerTabIndex;
    private CancellationTokenSource? _activeSearchCts;
    private bool _isSearchInProgress;
    private bool _isSearchResultOpen;
    private IReadOnlyList<PlayerInformationSearchEntry> _searchSuggestions = [];
    private CurrentPlayerInformationProfile? _searchedProfile;
    private CurrentPlayerInformationProfile? _localProfile;
    private string? _lastError;
    private int _searchSuggestionRequestVersion;
    private int _searchedPlayerRequestVersion;
    private readonly record struct LocalPlayerLookupKey(
        AlbionServerLocation ServerLocation,
        string PlayerName,
        int ExactMatchLineNumber);

    private readonly CancellationTokenSource _disposeCts = new();
    private string _localPlayerName = string.Empty;
    private LocalPlayerLookupKey? _inFlightLocalLookupKey;
    private Task? _inFlightLocalLookupTask;

    public CurrentPlayerInformationHost(
        IPlayerInformationSource source,
        ICurrentPlayerInformationAvatarSource? avatarSource = null,
        AlbionServerLocation currentDetectedServer = AlbionServerLocation.Unknown,
        AlbionServerLocation startupServer = AlbionServerLocation.Unknown,
        Func<DateTimeOffset>? utcNow = null,
        Func<AlbionServerLocation, string>? resolveServerName = null,
        TimeSpan? searchDelay = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _avatarSource = avatarSource;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _resolveServerName = resolveServerName ?? CurrentPlayerInformationV10Rules.DefaultServerName;
        _searchDelay = searchDelay ?? CurrentPlayerInformationV10Rules.DefaultSearchDelay;
        _currentDetectedServer = currentDetectedServer;
        _selectedSearchServer = CurrentPlayerInformationV10Rules.ResolveInitialSearchServer(
            currentDetectedServer,
            startupServer);
    }

    public CurrentPlayerInformationHostState GetState()
    {
        lock (_sync)
        {
            return CreateStateLocked();
        }
    }

    public CurrentPlayerInformationHostState SelectSearchServer(AlbionServerLocation server)
    {
        if (!CurrentPlayerInformationV10Rules.IsKnownServer(server))
        {
            return GetState();
        }

        lock (_sync)
        {
            if (_selectedSearchServer == server)
            {
                return CreateStateLocked();
            }

            _selectedSearchServer = server;
            CancelSearchLocked();
            _searchSuggestions = [];
            _searchedProfile = null;
            return CreateStateLocked();
        }
    }

    public CurrentPlayerInformationHostState SelectTab(int tabIndex)
    {
        lock (_sync)
        {
            if (_selectedPlayerTabIndex == tabIndex)
            {
                return CreateStateLocked();
            }

            _selectedPlayerTabIndex = tabIndex;
            if (tabIndex == 1)
            {
                CancelSearchLocked();
            }

            return CreateStateLocked();
        }
    }

    public CurrentPlayerInformationHostState CancelSearch()
    {
        lock (_sync)
        {
            CancelSearchLocked();
            return CreateStateLocked();
        }
    }

    public async Task<CurrentPlayerInformationHostState> UpdateSearchSuggestionsAsync(
        string? searchText,
        CancellationToken cancellationToken = default)
    {
        int requestVersion;
        AlbionServerLocation selectedServer;
        var normalized = searchText?.Trim() ?? string.Empty;

        lock (_sync)
        {
            requestVersion = ++_searchSuggestionRequestVersion;
            CancelActiveSearchLocked();
            _searchSuggestions = [];
            _isSearchResultOpen = false;
            _lastError = null;
            selectedServer = _selectedSearchServer;

            if (normalized.Length < CurrentPlayerInformationV10Rules.MinimumSearchTextLength
                || !CurrentPlayerInformationV10Rules.IsKnownServer(selectedServer))
            {
                return CreateStateLocked();
            }
        }

        if (_searchDelay > TimeSpan.Zero)
        {
            await Task.Delay(_searchDelay, cancellationToken).ConfigureAwait(false);
        }

        CancellationTokenSource cts;
        lock (_sync)
        {
            if (requestVersion != _searchSuggestionRequestVersion
                || _selectedSearchServer != selectedServer
                || _selectedPlayerTabIndex != 0)
            {
                return CreateStateLocked();
            }

            cts = BeginSearchLocked(cancellationToken);
        }

        try
        {
            var results = await _source.SearchAsync(selectedServer, normalized, cts.Token)
                .ConfigureAwait(false);

            lock (_sync)
            {
                if (!cts.IsCancellationRequested
                    && requestVersion == _searchSuggestionRequestVersion
                    && _selectedSearchServer == selectedServer)
                {
                    _searchSuggestions = results ?? [];
                    _isSearchResultOpen = _searchSuggestions.Count > 0;
                    _lastError = null;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                if (requestVersion == _searchSuggestionRequestVersion)
                {
                    _lastError = ex.Message;
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                CompleteSearchLocked(cts);
            }
        }

        return GetState();
    }

    public async Task<CurrentPlayerInformationHostState> LoadSearchedPlayerAsync(
        PlayerInformationSearchEntry? searchPlayer,
        CancellationToken cancellationToken = default)
    {
        if (searchPlayer is null || string.IsNullOrWhiteSpace(searchPlayer.Id))
        {
            return GetState();
        }

        int requestVersion;
        AlbionServerLocation selectedServer;
        CancellationTokenSource cts;

        lock (_sync)
        {
            CancelSearchLocked();
            _isSearchResultOpen = false;
            _selectedPlayerTabIndex = 0;
            requestVersion = ++_searchedPlayerRequestVersion;
            selectedServer = _selectedSearchServer;
            _lastError = null;
            cts = BeginSearchLocked(cancellationToken);
        }

        try
        {
            var profile = await LoadProfileAsync(searchPlayer, selectedServer, cts.Token)
                .ConfigureAwait(false);
            lock (_sync)
            {
                if (requestVersion == _searchedPlayerRequestVersion
                    && !cts.IsCancellationRequested
                    && _selectedSearchServer == selectedServer)
                {
                    _searchedProfile = profile;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                if (requestVersion == _searchedPlayerRequestVersion)
                {
                    _lastError = ex.Message;
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                CompleteSearchLocked(cts);
            }
        }

        return GetState();
    }

    public async Task<CurrentPlayerInformationHostState> LoadLocalPlayerAsync(
        string? playerName,
        int exactMatchLineNumber = 0,
        CancellationToken cancellationToken = default)
    {
        var normalized = playerName?.Trim() ?? string.Empty;
        LocalPlayerLookupKey key;
        Task lookupTask;
        TaskCompletionSource? startedTcs = null;

        lock (_sync)
        {
            _localPlayerName = normalized;
            var serverLocation = _currentDetectedServer;

            if (string.IsNullOrWhiteSpace(normalized)
                || !CurrentPlayerInformationV10Rules.IsKnownServer(serverLocation))
            {
                _localProfile = null;
                return CreateStateLocked();
            }

            if (_localProfile is not null
                && string.Equals(_localProfile.SearchEntry.Name, normalized, StringComparison.Ordinal)
                && _localProfile.ServerLocation == serverLocation)
            {
                return CreateStateLocked();
            }

            key = new LocalPlayerLookupKey(
                serverLocation,
                normalized,
                exactMatchLineNumber);
            if (_inFlightLocalLookupKey == key && _inFlightLocalLookupTask is { } existingTask)
            {
                lookupTask = existingTask;
            }
            else
            {
                startedTcs = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                lookupTask = startedTcs.Task;
                _inFlightLocalLookupKey = key;
                _inFlightLocalLookupTask = lookupTask;
            }
        }

        if (startedTcs is not null)
        {
            _ = ExecuteLocalPlayerLookupAsync(key, startedTcs);
        }

        await lookupTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        return GetState();
    }

    private async Task ExecuteLocalPlayerLookupAsync(
        LocalPlayerLookupKey key,
        TaskCompletionSource completion)
    {
        CancellationToken hostToken = CancellationToken.None;
        try
        {
            hostToken = _disposeCts.Token;
            var searchResults = await _source.SearchAsync(
                    key.ServerLocation,
                    key.PlayerName,
                    hostToken)
                .ConfigureAwait(false);
            var selected = SelectLocalPlayer(
                searchResults,
                key.PlayerName,
                key.ExactMatchLineNumber);
            var profile = selected is not null
                ? await LoadProfileAsync(selected, key.ServerLocation, hostToken)
                    .ConfigureAwait(false)
                : null;

            lock (_sync)
            {
                if (_currentDetectedServer == key.ServerLocation
                    && string.Equals(_localPlayerName, key.PlayerName, StringComparison.Ordinal))
                {
                    _localProfile = profile;
                    _lastError = null;
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (OperationCanceledException) when (hostToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                if (_currentDetectedServer == key.ServerLocation
                    && string.Equals(_localPlayerName, key.PlayerName, StringComparison.Ordinal))
                {
                    _lastError = ex.Message;
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_inFlightLocalLookupTask, completion.Task))
                {
                    _inFlightLocalLookupKey = null;
                    _inFlightLocalLookupTask = null;
                }
            }

            completion.TrySetResult();
        }
    }

    public async Task<CurrentPlayerInformationHostState> OnDetectedServerChangedAsync(
        AlbionServerLocation newServer,
        int exactMatchLineNumber = 0,
        CancellationToken cancellationToken = default)
    {
        string playerName;
        lock (_sync)
        {
            _currentDetectedServer = newServer;
            playerName = _localPlayerName;
            if (!CurrentPlayerInformationV10Rules.IsKnownServer(newServer))
            {
                _localProfile = null;
                return CreateStateLocked();
            }
        }

        if (string.IsNullOrWhiteSpace(playerName))
        {
            return GetState();
        }

        return await LoadLocalPlayerAsync(playerName, exactMatchLineNumber, cancellationToken)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            CancelActiveSearchLocked();
            _inFlightLocalLookupKey = null;
            _inFlightLocalLookupTask = null;
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _disposeCts.Dispose();
    }

    private async Task<CurrentPlayerInformationProfile?> LoadProfileAsync(
        PlayerInformationSearchEntry searchPlayer,
        AlbionServerLocation serverLocation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(searchPlayer.Id))
        {
            return null;
        }

        var details = await _source.GetDetailsAsync(serverLocation, searchPlayer.Id, cancellationToken)
            .ConfigureAwait(false);
        if (details is null || string.IsNullOrWhiteSpace(details.Id))
        {
            return null;
        }

        details = CurrentPlayerInformationV10Rules.ApplyAvatarFallback(
            details,
            searchPlayer.Avatar,
            searchPlayer.AvatarRing);

        if (_avatarSource is not null
            && !CurrentPlayerInformationV10Rules.HasCompleteAvatar(details))
        {
            var deathAvatar = await _avatarSource.GetLatestDeathAvatarAsync(
                    serverLocation,
                    searchPlayer.Id,
                    cancellationToken)
                .ConfigureAwait(false);
            if (deathAvatar is not null)
            {
                details = CurrentPlayerInformationV10Rules.ApplyAvatarFallback(
                    details,
                    deathAvatar.Avatar,
                    deathAvatar.AvatarRing);
            }

            if (!CurrentPlayerInformationV10Rules.HasCompleteAvatar(details))
            {
                var killAvatar = await _avatarSource.GetLatestKillAvatarAsync(
                        serverLocation,
                        searchPlayer.Id,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (killAvatar is not null)
                {
                    details = CurrentPlayerInformationV10Rules.ApplyAvatarFallback(
                        details,
                        killAvatar.Avatar,
                        killAvatar.AvatarRing);
                }
            }
        }

        return new CurrentPlayerInformationProfile(
            TimestampUtc: _utcNow(),
            ServerLocation: serverLocation,
            ServerName: _resolveServerName(serverLocation),
            SearchEntry: searchPlayer,
            Details: details);
    }

    private static PlayerInformationSearchEntry? SelectLocalPlayer(
        IReadOnlyList<PlayerInformationSearchEntry> players,
        string playerName,
        int exactMatchLineNumber)
    {
        var exactCount = players.Count(p =>
            string.Equals(p.Name, playerName, StringComparison.Ordinal));
        if (exactCount > 1 && exactMatchLineNumber > 0)
        {
            return players.ElementAtOrDefault(exactMatchLineNumber);
        }

        return players.FirstOrDefault(p =>
            string.Equals(p.Name, playerName, StringComparison.Ordinal));
    }

    private void CancelSearchLocked()
    {
        _searchSuggestionRequestVersion++;
        _searchedPlayerRequestVersion++;
        CancelActiveSearchLocked();
        _isSearchResultOpen = false;
    }

    private CancellationTokenSource BeginSearchLocked(CancellationToken externalToken)
    {
        CancelActiveSearchLocked();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        _activeSearchCts = cts;
        _isSearchInProgress = true;
        return cts;
    }

    private void CompleteSearchLocked(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_activeSearchCts, cts))
        {
            _activeSearchCts = null;
            _isSearchInProgress = false;
        }

        cts.Dispose();
    }

    private void CancelActiveSearchLocked()
    {
        var cts = _activeSearchCts;
        _activeSearchCts = null;
        if (cts is not null && !cts.IsCancellationRequested)
        {
            cts.Cancel();
        }

        _isSearchInProgress = false;
    }

    private CurrentPlayerInformationHostState CreateStateLocked() => new(
        SelectedSearchServer: _selectedSearchServer,
        SelectedPlayerTabIndex: _selectedPlayerTabIndex,
        IsSearchInProgress: _isSearchInProgress,
        IsSearchResultOpen: _isSearchResultOpen,
        SearchSuggestions: _searchSuggestions,
        SearchedProfile: _searchedProfile,
        LocalProfile: _localProfile,
        LastError: _lastError);
}
