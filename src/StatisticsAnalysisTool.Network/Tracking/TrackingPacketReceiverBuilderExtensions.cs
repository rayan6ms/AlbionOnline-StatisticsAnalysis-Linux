namespace StatisticsAnalysisTool.Network.Tracking;

public static class TrackingPacketReceiverBuilderExtensions
{
    public static ReceiverBuilder AddTrackingPacketAccumulator(
        this ReceiverBuilder builder,
        TrackingPacketAccumulator accumulator,
        Action<EventPacket> onEvent = null,
        Action<RequestPacket> onRequest = null,
        Action<ResponsePacket> onResponse = null,
        Func<DateTimeOffset> getObservedAt = null,
        Func<DateTimeOffset> getReceivedAt = null)
    {
        builder.AddObserver<EventPacket>(packet =>
        {
            accumulator.Add(packet, getObservedAt?.Invoke(), getReceivedAt?.Invoke());
            onEvent?.Invoke(packet);
        });
        builder.AddObserver<RequestPacket>(packet =>
        {
            accumulator.Add(packet, getObservedAt?.Invoke(), getReceivedAt?.Invoke());
            onRequest?.Invoke(packet);
        });
        builder.AddObserver<ResponsePacket>(packet =>
        {
            accumulator.Add(packet, getObservedAt?.Invoke(), getReceivedAt?.Invoke());
            onResponse?.Invoke(packet);
        });
        return builder;
    }
}
