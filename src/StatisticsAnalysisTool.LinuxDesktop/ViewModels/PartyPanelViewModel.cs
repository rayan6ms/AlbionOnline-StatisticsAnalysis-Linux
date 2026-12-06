using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.Party;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record PartySpellIconViewModel(
    int SpellId,
    string LocalizationName,
    IImage? Icon);

internal sealed class PartyMemberRowViewModel : INotifyPropertyChanged
{
    private static readonly IBrush TextPrimaryBrush = new ImmutableSolidColorBrush(Color.Parse("#FFF3F6F8"));
    private static readonly IBrush AccentYellow1Brush = new ImmutableSolidColorBrush(Color.Parse("#FFF2B83B"));
    private static readonly IBrush AccentBlue2Brush = new ImmutableSolidColorBrush(Color.Parse("#FF78C2EE"));
    private static readonly IBrush AccentGreen2Brush = new ImmutableSolidColorBrush(Color.Parse("#FF64E38E"));
    private static readonly IBrush AccentRed2Brush = new ImmutableSolidColorBrush(Color.Parse("#FFFC6163"));

    private readonly Action<Guid, bool> _onDeathAlertChanged;
    private bool _isDeathAlertActive;
    private bool _isSpellsVisible;
    private IImage? _mainHandIcon;
    private IImage? _offHandIcon;
    private IImage? _headIcon;
    private IImage? _chestIcon;
    private IImage? _shoesIcon;
    private IImage? _capeIcon;
    private IImage? _mountIcon;
    private IImage? _buffFoodIcon;
    private IImage? _potionIcon;

    public PartyMemberRowViewModel(
        CurrentPartyMemberState member,
        DashboardTranslations translations,
        Func<int, IImage?>? resolveItemImage,
        Func<int, string>? resolveSpellName,
        IImage? fallbackImage,
        Action<Guid, bool> onDeathAlertChanged,
        bool isSpellsVisible,
        Func<int, CancellationToken, Task<IImage?>>? resolveItemImageAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(translations);

        Guid = member.Guid;
        Username = member.Username;
        IsLocalPlayer = member.IsLocalPlayer;
        IsPlayerInspected = member.IsPlayerInspected;
        ShowUninspectedIcon = !member.IsPlayerInspected;
        ShowItemPower = !member.IsLocalPlayer;
        AverageItemPowerText = Math.Round(member.AverageItemPower, 0, MidpointRounding.AwayFromZero)
            .ToString("0", translations.Culture);
        AverageBasicItemPowerText = Math.Round(member.AverageBasicItemPower, 0, MidpointRounding.AwayFromZero)
            .ToString("0", translations.Culture);
        ItemPowerCondition = member.ItemPowerCondition;
        BasicItemPowerCondition = member.BasicItemPowerCondition;
        UsernameForeground = member.IsLocalPlayer ? AccentYellow1Brush : TextPrimaryBrush;
        ItemPowerForeground = ResolveConditionBrush(member.ItemPowerCondition);
        BasicItemPowerForeground = ResolveConditionBrush(member.BasicItemPowerCondition);
        LastUpdateText = member.LastUpdateUtc == default
            ? string.Empty
            : member.LastUpdateUtc.ToString(translations.Culture);
        LastUpdateToolTip = translations.LastUpdate;
        SelectForDeathAlertToolTip = translations.SelectForDeathAlert;

        var eq = member.Equipment;
        _mainHandIcon = ResolveSlotIcon(eq.MainHand, resolveItemImage, resolveItemImageAsync, fallbackImage, img => MainHandIcon = img, cancellationToken);
        _offHandIcon = ResolveSlotIcon(eq.OffHand, resolveItemImage, resolveItemImageAsync, fallbackImage, img => OffHandIcon = img, cancellationToken);
        _headIcon = ResolveSlotIcon(eq.Head, resolveItemImage, resolveItemImageAsync, fallbackImage, img => HeadIcon = img, cancellationToken);
        _chestIcon = ResolveSlotIcon(eq.Chest, resolveItemImage, resolveItemImageAsync, fallbackImage, img => ChestIcon = img, cancellationToken);
        _shoesIcon = ResolveSlotIcon(eq.Shoes, resolveItemImage, resolveItemImageAsync, fallbackImage, img => ShoesIcon = img, cancellationToken);
        _capeIcon = ResolveSlotIcon(eq.Cape, resolveItemImage, resolveItemImageAsync, fallbackImage, img => CapeIcon = img, cancellationToken);
        _mountIcon = ResolveSlotIcon(eq.Mount, resolveItemImage, resolveItemImageAsync, fallbackImage, img => MountIcon = img, cancellationToken);
        _buffFoodIcon = ResolveSlotIcon(eq.BuffFood, resolveItemImage, resolveItemImageAsync, fallbackImage, img => BuffFoodIcon = img, cancellationToken);
        _potionIcon = ResolveSlotIcon(eq.Potion, resolveItemImage, resolveItemImageAsync, fallbackImage, img => PotionIcon = img, cancellationToken);

        MainHandSpells = BuildSpells(eq.MainHandSpells, resolveSpellName, fallbackImage);
        OffHandSpells = BuildSpells(eq.OffHandSpells, resolveSpellName, fallbackImage);
        HeadSpells = BuildSpells(eq.HeadSpells, resolveSpellName, fallbackImage);
        ChestSpells = BuildSpells(eq.ChestSpells, resolveSpellName, fallbackImage);
        ShoesSpells = BuildSpells(eq.ShoesSpells, resolveSpellName, fallbackImage);
        MountSpells = BuildSpells(eq.MountSpells, resolveSpellName, fallbackImage);
        PotionSpells = BuildSpells(eq.PotionSpells, resolveSpellName, fallbackImage);
        FoodSpells = BuildSpells(eq.FoodSpells, resolveSpellName, fallbackImage);

        _isDeathAlertActive = member.IsDeathAlertActive;
        _isSpellsVisible = isSpellsVisible;
        _onDeathAlertChanged = onDeathAlertChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Guid { get; }
    public string Username { get; }
    public bool IsLocalPlayer { get; }
    public bool IsPlayerInspected { get; }
    public bool ShowUninspectedIcon { get; }
    public bool ShowItemPower { get; }
    public string AverageItemPowerText { get; }
    public string AverageBasicItemPowerText { get; }
    public CurrentPartyBuilderItemPowerCondition ItemPowerCondition { get; }
    public CurrentPartyBuilderItemPowerCondition BasicItemPowerCondition { get; }
    public IBrush UsernameForeground { get; }
    public IBrush ItemPowerForeground { get; }
    public IBrush BasicItemPowerForeground { get; }
    public string LastUpdateText { get; }
    public string LastUpdateToolTip { get; }
    public string SelectForDeathAlertToolTip { get; }

    public IImage? MainHandIcon { get => _mainHandIcon; private set => SetIconField(ref _mainHandIcon, value); }
    public IImage? OffHandIcon { get => _offHandIcon; private set => SetIconField(ref _offHandIcon, value); }
    public IImage? HeadIcon { get => _headIcon; private set => SetIconField(ref _headIcon, value); }
    public IImage? ChestIcon { get => _chestIcon; private set => SetIconField(ref _chestIcon, value); }
    public IImage? ShoesIcon { get => _shoesIcon; private set => SetIconField(ref _shoesIcon, value); }
    public IImage? CapeIcon { get => _capeIcon; private set => SetIconField(ref _capeIcon, value); }
    public IImage? MountIcon { get => _mountIcon; private set => SetIconField(ref _mountIcon, value); }
    public IImage? BuffFoodIcon { get => _buffFoodIcon; private set => SetIconField(ref _buffFoodIcon, value); }
    public IImage? PotionIcon { get => _potionIcon; private set => SetIconField(ref _potionIcon, value); }

    public IReadOnlyList<PartySpellIconViewModel> MainHandSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> OffHandSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> HeadSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> ChestSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> ShoesSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> MountSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> PotionSpells { get; }
    public IReadOnlyList<PartySpellIconViewModel> FoodSpells { get; }

    public bool IsDeathAlertActive
    {
        get => _isDeathAlertActive;
        set
        {
            if (_isDeathAlertActive == value)
            {
                return;
            }

            _isDeathAlertActive = value;
            OnPropertyChanged();
            _onDeathAlertChanged(Guid, value);
        }
    }

    public bool IsSpellsVisible
    {
        get => _isSpellsVisible;
        set
        {
            if (_isSpellsVisible == value)
            {
                return;
            }

            _isSpellsVisible = value;
            OnPropertyChanged();
        }
    }

    public void ToggleSpells()
    {
        IsSpellsVisible = !IsSpellsVisible;
    }

    internal static IBrush ResolveConditionBrush(CurrentPartyBuilderItemPowerCondition condition) =>
        condition switch
        {
            CurrentPartyBuilderItemPowerCondition.UnderMinimal => AccentRed2Brush,
            CurrentPartyBuilderItemPowerCondition.AboveMaximum => AccentGreen2Brush,
            _ => AccentBlue2Brush
        };

    private static IImage? ResolveSlotIcon(
        CurrentPartyItemSlot? slot,
        Func<int, IImage?>? resolveItemImage,
        Func<int, CancellationToken, Task<IImage?>>? resolveItemImageAsync,
        IImage? fallbackImage,
        Action<IImage> applyAsync,
        CancellationToken cancellationToken)
    {
        if (slot is null || slot.ItemIndex <= 0)
        {
            return null;
        }

        if (resolveItemImage?.Invoke(slot.ItemIndex) is { } direct)
        {
            return direct;
        }

        if (resolveItemImageAsync is not null && !cancellationToken.IsCancellationRequested)
        {
            var loadTask = resolveItemImageAsync(slot.ItemIndex, cancellationToken);
            if (loadTask.IsCompletedSuccessfully)
            {
                return loadTask.Result ?? fallbackImage;
            }

            _ = AwaitSlotAsync(loadTask, applyAsync, cancellationToken);
        }

        return fallbackImage;
    }

    private static IReadOnlyList<PartySpellIconViewModel> BuildSpells(
        IReadOnlyList<int>? spellIds,
        Func<int, string>? resolveSpellName,
        IImage? fallbackImage)
    {
        if (spellIds is null || spellIds.Count == 0)
        {
            return [];
        }

        return spellIds
            .Where(id => id > 0)
            .Select(id => new PartySpellIconViewModel(
                id,
                resolveSpellName?.Invoke(id) ?? $"Spell #{id}",
                fallbackImage))
            .ToArray();
    }

    private void SetIconField(ref IImage? field, IImage? value, [CallerMemberName] string? propertyName = null)
    {
        if (ReferenceEquals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(propertyName);
    }

    private static async Task AwaitSlotAsync(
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

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class PartyPanelViewModel : INotifyPropertyChanged
{
    private readonly DashboardTranslations _translations;
    private readonly CurrentPartyService _service = new();
    private readonly CurrentPartyCaptureAdapter _captureAdapter;
    private readonly Func<int, IImage?>? _resolveItemImage;
    private readonly Func<int, CancellationToken, Task<IImage?>>? _resolveItemImageAsync;
    private readonly CancellationToken _cancellationToken;
    private readonly Func<int, string>? _resolveSpellName;
    private readonly IImage? _fallbackImage;
    private readonly HashSet<Guid> _expandedSpellsMembers = [];

    private string _minimalItemPowerText = "600";
    private string _maximumItemPowerText = "900";
    private string _minimalBasicItemPowerText = "600";
    private string _maximumBasicItemPowerText = "900";
    private double _minimalItemPower = 600;
    private double _maximumItemPower = 900;
    private double _minimalBasicItemPower = 600;
    private double _maximumBasicItemPower = 900;
    private double _averagePartyIp;
    private double _averagePartyBasicIp;
    private bool _isHostVisible = true;
    private bool _refreshPending;

    public PartyPanelViewModel(
        DashboardTranslations translations,
        Func<int, CurrentPartyItemSlot?> resolveItemSlot,
        Func<int, IImage?>? resolveItemImage = null,
        Func<int, string>? resolveSpellName = null,
        IImage? fallbackImage = null,
        Func<int, CancellationToken, Task<IImage?>>? resolveItemImageAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(translations);
        ArgumentNullException.ThrowIfNull(resolveItemSlot);

        _translations = translations;
        _resolveItemImage = resolveItemImage;
        _resolveItemImageAsync = resolveItemImageAsync;
        _cancellationToken = cancellationToken;
        _resolveSpellName = resolveSpellName;
        _fallbackImage = fallbackImage;
        _captureAdapter = new CurrentPartyCaptureAdapter(_service, resolveItemSlot);
        _service.SetThresholds(BuildThresholds());
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<IReadOnlyList<string>>? DeathAlertTriggered;
    public event EventHandler? PartyHeaderChanged;

    public DashboardTranslations Translations => _translations;
    public CurrentPartyService Service => _service;
    public ObservableCollection<PartyMemberRowViewModel> Members { get; } = [];
    public IReadOnlyList<CurrentPartyMemberState> HeaderMembers => _headerMembers;
    private IReadOnlyList<CurrentPartyMemberState> _headerMembers = [];

    public string AverageIpLabel => $"{_translations.AverageIp}:";
    public string AverageBasicIpLabel => $"{_translations.AverageBasicIp}:";

    public double AveragePartyIp => _averagePartyIp;
    public double AveragePartyBasicIp => _averagePartyBasicIp;

    public string AveragePartyIpText =>
        Math.Round(_averagePartyIp, 0, MidpointRounding.AwayFromZero)
            .ToString("0", _translations.Culture);

    public string AveragePartyBasicIpText =>
        Math.Round(_averagePartyBasicIp, 0, MidpointRounding.AwayFromZero)
            .ToString("0", _translations.Culture);

    public string MinimalItemPowerText
    {
        get => _minimalItemPowerText;
        set
        {
            if (SetField(ref _minimalItemPowerText, value ?? string.Empty)
                && TryParseDouble(value, out var parsed))
            {
                _minimalItemPower = parsed;
                ApplyThresholdsAndRefresh();
            }
        }
    }

    public string MaximumItemPowerText
    {
        get => _maximumItemPowerText;
        set
        {
            if (SetField(ref _maximumItemPowerText, value ?? string.Empty)
                && TryParseDouble(value, out var parsed))
            {
                _maximumItemPower = parsed;
                ApplyThresholdsAndRefresh();
            }
        }
    }

    public string MinimalBasicItemPowerText
    {
        get => _minimalBasicItemPowerText;
        set
        {
            if (SetField(ref _minimalBasicItemPowerText, value ?? string.Empty)
                && TryParseDouble(value, out var parsed))
            {
                _minimalBasicItemPower = parsed;
                ApplyThresholdsAndRefresh();
            }
        }
    }

    public string MaximumBasicItemPowerText
    {
        get => _maximumBasicItemPowerText;
        set
        {
            if (SetField(ref _maximumBasicItemPowerText, value ?? string.Empty)
                && TryParseDouble(value, out var parsed))
            {
                _maximumBasicItemPower = parsed;
                ApplyThresholdsAndRefresh();
            }
        }
    }

    internal bool IsHostVisible
    {
        get => _isHostVisible;
        set
        {
            if (_isHostVisible == value)
            {
                return;
            }

            _isHostVisible = value;
            if (value && _refreshPending)
            {
                _refreshPending = false;
                Refresh();
            }
        }
    }

    public CurrentPartyCaptureReplayResult ApplyCaptureSnapshot(
        TrackingPacketSnapshot? snapshot)
    {
        var result = _captureAdapter.Apply(snapshot);
        if (result.ProcessedEntityEventCount > 0)
        {
            var partySnapshot = _service.CreateSnapshot();
            UpdateHeaderMembers(partySnapshot.Members);

            if (_isHostVisible)
            {
                _refreshPending = false;
                RefreshFromSnapshot(partySnapshot);
            }
            else
            {
                _refreshPending = true;
            }
        }

        if (result.TriggeredDeathAlertPlayers.Count > 0)
        {
            DeathAlertTriggered?.Invoke(this, result.TriggeredDeathAlertPlayers);
        }

        return result;
    }

    public void ToggleMemberSpells(PartyMemberRowViewModel? member)
    {
        if (member is null)
        {
            return;
        }

        member.ToggleSpells();
        if (member.IsSpellsVisible)
        {
            _expandedSpellsMembers.Add(member.Guid);
        }
        else
        {
            _expandedSpellsMembers.Remove(member.Guid);
        }
    }

    public void Refresh()
    {
        var snapshot = _service.CreateSnapshot();
        UpdateHeaderMembers(snapshot.Members);
        RefreshFromSnapshot(snapshot);
    }

    private void UpdateHeaderMembers(IReadOnlyList<CurrentPartyMemberState> members)
    {
        var ordered = members
            .OrderByDescending(m => m.IsLocalPlayer)
            .ThenBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var changed = ordered.Length != _headerMembers.Count;
        if (!changed)
        {
            for (var i = 0; i < ordered.Length; i++)
            {
                if (ordered[i].Guid != _headerMembers[i].Guid
                    || !string.Equals(ordered[i].Username, _headerMembers[i].Username, StringComparison.Ordinal)
                    || ordered[i].IsLocalPlayer != _headerMembers[i].IsLocalPlayer)
                {
                    changed = true;
                    break;
                }
            }
        }

        if (changed)
        {
            _headerMembers = ordered;
            OnPropertyChanged(nameof(HeaderMembers));
            PartyHeaderChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RefreshFromSnapshot(CurrentPartySnapshot snapshot)
    {

        if (_expandedSpellsMembers.Count > 0)
        {
            var activeGuids = snapshot.Members.Select(m => m.Guid).ToHashSet();
            _expandedSpellsMembers.IntersectWith(activeGuids);
        }

        Members.Clear();
        foreach (var member in snapshot.Members)
        {
            Members.Add(new PartyMemberRowViewModel(
                member,
                _translations,
                _resolveItemImage,
                _resolveSpellName,
                _fallbackImage,
                OnMemberDeathAlertChanged,
                _expandedSpellsMembers.Contains(member.Guid),
                _resolveItemImageAsync,
                _cancellationToken));
        }

        _averagePartyIp = snapshot.AveragePartyIp;
        _averagePartyBasicIp = snapshot.AveragePartyBasicIp;
        OnPropertyChanged(nameof(AveragePartyIp));
        OnPropertyChanged(nameof(AveragePartyIpText));
        OnPropertyChanged(nameof(AveragePartyBasicIp));
        OnPropertyChanged(nameof(AveragePartyBasicIpText));
    }

    private void ApplyThresholdsAndRefresh()
    {
        _service.SetThresholds(BuildThresholds());
        Refresh();
    }

    private CurrentPartyBuilderThresholds BuildThresholds() => new(
        MinimalBasicItemPower: _minimalBasicItemPower,
        MaximumBasicItemPower: _maximumBasicItemPower,
        MinimalItemPower: _minimalItemPower,
        MaximumItemPower: _maximumItemPower);

    private void OnMemberDeathAlertChanged(Guid memberGuid, bool isActive)
    {
        _service.SetDeathAlertActive(memberGuid, isActive);
    }

    private static bool TryParseDouble(string? text, out double value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return double.TryParse(
                   text.Trim(),
                   NumberStyles.Float,
                   CultureInfo.InvariantCulture,
                   out value)
               && !double.IsNaN(value)
               && !double.IsInfinity(value);
    }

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
