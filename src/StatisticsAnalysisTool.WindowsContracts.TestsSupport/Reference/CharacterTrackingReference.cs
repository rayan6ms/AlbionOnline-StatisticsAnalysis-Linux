// Frozen v10.0.3 name-decoding block and two complete policy bodies.
// Neutral entity/settings/visibility/debug hosts; no native handler scheduling.
using System.Reflection;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class CharacterTrackingReference
{
    public string Username { get; private set; }
    public CharacterTrackingReference(string localName = null, string configuredName = null)
    { EntityController.Name = localName; SettingsController.CurrentSettings.MainTrackingCharacterName = configuredName; }
    private readonly EntityHost EntityController = new();
    private readonly ViewHost _mainWindowViewModel = new();
    public bool JoinTracked(string name)
    { SetCharacterTrackedVisibility(name); return _mainWindowViewModel.TrackingActivityBindings.CharacterIsNotTrackedInfoVisibility == Visibility.Collapsed; }
    public void DecodeName(Dictionary<byte, object> parameters)
    {
        try
        {
if (parameters.TryGetValue(2, out object username))
            {
                Username = username.ToString();
                DebugConsole.WriteInfo(MethodBase.GetCurrentMethod()?.DeclaringType, $"Username: {Username}", "#0279be");
            }
        }
        catch (NullReferenceException) { } // WPF constructor catches a null field-2 dereference.
    }
    public bool IsTrackingAllowedByMainCharacter()
    {
        var localEntity = EntityController.GetLocalEntity();

        if (localEntity?.Value?.Name == null || string.IsNullOrEmpty(SettingsController.CurrentSettings.MainTrackingCharacterName))
        {
            return true;
        }

        if (localEntity.Value.Value.Name == SettingsController.CurrentSettings.MainTrackingCharacterName)
        {
            return true;
        }

        if (localEntity.Value.Value.Name != SettingsController.CurrentSettings.MainTrackingCharacterName)
        {
            return false;
        }

        return true;
    }
    private void SetCharacterTrackedVisibility(string name)
    {
        if (string.IsNullOrEmpty(SettingsController.CurrentSettings.MainTrackingCharacterName) || name == SettingsController.CurrentSettings.MainTrackingCharacterName)
        {
            _mainWindowViewModel.TrackingActivityBindings.CharacterIsNotTrackedInfoVisibility = Visibility.Collapsed;
        }
        else
        {
            _mainWindowViewModel.TrackingActivityBindings.CharacterIsNotTrackedInfoVisibility = Visibility.Visible;
        }
    }

    private sealed class EntityHost
    {
        public string Name;
        public KeyValuePair<Guid, EntityName>? GetLocalEntity() => new(Guid.Empty, new() { Name = Name });
    }
    private sealed class EntityName { public string Name; }
    private static class SettingsController
    {
        public static readonly Settings CurrentSettings = new();
        internal sealed class Settings { public string MainTrackingCharacterName; }
    }
    private enum Visibility { Collapsed, Visible }
    private sealed class ViewHost { public readonly ActivityHost TrackingActivityBindings = new(); }
    private sealed class ActivityHost { public Visibility CharacterIsNotTrackedInfoVisibility; }
    private static class DebugConsole { public static void WriteInfo(Type type, string value, string color) { } }
}
