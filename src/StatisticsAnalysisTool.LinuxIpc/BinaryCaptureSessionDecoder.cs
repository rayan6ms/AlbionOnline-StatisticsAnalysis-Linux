using System.Buffers.Binary;
using System.Text;
using StatisticsAnalysisTool.Abstractions;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxIpc;

/// <summary>
/// In-process Photon/Protocol18 decoder and tracking accumulator driven by raw UDP frames
/// streamed over the binary SATP v1 Unix-domain socket from the Rust capture helper.
/// Eliminates all JSON IPC serialization/deserialization and duplicate event queues.
/// </summary>
internal sealed class BinaryCaptureSessionDecoder
{
    public const byte MsgStatus = 0x01;
    public const byte MsgPacket = 0x02;
    public const byte MsgCommandResult = 0x03;
    public const byte MsgStats = 0x04;
    public const byte MsgCommand = 0x10;

    private readonly object _sync = new();
    private DateTimeOffset _startedAt;
    private TrackingPacketAccumulator _accumulator = null!;
    private IPhotonReceiver _receiver = null!;
    private DamageMeterRecoveryCoordinator _damageMeterRecovery = null!;
    private AlbionServerDetectionStateMachine _serverDetection = null!;
    private DateTimeOffset _currentPacketObservedAt = DateTimeOffset.UtcNow;
    private TrackingSessionStatus _status = TrackingSessionStatus.Ready;
    private string _message = "Capture helper is ready.";
    private bool _captureActive;
    private long _packets;
    private long _udpPackets;
    private long _photonCandidates;
    private long _parserErrors;
    private long _stateVersion;

    public BinaryCaptureSessionDecoder()
    {
        ResetSessionState();
    }

    public long LatestCaptureSequence
    {
        get
        {
            lock (_sync)
            {
                return _stateVersion + _accumulator.LatestCaptureSequence;
            }
        }
    }

    public bool IsCaptureActive
    {
        get
        {
            lock (_sync)
            {
                return _captureActive;
            }
        }
    }

    public void ResetSessionState()
    {
        lock (_sync)
        {
            _startedAt = DateTimeOffset.UtcNow;
            _damageMeterRecovery = new DamageMeterRecoveryCoordinator();
            _serverDetection = new AlbionServerDetectionStateMachine();
            _accumulator = new TrackingPacketAccumulator(
                mapIndex => DungeonSessionClassifier.IsDungeon(
                    DungeonSessionClassifier.GetMapType(mapIndex)));
            _accumulator.CombatHealthEventAdded += _damageMeterRecovery.Record;
            _accumulator.CombatLifecycleEventAdded += _damageMeterRecovery.Record;
            _receiver = ReceiverBuilder
                .Create()
                .AddTrackingPacketAccumulator(
                    _accumulator,
                    getObservedAt: () => _currentPacketObservedAt,
                    getReceivedAt: () => DateTimeOffset.UtcNow)
                .Build();
            _packets = 0;
            _udpPackets = 0;
            _photonCandidates = 0;
            _parserErrors = 0;
        }
    }

    public TrackingSessionUpdate ApplyStatusFrame(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1)
        {
            return CreateUpdateLockedSnapshot();
        }

        var status = payload[0] switch
        {
            0 => TrackingSessionStatus.Ready,
            1 => TrackingSessionStatus.Connecting,
            2 => TrackingSessionStatus.Capturing,
            3 => TrackingSessionStatus.Stopped,
            4 => TrackingSessionStatus.PermissionDenied,
            5 => TrackingSessionStatus.Faulted,
            _ => TrackingSessionStatus.Faulted
        };
        var message = payload.Length > 1
            ? Encoding.UTF8.GetString(payload[1..])
            : string.Empty;

        lock (_sync)
        {
            var startingFresh = (status == TrackingSessionStatus.Connecting
                    && _status != TrackingSessionStatus.Connecting)
                || (status == TrackingSessionStatus.Capturing
                    && !_captureActive
                    && _status != TrackingSessionStatus.Connecting);
            if (startingFresh)
            {
                ResetSessionStateUnlocked();
            }

            _status = status;
            _message = message;
            _captureActive = status == TrackingSessionStatus.Capturing;
            if (!_captureActive)
            {
                _accumulator.CancelCharacterLogoutDetection();
            }

            return BuildUpdateUnlocked();
        }
    }

    public void ApplyUdpPacketFrame(ReadOnlySpan<byte> payload)
    {
        // Format: [i64_le unix_ms] [u8 ip_ver] [u8[4] src_ipv4] [u16_le src_port] [u16_le dst_port] [udp_payload...]
        if (payload.Length <= 17)
        {
            return;
        }

        var unixMs = BinaryPrimitives.ReadInt64LittleEndian(payload[0..8]);
        var ipVer = payload[8];
        var srcIpv4 = payload.Slice(9, 4);
        var udpPayload = payload[17..];

        var observedAt = unixMs > 0 && unixMs <= 253_402_300_799_999L
            ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs)
            : DateTimeOffset.UtcNow;

        lock (_sync)
        {
            _packets++;
            _udpPackets++;
            _photonCandidates++;
            _stateVersion++;

            if (ipVer == 4)
            {
                var server = AlbionServerLocationResolver.FromIPv4Bytes(srcIpv4);
                if (server != AlbionServerLocation.Unknown)
                {
                    if (AlbionServerDetectionStateMachine.IsKnown(server))
                    {
                        _accumulator.ObserveServerPacket(observedAt);
                    }

                    var transition = _serverDetection.Observe(server, observedAt);
                    if (transition is not null)
                    {
                        _accumulator.SetCurrentServer(transition.Current);
                    }
                }
            }

            try
            {
                _currentPacketObservedAt = observedAt;
                _receiver.ReceivePacket(udpPayload);
            }
            catch
            {
                _parserErrors++;
            }
        }
    }

    public void ApplyStatsFrame(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 24)
        {
            return;
        }

        var packets = (long)BinaryPrimitives.ReadUInt64LittleEndian(payload[0..8]);
        var udpPackets = (long)BinaryPrimitives.ReadUInt64LittleEndian(payload[8..16]);
        var photonCandidates = (long)BinaryPrimitives.ReadUInt64LittleEndian(payload[16..24]);

        lock (_sync)
        {
            var changed = false;
            if (packets > _packets)
            {
                _packets = packets;
                changed = true;
            }
            if (udpPackets > _udpPackets)
            {
                _udpPackets = udpPackets;
                changed = true;
            }
            if (photonCandidates > _photonCandidates)
            {
                _photonCandidates = photonCandidates;
                changed = true;
            }
            if (changed)
            {
                _stateVersion++;
            }
        }
    }

    public static bool TryParseCommandResultFrame(
        ReadOnlySpan<byte> payload,
        out CaptureSessionCommandResult result)
    {
        if (payload.Length < 17)
        {
            result = null!;
            return false;
        }

        var commandId = new Guid(payload[0..16]);
        var status = payload[16] switch
        {
            0 => CaptureSessionCommandStatus.Completed,
            1 => CaptureSessionCommandStatus.Rejected,
            _ => CaptureSessionCommandStatus.Rejected
        };
        var message = payload.Length > 17
            ? Encoding.UTF8.GetString(payload[17..])
            : string.Empty;
        result = new CaptureSessionCommandResult(commandId, status, message);
        return true;
    }

    public static byte[] EncodeCommandFrame(Guid commandId, CaptureSessionCommandKind kind)
    {
        byte kindByte = kind switch
        {
            CaptureSessionCommandKind.StartCapture => 1,
            CaptureSessionCommandKind.StopCapture => 2,
            _ => 0
        };
        var frame = new byte[22];
        frame[0] = MsgCommand;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1, 4), 17);
        commandId.TryWriteBytes(frame.AsSpan(5, 16));
        frame[21] = kindByte;
        return frame;
    }

    public CaptureSessionCommandResult HandleLocalCommand(CaptureSessionCommand command)
    {
        lock (_sync)
        {
            switch (command.Kind)
            {
                case CaptureSessionCommandKind.ConfigureDamageMeterRecovery:
                    if (command.DamageMeterConfiguration is null)
                    {
                        return new CaptureSessionCommandResult(
                            command.CommandId,
                            CaptureSessionCommandStatus.Rejected,
                            "Damage Meter recovery configuration is required.");
                    }

                    var configured = _accumulator.WithSnapshot(snapshot =>
                    {
                        var ok = _damageMeterRecovery.Configure(
                            command.DamageMeterConfiguration,
                            snapshot with { CaptureStartedAt = _startedAt },
                            out var msg);
                        return (Ok: ok, Msg: msg);
                    });
                    return new CaptureSessionCommandResult(
                        command.CommandId,
                        configured.Ok
                            ? CaptureSessionCommandStatus.Completed
                            : CaptureSessionCommandStatus.Rejected,
                        configured.Msg);

                case CaptureSessionCommandKind.ResetDamageMeter:
                    if (command.DamageMeterSynchronizationId is not { } syncId)
                    {
                        return new CaptureSessionCommandResult(
                            command.CommandId,
                            CaptureSessionCommandStatus.Rejected,
                            "Damage Meter synchronization ID is required.");
                    }

                    var resetOk = _damageMeterRecovery.Reset(syncId, out var resetMsg);
                    return new CaptureSessionCommandResult(
                        command.CommandId,
                        resetOk
                            ? CaptureSessionCommandStatus.Completed
                            : CaptureSessionCommandStatus.Rejected,
                        resetMsg);

                default:
                    return new CaptureSessionCommandResult(
                        command.CommandId,
                        CaptureSessionCommandStatus.Rejected,
                        "Unsupported local capture command.");
            }
        }
    }

    public TrackingSessionUpdate CreateUpdateLockedSnapshot()
    {
        lock (_sync)
        {
            return BuildUpdateUnlocked();
        }
    }

    public bool TryAdvanceLifecycleAndCreateUpdate(ref long lastEmittedSequence, out TrackingSessionUpdate? update)
    {
        lock (_sync)
        {
            if (_captureActive)
            {
                _accumulator.AdvanceCharacterLifecycle(DateTimeOffset.UtcNow);
            }

            var seq = _stateVersion + _accumulator.LatestCaptureSequence;
            if (seq == lastEmittedSequence)
            {
                update = null;
                return false;
            }

            lastEmittedSequence = seq;
            update = BuildUpdateUnlocked();
            return true;
        }
    }

    private void ResetSessionStateUnlocked()
    {
        _startedAt = DateTimeOffset.UtcNow;
        _damageMeterRecovery = new DamageMeterRecoveryCoordinator();
        _serverDetection = new AlbionServerDetectionStateMachine();
        _accumulator = new TrackingPacketAccumulator(
            mapIndex => DungeonSessionClassifier.IsDungeon(
                DungeonSessionClassifier.GetMapType(mapIndex)));
        _accumulator.CombatHealthEventAdded += _damageMeterRecovery.Record;
        _accumulator.CombatLifecycleEventAdded += _damageMeterRecovery.Record;
        _receiver = ReceiverBuilder
            .Create()
            .AddTrackingPacketAccumulator(
                _accumulator,
                getObservedAt: () => _currentPacketObservedAt,
                getReceivedAt: () => DateTimeOffset.UtcNow)
            .Build();
        _packets = 0;
        _udpPackets = 0;
        _photonCandidates = 0;
        _parserErrors = 0;
    }

    private TrackingSessionUpdate BuildUpdateUnlocked()
    {
        var now = DateTimeOffset.UtcNow;
        var capture = new TrackingCaptureSnapshot(_packets, _udpPackets, _photonCandidates, _parserErrors);
        var snapshot = _accumulator.CreateSnapshot(now) with
        {
            Capture = capture,
            CaptureStartedAt = _startedAt,
            DamageMeterRecoveryCheckpoint = _damageMeterRecovery.ExportCheckpoint()
        };

        return new TrackingSessionUpdate(now, _status, snapshot, _message)
        {
            SupportsLifecycleCommands = true,
            SupportsDamageMeterRecoveryCommands = true
        };
    }
}
