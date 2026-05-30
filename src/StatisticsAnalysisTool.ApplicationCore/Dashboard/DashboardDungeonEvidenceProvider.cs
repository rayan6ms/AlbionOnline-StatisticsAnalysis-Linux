using System.Globalization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardDungeonPolicy(bool TrackingEnabled, bool MainCharacterAllowed);
public sealed record DashboardDungeonRunEvidence(int MapType, int Mode, bool Active,
    IReadOnlyList<Guid> MapGuids, int EntranceTier = -1, int EntranceLevel = -1)
{
    public IReadOnlyList<int> PoiObjectIds { get; init; } = [];
}
public sealed record DashboardDungeonBaseline(IReadOnlyList<DashboardDungeonRunEvidence> Runs,
    Guid? CurrentGuid = null, Guid? LastMapGuid = null);
public enum DashboardDungeonCommandKind { ApplyTrackingState, ClearRuns, RemoveRun }
// Ordered application actions, applied before the indicated packet. These are explicit
// inputs, not capture-helper settings or inferred changes to a latest policy snapshot.
public sealed record DashboardDungeonCommand(long BeforeCaptureSequence, DashboardDungeonCommandKind Kind,
    bool TrackingEnabled = true, int RunIndex = -1);
public sealed record DashboardDungeonEvidence(int Mode, Guid? CurrentGuid, DashboardDungeonRunEvidence? Run);

/// <summary>
/// Immutable evidence for one frozen input image. Callers attest its starting controller
/// state, all in-frame commands and event-time policy/catalog, with serialized completed
/// handlers. No production binding.
/// </summary>
public sealed class DashboardDungeonEvidenceProvider
{
    private const int MaximumRuns = 8192;
    private readonly Dictionary<TrackingSessionEvent, DashboardDungeonEvidence?> _evidence = new(ReferenceEqualityComparer.Instance);

    public DashboardDungeonEvidenceProvider(TrackingPacketSnapshot snapshot, DashboardWorldCatalog catalog,
        CultureInfo culture, Func<string, string> translate, DashboardDungeonBaseline? baseline,
        IReadOnlyList<DashboardDungeonCommand> commands, Func<TrackingDashboardDungeonEvent, DashboardDungeonPolicy?> policy,
        Func<Guid>? staticGuid = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot); ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(culture); ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(commands); ArgumentNullException.ThrowIfNull(policy);
        // This is an isolated correctness boundary, not an unbounded history index.
        if (snapshot.SessionEvents is null || snapshot.SessionEvents.Count > 65_536
            || snapshot.DashboardDungeonEvents is null || snapshot.DashboardDungeonEvents.Count > MaximumRuns
            || commands.Count > MaximumRuns || snapshot.SessionEvents.Any(x => x is null)
            || snapshot.DashboardDungeonEvents.Any(x => x is null) || commands.Any(x => x is null)) return;
        culture = CultureInfo.ReadOnly((CultureInfo)culture.Clone());
        var state = new State(catalog, culture, translate, baseline, staticGuid ?? Guid.NewGuid);
        var raw = snapshot.DashboardDungeonEvents.ToArray(); var commandRows = commands.ToArray();
        var complete = snapshot.CaptureStartedAt is not null && snapshot.LatestCaptureSequence is >= 0
            && snapshot.LatestDashboardDungeonEventSequence is >= 0 && raw.Length <= 8192
            && raw.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, raw.Length).Select(x => (long)x))
            && snapshot.LatestDashboardDungeonEventSequence == raw.Length
            && raw.All(x => x.CaptureSequence > 0 && x.CaptureSequence <= snapshot.LatestCaptureSequence)
            && raw.Zip(raw.Skip(1)).All(x => x.First.CaptureSequence < x.Second.CaptureSequence)
            && commandRows.Length <= 8192 && commandRows.All(x => x.BeforeCaptureSequence > 0)
            && commandRows.Zip(commandRows.Skip(1)).All(x => x.First.BeforeCaptureSequence <= x.Second.BeforeCaptureSequence);
        var index = 0; var commandIndex = 0; long sequence = 0; long capture = 0;
        foreach (var value in snapshot.SessionEvents.OrderBy(x => x.CaptureSequence).ThenBy(x => x.Sequence))
        {
            var at = value.CaptureSequence;
            if (at is null or <= 0 || at > snapshot.LatestCaptureSequence) { _evidence[value] = null; continue; }
            while (index < raw.Length && raw[index].CaptureSequence <= at)
            {
                var next = raw[index++];
                while (commandIndex < commandRows.Length && commandRows[commandIndex].BeforeCaptureSequence <= next.CaptureSequence)
                    state.Command(commandRows[commandIndex++]);
                complete &= next.Sequence == ++sequence && next.CaptureSequence > capture
                    && next.CaptureSequence <= snapshot.LatestCaptureSequence && !next.HasIncompleteEvidence;
                capture = next.CaptureSequence;
                if (complete) complete = state.Apply(next, policy);
            }
            while (commandIndex < commandRows.Length && commandRows[commandIndex].BeforeCaptureSequence <= at)
                state.Command(commandRows[commandIndex++]);
            _evidence[value] = complete ? state.Freeze() : null;
        }
    }

    public DashboardDungeonEvidence? Resolve(TrackingSessionEvent value) => _evidence.GetValueOrDefault(value);
    public int? ResolveMode(TrackingSessionEvent value) => Resolve(value)?.Mode;

    private sealed class Run(DashboardDungeonRunEvidence source)
    {
        public int MapType = source.MapType;
        public int Mode = source.Mode;
        public bool Active = source.Active;
        public List<Guid> Guids = source.MapGuids.ToList();
        public HashSet<int> Pois = source.PoiObjectIds.ToHashSet();
        public int Tier = source.EntranceTier;
        public int Level = source.EntranceLevel;
        private DashboardDungeonRunEvidence? _frozen;
        public void Changed() => _frozen = null;
        public DashboardDungeonRunEvidence Freeze() => _frozen ??= new(MapType, Mode, Active, Array.AsReadOnly(Guids.ToArray()), Tier, Level)
        { PoiObjectIds = Array.AsReadOnly(Pois.ToArray()) };
    }

    private sealed class State
    {
        private readonly DashboardWorldCatalog _catalog;
        private readonly CultureInfo _culture;
        private readonly Func<string, string> _translate;
        private readonly Func<Guid> _staticGuid;
        private readonly List<Run> _runs = [];
        private readonly List<TrackingDashboardDungeonEvent> _exits = [];
        private Guid? _current, _last;
        private int? _selected;
        private bool _valid;
        public State(DashboardWorldCatalog catalog, CultureInfo culture, Func<string, string> translate,
            DashboardDungeonBaseline? baseline, Func<Guid> staticGuid)
        {
            _catalog = catalog; _culture = culture; _translate = translate; _staticGuid = staticGuid;
            _valid = baseline?.Runs is not null && baseline.Runs.Count <= MaximumRuns;
            if (!_valid) return;
            long items = 0;
            foreach (var run in baseline!.Runs)
            {
                if (run is null || run.MapType is < 0 or > 12 || run.Mode is < 0 or > 11 || run.MapGuids is null
                    || run.MapGuids.Count is < 1 or > MaximumRuns || run.PoiObjectIds is null
                    || run.PoiObjectIds.Count > MaximumRuns || run.EntranceTier is < -1 or > 8
                    || run.EntranceLevel is < -1 or > 4) { _valid = false; return; }
                items += run.MapGuids.Count + run.PoiObjectIds.Count;
                if (items > MaximumRuns) { _valid = false; return; }
                _runs.Add(new(run));
            }
            _current = baseline.CurrentGuid; _last = baseline.LastMapGuid;
            // This first slice requires reset controller context, including an empty
            // discovered-exit/selection set. Restored/orphan runs may be attested separately.
            if (_current is not null || _last is not null) _valid = false;
        }

        public void Command(DashboardDungeonCommand command)
        {
            switch (command.Kind)
            {
                case DashboardDungeonCommandKind.ApplyTrackingState:
                    if (!command.TrackingEnabled) Complete();
                    _current = null; _last = null; ClearExits(); break;
                case DashboardDungeonCommandKind.ClearRuns: _runs.Clear(); break;
                case DashboardDungeonCommandKind.RemoveRun:
                    if (command.RunIndex < 0 || command.RunIndex >= _runs.Count) { _valid = false; break; }
                    _runs.RemoveAt(command.RunIndex); break;
                default: _valid = false; break;
            }
        }

        public bool Apply(TrackingDashboardDungeonEvent value, Func<TrackingDashboardDungeonEvent, DashboardDungeonPolicy?> policy)
        {
            if (!_valid || value.Location is null) return false;
            switch (value.Kind)
            {
                case TrackingDashboardDungeonEventKind.ExitDiscovered:
                    if (value.ObjectId > 0 && value.Location?.Index is not null && !_exits.Any(x => x.ObjectId == value.ObjectId))
                        _exits.Add(value);
                    break;
                case TrackingDashboardDungeonEventKind.ExitSelected:
                    _selected = _exits.Any(x => x.ObjectId == value.ObjectId) ? value.ObjectId : null; break;
                case TrackingDashboardDungeonEventKind.Join:
                    var joinPolicy = policy(value); if (joinPolicy is null) return false;
                    if (joinPolicy.TrackingEnabled && joinPolicy.MainCharacterAllowed) return Join(value);
                    break;
                case TrackingDashboardDungeonEventKind.PointOfInterest:
                    var poiPolicy = policy(value); if (poiPolicy is null) return false;
                    var run = poiPolicy.TrackingEnabled ? Find(_current) : null;
                    if (run is null || value.UniqueName is null || value.IsLootChest && CurrentMode() == 9) break;
                    if (run.Pois.Add(value.ObjectId))
                    {
                        if (run.Mode == 0) run.Mode = DashboardWorldRules.DungeonMode(value.UniqueName);
                        run.Changed();
                    }
                    break;
                default: return false;
            }
            return true;
        }

        private bool Join(TrackingDashboardDungeonEvent value)
        {
            if (value.JoinParents is null) return false;
            var type = (int)_catalog.MapType(value.JoinMapIndex, _culture);
            var guid = type == 12 ? _staticGuid() : MapGuid(value.JoinMapIndex);
            _current = guid;
            if (guid is not null && type is 1 or 2 or 3 or 6 or 8 or 9 or 10 or 11 or 12)
            {
                var isolated = type is 2 or 3 or 8 or 9 or 11 or 12;
                var last = Find(_last);
                if (!isolated && last?.MapType == type && Find(guid) is null)
                {
                    if (last.Guids.Count >= MaximumRuns) return false;
                    last.Guids.Add(guid.Value); // AddTimer does not change Done to Active.
                    last.Changed();
                }
                else if (isolated || Find(_current) is null)
                {
                    if (_runs.Count >= MaximumRuns) return false;
                    Complete();
                    var rawSource = JoinClusterResolver.ResolveSourceClusterIndex(value.JoinParents.Primary, value.JoinParents.Secondary, type == 12);
                    var source = string.IsNullOrWhiteSpace(rawSource) ? value.Location.Index : rawSource;
                    var mode = type == 1 ? DashboardWorldRules.DungeonMode(source, source, value.Location.Index,
                        _catalog.Find(value.Location.Index)?.UniqueName,
                        _catalog.UniqueNameOrDefault(value.Location.Index, _culture, _translate) ?? value.Location.InstanceName ?? string.Empty)
                        : type switch { 2 => 4, 3 => 5, 6 => 6, 8 => 7, 9 => 8, 10 => 9, 11 => 10, 12 => 11, _ => 0 };
                    var run = new Run(new(type, mode, true, [guid.Value]));
                    if (type is 1 or 8 or 11 && !string.IsNullOrWhiteSpace(rawSource))
                    {
                        var exit = Entrance(rawSource, value.Position, type);
                        if (type == 1 && exit is not null)
                        {
                            var entranceMode = DashboardWorldRules.RandomDungeonExitMode(exit.UniqueName);
                            if (entranceMode != 0) run.Mode = entranceMode;
                            run.Tier = DashboardWorldRules.RandomDungeonExitTier(exit.UniqueName);
                            if (!exit.IsAlreadyEntered && exit.Level is >= 0 and <= 4) run.Level = exit.Level;
                        }
                    }
                    ClearExits(); _runs.Insert(0, run);
                }
                else if (Find(_current) is { Active: false } existing) { existing.Active = true; existing.Changed(); }
            }
            else if (Find(_last) is not null) { ClearExits(); Complete(); }
            _last = guid;
            return true;
        }

        private TrackingDashboardDungeonEvent? Entrance(string source, TrackingWorldPosition? position, int type)
        {
            bool Compatible(TrackingDashboardDungeonEvent exit)
            {
                var mists = exit.UniqueName?.StartsWith("MISTS_", StringComparison.Ordinal) == true;
                var dragon = DashboardWorldRules.IsDragonAreaExit(exit.UniqueName) || DashboardWorldRules.IsDragonAreaExit(exit.DungeonType);
                return type switch { 8 => mists, 11 => dragon, 1 => !mists && !dragon, _ => false };
            }
            var selected = _exits.FirstOrDefault(x => x.ObjectId == _selected && x.Location.Index == source && Compatible(x));
            if (selected is not null) return selected;
            if (position is null) return null;
            float closest = 25; TrackingDashboardDungeonEvent? result = null;
            foreach (var exit in _exits)
            {
                if (exit.Location.Index != source || exit.Position is not { } target || !Compatible(exit)) continue;
                var dx = position.X - target.X; var dy = position.Y - target.Y; var distance = dx * dx + dy * dy;
                if (distance > closest) continue;
                closest = distance; result = exit;
            }
            return result;
        }

        private Guid? MapGuid(string? index)
        {
            if (index is null) return null;
            var parts = index.Split('@', StringSplitOptions.RemoveEmptyEntries);
            var special = Array.FindIndex(parts, x => x is "ISLAND" or "HIDEOUT");
            var slot = index.Contains("ISLAND") && special >= 0 ? special + 1
                : index.Contains("HIDEOUT") && special >= 0 ? special + 2 : 1;
            if (special < 0 && (parts.Length < 2 || !index.Contains('@')
                || (int)_catalog.MapType(parts[0], _culture) is not (1 or 2 or 3 or 6 or 8 or 9 or 10 or 11))) return null;
            return parts.Length > slot && Guid.TryParse(parts[slot], out var guid) ? guid : null;
        }
        private Run? Find(Guid? guid) => guid is null ? null : _runs.FirstOrDefault(x => x.Guids.Contains(guid.Value));
        private int CurrentMode() => _runs.FirstOrDefault(x => _current is not null && x.Guids.Contains(_current.Value) && x.Active)?.Mode ?? 0;
        private void Complete() { foreach (var run in _runs.Where(x => x.Active)) { run.Active = false; run.Changed(); } }
        private void ClearExits() { _exits.Clear(); _selected = null; }
        public DashboardDungeonEvidence? Freeze() => !_valid ? null : new(CurrentMode(), _current,
            _runs.FirstOrDefault(x => _current is not null && x.Guids.Contains(_current.Value) && x.Active)?.Freeze());
    }
}
