using System.Collections;
using Avalonia;
using Avalonia.Controls;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

internal partial class DamageMeterRowsControl : UserControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<DamageMeterRowsControl, IEnumerable?>(
            nameof(ItemsSource));

    public static readonly StyledProperty<DashboardTranslations?>
        TranslationsProperty =
            AvaloniaProperty.Register<
                DamageMeterRowsControl,
                DashboardTranslations?>(nameof(Translations));

    public DamageMeterRowsControl()
    {
        InitializeComponent();
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public DashboardTranslations? Translations
    {
        get => GetValue(TranslationsProperty);
        set => SetValue(TranslationsProperty, value);
    }
}
