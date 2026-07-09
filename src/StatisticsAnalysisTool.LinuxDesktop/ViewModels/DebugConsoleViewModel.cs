using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record DebugConsoleEntryViewModel(
    DateTime TimestampUtc,
    string Category,
    string Message,
    IBrush CategoryBrush)
{
    public string TimestampText => TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff");
    public string FormattedLine => $"[{TimestampText}] [{Category}] {Message}";
}

internal sealed class DebugConsoleViewModel : INotifyPropertyChanged
{
    private const int MaxEntries = 1000;

    private static readonly IBrush IpcBrush = new ImmutableSolidColorBrush(Color.Parse("#3498DB"));
    private static readonly IBrush CaptureBrush = new ImmutableSolidColorBrush(Color.Parse("#2ECC71"));
    private static readonly IBrush GameDataBrush = new ImmutableSolidColorBrush(Color.Parse("#9B59B6"));
    private static readonly IBrush SaveBrush = new ImmutableSolidColorBrush(Color.Parse("#F1C40F"));
    private static readonly IBrush AlertBrush = new ImmutableSolidColorBrush(Color.Parse("#E67E22"));
    private static readonly IBrush ErrorBrush = new ImmutableSolidColorBrush(Color.Parse("#FC6163"));
    private static readonly IBrush DefaultBrush = new ImmutableSolidColorBrush(Color.Parse("#A9B5C1"));

    private readonly List<DebugConsoleEntryViewModel> _allEntries = [];
    private readonly object _sync = new();
    private bool _isCapturing = true;
    private string _filterText = string.Empty;

    public DebugConsoleViewModel(DashboardTranslations translations, string? initialFilter = null)
    {
        Translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _filterText = initialFilter?.Trim() ?? string.Empty;

        StartCommand = new DelegateCommand(() => IsCapturing = true, () => !IsCapturing);
        StopCommand = new DelegateCommand(() => IsCapturing = false, () => IsCapturing);
        ResetCommand = new DelegateCommand(Clear);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }
    public ObservableCollection<DebugConsoleEntryViewModel> FilteredEntries { get; } = [];

    public DelegateCommand StartCommand { get; }
    public DelegateCommand StopCommand { get; }
    public ICommand ResetCommand { get; }

    public string Title => Translations.Debug;
    public int TotalEntryCount
    {
        get
        {
            lock (_sync)
            {
                return _allEntries.Count;
            }
        }
    }

    public bool IsCapturing
    {
        get => _isCapturing;
        set
        {
            if (_isCapturing == value)
            {
                return;
            }

            _isCapturing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            StartCommand.RaiseCanExecuteChanged();
            StopCommand.RaiseCanExecuteChanged();
        }
    }

    public string StatusText => IsCapturing ? "Capturing" : "Paused";

    public string FilterText
    {
        get => _filterText;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_filterText, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _filterText = normalized;
            OnPropertyChanged();
            RebuildFilteredEntries();
        }
    }

    public void Append(string category, string message, DateTime? timestampUtc = null)
    {
        if (!_isCapturing || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var entry = new DebugConsoleEntryViewModel(
            timestampUtc ?? DateTime.UtcNow,
            string.IsNullOrWhiteSpace(category) ? "APP" : category.Trim().ToUpperInvariant(),
            message.Trim(),
            ResolveCategoryBrush(category));

        lock (_sync)
        {
            _allEntries.Add(entry);
            if (_allEntries.Count > MaxEntries)
            {
                _allEntries.RemoveRange(0, _allEntries.Count - MaxEntries);
            }
        }

        void UpdateUi()
        {
            if (MatchesFilter(entry, _filterText))
            {
                FilteredEntries.Add(entry);
                while (FilteredEntries.Count > MaxEntries)
                {
                    FilteredEntries.RemoveAt(0);
                }
            }

            OnPropertyChanged(nameof(TotalEntryCount));
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            UpdateUi();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateUi);
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _allEntries.Clear();
        }

        void ClearUi()
        {
            FilteredEntries.Clear();
            OnPropertyChanged(nameof(TotalEntryCount));
        }

        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            ClearUi();
        }
        else
        {
            Dispatcher.UIThread.Post(ClearUi);
        }
    }

    public string BuildClipboardText()
    {
        return string.Join(Environment.NewLine, FilteredEntries.Select(x => x.FormattedLine));
    }

    private void RebuildFilteredEntries()
    {
        DebugConsoleEntryViewModel[] snapshot;
        lock (_sync)
        {
            snapshot = _allEntries.ToArray();
        }

        FilteredEntries.Clear();
        foreach (var entry in snapshot)
        {
            if (MatchesFilter(entry, _filterText))
            {
                FilteredEntries.Add(entry);
            }
        }
    }

    internal static bool MatchesFilter(DebugConsoleEntryViewModel entry, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        var tokens = filter.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return true;
        }

        foreach (var token in tokens)
        {
            if (entry.Category.Contains(token, StringComparison.OrdinalIgnoreCase)
                || entry.Message.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IBrush ResolveCategoryBrush(string? category) =>
        category?.Trim().ToUpperInvariant() switch
        {
            "IPC" => IpcBrush,
            "CAPTURE" => CaptureBrush,
            "GAMEDATA" => GameDataBrush,
            "SAVE" => SaveBrush,
            "ALERT" => AlertBrush,
            "ERROR" => ErrorBrush,
            _ => DefaultBrush
        };

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
