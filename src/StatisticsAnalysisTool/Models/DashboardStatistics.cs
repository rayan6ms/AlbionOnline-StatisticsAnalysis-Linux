using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.Properties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ValueType = StatisticsAnalysisTool.Enumerations.ValueType;

namespace StatisticsAnalysisTool.Models;

public class DashboardStatistics
{
    [JsonIgnore]
    private readonly object _syncRoot = new();

    [JsonIgnore]
    private DateTime _nextCleanupUtc = DateTime.MinValue;

    public List<StatisticEntry> Entries { get; set; } = new();
    public List<StatisticSession> Sessions { get; set; } = new();

    public void InitializeAfterLoad(DateTime nowUtc)
    {
        lock (_syncRoot)
        {
            Entries ??= [];
            Sessions ??= [];

            CloseOpenSessionsInternal();
            RemoveExpiredDataInternal(nowUtc);
        }
    }

    public StatisticSession StartSession(string characterName, ServerLocation serverLocation, DateTime startedAtUtc)
    {
        lock (_syncRoot)
        {
            var activeSession = Sessions.LastOrDefault(x => !x.EndedAtUtc.HasValue);
            var transition = CharacterSessionLifecycle.StartDashboard(
                ToPortable(activeSession), characterName, (AlbionServerLocation) serverLocation, startedAtUtc);
            if (!transition.Changed)
            {
                return activeSession;
            }

            if (activeSession != null)
            {
                activeSession.EndedAtUtc = transition.Previous.EndedAtUtc;
            }

            var session = new StatisticSession
            {
                Id = transition.Current.Id,
                StartedAtUtc = transition.Current.StartedAtUtc,
                CharacterName = transition.Current.CharacterName,
                ServerLocation = (ServerLocation) transition.Current.Server
            };

            Sessions.Add(session);
            RemoveExpiredDataIfRequiredInternal(startedAtUtc);
            return session;
        }
    }

    public StatisticSession GetActiveSession()
    {
        lock (_syncRoot)
        {
            return Sessions.LastOrDefault(x => !x.EndedAtUtc.HasValue);
        }
    }

    public bool EndActiveSession(DateTime endedAtUtc)
    {
        lock (_syncRoot)
        {
            var activeSession = Sessions.LastOrDefault(x => !x.EndedAtUtc.HasValue);
            if (activeSession == null)
            {
                return false;
            }

            activeSession.EndedAtUtc = CharacterSessionLifecycle.End(ToPortable(activeSession), endedAtUtc).EndedAtUtc;
            return true;
        }
    }

    public void Add(StatisticEntry entry)
    {
        if (entry == null)
        {
            return;
        }

        lock (_syncRoot)
        {
            Entries.Add(entry);
            RemoveExpiredDataIfRequiredInternal(entry.OccurredAtUtc);
        }
    }

    public bool TryAddCombatLootValue(
        Guid sessionId,
        string opponentName,
        double value,
        DateTime earliestOccurredAtUtc)
    {
        if (!StatisticsAnalysisTool.Network.Tracking.DashboardCombatRules.CanAssociateLoot(sessionId, opponentName, value))
        {
            return false;
        }

        lock (_syncRoot)
        {
            var killEntry = Entries
                .Where(entry => StatisticsAnalysisTool.Network.Tracking.DashboardCombatRules.IsLootTarget(
                    entry.SessionId, (int)entry.ValueType, entry.OccurredAtUtc, entry.CombatOpponentName,
                    sessionId, opponentName, earliestOccurredAtUtc))
                .OrderByDescending(entry => entry.OccurredAtUtc)
                .FirstOrDefault();
            if (killEntry == null)
            {
                return false;
            }

            killEntry.CombatLootValue += value;
            return true;
        }
    }

    public bool RemoveSession(Guid sessionId)
    {
        lock (_syncRoot)
        {
            var wasRemoved = Sessions.RemoveAll(x => x.Id == sessionId) > 0;
            if (!wasRemoved)
            {
                return false;
            }

            Entries.RemoveAll(x => x.SessionId == sessionId);
            return true;
        }
    }

    public DashboardStatistics CreateSnapshot()
    {
        lock (_syncRoot)
        {
            return new DashboardStatistics
            {
                Entries = Entries
                    .Select(x => new StatisticEntry
                    {
                        SessionId = x.SessionId,
                        OccurredAtUtc = x.OccurredAtUtc,
                        ValueType = x.ValueType,
                        Value = x.Value,
                        MapType = x.MapType,
                        DungeonMode = x.DungeonMode,
                        ClusterMode = x.ClusterMode,
                        CityFaction = x.CityFaction,
                        ItemIndex = x.ItemIndex,
                        ItemQuantity = x.ItemQuantity,
                        LootAreaIndex = x.LootAreaIndex,
                        LootAreaClusterType = x.LootAreaClusterType,
                        LootAreaEnteredAtUtc = x.LootAreaEnteredAtUtc,
                        TreasureRarity = x.TreasureRarity,
                        ItemQuality = x.ItemQuality,
                        CombatAreaIndex = x.CombatAreaIndex,
                        CombatAreaClusterType = x.CombatAreaClusterType,
                        CombatOpponentName = x.CombatOpponentName,
                        CombatLootValue = x.CombatLootValue,
                        CombatKiller = x.CombatKiller?.CreateSnapshot(),
                        CombatVictim = x.CombatVictim?.CreateSnapshot(),
                        MobUniqueName = x.MobUniqueName
                    })
                    .ToList(),
                Sessions = Sessions.Select(CloneSession).ToList()
            };
        }
    }

    public List<StatisticSession> CreateSessionSnapshot()
    {
        lock (_syncRoot)
        {
            return Sessions.Select(CloneSession).ToList();
        }
    }

    private static StatisticSession CloneSession(StatisticSession session)
    {
        return new StatisticSession
        {
            Id = session.Id,
            StartedAtUtc = session.StartedAtUtc,
            EndedAtUtc = session.EndedAtUtc,
            CharacterName = session.CharacterName,
            ServerLocation = session.ServerLocation
        };
    }

    private void CloseOpenSessionsInternal()
    {
        foreach (var session in Sessions.Where(x => !x.EndedAtUtc.HasValue))
        {
            var entryTimesUtc = Entries
                .Where(x => x.SessionId == session.Id)
                .Select(x => x.OccurredAtUtc);

            session.EndedAtUtc = CharacterSessionLifecycle.RecoverDashboard(ToPortable(session), entryTimesUtc).EndedAtUtc;
        }
    }

    private static CharacterTrackingSession ToPortable(StatisticSession session)
        => session == null ? null : new(
            session.Id, session.StartedAtUtc, session.CharacterName,
            (AlbionServerLocation) session.ServerLocation, session.EndedAtUtc);

    private void RemoveExpiredDataIfRequiredInternal(DateTime nowUtc)
    {
        if (nowUtc < _nextCleanupUtc)
        {
            return;
        }

        RemoveExpiredDataInternal(nowUtc);
    }

    private void RemoveExpiredDataInternal(DateTime nowUtc)
    {
        var cutoffUtc = CharacterSessionRetention.DashboardCutoff(nowUtc, Settings.Default.KeepDashboardStatisticsForDays);
        Entries.RemoveAll(x => x.OccurredAtUtc < cutoffUtc);

        var retainedSessionIds = Entries.Select(x => x.SessionId).ToHashSet();
        Sessions.RemoveAll(x => x.EndedAtUtc.HasValue
                                && x.EndedAtUtc.Value < cutoffUtc
                                && !retainedSessionIds.Contains(x.Id));

        _nextCleanupUtc = nowUtc.Date.AddDays(1);
    }
}
