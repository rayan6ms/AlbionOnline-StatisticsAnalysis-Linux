using System.Buffers.Binary;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Tracking;

[TestFixture]
public class TrackingPacketReceiverTests
{
    [TestCase(4, 689, true)]
    [TestCase(4, 30000, false)]
    [TestCase(2, 547, true)]
    [TestCase(2, 30000, false)]
    [TestCase(3, 548, true)]
    [TestCase(3, 30000, false)]
    public void ReceivePacket_TracksEveryPacketWithoutReplacingCodeHandlers(
        int messageType, short code, bool hasCodeHandler)
    {
        var accumulator = new TrackingPacketAccumulator();
        var builder = ReceiverBuilder.Create();
        var calls = new List<string>();
        Action<object> observe = _ => calls.Add("observed");
        Action<object> handle = _ => calls.Add("handled");

        if (hasCodeHandler)
        {
            switch (messageType)
            {
                case 4:
                    builder.AddHandler(new CallbackHandler<EventPacket>(code, handle));
                    break;
                case 2:
                    builder.AddHandler(new CallbackHandler<RequestPacket>(code, handle));
                    break;
                case 3:
                    builder.AddHandler(new CallbackHandler<ResponsePacket>(code, handle));
                    break;
            }
        }

        builder.AddTrackingPacketAccumulator(
            accumulator, observe, observe, observe);
        builder.Build().ReceivePacket(BuildPhotonPacket(messageType, code));

        var snapshot = accumulator.CreateSnapshot();
        snapshot.EventCount.Should().Be(messageType == 4 ? 1 : 0);
        snapshot.RequestCount.Should().Be(messageType == 2 ? 1 : 0);
        snapshot.ResponseCount.Should().Be(messageType == 3 ? 1 : 0);
        calls.Should().Equal(hasCodeHandler ? ["observed", "handled"] : ["observed"]);
    }

    private static byte[] BuildPhotonPacket(int messageType, short code)
    {
        // Reliable Photon command, with its Albion code in a Protocol18 short.
        var payload = new List<byte> { 0, (byte) messageType, 1 };
        if (messageType == 3)
        {
            payload.AddRange([0, 0, 8]); // Return code and null debug message.
        }
        payload.AddRange([1, messageType == 4 ? (byte) 252 : (byte) 253, 4]);
        payload.Add((byte) code);
        payload.Add((byte) (code >> 8));

        var packet = new byte[24 + payload.Count];
        packet[3] = 1;
        packet[12] = 6;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(16, 4), 12 + payload.Count);
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(20, 4), 1);
        payload.CopyTo(packet, 24);
        return packet;
    }

    private sealed class CallbackHandler<TPacket>(int code, Action<object> callback)
        : PacketHandler<TPacket>(code)
    {
        protected override Task OnHandleAsync(TPacket packet)
        {
            callback(packet!);
            return Task.CompletedTask;
        }
    }
}
