using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.LinuxIpc;

public sealed class CaptureIpcServer : IAsyncDisposable
{
    private const int CommandCacheLimit = 256;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly uint _authorizedClientUserId;
    private readonly ConcurrentDictionary<int, ClientConnection> _clients = new();
    private readonly Dictionary<Guid, Task<CaptureSessionCommandResult>> _commandResults = new();
    private readonly ConcurrentQueue<Guid> _commandResultOrder = new();
    private readonly object _commandSync = new();
    private readonly Func<CaptureSessionCommand, CancellationToken, Task<CaptureSessionCommandResult>>? _handleCommand;
    private readonly Func<TrackingSessionUpdate> _getCurrentUpdate;
    private readonly Func<long>? _getChangeVersion;
    private readonly Socket _listener;
    private readonly TimeSpan _publishInterval;
    private readonly string _socketPath;
    private int _clientId;
    private long _sequence;
    private long _lastPeriodicVersion = long.MinValue;
    private bool _disposed;

    private CaptureIpcServer(
        string socketPath,
        Func<TrackingSessionUpdate> getCurrentUpdate,
        TimeSpan publishInterval,
        Socket listener,
        uint authorizedClientUserId,
        Func<CaptureSessionCommand, CancellationToken, Task<CaptureSessionCommandResult>>? handleCommand,
        Func<long>? getChangeVersion)
    {
        _socketPath = socketPath;
        _getCurrentUpdate = getCurrentUpdate;
        _publishInterval = publishInterval;
        _listener = listener;
        _authorizedClientUserId = authorizedClientUserId;
        _handleCommand = handleCommand;
        _getChangeVersion = getChangeVersion;
    }

    public string SocketPath => _socketPath;

    public static CaptureIpcServer Start(
        string socketPath,
        Func<TrackingSessionUpdate> getCurrentUpdate,
        TimeSpan? publishInterval = null,
        Func<CaptureSessionCommand, CancellationToken, Task<CaptureSessionCommandResult>>? handleCommand = null,
        uint? authorizedClientUserId = null,
        Func<long>? getChangeVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        ArgumentNullException.ThrowIfNull(getCurrentUpdate);

        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The capture IPC server requires Linux Unix-domain sockets.");
        }

        var fullPath = Path.GetFullPath(socketPath);
        var directory = Path.GetDirectoryName(fullPath)
                        ?? throw new ArgumentException("The IPC socket needs a parent directory.", nameof(socketPath));

        if (!Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
            File.SetUnixFileMode(
                directory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var directoryInfo = new DirectoryInfo(directory);
        if (directoryInfo.LinkTarget is not null)
        {
            throw new IOException($"The IPC directory must not be a symbolic link: {directory}");
        }

        var directoryMode = File.GetUnixFileMode(directory);
        const UnixFileMode nonOwnerPermissions =
            UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                                   | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        if ((directoryMode & nonOwnerPermissions) != 0)
        {
            throw new IOException(
                $"The IPC directory must be private (chmod 700): {directory}");
        }

        if (File.Exists(fullPath))
        {
            if (IsStaleUnixSocket(fullPath))
            {
                try
                {
                    File.Delete(fullPath);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                }
            }
            else
            {
                throw new IOException(
                    $"The IPC socket path already exists: {fullPath}. Remove the stale socket before restarting the helper.");
            }
        }

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        try
        {
            listener.Bind(new UnixDomainSocketEndPoint(fullPath));
            listener.Listen(8);
            var effectiveUid = UnixPeerCredentials.GetEffectiveUserId();
            var targetAuthorizedUid = authorizedClientUserId ?? UnixPeerCredentials.GetAuthorizedDesktopUserId();
            var socketMode = effectiveUid == targetAuthorizedUid
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite
                : UnixFileMode.UserRead | UnixFileMode.UserWrite
                  | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
                  | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
            File.SetUnixFileMode(fullPath, socketMode);
        }
        catch
        {
            listener.Dispose();
            try
            {
                File.Delete(fullPath);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
            }

            throw;
        }

        return new CaptureIpcServer(
            fullPath,
            getCurrentUpdate,
            publishInterval is { } interval && interval > TimeSpan.Zero
                ? interval
                : TimeSpan.FromSeconds(1),
            listener,
            authorizedClientUserId ?? UnixPeerCredentials.GetAuthorizedDesktopUserId(),
            handleCommand,
            getChangeVersion);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var cancellationRegistration = cancellationToken.Register(_listener.Dispose);
        var periodicPublisher = PublishPeriodicallyAsync(cancellationToken);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var socket = await _listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
                if (!IsAuthorized(socket))
                {
                    socket.Dispose();
                    continue;
                }

                var clientId = Interlocked.Increment(ref _clientId);
                var client = new ClientConnection(socket);
                _clients[clientId] = client;
                _ = ReadCommandsAsync(clientId, client, cancellationToken);
                await WriteToClientAsync(clientId, client, CreateCurrentMessage(), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            foreach (var client in _clients.Values)
            {
                client.Dispose();
            }

            try
            {
                await periodicPublisher.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    public async Task PublishCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _clients.IsEmpty)
        {
            return;
        }

        var message = CreateCurrentMessage();
        var writes = _clients
            .Select(x => WriteToClientAsync(x.Key, x.Value, message, cancellationToken))
            .ToArray();
        await Task.WhenAll(writes).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _listener.Dispose();

        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        try
        {
            File.Delete(_socketPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
        }

        return ValueTask.CompletedTask;
    }

    private static bool IsStaleUnixSocket(string socketPath)
    {
        try
        {
            using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            probe.Connect(new UnixDomainSocketEndPoint(socketPath));
            return false; // Active server is listening on this socket.
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            // ECONNREFUSED on a Unix domain socket path specifically indicates an orphaned socket
            // file with no listening process (regular files fail with ENOTSOCK / AccessDenied).
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool IsAuthorized(Socket socket)
    {
        try
        {
            return UnixPeerCredentials.Get(socket).UserId == _authorizedClientUserId;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private string CreateCurrentMessage()
    {
        return CaptureIpcProtocol.SerializeUpdate(
            Interlocked.Increment(ref _sequence),
            _getCurrentUpdate());
    }

    private async Task PublishPeriodicallyAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_publishInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_clients.IsEmpty)
            {
                continue;
            }

            if (_getChangeVersion is not null)
            {
                var version = _getChangeVersion();
                if (version == Interlocked.Read(ref _lastPeriodicVersion))
                {
                    continue;
                }

                Interlocked.Exchange(ref _lastPeriodicVersion, version);
            }

            await PublishCurrentAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ReadCommandsAsync(
        int clientId,
        ClientConnection client,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await client.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                CaptureIpcMessage message;
                try
                {
                    message = CaptureIpcProtocol.Deserialize(line);
                }
                catch (Exception ex) when (ex is InvalidDataException
                                               or System.Text.Json.JsonException
                                               or CaptureIpcVersionException)
                {
                    break;
                }

                if (message.Kind != CaptureIpcMessageKind.Command || message.Command is null)
                {
                    break;
                }

                var result = await ExecuteCommandIdempotentlyAsync(message.Command, cancellationToken)
                    .ConfigureAwait(false);
                var response = CaptureIpcProtocol.SerializeCommandResult(
                    Interlocked.Increment(ref _sequence),
                    result);
                if (!await client.WriteAsync(response, cancellationToken).ConfigureAwait(false))
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException
                                       or SocketException
                                       or ObjectDisposedException
                                       or OperationCanceledException)
        {
        }
        finally
        {
            _clients.TryRemove(clientId, out _);
            client.Dispose();
        }
    }

    private Task<CaptureSessionCommandResult> ExecuteCommandIdempotentlyAsync(
        CaptureSessionCommand command,
        CancellationToken cancellationToken)
    {
        if (command.CommandId == Guid.Empty)
        {
            return Task.FromResult(new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Rejected,
                "CommandId must not be empty."));
        }

        lock (_commandSync)
        {
            if (_commandResults.TryGetValue(command.CommandId, out var existing))
            {
                return existing;
            }

            TrimCommandCache();
            var result = ExecuteCommandAsync(command, cancellationToken);
            _commandResults.Add(command.CommandId, result);
            _commandResultOrder.Enqueue(command.CommandId);
            return result;
        }
    }

    private async Task<CaptureSessionCommandResult> ExecuteCommandAsync(
        CaptureSessionCommand command,
        CancellationToken cancellationToken)
    {
        if (_handleCommand is null)
        {
            return new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Rejected,
                "This capture helper does not accept lifecycle commands.");
        }

        try
        {
            return await _handleCommand(command, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Rejected,
                "Capture helper is shutting down.");
        }
        catch (Exception ex)
        {
            return new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Rejected,
                $"Capture command failed: {ex.Message}");
        }
    }

    private void TrimCommandCache()
    {
        while (_commandResults.Count >= CommandCacheLimit
               && _commandResultOrder.TryDequeue(out var commandId))
        {
            _commandResults.Remove(commandId);
        }
    }

    private async Task WriteToClientAsync(
        int clientId,
        ClientConnection client,
        string message,
        CancellationToken cancellationToken)
    {
        if (await client.WriteAsync(message, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        _clients.TryRemove(clientId, out _);
        client.Dispose();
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
        }

        public async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            return await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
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
}
