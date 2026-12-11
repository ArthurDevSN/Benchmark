using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace HardwareBenchmark.Platform.Darwin;

/// <summary>Public libSystem (sysctl, Mach host statistics, statfs) and Objective-C runtime entry points.</summary>
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("ios")]
[SupportedOSPlatform("maccatalyst")]
internal static unsafe partial class DarwinNative
{
    private const string LibSystem = "/usr/lib/libSystem.dylib";
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";

    public const int HostVmInfo64 = 4;
    public const int HostVmInfo64Count = 38; // sizeof(vm_statistics64) / sizeof(integer_t)
    public const int ProcessorCpuLoadInfo = 2;
    public const int CpuStateMax = 4; // user, system, idle, nice

    /// <summary>vm_statistics64 (mach/vm_statistics.h), 152 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct VmStatistics64
    {
        public uint FreeCount;
        public uint ActiveCount;
        public uint InactiveCount;
        public uint WireCount;
        public ulong ZeroFillCount;
        public ulong Reactivations;
        public ulong Pageins;
        public ulong Pageouts;
        public ulong Faults;
        public ulong CowFaults;
        public ulong Lookups;
        public ulong Hits;
        public ulong Purges;
        public uint PurgeableCount;
        public uint SpeculativeCount;
        public ulong Decompressions;
        public ulong Compressions;
        public ulong Swapins;
        public ulong Swapouts;
        public uint CompressorPageCount;
        public uint ThrottledCount;
        public uint ExternalPageCount;
        public uint InternalPageCount;
        public ulong TotalUncompressedPagesInCompressor;
    }

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int sysctlbyname(string name, void* oldp, nuint* oldlenp, void* newp, nuint newlen);

    [LibraryImport(LibSystem)]
    public static partial uint mach_host_self();

    [LibraryImport(LibSystem)]
    public static partial int host_statistics64(uint host, int flavor, void* info, uint* count);

    [LibraryImport(LibSystem)]
    public static partial int host_processor_info(uint host, int flavor, uint* processorCount, int** processorInfo, uint* processorInfoCount);

    [LibraryImport(LibSystem)]
    public static partial int vm_deallocate(uint task, nuint address, nuint size);

    [LibraryImport(LibObjC, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint objc_getClass(string name);

    [LibraryImport(LibObjC, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint sel_registerName(string name);

    [LibraryImport(LibObjC)]
    public static partial nint objc_autoreleasePoolPush();

    [LibraryImport(LibObjC)]
    public static partial void objc_autoreleasePoolPop(nint pool);

    private static readonly Lazy<nint> MsgSendAddress = new(() => NativeLibrary.GetExport(NativeLibrary.Load(LibObjC), "objc_msgSend"));
    private static readonly Lazy<uint> TaskSelf = new(() => *(uint*)NativeLibrary.GetExport(NativeLibrary.Load(LibSystem), "mach_task_self_"));

    /// <summary>The current task port (the C macro mach_task_self() reads this variable).</summary>
    public static uint MachTaskSelf => TaskSelf.Value;

    public static string? SysctlString(string name)
    {
        nuint length = 0;
        if (sysctlbyname(name, null, &length, null, 0) != 0 || length == 0 || length > 1 << 16)
        {
            return null;
        }

        var buffer = new byte[length];
        fixed (byte* b = buffer)
        {
            if (sysctlbyname(name, b, &length, null, 0) != 0)
            {
                return null;
            }
        }

        var text = Encoding.UTF8.GetString(buffer, 0, (int)length).TrimEnd('\0').Trim();
        return text.Length > 0 ? text : null;
    }

    /// <summary>Integer sysctl of 4 or 8 bytes.</summary>
    public static long? SysctlLong(string name)
    {
        long value = 0;
        nuint length = sizeof(long);
        if (sysctlbyname(name, &value, &length, null, 0) != 0)
        {
            return null;
        }

        return length switch
        {
            4 => (int)value,
            8 => value,
            _ => null,
        };
    }

    /// <summary>kern.boottime (struct timeval).</summary>
    public static DateTimeOffset? BootTime()
    {
        var timeval = stackalloc long[2];
        nuint length = 16;
        return sysctlbyname("kern.boottime", timeval, &length, null, 0) == 0 && length >= 8
            ? DateTimeOffset.FromUnixTimeSeconds(timeval[0])
            : null;
    }

    public static VmStatistics64? VmStatistics()
    {
        VmStatistics64 statistics;
        uint count = HostVmInfo64Count;
        return host_statistics64(mach_host_self(), HostVmInfo64, &statistics, &count) == 0 ? statistics : null;
    }

    // Objective-C messaging with exact prototypes (required on arm64, where objc_msgSend is not variadic).
    public static nint Send(nint receiver, string selector) =>
        ((delegate* unmanaged<nint, nint, nint>)MsgSendAddress.Value)(receiver, sel_registerName(selector));

    public static nint Send(nint receiver, string selector, nint argument) =>
        ((delegate* unmanaged<nint, nint, nint, nint>)MsgSendAddress.Value)(receiver, sel_registerName(selector), argument);

    public static ulong SendUInt64(nint receiver, string selector) =>
        ((delegate* unmanaged<nint, nint, ulong>)MsgSendAddress.Value)(receiver, sel_registerName(selector));

    public static bool SendBool(nint receiver, string selector) =>
        ((delegate* unmanaged<nint, nint, byte>)MsgSendAddress.Value)(receiver, sel_registerName(selector)) != 0;

    public static bool SendBool(nint receiver, string selector, nint argument) =>
        ((delegate* unmanaged<nint, nint, nint, byte>)MsgSendAddress.Value)(receiver, sel_registerName(selector), argument) != 0;

    public static bool RespondsTo(nint receiver, string selector) =>
        receiver != 0 && SendBool(receiver, "respondsToSelector:", sel_registerName(selector));

    /// <summary>UTF-8 contents of an NSString.</summary>
    public static string? NSStringToString(nint value)
    {
        if (value == 0)
        {
            return null;
        }

        var utf8 = (byte*)Send(value, "UTF8String");
        return utf8 == null ? null : Marshal.PtrToStringUTF8((nint)utf8);
    }

    /// <summary>[NSProcessInfo processInfo].</summary>
    public static nint ProcessInfo() => Send(objc_getClass("NSProcessInfo"), "processInfo");
}
