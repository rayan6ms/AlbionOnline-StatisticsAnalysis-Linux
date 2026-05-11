using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace StatisticsAnalysisTool.LinuxProbe;

internal static partial class AlbionSocketDiscovery
{
    private const string ProcessName = "Albion-Online";

    public static IReadOnlyList<AlbionUdpSocket> GetActiveUdpSockets()
    {
        var output = RunSs();
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        var sockets = new List<AlbionUdpSocket>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.Contains(ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var endpoints = EndpointRegex().Matches(line);
            if (endpoints.Count < 2)
            {
                continue;
            }

            if (!TryParseEndpoint(endpoints[0].Value, out var localAddress, out var localPort)
                || !TryParseEndpoint(endpoints[1].Value, out var remoteAddress, out var remotePort))
            {
                continue;
            }

            sockets.Add(new AlbionUdpSocket(localAddress, localPort, remoteAddress, remotePort));
        }

        return sockets
            .Distinct()
            .OrderBy(x => x.RemoteAddress)
            .ThenBy(x => x.RemotePort)
            .ToList();
    }

    public static string CreateBpfFilter(IReadOnlyList<AlbionUdpSocket> sockets)
    {
        var remoteHosts = sockets
            .Select(x => x.RemoteAddress)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(x => $"host {x}");

        var remotePorts = sockets
            .Select(x => x.RemotePort)
            .Distinct()
            .Order()
            .Select(x => $"port {x}");

        return $"udp and ({string.Join(" or ", remoteHosts.Concat(remotePorts))})";
    }

    public static void Print(IReadOnlyList<AlbionUdpSocket> sockets)
    {
        if (sockets.Count == 0)
        {
            Console.WriteLine("No active Albion UDP sockets found.");
            return;
        }

        Console.WriteLine("Active Albion UDP sockets:");
        foreach (var socket in sockets)
        {
            Console.WriteLine($"  {socket.LocalAddress}:{socket.LocalPort} -> {socket.RemoteAddress}:{socket.RemotePort}");
        }
    }

    private static string RunSs()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "ss",
                ArgumentList = { "-uapn" },
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return string.Empty;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(3000);
            return output;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool TryParseEndpoint(string value, out string address, out ushort port)
    {
        address = string.Empty;
        port = 0;

        var separator = value.LastIndexOf(':');
        if (separator <= 0 || separator >= value.Length - 1)
        {
            return false;
        }

        address = value[..separator].Trim('[', ']');
        if (!ushort.TryParse(value[(separator + 1)..], out port))
        {
            return false;
        }

        return IPAddress.TryParse(address, out var ipAddress)
            && ipAddress.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6;
    }

    [GeneratedRegex(@"(?:\d{1,3}\.){3}\d{1,3}:\d+|\[[0-9a-fA-F:]+\]:\d+")]
    private static partial Regex EndpointRegex();
}

internal sealed record AlbionUdpSocket(string LocalAddress, ushort LocalPort, string RemoteAddress, ushort RemotePort);
