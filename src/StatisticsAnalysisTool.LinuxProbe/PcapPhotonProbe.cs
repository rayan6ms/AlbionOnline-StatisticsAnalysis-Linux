using Libpcap;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Abstractions;
using StatisticsAnalysisTool.Network.Tracking;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace StatisticsAnalysisTool.LinuxProbe;

internal sealed class PcapPhotonProbe(
    IPhotonReceiver receiver,
    ProbeOptions options,
    Action<TrackingSessionStatus, string?>? statusChanged = null,
    Action<DateTimeOffset>? packetObserved = null,
    Action<AlbionServerLocation>? serverDetected = null)
{
    private static readonly HashSet<ushort> PhotonUdpPorts = [5055, 5056, 5058];
    private const int CaptureBufferSizeBytes = 4 * 1024 * 1024;
    private const int MaxIPv4PayloadLength = 65535;
    private const int MaxPendingIPv4Fragments = 256;
    private static readonly TimeSpan IPv4FragmentTimeout = TimeSpan.FromSeconds(15);

    private readonly ProbeStats _stats = new();
    private readonly Lock _ipv4FragmentsLock = new();
    private readonly Dictionary<IPv4FragmentKey, IPv4FragmentBuffer> _ipv4Fragments = new();
    private PcapDispatcher? _dispatcher;

    public static void PrintDevices()
    {
        var devices = Pcap.ListDevices();

        Console.WriteLine("Capture devices:");
        for (int i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            var description = string.IsNullOrWhiteSpace(device.Description)
                ? string.Empty
                : $" - {device.Description}";

            Console.WriteLine($"  [{i}] {device.Name}{description} ({device.Flags})");
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var devices = ResolveDevices(options.Device);
        if (devices.Count == 0)
        {
            Console.Error.WriteLine("No matching capture devices found.");
            PrintDevices();
            statusChanged?.Invoke(TrackingSessionStatus.Faulted, "No matching capture devices were found.");
            return;
        }

        _dispatcher = new PcapDispatcher(Dispatch);
        using var dispatcher = _dispatcher;

        var opened = 0;
        var openErrors = new List<string>();
        foreach (var device in devices)
        {
            try
            {
                Console.WriteLine($"Opening {device.Name} ({device.Description})");
                dispatcher.OpenDevice(device, pcap =>
                {
                    pcap.BufferSize = CaptureBufferSizeBytes;
                    pcap.NonBlocking = true;
                });
                opened++;
            }
            catch (PcapException ex)
            {
                Console.Error.WriteLine($"Could not open {device.Name}: {ex.Message}");
                openErrors.Add(ex.Message);
            }
        }

        if (opened == 0)
        {
            const string permissionMessage =
                "No devices could be opened. On Linux, packet capture usually requires root or CAP_NET_RAW/CAP_NET_ADMIN permissions.";
            Console.Error.WriteLine(permissionMessage);
            Console.Error.WriteLine();
            CapturePermissionHelp.Print();
            var permissionDenied = openErrors.Any(IsPermissionError);
            statusChanged?.Invoke(
                permissionDenied ? TrackingSessionStatus.PermissionDenied : TrackingSessionStatus.Faulted,
                permissionDenied ? permissionMessage : "No capture devices could be opened.");
            return;
        }

        dispatcher.Filter = options.Filter;
        Console.WriteLine($"Filter: {options.Filter}");
        Console.WriteLine("Capturing. Press Ctrl+C to stop.");
        statusChanged?.Invoke(TrackingSessionStatus.Capturing, $"Capturing on {opened} device(s).");

        var idleDelayMs = 10;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var dispatched = dispatcher.Dispatch(256);
                if (dispatched <= 0)
                {
                    await Task.Delay(idleDelayMs, cancellationToken).ConfigureAwait(false);
                    if (idleDelayMs < 100)
                    {
                        idleDelayMs = Math.Min(100, idleDelayMs + 15);
                    }
                }
                else
                {
                    idleDelayMs = 10;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (PcapException ex)
            {
                Console.Error.WriteLine($"pcap dispatch failed: {ex.Message}");
                try
                {
                    await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        lock (_ipv4FragmentsLock)
        {
            foreach (var remaining in _ipv4Fragments.Values)
            {
                remaining.Dispose();
            }

            _ipv4Fragments.Clear();
        }

        PrintStats();
        statusChanged?.Invoke(TrackingSessionStatus.Stopped, "Capture stopped.");
    }

    public TrackingCaptureSnapshot CreateCaptureSnapshot()
    {
        return _stats.CreateSnapshot();
    }

    private static List<PcapDevice> ResolveDevices(string? selector)
    {
        var devices = Pcap.ListDevices();

        if (!string.IsNullOrWhiteSpace(selector))
        {
            if (int.TryParse(selector, out int index) && index >= 0 && index < devices.Count)
            {
                return [devices[index]];
            }

            return devices
                .Where(x => string.Equals(x.Name, selector, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return devices
            .Where(x => x.Flags.HasFlag(PcapDeviceFlags.Up) && !x.Flags.HasFlag(PcapDeviceFlags.Loopback))
            .ToList();
    }

    private static bool IsPermissionError(string message)
    {
        return message.Contains("permission", StringComparison.OrdinalIgnoreCase)
               || message.Contains("not permitted", StringComparison.OrdinalIgnoreCase)
               || message.Contains("CAP_NET_RAW", StringComparison.OrdinalIgnoreCase);
    }

    private void Dispatch(Pcap pcap, ref Packet packet)
    {
        _stats.AddPacket();

        ReadOnlySpan<byte> payload;
        AlbionServerLocation server;
        byte[]? rentedReassembled = null;
        if (!TryGetUdpPayload(pcap.DataLink, packet.Data, out payload, out server))
        {
            if (!TryReassembleFragmentedIPv4UdpPayload(pcap.DataLink, packet.Data, out rentedReassembled, out var reassembledLength, out server)
                || rentedReassembled is null)
            {
                return;
            }

            if (!TryGetUdpPayloadFromDatagram(rentedReassembled.AsSpan(0, reassembledLength), out payload))
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(rentedReassembled);
                return;
            }
        }

        try
        {
            _stats.AddUdpPacket();
            _stats.AddPhotonCandidate();
            if (server != AlbionServerLocation.Unknown)
            {
                serverDetected?.Invoke(server);
            }

            try
            {
                var timestamp = DateTime.SpecifyKind(packet.Timestamp, DateTimeKind.Utc);
                packetObserved?.Invoke(new DateTimeOffset(timestamp));
                receiver.ReceivePacket(payload);
            }
            catch (Exception ex)
            {
                _stats.AddParserError();
                Console.Error.WriteLine($"parser failed: {ex.Message}");
            }
        }
        finally
        {
            if (rentedReassembled is not null)
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(rentedReassembled);
            }
        }
    }

    internal static bool TryGetUdpPayload(
        PcapDataLink dataLink,
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        return dataLink switch
        {
            PcapDataLink.DLT_EN10MB => TryGetEthernetUdpPayload(frame, out payload, out server),
            PcapDataLink.DLT_RAW => TryGetRawIpUdpPayload(frame, out payload, out server),
            PcapDataLink.DLT_LINUX_SLL => TryGetLinuxCookedV1UdpPayload(frame, out payload, out server),
            PcapDataLink.DLT_LINUX_SLL2 => TryGetLinuxCookedV2UdpPayload(frame, out payload, out server),
            _ => TryGetUdpPayload(frame, out payload, out server)
        };
    }

    private static bool TryGetUdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (TryGetRawIpUdpPayload(frame, out payload, out server)
            || TryGetEthernetUdpPayload(frame, out payload, out server)
            || TryGetLinuxCookedV1UdpPayload(frame, out payload, out server)
            || TryGetLinuxCookedV2UdpPayload(frame, out payload, out server))
        {
            return true;
        }

        return false;
    }

    private static bool TryGetRawIpUdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (frame.Length == 0)
        {
            return false;
        }

        return (frame[0] >> 4) switch
        {
            4 => TryGetIPv4UdpPayload(frame, out payload, out server),
            6 => TryGetIPv6UdpPayload(frame, out payload, out server),
            _ => false
        };
    }

    private static bool TryGetEthernetUdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (frame.Length < 14)
        {
            return false;
        }

        var etherType = BinaryPrimitives.ReadUInt16BigEndian(frame[12..14]);
        var layer3Offset = 14;

        while (etherType is 0x8100 or 0x88A8 or 0x9100)
        {
            if (frame.Length < layer3Offset + 4)
            {
                return false;
            }

            etherType = BinaryPrimitives.ReadUInt16BigEndian(frame[(layer3Offset + 2)..(layer3Offset + 4)]);
            layer3Offset += 4;
        }

        return etherType switch
        {
            0x0800 => TryGetIPv4UdpPayload(frame[layer3Offset..], out payload, out server),
            0x86DD => TryGetIPv6UdpPayload(frame[layer3Offset..], out payload, out server),
            _ => false
        };
    }

    private static bool TryGetLinuxCookedV1UdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (frame.Length < 16)
        {
            return false;
        }

        var protocol = BinaryPrimitives.ReadUInt16BigEndian(frame[14..16]);
        return protocol switch
        {
            0x0800 => TryGetIPv4UdpPayload(frame[16..], out payload, out server),
            0x86DD => TryGetIPv6UdpPayload(frame[16..], out payload, out server),
            _ => false
        };
    }

    private static bool TryGetLinuxCookedV2UdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (frame.Length < 20)
        {
            return false;
        }

        var protocol = BinaryPrimitives.ReadUInt16BigEndian(frame[0..2]);
        return protocol switch
        {
            0x0800 => TryGetIPv4UdpPayload(frame[20..], out payload, out server),
            0x86DD => TryGetIPv6UdpPayload(frame[20..], out payload, out server),
            _ => false
        };
    }

    private static bool TryGetIPv4UdpPayload(
        ReadOnlySpan<byte> packet,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (packet.Length < 20 || packet[0] >> 4 != 4)
        {
            return false;
        }

        var headerLength = (packet[0] & 0x0F) * 4;
        if (headerLength < 20 || packet.Length < headerLength + 8 || packet[9] != (byte)ProtocolType.Udp)
        {
            return false;
        }

        var flagsAndFragmentOffset = BinaryPrimitives.ReadUInt16BigEndian(packet[6..8]);
        if ((flagsAndFragmentOffset & 0x3FFF) != 0)
        {
            return false;
        }

        if (!TryGetUdpPayloadFromDatagram(packet[headerLength..], out payload))
        {
            return false;
        }

        server = AlbionServerLocationResolver.FromIPv4Bytes(packet.Slice(12, 4));
        return true;
    }

    private static bool TryGetIPv6UdpPayload(
        ReadOnlySpan<byte> packet,
        out ReadOnlySpan<byte> payload,
        out AlbionServerLocation server)
    {
        payload = default;
        server = AlbionServerLocation.Unknown;

        if (packet.Length < 40 || packet[0] >> 4 != 6)
        {
            return false;
        }

        var nextHeader = packet[6];
        var offset = 40;

        while (nextHeader is 0 or 43 or 60)
        {
            if (packet.Length < offset + 2)
            {
                return false;
            }

            var extensionLength = (packet[offset + 1] + 1) * 8;
            nextHeader = packet[offset];
            offset += extensionLength;
        }

        if (nextHeader == 44 || nextHeader != (byte)ProtocolType.Udp || packet.Length < offset + 8)
        {
            return false;
        }

        if (!TryGetUdpPayloadFromDatagram(packet[offset..], out payload))
        {
            return false;
        }

        return true;
    }

    private bool TryReassembleFragmentedIPv4UdpPayload(
        PcapDataLink dataLink,
        ReadOnlySpan<byte> frame,
        out byte[]? reassembledUdp,
        out int reassembledLength,
        out AlbionServerLocation server)
    {
        reassembledUdp = null;
        reassembledLength = 0;
        server = AlbionServerLocation.Unknown;

        if (!TryExtractIPv4Layer(dataLink, frame, out var ipPacket)
            || ipPacket.Length < 20
            || ipPacket[0] >> 4 != 4)
        {
            return false;
        }

        var headerLength = (ipPacket[0] & 0x0F) * 4;
        var totalLength = BinaryPrimitives.ReadUInt16BigEndian(ipPacket[2..4]);
        if (headerLength < 20 || totalLength < headerLength || ipPacket.Length < totalLength)
        {
            return false;
        }

        if (ipPacket[9] != (byte)ProtocolType.Udp)
        {
            return false;
        }

        var flagsAndOffset = BinaryPrimitives.ReadUInt16BigEndian(ipPacket[6..8]);
        var hasMoreFragments = (flagsAndOffset & 0x2000) != 0;
        var fragmentOffset = (flagsAndOffset & 0x1FFF) * 8;
        if (!hasMoreFragments && fragmentOffset == 0)
        {
            return false;
        }

        var fragmentPayload = ipPacket[headerLength..totalLength];
        if (fragmentPayload.Length == 0 || fragmentOffset + fragmentPayload.Length > MaxIPv4PayloadLength)
        {
            return false;
        }

        var srcIp = BinaryPrimitives.ReadUInt32BigEndian(ipPacket[12..16]);
        var dstIp = BinaryPrimitives.ReadUInt32BigEndian(ipPacket[16..20]);
        var identification = BinaryPrimitives.ReadUInt16BigEndian(ipPacket[4..6]);
        var key = new IPv4FragmentKey(srcIp, dstIp, identification, ipPacket[9]);

        lock (_ipv4FragmentsLock)
        {
            var now = DateTime.UtcNow;
            var cutoff = now - IPv4FragmentTimeout;
            if (_ipv4Fragments.Count > 0)
            {
                List<IPv4FragmentKey>? expired = null;
                foreach (var kvp in _ipv4Fragments)
                {
                    if (kvp.Value.LastSeenUtc < cutoff)
                    {
                        (expired ??= []).Add(kvp.Key);
                    }
                }

                if (expired is not null)
                {
                    foreach (var k in expired)
                    {
                        if (_ipv4Fragments.Remove(k, out var expiredBuffer))
                        {
                            expiredBuffer.Dispose();
                        }
                    }
                }
            }

            if (!_ipv4Fragments.TryGetValue(key, out var buffer))
            {
                if (_ipv4Fragments.Count >= MaxPendingIPv4Fragments)
                {
                    IPv4FragmentKey oldestKey = default;
                    DateTime oldestTime = DateTime.MaxValue;
                    foreach (var kvp in _ipv4Fragments)
                    {
                        if (kvp.Value.LastSeenUtc < oldestTime)
                        {
                            oldestTime = kvp.Value.LastSeenUtc;
                            oldestKey = kvp.Key;
                        }
                    }

                    if (_ipv4Fragments.Remove(oldestKey, out var evicted))
                    {
                        evicted.Dispose();
                    }
                }

                buffer = new IPv4FragmentBuffer();
                _ipv4Fragments[key] = buffer;
            }

            buffer.LastSeenUtc = now;
            var fragmentEnd = fragmentOffset + fragmentPayload.Length;
            if (buffer.TotalLength is { } existingTotal && fragmentEnd > existingTotal)
            {
                return false;
            }

            if (!hasMoreFragments)
            {
                if (buffer.TotalLength is { } prevTotal && prevTotal != fragmentEnd)
                {
                    return false;
                }

                buffer.TotalLength = fragmentEnd;
            }

            fragmentPayload.CopyTo(buffer.Payload.AsSpan(fragmentOffset));
            buffer.MarkReceived(fragmentOffset, fragmentPayload.Length);

            if (buffer.TotalLength is not { } expectedLength || !buffer.IsComplete(expectedLength))
            {
                return false;
            }

            reassembledUdp = buffer.DetachPayload();
            reassembledLength = expectedLength;
            _ipv4Fragments.Remove(key);
            buffer.Dispose();
        }

        server = AlbionServerLocationResolver.FromIPv4Bytes(ipPacket.Slice(12, 4));
        return true;
    }

    private static bool TryExtractIPv4Layer(
        PcapDataLink dataLink,
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> ipPacket)
    {
        ipPacket = default;
        switch (dataLink)
        {
            case PcapDataLink.DLT_RAW:
                if (frame.Length >= 20 && frame[0] >> 4 == 4)
                {
                    ipPacket = frame;
                    return true;
                }

                return false;

            case PcapDataLink.DLT_EN10MB:
                if (frame.Length < 14)
                {
                    return false;
                }

                var etherType = BinaryPrimitives.ReadUInt16BigEndian(frame[12..14]);
                var offset = 14;
                while (etherType is 0x8100 or 0x88A8 or 0x9100)
                {
                    if (frame.Length < offset + 4)
                    {
                        return false;
                    }

                    etherType = BinaryPrimitives.ReadUInt16BigEndian(frame[(offset + 2)..(offset + 4)]);
                    offset += 4;
                }

                if (etherType == 0x0800)
                {
                    ipPacket = frame[offset..];
                    return true;
                }

                return false;

            case PcapDataLink.DLT_LINUX_SLL:
                if (frame.Length >= 16 && BinaryPrimitives.ReadUInt16BigEndian(frame[14..16]) == 0x0800)
                {
                    ipPacket = frame[16..];
                    return true;
                }

                return false;

            case PcapDataLink.DLT_LINUX_SLL2:
                if (frame.Length >= 20 && BinaryPrimitives.ReadUInt16BigEndian(frame[0..2]) == 0x0800)
                {
                    ipPacket = frame[20..];
                    return true;
                }

                return false;

            default:
                return false;
        }
    }

    private readonly record struct IPv4FragmentKey(uint SourceIp, uint DestinationIp, ushort Identification, byte Protocol);

    private sealed class IPv4FragmentBuffer : IDisposable
    {
        private const int BitsetLength = (MaxIPv4PayloadLength + 63) / 64;
        private byte[]? _payload = System.Buffers.ArrayPool<byte>.Shared.Rent(MaxIPv4PayloadLength);
        private ulong[]? _receivedBits = System.Buffers.ArrayPool<ulong>.Shared.Rent(BitsetLength);
        private bool _payloadTransferred;

        public IPv4FragmentBuffer()
        {
            Array.Clear(_receivedBits!, 0, BitsetLength);
        }

        public byte[] Payload => _payload!;
        public int ReceivedCount { get; private set; }
        public int? TotalLength { get; set; }
        public DateTime LastSeenUtc { get; set; }

        public void MarkReceived(int offset, int length)
        {
            var bits = _receivedBits!;
            var end = offset + length;
            for (var i = offset; i < end; i++)
            {
                var word = i >> 6;
                var mask = 1UL << (i & 63);
                if ((bits[word] & mask) == 0)
                {
                    bits[word] |= mask;
                    ReceivedCount++;
                }
            }
        }

        public bool IsComplete(int expectedLength)
        {
            if (ReceivedCount < expectedLength)
            {
                return false;
            }

            var bits = _receivedBits!;
            var fullWords = expectedLength >> 6;
            for (var i = 0; i < fullWords; i++)
            {
                if (bits[i] != ulong.MaxValue)
                {
                    return false;
                }
            }

            var rem = expectedLength & 63;
            if (rem > 0)
            {
                var mask = (1UL << rem) - 1;
                if ((bits[fullWords] & mask) != mask)
                {
                    return false;
                }
            }

            return true;
        }

        public byte[] DetachPayload()
        {
            _payloadTransferred = true;
            return _payload!;
        }

        public void Dispose()
        {
            if (!_payloadTransferred && _payload is not null)
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(_payload);
            }

            _payload = null;
            if (_receivedBits is not null)
            {
                System.Buffers.ArrayPool<ulong>.Shared.Return(_receivedBits);
                _receivedBits = null;
            }
        }
    }

    private static bool TryGetUdpPayloadFromDatagram(ReadOnlySpan<byte> datagram, out ReadOnlySpan<byte> payload)
    {
        payload = default;

        if (datagram.Length < 8)
        {
            return false;
        }

        var sourcePort = BinaryPrimitives.ReadUInt16BigEndian(datagram[0..2]);
        var destinationPort = BinaryPrimitives.ReadUInt16BigEndian(datagram[2..4]);
        var udpLength = BinaryPrimitives.ReadUInt16BigEndian(datagram[4..6]);
        if (udpLength < 8 || datagram.Length < udpLength)
        {
            return false;
        }

        var candidate = datagram[8..udpLength];
        if (!PhotonUdpPorts.Contains(sourcePort) && !PhotonUdpPorts.Contains(destinationPort) && !HasPhotonHeader(candidate))
        {
            return false;
        }

        payload = candidate;
        return payload.Length > 0;
    }

    private static bool HasPhotonHeader(ReadOnlySpan<byte> payload)
    {
        return payload.Length >= 1 && payload[0] is 0xF1 or 0xF2 or 0xFE;
    }

    private void PrintStats()
    {
        var snapshot = _stats.CreateSnapshot();

        Console.WriteLine();
        Console.WriteLine("Capture summary:");
        Console.WriteLine($"  packets: {snapshot.Packets}");
        Console.WriteLine($"  udp packets: {snapshot.UdpPackets}");
        Console.WriteLine($"  photon candidates: {snapshot.PhotonCandidates}");
        Console.WriteLine($"  parser errors: {snapshot.ParserErrors}");
    }

    private sealed class ProbeStats
    {
        private long _packets;
        private long _udpPackets;
        private long _photonCandidates;
        private long _parserErrors;

        public void AddPacket() => Interlocked.Increment(ref _packets);
        public void AddUdpPacket() => Interlocked.Increment(ref _udpPackets);
        public void AddPhotonCandidate() => Interlocked.Increment(ref _photonCandidates);
        public void AddParserError() => Interlocked.Increment(ref _parserErrors);

        public TrackingCaptureSnapshot CreateSnapshot()
        {
            return new TrackingCaptureSnapshot(
                Interlocked.Read(ref _packets),
                Interlocked.Read(ref _udpPackets),
                Interlocked.Read(ref _photonCandidates),
                Interlocked.Read(ref _parserErrors));
        }
    }
}
