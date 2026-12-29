using System.Collections;

namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingStorageVaultEventKind
{
    BankVaultInfo,
    GuildVaultInfo,
    ItemDiscovered,
    AttachItemContainer,
    ZoneReset
}

public sealed record TrackingStorageVaultEvent(
    long Sequence,
    long CaptureSequence,
    DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAtUtc,
    TrackingStorageVaultEventKind Kind)
{
    public long? ObjectId { get; init; }
    public string LocationGuidString { get; init; } = string.Empty;
    public IReadOnlyList<Guid> VaultGuidList { get; init; } = [];
    public IReadOnlyList<string> VaultNames { get; init; } = [];
    public IReadOnlyList<string> IconTags { get; init; } = [];
    public IReadOnlyList<int> VaultColors { get; init; } = [];
    public Guid ContainerGuid { get; init; }
    public IReadOnlyList<long> SlotItemIds { get; init; } = [];
    public int ItemIndex { get; init; }
    public int Quantity { get; init; }
    public long CurrentDurabilityInternal { get; init; }
    public AlbionServerLocation Server { get; init; }
    public TrackingZoneIdentity Zone { get; init; }
}

internal sealed class TrackingStorageVaultEventAccumulator
{
    public const int DefaultMaximumRetainedEvents = 8_192;
    private const int GuidByteLength = 16;

    private readonly Queue<TrackingStorageVaultEvent> _events = new();
    private readonly int _maximumRetainedEvents;
    private long _latestSequence;

    public TrackingStorageVaultEventAccumulator(
        int maximumRetainedEvents = DefaultMaximumRetainedEvents)
    {
        if (maximumRetainedEvents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRetainedEvents));
        }

        _maximumRetainedEvents = maximumRetainedEvents;
    }

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;

    public IReadOnlyList<TrackingStorageVaultEvent> Snapshot() => _events.ToArray();

    public void Add(
        EventPacket packet,
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingZoneIdentity zone)
    {
        if (packet?.Parameters is null)
        {
            return;
        }

        var code = (EventCodes)packet.EventCode;
        var p = packet.Parameters;

        switch (code)
        {
            case EventCodes.BankVaultInfo:
                Enqueue(new TrackingStorageVaultEvent(
                    ++_latestSequence,
                    captureSequence,
                    observedAt,
                    receivedAtUtc,
                    TrackingStorageVaultEventKind.BankVaultInfo)
                {
                    ObjectId = p.TryGetValue(0, out var bankObj) ? TrackingPacketValueConverter.ToLong(bankObj) : null,
                    LocationGuidString = p.TryGetValue(1, out var bankLoc) ? bankLoc?.ToString() ?? string.Empty : string.Empty,
                    VaultGuidList = p.TryGetValue(2, out var bankGuids) ? ToGuids(bankGuids) : [],
                    VaultNames = p.TryGetValue(3, out var bankNames) ? ToStrings(bankNames) : [],
                    IconTags = p.TryGetValue(4, out var bankIcons) ? ToStrings(bankIcons) : [],
                    VaultColors = p.TryGetValue(5, out var bankColors) ? ToInts(bankColors) : [],
                    Server = server,
                    Zone = zone
                });
                break;

            case EventCodes.GuildVaultInfo:
                Enqueue(new TrackingStorageVaultEvent(
                    ++_latestSequence,
                    captureSequence,
                    observedAt,
                    receivedAtUtc,
                    TrackingStorageVaultEventKind.GuildVaultInfo)
                {
                    ObjectId = p.TryGetValue(0, out var guildObj) ? TrackingPacketValueConverter.ToLong(guildObj) : null,
                    LocationGuidString = p.TryGetValue(1, out var guildLoc) ? guildLoc?.ToString() ?? string.Empty : string.Empty,
                    VaultGuidList = p.TryGetValue(2, out var guildGuids) ? ToGuids(guildGuids) : [],
                    VaultNames = p.TryGetValue(3, out var guildNames) ? ToStrings(guildNames) : [],
                    IconTags = p.TryGetValue(4, out var guildIcons) ? ToStrings(guildIcons) : [],
                    Server = server,
                    Zone = zone
                });
                break;

            case EventCodes.AttachItemContainer:
                var containerGuid = p.TryGetValue(1, out var rawGuid)
                    ? TrackingPacketValueConverter.ToGuid(rawGuid) ?? Guid.Empty
                    : Guid.Empty;
                if (containerGuid == Guid.Empty)
                {
                    return;
                }

                Enqueue(new TrackingStorageVaultEvent(
                    ++_latestSequence,
                    captureSequence,
                    observedAt,
                    receivedAtUtc,
                    TrackingStorageVaultEventKind.AttachItemContainer)
                {
                    ObjectId = p.TryGetValue(0, out var attachObj) ? TrackingPacketValueConverter.ToLong(attachObj) : null,
                    ContainerGuid = containerGuid,
                    SlotItemIds = p.TryGetValue(3, out var slots) ? ToLongs(slots) : [],
                    Server = server,
                    Zone = zone
                });
                break;

            case EventCodes.NewSimpleItem:
            case EventCodes.NewEquipmentItem:
            case EventCodes.NewFurnitureItem:
            case EventCodes.NewJournalItem:
            case EventCodes.NewKillTrophyItem:
            case EventCodes.NewLaborerItem:
            case EventCodes.NewSiegeBannerItem:
                var objectId = p.TryGetValue(0, out var itemObj) ? TrackingPacketValueConverter.ToLong(itemObj) : 0L;
                var itemIndex = p.TryGetValue(1, out var idx) ? (int)TrackingPacketValueConverter.ToLong(idx) : 0;
                if (objectId <= 0 || itemIndex <= 0)
                {
                    return;
                }

                var quantity = p.TryGetValue(2, out var qty) ? (int)TrackingPacketValueConverter.ToLong(qty) : 1;
                var usesShiftedItemParameters =
                    code == EventCodes.NewEquipmentItem
                    && p.TryGetValue(6, out var parameterSix)
                    && parameterSix is string;
                var durabilityKey = usesShiftedItemParameters ? (byte) 8 : (byte) 7;
                var durability = code == EventCodes.NewEquipmentItem && p.TryGetValue(durabilityKey, out var dur)
                    ? TrackingPacketValueConverter.ToLong(dur)
                    : 0L;

                Enqueue(new TrackingStorageVaultEvent(
                    ++_latestSequence,
                    captureSequence,
                    observedAt,
                    receivedAtUtc,
                    TrackingStorageVaultEventKind.ItemDiscovered)
                {
                    ObjectId = objectId,
                    ItemIndex = itemIndex,
                    Quantity = quantity,
                    CurrentDurabilityInternal = durability,
                    Server = server,
                    Zone = zone
                });
                break;
        }
    }

    public void OnZoneReset(
        long captureSequence,
        DateTimeOffset observedAt,
        DateTimeOffset receivedAtUtc,
        AlbionServerLocation server,
        TrackingZoneIdentity zone)
    {
        Enqueue(new TrackingStorageVaultEvent(
            ++_latestSequence,
            captureSequence,
            observedAt,
            receivedAtUtc,
            TrackingStorageVaultEventKind.ZoneReset)
        {
            Server = server,
            Zone = zone
        });
    }

    private void Enqueue(TrackingStorageVaultEvent item)
    {
        _events.Enqueue(item);
        while (_events.Count > _maximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static IReadOnlyList<Guid> ToGuids(object value)
    {
        if (value is byte[] bytes)
        {
            var count = bytes.Length / GuidByteLength;
            var guids = new List<Guid>(count);
            for (var i = 0; i < count; i++)
            {
                guids.Add(new Guid(bytes.AsSpan(i * GuidByteLength, GuidByteLength)));
            }

            return guids;
        }

        if (value is IEnumerable enumerable && value is not string)
        {
            var guids = new List<Guid>();
            foreach (var item in enumerable)
            {
                var guid = TrackingPacketValueConverter.ToGuid(item);
                if (guid.HasValue)
                {
                    guids.Add(guid.Value);
                }
            }

            return guids;
        }

        return [];
    }

    private static IReadOnlyList<string> ToStrings(object value)
    {
        if (value is string[] strings)
        {
            return [.. strings];
        }

        if (value is string single)
        {
            return [single];
        }

        if (value is IEnumerable enumerable)
        {
            var list = new List<string>();
            foreach (var item in enumerable)
            {
                list.Add(item?.ToString() ?? string.Empty);
            }

            return list;
        }

        return [];
    }

    private static IReadOnlyList<int> ToInts(object value)
    {
        if (value is int[] ints)
        {
            return [.. ints];
        }

        return ToLongs(value).Select(static v => (int)v).ToArray();
    }

    private static IReadOnlyList<long> ToLongs(object value)
    {
        if (value is null || value is string || value is not IEnumerable enumerable)
        {
            return [];
        }

        var result = new List<long>();
        foreach (var item in enumerable)
        {
            result.Add(TrackingPacketValueConverter.ToLong(item));
        }

        return result;
    }
}
