using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed class AvaloniaItemWindowPresentationHost :
    IItemWindowPresentationHost
{
    private readonly Window _owner;
    private readonly DashboardTranslations _translations;
    private readonly IImage _fallbackImage;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>
        _resolveImage;
    private readonly Func<Guid, Task> _close;
    private readonly Func<object?, Task> _copy;
    private readonly int _initialTabIndex;
    private readonly ItemWindowFixtureSize? _initialSize;
    private readonly Dictionary<Guid, ItemWindow> _windows = [];

    public AvaloniaItemWindowPresentationHost(
        Window owner,
        DashboardTranslations translations,
        IImage fallbackImage,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>> resolveImage,
        Func<Guid, Task> close,
        Func<object?, Task> copy,
        int initialTabIndex = 0,
        ItemWindowFixtureSize? initialSize = null)
    {
        _owner = owner;
        _translations = translations;
        _fallbackImage = fallbackImage;
        _resolveImage = resolveImage;
        _close = close;
        _copy = copy;
        _initialTabIndex = Math.Clamp(initialTabIndex, 0, 4);
        _initialSize = initialSize;
    }

    public async Task ShowAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ItemWindowPanelViewModel? panel = null;
        void ShowCore()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var viewModel = new ItemWindowPanelViewModel(
                session,
                _translations,
                _fallbackImage,
                _copy)
            {
                SelectedTabIndex = _initialTabIndex
            };
            panel = viewModel;
            var window = new ItemWindow
            {
                DataContext = viewModel
            };
            if (_initialSize is { } size)
            {
                window.Width = size.Width;
                window.Height = size.Height;
            }
            window.SessionCloseRequested += (_, _) =>
            {
                _windows.Remove(session.Id);
                _ = _close(session.Id);
            };
            _windows[session.Id] = window;
            window.Show(_owner);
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
            _ = ResolveImageAsync(session.Item, panel, cancellationToken);
        }
    }

    private async Task ResolveImageAsync(
        ItemCatalogEntry item,
        ItemWindowPanelViewModel panel,
        CancellationToken cancellationToken)
    {
        try
        {
            var image = await _resolveImage(item, cancellationToken)
                .ConfigureAwait(false);
            if (image is null || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(
                () => panel.SetItemImage(image));
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }

    public async Task ActivateAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        void ActivateCore()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_windows.TryGetValue(session.Id, out var window))
            {
                throw new InvalidOperationException(
                    "The existing Item Window is no longer available.");
            }

            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ActivateCore();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(ActivateCore);
    }

    public async Task RefreshAsync(
        ItemWindowDesktopSession session,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        void RefreshCore()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_windows.TryGetValue(session.Id, out var window)
                || window.DataContext is not ItemWindowPanelViewModel panel)
            {
                throw new InvalidOperationException(
                    "The Item Window presentation is no longer available.");
            }

            panel.RefreshFromRuntime();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshCore();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(RefreshCore);
    }
}
