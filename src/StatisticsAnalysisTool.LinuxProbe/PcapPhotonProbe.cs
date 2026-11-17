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

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var dispatched = dispatcher.Dispatch(50);
                if (dispatched <= 0)
                {
                    await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (PcapException ex)
            {
                Console.Error.WriteLine($"pcap dispatch failed: {ex.Message}");
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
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
        string? sourceIp;
        if (!TryGetUdpPayload(pcap.DataLink, packet.Data, out payload, out sourceIp))
        {
            if (!TryReassembleFragmentedIPv4UdpPayload(pcap.DataLink, packet.Data, out var reassembledUdp, out sourceIp))
            {
                return;
            }

            if (!TryGetUdpPayloadFromDatagram(reassembledUdp, out payload))
            {
                return;
            }
        }

        _stats.AddUdpPacket();
        _stats.AddPhotonCandidate();
        var server = AlbionServerLocationResolver.FromSourceIp(sourceIp ?? string.Empty);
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

    internal static bool TryGetUdpPayload(
        PcapDataLink dataLink,
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        return dataLink switch
        {
            PcapDataLink.DLT_EN10MB => TryGetEthernetUdpPayload(frame, out payload, out sourceIp),
            PcapDataLink.DLT_RAW => TryGetRawIpUdpPayload(frame, out payload, out sourceIp),
            PcapDataLink.DLT_LINUX_SLL => TryGetLinuxCookedV1UdpPayload(frame, out payload, out sourceIp),
            PcapDataLink.DLT_LINUX_SLL2 => TryGetLinuxCookedV2UdpPayload(frame, out payload, out sourceIp),
            _ => TryGetUdpPayload(frame, out payload, out sourceIp)
        };
    }

    private static bool TryGetUdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

        if (TryGetRawIpUdpPayload(frame, out payload, out sourceIp)
            || TryGetEthernetUdpPayload(frame, out payload, out sourceIp)
            || TryGetLinuxCookedV1UdpPayload(frame, out payload, out sourceIp)
            || TryGetLinuxCookedV2UdpPayload(frame, out payload, out sourceIp))
        {
            return true;
        }

        return false;
    }

    private static bool TryGetRawIpUdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

        if (frame.Length == 0)
        {
            return false;
        }

        return (frame[0] >> 4) switch
        {
            4 => TryGetIPv4UdpPayload(frame, out payload, out sourceIp),
            6 => TryGetIPv6UdpPayload(frame, out payload, out sourceIp),
            _ => false
        };
    }

    private static bool TryGetEthernetUdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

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
            0x0800 => TryGetIPv4UdpPayload(frame[layer3Offset..], out payload, out sourceIp),
            0x86DD => TryGetIPv6UdpPayload(frame[layer3Offset..], out payload, out sourceIp),
            _ => false
        };
    }

    private static bool TryGetLinuxCookedV1UdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

        if (frame.Length < 16)
        {
            return false;
        }

        var protocol = BinaryPrimitives.ReadUInt16BigEndian(frame[14..16]);
        return protocol switch
        {
            0x0800 => TryGetIPv4UdpPayload(frame[16..], out payload, out sourceIp),
            0x86DD => TryGetIPv6UdpPayload(frame[16..], out payload, out sourceIp),
            _ => false
        };
    }

    private static bool TryGetLinuxCookedV2UdpPayload(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

        if (frame.Length < 20)
        {
            return false;
        }

        var protocol = BinaryPrimitives.ReadUInt16BigEndian(frame[0..2]);
        return protocol switch
        {
            0x0800 => TryGetIPv4UdpPayload(frame[20..], out payload, out sourceIp),
            0x86DD => TryGetIPv6UdpPayload(frame[20..], out payload, out sourceIp),
            _ => false
        };
    }

    private static bool TryGetIPv4UdpPayload(
        ReadOnlySpan<byte> packet,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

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

        sourceIp = new IPAddress(packet.Slice(12, 4)).ToString();
        return true;
    }

    private static bool TryGetIPv6UdpPayload(
        ReadOnlySpan<byte> packet,
        out ReadOnlySpan<byte> payload,
        out string? sourceIp)
    {
        payload = default;
        sourceIp = null;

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

        sourceIp = new IPAddress(packet.Slice(8, 16)).ToString();
        return true;
    }

    private bool TryReassembleFragmentedIPv4UdpPayload(
        PcapDataLink dataLink,
        ReadOnlySpan<byte> frame,
        out byte[] reassembledUdp,
        out string? sourceIp)
    {
        reassembledUdp = [];
        sourceIp = null;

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
                        _ipv4Fragments.Remove(k);
                    }
                }
            }

            if (!_ipv4Fragments.TryGetValue(key, out var buffer))
            {
                if (_ipv4Fragments.Count >= MaxPendingIPv4Fragments)
                {
                    var oldestKey = _ipv4Fragments.MinBy(x => x.Value.LastSeenUtc).Key;
                    _ipv4Fragments.Remove(oldestKey);
                }

                buffer = new IPv4FragmentBuffer();
                _ipv4Fragments[key] = buffer;
            }

            buffer.LastSeenUtc = now;
            if (!hasMoreFragments)
            {
                buffer.TotalLength = fragmentOffset + fragmentPayload.Length;
            }

            fragmentPayload.CopyTo(buffer.Payload.AsSpan(fragmentOffset));
            var end = fragmentOffset + fragmentPayload.Length;
            for (var i = fragmentOffset; i < end; i++)
            {
                if (!buffer.ReceivedBytes[i])
                {
                    buffer.ReceivedBytes[i] = true;
                    buffer.ReceivedCount++;
                }
            }

            if (buffer.TotalLength is not { } expectedLength || buffer.ReceivedCount < expectedLength)
            {
                return false;
            }

            reassembledUdp = buffer.Payload.AsSpan(0, expectedLength).ToArray();
            _ipv4Fragments.Remove(key);
        }

        sourceIp = new IPAddress(ipPacket.Slice(12, 4)).ToString();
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

    private sealed class IPv4FragmentBuffer
    {
        public byte[] Payload { get; } = new byte[MaxIPv4PayloadLength];
        public bool[] ReceivedBytes { get; } = new bool[MaxIPv4PayloadLength];
        public int ReceivedCount { get; set; }
        public int? TotalLength { get; set; }
        public DateTime LastSeenUtc { get; set; }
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
        private readonly object _sync = new();
        private long _packets;
        private long _udpPackets;
        private long _photonCandidates;
        private long _parserErrors;

        public void AddPacket()
        {
            lock (_sync)
            {
                _packets++;
            }
        }

        public void AddUdpPacket()
        {
            lock (_sync)
            {
                _udpPackets++;
            }
        }

        public void AddPhotonCandidate()
        {
            lock (_sync)
            {
                _photonCandidates++;
            }
        }

        public void AddParserError()
        {
            lock (_sync)
            {
                _parserErrors++;
            }
        }

        public TrackingCaptureSnapshot CreateSnapshot()
        {
            lock (_sync)
            {
                return new TrackingCaptureSnapshot(_packets, _udpPackets, _photonCandidates, _parserErrors);
            }
        }
    }
}
