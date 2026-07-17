// Neutral service/file/notification hosts for the actual CriticalData source.
namespace StatisticsAnalysisTool.Common
{
    public static class AppDataPaths { public static bool IsUserDataAvailable { get; set; } = true; }
    public static class ItemController
    {
        public static Action SaveFavorites { get; set; } = () => { };
        public static void SaveFavoriteItemsToLocalFile() => SaveFavorites();
    }
    public static class ServiceLocator
    {
        public static Func<Type, object> ResolveService { get; set; } = _ => throw new KeyNotFoundException();
        public static T Resolve<T>() => (T)ResolveService(typeof(T));
    }
}
namespace StatisticsAnalysisTool.Notification
{
    public sealed class SatNotificationManager
    {
        public Func<Task> Notify { get; set; } = () => Task.CompletedTask;
        public Task ShowTrackingStatusAsync(string title, string description) => Notify();
    }
}
