using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class LootComparatorSaveNameWindow : Window
{
    public LootComparatorSaveNameWindow()
    {
        InitializeComponent();
        WindowChromeHelper.AttachRoundedChrome(this, WindowChromeBorder);
        Opened += (_, _) => SaveNameTextBox.Focus();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is LootComparatorSaveNameViewModel viewModel
            && viewModel.CanSave)
        {
            Close(viewModel.Name.Trim());
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) =>
        Close(null);

    private void Header_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}

internal sealed class LootComparatorSaveNameViewModel : INotifyPropertyChanged
{
    private string _name = string.Empty;

    public LootComparatorSaveNameViewModel(
        string title,
        string prompt,
        string save,
        string cancel)
    {
        Title = title;
        Prompt = prompt;
        Save = save;
        Cancel = cancel;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Title { get; }
    public string Prompt { get; }
    public string Save { get; }
    public string Cancel { get; }
    public bool CanSave => !string.IsNullOrWhiteSpace(Name);

    public string Name
    {
        get => _name;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_name, next, StringComparison.Ordinal))
            {
                return;
            }

            _name = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSave));
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
