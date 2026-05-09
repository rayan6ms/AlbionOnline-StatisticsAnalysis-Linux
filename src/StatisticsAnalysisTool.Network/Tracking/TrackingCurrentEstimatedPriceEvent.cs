#nullable enable annotations
using System.Collections.ObjectModel;

namespace StatisticsAnalysisTool.Network.Tracking;

public enum CurrentPriceDiscoveryOutcome { Discovered, MissingObjectIdentity, ConstructorFailed }
public enum CurrentPricePhaseOutcome { Unknown, NotRequired, Succeeded, Failed }
public enum CurrentPriceHandlerEligibility { Reached, Blocked, Unresolved, Invalid }

/// <summary>Separate from receipt/discovery time. Supplied only by an owner that witnessed the preceding handler phases and Add clock.</summary>
public sealed record CurrentPriceHandlerEvidence(
    CurrentPricePhaseOutcome CharacterPolicy,
    bool? MainCharacterAllowed,
    CurrentPricePhaseOutcome Vault,
    CurrentPricePhaseOutcome Equipment,
    DateTimeOffset? PriceAddUtc);

public sealed record CurrentPriceDiscoveredItem(long ObjectId, int ItemIndex, int Quantity,
    long MarketValueInternal, TrackingItemQuality Quality, long DurabilityInternal,
    IReadOnlyDictionary<int, int>? Spells);

public sealed record CurrentPriceDiscoveryInput(EventCodes Family, CurrentPriceDiscoveryOutcome Outcome,
    CurrentPriceDiscoveredItem? Item, bool ShiftedEquipment, long BlackMarketValueInternal);

public sealed record TrackingCurrentEstimatedPriceEvent(long Sequence, long CaptureSequence,
    DateTimeOffset ObservedAt, DateTimeOffset? ReceivedAt, AlbionServerLocation Server,
    CurrentPriceDiscoveryInput Input, CurrentPriceHandlerEvidence? HandlerEvidence)
{
    public int? ContractVersion { get; init; }
}

/// <summary>v10 discovery constructors and prerequisite rules. Never uses the broader legacy packet converter.</summary>
public static class CurrentEstimatedPriceIngress
{
    public const int ContractVersion = 10;
    public const int MaximumRetainedEvents = 16_384;

    public static bool IsFamily(EventCodes family) => family is EventCodes.NewSimpleItem or EventCodes.NewEquipmentItem
        or EventCodes.NewFurnitureItem or EventCodes.NewJournalItem or EventCodes.NewKillTrophyItem
        or EventCodes.NewLaborerItem or EventCodes.NewSiegeBannerItem;

    public static CurrentPriceDiscoveryInput? Parse(EventPacket packet)
    {
        var family = (EventCodes)packet.EventCode;
        if (!IsFamily(family)) return null;
        var shifted = false;
        long blackMarket = 0;
        try
        {
            var parameters = packet.Parameters;
            shifted = family == EventCodes.NewEquipmentItem && parameters.TryGetValue(6, out var six) && six is string;
            var objectId = ToLong(Get(parameters, 0));
            // Siege Banner returns before reading any remaining slots when object identity is absent.
            if (family == EventCodes.NewSiegeBannerItem && objectId is null)
                return new(family, CurrentPriceDiscoveryOutcome.MissingObjectIdentity, null, false, 0);
            var index = ToInt(Get(parameters, 1));
            var quantity = ToInt(Get(parameters, 2));
            var value = ToLong(Get(parameters, 4)) ?? 0;
            var quality = TrackingItemQuality.Unknown;
            long durability = 0;
            IReadOnlyDictionary<int, int>? spells = null;
            if (family == EventCodes.NewEquipmentItem)
            {
                blackMarket = ToLong(Get(parameters, 5)) ?? 0;
                var qualityKey = (byte)(shifted ? 7 : 6);
                var level = parameters.TryGetValue(qualityKey, out var raw) ? ToShort(raw) : (short)1;
                quality = level is >= 1 and <= 5 ? (TrackingItemQuality)(level - 1) : TrackingItemQuality.Unknown;
                durability = ToLong(Get(parameters, (byte)(shifted ? 8 : 7))) ?? 0;
                var spellValues = new Dictionary<int, int>();
                if (parameters.TryGetValue((byte)(shifted ? 9 : 8), out var rawSpells))
                {
                    // Native GetType runs before Item creation, even when object identity is missing.
                    var type = rawSpells.GetType();
                    if (type.IsArray && type.Name == typeof(byte[]).Name)
                    { var array = (byte[])rawSpells; for (var i = 0; i < array.Length; i++) spellValues.Add(i, ToInt(array[i])); }
                    else if (type.IsArray && type.Name == typeof(short[]).Name)
                    { var array = (short[])rawSpells; for (var i = 0; i < array.Length; i++) spellValues.Add(i, ToInt(array[i])); }
                    else if (type.IsArray && type.Name == typeof(int[]).Name)
                    { var array = (int[])rawSpells; for (var i = 0; i < array.Length; i++) spellValues.Add(i, ToInt(array[i])); }
                }
                spells = new ReadOnlyDictionary<int, int>(spellValues);
            }
            else if (family != EventCodes.NewSiegeBannerItem) durability = ToLong(Get(parameters, 7)) ?? 0;
            return objectId is null
                ? new(family, CurrentPriceDiscoveryOutcome.MissingObjectIdentity, null, shifted, blackMarket)
                : new(family, CurrentPriceDiscoveryOutcome.Discovered,
                    new(objectId.Value, index, quantity, value, quality, durability, spells), shifted, blackMarket);
        }
        catch (Exception)
        {
            return new(family, CurrentPriceDiscoveryOutcome.ConstructorFailed, null, shifted, blackMarket);
        }
    }

    public static CurrentPriceHandlerEligibility Eligibility(EventCodes family, CurrentPriceHandlerEvidence? proof)
    {
        if (!IsFamily(family)) return CurrentPriceHandlerEligibility.Invalid;
        if (proof is null) return family == EventCodes.NewSiegeBannerItem
            ? CurrentPriceHandlerEligibility.Reached : CurrentPriceHandlerEligibility.Unresolved;
        if (!Enum.IsDefined(proof.CharacterPolicy) || !Enum.IsDefined(proof.Vault) || !Enum.IsDefined(proof.Equipment))
            return CurrentPriceHandlerEligibility.Invalid;
        if (family == EventCodes.NewSiegeBannerItem)
            return proof.CharacterPolicy == CurrentPricePhaseOutcome.NotRequired && proof.MainCharacterAllowed is null
                && proof.Vault == CurrentPricePhaseOutcome.NotRequired && proof.Equipment == CurrentPricePhaseOutcome.NotRequired
                ? CurrentPriceHandlerEligibility.Reached : CurrentPriceHandlerEligibility.Invalid;
        if (proof.CharacterPolicy == CurrentPricePhaseOutcome.Unknown) return CurrentPriceHandlerEligibility.Unresolved;
        if (proof.CharacterPolicy == CurrentPricePhaseOutcome.Failed)
            return proof.MainCharacterAllowed is null && proof.Vault == CurrentPricePhaseOutcome.NotRequired
                && proof.Equipment == CurrentPricePhaseOutcome.NotRequired
                ? CurrentPriceHandlerEligibility.Blocked : CurrentPriceHandlerEligibility.Invalid;
        if (proof.CharacterPolicy != CurrentPricePhaseOutcome.Succeeded || proof.MainCharacterAllowed is null)
            return CurrentPriceHandlerEligibility.Invalid;
        if (proof.MainCharacterAllowed == true)
        {
            if (proof.Vault == CurrentPricePhaseOutcome.Unknown) return CurrentPriceHandlerEligibility.Unresolved;
            if (proof.Vault == CurrentPricePhaseOutcome.Failed)
                return proof.Equipment == CurrentPricePhaseOutcome.NotRequired
                    ? CurrentPriceHandlerEligibility.Blocked : CurrentPriceHandlerEligibility.Invalid;
            if (proof.Vault != CurrentPricePhaseOutcome.Succeeded) return CurrentPriceHandlerEligibility.Invalid;
        }
        else if (proof.Vault != CurrentPricePhaseOutcome.NotRequired) return CurrentPriceHandlerEligibility.Invalid;
        if (family != EventCodes.NewEquipmentItem)
            return proof.Equipment == CurrentPricePhaseOutcome.NotRequired
                ? CurrentPriceHandlerEligibility.Reached : CurrentPriceHandlerEligibility.Invalid;
        return proof.Equipment switch
        {
            CurrentPricePhaseOutcome.Succeeded => CurrentPriceHandlerEligibility.Reached,
            CurrentPricePhaseOutcome.Failed => CurrentPriceHandlerEligibility.Blocked,
            CurrentPricePhaseOutcome.Unknown => CurrentPriceHandlerEligibility.Unresolved,
            _ => CurrentPriceHandlerEligibility.Invalid
        };
    }

    private static object? Get(Dictionary<byte, object> parameters, byte key) => parameters.TryGetValue(key, out var value) ? value : null;
    private static long? ToLong(object? value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x => x, long x => x, _ => null };
    private static int ToInt(object? value) => value switch
    { byte x => x, short x => x, ushort x => x, int x => x, uint x when x <= int.MaxValue => (int)x,
        long x when x is >= int.MinValue and <= int.MaxValue => (int)x, _ => 0 };
    private static short ToShort(object? value) => value switch
    { byte x => x, short x => x, ushort x when x <= short.MaxValue => (short)x,
        int x when x is >= short.MinValue and <= short.MaxValue => (short)x,
        long x when x is >= short.MinValue and <= short.MaxValue => (short)x, _ => 0 };
}

internal sealed class TrackingCurrentEstimatedPriceAccumulator(int maximumRetainedEvents)
{
    private readonly Queue<TrackingCurrentEstimatedPriceEvent> _events = new();
    public long LatestSequence { get; private set; }
    public void Add(EventPacket packet, long captureSequence, DateTimeOffset observedAt, DateTimeOffset? receivedAt,
        AlbionServerLocation server, CurrentPriceHandlerEvidence? evidence)
    {
        if (CurrentEstimatedPriceIngress.Parse(packet) is not { } input) return;
        _events.Enqueue(new(++LatestSequence, captureSequence, observedAt, receivedAt, server, input, evidence)
            { ContractVersion = CurrentEstimatedPriceIngress.ContractVersion });
        while (_events.Count > maximumRetainedEvents) _events.Dequeue();
    }
    public IReadOnlyList<TrackingCurrentEstimatedPriceEvent> Snapshot() => _events.ToArray();
}
