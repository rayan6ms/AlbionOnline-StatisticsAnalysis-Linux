using StatisticsAnalysisTool.PhotonPackageParser;
using System.Globalization;

namespace StatisticsAnalysisTool.Network;

internal sealed class AlbionParser : PhotonParser
{
    private readonly HandlersCollection _handlers = new();

    public void AddObserver<TPacket>(Action<TPacket> observer)
    {
        _handlers.AddObserver(observer);
    }

    public void AddHandler<TPacket>(PacketHandler<TPacket> handler)
    {
        _handlers.Add(handler);
    }

    protected override void OnEvent(byte code, Dictionary<byte, object> parameters)
    {
        short eventCode = ParseEventCode(parameters);

        if (eventCode <= -1)
        {
            return;
        }

        var eventPacket = new EventPacket(eventCode, parameters);

        _ = _handlers.HandleAsync(eventPacket);
    }

    protected override void OnRequest(byte operationCodeByte, Dictionary<byte, object> parameters)
    {
        short operationCode = ParseOperationCode(parameters);

        if (operationCode <= -1)
        {
            return;
        }

        var requestPacket = new RequestPacket(operationCode, parameters);

        _ = _handlers.HandleAsync(requestPacket);
    }

    protected override void OnResponse(byte operationCodeByte, short returnCode, string debugMessage, Dictionary<byte, object> parameters)
    {
        short operationCode = ParseOperationCode(parameters);

        if (operationCode <= -1)
        {
            return;
        }

        var responsePacket = new ResponsePacket(operationCode, parameters);

        _ = _handlers.HandleAsync(responsePacket);
    }

    private static short ParseOperationCode(Dictionary<byte, object> parameters)
    {
        return ParsePhotonCode(parameters, 253);
    }

    private static short ParseEventCode(Dictionary<byte, object> parameters)
    {
        return ParsePhotonCode(parameters, 252);
    }

    private static short ParsePhotonCode(Dictionary<byte, object> parameters, byte parameterKey)
    {
        if (!parameters.TryGetValue(parameterKey, out object value))
        {
            return -1;
        }

        switch (value)
        {
            case short s:
                return s;
            case byte b:
                return b;
            case int i when i is >= short.MinValue and <= short.MaxValue:
                return (short) i;
            case ushort us when us <= short.MaxValue:
                return (short) us;
            case long l when l is >= short.MinValue and <= short.MaxValue:
                return (short) l;
            case sbyte sb:
                return sb;
            default:
                try
                {
                    return checked((short) Convert.ToInt32(value, CultureInfo.InvariantCulture));
                }
                catch
                {
                    return -1;
                }
        }
    }
}
