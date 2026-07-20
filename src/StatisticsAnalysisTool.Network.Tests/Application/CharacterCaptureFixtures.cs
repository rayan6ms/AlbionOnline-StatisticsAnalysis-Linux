using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

internal sealed class CharacterCaptureFixtures(int retained = 8192, bool encoded = false)
{
    internal static readonly DateTimeOffset Start = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    internal TrackingPacketAccumulator Accumulator { get; } = new(maximumRetainedCharacterLifecycleEvents: retained);
    internal DateTimeOffset CaptureStartedAt { get; set; } = Start;
    private int _second;
    private long _objectId;
    internal DateTimeOffset Next() => Start.AddSeconds(++_second);
    internal void Join(string name = "Alice", AlbionServerLocation server = AlbionServerLocation.Europe,
        string map = "1001", long objectId = 100, DateTimeOffset? at = null)
    {
        _objectId = objectId;
        Accumulator.SetCurrentServer(server);
        Add(3, (short)OperationCodes.Join, new()
        { [0] = objectId, [1] = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931").ToByteArray(), [2] = name,
            [8] = map, [65] = map }, at ?? Next());
    }
    internal void Value(DateTimeOffset? at = null)
    {
        var time = at ?? Next();
        Add(4, (short)EventCodes.UpdateFame, new() { [2] = 100_000L }, time, time);
    }
    internal void Harvest(long objectId = 20, DateTimeOffset? at = null)
        => Add(4, (short)EventCodes.HarvestFinished, new()
        { [0] = _objectId, [3] = objectId, [4] = 50, [5] = 3, [6] = 1, [7] = 2, [8] = 5 }, at ?? Next());
    internal DateTimeOffset LogoutStart(DateTimeOffset? at = null)
    {
        var time = at ?? Next();
        Add(2, (short)OperationCodes.LogoutStart, [], time, time);
        return time;
    }
    internal void LogoutCancel() => Add(2, (short)OperationCodes.LogoutCancel, [], Next());
    internal DateTimeOffset Cast()
    {
        var at = Next();
        Add(2, (short)OperationCodes.FishingStart, new() { [0] = 700L, [2] = 99 }, at);
        return at;
    }
    internal void CompleteFish(bool success = true)
    {
        Add(2, (short)OperationCodes.FishingCatch, new() { [0] = 900L }, Next());
        Add(4, (short)EventCodes.NewSimpleItem, new() { [0] = 600L, [1] = 51, [4] = 800_000L }, Next());
        Add(4, (short)EventCodes.RewardGranted, new() { [1] = 51, [3] = 2 }, Next());
        Add(2, (short)OperationCodes.FishingFinish, new() { [1] = success }, Next());
        Add(2, (short)OperationCodes.FishingCancel, [], Next());
    }
    internal TrackingPacketSnapshot Snapshot() => Accumulator.CreateSnapshot(Start.AddMinutes(1)) with { CaptureStartedAt = CaptureStartedAt };
    internal void Add(int type, short code, Dictionary<byte, object> parameters, DateTimeOffset observedAt, DateTimeOffset? receipt = null)
    {
        if (!encoded)
        {
            if (type == 2) Accumulator.Add(new RequestPacket(code, parameters), observedAt, receipt);
            else if (type == 3) Accumulator.Add(new ResponsePacket(code, parameters), observedAt, receipt);
            else Accumulator.Add(new EventPacket(code, parameters), observedAt, receipt);
            return;
        }
        var builder = ReceiverBuilder.Create();
        builder.AddObserver<RequestPacket>(x => Accumulator.Add(x, observedAt, receipt));
        builder.AddObserver<ResponsePacket>(x => Accumulator.Add(x, observedAt, receipt));
        builder.AddObserver<EventPacket>(x => Accumulator.Add(x, observedAt, receipt));
        builder.Build().ReceivePacket(DashboardCombatEvidenceTests.Photon(type, code, parameters));
    }
}
