using System.Collections;
using System.Collections.Concurrent;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Common
{
    internal static class CombatPacketConversions
    {
        public static long? ObjectToLong(this object value)
        {
            return value switch
            {
                byte byteValue => byteValue,
                short shortValue => shortValue,
                ushort ushortValue => ushortValue,
                int intValue => intValue,
                uint uintValue => uintValue,
                long longValue => longValue,
                _ => null
            };
        }
        public static double ObjectToDouble(this object value) => value switch
        { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, float x => x, double x => x, _ => 0 };
        public static Guid? ObjectToGuid(this object value)
        { try { return value is IEnumerable x ? new Guid(x.OfType<byte>().ToArray()) : null; } catch { return null; } }
        public static Dictionary<int, T> ToDictionary<T>(this T[] values)
            => values.Select((value, index) => (value, index)).ToDictionary(x => x.index, x => x.value);
    }
    internal static class Utilities
    {
        // Neutral receipt clock for deterministic source replay, including WPF's Seconds quirk.
        public static DateTime Clock { get; set; }
        public static bool IsBlockingTimeExpired(DateTime dateTime, int waitingSeconds)
            => Clock.Subtract(dateTime).Seconds >= waitingSeconds;
    }
}
namespace StatisticsAnalysisTool.Models.NetworkModel
{
    public sealed class LocalUserData
    {
        public long? UserObjectId { get; set; }
        public Guid? Guid { get; set; }
        public string Username { get; set; }
    }
    public sealed partial class CharacterEquipment
    {
        public int MainHand { get; set; }
        public int OffHand { get; set; }
        public int Head { get; set; }
        public int Chest { get; set; }
        public int Shoes { get; set; }
        public int Bag { get; set; }
        public int Cape { get; set; }
        public int Mount { get; set; }
        public int Potion { get; set; }
        public int BuffFood { get; set; }
        public List<SlotSpell> ActiveSpells { get; set; } = [];
    }
    public sealed partial class PlayerGameObject
    {
        public long LastUpdate { get; private set; }
        public void SeedLastUpdate(long ticks) => LastUpdate = ticks;
        public long? ObjectId { get; set; }
        public string Name { get; set; }
        public string Guild { get; set; }
        public string Alliance { get; set; }
        public GameObjectType ObjectType { get; set; }
        public GameObjectSubType ObjectSubType { get; set; }
        public DateTime? CombatStart { get; set; }
        public TimeSpan CombatTime { get; set; }
        public long Damage { get; set; }
        public long Heal { get; set; }
        public long TakenDamage { get; set; }
        public long Overhealed { get; set; }
        public int LastContributionWeaponItemIndex { get; set; }
        public bool IsInParty { get; set; }
        public object Spells { get; set; }
        public void CopyDamageMeterContentStatsFrom(PlayerGameObject other) { }
    }
}
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport
{
    // Alias only the clock/type host in the frozen source file; source bodies are untouched.
    public sealed class CombatReferenceDateTime(long ticks)
    {
        public static DateTime UtcNow => Common.Utilities.Clock;
        public DateTime AddMinutes(double value) => new DateTime(ticks).AddMinutes(value);
    }
    public sealed partial class DashboardCombatEntityReference
    {
        private readonly ConcurrentDictionary<Guid, PlayerGameObject> _knownEntities = new();
        private readonly ConcurrentDictionary<long, Guid> _entityGuidsByObjectId = new();
        private readonly ConcurrentDictionary<Guid, CharacterEquipment> _lastKnownCharacterEquipment = new();
        private readonly ConcurrentDictionary<long, CharacterEquipmentData> _tempCharacterEquipmentData = new();
        private readonly TrackingHost _trackingController = new();
        public LocalUserData LocalUserData { get; } = new();
        private sealed class TrackingHost { public PartyHost PartyController { get; } = new(); }
        private sealed class PartyHost { public Task UpdatePartyAsync() => Task.CompletedTask; }
        private Task SetPartyMemberUiAsync() => Task.CompletedTask;
        public IReadOnlyList<ApplicationCore.Dashboard.DashboardCombatPruneParticipant> PruneRoster()
            => _knownEntities.Values.Select(x => new ApplicationCore.Dashboard.DashboardCombatPruneParticipant(x.UserGuid, x.ObjectId, x.Name,
                x.ObjectSubType == GameObjectSubType.LocalPlayer, x.IsInParty)).ToArray();
        public sealed class CharacterEquipmentData { public CharacterEquipment CharacterEquipment; public DateTime TimeStamp; }
        public static CharacterEquipment FromSlots(IReadOnlyList<int> x) => new()
        { MainHand = x[0], OffHand = x[1], Head = x[2], Chest = x[3], Shoes = x[4], Bag = x[5],
            Cape = x[6], Mount = x[7], Potion = x[8], BuffFood = x[9] };
        public void Apply(TrackingDashboardCombatEntityEvent value,
            ApplicationCore.Dashboard.DashboardCombatPruningEvidence pruning = null)
        {
            Common.Utilities.Clock = value.ReceivedAtUtc!.Value.UtcDateTime;
            if (value.Kind == TrackingDashboardCombatEntityEventKind.Join)
            {
                LocalUserData.UserObjectId = value.ObjectId; LocalUserData.Guid = value.CharacterGuid; LocalUserData.Username = value.Name;
                if (value.InteractGuid.HasValue && value.ObjectId.HasValue)
                {
                    AddEntity(new() { UserGuid = value.CharacterGuid ?? Guid.Empty, ObjectId = value.ObjectId, Name = value.Name,
                        InteractGuid = value.InteractGuid, ObjectType = GameObjectType.Player, ObjectSubType = GameObjectSubType.LocalPlayer });
                    AddToPartyAsync(value.CharacterGuid ?? Guid.Empty).GetAwaiter().GetResult();
                }
            }
            else if (value.Kind == TrackingDashboardCombatEntityEventKind.NewCharacter && value.CharacterGuid.HasValue && value.ObjectId.HasValue)
                AddEntity(new() { UserGuid = value.CharacterGuid.Value, ObjectId = value.ObjectId, Name = value.Name,
                    ObjectType = GameObjectType.Player, ObjectSubType = GameObjectSubType.Player, CharacterEquipment = FromSlots(value.EquipmentSlots) });
            else if (value.Kind == TrackingDashboardCombatEntityEventKind.EquipmentChanged && value.ObjectId.HasValue)
            {
                var alreadyStaged = _tempCharacterEquipmentData.ContainsKey(value.ObjectId.Value);
                SetCharacterEquipmentAsync(value.ObjectId.Value, FromSlots(value.EquipmentSlots)).GetAwaiter().GetResult();
                // Source uses DateTime.UtcNow; stamp first provisional insertion with the neutral receipt clock.
                if (!alreadyStaged && _tempCharacterEquipmentData.TryGetValue(value.ObjectId.Value, out var temp))
                    temp.TimeStamp = Common.Utilities.Clock;
            }
            else if (value.Kind == TrackingDashboardCombatEntityEventKind.UnsupportedMutation)
            {
                if (value.SourceEventCode == (int)Network.EventCodes.PartyJoined)
                    SetPartyAsync(value.PartyMembers.ToDictionary(x => x.CharacterGuid, x => x.Name)).GetAwaiter().GetResult();
                else if (value.SourceEventCode == (int)Network.EventCodes.PartyPlayerJoined)
                {
                    AddEntity(new() { UserGuid = value.CharacterGuid!.Value, Name = value.Name,
                        ObjectType = GameObjectType.Player, ObjectSubType = GameObjectSubType.Mob });
                    AddToPartyAsync(value.CharacterGuid.Value).GetAwaiter().GetResult();
                }
                else if (value.SourceEventCode == (int)Network.EventCodes.PartyPlayerLeft)
                    RemoveFromPartyAsync(value.CharacterGuid).GetAwaiter().GetResult();
                else if (value.SourceEventCode == (int)Network.EventCodes.PartyDisbanded)
                { ResetPartyMemberAsync().GetAwaiter().GetResult(); AddLocalEntityToPartyAsync().GetAwaiter().GetResult(); }
                else if (value.SourceOperationCode == (int)Network.OperationCodes.ChangeCluster)
                {
                    foreach (var fact in pruning.Entities)
                    {
                        var entity = GetEntity(fact.CharacterGuid).Value;
                        entity.SeedLastUpdate(fact.LastUpdateTicks); entity.Damage = fact.Damage;
                    }
                    var clocks = pruning.Entities.Where(x => x.PredicateUtcTicks.HasValue).Select(x => x.PredicateUtcTicks.Value).Distinct().ToArray();
                    if (clocks.Length > 1) throw new InvalidOperationException("The neutral WPF clock fixture requires one predicate instant.");
                    if (clocks.Length == 1) Common.Utilities.Clock = new DateTime(clocks[0]);
                    RemoveEntitiesByLastUpdate(2);
                }
            }
        }
    }
}
