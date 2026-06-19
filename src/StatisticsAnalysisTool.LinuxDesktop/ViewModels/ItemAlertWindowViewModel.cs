using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class ItemAlertWindowViewModel : INotifyPropertyChanged
{
    private IImage _itemImage;

    public ItemAlertWindowViewModel(
        ItemAlertDesktopNotification notification,
        DashboardTranslations translations,
        IImage itemImage)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(translations);
        _itemImage = itemImage ?? throw new ArgumentNullException(
            nameof(itemImage));
        Title = translations.Translate("ITEM_PRICE_UNDERCUT");
        ThePriceOf = translations.Translate("THE_PRICE_OF");
        In = translations.Translate("IN");
        HasBeenUndercut = translations.Translate("HAS_BEEN_UNDERCUT");
        ItemName = notification.Item.GetLocalizedName(
            translations.CultureName);
        CityName = notification.MarketPrice.City;
        CityBackground = CreateCityBackground(
            ItemWindowMarketService.ResolveLocation(CityName));
    }

    public string Title { get; }
    public string ThePriceOf { get; }
    public string ItemName { get; }
    public string In { get; }
    public string CityName { get; }
    public string HasBeenUndercut { get; }
    public IBrush CityBackground { get; }

    public IImage ItemImage
    {
        get => _itemImage;
        private set
        {
            if (ReferenceEquals(_itemImage, value))
            {
                return;
            }

            _itemImage = value;
            OnPropertyChanged();
        }
    }

    public void SetItemImage(IImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        ItemImage = image;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));

    private static IBrush CreateCityBackground(
        ItemWindowMarketLocation location)
    {
        var color = Color.Parse(location switch
        {
            ItemWindowMarketLocation.CaerleonMarket => "#DE2643",
            ItemWindowMarketLocation.ThetfordMarket => "#873FD4",
            ItemWindowMarketLocation.BridgewatchMarket => "#FFA64D",
            ItemWindowMarketLocation.MartlockMarket => "#5066CC",
            ItemWindowMarketLocation.LymhurstMarket => "#18A170",
            ItemWindowMarketLocation.FortSterlingMarket => "#E1F7FA",
            ItemWindowMarketLocation.BrecilienMarket => "#EE68BB",
            ItemWindowMarketLocation.ArthursRest => "#F75656",
            ItemWindowMarketLocation.MerlynsRest => "#3A9DC7",
            ItemWindowMarketLocation.MorganasRest => "#83AF00",
            ItemWindowMarketLocation.BlackMarket => "#95233F",
            ItemWindowMarketLocation.SmugglersDen => "#B4273A",
            _ => "#444F5A"
        });
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Colors.Transparent, 0),
                new GradientStop(color, 0.5),
                new GradientStop(Colors.Transparent, 1)
            ]
        };
    }
}
