using StatisticsAnalysisTool.ApplicationCore.Settings;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class ThanksPanelViewModel
{
    private readonly DashboardTranslations _translations;

    public ThanksPanelViewModel(DashboardTranslations translations)
    {
        ArgumentNullException.ThrowIfNull(translations);
        _translations = translations;
        IntroLead = CurrentThanksCatalog.IntroLines[0];
        IntroDetails = CurrentThanksCatalog.IntroLines.Skip(1).ToArray();
    }

    public string ThankYou => _translations.ThankYou;
    public string IntroLead { get; }
    public IReadOnlyList<string> IntroDetails { get; }
    public IReadOnlyList<CurrentThanksContributor> Contributors =>
        CurrentThanksCatalog.Contributors;
    public string ClosingMessage => CurrentThanksCatalog.ClosingMessage;
    public string Footnote => CurrentThanksCatalog.Footnote;
}
