using System.ComponentModel;
using System.Runtime.CompilerServices;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class GameDataPreparationViewModel : INotifyPropertyChanged
{
    private readonly Func<string, bool> _validateFolder;
    private GameDataPreparationState _state;

    public GameDataPreparationViewModel(
        DashboardTranslations translations,
        Func<string, bool> validateFolder,
        string? initialPath = null,
        string errorMessage = "")
    {
        Translations = translations;
        _validateFolder = validateFolder;
        _state = GameDataPreparationState.Select(initialPath, errorMessage);
        if (!string.IsNullOrWhiteSpace(initialPath)
            && !validateFolder(initialPath))
        {
            _state = _state.Validate(
                false,
                translations.SelectCorrectFolder);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }

    public string Title => Translations.SelectAlbionMainGameFolder;

    public string Message => Translations.SelectCorrectAlbionMainGameFolder;

    public string ErrorMessage => _state.Message;

    public string? SelectedPath => _state.GameFolder;

    public bool CanConfirm =>
        !string.IsNullOrWhiteSpace(SelectedPath)
        && _validateFolder(SelectedPath);

    public void SelectFolder(string path)
    {
        _state = GameDataPreparationState
            .Select(path)
            .Validate(
                _validateFolder(path),
                Translations.SelectCorrectFolder);
        RaiseStateChanged();
    }

    public void SetPreparationFailure(string message)
    {
        _state = _state.Fail(message);
        RaiseStateChanged();
    }

    private void RaiseStateChanged()
    {
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(SelectedPath));
        OnPropertyChanged(nameof(CanConfirm));
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class GameDataLoadingViewModel : INotifyPropertyChanged
{
    private double _progress;

    public GameDataLoadingViewModel(DashboardTranslations translations)
    {
        Loading = translations.Loading;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Loading { get; }

    public double Progress
    {
        get => _progress;
        set
        {
            var next = Math.Clamp(value, 0, 100);
            if (Math.Abs(_progress - next) < 0.01)
            {
                return;
            }

            _progress = next;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(Progress)));
        }
    }
}
