using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace HardwareBenchmark.Platform.Darwin;

/// <summary>IOKit registry, power sources, CoreFoundation and CoreGraphics (public macOS frameworks).</summary>
[SupportedOSPlatform("macos")]
internal static unsafe partial class DarwinIOKit
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    public const uint IterateRecursively = 1;
    public const uint IterateParents = 2;
    private const uint Utf8Encoding = 0x08000100;
    private const nint NumberSInt64 = 4;
    private const nint NumberDouble = 13;

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint IOBSDNameMatching(uint mainPort, uint options, string bsdName);

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint IOServiceMatching(string name);

    /// <summary>Consumes one reference of <paramref name="matching"/>.</summary>
    [LibraryImport(IOKit)]
    public static partial uint IOServiceGetMatchingService(uint mainPort, nint matching);

    /// <summary>Consumes one reference of <paramref name="matching"/>.</summary>
    [LibraryImport(IOKit)]
    public static partial int IOServiceGetMatchingServices(uint mainPort, nint matching, uint* iterator);

    [LibraryImport(IOKit)]
    public static partial uint IOIteratorNext(uint iterator);

    [LibraryImport(IOKit)]
    public static partial int IOObjectRelease(uint entry);

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint IORegistryEntrySearchCFProperty(uint entry, string plane, nint key, nint allocator, uint options);

    [LibraryImport(IOKit)]
    public static partial nint IORegistryEntryCreateCFProperty(uint entry, nint key, nint allocator, uint options);

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int IORegistryEntryGetParentEntry(uint entry, string plane, uint* parent);

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int IOObjectConformsTo(uint entry, string className);

    [LibraryImport(IOKit)]
    public static partial nint IOPSCopyPowerSourcesInfo();

    [LibraryImport(IOKit)]
    public static partial nint IOPSCopyPowerSourcesList(nint blob);

    /// <summary>Get rule: the dictionary is owned by <paramref name="blob"/>.</summary>
    [LibraryImport(IOKit)]
    public static partial nint IOPSGetPowerSourceDescription(nint blob, nint powerSource);

    /// <summary>Get rule: the string is owned by <paramref name="snapshot"/>.</summary>
    [LibraryImport(IOKit)]
    public static partial nint IOPSGetProvidingPowerSourceType(nint snapshot);

    [LibraryImport(CoreFoundation, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint CFStringCreateWithCString(nint allocator, string value, uint encoding);

    [LibraryImport(CoreFoundation)]
    private static partial nint CFStringGetLength(nint value);

    [LibraryImport(CoreFoundation)]
    private static partial byte CFStringGetCString(nint value, byte* buffer, nint bufferSize, uint encoding);

    [LibraryImport(CoreFoundation)]
    private static partial nuint CFGetTypeID(nint value);

    [LibraryImport(CoreFoundation)]
    private static partial nuint CFStringGetTypeID();

    [LibraryImport(CoreFoundation)]
    private static partial nuint CFNumberGetTypeID();

    [LibraryImport(CoreFoundation)]
    private static partial nuint CFBooleanGetTypeID();

    [LibraryImport(CoreFoundation)]
    private static partial nuint CFDataGetTypeID();

    [LibraryImport(CoreFoundation)]
    private static partial nuint CFDictionaryGetTypeID();

    [LibraryImport(CoreFoundation)]
    private static partial nint CFDictionaryGetValue(nint dictionary, nint key);

    [LibraryImport(CoreFoundation)]
    private static partial byte CFNumberGetValue(nint number, nint type, void* value);

    [LibraryImport(CoreFoundation)]
    private static partial byte CFBooleanGetValue(nint value);

    [LibraryImport(CoreFoundation)]
    public static partial nint CFArrayGetCount(nint array);

    [LibraryImport(CoreFoundation)]
    public static partial nint CFArrayGetValueAtIndex(nint array, nint index);

    [LibraryImport(CoreFoundation)]
    private static partial nint CFDataGetLength(nint data);

    [LibraryImport(CoreFoundation)]
    private static partial byte* CFDataGetBytePtr(nint data);

    [LibraryImport(CoreFoundation)]
    public static partial void CFRelease(nint value);

    [LibraryImport(CoreGraphics)]
    public static partial int CGGetActiveDisplayList(uint maxDisplays, uint* displays, uint* displayCount);

    [LibraryImport(CoreGraphics)]
    public static partial nint CGDisplayCopyDisplayMode(uint display);

    [LibraryImport(CoreGraphics)]
    public static partial nuint CGDisplayModeGetPixelWidth(nint mode);

    [LibraryImport(CoreGraphics)]
    public static partial nuint CGDisplayModeGetPixelHeight(nint mode);

    [LibraryImport(CoreGraphics)]
    public static partial nuint CGDisplayModeGetWidth(nint mode);

    [LibraryImport(CoreGraphics)]
    public static partial double CGDisplayModeGetRefreshRate(nint mode);

    [LibraryImport(CoreGraphics)]
    public static partial void CGDisplayModeRelease(nint mode);

    [LibraryImport(CoreGraphics)]
    public static partial int CGDisplayIsMain(uint display);

    [LibraryImport(CoreGraphics)]
    public static partial int CGDisplayIsBuiltin(uint display);

    /// <summary>A CFString for dictionary lookups; release it with <see cref="CFRelease"/>.</summary>
    public static nint CFString(string value) => CFStringCreateWithCString(0, value, Utf8Encoding);

    public static string? ToManagedString(nint value)
    {
        if (value == 0 || CFGetTypeID(value) != CFStringGetTypeID())
        {
            return null;
        }

        var length = (CFStringGetLength(value) * 4) + 1;
        var buffer = new byte[length];
        fixed (byte* b = buffer)
        {
            if (CFStringGetCString(value, b, length, Utf8Encoding) == 0)
            {
                return null;
            }

            return Marshal.PtrToStringUTF8((nint)b);
        }
    }

    public static long? ToInt64(nint value)
    {
        if (value == 0 || CFGetTypeID(value) != CFNumberGetTypeID())
        {
            return null;
        }

        long result;
        return CFNumberGetValue(value, NumberSInt64, &result) != 0 ? result : null;
    }

    public static double? ToDouble(nint value)
    {
        if (value == 0 || CFGetTypeID(value) != CFNumberGetTypeID())
        {
            return null;
        }

        double result;
        return CFNumberGetValue(value, NumberDouble, &result) != 0 ? result : null;
    }

    public static bool? ToBool(nint value) =>
        value != 0 && CFGetTypeID(value) == CFBooleanGetTypeID() ? CFBooleanGetValue(value) != 0 : null;

    /// <summary>CFData holding a C string (device tree properties such as "product-name").</summary>
    public static string? DataToString(nint value)
    {
        if (value == 0 || CFGetTypeID(value) != CFDataGetTypeID())
        {
            return null;
        }

        var length = (int)CFDataGetLength(value);
        var bytes = new ReadOnlySpan<byte>(CFDataGetBytePtr(value), length);
        var end = bytes.IndexOf((byte)0);
        var text = Encoding.UTF8.GetString(end >= 0 ? bytes[..end] : bytes).Trim();
        return text.Length > 0 ? text : null;
    }

    public static bool IsDictionary(nint value) => value != 0 && CFGetTypeID(value) == CFDictionaryGetTypeID();

    /// <summary>Value for <paramref name="key"/> in a CFDictionary (get rule: owned by the dictionary).</summary>
    public static nint DictionaryValue(nint dictionary, string key)
    {
        if (!IsDictionary(dictionary))
        {
            return 0;
        }

        var cfKey = CFString(key);
        try
        {
            return CFDictionaryGetValue(dictionary, cfKey);
        }
        finally
        {
            CFRelease(cfKey);
        }
    }

    /// <summary>Searches a registry property on an entry and, optionally, its parents (create rule: caller releases).</summary>
    public static nint SearchProperty(uint entry, string key, bool parents)
    {
        var cfKey = CFString(key);
        try
        {
            return IORegistryEntrySearchCFProperty(entry, "IOService", cfKey, 0, parents ? IterateRecursively | IterateParents : 0);
        }
        finally
        {
            CFRelease(cfKey);
        }
    }

    /// <summary>Property of the first service matching <paramref name="serviceClass"/>, as a managed value.</summary>
    public static T? ServiceProperty<T>(string serviceClass, string key, Func<nint, T?> convert)
    {
        var service = IOServiceGetMatchingService(0, IOServiceMatching(serviceClass));
        if (service == 0)
        {
            return default;
        }

        try
        {
            var value = SearchProperty(service, key, parents: false);
            if (value == 0)
            {
                return default;
            }

            try
            {
                return convert(value);
            }
            finally
            {
                CFRelease(value);
            }
        }
        finally
        {
            IOObjectRelease(service);
        }
    }
}
