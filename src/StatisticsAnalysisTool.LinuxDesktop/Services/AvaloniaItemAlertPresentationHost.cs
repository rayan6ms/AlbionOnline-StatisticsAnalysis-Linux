using Avalonia.Media;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed class AvaloniaItemAlertPresentationHost
    : IItemAlertPresentationHost
{
    private readonly DashboardTranslations _translations;
    private readonly IImage _fallbackImage;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>
        _resolveImage;
    private readonly List<ItemAlertWindow> _windows = [];

    public AvaloniaItemAlertPresentationHost(
        DashboardTranslations translations,
        IImage fallbackImage,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>> resolveImage)
    {
        _translations = translations;
        _fallbackImage = fallbackImage;
        _resolveImage = resolveImage;
    }

    public async Task ShowAsync(
        ItemAlertDesktopNotification notification,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ItemAlertWindowViewModel? panel = null;
        void ShowCore()
        {
            panel = new ItemAlertWindowViewModel(
                notification,
                _translations,
                _fallbackImage);
            var window = new ItemAlertWindow { DataContext = panel };
            window.Closed += (_, _) => _windows.Remove(window);
            _windows.Add(window);
            window.Show();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ShowCore();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(ShowCore);
        }

        if (panel is not null)
        {
            _ = ResolveImageAsync(
                notification.Item,
                panel,
                cancellationToken);
        }
    }

    private async Task ResolveImageAsync(
        ItemCatalogEntry item,
        ItemAlertWindowViewModel panel,
        CancellationToken cancellationToken)
    {
        try
        {
            var image = await _resolveImage(item, cancellationToken)
                .ConfigureAwait(false);
            if (image is not null && !cancellationToken.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(
                    () => panel.SetItemImage(image));
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }
}
