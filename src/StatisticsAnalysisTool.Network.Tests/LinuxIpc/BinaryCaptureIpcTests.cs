using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxIpc;

[TestFixture]
public sealed class BinaryCaptureIpcTests
{
    [Test]
    public async Task CaptureIpcClient_AutoDetectsBinarySatp_DecodesUdpInProcess_AndHandlesCommands()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Ignore("Unix domain socket tests require Linux.");
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"sat-satp-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(tempDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        var socketPath = Path.Combine(tempDir, "capture-v2.sock");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        listener.Listen(4);

        var serverTask = Task.Run(async () =>
        {
            using var serverSock = await listener.AcceptAsync(cts.Token);
            await using var stream = new NetworkStream(serverSock, ownsSocket: false);

            // Send SATP magic + Ready status
            await stream.WriteAsync("SATP"u8.ToArray(), cts.Token);
            await WriteFrameAsync(stream, 0x01, [0, .. Encoding.UTF8.GetBytes("Capture helper is ready.")], cts.Token);

            // Read StartCapture command (5 byte hdr + 16 byte guid + 1 byte kind = 22 bytes)
            var cmdBuf = new byte[22];
            await ReadExactAsync(stream, cmdBuf, cts.Token);
            cmdBuf[0].Should().Be(0x10);
            BinaryPrimitives.ReadUInt32LittleEndian(cmdBuf.AsSpan(1, 4)).Should().Be(17);
            var cmdId = cmdBuf[5..21];
            cmdBuf[21].Should().Be(1); // StartCapture

            // Respond with Capturing status + CommandResult Completed
            await WriteFrameAsync(stream, 0x01, [2, .. Encoding.UTF8.GetBytes("Capturing on any.")], cts.Token);
            await WriteFrameAsync(stream, 0x03, [.. cmdId, 0, .. Encoding.UTF8.GetBytes("Capture started.")], cts.Token);

            // Send raw UDP packet frames from Albion America IP (5.188.125.15:5056) to satisfy server-detection confirmation
            var udpPayload = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            var pktPayload = new byte[17 + udpPayload.Length];
            pktPayload[8] = 4; // IPv4
            pktPayload[9] = 5;
            pktPayload[10] = 188;
            pktPayload[11] = 125;
            pktPayload[12] = 15;
            BinaryPrimitives.WriteUInt16LittleEndian(pktPayload.AsSpan(13, 2), 5056);
            BinaryPrimitives.WriteUInt16LittleEndian(pktPayload.AsSpan(15, 2), 45000);
            udpPayload.CopyTo(pktPayload.AsSpan(17));
            var baseMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            BinaryPrimitives.WriteInt64LittleEndian(pktPayload.AsSpan(0, 8), baseMs);
            await WriteFrameAsync(stream, 0x02, pktPayload, cts.Token);
            BinaryPrimitives.WriteInt64LittleEndian(pktPayload.AsSpan(0, 8), baseMs + 6_000);
            await WriteFrameAsync(stream, 0x02, pktPayload, cts.Token);

            // Keep open briefly for StopCapture
            var stopBuf = new byte[22];
            await ReadExactAsync(stream, stopBuf, cts.Token);
            stopBuf[21].Should().Be(2); // StopCapture
            await WriteFrameAsync(stream, 0x01, [3, .. Encoding.UTF8.GetBytes("Capture stopped.")], cts.Token);
            await WriteFrameAsync(stream, 0x03, [.. stopBuf[5..21], 0, .. Encoding.UTF8.GetBytes("Capture stopped.")], cts.Token);
        }, cts.Token);

        try
        {
            var client = new CaptureIpcClient(socketPath, reconnectDelay: TimeSpan.FromMilliseconds(50));
            var updates = new List<TrackingSessionUpdate>();
            var readyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var capturingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stoppedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var readTask = Task.Run(async () =>
            {
                await foreach (var update in client.ReadAllAsync(cts.Token))
                {
                    updates.Add(update);
                    if (update.Status == TrackingSessionStatus.Ready) readyTcs.TrySetResult();
                    if (update.Status == TrackingSessionStatus.Capturing) capturingTcs.TrySetResult();
                    if (update.Status == TrackingSessionStatus.Stopped) stoppedTcs.TrySetResult();
                }
            }, cts.Token);

            await readyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Local in-process Damage Meter command should succeed with zero socket round-trip
            var dmConfig = new CaptureSessionCommand(Guid.NewGuid(), CaptureSessionCommandKind.ConfigureDamageMeterRecovery)
            {
                DamageMeterConfiguration = new DamageMeterRecoveryConfiguration(
                    Guid.NewGuid(),
                    new TrackingDamageMeterPolicy(true, false, false, false, false))
            };
            var dmResult = await client.SendAsync(dmConfig, cts.Token);
            dmResult.Succeeded.Should().BeTrue();

            var startResult = await client.SendAsync(CaptureSessionCommandKind.StartCapture, cts.Token);
            startResult.Succeeded.Should().BeTrue();
            await capturingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Wait briefly for packet to be ingested by in-process decoder
            await Task.Delay(150, cts.Token);

            var stopResult = await client.SendAsync(CaptureSessionCommandKind.StopCapture, cts.Token);
            stopResult.Succeeded.Should().BeTrue();
            await stoppedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var finalUpdate = updates.Last(u => u.Snapshot is not null);
            finalUpdate.SupportsLifecycleCommands.Should().BeTrue();
            finalUpdate.SupportsDamageMeterRecoveryCommands.Should().BeTrue();
            finalUpdate.Snapshot!.DetectedServer.Should().Be(AlbionServerLocation.America);
            finalUpdate.Snapshot.Capture!.UdpPackets.Should().BeGreaterThanOrEqualTo(1);

            await cts.CancelAsync();
            await serverTask;
            await readTask;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task CaptureIpcClient_ConnectsToRealRustCaptureHelper_HandshakeAndCommandsSucceed()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Ignore("Unix domain socket tests require Linux.");
        }

        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var rustBinary = Path.Combine(repoRoot, "src", "albion-capture-helper", "target", "release", "albion-capture-helper");
        if (!File.Exists(rustBinary))
        {
            Assert.Ignore($"Rust capture helper binary not built at {rustBinary}");
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"sat-rust-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(tempDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        var socketPath = Path.Combine(tempDir, "capture-v2.sock");

        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo(rustBinary)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add("--ipc-service");
        process.StartInfo.ArgumentList.Add("--albion-filter");
        process.StartInfo.ArgumentList.Add("--device");
        process.StartInfo.ArgumentList.Add("any");
        process.StartInfo.ArgumentList.Add("--ipc-socket");
        process.StartInfo.ArgumentList.Add(socketPath);
        process.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            // Wait for socket to appear
            while (!File.Exists(socketPath) && !cts.IsCancellationRequested)
            {
                await Task.Delay(25, cts.Token);
            }

            File.Exists(socketPath).Should().BeTrue("Rust helper should bind Unix socket");

            var client = new CaptureIpcClient(socketPath, reconnectDelay: TimeSpan.FromMilliseconds(50));
            var initialStatusTcs = new TaskCompletionSource<TrackingSessionUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);

            var readTask = Task.Run(async () =>
            {
                await foreach (var update in client.ReadAllAsync(cts.Token))
                {
                    if (update.Status is TrackingSessionStatus.Capturing or TrackingSessionStatus.PermissionDenied)
                    {
                        initialStatusTcs.TrySetResult(update);
                    }
                }
            }, cts.Token);

            var initialUpdate = await initialStatusTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            initialUpdate.Status.Should().BeOneOf(
                TrackingSessionStatus.Capturing,
                TrackingSessionStatus.PermissionDenied);
            initialUpdate.SupportsLifecycleCommands.Should().BeTrue();
            initialUpdate.SupportsDamageMeterRecoveryCommands.Should().BeTrue();

            var stopResult = await client.SendAsync(CaptureSessionCommandKind.StopCapture, cts.Token);
            stopResult.Succeeded.Should().BeTrue();

            await cts.CancelAsync();
            await readTask;
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(2000);
                }
            }
            catch
            {
            }

            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static async Task WriteFrameAsync(Stream stream, byte msgType, byte[] payload, CancellationToken ct)
    {
        var header = new byte[5];
        header[0] = msgType;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(1, 4), (uint)payload.Length);
        await stream.WriteAsync(header, ct);
        if (payload.Length > 0)
        {
            await stream.WriteAsync(payload, ct);
        }
        await stream.FlushAsync(ct);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(offset), ct);
            if (n == 0) throw new EndOfStreamException();
            offset += n;
        }
    }
}
