using System.ComponentModel;
using System.Runtime.CompilerServices;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record ServerSelectionOption(
    AlbionServerLocation Server,
    string Name);

internal enum ServerSelectionAction
{
    Back,
    Next
}

internal sealed record ServerSelectionResult(
    ServerSelectionAction Action,
    AlbionServerLocation Server);

internal sealed class ServerSelectionViewModel : INotifyPropertyChanged
{
    private ServerSelectionOption _selectedOption;

    public ServerSelectionViewModel(
        DashboardTranslations translations,
        AlbionServerLocation selectedServer)
    {
        Translations = translations;
        Options =
        [
            new(AlbionServerLocation.America, translations.AmericaServer),
            new(AlbionServerLocation.Asia, translations.AsiaServer),
            new(AlbionServerLocation.Europe, translations.EuropeServer)
        ];
        _selectedOption = Options.FirstOrDefault(x =>
                              x.Server == selectedServer)
                          ?? Options.Single(x =>
                              x.Server == AlbionServerLocation.Europe);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }

    public IReadOnlyList<ServerSelectionOption> Options { get; }

    public ServerSelectionOption SelectedOption
    {
        get => _selectedOption;
        set
        {
            if (value is null || value == _selectedOption)
            {
                return;
            }

            _selectedOption = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(SelectedOption)));
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(CanContinue)));
        }
    }

    public bool CanContinue =>
        AlbionServerDetectionStateMachine.IsKnown(
            SelectedOption.Server);
}
