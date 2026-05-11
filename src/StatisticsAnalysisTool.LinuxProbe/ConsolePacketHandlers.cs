using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxProbe;

internal static class ConsolePacketHandlers
{
    public static ReceiverBuilder WithConsoleLogging(this ReceiverBuilder builder, PacketStats stats, ProbeOptions options)
    {
        return builder.AddTrackingPacketAccumulator(
            stats.Accumulator,
            onEvent: packet =>
            {
                if (!options.SummaryOnly)
                {
                    Console.WriteLine($"event code={PacketCodeFormatter.FormatEvent(packet.EventCode)} params={packet.Parameters.Count}");
                }
            },
            onRequest: packet =>
            {
                if (!options.SummaryOnly)
                {
                    Console.WriteLine($"request op={PacketCodeFormatter.FormatOperation(packet.OperationCode)} params={packet.Parameters.Count}");
                }
            },
            onResponse: packet =>
            {
                if (!options.SummaryOnly)
                {
                    Console.WriteLine($"response op={PacketCodeFormatter.FormatOperation(packet.OperationCode)} params={packet.Parameters.Count}");
                }
            },
            getObservedAt: () => stats.CurrentPacketObservedAt,
            getReceivedAt: () => DateTimeOffset.UtcNow);
    }
}
