using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HardwareBenchmark.Engine.Storage;

/// <summary>How file data bypasses the operating system page cache.</summary>
public enum CacheBypassMode
{
    /// <summary>No bypass: reads and writes go through the OS cache (results may reflect RAM speed).</summary>
    None,

    /// <summary>Linux / Android <c>O_DIRECT</c>.</summary>
    LinuxODirect,

    /// <summary>Windows <c>FILE_FLAG_NO_BUFFERING</c>.</summary>
    WindowsNoBuffering,

    /// <summary>macOS / iOS <c>fcntl(F_NOCACHE)</c>.</summary>
    AppleNoCache,
}

/// <summary>
/// Opens application-created files so that the operating system cache is bypassed. All buffers, offsets and
/// lengths used with these handles must be multiples of <see cref="Alignment"/>.
/// </summary>
public static partial class CacheBypass
{
    /// <summary>Alignment satisfying 512-byte and 4 KiB sector devices.</summary>
    public const int Alignment = 4096;

    private const int FGetFl = 3;
    private const int FSetFl = 4;
    private const int FNoCache = 48;
    private const int PosixFadvDontNeed = 4;
    private const FileOptions WindowsNoBufferingFlag = (FileOptions)0x20000000;

    /// <summary>
    /// Creates a new file (fails if the path exists, so links are never followed) and enables cache bypass when the
    /// platform and file system allow it.
    /// </summary>
    public static SafeFileHandle CreateNew(string path, bool bypass, out CacheBypassMode mode) =>
        Open(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, bypass, FileOptions.None, out mode);

    /// <summary>Opens a file the application created earlier.</summary>
    public static SafeFileHandle Open(string path, FileMode fileMode, FileAccess access, FileShare share, bool bypass, FileOptions extraOptions, out CacheBypassMode mode)
    {
        mode = CacheBypassMode.None;
        if (bypass && OperatingSystem.IsWindows())
        {
            try
            {
                var handle = File.OpenHandle(path, fileMode, access, share, WindowsNoBufferingFlag | extraOptions);
                mode = CacheBypassMode.WindowsNoBuffering;
                return handle;
            }
            catch (IOException)
            {
                // The volume rejected unbuffered I/O (some network shares and file system drivers). Nothing was
                // created: retry buffered below. (An existing path makes the buffered attempt fail too.)
            }
        }

        var fileHandle = File.OpenHandle(path, fileMode, access, share, extraOptions);
        if (bypass && !OperatingSystem.IsWindows())
        {
            mode = TryEnableUnixBypass(fileHandle);
        }

        return fileHandle;
    }

    /// <summary>
    /// Fallback when no bypass is available (Linux only): flushes the file and asks the kernel to drop its cached
    /// pages (<c>posix_fadvise(POSIX_FADV_DONTNEED)</c>), so that the next reads come from the device.
    /// </summary>
    public static bool TryDropCache(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (!(OperatingSystem.IsLinux() || OperatingSystem.IsAndroid()))
        {
            return false;
        }

        try
        {
            var fd = (int)handle.DangerousGetHandle();
            return Native.Fsync(fd) == 0 && Native.PosixFadvise(fd, 0, 0, PosixFadvDontNeed) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    public static string Describe(CacheBypassMode mode) => mode switch
    {
        CacheBypassMode.LinuxODirect => "O_DIRECT",
        CacheBypassMode.WindowsNoBuffering => "FILE_FLAG_NO_BUFFERING",
        CacheBypassMode.AppleNoCache => "F_NOCACHE",
        _ => "none (OS cache in use)",
    };

    private static CacheBypassMode TryEnableUnixBypass(SafeFileHandle handle)
    {
        try
        {
            var fd = (int)handle.DangerousGetHandle();
            if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            {
                var directFlag = LinuxODirect();
                if (directFlag == 0)
                {
                    return CacheBypassMode.None;
                }

                var flags = Native.Fcntl(fd, FGetFl, 0);
                return flags >= 0 && Native.Fcntl(fd, FSetFl, flags | directFlag) == 0
                    ? CacheBypassMode.LinuxODirect
                    : CacheBypassMode.None; // EINVAL: file system without direct I/O (tmpfs, some FUSE mounts)
            }

            if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst())
            {
                // fcntl is variadic. On Apple arm64 variadic arguments are passed on the stack, so the value is placed
                // after eight register-sized arguments.
                var result = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                    ? Native.FcntlAppleArm64Variadic(fd, FNoCache, 0, 0, 0, 0, 0, 0, 1)
                    : Native.Fcntl(fd, FNoCache, 1);
                return result == 0 ? CacheBypassMode.AppleNoCache : CacheBypassMode.None;
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return CacheBypassMode.None;
    }

    /// <summary>The value of <c>O_DIRECT</c> differs between Linux architectures.</summary>
    private static int LinuxODirect() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 or Architecture.X86 or Architecture.RiscV64 or Architecture.LoongArch64 or Architecture.S390x => 0x4000,
        Architecture.Arm64 or Architecture.Arm or Architecture.Armv6 => 0x10000,
        Architecture.Ppc64le => 0x20000,
        _ => 0,
    };

    private static partial class Native
    {
        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        public static partial int Fcntl(int fd, int command, int argument);

        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        public static partial int FcntlAppleArm64Variadic(int fd, int command, nint pad1, nint pad2, nint pad3, nint pad4, nint pad5, nint pad6, nint argument);

        [LibraryImport("libc", EntryPoint = "fsync", SetLastError = true)]
        public static partial int Fsync(int fd);

        [LibraryImport("libc", EntryPoint = "posix_fadvise64", SetLastError = true)]
        public static partial int PosixFadvise(int fd, long offset, long length, int advice);
    }
}
