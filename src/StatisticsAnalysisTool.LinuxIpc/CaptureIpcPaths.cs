namespace StatisticsAnalysisTool.LinuxIpc;

public static class CaptureIpcPaths
{
    public const string SocketFileName = "capture-v2.sock";

    public static string GetDefaultSocketPath()
    {
        var runtimeDirectory = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(runtimeDirectory))
        {
            return Path.Combine(runtimeDirectory, "albion-statistics-analysis", SocketFileName);
        }

        return Path.Combine(
            Path.GetTempPath(),
            $"albion-statistics-analysis-{Environment.UserName}",
            SocketFileName);
    }
}
