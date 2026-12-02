namespace StatisticsAnalysisTool.Network.Tracking;

public sealed class TrackingObservationAccumulator
{
    private readonly Dictionary<(TrackingObservationKind Kind, string Name), MutableObservationSummary> _observations = [];

    public IReadOnlyList<TrackingObservationSummary> Observations => _observations.Values
        .OrderBy(x => x.Kind)
        .ThenByDescending(x => x.Count)
        .ThenBy(x => x.Name)
        .Select(x => new TrackingObservationSummary(x.Kind, x.Name, x.Count, x.Total))
        .ToArray();

    public IReadOnlyList<TrackingFeatureSignal> FeatureSignals
    {
        get
        {
            uint kindsMask = 0;
            bool hasMobSeen = false;
            foreach (var entry in _observations.Values)
            {
                int kindBit = (int) entry.Kind;
                if (kindBit is >= 0 and < 32)
                {
                    kindsMask |= 1u << kindBit;
                }

                if (!hasMobSeen && entry.Name == "mob_seen")
                {
                    hasMobSeen = true;
                }
            }

            bool Has(TrackingObservationKind kind) => (kindsMask & (1u << (int) kind)) != 0;

            return
            [
                new("movement", Has(TrackingObservationKind.Movement)),
                new("combat", Has(TrackingObservationKind.Combat)),
                new("mobs", hasMobSeen),
                new("harvestables", Has(TrackingObservationKind.Harvesting)),
                new("fame", Has(TrackingObservationKind.Fame)),
                new("silver", Has(TrackingObservationKind.Silver)),
                new("loot", Has(TrackingObservationKind.Loot)),
                new("inventory", Has(TrackingObservationKind.Inventory)),
                new("mount", Has(TrackingObservationKind.Mount)),
                new("party/trade", Has(TrackingObservationKind.Party) || Has(TrackingObservationKind.Trade)),
                new("storage", Has(TrackingObservationKind.Storage)),
                new("dungeon", Has(TrackingObservationKind.Dungeon)),
                new("map", Has(TrackingObservationKind.Map)),
                new("progression", Has(TrackingObservationKind.Progression)),
                new("cluster", Has(TrackingObservationKind.Cluster)),
                new("market", Has(TrackingObservationKind.Market)),
                new("loadout", Has(TrackingObservationKind.Loadout)),
                new("building", Has(TrackingObservationKind.Building)),
                new("party", Has(TrackingObservationKind.Party)),
                new("mail", Has(TrackingObservationKind.Mail)),
                new("world", Has(TrackingObservationKind.World)),
                new("performance", Has(TrackingObservationKind.Performance))
            ];
        }
    }

    public void Add(IEnumerable<TrackingObservation> observations)
    {
        if (observations is TrackingObservation[] array)
        {
            for (var i = 0; i < array.Length; i++)
            {
                Add(array[i]);
            }

            return;
        }

        foreach (var observation in observations)
        {
            Add(observation);
        }
    }

    public void Add(TrackingObservation observation)
    {
        var key = (observation.Kind, observation.Name);
        if (!_observations.TryGetValue(key, out var summary))
        {
            summary = new MutableObservationSummary(observation.Kind, observation.Name);
            _observations[key] = summary;
        }

        summary.Count++;
        if (observation.Value is { } value)
        {
            summary.Total += value;
        }
    }

    public bool HasKind(TrackingObservationKind kind)
    {
        foreach (var entry in _observations.Values)
        {
            if (entry.Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    public bool HasName(string name)
    {
        foreach (var entry in _observations.Values)
        {
            if (entry.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class MutableObservationSummary(TrackingObservationKind kind, string name)
    {
        public TrackingObservationKind Kind { get; } = kind;
        public string Name { get; } = name;
        public long Count { get; set; }
        public double Total { get; set; }
    }
}
