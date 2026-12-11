using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Platform.Common;

namespace HardwareBenchmark.Platform.Windows;

/// <summary>
/// Real-time sensors from Windows performance counters (PDH, English counter paths so the display language does not
/// matter), GlobalMemoryStatusEx, GetSystemPowerStatus and NVML. Each group has its own PDH query, so sensors that are
/// masked out are not collected at all. Not thread-safe (one sampling thread).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class WindowsSensorSource : ISensorSource
{
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<string> _diagnostics = [];
    private readonly List<Group> _groups = [];
    private readonly Nvml? _nvml;
    private bool _disposed;

    public WindowsSensorSource()
    {
        AddCpu();
        AddMemory();
        AddDisks();
        var adapters = WindowsGpus.Enumerate(_diagnostics);
        AddGpuCounters(adapters);
        if (adapters.Any(a => a.VendorId == 0x10de))
        {
            _nvml = Nvml.TryLoad();
            AddNvidia();
        }

        AddBattery();
        _diagnostics.Add("CPU temperature, CPU power and fan speeds: Windows has no documented user-mode interface for them; reading them needs a kernel driver, which this application does not install.");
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
        foreach (var group in _groups)
        {
            if (group.IsEnabled(enabled))
            {
                group.Read(values);
            }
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var group in _groups)
        {
            group.Dispose();
        }

        _nvml?.Dispose();
    }

    private int Add(SensorDescriptor descriptor)
    {
        _sensors.Add(descriptor);
        return _sensors.Count - 1;
    }

    private void AddCpu()
    {
        var query = PdhQuery.Open();
        var time = query?.Add(@"\Processor Information(*)\% Processor Time");
        var performance = query?.Add(@"\Processor Information(*)\% Processor Performance");
        var frequency = query?.Add(@"\Processor Information(*)\Processor Frequency");
        if (query is null || time is null || !query.Collect())
        {
            query?.Dispose();
            _diagnostics.Add("CPU usage: the Processor Information performance counters are not available (they may be disabled in the registry).");
            return;
        }

        // Instances are "group,core" plus "_Total" and per-group totals ("0,_Total").
        var instances = query.InstanceNames(time.Value)
            .Where(n => !n.Contains("_Total", StringComparison.Ordinal))
            .Select(n => (Name: n, Parts: n.Split(',')))
            .Where(x => x.Parts.Length == 2 && int.TryParse(x.Parts[0], CultureInfo.InvariantCulture, out _) && int.TryParse(x.Parts[1], CultureInfo.InvariantCulture, out _))
            .OrderBy(x => int.Parse(x.Parts[0], CultureInfo.InvariantCulture))
            .ThenBy(x => int.Parse(x.Parts[1], CultureInfo.InvariantCulture))
            .Select(x => x.Name)
            .ToArray();

        var total = Add(new SensorDescriptor("cpu.usage", "CPU usage", SensorKind.CpuUsage, "%", "PDH Processor Information"));
        var cores = instances.Select((name, i) => Add(new SensorDescriptor($"cpu.core{i}.usage", $"CPU {i} usage", SensorKind.CpuCoreUsage, "%", "PDH Processor Information") { Index = i })).ToArray();
        var hasFrequency = performance is not null && frequency is not null;
        var averageFrequency = hasFrequency
            ? Add(new SensorDescriptor("cpu.frequency", "CPU frequency (effective, average)", SensorKind.CpuFrequency, "MHz", "PDH Processor Information (% Processor Performance × Processor Frequency)"))
            : -1;
        var coreFrequencies = hasFrequency
            ? instances.Select((name, i) => Add(new SensorDescriptor($"cpu.core{i}.frequency", $"CPU {i} frequency (effective)", SensorKind.CpuCoreFrequency, "MHz", "PDH Processor Information") { Index = i })).ToArray()
            : [];
        _groups.Add(new CpuGroup(query, time.Value, performance, frequency, instances, total, cores, averageFrequency, coreFrequencies));
    }

    private void AddMemory()
    {
        var used = Add(new SensorDescriptor("memory.used", "Memory used", SensorKind.MemoryUsed, "GiB", "GlobalMemoryStatusEx"));
        var load = Add(new SensorDescriptor("memory.load", "Memory load", SensorKind.MemoryLoad, "%", "GlobalMemoryStatusEx"));
        _groups.Add(new MemoryGroup(used, load));
    }

    private void AddDisks()
    {
        var query = PdhQuery.Open();
        var read = query?.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        var write = query?.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        var idle = query?.Add(@"\PhysicalDisk(*)\% Idle Time");
        if (query is null || read is null || write is null || idle is null || !query.Collect())
        {
            query?.Dispose();
            _diagnostics.Add("Disk activity: the PhysicalDisk performance counters are not available (they may be disabled).");
            return;
        }

        // Instances are "<disk number> <volumes>" ("0 C:", "1 D: E:") plus "_Total".
        var disks = query.InstanceNames(read.Value)
            .Select(n => (Name: n, Number: DiskNumber(n)))
            .Where(x => x.Number >= 0)
            .OrderBy(x => x.Number)
            .ToArray();
        var numbers = disks.Select(d => d.Number).ToArray();
        int Slot(string id, string name, SensorKind kind, string unit, (string Name, int Number) disk) =>
            Add(new SensorDescriptor($"disk.{disk.Number}.{id}", $"Disk {disk.Name} {name}", kind, unit, "PDH PhysicalDisk") { Device = $"Disk {disk.Name}", Index = disk.Number });
        var readSlots = disks.Select(d => Slot("read", "read", SensorKind.DiskRead, "MB/s", d)).ToArray();
        var writeSlots = disks.Select(d => Slot("write", "write", SensorKind.DiskWrite, "MB/s", d)).ToArray();
        var activeSlots = disks.Select(d => Slot("active", "active time", SensorKind.DiskActive, "%", d)).ToArray();
        _groups.Add(new DiskGroup(query, read.Value, write.Value, idle.Value, numbers, readSlots, writeSlots, activeSlots));
    }

    private void AddGpuCounters(IReadOnlyList<WindowsGpus.Adapter> adapters)
    {
        if (adapters.Count == 0)
        {
            return;
        }

        var query = PdhQuery.Open();
        var engines = query?.Add(@"\GPU Engine(*)\Utilization Percentage");
        var memory = query?.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        if (query is null || engines is null || !query.Collect())
        {
            query?.Dispose();
            _diagnostics.Add("GPU usage: the GPU Engine performance counters are not available (Windows 10 1709 or later with a WDDM 2.x driver is required).");
            return;
        }

        var usage = new int[adapters.Count];
        var vram = new int[adapters.Count];
        for (var i = 0; i < adapters.Count; i++)
        {
            var name = adapters[i].Info.Name ?? $"GPU {i}";
            usage[i] = Add(new SensorDescriptor($"gpu.{i}.usage", "GPU usage", SensorKind.GpuUsage, "%", "PDH GPU Engine (busiest engine type)") { Device = name, Index = i });
            vram[i] = memory is null
                ? -1
                : Add(new SensorDescriptor($"gpu.{i}.vram", "GPU memory used", SensorKind.GpuMemoryUsed, "MiB", "PDH GPU Adapter Memory") { Device = name, Index = i });
        }

        _groups.Add(new GpuGroup(query, engines.Value, memory, adapters.Select(a => a.Luid).ToArray(), usage, vram));
    }

    private void AddNvidia()
    {
        if (_nvml is null)
        {
            _diagnostics.Add("NVIDIA GPU temperature, power and clock: NVML (nvml.dll from the NVIDIA driver) could not be loaded.");
            return;
        }

        var index = 0;
        foreach (var handle in _nvml.Devices())
        {
            var label = _nvml.Name(handle) ?? $"NVIDIA GPU {index}";
            int Slot(bool supported, string id, string name, SensorKind kind, string unit) =>
                supported ? Add(new SensorDescriptor($"nvml.{index}.{id}", name, kind, unit, "NVML") { Device = label }) : -1;
            _groups.Add(new NvmlGroup(
                _nvml,
                handle,
                Slot(_nvml.Temperature(handle) is not null, "temperature", "GPU temperature", SensorKind.GpuTemperature, "°C"),
                Slot(_nvml.PowerWatts(handle) is not null, "power", "GPU power", SensorKind.GpuPower, "W"),
                Slot(_nvml.GraphicsClockMHz(handle) is not null, "frequency", "GPU frequency", SensorKind.GpuFrequency, "MHz")));
            index++;
        }
    }

    private void AddBattery()
    {
        if (!WindowsNative.GetSystemPowerStatus(out var status) || (status.BatteryFlag & 128) != 0 || status.BatteryFlag == 255)
        {
            return;
        }

        var slot = Add(new SensorDescriptor("battery.charge", "Battery charge", SensorKind.BatteryCharge, "%", "GetSystemPowerStatus") { Device = "Battery" });
        _groups.Add(new BatteryGroup(slot));
    }

    private static int DiskNumber(string instance)
    {
        var space = instance.IndexOf(' ', StringComparison.Ordinal);
        var number = space < 0 ? instance : instance[..space];
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;
    }

    private static int DiskNumber(ReadOnlySpan<char> instance)
    {
        var value = 0;
        var digits = 0;
        foreach (var c in instance)
        {
            if (c is < '0' or > '9')
            {
                break;
            }

            value = (value * 10) + (c - '0');
            digits++;
        }

        return digits > 0 && (digits == instance.Length || instance[digits] == ' ') ? value : -1;
    }

    private static bool IsValid(in WindowsNative.PdhFmtCounterValue value) => value.CStatus is 0 or 1; // PDH_CSTATUS_VALID_DATA / NEW_DATA

    private abstract class Group : IDisposable
    {
        private readonly int[] _slots;

        protected Group(int[] slots)
        {
            _slots = slots;
        }

        public bool IsEnabled(ReadOnlySpan<bool> enabled)
        {
            if (enabled.IsEmpty)
            {
                return true;
            }

            foreach (var slot in _slots)
            {
                if (enabled[slot])
                {
                    return true;
                }
            }

            return false;
        }

        public abstract void Read(Span<double> values);

        public virtual void Dispose()
        {
        }
    }

    /// <summary>A PDH query and reusable buffers for counter arrays.</summary>
    private sealed class PdhQuery : IDisposable
    {
        private readonly Dictionary<nint, (nint Buffer, uint Size)> _buffers = [];
        private readonly Dictionary<nint, (nint Buffer, uint Size)> _rawBuffers = [];
        private nint _handle;

        private PdhQuery(nint handle)
        {
            _handle = handle;
        }

        public static PdhQuery? Open() =>
            WindowsNative.PdhOpenQuery(null, 0, out var handle) == 0 ? new PdhQuery(handle) : null;

        public nint? Add(string path) =>
            WindowsNative.PdhAddEnglishCounter(_handle, path, 0, out var counter) == 0 ? counter : null;

        public bool Collect() => WindowsNative.PdhCollectQueryData(_handle) == 0;

        /// <summary>Formatted values of a wildcard counter; valid until the next call for the same counter.</summary>
        public ReadOnlySpan<WindowsNative.PdhFmtCounterValueItem> Read(nint counter, uint format = WindowsNative.PdhFmtDouble)
        {
            var (buffer, size) = _buffers.GetValueOrDefault(counter);
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var required = size;
                var status = WindowsNative.PdhGetFormattedCounterArray(counter, format, ref required, out var count, (void*)buffer);
                if (status == 0)
                {
                    return new ReadOnlySpan<WindowsNative.PdhFmtCounterValueItem>((void*)buffer, (int)count);
                }

                if (status != WindowsNative.PdhMoreData || required <= size)
                {
                    return default;
                }

                // Instances come and go (GPU engine counters are per process): grow with some headroom.
                NativeMemory.Free((void*)buffer);
                size = required + (required / 2);
                buffer = (nint)NativeMemory.Alloc(size);
                _buffers[counter] = (buffer, size);
            }

            return default;
        }

        /// <summary>
        /// Raw values of a wildcard counter; valid until the next call for the same counter. Unlike formatted values,
        /// they exist after a single collection, and one instance that cannot be computed does not hide the others.
        /// </summary>
        public ReadOnlySpan<WindowsNative.PdhRawCounterItem> ReadRaw(nint counter)
        {
            var (buffer, size) = _rawBuffers.GetValueOrDefault(counter);
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var required = size;
                var status = WindowsNative.PdhGetRawCounterArray(counter, ref required, out var count, (void*)buffer);
                if (status == 0)
                {
                    return new ReadOnlySpan<WindowsNative.PdhRawCounterItem>((void*)buffer, (int)count);
                }

                if (status != WindowsNative.PdhMoreData || required <= size)
                {
                    return default;
                }

                NativeMemory.Free((void*)buffer);
                size = required + (required / 2);
                buffer = (nint)NativeMemory.Alloc(size);
                _rawBuffers[counter] = (buffer, size);
            }

            return default;
        }

        /// <summary>
        /// Instance names of a wildcard counter, from its raw values: a rate counter ("% Processor Time", "Disk Read
        /// Bytes/sec") has no formatted value before the second collection (PDH_CSTATUS_INVALID_DATA, no items), so
        /// the formatted array would list no instance right after the first collection.
        /// </summary>
        public List<string> InstanceNames(nint counter)
        {
            var names = new List<string>();
            foreach (var item in ReadRaw(counter))
            {
                names.Add(new string(item.Name));
            }

            return names;
        }

        public void Dispose()
        {
            if (_handle != 0)
            {
                WindowsNative.PdhCloseQuery(_handle);
                _handle = 0;
            }

            foreach (var (buffer, _) in _buffers.Values.Concat(_rawBuffers.Values))
            {
                NativeMemory.Free((void*)buffer);
            }

            _buffers.Clear();
            _rawBuffers.Clear();
        }
    }

    private sealed class CpuGroup : Group
    {
        private readonly PdhQuery _query;
        private readonly nint _time;
        private readonly nint? _performance;
        private readonly nint? _frequency;
        private readonly string[] _instances;
        private readonly int _total;
        private readonly int[] _cores;
        private readonly int _averageFrequency;
        private readonly int[] _coreFrequencies;
        private readonly double[] _performanceByCore;

        // Raw "% Processor Time" values of the previous collection: one slot per core, then "_Total".
        private readonly long[] _idle;
        private readonly long[] _timeBase;
        private readonly bool[] _hasPrevious;
        private double _totalPerformance = double.NaN;

        public CpuGroup(PdhQuery query, nint time, nint? performance, nint? frequency, string[] instances, int total, int[] cores, int averageFrequency, int[] coreFrequencies)
            : base([total, .. cores, .. averageFrequency >= 0 ? [averageFrequency] : Array.Empty<int>(), .. coreFrequencies])
        {
            _query = query;
            _time = time;
            _performance = performance;
            _frequency = frequency;
            _instances = instances;
            _total = total;
            _cores = cores;
            _averageFrequency = averageFrequency;
            _coreFrequencies = coreFrequencies;
            _performanceByCore = new double[instances.Length];
            _idle = new long[instances.Length + 1];
            _timeBase = new long[instances.Length + 1];
            _hasPrevious = new bool[instances.Length + 1];

            // The collection made while the sensors were set up is the reference of the first sample.
            ReadUsage(default);
        }

        public override void Read(Span<double> values)
        {
            if (!_query.Collect())
            {
                return;
            }

            ReadUsage(values);
            if (_performance is not { } performance || _frequency is not { } frequency || _averageFrequency < 0)
            {
                return;
            }

            // Effective frequency = nominal frequency × % Processor Performance (the method Task Manager uses).
            Array.Fill(_performanceByCore, double.NaN);
            _totalPerformance = double.NaN;
            foreach (var item in _query.Read(performance, WindowsNative.PdhFmtDouble | WindowsNative.PdhFmtNoCap100))
            {
                if (!IsValid(item.Value))
                {
                    continue;
                }

                var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name);
                if (name.SequenceEqual("_Total"))
                {
                    _totalPerformance = item.Value.DoubleValue;
                }
                else if (IndexOf(name) is var index and >= 0)
                {
                    _performanceByCore[index] = item.Value.DoubleValue;
                }
            }

            foreach (var item in _query.Read(frequency))
            {
                if (!IsValid(item.Value) || item.Value.DoubleValue <= 0)
                {
                    continue;
                }

                var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name);
                if (name.SequenceEqual("_Total"))
                {
                    values[_averageFrequency] = item.Value.DoubleValue * _totalPerformance / 100;
                }
                else if (IndexOf(name) is var index and >= 0)
                {
                    values[_coreFrequencies[index]] = item.Value.DoubleValue * _performanceByCore[index] / 100;
                }
            }
        }

        /// <summary>
        /// Usage of each core and of "_Total", computed from the raw values (<see cref="ProcessorTime"/>): a value PDH
        /// rejects for one instance neither hides the others nor leaves a gap.
        /// </summary>
        private void ReadUsage(Span<double> values)
        {
            foreach (var item in _query.ReadRaw(_time))
            {
                if (item.Value.CStatus is not (0 or 1)) // PDH_CSTATUS_VALID_DATA / NEW_DATA
                {
                    continue;
                }

                var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name);
                var slot = name.SequenceEqual("_Total") ? _instances.Length : IndexOf(name);
                if (slot < 0)
                {
                    continue;
                }

                if (_hasPrevious[slot])
                {
                    if (ProcessorTime.Percent(_idle[slot], _timeBase[slot], item.Value.FirstValue, item.Value.SecondValue) is not { } usage)
                    {
                        continue; // the time base did not advance: keep the older reference
                    }

                    values[slot == _instances.Length ? _total : _cores[slot]] = usage;
                }

                _idle[slot] = item.Value.FirstValue;
                _timeBase[slot] = item.Value.SecondValue;
                _hasPrevious[slot] = true;
            }
        }

        private int IndexOf(ReadOnlySpan<char> name)
        {
            for (var i = 0; i < _instances.Length; i++)
            {
                if (name.SequenceEqual(_instances[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        public override void Dispose() => _query.Dispose();
    }

    private sealed class MemoryGroup : Group
    {
        private readonly int _used;
        private readonly int _load;

        public MemoryGroup(int used, int load)
            : base([used, load])
        {
            _used = used;
            _load = load;
        }

        public override void Read(Span<double> values)
        {
            var status = new WindowsNative.MemoryStatusEx { Length = (uint)sizeof(WindowsNative.MemoryStatusEx) };
            if (WindowsNative.GlobalMemoryStatusEx(ref status) && status.TotalPhys > 0)
            {
                var used = status.TotalPhys - status.AvailPhys;
                values[_used] = used / (double)(1L << 30);
                values[_load] = used * 100.0 / status.TotalPhys;
            }
        }
    }

    private sealed class DiskGroup : Group
    {
        private readonly PdhQuery _query;
        private readonly nint _read;
        private readonly nint _write;
        private readonly nint _idle;
        private readonly int[] _numbers;
        private readonly int[] _readSlots;
        private readonly int[] _writeSlots;
        private readonly int[] _activeSlots;

        public DiskGroup(PdhQuery query, nint read, nint write, nint idle, int[] numbers, int[] readSlots, int[] writeSlots, int[] activeSlots)
            : base([.. readSlots, .. writeSlots, .. activeSlots])
        {
            _query = query;
            _read = read;
            _write = write;
            _idle = idle;
            _numbers = numbers;
            _readSlots = readSlots;
            _writeSlots = writeSlots;
            _activeSlots = activeSlots;
        }

        public override void Read(Span<double> values)
        {
            if (!_query.Collect())
            {
                return;
            }

            Fill(values, _query.Read(_read), _readSlots, 1e-6);
            Fill(values, _query.Read(_write), _writeSlots, 1e-6);
            foreach (var item in _query.Read(_idle))
            {
                if (IsValid(item.Value) && IndexOf(DiskNumber(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name))) is var index and >= 0)
                {
                    values[_activeSlots[index]] = Math.Clamp(100 - item.Value.DoubleValue, 0, 100);
                }
            }
        }

        private void Fill(Span<double> values, ReadOnlySpan<WindowsNative.PdhFmtCounterValueItem> items, int[] slots, double scale)
        {
            foreach (var item in items)
            {
                if (IsValid(item.Value) && IndexOf(DiskNumber(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name))) is var index and >= 0)
                {
                    values[slots[index]] = Math.Max(0, item.Value.DoubleValue * scale);
                }
            }
        }

        private int IndexOf(int number) => number < 0 ? -1 : Array.IndexOf(_numbers, number);

        public override void Dispose() => _query.Dispose();
    }

    /// <summary>
    /// Adapter usage = busiest engine type, each type summed over its per-process instances (the method Task Manager
    /// uses). Instance names look like "pid_1234_luid_0x00000000_0x0000D1F4_phys_0_eng_0_engtype_3D".
    /// </summary>
    private sealed class GpuGroup : Group
    {
        private const int MaxEngineTypes = 32;

        private readonly PdhQuery _query;
        private readonly nint _engines;
        private readonly nint? _memory;
        private readonly long[] _luids;
        private readonly int[] _usageSlots;
        private readonly int[] _memorySlots;
        private readonly List<string> _engineTypes = [];
        private readonly double[] _sums;

        public GpuGroup(PdhQuery query, nint engines, nint? memory, long[] luids, int[] usageSlots, int[] memorySlots)
            : base([.. usageSlots, .. memorySlots.Where(s => s >= 0)])
        {
            _query = query;
            _engines = engines;
            _memory = memory;
            _luids = luids;
            _usageSlots = usageSlots;
            _memorySlots = memorySlots;
            _sums = new double[luids.Length * MaxEngineTypes];
        }

        public override void Read(Span<double> values)
        {
            if (!_query.Collect())
            {
                return;
            }

            Array.Clear(_sums);
            foreach (var item in _query.Read(_engines))
            {
                if (!IsValid(item.Value))
                {
                    continue;
                }

                var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name);
                var adapter = AdapterIndex(name);
                var typeStart = name.IndexOf("engtype_");
                if (adapter < 0 || typeStart < 0)
                {
                    continue;
                }

                var type = EngineTypeIndex(name[(typeStart + "engtype_".Length)..]);
                if (type >= 0)
                {
                    _sums[(adapter * MaxEngineTypes) + type] += item.Value.DoubleValue;
                }
            }

            for (var adapter = 0; adapter < _luids.Length; adapter++)
            {
                var busiest = 0.0;
                for (var type = 0; type < _engineTypes.Count; type++)
                {
                    busiest = Math.Max(busiest, _sums[(adapter * MaxEngineTypes) + type]);
                }

                values[_usageSlots[adapter]] = Math.Min(100, busiest);
            }

            if (_memory is { } memory)
            {
                foreach (var item in _query.Read(memory))
                {
                    if (IsValid(item.Value) && AdapterIndex(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item.Name)) is var adapter and >= 0 && _memorySlots[adapter] >= 0)
                    {
                        values[_memorySlots[adapter]] = item.Value.DoubleValue / (1 << 20);
                    }
                }
            }
        }

        private int AdapterIndex(ReadOnlySpan<char> name)
        {
            var start = name.IndexOf("luid_0x");
            if (start < 0 || name.Length < start + 23)
            {
                return -1;
            }

            var luid = name.Slice(start + 5, 21); // 0xHHHHHHHH_0xLLLLLLLL
            if (!uint.TryParse(luid.Slice(2, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var high)
                || !uint.TryParse(luid.Slice(13, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var low))
            {
                return -1;
            }

            var value = ((long)high << 32) | low;
            return Array.IndexOf(_luids, value);
        }

        private int EngineTypeIndex(ReadOnlySpan<char> type)
        {
            for (var i = 0; i < _engineTypes.Count; i++)
            {
                if (type.SequenceEqual(_engineTypes[i]))
                {
                    return i;
                }
            }

            if (_engineTypes.Count == MaxEngineTypes)
            {
                return -1;
            }

            _engineTypes.Add(type.ToString()); // once per engine type
            return _engineTypes.Count - 1;
        }

        public override void Dispose() => _query.Dispose();
    }

    private sealed class NvmlGroup : Group
    {
        private readonly Nvml _nvml;
        private readonly nint _device;
        private readonly int _temperature;
        private readonly int _power;
        private readonly int _clock;

        public NvmlGroup(Nvml nvml, nint device, int temperature, int power, int clock)
            : base(new[] { temperature, power, clock }.Where(s => s >= 0).ToArray())
        {
            _nvml = nvml;
            _device = device;
            _temperature = temperature;
            _power = power;
            _clock = clock;
        }

        public override void Read(Span<double> values)
        {
            if (_temperature >= 0 && _nvml.Temperature(_device) is { } temperature)
            {
                values[_temperature] = temperature;
            }

            if (_power >= 0 && _nvml.PowerWatts(_device) is { } power)
            {
                values[_power] = power;
            }

            if (_clock >= 0 && _nvml.GraphicsClockMHz(_device) is { } clock)
            {
                values[_clock] = clock;
            }
        }
    }

    private sealed class BatteryGroup : Group
    {
        private readonly int _slot;

        public BatteryGroup(int slot)
            : base([slot])
        {
            _slot = slot;
        }

        public override void Read(Span<double> values)
        {
            if (WindowsNative.GetSystemPowerStatus(out var status) && status.BatteryLifePercent <= 100)
            {
                values[_slot] = status.BatteryLifePercent;
            }
        }
    }
}
