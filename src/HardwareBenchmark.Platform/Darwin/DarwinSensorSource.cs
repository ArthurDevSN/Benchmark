using System.Diagnostics;
using System.Runtime.Versioning;
using HardwareBenchmark.Application.Abstractions;

namespace HardwareBenchmark.Platform.Darwin;

/// <summary>
/// macOS real-time sensors: CPU load (host_processor_info), memory (host_statistics64), aggregate disk throughput
/// (IOBlockStorageDriver statistics), GPU utilization (IOAccelerator performance statistics) and battery charge.
/// Temperatures, power and fan speeds need the SMC or root and are not read. Not thread-safe (one sampling thread).
/// </summary>
[SupportedOSPlatform("macos")]
public sealed unsafe class DarwinSensorSource : ISensorSource
{
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<string> _diagnostics = [];
    private readonly int _cpuTotal = -1;
    private readonly int[] _cpuCores = [];
    private readonly ulong[] _previousTicks;
    private readonly int _memoryUsed;
    private readonly int _memoryLoad;
    private readonly int _diskRead = -1;
    private readonly int _diskWrite = -1;
    private readonly int[] _gpuUsage = [];
    private readonly int _battery = -1;
    private readonly long _pageSize;
    private readonly long _totalMemory;
    private bool _hasPreviousTicks;
    private long _previousDiskTimestamp;
    private (long Read, long Written) _previousDisk = (-1, -1);
    private bool _disposed;

    public DarwinSensorSource()
    {
        var processors = CpuTicks(default);
        if (processors > 0)
        {
            _cpuTotal = Add(new SensorDescriptor("cpu.usage", "CPU usage", SensorKind.CpuUsage, "%", "host_processor_info"));
            _cpuCores = Enumerable.Range(0, processors)
                .Select(i => Add(new SensorDescriptor($"cpu.core{i}.usage", $"CPU {i} usage", SensorKind.CpuCoreUsage, "%", "host_processor_info") { Index = i }))
                .ToArray();
        }
        else
        {
            _diagnostics.Add("CPU usage: host_processor_info failed.");
        }

        _previousTicks = new ulong[Math.Max(1, processors) * DarwinNative.CpuStateMax];
        _pageSize = DarwinNative.SysctlLong("hw.pagesize") ?? 4096;
        _totalMemory = DarwinNative.SysctlLong("hw.memsize") ?? 0;
        _memoryUsed = Add(new SensorDescriptor("memory.used", "Memory used", SensorKind.MemoryUsed, "GiB", "host_statistics64"));
        _memoryLoad = Add(new SensorDescriptor("memory.load", "Memory load", SensorKind.MemoryLoad, "%", "host_statistics64"));

        if (DiskBytes() is not null)
        {
            _diskRead = Add(new SensorDescriptor("disk.all.read", "All disks read", SensorKind.DiskRead, "MB/s", "IOBlockStorageDriver statistics") { Device = "All disks" });
            _diskWrite = Add(new SensorDescriptor("disk.all.write", "All disks write", SensorKind.DiskWrite, "MB/s", "IOBlockStorageDriver statistics") { Device = "All disks" });
        }

        var accelerators = new List<double>();
        GpuUtilization(accelerators);
        _gpuUsage = accelerators
            .Select((_, i) => Add(new SensorDescriptor($"gpu.{i}.usage", "GPU usage", SensorKind.GpuUsage, "%", "IOAccelerator PerformanceStatistics (Device Utilization %)") { Device = $"GPU {i}", Index = i }))
            .ToArray();
        if (_gpuUsage.Length == 0)
        {
            _diagnostics.Add("GPU usage: no IOAccelerator reports utilization statistics.");
        }

        if (BatteryCharge() is not null)
        {
            _battery = Add(new SensorDescriptor("battery.charge", "Battery charge", SensorKind.BatteryCharge, "%", "IOKit power sources") { Device = "Battery" });
        }

        _diagnostics.Add("Temperatures, CPU/GPU power and fan speeds: macOS exposes them only through the SMC or root-only tools (powermetrics); they are not read.");
        _diagnostics.Add("CPU frequency: not exposed by macOS public interfaces on Apple silicon.");
    }

    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    public IReadOnlyList<string> Diagnostics => _diagnostics;

    public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var count = _sensors.Count;
        if (values.Length < count)
        {
            throw new ArgumentException("The span must hold one value per sensor.", nameof(values));
        }

        if (!enabled.IsEmpty && enabled.Length < count)
        {
            throw new ArgumentException("The mask must hold one flag per sensor.", nameof(enabled));
        }

        values[..count].Fill(double.NaN);
        if (On(_cpuTotal, enabled) || AnyOn(_cpuCores, enabled))
        {
            CpuTicks(values);
        }

        if (On(_memoryUsed, enabled) || On(_memoryLoad, enabled))
        {
            if (DarwinNative.VmStatistics() is { } vm && _totalMemory > 0)
            {
                var used = ((long)vm.InternalPageCount - vm.PurgeableCount + vm.WireCount + vm.CompressorPageCount) * _pageSize;
                values[_memoryUsed] = used / (double)(1L << 30);
                values[_memoryLoad] = used * 100.0 / _totalMemory;
            }
        }

        if (On(_diskRead, enabled) || On(_diskWrite, enabled))
        {
            var now = Stopwatch.GetTimestamp();
            if (DiskBytes() is { } bytes)
            {
                if (_previousDisk.Read >= 0)
                {
                    var seconds = Stopwatch.GetElapsedTime(_previousDiskTimestamp, now).TotalSeconds;
                    if (seconds > 0)
                    {
                        values[_diskRead] = Math.Max(0, bytes.Read - _previousDisk.Read) / 1e6 / seconds;
                        values[_diskWrite] = Math.Max(0, bytes.Written - _previousDisk.Written) / 1e6 / seconds;
                    }
                }

                _previousDisk = bytes;
                _previousDiskTimestamp = now;
            }
        }

        if (AnyOn(_gpuUsage, enabled))
        {
            var utilization = new List<double>(_gpuUsage.Length);
            GpuUtilization(utilization);
            for (var i = 0; i < Math.Min(utilization.Count, _gpuUsage.Length); i++)
            {
                values[_gpuUsage[i]] = utilization[i];
            }
        }

        if (On(_battery, enabled) && BatteryCharge() is { } charge)
        {
            values[_battery] = charge;
        }

        if (!enabled.IsEmpty)
        {
            for (var i = 0; i < count; i++)
            {
                if (!enabled[i])
                {
                    values[i] = double.NaN;
                }
            }
        }
    }

    public void Dispose() => _disposed = true;

    private static bool On(int slot, ReadOnlySpan<bool> enabled) => slot >= 0 && (enabled.IsEmpty || enabled[slot]);

    private static bool AnyOn(int[] slots, ReadOnlySpan<bool> enabled)
    {
        foreach (var slot in slots)
        {
            if (On(slot, enabled))
            {
                return true;
            }
        }

        return false;
    }

    private int Add(SensorDescriptor descriptor)
    {
        _sensors.Add(descriptor);
        return _sensors.Count - 1;
    }

    /// <summary>Reads per-CPU ticks; writes usage into <paramref name="values"/> when given. Returns the CPU count.</summary>
    private int CpuTicks(Span<double> values)
    {
        uint processors;
        int* info;
        uint infoCount;
        if (DarwinNative.host_processor_info(DarwinNative.mach_host_self(), DarwinNative.ProcessorCpuLoadInfo, &processors, &info, &infoCount) != 0)
        {
            return 0;
        }

        try
        {
            if (values.IsEmpty || processors * DarwinNative.CpuStateMax > _previousTicks.Length)
            {
                return (int)processors;
            }

            ulong totalBusy = 0;
            ulong totalAll = 0;
            for (var cpu = 0; cpu < processors && cpu < _cpuCores.Length; cpu++)
            {
                ulong busy = 0;
                ulong all = 0;
                for (var state = 0; state < DarwinNative.CpuStateMax; state++)
                {
                    var index = (cpu * DarwinNative.CpuStateMax) + state;
                    var ticks = (uint)info[index];
                    var delta = unchecked(ticks - (uint)_previousTicks[index]); // 32-bit counters wrap
                    _previousTicks[index] = ticks;
                    all += delta;
                    if (state != 2)
                    {
                        busy += delta; // CPU_STATE_USER, SYSTEM, NICE; index 2 is CPU_STATE_IDLE
                    }
                }

                if (_hasPreviousTicks && all > 0)
                {
                    values[_cpuCores[cpu]] = Math.Clamp(busy * 100.0 / all, 0, 100);
                }

                totalBusy += busy;
                totalAll += all;
            }

            if (_hasPreviousTicks && totalAll > 0)
            {
                values[_cpuTotal] = Math.Clamp(totalBusy * 100.0 / totalAll, 0, 100);
            }

            _hasPreviousTicks = true;
            return (int)processors;
        }
        finally
        {
            DarwinNative.vm_deallocate(DarwinNative.MachTaskSelf, (nuint)info, infoCount * sizeof(int));
        }
    }

    private static (long Read, long Written)? DiskBytes()
    {
        uint iterator;
        if (DarwinIOKit.IOServiceGetMatchingServices(0, DarwinIOKit.IOServiceMatching("IOBlockStorageDriver"), &iterator) != 0)
        {
            return null;
        }

        long read = 0;
        long written = 0;
        var found = false;
        try
        {
            for (var driver = DarwinIOKit.IOIteratorNext(iterator); driver != 0; driver = DarwinIOKit.IOIteratorNext(iterator))
            {
                var statistics = DarwinIOKit.SearchProperty(driver, "Statistics", parents: false);
                if (statistics != 0)
                {
                    read += DarwinIOKit.ToInt64(DarwinIOKit.DictionaryValue(statistics, "Bytes (Read)")) ?? 0;
                    written += DarwinIOKit.ToInt64(DarwinIOKit.DictionaryValue(statistics, "Bytes (Write)")) ?? 0;
                    found = true;
                    DarwinIOKit.CFRelease(statistics);
                }

                DarwinIOKit.IOObjectRelease(driver);
            }
        }
        finally
        {
            DarwinIOKit.IOObjectRelease(iterator);
        }

        return found ? (read, written) : null;
    }

    private static void GpuUtilization(List<double> output)
    {
        uint iterator;
        if (DarwinIOKit.IOServiceGetMatchingServices(0, DarwinIOKit.IOServiceMatching("IOAccelerator"), &iterator) != 0)
        {
            return;
        }

        try
        {
            for (var accelerator = DarwinIOKit.IOIteratorNext(iterator); accelerator != 0; accelerator = DarwinIOKit.IOIteratorNext(iterator))
            {
                var statistics = DarwinIOKit.SearchProperty(accelerator, "PerformanceStatistics", parents: false);
                if (statistics != 0)
                {
                    if (DarwinIOKit.ToDouble(DarwinIOKit.DictionaryValue(statistics, "Device Utilization %")) is { } utilization)
                    {
                        output.Add(Math.Clamp(utilization, 0, 100));
                    }

                    DarwinIOKit.CFRelease(statistics);
                }

                DarwinIOKit.IOObjectRelease(accelerator);
            }
        }
        finally
        {
            DarwinIOKit.IOObjectRelease(iterator);
        }
    }

    private static double? BatteryCharge()
    {
        var blob = DarwinIOKit.IOPSCopyPowerSourcesInfo();
        if (blob == 0)
        {
            return null;
        }

        var list = DarwinIOKit.IOPSCopyPowerSourcesList(blob);
        try
        {
            for (nint i = 0; list != 0 && i < DarwinIOKit.CFArrayGetCount(list); i++)
            {
                var description = DarwinIOKit.IOPSGetPowerSourceDescription(blob, DarwinIOKit.CFArrayGetValueAtIndex(list, i));
                if (DarwinIOKit.ToManagedString(DarwinIOKit.DictionaryValue(description, "Type")) == "InternalBattery"
                    && DarwinIOKit.ToDouble(DarwinIOKit.DictionaryValue(description, "Current Capacity")) is { } current
                    && DarwinIOKit.ToDouble(DarwinIOKit.DictionaryValue(description, "Max Capacity")) is > 0 and var max)
                {
                    return current / max * 100;
                }
            }

            return null;
        }
        finally
        {
            if (list != 0)
            {
                DarwinIOKit.CFRelease(list);
            }

            DarwinIOKit.CFRelease(blob);
        }
    }
}
