using System.Runtime;
using System.Runtime.InteropServices;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class LinuxNativeMemory
{
    [DllImport("libc", EntryPoint = "malloc_trim", ExactSpelling = true)]
    private static extern int NativeMallocTrim(nuint pad);

    public static void TryTrimNativeHeap()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            _ = NativeMallocTrim(0);
        }
        catch
        {
            // Ignore on non-glibc runtimes (e.g., musl) where malloc_trim is unavailable.
        }
    }

    public static void TrimLight()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);
        }
        catch
        {
            // Best-effort memory trim.
        }

        TryTrimNativeHeap();
    }

    public static void CompactManagedAndTrimNative()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
        catch
        {
            // Best-effort memory compaction.
        }

        TryTrimNativeHeap();
    }
}
