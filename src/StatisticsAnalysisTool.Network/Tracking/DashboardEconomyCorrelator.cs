namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record EconomyEquipmentItem(long ObjectId, int Quantity, int Quality);

/// <summary>Current Windows correlation, including its per-action locks.</summary>
public sealed class DashboardEconomyCorrelator
{
    public int EquipmentStateCount => _equipmentItemStates.Count;
    public int PendingObservationCount => _upcomingQualityRerollItemUpdates.Count;
    public bool HasEquipmentState(long id) => _equipmentItemStates.ContainsKey(id);
    public bool HasPendingObservation(long id) => _upcomingQualityRerollItemUpdates.ContainsKey(id);
    #region Awakened weapon

    private readonly object _awakenedWeaponSyncRoot = new();
    private long _upcomingAwakenedWeaponActionTicks;
    private long _upcomingAwakenedWeaponBuildingObjectId = -1;
    private long _upcomingAwakenedWeaponCosts;
    private bool _upcomingAwakenedWeaponTraitUpgrade;
    private long _upcomingAwakenedWeaponTraitUpgradeUserObjectId = -1;
    private bool _upcomingAwakenedWeaponTraitUpgradeProc;

    public void SetUpcomingAwakenedWeaponAction(long buildingObjectId, long actionTicks, long costs)
    {
        if (buildingObjectId <= 0
            || actionTicks <= 0
            || costs <= 0)
        {
            return;
        }

        lock (_awakenedWeaponSyncRoot)
        {
            if (_upcomingAwakenedWeaponActionTicks == actionTicks
                && _upcomingAwakenedWeaponBuildingObjectId == buildingObjectId)
            {
                return;
            }

            _upcomingAwakenedWeaponActionTicks = actionTicks;
            _upcomingAwakenedWeaponBuildingObjectId = buildingObjectId;
            _upcomingAwakenedWeaponCosts = costs;
            _upcomingAwakenedWeaponTraitUpgrade = false;
            _upcomingAwakenedWeaponTraitUpgradeUserObjectId = -1;
            _upcomingAwakenedWeaponTraitUpgradeProc = false;
        }
    }

    public void RerollItemTraitValueFinished(long userObjectId, long buildingObjectId, bool isProc)
    {
        lock (_awakenedWeaponSyncRoot)
        {
            if (userObjectId <= 0
                || _upcomingAwakenedWeaponCosts <= 0
                || _upcomingAwakenedWeaponBuildingObjectId != buildingObjectId)
            {
                return;
            }

            _upcomingAwakenedWeaponTraitUpgrade = true;
            _upcomingAwakenedWeaponTraitUpgradeUserObjectId = userObjectId;
            _upcomingAwakenedWeaponTraitUpgradeProc |= isProc;
        }
    }

    public TrackingDashboardEconomyBatch AwakenedWeaponActionFinished(long userObjectId, long buildingObjectId)
    {
        long costs;
        bool traitUpgraded;
        bool traitUpgradeProcced;

        lock (_awakenedWeaponSyncRoot)
        {
            if (_upcomingAwakenedWeaponCosts <= 0
                || _upcomingAwakenedWeaponBuildingObjectId != buildingObjectId)
            {
                return null;
            }

            costs = _upcomingAwakenedWeaponCosts;
            traitUpgraded = _upcomingAwakenedWeaponTraitUpgrade
                            && _upcomingAwakenedWeaponTraitUpgradeUserObjectId == userObjectId;
            traitUpgradeProcced = traitUpgraded && _upcomingAwakenedWeaponTraitUpgradeProc;
            ResetUpcomingAwakenedWeaponAction();
        }

        return new(TrackingDashboardEconomy.AwakenedWeapon((double) costs / 10_000L, traitUpgraded, traitUpgradeProcced));
    }

    private void ResetUpcomingAwakenedWeaponAction()
    {
        _upcomingAwakenedWeaponActionTicks = 0;
        _upcomingAwakenedWeaponBuildingObjectId = -1;
        _upcomingAwakenedWeaponCosts = 0;
        _upcomingAwakenedWeaponTraitUpgrade = false;
        _upcomingAwakenedWeaponTraitUpgradeUserObjectId = -1;
        _upcomingAwakenedWeaponTraitUpgradeProc = false;
    }

    #endregion

    #region Item quality reroll

    private readonly object _qualityRerollSyncRoot = new();
    private readonly HashSet<long> _upcomingQualityRerollItemObjectIds = [];
    private readonly Dictionary<long, (int Quantity, int Quality)> _equipmentItemStates = [];
    private readonly Dictionary<long, QualityRerollItemUpdate> _upcomingQualityRerollItemUpdates = [];
    private readonly Dictionary<int, int> _upcomingQualityRerollSourceItemCounts = [];
    private long _upcomingQualityRerollCosts;
    private int _upcomingQualityRerollQuantity;

    public void SetUpcomingQualityReroll(
        IReadOnlyList<long> itemObjectIds,
        IReadOnlyList<int> itemQuantities,
        IReadOnlyList<int> itemQualities,
        long costs)
    {
        if (itemObjectIds == null
            || itemObjectIds.Count == 0
            || costs <= 0)
        {
            return;
        }

        lock (_qualityRerollSyncRoot)
        {
            _upcomingQualityRerollItemObjectIds.Clear();
            foreach (var itemObjectId in itemObjectIds)
            {
                _upcomingQualityRerollItemObjectIds.Add(itemObjectId);
            }

            _upcomingQualityRerollSourceItemCounts.Clear();
            long totalQuantity = 0;
            var itemCount = Math.Min(itemObjectIds.Count, itemQuantities.Count);
            for (var itemIndex = 0; itemIndex < itemCount; itemIndex++)
            {
                var quantity = itemQuantities[itemIndex];
                if (quantity <= 0)
                {
                    continue;
                }

                totalQuantity += quantity;
                var itemQuality = itemQualities.Count == 1
                    ? itemQualities[0]
                    : itemIndex < itemQualities.Count
                        ? itemQualities[itemIndex]
                        : -1;
                if (itemQuality is >= 0 and < 4)
                {
                    var currentQuantity = _upcomingQualityRerollSourceItemCounts.GetValueOrDefault(itemQuality);
                    _upcomingQualityRerollSourceItemCounts[itemQuality] = (int) Math.Min(
                        (long) currentQuantity + quantity,
                        int.MaxValue);
                }
            }

            _upcomingQualityRerollCosts = costs;
            _upcomingQualityRerollQuantity = (int) Math.Min(totalQuantity, int.MaxValue);
            _upcomingQualityRerollItemUpdates.Clear();
        }
    }

    public void TrackEquipmentItem(EconomyEquipmentItem item)
    {
        if (item == null
            || item.ObjectId <= 0
            || item.Quality == -1)
        {
            return;
        }

        lock (_qualityRerollSyncRoot)
        {
            var hasPreviousState = _equipmentItemStates.TryGetValue(item.ObjectId, out var previousState);
            if (_upcomingQualityRerollCosts > 0)
            {
                if (!_upcomingQualityRerollItemUpdates.TryGetValue(item.ObjectId, out var itemUpdate))
                {
                    itemUpdate = new QualityRerollItemUpdate(hasPreviousState);
                    _upcomingQualityRerollItemUpdates[item.ObjectId] = itemUpdate;
                }

                itemUpdate.AddObservation(
                    item,
                    hasPreviousState ? previousState : null);
            }

            _equipmentItemStates[item.ObjectId] = (item.Quantity, item.Quality);
        }
    }

    public void RemoveEquipmentItem(long itemObjectId)
    {
        lock (_qualityRerollSyncRoot)
        {
            _equipmentItemStates.Remove(itemObjectId);
        }
    }

    public TrackingDashboardEconomyBatch QualityRerollFinished(
        IReadOnlyCollection<long> resultItemObjectIds,
        IReadOnlyCollection<long> sourceItemObjectIds)
    {
        long costs;
        IReadOnlyDictionary<int, int> improvedItemCounts;
        IReadOnlyDictionary<int, int> sourceItemCounts;

        lock (_qualityRerollSyncRoot)
        {
            if (_upcomingQualityRerollCosts <= 0
                || resultItemObjectIds == null
                || sourceItemObjectIds == null
                || (!resultItemObjectIds.Any(_upcomingQualityRerollItemObjectIds.Contains)
                    && !sourceItemObjectIds.Any(_upcomingQualityRerollItemObjectIds.Contains)))
            {
                return null;
            }

            costs = _upcomingQualityRerollCosts;
            improvedItemCounts = GetImprovedQualityRerollItemCounts(resultItemObjectIds);
            sourceItemCounts = new Dictionary<int, int>(_upcomingQualityRerollSourceItemCounts);
            ResetUpcomingQualityReroll();
        }

        return new(TrackingDashboardEconomy.QualityReroll((double) costs / 10_000L, improvedItemCounts, sourceItemCounts));
    }

    private IReadOnlyDictionary<int, int> GetImprovedQualityRerollItemCounts(
        IReadOnlyCollection<long> resultItemObjectIds)
    {
        var result = new Dictionary<int, int>();
        var remainingQuantity = _upcomingQualityRerollQuantity > 0
            ? _upcomingQualityRerollQuantity
            : int.MaxValue;

        foreach (var itemObjectId in resultItemObjectIds.Distinct())
        {
            if (remainingQuantity <= 0
                || !_upcomingQualityRerollItemUpdates.TryGetValue(itemObjectId, out var itemUpdate)
                || itemUpdate.LatestQuality <= 0)
            {
                continue;
            }

            var alreadyCounted = result.GetValueOrDefault(itemUpdate.LatestQuality);
            var eligibleQuantity = GetEligibleQualityRerollQuantity(itemUpdate.LatestQuality);
            var improvedQuantity = Math.Min(
                itemUpdate.GetImprovedQuantity(),
                Math.Min(remainingQuantity, eligibleQuantity - alreadyCounted));
            if (improvedQuantity <= 0)
            {
                continue;
            }

            result[itemUpdate.LatestQuality] = alreadyCounted + improvedQuantity;
            remainingQuantity -= improvedQuantity;
        }

        return result;
    }

    private int GetEligibleQualityRerollQuantity(int resultQuality)
    {
        if (_upcomingQualityRerollSourceItemCounts.Count == 0)
        {
            return _upcomingQualityRerollQuantity > 0
                ? _upcomingQualityRerollQuantity
                : int.MaxValue;
        }

        long eligibleQuantity = 0;
        foreach (var sourceItemCount in _upcomingQualityRerollSourceItemCounts)
        {
            if (sourceItemCount.Key >= 0
                && sourceItemCount.Key < resultQuality)
            {
                eligibleQuantity += sourceItemCount.Value;
            }
        }

        return (int) Math.Min(eligibleQuantity, int.MaxValue);
    }

    private void ResetUpcomingQualityReroll()
    {
        _upcomingQualityRerollItemObjectIds.Clear();
        _upcomingQualityRerollItemUpdates.Clear();
        _upcomingQualityRerollSourceItemCounts.Clear();
        _upcomingQualityRerollCosts = 0;
        _upcomingQualityRerollQuantity = 0;
    }

    private sealed class QualityRerollItemUpdate
    {
        private readonly bool _hadKnownState;
        private int _observationCount;
        private int _addedQuantity;
        private int _latestQuantity;

        public QualityRerollItemUpdate(bool hadKnownState)
        {
            _hadKnownState = hadKnownState;
        }

        public int LatestQuality { get; private set; } = -1;

        public void AddObservation(
            EconomyEquipmentItem item,
            (int Quantity, int Quality)? previousState)
        {
            _observationCount++;
            _latestQuantity = item.Quantity;
            LatestQuality = item.Quality;

            if (!previousState.HasValue)
            {
                return;
            }

            var quantityAdded = item.Quality switch
            {
                _ when item.Quality > previousState.Value.Quality => item.Quantity,
                _ when item.Quality == previousState.Value.Quality
                       && item.Quantity > previousState.Value.Quantity => item.Quantity - previousState.Value.Quantity,
                _ => 0
            };
            _addedQuantity = (int) Math.Min((long) _addedQuantity + quantityAdded, int.MaxValue);
        }

        public int GetImprovedQuantity()
        {
            if (_addedQuantity > 0)
            {
                return _addedQuantity;
            }

            return !_hadKnownState && _observationCount == 1
                ? Math.Max(0, _latestQuantity)
                : 0;
        }
    }

    #endregion

}
