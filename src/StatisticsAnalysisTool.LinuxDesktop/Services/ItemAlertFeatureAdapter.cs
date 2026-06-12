using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed record ItemAlertDesktopNotification(
    ItemCatalogEntry Item,
    ItemWindowMarketPrice MarketPrice);

internal interface IItemAlertSoundHost
{
    Task PlayAsync(CancellationToken cancellationToken);
}

internal interface IItemAlertPresentationHost
{
    Task ShowAsync(
        ItemAlertDesktopNotification notification,
        CancellationToken cancellationToken);
}

/// <summary>
/// Linux boundary for the shared alert runtime. It deliberately knows no
/// Avalonia control: sound, durable state, and window ownership can be tested
/// and replaced independently before the production Item Search gate opens.
/// </summary>
internal sealed class ItemAlertFeatureAdapter : IItemAlertLifecycleHost
{
    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly ItemSearchUserStateService _userState;
    private readonly ItemCatalog _catalog;
    private readonly IItemAlertSoundHost _sound;
    private readonly IItemAlertPresentationHost _presentation;
    private readonly Action<ItemSearchStoredUserState> _stateChanged;

    public ItemAlertFeatureAdapter(
        ItemSearchUserStateService userState,
        ItemCatalog catalog,
        IItemAlertSoundHost sound,
        IItemAlertPresentationHost presentation,
        Action<ItemSearchStoredUserState>? stateChanged = null)
    {
        _userState = userState
            ?? throw new ArgumentNullException(nameof(userState));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _sound = sound ?? throw new ArgumentNullException(nameof(sound));
        _presentation = presentation
            ?? throw new ArgumentNullException(nameof(presentation));
        _stateChanged = stateChanged ?? (_ => { });
    }

    public ItemSearchUserStateChange? LastDeactivation { get; private set; }

    public Task PlaySoundAsync(
        ItemAlertMatch match,
        CancellationToken cancellationToken) =>
        _sound.PlayAsync(cancellationToken);

    public async Task DeactivateAsync(
        ItemAlertDefinition alert,
        CancellationToken cancellationToken)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LastDeactivation = _userState.SetAlert(
                alert.UniqueName,
                false,
                0);
            if (LastDeactivation.Status
                == ItemSearchUserStateChangeStatus.Applied)
            {
                _stateChanged(LastDeactivation.State);
            }
        }
        finally
        {
            _stateGate.Release();
        }

        // WPF catches controller failures and still presents the alert. Keep
        // that observable ordering while exposing the result for diagnostics.
    }

    public Task ShowWindowAsync(
        ItemAlertMatch match,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_catalog.TryGet(match.Alert.UniqueName, out var item)
            || item is null)
        {
            return Task.CompletedTask;
        }

        return _presentation.ShowAsync(
            new ItemAlertDesktopNotification(item, match.MarketPrice),
            cancellationToken);
    }
}
