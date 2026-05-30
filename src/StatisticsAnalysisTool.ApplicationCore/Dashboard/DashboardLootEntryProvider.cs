using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardLootAreaEvidence(string Index, int ClusterType, DateTime? EnteredAtUtc);
public sealed record DashboardCombatLootAction(string OpponentName, double Value);
public sealed record DashboardLootResolution(IReadOnlyList<DashboardStatisticEntry> Entries,
    IReadOnlyList<DashboardCombatLootAction> CombatLoot, bool HasIncompleteCombatEvidence);

/// <summary>Exact entry decisions with explicit event-time area, catalog and dungeon evidence.</summary>
public sealed class DashboardLootEntryProvider(
    Func<TrackingSessionEvent, DashboardStatisticContext, DashboardLootAreaEvidence?> area,
    Func<TrackingSessionEvent, TrackingDashboardLootCandidate, long?>? fallbackUnitPrice = null,
    Func<TrackingSessionEvent, TrackingDashboardLootCandidate, int?>? trackedChestRarity = null,
    Func<TrackingSessionEvent, TrackingDashboardLootCandidate, bool?>? isMob = null)
{
    private readonly Func<TrackingSessionEvent, DashboardStatisticContext, DashboardLootAreaEvidence?> _area
        = area ?? throw new ArgumentNullException(nameof(area));

    // Null is missing proof; an empty result is a proven discard (invalid item or Unknown rarity).
    public IReadOnlyList<DashboardStatisticEntry>? Resolve(TrackingSessionEvent value, DashboardStatisticContext context)
        => ResolveBatch(value, context)?.Entries;

    public DashboardLootResolution? ResolveBatch(TrackingSessionEvent value, DashboardStatisticContext context, bool includeCombat = false)
    {
        var batch = value.DashboardLoot;
        if (value.ReceivedAtUtc is null || value.ValueKind is not null || value.Value != 0
            || value.DashboardEconomy is not null || value.DashboardCombat is not null || value.DashboardMobs is not null || batch is null || batch.HasIncompleteEvidence
            || batch.Candidates is null || batch.Candidates.Count == 0
            || batch.Candidates.Any(x => x is null || x.ValueType is not (10 or 11))) return null;
        var evidence = _area(value, context);
        if (evidence is null) return null;
        var result = new List<DashboardStatisticEntry>();
        var combat = new List<DashboardCombatLootAction>(); var incompleteCombat = false;
        foreach (var row in batch.Candidates)
        {
            var entry = new DashboardStatisticEntry
            {
                OccurredAtUtc = value.ReceivedAtUtc.Value.UtcDateTime, ValueType = row.ValueType,
                MapType = context.MapType, DungeonMode = context.DungeonMode, ClusterMode = context.ClusterMode,
                CityFaction = 0, LootAreaIndex = evidence.Index, LootAreaClusterType = evidence.ClusterType
            };
            if (row.ValueType == 10)
            {
                var unit = (double)row.EstimatedMarketValueInternal / 10_000L;
                // WPF resolves price before AddLootValue validates the item/quantity.
                if (unit <= 0)
                {
                    var fallback = fallbackUnitPrice?.Invoke(value, row);
                    if (fallback is null) return null; // explicit 0 proves absent catalog item/no estimate
                    unit = fallback.Value;
                }
                var accepted = DashboardLootRules.TryTotal(row.ItemIndex, row.ItemQuantity, unit, out var total);
                // Combat loot runs even when AddLootValue rejects the item index.
                if (includeCombat && double.IsFinite(total) && total > 0)
                {
                    var mob = row.LootedFromName is null ? null : isMob is null
                        ? DashboardLootRules.IsMobBody(row.LootedFromName) : isMob(value, row);
                    if (mob is null) incompleteCombat = true;
                    else if (!mob.Value && !string.IsNullOrWhiteSpace(row.LootedFromName)) combat.Add(new(row.LootedFromName, total));
                }
                if (!accepted) continue;
                if (evidence.EnteredAtUtc is null) return null;
                result.Add(entry with { Value = total, ItemIndex = row.ItemIndex, ItemQuantity = row.ItemQuantity,
                    LootAreaEnteredAtUtc = evidence.EnteredAtUtc.Value });
            }
            else
            {
                var updated = row.UpdatedRarity;
                if (updated == 0)
                {
                    var tracked = trackedChestRarity?.Invoke(value, row);
                    if (tracked is null) return null; // explicit 0 permits registered/name fallback
                    updated = tracked.Value;
                }
                var rarity = DashboardLootRules.Rarity(row.UniqueName, row.RegisteredRarity, updated);
                if (rarity != 0) result.Add(entry with { Value = 1, TreasureRarity = rarity });
                // Chest entries never stamp the visit clock.
            }
        }
        return new(result, combat, incompleteCombat);
    }
}
