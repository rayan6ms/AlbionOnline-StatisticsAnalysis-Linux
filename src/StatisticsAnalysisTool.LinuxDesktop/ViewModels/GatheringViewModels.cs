using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record GatheringTimeRangeOption(
    string Name,
    GatheringTimeRange Range);

internal sealed record GatheringFilterOption(
    string Name,
    GatheringResourceCategory? Category);

internal sealed record GatheringAutoDeleteOption(
    string Name,
    GatheringAutoDelete Value);

internal sealed record GatheringChartValueOption(
    string Name,
    GatheringChartValueType Value);

internal sealed class GatheringChartSeriesFilterViewModel :
    INotifyPropertyChanged
{
    private bool _isSelected = true;
    private readonly Action _selectionChanged;

    public GatheringChartSeriesFilterViewModel(
        GatheringResourceCategory category,
        string name,
        IBrush brush,
        Action selectionChanged)
    {
        Category = category;
        Name = name;
        Brush = brush;
        _selectionChanged = selectionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GatheringResourceCategory Category { get; }
    public string Name { get; }
    public IBrush Brush { get; }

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
            _selectionChanged();
        }
    }
}

internal sealed class GatheringRowViewModel : INotifyPropertyChanged
{
    private bool _isSelected;
    private IImage _icon;
    private readonly Action _selectionChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    public GatheringRowViewModel(
        GatheringEntry entry,
        ItemCatalogEntry? item,
        WorldCatalog worldCatalog,
        Func<string, string> translate,
        string cultureName,
        IImage fallbackIcon,
        LinuxItemImageService imageService,
        CancellationToken cancellationToken,
        Action selectionChanged)
    {
        Entry = entry;
        Item = item;
        _icon = fallbackIcon;
        _selectionChanged = selectionChanged;
        ItemName = item?.GetLocalizedName(cultureName)
                   ?? $"Item #{Entry.ItemIndex:N0}";
        TierLevel = item?.TierLevel ?? "T?.?";
        MapName = worldCatalog.ResolveDisplayName(
            Entry.MapIndex,
            Entry.SourceClusterIndex,
            translate);
        _ = LoadIconAsync(imageService, cancellationToken);
    }

    public GatheringEntry Entry { get; }
    public ItemCatalogEntry? Item { get; }
    public string ItemName { get; }
    public string TierLevel { get; }
    public GatheringResourceCategory Category =>
        Entry.HasBeenFished
            ? GatheringResourceCategory.Fishing
            : Item?.GatheringCategory ?? GatheringResourceCategory.Unknown;
    public bool HasBeenFished => Entry.HasBeenFished;
    public string GatheredAt =>
        Entry.GatheredAt.LocalDateTime.ToString("g");
    public string MapName { get; }
    public int TotalAmount => Entry.TotalAmount;
    public int StandardAmount => Entry.StandardAmount;
    public int BonusAmount => Entry.CollectorBonusAmount;
    public int PremiumAmount => Entry.PremiumBonusAmount;
    public int MiningProcesses => Entry.MiningProcesses;
    public long TotalMarketValue => Entry.TotalMarketValue;
    public IImage Icon
    {
        get => _icon;
        private set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(Icon)));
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
            _selectionChanged();
        }
    }

    private async Task LoadIconAsync(
        LinuxItemImageService imageService,
        CancellationToken cancellationToken)
    {
        if (Item is null)
        {
            return;
        }

        try
        {
            var image = await imageService.GetAsync(Item, cancellationToken)
                .ConfigureAwait(false);
            if (image is not null && !cancellationToken.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() => Icon = image);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }
}
