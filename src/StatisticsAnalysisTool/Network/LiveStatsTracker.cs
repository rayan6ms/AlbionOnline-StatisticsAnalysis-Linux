using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Manager;
using StatisticsAnalysisTool.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using ValueType = StatisticsAnalysisTool.Enumerations.ValueType;

namespace StatisticsAnalysisTool.Network;

public class LiveStatsTracker
{
    private readonly MainWindowViewModel _mainWindowViewModel;
    private readonly TrackingController _trackingController;
    private readonly DashboardSessionService _dashboardSession = new();
    private readonly DispatcherTimer _dispatcherTimer = new();

    private sealed class SlidingWindow
    {
        private readonly Queue<Entry> _q = new();
        private readonly Lock _gate = new();
        private double _sum;

        private readonly TimeSpan _window = TimeSpan.FromHours(1);

        private readonly struct Entry(DateTime ts, double val)
        {
            public DateTime Timestamp { get; } = ts;
            public double Value { get; } = val;
        }

        public void Clear()
        {
            lock (_gate)
            {
                _q.Clear();
                _sum = 0;
            }
        }

        public void Add(double value, DateTime nowUtc)
        {
            lock (_gate)
            {
                _q.Enqueue(new Entry(nowUtc, value));
                _sum += value;
                PurgeOld_NoLock(nowUtc);
            }
        }

        public (double Sum, double WindowSeconds) Snapshot(DateTime nowUtc)
        {
            lock (_gate)
            {
                PurgeOld_NoLock(nowUtc);
                if (_q.Count == 0)
                {
                    return (0d, 0d);
                }

                var oldest = _q.Peek().Timestamp;
                var seconds = Math.Max(0, Math.Min(_window.TotalSeconds, (nowUtc - oldest).TotalSeconds));

                if (seconds < 1)
                {
                    seconds = 1;
                }

                return (_sum, seconds);
            }
        }

        private void PurgeOld_NoLock(DateTime nowUtc)
        {
            var cutoff = nowUtc - _window;
            while (_q.Count > 0 && _q.Peek().Timestamp < cutoff)
            {
                _sum -= _q.Dequeue().Value;
            }
        }
    }

    private readonly SlidingWindow _factionPointsWin = new();

    private double _totalGainedFactionPointsInSession;

    private CityFaction _currentCityFaction = CityFaction.Unknown;

    public LiveStatsTracker(TrackingController trackingController, MainWindowViewModel mainWindowViewModel)
    {
        _trackingController = trackingController;
        _mainWindowViewModel = mainWindowViewModel;

        _dispatcherTimer.Interval = StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardRefreshPolicy.SessionTimeInterval;
        _dispatcherTimer.Tick += UpdateUi;
    }

    public void Add(ValueType valueType, double value, CityFaction cityFaction = CityFaction.Unknown)
    {
        if (!_trackingController.IsTrackingAllowedByMainCharacter())
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;

        switch (valueType)
        {
            case ValueType.Fame:
                _dashboardSession.RecordValue(DashboardSessionMetric.Fame, value, now);
                break;

            case ValueType.ReSpec:
                _dashboardSession.RecordValue(DashboardSessionMetric.ReSpec, value, now);
                break;

            case ValueType.Silver:
                _dashboardSession.RecordValue(DashboardSessionMetric.Silver, value, now);
                break;

            case ValueType.FactionPoints:
                _totalGainedFactionPointsInSession += value;
                _factionPointsWin.Add(value, now.UtcDateTime);
                _currentCityFaction = cityFaction;
                break;

            case ValueType.Might:
                _dashboardSession.RecordValue(DashboardSessionMetric.Might, value, now);
                break;

            case ValueType.Favor:
                _dashboardSession.RecordValue(DashboardSessionMetric.Favor, value, now);
                break;

            case ValueType.PaidSilverForReSpec:
                _dashboardSession.RecordValue(
                    DashboardSessionMetric.PaidSilverForReSpec,
                    value,
                    now);
                break;
        }

        Start();
    }

    public void Start()
    {
        if (!_dispatcherTimer.IsEnabled)
        {
            _dispatcherTimer.Start();
        }
    }

    public void Stop()
    {
        if (_dispatcherTimer.IsEnabled)
        {
            _dispatcherTimer.Stop();
        }
    }

    public void Reset()
    {
        var now = DateTimeOffset.UtcNow;
        _dashboardSession.Reset(now);

        _factionPointsWin.Clear();

        _totalGainedFactionPointsInSession = 0;
        _currentCityFaction = CityFaction.Unknown;

        _mainWindowViewModel.DashboardBindings.Reset();

        var factionValues = _mainWindowViewModel.FactionPointStats.FirstOrDefault();
        if (factionValues != null)
        {
            factionValues.ValuePerHour = 0;
            factionValues.Value = 0;
            factionValues.CityFaction = CityFaction.Unknown;
        }

        UpdateUi(null, EventArgs.Empty);
    }

    private void UpdateUi(object sender, EventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        var dashboard = _dashboardSession.Refresh(now);

        // Session totals
        _mainWindowViewModel.DashboardBindings.TotalGainedFameInSession = dashboard.Fame.Total;
        _mainWindowViewModel.DashboardBindings.TotalGainedReSpecPointsInSession = dashboard.ReSpec.Total;
        _mainWindowViewModel.DashboardBindings.TotalGainedSilverInSession = dashboard.Silver.Total;
        _mainWindowViewModel.DashboardBindings.TotalGainedMightInSession = dashboard.Might.Total;
        _mainWindowViewModel.DashboardBindings.TotalGainedFavorInSession = dashboard.Favor.Total;
        _mainWindowViewModel.DashboardBindings.TotalSilverCostForReSpecInSession =
            dashboard.PaidSilverForReSpec.Total;

        // Sliding Window
        var (factionSum, factionSec) = _factionPointsWin.Snapshot(now.UtcDateTime);

        // Per hour
        _mainWindowViewModel.DashboardBindings.FamePerHour = dashboard.Fame.PerHour;
        _mainWindowViewModel.DashboardBindings.ReSpecPointsPerHour = dashboard.ReSpec.PerHour;
        _mainWindowViewModel.DashboardBindings.SilverPerHour = dashboard.Silver.PerHour;
        _mainWindowViewModel.DashboardBindings.MightPerHour = dashboard.Might.PerHour;
        _mainWindowViewModel.DashboardBindings.FavorPerHour = dashboard.Favor.PerHour;
        _mainWindowViewModel.DashboardBindings.SilverCostForReSpecHour =
            dashboard.PaidSilverForReSpec.PerHour;

        var factionPointStat = _mainWindowViewModel.FactionPointStats.FirstOrDefault();
        if (factionPointStat != null)
        {
            factionPointStat.CityFaction = _currentCityFaction;
            factionPointStat.ValuePerHour = factionSum * 3600.0 / factionSec;
            factionPointStat.Value = _totalGainedFactionPointsInSession;
        }

        _trackingController.StatisticController.UpdateDashboardSessionTime(now.UtcDateTime);
    }
}
