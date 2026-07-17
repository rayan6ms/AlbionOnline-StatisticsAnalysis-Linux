// Only file/image/settings/clock/entity/logging hosts are replaced. Projection sources are actual WPF files.
namespace StatisticsAnalysisTool.GameFileData
{
    public static class GameData
    {
        public static string FixtureJson { get; set; } = "[]";
        public static Task<List<T>> LoadDataAsync<T, TRoot>(string raw, string modified, System.Text.Json.JsonSerializerOptions options)
            => Task.FromResult(System.Text.Json.JsonSerializer.Deserialize<List<T>>(FixtureJson, options));
    }
    public static class MobAvatarImageProvider
    {
        public static System.Windows.Media.Imaging.BitmapImage GetAvatarSource(string avatar) => null;
    }
}
namespace System.Windows.Media.Imaging { public class BitmapImage { } }
namespace StatisticsAnalysisTool.Common.UserSettings
{
    public sealed class FixtureSettings { public string CurrentCultureIetfLanguageTag { get; set; } = "en-US"; }
    public static class SettingsController
    {
        public static FixtureSettings CurrentSettings { get; } = new();
        public static Action SaveAction { get; set; } = () => { };
        public static void SaveSettings() => SaveAction();
    }
}
namespace StatisticsAnalysisTool.Common
{
    public static class MobDateHost
    {
        public static bool IsInBounds<T>(this IEnumerable<T> array, long index)
            => array != null && index >= 0 && index < array.Count();
        public static string CurrentDateTimeFormat(this DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc).ToLocalTime()
            .ToString("G", System.Globalization.CultureInfo.DefaultThreadCurrentCulture);
    }
}
namespace Serilog
{
    public static class Log
    {
        public static void Information(string message, params object[] values) { }
        public static void Debug(string message, params object[] values) { }
        public static void Error(Exception exception, string message, object source) { }
    }
}
namespace StatisticsAnalysisTool.Network.Manager
{
    public sealed class TrackingController
    {
        public Func<Task> SaveDataAction { get; set; } = () => Task.CompletedTask;
        public Task SaveDataAsync() => SaveDataAction();
        public bool Allowed { get; set; } = true;
        public FixtureEntities EntityController { get; } = new();
        public FixtureStatistics StatisticController { get; } = new();
        public bool IsTrackingAllowedByMainCharacter() => Allowed;
    }
    public sealed class FixtureLocalUser { public long? UserObjectId { get; set; } = 100; }
    public sealed class FixtureEntity { public long ObjectId { get; set; } = 101; }
    public sealed class FixtureEntityHandle { public FixtureEntity Value { get; set; } = new(); }
    public sealed class FixtureEntities
    {
        public Dictionary<long, KeyValuePair<Guid, Models.NetworkModel.PlayerGameObject>> ByObjectId { get; } = [];
        public KeyValuePair<Guid, Models.NetworkModel.PlayerGameObject>? GetEntity(long id)
            => ByObjectId.TryGetValue(id, out var entry) ? entry : null;
        public FixtureLocalUser LocalUserData { get; } = new();
        public FixtureEntityHandle LocalEntity { get; set; } = new();
        public FixtureEntityHandle GetLocalEntity() => LocalEntity;
    }
    public sealed class FixtureStatistics
    {
        public List<string> Recorded { get; } = [];
        public void AddMobKill(string name) => Recorded.Add(name);
    }
}
