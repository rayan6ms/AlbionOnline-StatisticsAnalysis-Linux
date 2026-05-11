using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.LinuxIpc;

public static class CaptureIpcProtocol
{
    public const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string SerializeUpdate(long sequence, TrackingSessionUpdate update)
    {
        return Serialize(new CaptureIpcMessage(
            CurrentVersion,
            CaptureIpcMessageKind.SessionUpdate,
            sequence,
            DateTimeOffset.UtcNow,
            Update: update));
    }

    public static string SerializeCommand(long sequence, CaptureSessionCommand command)
    {
        return Serialize(new CaptureIpcMessage(
            CurrentVersion,
            CaptureIpcMessageKind.Command,
            sequence,
            DateTimeOffset.UtcNow,
            Command: command));
    }

    public static string SerializeCommandResult(long sequence, CaptureSessionCommandResult result)
    {
        return Serialize(new CaptureIpcMessage(
            CurrentVersion,
            CaptureIpcMessageKind.CommandResult,
            sequence,
            DateTimeOffset.UtcNow,
            CommandResult: result));
    }

    public static CaptureIpcMessage Deserialize(string json)
    {
        var message = JsonSerializer.Deserialize<CaptureIpcMessage>(json, JsonOptions)
                      ?? throw new InvalidDataException("The capture peer sent an empty IPC message.");

        if (message.ProtocolVersion != CurrentVersion)
        {
            throw new CaptureIpcVersionException(CurrentVersion, message.ProtocolVersion);
        }

        var hasExpectedPayload = message.Kind switch
        {
            CaptureIpcMessageKind.SessionUpdate => message.Update is not null
                                                   && message.Command is null
                                                   && message.CommandResult is null,
            CaptureIpcMessageKind.Command => message.Update is null
                                             && message.Command is not null
                                             && message.CommandResult is null,
            CaptureIpcMessageKind.CommandResult => message.Update is null
                                                   && message.Command is null
                                                   && message.CommandResult is not null,
            _ => false
        };
        if (!hasExpectedPayload)
        {
            throw new InvalidDataException(
                $"Capture IPC {message.Kind} message has an invalid payload.");
        }

        return message;
    }

    private static string Serialize(CaptureIpcMessage message)
    {
        return JsonSerializer.Serialize(message, JsonOptions);
    }
}

public sealed class CaptureIpcVersionException(int expectedVersion, int actualVersion)
    : Exception($"Capture IPC protocol mismatch: desktop expects v{expectedVersion}, helper sent v{actualVersion}.")
{
    public int ExpectedVersion { get; } = expectedVersion;
    public int ActualVersion { get; } = actualVersion;
}
