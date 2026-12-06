using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class DamageMeterControl : UserControl
{
    private const double CompactViewportWidthThreshold = 1020d;
    private bool? _isCompact;

    public event EventHandler? OpenExtendedDamageMeterRequested;

    public DamageMeterControl()
    {
        InitializeComponent();
        SizeChanged += OnControlSizeChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateResponsiveLayout(Bounds.Width);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Width) && availableSize.Width > 0d)
        {
            UpdateResponsiveLayout(availableSize.Width);
        }

        return base.MeasureOverride(availableSize);
    }

    private void OnControlSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize.Width);
    }

    private void UpdateResponsiveLayout(double width)
    {
        if (width <= 0d)
        {
            return;
        }

        var isCompact = width < CompactViewportWidthThreshold;
        if (_isCompact == isCompact)
        {
            return;
        }

        _isCompact = isCompact;
        Classes.Set("Compact", isCompact);
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DamageMeterPanelViewModel viewModel
            || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(viewModel.ClipboardText);
    }

    private void OpenExtendedDamageMeter_Click(
        object? sender,
        RoutedEventArgs e)
    {
        OpenExtendedDamageMeterRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void SnapshotCopy_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not DamageMeterPanelViewModel viewModel
            || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard
            || !viewModel.CanCopySnapshot)
        {
            return;
        }

        await clipboard.SetTextAsync(viewModel.SnapshotClipboardText);
    }

    private async void Reset_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DamageMeterPanelViewModel viewModel
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new ConfirmationDialogWindow
        {
            DataContext = new ConfirmationDialogViewModel(
                viewModel.Translations.ResetDamageMeter,
                viewModel.Translations.SureResetDamageMeter,
                viewModel.Translations.Yes,
                viewModel.Translations.No)
        };
        if (await dialog.ShowDialog<bool>(owner))
        {
            await viewModel.ResetConfirmedAsync();
        }
    }

    private async void DeleteAllSnapshots_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not DamageMeterPanelViewModel viewModel
            || !viewModel.CanDeleteAllSnapshots
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new ConfirmationDialogWindow
        {
            DataContext = new ConfirmationDialogViewModel(
                viewModel.Translations.DeleteAllSnapshots,
                viewModel.Translations.SureDeleteAllSnapshots,
                viewModel.Translations.Yes,
                viewModel.Translations.No)
        };
        if (await dialog.ShowDialog<bool>(owner))
        {
            await viewModel.DeleteAllSnapshotsConfirmedAsync();
        }
    }

    private void Info_PointerEntered(
        object? sender,
        PointerEventArgs e)
    {
        if (DataContext is DamageMeterPanelViewModel viewModel)
        {
            viewModel.IsInfoVisible = true;
        }
    }

    private void Info_PointerExited(
        object? sender,
        PointerEventArgs e)
    {
        if (DataContext is DamageMeterPanelViewModel viewModel)
        {
            viewModel.IsInfoVisible = false;
        }
    }
}
