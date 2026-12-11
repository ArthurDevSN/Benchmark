using System.Runtime.InteropServices;

namespace HardwareBenchmark.Engine.Runtime;

/// <summary>
/// Pins the calling thread to one logical processor. Supported on Linux/Android (<c>sched_setaffinity</c>) and
/// Windows (<c>SetThreadAffinityMask</c>, first processor group only). macOS and iOS have no public affinity API,
/// so pinning is reported as unavailable there.
/// </summary>
public static partial class ThreadAffinity
{
    private static readonly Lazy<int[]> AllowedCpus = new(DetectAllowedCpus);

    public static bool IsSupported => OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() || OperatingSystem.IsWindows();

    /// <summary>Pins to the <paramref name="slot"/>-th processor allowed for this process (wraps around).</summary>
    public static bool TryPinCurrentThread(int slot)
    {
        try
        {
            var cpus = AllowedCpus.Value;
            if (cpus.Length == 0)
            {
                return false;
            }

            var cpu = cpus[slot % cpus.Length];
            if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            {
                return PinLinux(cpu);
            }

            if (OperatingSystem.IsWindows())
            {
                return cpu < 64 && NativeWindows.SetThreadAffinityMask(NativeWindows.GetCurrentThread(), (nuint)1 << cpu) != 0;
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return false;
    }

    private static unsafe bool PinLinux(int cpu)
    {
        if (cpu >= 1024)
        {
            return false;
        }

        var mask = stackalloc ulong[16];
        for (var i = 0; i < 16; i++)
        {
            mask[i] = 0;
        }

        mask[cpu / 64] = 1UL << (cpu % 64);
        return NativeLinux.SchedSetAffinity(0, 128, mask) == 0;
    }

    private static unsafe int[] DetectAllowedCpus()
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
        {
            try
            {
                // The main thread's mask (pid = process id) reflects how the process was started (taskset, cgroups);
                // the calling thread's own mask could already be narrowed.
                var mask = stackalloc ulong[16];
                if (NativeLinux.SchedGetAffinity(Environment.ProcessId, 128, mask) == 0)
                {
                    var list = new List<int>();
                    for (var cpu = 0; cpu < 1024; cpu++)
                    {
                        if ((mask[cpu / 64] & (1UL << (cpu % 64))) != 0)
                        {
                            list.Add(cpu);
                        }
                    }

                    return [.. list];
                }
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        return Enumerable.Range(0, Environment.ProcessorCount).ToArray();
    }

    private static unsafe partial class NativeLinux
    {
        [LibraryImport("libc", EntryPoint = "sched_setaffinity", SetLastError = true)]
        public static partial int SchedSetAffinity(int pid, nuint cpuSetSize, ulong* mask);

        [LibraryImport("libc", EntryPoint = "sched_getaffinity", SetLastError = true)]
        public static partial int SchedGetAffinity(int pid, nuint cpuSetSize, ulong* mask);
    }

    private static partial class NativeWindows
    {
        [LibraryImport("kernel32.dll")]
        public static partial nuint SetThreadAffinityMask(nint thread, nuint mask);

        [LibraryImport("kernel32.dll")]
        public static partial nint GetCurrentThread();
    }
}
