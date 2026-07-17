// Only platform hosts are replaced. The tested models/aggregator are linked actual WPF sources.
namespace StatisticsAnalysisTool.Properties
{
    internal sealed class Settings
    {
        public static Settings Default { get; } = new();
        public int KeepDashboardStatisticsForDays => 365;
        public string MobDataFileName => "mobs.json";
        public string ModifiedMobDataFileName => "mobs-modified.json";
    }
}
namespace StatisticsAnalysisTool.Localization
{
    public static class LocalizationController
    {
        public static Func<string, string> Translate { get; set; } = key => key;
        public static Func<string, string> FallbackTranslate { get; set; } = key => key;
        public static Func<string, string> GameTranslate { get; set; } = key => key;
        public static string Translation(string key) => Translate(key);
        public static string FormatTranslation(string key, params object[] arguments)
            => StatisticsAnalysisTool.ApplicationCore.Localization.LocalizationCatalog.FormatTemplate(
                key,
                Translation(key),
                FallbackTranslate(key),
                System.Globalization.CultureInfo.CurrentCulture,
                arguments);
        public static string GameTranslation(string key) => GameTranslate(key);
    }
}
namespace StatisticsAnalysisTool.ViewModels
{
    public abstract class BaseViewModel
    {
        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string name = null) { }
    }
}
