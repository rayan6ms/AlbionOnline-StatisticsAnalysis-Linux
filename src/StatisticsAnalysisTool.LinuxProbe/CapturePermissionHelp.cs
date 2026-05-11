namespace StatisticsAnalysisTool.LinuxProbe;

internal static class CapturePermissionHelp
{
    public static void Print()
    {
        Console.WriteLine("Linux packet capture permission options:");
        Console.WriteLine();
        Console.WriteLine("Option 1: run the probe with sudo");
        Console.WriteLine("  scripts/linux-probe-live.sh 60 1 any");
        Console.WriteLine();
        Console.WriteLine("Avoid plain 'sudo dotnet run' after code changes unless you also restore again as your normal user.");
        Console.WriteLine();
        Console.WriteLine("Option 2: publish an apphost and grant capture capabilities to that binary");
        Console.WriteLine("  source scripts/linux-libpcap-env.sh");
        Console.WriteLine("  prepare_linux_libpcap_environment");
        Console.WriteLine("  dotnet publish src/StatisticsAnalysisTool.LinuxProbe -c Debug -r linux-x64 --self-contained true -p:UseAppHost=true");
        Console.WriteLine("  link_linux_libpcap_output src/StatisticsAnalysisTool.LinuxProbe/bin/Debug/net10.0/linux-x64/publish");
        Console.WriteLine("  sudo setcap cap_net_raw,cap_net_admin=ep src/StatisticsAnalysisTool.LinuxProbe/bin/Debug/net10.0/linux-x64/publish/StatisticsAnalysisTool.LinuxProbe");
        Console.WriteLine("  src/StatisticsAnalysisTool.LinuxProbe/bin/Debug/net10.0/linux-x64/publish/StatisticsAnalysisTool.LinuxProbe --albion-filter --device any --duration 60");
        Console.WriteLine();
        Console.WriteLine("To remove the capabilities later:");
        Console.WriteLine("  sudo setcap -r src/StatisticsAnalysisTool.LinuxProbe/bin/Debug/net10.0/linux-x64/publish/StatisticsAnalysisTool.LinuxProbe");
    }
}
