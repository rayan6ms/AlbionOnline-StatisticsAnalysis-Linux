namespace StatisticsAnalysisTool.Network.Tracking;

public sealed class TrackingObservationAccumulator
{
    private readonly Dictionary<string, MutableObservationSummary> _observations = [];

    public IReadOnlyList<TrackingObservationSummary> Observations => _observations.Values
        .OrderBy(x => x.Kind)
        .ThenByDescending(x => x.Count)
        .ThenBy(x => x.Name)
        .Select(x => new TrackingObservationSummary(x.Kind, x.Name, x.Count, x.Total))
        .ToArray();

    public IReadOnlyList<TrackingFeatureSignal> FeatureSignals =>
    [
        new("movement", HasKind(TrackingObservationKind.Movement)),
        new("combat", HasKind(TrackingObservationKind.Combat)),
        new("mobs", HasName("mob_seen")),
        new("harvestables", HasKind(TrackingObservationKind.Harvesting)),
        new("fame", HasKind(TrackingObservationKind.Fame)),
        new("silver", HasKind(TrackingObservationKind.Silver)),
        new("loot", HasKind(TrackingObservationKind.Loot)),
        new("inventory", HasKind(TrackingObservationKind.Inventory)),
        new("mount", HasKind(TrackingObservationKind.Mount)),
        new("party/trade", HasKind(TrackingObservationKind.Party) || HasKind(TrackingObservationKind.Trade)),
        new("storage", HasKind(TrackingObservationKind.Storage)),
        new("dungeon", HasKind(TrackingObservationKind.Dungeon)),
        new("map", HasKind(TrackingObservationKind.Map)),
        new("progression", HasKind(TrackingObservationKind.Progression)),
        new("cluster", HasKind(TrackingObservationKind.Cluster)),
        new("market", HasKind(TrackingObservationKind.Market)),
        new("loadout", HasKind(TrackingObservationKind.Loadout)),
        new("building", HasKind(TrackingObservationKind.Building)),
        new("party", HasKind(TrackingObservationKind.Party)),
        new("mail", HasKind(TrackingObservationKind.Mail)),
        new("world", HasKind(TrackingObservationKind.World)),
        new("performance", HasKind(TrackingObservationKind.Performance))
    ];

    public void Add(IEnumerable<TrackingObservation> observations)
    {
        foreach (var observation in observations)
        {
            Add(observation);
        }
    }

    public void Add(TrackingObservation observation)
    {
        var key = $"{observation.Kind}:{observation.Name}";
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
        return _observations.Values.Any(x => x.Kind == kind);
    }

    public bool HasName(string name)
    {
        return _observations.Values.Any(x => x.Name == name);
    }

    private sealed class MutableObservationSummary(TrackingObservationKind kind, string name)
    {
        public TrackingObservationKind Kind { get; } = kind;
        public string Name { get; } = name;
        public long Count { get; set; }
        public double Total { get; set; }
    }
}
