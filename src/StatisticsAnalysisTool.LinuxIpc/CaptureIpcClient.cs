using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.LinuxIpc;

public sealed class CaptureIpcClient(
    string socketPath,
    TimeSpan? reconnectDelay = null,
    TimeSpan? commandTimeout = null) : ITrackingSessionSource, ICaptureSessionCommandClient
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<CaptureSessionCommandResult>> _pendingCommands = new();
    private readonly TimeSpan _commandTimeout = commandTimeout is { } timeout && timeout > TimeSpan.Zero
        ? timeout
        : TimeSpan.FromSeconds(10);
    private readonly object _connectionSync = new();
    private readonly TimeSpan _reconnectDelay = reconnectDelay is { } delay && delay > TimeSpan.Zero
        ? delay
        : TimeSpan.FromSeconds(1);
    private readonly string _socketPath = Path.GetFullPath(socketPath);
    private ClientConnection? _activeConnection;
    private long _sequence;

    public async IAsyncEnumerable<TrackingSessionUpdate> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            yield return Status(TrackingSessionStatus.Connecting, $"Connecting to {_socketPath}");

            var connection = await TryConnectAsync(cancellationToken).ConfigureAwait(false);
            if (connection.Cancelled)
            {
                yield break;
            }

            if (connection.Connection is null)
            {
                yield return Status(
                    connection.Unauthorized
                        ? TrackingSessionStatus.Unauthorized
                        : TrackingSessionStatus.Disconnected,
                    connection.Error ?? "Capture helper is not running");

                if (!await DelayBeforeReconnectAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield break;
                }

                continue;
            }

            var clientConnection = connection.Connection;
            SetActiveConnection(clientConnection);
            var disconnectedMessage = "Capture helper disconnected";

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    var read = await clientConnection.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (read.Cancelled)
                    {
                        yield break;
                    }

                    if (read.Line is null)
                    {
                        disconnectedMessage = read.Error ?? disconnectedMessage;
                        break;
                    }

                    var parsed = TryDeserialize(read.Line);
                    if (parsed.IncompatibleUpdate is not null)
                    {
                        yield return parsed.IncompatibleUpdate;
                        yield break;
                    }

                    if (parsed.Message is null)
                    {
                        disconnectedMessage = parsed.Error ?? "The capture helper sent an invalid IPC message.";
                        break;
                    }

                    if (parsed.Message.Kind == CaptureIpcMessageKind.CommandResult
                        && parsed.Message.CommandResult is { } commandResult)
                    {
                        if (_pendingCommands.TryGetValue(commandResult.CommandId, out var completion))
                        {
                            completion.TrySetResult(commandResult);
                        }

                        continue;
                    }

                    if (parsed.Message.Kind != CaptureIpcMessageKind.SessionUpdate
                        || parsed.Message.Update is null)
                    {
                        disconnectedMessage = "The capture helper sent an unexpected IPC message.";
                        break;
                    }

                    yield return parsed.Message.Update;
                }
            }
            finally
            {
                ClearActiveConnection(clientConnection);
                clientConnection.Dispose();
                FailPendingCommands("Capture helper disconnected.");
            }

            yield return Status(TrackingSessionStatus.Disconnected, disconnectedMessage);

            if (!await DelayBeforeReconnectAsync(cancellationToken).ConfigureAwait(false))
            {
                yield break;
            }
        }
    }

    public async Task<CaptureSessionCommandResult> SendAsync(
        CaptureSessionCommandKind kind,
        CancellationToken cancellationToken = default)
    {
        return await SendAsync(
                new CaptureSessionCommand(Guid.NewGuid(), kind),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<CaptureSessionCommandResult> SendAsync(
        CaptureSessionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var completion = new TaskCompletionSource<CaptureSessionCommandResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pendingCommands.TryAdd(command.CommandId, completion))
        {
            return Result(
                command,
                CaptureSessionCommandStatus.Rejected,
                "Could not register the capture command.");
        }

        try
        {
            ClientConnection? connection;
            lock (_connectionSync)
            {
                connection = _activeConnection;
            }

            if (connection is null)
            {
                return Result(
                    command,
                    CaptureSessionCommandStatus.Disconnected,
                    "Capture helper is not connected.");
            }

            var message = CaptureIpcProtocol.SerializeCommand(
                Interlocked.Increment(ref _sequence),
                command);
            if (!await connection.WriteAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return Result(
                    command,
                    CaptureSessionCommandStatus.Disconnected,
                    "Capture helper disconnected before receiving the command.");
            }

            try
            {
                return await completion.Task
                    .WaitAsync(_commandTimeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return Result(
                    command,
                    CaptureSessionCommandStatus.TimedOut,
                    "Capture helper did not acknowledge the command in time.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        finally
        {
            _pendingCommands.TryRemove(command.CommandId, out _);
        }
    }

    private async Task<ConnectionAttempt> TryConnectAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        try
        {
            await socket
                .ConnectAsync(new UnixDomainSocketEndPoint(_socketPath), cancellationToken)
                .ConfigureAwait(false);
            var peer = UnixPeerCredentials.Get(socket);
            var currentUserId = UnixPeerCredentials.GetEffectiveUserId();
            if (peer.UserId != 0 && peer.UserId != currentUserId)
            {
                socket.Dispose();
                return new ConnectionAttempt(
                    Error: $"Capture helper peer uid {peer.UserId} is not trusted.",
                    Unauthorized: true);
            }

            return new ConnectionAttempt(new ClientConnection(socket));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            return new ConnectionAttempt(Cancelled: true);
        }
        catch (SocketException ex)
        {
            socket.Dispose();
            var error = ex.SocketErrorCode is SocketError.AddressNotAvailable
                or SocketError.ConnectionRefused
                or SocketError.HostNotFound
                ? "Capture helper is not running"
                : $"Capture helper unavailable: {ex.Message}";
            return new ConnectionAttempt(Error: error);
        }
        catch (IOException ex)
        {
            socket.Dispose();
            return new ConnectionAttempt(Error: $"Capture IPC failed: {ex.Message}");
        }
    }

    private void SetActiveConnection(ClientConnection connection)
    {
        lock (_connectionSync)
        {
            _activeConnection = connection;
        }
    }

    private void ClearActiveConnection(ClientConnection connection)
    {
        lock (_connectionSync)
        {
            if (ReferenceEquals(_activeConnection, connection))
            {
                _activeConnection = null;
            }
        }
    }

    private void FailPendingCommands(string message)
    {
        foreach (var pending in _pendingCommands)
        {
            pending.Value.TrySetResult(new CaptureSessionCommandResult(
                pending.Key,
                CaptureSessionCommandStatus.Disconnected,
                message));
        }
    }

    private static async Task<ReadAttempt> TryReadLineAsync(
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        try
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            return new ReadAttempt(line);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ReadAttempt(Cancelled: true);
        }
        catch (IOException ex)
        {
            return new ReadAttempt(Error: $"Capture IPC failed: {ex.Message}");
        }
    }

    private static ParseAttempt TryDeserialize(string line)
    {
        try
        {
            return new ParseAttempt(CaptureIpcProtocol.Deserialize(line));
        }
        catch (CaptureIpcVersionException ex)
        {
            return new ParseAttempt(
                IncompatibleUpdate: Status(TrackingSessionStatus.Incompatible, ex.Message));
        }
        catch (InvalidDataException ex)
        {
            return new ParseAttempt(Error: ex.Message);
        }
        catch (System.Text.Json.JsonException ex)
        {
            return new ParseAttempt(Error: $"Invalid capture IPC message: {ex.Message}");
        }
    }

    private async Task<bool> DelayBeforeReconnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_reconnectDelay, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static TrackingSessionUpdate Status(TrackingSessionStatus status, string message)
    {
        return new TrackingSessionUpdate(DateTimeOffset.UtcNow, status, Message: message);
    }

    private static CaptureSessionCommandResult Result(
        CaptureSessionCommand command,
        CaptureSessionCommandStatus status,
        string message)
    {
        return new CaptureSessionCommandResult(command.CommandId, status, message);
    }

    private sealed class ClientConnection : IDisposable
    {
        private readonly NetworkStream _stream;
        private readonly StreamReader _reader;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly StreamWriter _writer;
        private bool _disposed;

        public ClientConnection(Socket socket)
        {
            _stream = new NetworkStream(socket, ownsSocket: true);
            _reader = new StreamReader(
                _stream,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                detectEncodingFromByteOrderMarks: false,
                leaveOpen: true);
            _writer = new StreamWriter(
                _stream,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                leaveOpen: true)
            {
                AutoFlush = true
            };
        }

        public Task<ReadAttempt> ReadLineAsync(CancellationToken cancellationToken)
        {
            return TryReadLineAsync(_reader, cancellationToken);
        }

        public async Task<bool> WriteAsync(string message, CancellationToken cancellationToken)
        {
            try
            {
                await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return false;
            }

            try
            {
                await _writer.WriteLineAsync(message.AsMemory(), cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                return false;
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _reader.Dispose();
            _writer.Dispose();
            _stream.Dispose();
        }
    }

    private sealed record ConnectionAttempt(
        ClientConnection? Connection = null,
        string? Error = null,
        bool Cancelled = false,
        bool Unauthorized = false);

    private sealed record ReadAttempt(string? Line = null, string? Error = null, bool Cancelled = false);

    private sealed record ParseAttempt(
        CaptureIpcMessage? Message = null,
        string? Error = null,
        TrackingSessionUpdate? IncompatibleUpdate = null);
}
