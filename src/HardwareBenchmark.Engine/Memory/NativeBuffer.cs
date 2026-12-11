using System.Runtime.InteropServices;

namespace HardwareBenchmark.Engine.Memory;

/// <summary>
/// Page-aligned unmanaged buffer. Memory benchmarks use native memory so that the garbage collector never moves,
/// scans or compacts the measured data, and so that buffers larger than 2 GiB are possible.
/// </summary>
public sealed unsafe class NativeBuffer : IDisposable
{
    public const int PageAlignment = 4096;

    private byte* _pointer;

    /// <param name="length">Size in bytes (rounded up to a multiple of 64).</param>
    /// <exception cref="OutOfMemoryException">The allocation failed.</exception>
    public NativeBuffer(long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        Length = (length + 63) & ~63L;
        _pointer = (byte*)NativeMemory.AlignedAlloc((nuint)Length, PageAlignment);
    }

    public long Length { get; }

    public byte* Pointer
    {
        get
        {
            ObjectDisposedException.ThrowIf(_pointer is null, this);
            return _pointer;
        }
    }

    /// <summary>Writes every page so that the operating system commits physical memory before any measurement.</summary>
    public void Touch(CancellationToken cancellationToken = default)
    {
        var p = Pointer;
        for (long offset = 0; offset < Length; offset += PageAlignment)
        {
            if ((offset & ((64L << 20) - 1)) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            p[offset] = 0;
        }
    }

    public void Dispose()
    {
        if (_pointer is not null)
        {
            NativeMemory.AlignedFree(_pointer);
            _pointer = null;
        }

        GC.SuppressFinalize(this);
    }

    ~NativeBuffer()
    {
        if (_pointer is not null)
        {
            NativeMemory.AlignedFree(_pointer);
        }
    }
}
