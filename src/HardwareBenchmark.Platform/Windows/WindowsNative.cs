using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace HardwareBenchmark.Platform.Windows;

/// <summary>Documented Win32 APIs used by the Windows provider (kernel32, powrprof, user32, pdh).</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsNative
{
    public const int RelationProcessorCore = 0;
    public const int RelationCache = 2;
    public const int RelationProcessorPackage = 3;
    public const int RelationAll = 0xffff;

    public const int ProcessorInformation = 11;

    public const uint IoctlStorageQueryProperty = 0x002D1400;
    public const uint IoctlVolumeGetVolumeDiskExtents = 0x00560000;
    public const uint IoctlDiskGetDriveGeometryEx = 0x000700A0;
    public const int StorageDeviceProperty = 0;
    public const int StorageDeviceSeekPenaltyProperty = 7;

    public const uint FileShareReadWrite = 0x1 | 0x2;
    public const uint OpenExisting = 3;

    public const int EnumCurrentSettings = -1;
    public const uint DisplayDeviceAttachedToDesktop = 0x1;
    public const uint DisplayDevicePrimaryDevice = 0x4;

    public const uint PdhFmtDouble = 0x00000200;
    public const uint PdhFmtNoCap100 = 0x00008000;
    public const uint PdhMoreData = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemPowerStatus
    {
        /// <summary>0 offline, 1 online, 255 unknown.</summary>
        public byte AcLineStatus;

        /// <summary>1 high, 2 low, 4 critical, 8 charging, 128 no system battery, 255 unknown.</summary>
        public byte BatteryFlag;

        /// <summary>0–100, 255 unknown.</summary>
        public byte BatteryLifePercent;

        /// <summary>1 = battery saver on.</summary>
        public byte SystemStatusFlag;

        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessorPowerInformation
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PdhFmtCounterValue
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PdhFmtCounterValueItem
    {
        public char* Name;
        public PdhFmtCounterValue Value;
    }

    /// <summary>PDH_RAW_COUNTER (TimeStamp is a FILETIME: two DWORDs).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PdhRawCounter
    {
        public uint CStatus;
        public uint TimeStampLow;
        public uint TimeStampHigh;
        public long FirstValue;
        public long SecondValue;
        public uint MultiCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PdhRawCounterItem
    {
        public char* Name;
        public PdhRawCounter Value;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetLogicalProcessorInformationEx(int relationship, byte* buffer, ref uint length);

    /// <summary>1 = BIOS, 2 = UEFI.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetFirmwareType(out int firmwareType);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, void* inBuffer, uint inBufferSize, void* outBuffer, uint outBufferSize, out uint bytesReturned, nint overlapped);

    [LibraryImport("powrprof.dll")]
    public static partial int CallNtPowerInformation(int informationLevel, void* inputBuffer, uint inputBufferLength, void* outputBuffer, uint outputBufferLength);

    [LibraryImport("powrprof.dll")]
    public static partial uint PowerGetActiveScheme(nint userRootPowerKey, Guid** activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    public static partial uint PowerReadFriendlyName(nint rootPowerKey, Guid* schemeGuid, Guid* subGroupOfPowerSettingsGuid, Guid* powerSettingGuid, byte* buffer, ref uint bufferSize);

    /// <summary>Windows 10 1709+: the power mode chosen with the performance slider.</summary>
    [LibraryImport("powrprof.dll")]
    public static partial uint PowerGetEffectiveOverlayScheme(out Guid effectiveOverlayGuid);

    [LibraryImport("kernel32.dll")]
    public static partial nint LocalFree(nint memory);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplayDevices(string? device, uint deviceIndex, byte* displayDevice, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplaySettings(string deviceName, int modeNumber, byte* devMode);

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    /// <summary>Counter paths in English, independent of the display language.</summary>
    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PdhAddEnglishCounter(nint query, string counterPath, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PdhFmtCounterValue value);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    public static partial uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint bufferSize, out uint itemCount, void* itemBuffer);

    /// <summary>Raw values of a wildcard counter: unlike formatted values, available after a single collection.</summary>
    [LibraryImport("pdh.dll", EntryPoint = "PdhGetRawCounterArrayW")]
    public static partial uint PdhGetRawCounterArray(nint counter, ref uint bufferSize, out uint itemCount, void* itemBuffer);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhCloseQuery(nint query);

    /// <summary>Opens a device for IOCTL queries only (access 0: no administrator rights needed).</summary>
    public static SafeFileHandle? OpenDeviceForQuery(string path)
    {
        var handle = CreateFile(path, 0, FileShareReadWrite, 0, OpenExisting, 0, 0);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        return handle;
    }

    /// <summary>IOCTL_STORAGE_QUERY_PROPERTY (standard query) into <paramref name="buffer"/>.</summary>
    public static bool QueryStorageProperty(SafeFileHandle device, int propertyId, Span<byte> buffer)
    {
        Span<int> query = [propertyId, 0, 0]; // PropertyId, QueryType = PropertyStandardQuery, AdditionalParameters
        fixed (int* q = query)
        fixed (byte* output = buffer)
        {
            return DeviceIoControl(device, IoctlStorageQueryProperty, q, 12, output, (uint)buffer.Length, out _, 0);
        }
    }
}
