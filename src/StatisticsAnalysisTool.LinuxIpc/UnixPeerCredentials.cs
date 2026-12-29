using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace StatisticsAnalysisTool.LinuxIpc;

internal readonly record struct UnixPeerCredentials(int ProcessId, uint UserId, uint GroupId)
{
    private const int SolSocket = 1;
    private const int SoPeerCred = 17;

    public static UnixPeerCredentials Get(Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("Unix peer credentials require Linux.");
        }

        var credentials = new NativeCredentials();
        var length = (uint) Marshal.SizeOf<NativeCredentials>();
        var result = GetSocketOption(
            socket.Handle,
            SolSocket,
            SoPeerCred,
            ref credentials,
            ref length);
        if (result != 0)
        {
            throw new SocketException(Marshal.GetLastPInvokeError());
        }

        return new UnixPeerCredentials(
            credentials.ProcessId,
            credentials.UserId,
            credentials.GroupId);
    }

    public static uint GetEffectiveUserId()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("Unix user identity requires Linux.");
        }

        return GetEffectiveUserIdNative();
    }

    public static uint GetAuthorizedDesktopUserId()
    {
        var effectiveUserId = GetEffectiveUserId();
        if (effectiveUserId == 0)
        {
            var sudoUserId = Environment.GetEnvironmentVariable("SUDO_UID");
            if (uint.TryParse(sudoUserId, out var parsed))
            {
                return parsed;
            }
        }

        return effectiveUserId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredentials
    {
        public int ProcessId;
        public uint UserId;
        public uint GroupId;
    }

    [DllImport("libc", EntryPoint = "getsockopt", SetLastError = true)]
    private static extern int GetSocketOption(
        nint socket,
        int level,
        int optionName,
        ref NativeCredentials optionValue,
        ref uint optionLength);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserIdNative();
}
