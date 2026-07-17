using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models.NetworkModel;

namespace StatisticsAnalysisTool.Common
{
    internal static class DungeonPacketConversions
    {
        public static int ObjectToInt(this object value)
        {
            return value switch
            {
                byte byteValue => byteValue,
                short shortValue => shortValue,
                ushort ushortValue => ushortValue,
                int intValue => intValue,
                uint uintValue when uintValue <= int.MaxValue => (int) uintValue,
                long longValue when longValue is >= int.MinValue and <= int.MaxValue => (int) longValue,
                _ => 0
            };
        }
        public static bool ObjectToBool(this object value) => value as bool? ?? false;
    }
}
namespace StatisticsAnalysisTool.EventValidations
{
    internal static class EventValidator
    { public static void IsEventValid(Network.EventCodes code, Dictionary<byte, object> parameters) { } }
}
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport
{
    public sealed partial class DashboardDungeonReference
    {
        private const float MaxDungeonExitAssociationDistanceSquared = 25f;
        private Guid? _currentGuid, _lastMapGuid;
        private readonly List<RandomDungeonExitInfo> _discoveredRandomDungeonExits = [];
        private int? _selectedRandomDungeonExitObjectId;
        private readonly WindowHost mainWindowViewModel = new();
        private readonly TrackingHost trackingController = new();
        public bool IsTrackingActive { get; set; } = true;
        public bool MainCharacterAllowed { get => trackingController.Allowed; set => trackingController.Allowed = value; }
        public string[] Names { get; set; } = [];
        public int? CurrentEntranceLevel => mainWindowViewModel.DungeonBindings.Dungeons.FirstOrDefault(x => _currentGuid is not null
            && x.GuidList.Contains(_currentGuid.Value) && x.Status == DungeonStatus.Active) is RandomDungeonFragment run ? run.Level : null;
        public int? CurrentEntranceTier => mainWindowViewModel.DungeonBindings.Dungeons.FirstOrDefault(x => _currentGuid is not null
            && x.GuidList.Contains(_currentGuid.Value) && x.Status == DungeonStatus.Active) is RandomDungeonFragment run ? (int)run.Tier : null;
        public override string ToString() => string.Join(";", mainWindowViewModel.DungeonBindings.Dungeons.Select(x => $"{x.MapType}:{x.Mode}:{x.Status}:{x.GuidList.Count}"));
        public void Seed(MapType type, DungeonMode mode, IEnumerable<Guid> guids, bool active)
        {
            var run = new DungeonBaseFragment { MapType = type, Mode = mode, Status = active ? DungeonStatus.Active : DungeonStatus.Done };
            run.GuidList.AddRange(guids); mainWindowViewModel.DungeonBindings.Dungeons.Add(run);
        }
        public void ApplyTracking(bool enabled)
        {
            IsTrackingActive = enabled;
            if (!enabled) CompleteActiveDungeonsAsync().GetAwaiter().GetResult();
            _currentGuid = null; _lastMapGuid = null; ClearRandomDungeonExits();
        }
        public void ClearRuns() => mainWindowViewModel.DungeonBindings.Dungeons.Clear();
        public void Poi(int id, string name, bool chest = false)
        {
            if (name is null || chest && GetCurrentDungeonMode() == DungeonMode.AbyssalDepths) return;
            var run = GetDungeon(_currentGuid);
            if (run is not null && run.Pois.Add(id) && run.Mode == DungeonMode.Unknown) run.Mode = DungeonData.GetDungeonMode(name);
        }
        private Task CompleteActiveDungeonsAsync()
        {
            foreach (var run in mainWindowViewModel.DungeonBindings.Dungeons) run.Status = DungeonStatus.Done;
            return Task.CompletedTask;
        }
        private Task AddNewDungeonAsync(MapType type, Guid? guid, string source, WorldPosition? position)
        {
            CompleteActiveDungeonsAsync().GetAwaiter().GetResult();
            if (!IsTrackingActive) return Task.CompletedTask;
            DungeonBaseFragment run = type switch
            { MapType.RandomDungeon => new RandomDungeonFragment(), MapType.Mists => new MistsFragment(), MapType.DragonArea => new DragonAreaFragment(), _ => new() };
            run.MapType = type; run.Status = DungeonStatus.Active;
            run.Mode = type == MapType.RandomDungeon ? DungeonData.GetDungeonMode(Names) : type switch
            { MapType.HellGate => DungeonMode.HellGate, MapType.CorruptedDungeon => DungeonMode.Corrupted,
                MapType.Expedition => DungeonMode.Expedition, MapType.Mists => DungeonMode.Mists,
                MapType.MistsDungeon => DungeonMode.MistsDungeon, MapType.AbyssalDepths => DungeonMode.AbyssalDepths,
                MapType.DragonArea => DungeonMode.DragonArea, MapType.StaticDungeon => DungeonMode.StaticDungeon, _ => DungeonMode.Unknown };
            run.GuidList.Add(guid.Value);
            if (!string.IsNullOrWhiteSpace(source))
            {
                var exit = FindDiscoveredRandomDungeonExit(source, position, run);
                if (run is RandomDungeonFragment random && exit is not null) UpdateRandomDungeonFromEntrance(random, exit);
            }
            ClearRandomDungeonExits(); mainWindowViewModel.DungeonBindings.Dungeons.Insert(0, run);
            return Task.CompletedTask;
        }
        // All timer calls in the source body remain; the neutral host does not change status.
        private class DungeonBaseFragment
        {
            public MapType MapType;
            public DungeonMode Mode;
            public DungeonStatus Status;
            public List<Guid> GuidList = [];
            public HashSet<int> Pois = [];
            public void AddTimer(DateTime time) { }
        }
        private sealed partial class RandomDungeonFragment : DungeonBaseFragment
        {
            public bool IsLevelLockedFromEntrance, IsTierLockedFromEntrance;
            public int Level = -1;
            public Tier Tier = Tier.Unknown;
            public Faction Faction = Faction.Unknown;
            public double MobHitPointsFactor, ZoneLootFactor;
        }
        private sealed class MistsFragment : DungeonBaseFragment;
        private sealed class DragonAreaFragment : DungeonBaseFragment;
        private sealed class WindowHost { public DungeonBindings DungeonBindings = new(); }
        private sealed class DungeonBindings { public List<DungeonBaseFragment> Dungeons = []; }
        private sealed class TrackingHost { public bool Allowed = true; public bool IsTrackingAllowedByMainCharacter() => Allowed; }
    }
}
