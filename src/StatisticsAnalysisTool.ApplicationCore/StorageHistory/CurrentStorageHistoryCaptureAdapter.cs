using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.StorageHistory;

public sealed record CurrentStorageZoneMetadata(
    string UniqueClusterName,
    string MainLocationIndex,
    CurrentDungeonMapType MapType);

public sealed record CurrentStorageHistoryCaptureReplayResult(
    int ProcessedEventCount,
    bool HasSequenceGap,
    long? LastProcessedSequence);

public sealed class CurrentStorageHistoryCaptureAdapter
{
    private readonly CurrentStorageHistoryService _service;
    private readonly Func<TrackingZoneIdentity?, CurrentStorageZoneMetadata?> _resolveZone;
    private readonly Func<int, CurrentVaultItemMetadata?>? _resolveItemMetadata;
    private readonly Func<string, string>? _resolveMainLocation;
    private readonly Func<bool> _isTrackingAllowed;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastProcessedSequence;
    private bool _hasSequenceGap;

    public CurrentStorageHistoryCaptureAdapter(
        CurrentStorageHistoryService service,
        Func<TrackingZoneIdentity?, CurrentStorageZoneMetadata?> resolveZone,
        Func<int, CurrentVaultItemMetadata?>? resolveItemMetadata = null,
        Func<string, string>? resolveMainLocation = null,
        Func<bool>? isTrackingAllowed = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _resolveZone = resolveZone ?? throw new ArgumentNullException(nameof(resolveZone));
        _resolveItemMetadata = resolveItemMetadata;
        _resolveMainLocation = resolveMainLocation;
        _isTrackingAllowed = isTrackingAllowed ?? (() => true);
    }

    public long LastProcessedSequence => _lastProcessedSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void Reset()
    {
        _lastCaptureStartedAt = null;
        _lastProcessedSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentStorageHistoryCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentStorageHistoryCaptureReplayResult(
                0,
                _hasSequenceGap,
                _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastProcessedSequence = 0;
            _hasSequenceGap = false;
        }

        var events = snapshot.StorageVaultEvents ?? [];
        var latestSequence = snapshot.LatestStorageVaultEventSequence ?? 0;

        if (events.Count == 0)
        {
            if (latestSequence > _lastProcessedSequence)
            {
                _hasSequenceGap = true;
                _lastProcessedSequence = latestSequence;
            }

            return new CurrentStorageHistoryCaptureReplayResult(
                0,
                _hasSequenceGap,
                _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (events[0].Sequence > _lastProcessedSequence + 1)
        {
            _hasSequenceGap = true;
        }

        var processed = 0;
        foreach (var ev in events)
        {
            if (ev.Sequence <= _lastProcessedSequence)
            {
                continue;
            }

            switch (ev.Kind)
            {
                case TrackingStorageVaultEventKind.ZoneReset:
                    _service.ResetInternalVaultContainers();
                    _service.ResetDiscoveredItems();
                    _service.ResetCurrentInternalVault();
                    break;

                case TrackingStorageVaultEventKind.BankVaultInfo:
                case TrackingStorageVaultEventKind.GuildVaultInfo:
                    if (_isTrackingAllowed())
                    {
                        var zoneMeta = _resolveZone(ev.Zone);
                        if (zoneMeta is not null)
                        {
                            var info = new CurrentVaultInfoEvent(
                                ev.ObjectId,
                                ev.LocationGuidString,
                                ev.VaultGuidList,
                                ev.VaultNames,
                                ev.IconTags,
                                ev.VaultColors,
                                IsGuildVault: ev.Kind == TrackingStorageVaultEventKind.GuildVaultInfo);
                            _service.SetOrAddCurrentVault(
                                info,
                                zoneMeta.UniqueClusterName,
                                zoneMeta.MainLocationIndex,
                                zoneMeta.MapType);
                        }
                    }

                    break;

                case TrackingStorageVaultEventKind.ItemDiscovered:
                    if (ev.ObjectId.HasValue)
                    {
                        _service.AddDiscoveredItem(new CurrentDiscoveredVaultItem(
                            ev.ObjectId.Value,
                            ev.ItemIndex,
                            ev.Quantity,
                            ev.CurrentDurabilityInternal));
                    }

                    break;

                case TrackingStorageVaultEventKind.AttachItemContainer:
                    if (_isTrackingAllowed() && ev.ContainerGuid != Guid.Empty)
                    {
                        _service.AddContainer(
                            new CurrentItemContainerSnapshot(
                                ev.ContainerGuid,
                                ev.ReceivedAtUtc.UtcDateTime,
                                ev.SlotItemIds),
                            _resolveItemMetadata,
                            _resolveMainLocation);
                    }

                    break;
            }

            _lastProcessedSequence = ev.Sequence;
            processed++;
        }

        if (latestSequence > _lastProcessedSequence)
        {
            _hasSequenceGap = true;
            _lastProcessedSequence = latestSequence;
        }

        return new CurrentStorageHistoryCaptureReplayResult(
            processed,
            _hasSequenceGap,
            _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
    }
}
