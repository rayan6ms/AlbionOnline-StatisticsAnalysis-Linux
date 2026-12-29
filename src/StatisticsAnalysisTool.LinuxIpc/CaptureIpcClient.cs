using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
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
            var disconnectedMessage = "Capture helper disconnected";

            try
            {
                var mode = await clientConnection.DetectProtocolAsync(cancellationToken).ConfigureAwait(false);
                if (mode == ProtocolMode.Cancelled)
                {
                    yield break;
                }

                if (mode == ProtocolMode.Disconnected)
                {
                    disconnectedMessage = "Capture helper disconnected before sending handshake.";
                }
                else if (mode == ProtocolMode.BinarySatp)
                {
                    clientConnection.EnableBinaryDecoder();
                    SetActiveConnection(clientConnection);
                    await foreach (var update in ReadBinarySessionUpdatesAsync(clientConnection, cancellationToken)
                                       .ConfigureAwait(false))
                    {
                        yield return update;
                    }
                }
                else
                {
                    SetActiveConnection(clientConnection);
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

            if (connection.BinaryDecoder is { } localDecoder
                && command.Kind is CaptureSessionCommandKind.ConfigureDamageMeterRecovery
                    or CaptureSessionCommandKind.ResetDamageMeter)
            {
                return localDecoder.HandleLocalCommand(command);
            }

            bool sent;
            if (connection.IsBinarySatp)
            {
                var frame = BinaryCaptureSessionDecoder.EncodeCommandFrame(command.CommandId, command.Kind);
                sent = await connection.WriteBinaryAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var message = CaptureIpcProtocol.SerializeCommand(
                    Interlocked.Increment(ref _sequence),
                    command);
                sent = await connection.WriteAsync(message, cancellationToken).ConfigureAwait(false);
            }

            if (!sent)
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

    private async IAsyncEnumerable<TrackingSessionUpdate> ReadBinarySessionUpdatesAsync(
        ClientConnection connection,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var decoder = connection.EnableBinaryDecoder();
        var channel = Channel.CreateBounded<TrackingSessionUpdate>(new BoundedChannelOptions(8)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });

        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var lastEmittedSequence = 0L;

        var readerTask = Task.Run(async () =>
        {
            var header = new byte[5];
            try
            {
                while (!loopCts.Token.IsCancellationRequested)
                {
                    if (!await connection.ReadExactAsync(header, loopCts.Token).ConfigureAwait(false))
                    {
                        break;
                    }

                    var msgType = header[0];
                    var payloadLen = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1, 4));
                    if (payloadLen > 1024 * 1024)
                    {
                        break;
                    }

                    var len = (int)payloadLen;
                    var payload = ArrayPool<byte>.Shared.Rent(Math.Max(1, len));
                    try
                    {
                        if (len > 0
                            && !await connection.ReadExactAsync(payload.AsMemory(0, len), loopCts.Token)
                                .ConfigureAwait(false))
                        {
                            break;
                        }

                        var span = payload.AsSpan(0, len);
                        switch (msgType)
                        {
                            case BinaryCaptureSessionDecoder.MsgStatus:
                                var statusUpdate = decoder.ApplyStatusFrame(span);
                                Volatile.Write(ref lastEmittedSequence, decoder.LatestCaptureSequence);
                                channel.Writer.TryWrite(statusUpdate);
                                break;
                            case BinaryCaptureSessionDecoder.MsgPacket:
                                decoder.ApplyUdpPacketFrame(span);
                                break;
                            case BinaryCaptureSessionDecoder.MsgStats:
                                decoder.ApplyStatsFrame(span);
                                break;
                            case BinaryCaptureSessionDecoder.MsgCommandResult:
                                if (BinaryCaptureSessionDecoder.TryParseCommandResultFrame(span, out var cmdResult)
                                    && _pendingCommands.TryGetValue(cmdResult.CommandId, out var completion))
                                {
                                    completion.TrySetResult(cmdResult);
                                }
                                break;
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(payload);
                    }
                }
            }
            catch (OperationCanceledException) when (loopCts.Token.IsCancellationRequested)
            {
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
            finally
            {
                loopCts.Cancel();
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        var publisherTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(350));
            try
            {
                while (await timer.WaitForNextTickAsync(loopCts.Token).ConfigureAwait(false))
                {
                    var seq = Volatile.Read(ref lastEmittedSequence);
                    if (decoder.TryAdvanceLifecycleAndCreateUpdate(ref seq, out var update) && update is not null)
                    {
                        Volatile.Write(ref lastEmittedSequence, seq);
                        channel.Writer.TryWrite(update);
                    }
                }
            }
            catch (OperationCanceledException) when (loopCts.Token.IsCancellationRequested)
            {
            }
        }, CancellationToken.None);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                bool hasMore;
                try
                {
                    hasMore = await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }

                if (!hasMore)
                {
                    break;
                }

                while (channel.Reader.TryRead(out var update))
                {
                    yield return update;
                }
            }
        }
        finally
        {
            loopCts.Cancel();
            try
            {
                await Task.WhenAll(readerTask, publisherTask).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private enum ProtocolMode
    {
        JsonLine,
        BinarySatp,
        Disconnected,
        Cancelled
    }

    private sealed class ClientConnection : IDisposable
    {
        private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        private readonly NetworkStream _stream;
        private StreamReader? _reader;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private StreamWriter? _writer;
        private bool _disposed;

        public ClientConnection(Socket socket)
        {
            _stream = new NetworkStream(socket, ownsSocket: true);
        }

        public bool IsBinarySatp { get; private set; }
        public BinaryCaptureSessionDecoder? BinaryDecoder { get; private set; }

        public BinaryCaptureSessionDecoder EnableBinaryDecoder()
        {
            return BinaryDecoder ??= new BinaryCaptureSessionDecoder();
        }

        public async Task<ProtocolMode> DetectProtocolAsync(CancellationToken cancellationToken)
        {
            var probe = new byte[4];
            var filled = 0;
            try
            {
                while (filled < 4)
                {
                    var read = await _stream.ReadAsync(probe.AsMemory(filled, 4 - filled), cancellationToken)
                        .ConfigureAwait(false);
                    if (read == 0)
                    {
                        return filled == 0 ? ProtocolMode.Disconnected : SetupJsonLine(probe, filled);
                    }

                    filled += read;
                    if (filled >= 1 && probe[0] != (byte)'S')
                    {
                        return SetupJsonLine(probe, filled);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ProtocolMode.Cancelled;
            }
            catch (IOException)
            {
                return ProtocolMode.Disconnected;
            }

            if (probe[0] == (byte)'S'
                && probe[1] == (byte)'A'
                && probe[2] == (byte)'T'
                && probe[3] == (byte)'P')
            {
                IsBinarySatp = true;
                return ProtocolMode.BinarySatp;
            }

            return SetupJsonLine(probe, filled);
        }

        private ProtocolMode SetupJsonLine(byte[] prefix, int count)
        {
            Stream readStream = count > 0
                ? new PrefixedStream(_stream, prefix, count)
                : _stream;
            _reader = new StreamReader(
                readStream,
                Utf8NoBom,
                detectEncodingFromByteOrderMarks: false,
                leaveOpen: true);
            _writer = new StreamWriter(
                _stream,
                Utf8NoBom,
                leaveOpen: true)
            {
                AutoFlush = true
            };
            return ProtocolMode.JsonLine;
        }

        public async Task<bool> ReadExactAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await _stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        public Task<ReadAttempt> ReadLineAsync(CancellationToken cancellationToken)
        {
            return TryReadLineAsync(_reader!, cancellationToken);
        }

        public async Task<bool> WriteBinaryAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken)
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
                await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
                await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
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
                if (_writer is null)
                {
                    return false;
                }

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
            _reader?.Dispose();
            _writer?.Dispose();
            _stream.Dispose();
        }
    }

    private sealed class PrefixedStream(Stream inner, byte[] prefix, int prefixLength) : Stream
    {
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset < prefixLength)
            {
                var toCopy = Math.Min(count, prefixLength - _offset);
                Buffer.BlockCopy(prefix, _offset, buffer, offset, toCopy);
                _offset += toCopy;
                return toCopy;
            }

            return inner.Read(buffer, offset, count);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset < prefixLength)
            {
                var toCopy = Math.Min(buffer.Length, prefixLength - _offset);
                prefix.AsSpan(_offset, toCopy).CopyTo(buffer.Span);
                _offset += toCopy;
                return ValueTask.FromResult(toCopy);
            }

            return inner.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private readonly record struct ConnectionAttempt(
        ClientConnection? Connection = null,
        string? Error = null,
        bool Cancelled = false,
        bool Unauthorized = false);

    private readonly record struct ReadAttempt(string? Line = null, string? Error = null, bool Cancelled = false);

    private readonly record struct ParseAttempt(
        CaptureIpcMessage? Message = null,
        string? Error = null,
        TrackingSessionUpdate? IncompatibleUpdate = null);
}
