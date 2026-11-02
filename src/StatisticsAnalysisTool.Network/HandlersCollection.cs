namespace StatisticsAnalysisTool.Network;

internal sealed class HandlersCollection
{
    private readonly Dictionary<int, IPacketHandler<EventPacket>> _eventHandlers = [];
    private readonly Dictionary<int, IPacketHandler<RequestPacket>> _requestHandlers = [];
    private readonly Dictionary<int, IPacketHandler<ResponsePacket>> _responseHandlers = [];
    private readonly List<Action<EventPacket>> _eventObservers = [];
    private readonly List<Action<RequestPacket>> _requestObservers = [];
    private readonly List<Action<ResponsePacket>> _responseObservers = [];

    public void AddObserver<TPacket>(Action<TPacket> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        switch (observer)
        {
            case Action<EventPacket> eventObserver:
                _eventObservers.Add(eventObserver);
                break;
            case Action<RequestPacket> requestObserver:
                _requestObservers.Add(requestObserver);
                break;
            case Action<ResponsePacket> responseObserver:
                _responseObservers.Add(responseObserver);
                break;
            default:
                throw new InvalidOperationException($"Packet type {typeof(TPacket).FullName} is not supported.");
        }
    }

    public void Add<TPacket>(PacketHandler<TPacket> handler)
    {
        switch (handler)
        {
            case IPacketHandler<EventPacket> eventHandler:
                _eventHandlers[eventHandler.Code] = eventHandler;
                break;
            case IPacketHandler<RequestPacket> requestHandler:
                _requestHandlers[requestHandler.Code] = requestHandler;
                break;
            case IPacketHandler<ResponsePacket> responseHandler:
                _responseHandlers[responseHandler.Code] = responseHandler;
                break;
            default:
                throw new InvalidOperationException($"Packet type {typeof(TPacket).FullName} is not supported.");
        }
    }

    public Task HandleAsync(object request)
    {
        return request switch
        {
            EventPacket eventPacket => HandleAsync(_eventHandlers, _eventObservers, eventPacket.EventCode, eventPacket),
            RequestPacket requestPacket => HandleAsync(_requestHandlers, _requestObservers, requestPacket.OperationCode, requestPacket),
            ResponsePacket responsePacket => HandleAsync(_responseHandlers, _responseObservers, responsePacket.OperationCode, responsePacket),
            _ => Task.CompletedTask
        };
    }

    private static Task HandleAsync<TPacket>(IReadOnlyDictionary<int, IPacketHandler<TPacket>> handlers, IReadOnlyList<Action<TPacket>> observers, int code, TPacket packet)
    {
        foreach (var observer in observers)
        {
            observer(packet);
        }
        return handlers.TryGetValue(code, out IPacketHandler<TPacket> handler) ? handler.HandleAsync(packet) : Task.CompletedTask;
    }
}
