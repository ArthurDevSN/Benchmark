using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBenchmark.Platform.Common;

/// <summary>
/// NVIDIA Management Library (public API shipped with the NVIDIA driver on Windows and Linux). Loaded dynamically:
/// when the driver is absent the library is simply unavailable. No administrator rights are needed for the
/// read-only queries used here.
/// </summary>
internal sealed unsafe class Nvml : IDisposable
{
    private const int Success = 0;

    private readonly nint _library;
    private readonly delegate* unmanaged<int> _shutdown;
    private readonly delegate* unmanaged<uint*, int> _getCount;
    private readonly delegate* unmanaged<uint, nint*, int> _getHandle;
    private readonly delegate* unmanaged<nint, byte*, uint, int> _getName;
    private readonly delegate* unmanaged<nint, MemoryInfo*, int> _getMemory;
    private readonly delegate* unmanaged<nint, int, uint*, int> _getTemperature;
    private readonly delegate* unmanaged<nint, uint*, int> _getPower;
    private readonly delegate* unmanaged<nint, UtilizationRates*, int> _getUtilization;
    private readonly delegate* unmanaged<nint, int, uint*, int> _getClock;
    private readonly delegate* unmanaged<byte*, uint, int> _getDriverVersion;
    private readonly delegate* unmanaged<nint, PciInfo*, int> _getPciInfo;
    private bool _disposed;

    private Nvml(nint library)
    {
        _library = library;
        _shutdown = (delegate* unmanaged<int>)Export("nvmlShutdown");
        _getCount = (delegate* unmanaged<uint*, int>)Export("nvmlDeviceGetCount_v2");
        _getHandle = (delegate* unmanaged<uint, nint*, int>)Export("nvmlDeviceGetHandleByIndex_v2");
        _getName = (delegate* unmanaged<nint, byte*, uint, int>)Export("nvmlDeviceGetName");
        _getMemory = (delegate* unmanaged<nint, MemoryInfo*, int>)Export("nvmlDeviceGetMemoryInfo");
        _getTemperature = (delegate* unmanaged<nint, int, uint*, int>)Export("nvmlDeviceGetTemperature");
        _getPower = (delegate* unmanaged<nint, uint*, int>)Export("nvmlDeviceGetPowerUsage");
        _getUtilization = (delegate* unmanaged<nint, UtilizationRates*, int>)Export("nvmlDeviceGetUtilizationRates");
        _getClock = (delegate* unmanaged<nint, int, uint*, int>)Export("nvmlDeviceGetClockInfo");
        _getDriverVersion = (delegate* unmanaged<byte*, uint, int>)Export("nvmlSystemGetDriverVersion");
        _getPciInfo = NativeLibrary.TryGetExport(library, "nvmlDeviceGetPciInfo_v3", out var pci)
            ? (delegate* unmanaged<nint, PciInfo*, int>)pci
            : null;
    }

    /// <summary>Loads and initializes NVML, or returns null when no NVIDIA driver is installed.</summary>
    public static Nvml? TryLoad()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? ["nvml.dll", Path.Combine(Environment.SystemDirectory, "nvml.dll")]
            : OperatingSystem.IsLinux() ? ["libnvidia-ml.so.1", "libnvidia-ml.so"] : [];
        foreach (var candidate in candidates)
        {
            if (!NativeLibrary.TryLoad(candidate, out var library))
            {
                continue;
            }

            if (!NativeLibrary.TryGetExport(library, "nvmlInit_v2", out var init)
                || ((delegate* unmanaged<int>)init)() != Success)
            {
                NativeLibrary.Free(library);
                continue;
            }

            try
            {
                return new Nvml(library);
            }
            catch (EntryPointNotFoundException)
            {
                NativeLibrary.Free(library);
            }
        }

        return null;
    }

    public IReadOnlyList<nint> Devices()
    {
        uint count;
        if (_getCount(&count) != Success)
        {
            return [];
        }

        var devices = new List<nint>((int)count);
        for (uint i = 0; i < count; i++)
        {
            nint handle;
            if (_getHandle(i, &handle) == Success)
            {
                devices.Add(handle);
            }
        }

        return devices;
    }

    public string? DriverVersion()
    {
        var buffer = stackalloc byte[96];
        return _getDriverVersion(buffer, 96) == Success ? Utf8(buffer, 96) : null;
    }

    public string? Name(nint device)
    {
        var buffer = stackalloc byte[96];
        return _getName(device, buffer, 96) == Success ? Utf8(buffer, 96) : null;
    }

    public (ulong Total, ulong Used)? Memory(nint device)
    {
        MemoryInfo info;
        return _getMemory(device, &info) == Success ? (info.Total, info.Used) : null;
    }

    /// <summary>Core temperature in °C.</summary>
    public double? Temperature(nint device)
    {
        uint value;
        return _getTemperature(device, 0, &value) == Success ? value : null;
    }

    public double? PowerWatts(nint device)
    {
        uint milliwatts;
        return _getPower(device, &milliwatts) == Success ? milliwatts / 1000.0 : null;
    }

    /// <summary>GPU busy percentage over the driver's last sample period.</summary>
    public double? Utilization(nint device)
    {
        UtilizationRates value;
        return _getUtilization(device, &value) == Success ? value.Gpu : null;
    }

    public double? GraphicsClockMHz(nint device)
    {
        uint value;
        return _getClock(device, 0, &value) == Success ? value : null;
    }

    /// <summary>PCI location (domain, bus, device) used to match NVML devices with OS device entries.</summary>
    public (uint Domain, uint Bus, uint Device)? PciLocation(nint device)
    {
        if (_getPciInfo == null)
        {
            return null;
        }

        PciInfo info;
        return _getPciInfo(device, &info) == Success ? (info.Domain, info.Bus, info.Device) : null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdown();
        NativeLibrary.Free(_library);
    }

    private nint Export(string name) =>
        NativeLibrary.TryGetExport(_library, name, out var address) ? address : throw new EntryPointNotFoundException(name);

    private static string Utf8(byte* buffer, int length)
    {
        var span = new ReadOnlySpan<byte>(buffer, length);
        var end = span.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end >= 0 ? span[..end] : span).Trim();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    /// <summary>nvmlPciInfo_t (nvml.h): busIdLegacy[16], domain, bus, device, pciDeviceId, pciSubSystemId, busId[32].</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PciInfo
    {
        public fixed byte BusIdLegacy[16];
        public uint Domain;
        public uint Bus;
        public uint Device;
        public uint PciDeviceId;
        public uint PciSubSystemId;
        public fixed byte BusId[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UtilizationRates
    {
        public uint Gpu;
        public uint Memory;
    }
}
