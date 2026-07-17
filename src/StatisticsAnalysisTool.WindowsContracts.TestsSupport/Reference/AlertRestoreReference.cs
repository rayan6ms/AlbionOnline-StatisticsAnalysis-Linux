// Frozen v10.0.3/main 3c90f930 stop/load/configuration/start/stop bodies; neutral instance-owned hosts.
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.Alert;
using Item = StatisticsAnalysisTool.WindowsContracts.TestsSupport.ItemFavoritesReference.Item;
using SlotType = StatisticsAnalysisTool.Enumerations.SlotType;
using Weapon = StatisticsAnalysisTool.WindowsContracts.TestsSupport.CurrentAlertTestItemModels.Weapon;
using TransformationWeapon = StatisticsAnalysisTool.WindowsContracts.TestsSupport.CurrentAlertTestItemModels.TransformationWeapon;
using EquipmentItem = StatisticsAnalysisTool.WindowsContracts.TestsSupport.CurrentAlertTestItemModels.EquipmentItem;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class AlertRestoreReference
{
    private const int MaximumSimultaneousAlerts = 10;
    public readonly Dictionary<string, Alert> Alerts = new(StringComparer.Ordinal);
    private Dictionary<string, Alert> _alerts => Alerts;
    private readonly ViewHost _itemsView;
    private readonly ReaderHost FileController;
    private readonly PathHost AppDataPaths = new();
    private readonly SettingsHost Settings;
    private readonly AppHost Application;
    public event EventHandler<AlertStateChangedEventArgs> AlertStateChanged;
    public object SourceCollection { get => _itemsView.SourceCollection; set => _itemsView.SourceCollection = value; }
    public bool HasApplication { get => Application.HasApplication; set => Application.HasApplication = value; }
    public bool HasDispatcher { get => Application.HasDispatcher; set => Application.HasDispatcher = value; }
    private readonly Func<Alert, CancellationToken, Task> _schedule;
    public AlertRestoreReference(object items, Func<string, Task<List<AlertSaveObject>>> read, Func<string> filename,
        Func<Alert, CancellationToken, Task> schedule, Action<string> changed, Action refresh)
    {
        _itemsView = new(items, refresh); FileController = new(read); Settings = new(filename); Application = new(); _schedule = schedule;
        AlertStateChanged += (_, args) => changed(args.ItemUniqueName);
    }
    private bool HasCapacity => _alerts.Count < MaximumSimultaneousAlerts;
    private static class AlertOptions { public const uint DefaultMaximumPriceAgeMinutes = 5; }
    private sealed class ViewHost(object source, Action refresh)
    { public object SourceCollection = source; public void Refresh() => refresh(); }
    private sealed class ReaderHost(Func<string, Task<List<AlertSaveObject>>> read)
    { public async Task<T> LoadAsync<T>(string path) => (T)(object)await read(path); }
    private sealed class PathHost { public string UserDataFile(string name) => name; }
    private sealed class SettingsHost(Func<string> name)
    { public SettingsHost Default => this; public string ActiveAlertsFileName => name(); }
    private sealed class AppHost
    {
        public bool HasApplication = true, HasDispatcher = true;
        public AppHost Current => HasApplication ? this : null;
        public DispatcherHost Dispatcher => HasDispatcher ? new() : null;
    }
    private sealed class DispatcherHost { public void Invoke(Action callback) => callback(); }
    public void StopAllAlerts()
    {
        foreach (var alert in _alerts.Values.ToArray())
        {
            alert.SetPriceAlert(
                false,
                alert.PriceThreshold,
                alert.PriceMaximumAgeMinutes);
            alert.SetAvailabilityAlert(
                false,
                alert.AvailabilityMaximumAgeMinutes);
            alert.SetBlackMarketBuyOrderAlert(
                false,
                alert.BlackMarketBuyOrderThreshold,
                alert.BlackMarketMaximumAgeMinutes);
            alert.Stop();
            alert.Item.IsPriceAlertActive = false;
            alert.Item.IsAvailabilityAlertActive = false;
            alert.Item.IsBlackMarketBuyOrderAlertActive = false;
            alert.Item.IsAlertActive = false;
            RaiseAlertStateChanged(alert.Item.UniqueName);
        }

        _alerts.Clear();
    }

    public async Task LoadFromFileAsync()
    {
        var alertSaveObjects = await FileController.LoadAsync<List<AlertSaveObject>>(
            AppDataPaths.UserDataFile(Settings.Default.ActiveAlertsFileName));

        if (alertSaveObjects == null)
        {
            return;
        }

        foreach (var savedAlert in alertSaveObjects)
        {
            var isPriceAlertActive = savedAlert.IsPriceAlertActive
                ?? savedAlert.MinSellUndercutPrice > 0;
            var isBlackMarketAlertActive = savedAlert.IsBlackMarketBuyOrderAlertActive
                && savedAlert.BlackMarketMinimumBuyOrderPrice > 0;

            if (!isPriceAlertActive
                && !savedAlert.IsAvailabilityAlertActive
                && !isBlackMarketAlertActive)
            {
                continue;
            }

            var item = GetTrackedItem(savedAlert.UniqueName);
            if (item == null || !HasCapacity)
            {
                continue;
            }

            if (isBlackMarketAlertActive && !BlackMarketItemEligibility.IsEligible(item))
            {
                isBlackMarketAlertActive = false;
            }

            if (!isPriceAlertActive
                && !savedAlert.IsAvailabilityAlertActive
                && !isBlackMarketAlertActive)
            {
                continue;
            }

            var legacyMaximumPriceAgeMinutes = GetSavedMaximumPriceAge(
                savedAlert.MaximumPriceAgeMinutes,
                AlertOptions.DefaultMaximumPriceAgeMinutes);
            var priceMaximumAgeMinutes = GetSavedMaximumPriceAge(
                savedAlert.PriceMaximumPriceAgeMinutes,
                legacyMaximumPriceAgeMinutes);
            var availabilityMaximumAgeMinutes = GetSavedMaximumPriceAge(
                savedAlert.AvailabilityMaximumPriceAgeMinutes,
                legacyMaximumPriceAgeMinutes);
            var blackMarketMaximumAgeMinutes = GetSavedMaximumPriceAge(
                savedAlert.BlackMarketMaximumPriceAgeMinutes,
                AlertOptions.DefaultMaximumPriceAgeMinutes);
            var playSound = savedAlert.PlaySound ?? true;

            item.AlertModeMinSellPriceIsUndercutPrice = savedAlert.MinSellUndercutPrice;
            item.PriceAlertMaximumPriceAgeMinutes = priceMaximumAgeMinutes;
            item.AvailabilityAlertMaximumPriceAgeMinutes = availabilityMaximumAgeMinutes;
            item.BlackMarketBuyOrderAlertThreshold = savedAlert.BlackMarketMinimumBuyOrderPrice;
            item.BlackMarketAlertMaximumPriceAgeMinutes = blackMarketMaximumAgeMinutes;
            item.IsPriceAlertActive = isPriceAlertActive;
            item.IsAvailabilityAlertActive = savedAlert.IsAvailabilityAlertActive;
            item.IsBlackMarketBuyOrderAlertActive = isBlackMarketAlertActive;
            item.IsAlertSoundEnabled = playSound;
            item.IsAlertActive = true;

            var alert = new Alert(this, item);
            alert.SetPriceAlert(
                isPriceAlertActive,
                savedAlert.MinSellUndercutPrice,
                priceMaximumAgeMinutes);
            alert.SetAvailabilityAlert(
                savedAlert.IsAvailabilityAlertActive,
                availabilityMaximumAgeMinutes);
            alert.SetBlackMarketBuyOrderAlert(
                isBlackMarketAlertActive,
                savedAlert.BlackMarketMinimumBuyOrderPrice,
                blackMarketMaximumAgeMinutes);
            alert.SetPlaySound(playSound);
            _alerts.Add(item.UniqueName, alert);
            alert.Start();
            RaiseAlertStateChanged(item.UniqueName);
        }

        Application.Current?.Dispatcher?.Invoke(_itemsView.Refresh);
    }

    private Item GetTrackedItem(string uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName)
            || _itemsView.SourceCollection is not IEnumerable<Item> items)
        {
            return null;
        }

        return items.FirstOrDefault(item => string.Equals(item.UniqueName, uniqueName, StringComparison.Ordinal));
    }

    private static uint GetSavedMaximumPriceAge(uint? savedValue, uint fallbackValue)
    {
        return savedValue is > 0
            ? savedValue.Value
            : fallbackValue;
    }

    private void RaiseAlertStateChanged(string uniqueName)
    {
        AlertStateChanged?.Invoke(this, new AlertStateChangedEventArgs(uniqueName));
    }

    public struct AlertSaveObject
    {
        public string UniqueName { get; init; }

        public ulong MinSellUndercutPrice { get; init; }

        public uint? MaximumPriceAgeMinutes { get; init; }

        public uint? PriceMaximumPriceAgeMinutes { get; init; }

        public uint? AvailabilityMaximumPriceAgeMinutes { get; init; }

        public bool? IsPriceAlertActive { get; init; }

        public bool IsAvailabilityAlertActive { get; init; }

        public ulong BlackMarketMinimumBuyOrderPrice { get; init; }

        public uint? BlackMarketMaximumPriceAgeMinutes { get; init; }

        public bool IsBlackMarketBuyOrderAlertActive { get; init; }

        public bool? PlaySound { get; init; }
    }

    public static class BlackMarketItemEligibility
    {
        public static bool IsEligible(Item item)
    {
        return item?.FullItemInformation switch
        {
            Weapon weapon => weapon.SlotTypeEnum == SlotType.MainHand && weapon.CanHarvest == null,
            TransformationWeapon transformationWeapon => transformationWeapon.SlotTypeEnum == SlotType.MainHand,
            EquipmentItem equipmentItem => equipmentItem.SlotTypeEnum is SlotType.OffHand
                or SlotType.Armor
                or SlotType.Head
                or SlotType.Shoes
                or SlotType.Cape
                or SlotType.Bag,
            _ => false
        };
    }
    }
    public sealed class Alert : ICurrentItemAlert<Item>
    {
        private readonly AlertRestoreReference _alertController;
        private readonly CancellationTokenSource _cancellationTokenSource = new();
        private bool _isStarted;
        public bool IsStarted => _isStarted;
        public bool IsCancellationRequested => _cancellationTokenSource.IsCancellationRequested;
        public Item Item { get; }
        public ulong PriceThreshold { get; private set; }
        public uint PriceMaximumAgeMinutes { get; private set; }
        public bool IsPriceAlertActive { get; private set; }
        public uint AvailabilityMaximumAgeMinutes { get; private set; }
        public bool IsAvailabilityAlertActive { get; private set; }
        public ulong BlackMarketBuyOrderThreshold { get; private set; }
        public uint BlackMarketMaximumAgeMinutes { get; private set; }
        public bool IsBlackMarketBuyOrderAlertActive { get; private set; }
        public bool PlaySound { get; private set; }
        public bool HasActiveAlert => IsPriceAlertActive || IsAvailabilityAlertActive || IsBlackMarketBuyOrderAlertActive;
        // Observe the task in fixtures; no network or real timer. Start still discards it as the source does.
        public Task MonitoringTask;
        private async Task MonitorAsync(CancellationToken token)
        {
            var task = !token.IsCancellationRequested && HasActiveAlert ? InvokeAsync(token) : Task.CompletedTask;
            MonitoringTask = task; await task;
        }
        private async Task InvokeAsync(CancellationToken token) => await _alertController._schedule(this, token);
        public Alert(AlertRestoreReference alertController, Item item)
    {
        _alertController = alertController ?? throw new ArgumentNullException(nameof(alertController));
        Item = item ?? throw new ArgumentNullException(nameof(item));
        PriceMaximumAgeMinutes = AlertOptions.DefaultMaximumPriceAgeMinutes;
        AvailabilityMaximumAgeMinutes = AlertOptions.DefaultMaximumPriceAgeMinutes;
        BlackMarketMaximumAgeMinutes = AlertOptions.DefaultMaximumPriceAgeMinutes;
        PlaySound = true;
    }

        public void Start()
    {
        if (_isStarted || !HasActiveAlert)
        {
            return;
        }

        _isStarted = true;
        _ = MonitorAsync(_cancellationTokenSource.Token);
    }

        public void Stop()
    {
        if (!_isStarted)
        {
            return;
        }

        _isStarted = false;
        _cancellationTokenSource.Cancel();
    }

        public void SetPriceAlert(bool isActive, ulong priceThreshold, uint maximumPriceAgeMinutes)
    {
        IsPriceAlertActive = isActive;
        PriceThreshold = priceThreshold;
        PriceMaximumAgeMinutes = GetMaximumPriceAgeMinutes(
            isActive,
            maximumPriceAgeMinutes,
            PriceMaximumAgeMinutes);
    }

        public void SetAvailabilityAlert(bool isActive, uint maximumPriceAgeMinutes)
    {
        IsAvailabilityAlertActive = isActive;
        AvailabilityMaximumAgeMinutes = GetMaximumPriceAgeMinutes(
            isActive,
            maximumPriceAgeMinutes,
            AvailabilityMaximumAgeMinutes);
    }

        public void SetBlackMarketBuyOrderAlert(
        bool isActive,
        ulong minimumBuyOrderPrice,
        uint maximumPriceAgeMinutes)
    {
        IsBlackMarketBuyOrderAlertActive = isActive;
        BlackMarketBuyOrderThreshold = minimumBuyOrderPrice;
        BlackMarketMaximumAgeMinutes = GetMaximumPriceAgeMinutes(
            isActive,
            maximumPriceAgeMinutes,
            BlackMarketMaximumAgeMinutes);
    }

        public void SetPlaySound(bool playSound)
    {
        PlaySound = playSound;
    }

        private static uint GetMaximumPriceAgeMinutes(
        bool isActive,
        uint maximumPriceAgeMinutes,
        uint currentMaximumPriceAgeMinutes)
    {
        if (isActive && maximumPriceAgeMinutes == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumPriceAgeMinutes));
        }

        return maximumPriceAgeMinutes > 0
            ? maximumPriceAgeMinutes
            : currentMaximumPriceAgeMinutes;
    }
    }
}

public static class CurrentAlertTestItemModels
{
    public sealed class Weapon { public SlotType SlotTypeEnum; public object CanHarvest; }
    public sealed class TransformationWeapon { public SlotType SlotTypeEnum; }
    public sealed class EquipmentItem { public SlotType SlotTypeEnum; }
}
