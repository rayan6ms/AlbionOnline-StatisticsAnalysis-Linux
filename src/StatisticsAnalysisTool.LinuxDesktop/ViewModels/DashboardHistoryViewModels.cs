using System.ComponentModel;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record DashboardHistoryRangeOption(
    string Name,
    DashboardHistoryRange Range);

internal sealed class DashboardHistorySeriesFilterViewModel : INotifyPropertyChanged
{
    private readonly Action _selectionChanged;
    private bool _isSelected = true;

    public DashboardHistorySeriesFilterViewModel(
        DashboardStatisticValueType valueType,
        string name,
        string brush,
        Action selectionChanged)
    {
        ValueType = valueType;
        Name = name;
        Brush = brush;
        _selectionChanged = selectionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardStatisticValueType ValueType { get; }
    public string Name { get; }
    public string Brush { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsSelected)));
            _selectionChanged();
        }
    }
}
