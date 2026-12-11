using System.Buffers.Text;
using Microsoft.Win32.SafeHandles;

namespace HardwareBenchmark.Platform.Common;

/// <summary>
/// A kernel pseudo-file (/proc, /sys) kept open and re-read from offset 0 for every sample. The kernel regenerates
/// seq_file and sysfs content on a read at offset 0, so sampling costs a couple of system calls and no allocation
/// (the technique used by top/htop).
/// </summary>
internal sealed class KernelFile : IDisposable
{
    private readonly SafeFileHandle _handle;
    private byte[] _buffer;

    private KernelFile(SafeFileHandle handle, string path, int capacity)
    {
        _handle = handle;
        _buffer = new byte[capacity];
        FilePath = path;
    }

    public string FilePath { get; }

    /// <summary>
    /// Opens the file and, when <paramref name="probe"/> is set, reads it once; <c>null</c> when it is missing, not
    /// readable (permissions, SELinux) or returns no data. Files of runtime-suspended devices are opened without a
    /// probe, because reading them could wake the device up.
    /// </summary>
    public static KernelFile? TryOpen(string path, int capacity = 128, bool probe = true)
    {
        SafeFileHandle? handle = null;
        try
        {
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var file = new KernelFile(handle, path, capacity);
            if (probe && file.Read().IsEmpty)
            {
                file.Dispose();
                return null;
            }

            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            handle?.Dispose();
            return null;
        }
    }

    /// <summary>True when the file exists but cannot be opened for reading (permission or policy denial).</summary>
    public static bool IsAccessDenied(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Current content (valid until the next call), or an empty span when the read failed.</summary>
    public ReadOnlySpan<byte> Read()
    {
        try
        {
            var total = 0;
            while (true)
            {
                if (total == _buffer.Length)
                {
                    Array.Resize(ref _buffer, _buffer.Length * 2);
                }

                // Multi-record seq_files return about one page per read: continue until end of file.
                var read = RandomAccess.Read(_handle, _buffer.AsSpan(total), total);
                if (read <= 0)
                {
                    return _buffer.AsSpan(0, total);
                }

                total += read;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Some sensors fail transiently (EIO / ENODATA / EAGAIN) or while the device is suspended.
            return default;
        }
    }

    /// <summary>First integer of the file ("42000", "12 %", "-5000").</summary>
    public bool TryReadLong(out long value) => AsciiNumbers.TryParseLong(Read(), out value);

    public void Dispose() => _handle.Dispose();
}

/// <summary>Allocation-free parsing of the ASCII text produced by the kernel.</summary>
internal static class AsciiNumbers
{
    private static ReadOnlySpan<byte> Blank => " \t"u8;

    public static bool TryParseLong(ReadOnlySpan<byte> text, out long value) =>
        Utf8Parser.TryParse(text.TrimStart(Blank), out value, out _);

    /// <summary>Parses the next unsigned integer of a line and advances past it.</summary>
    public static bool TryReadNext(ref ReadOnlySpan<byte> text, out ulong value)
    {
        text = text.TrimStart(Blank);
        if (Utf8Parser.TryParse(text, out value, out var consumed))
        {
            text = text[consumed..];
            return true;
        }

        return false;
    }

    /// <summary>Skips the next whitespace-separated token and returns it.</summary>
    public static ReadOnlySpan<byte> NextToken(ref ReadOnlySpan<byte> text)
    {
        text = text.TrimStart(Blank);
        var end = text.IndexOfAny(Blank);
        var token = end < 0 ? text : text[..end];
        text = end < 0 ? default : text[end..];
        return token;
    }

    public static ReadOnlySpan<byte> NextLine(ref ReadOnlySpan<byte> text)
    {
        var newline = text.IndexOf((byte)'\n');
        ReadOnlySpan<byte> line;
        if (newline < 0)
        {
            line = text;
            text = default;
        }
        else
        {
            line = text[..newline];
            text = text[(newline + 1)..];
        }

        return line;
    }
}
