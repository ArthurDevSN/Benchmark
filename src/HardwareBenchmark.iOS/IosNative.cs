using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBenchmark.iOS;

/// <summary>Public libSystem functions that the iOS bindings do not wrap (sysctl, per-app memory limit).</summary>
internal static unsafe partial class IosNative
{
    private const string LibSystem = "/usr/lib/libSystem.dylib";

    /// <summary>Memory this app can still allocate before iOS terminates it (iOS 13+); 0 when not applicable.</summary>
    [LibraryImport(LibSystem)]
    public static partial nuint os_proc_available_memory();

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sysctlbyname(string name, void* oldp, nuint* oldlenp, void* newp, nuint newlen);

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
}
