using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Memory.Kernels;

/// <summary>
/// A single random cycle through every 64-byte slot of a buffer, stored as absolute pointers. Each load depends on
/// the previous one, so the time per hop is the load-to-use latency of the level that holds the buffer. The random
/// order defeats hardware prefetchers; with the default page size, translation (TLB) misses are part of the result.
/// </summary>
public sealed unsafe class PointerChain : IDisposable
{
    public const int SlotBytes = 64;

    private readonly NativeBuffer _buffer;

    public PointerChain(long bytes, ulong seed, CancellationToken cancellationToken = default)
    {
        Slots = Math.Max(2, bytes / SlotBytes);
        if (Slots > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "Pointer chain too large.");
        }

        _buffer = new NativeBuffer(Slots * SlotBytes);
        var order = (uint*)NativeMemory.Alloc((nuint)Slots, sizeof(uint));
        try
        {
            for (uint i = 0; i < Slots; i++)
            {
                order[i] = i;
            }

            // Fisher-Yates shuffle; visiting the shuffled order cyclically yields exactly one cycle.
            var random = new DeterministicRandom(seed);
            for (var i = (int)Slots - 1; i > 0; i--)
            {
                if ((i & 0xFFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var j = random.NextInt(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            var baseAddress = _buffer.Pointer;
            for (long k = 0; k < Slots; k++)
            {
                var from = baseAddress + ((long)order[k] * SlotBytes);
                var to = baseAddress + ((long)order[(k + 1) % Slots] * SlotBytes);
                *(byte**)from = to;
            }

            Start = (nint)(baseAddress + ((long)order[0] * SlotBytes));
        }
        finally
        {
            NativeMemory.Free(order);
        }
    }

    public long Slots { get; }

    public long Bytes => Slots * SlotBytes;

    public nint Start { get; }

    /// <summary>Follows <paramref name="hops"/> pointers (rounded up to a multiple of 16) from <paramref name="position"/>.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static nint Chase(nint position, long hops)
    {
        var p = (byte**)position;
        for (long h = 0; h < hops; h += 16)
        {
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
            p = (byte**)*p;
        }

        return (nint)p;
    }

    /// <summary>Checks that every slot points to a distinct, aligned slot of the buffer (the chain is intact).</summary>
    public KernelValidation Validate(nint position)
    {
        var baseAddress = (nint)_buffer.Pointer;
        if (!IsSlot(position, baseAddress))
        {
            return KernelValidation.Failed("The pointer chase left the buffer (memory corruption).");
        }

        var seen = new ulong[(Slots + 63) / 64];
        for (long s = 0; s < Slots; s++)
        {
            var target = *(nint*)(baseAddress + (s * SlotBytes));
            if (!IsSlot(target, baseAddress))
            {
                return KernelValidation.Failed($"Slot {s} holds an invalid pointer (memory corruption).");
            }

            var index = (target - baseAddress) / SlotBytes;
            var bit = 1UL << (int)(index & 63);
            if ((seen[index >> 6] & bit) != 0)
            {
                return KernelValidation.Failed($"Slot {index} is referenced twice (memory corruption).");
            }

            seen[index >> 6] |= bit;
        }

        return KernelValidation.Passed;
    }

    private bool IsSlot(nint address, nint baseAddress)
    {
        var offset = address - baseAddress;
        return offset >= 0 && offset < Bytes && offset % SlotBytes == 0;
    }

    public void Dispose() => _buffer.Dispose();
}

/// <summary>Random access latency over a buffer larger than the caches (time per dependent load).</summary>
public sealed class MemoryLatencyKernel : ComputeKernel
{
    public const int HopsPerRepetition = 1 << 20;
    public const ulong Seed = 0x1A7E_0C1A_1A7E_0C1AUL;

    private readonly PointerChain _chain;
    private nint _position;

    public MemoryLatencyKernel(long bytes, CancellationToken cancellationToken = default)
    {
        _chain = new PointerChain(bytes, Seed, cancellationToken);
        _position = _chain.Start;
    }

    public override double WorkPerRepetition => HopsPerRepetition;

    /// <summary>The walk continues across repetitions, so no slot is revisited before the whole buffer is.</summary>
    protected override ulong RunOnce()
    {
        _position = PointerChain.Chase(_position, HopsPerRepetition);
        return HopsPerRepetition;
    }

    public override KernelValidation ValidateOutput() => _chain.Validate(_position);

    protected override void Dispose(bool disposing) => _chain.Dispose();
}

/// <summary>
/// Independent random 64-bit reads (throughput, not latency): many misses are in flight at once, so the result
/// reflects memory-level parallelism and TLB reach. The sum of the loaded values is known in advance.
/// </summary>
public sealed unsafe class MemoryRandomReadKernel : ComputeKernel
{
    public const int ReadsPerRepetition = 1 << 20;
    private const ulong LcgMultiplier = 6364136223846793005UL;
    private const ulong LcgIncrement = 1442695040888963407UL;
    private const ulong Seed = 0x0DDB_A11C_0FFE_E000UL;

    private readonly NativeBuffer _buffer;
    private readonly ulong _words;

    public MemoryRandomReadKernel(long bytes)
    {
        bytes = WordPattern.AlignBytes(bytes);
        _buffer = new NativeBuffer(bytes);
        _words = (ulong)(bytes / sizeof(ulong));
        WordPattern.WritePass((ulong*)_buffer.Pointer, (long)_words, 0);

        // table[i] = i·K, so Σ table[idx] = K · Σ idx: computed from the index sequence alone, without touching memory.
        ulong x = Seed;
        ulong indexSum = 0;
        for (var r = 0; r < ReadsPerRepetition; r++)
        {
            x = unchecked((x * LcgMultiplier) + LcgIncrement);
            indexSum = unchecked(indexSum + (((x >> 32) * _words) >> 32));
        }

        KnownAnswer = unchecked(indexSum * WordPattern.K);
    }

    public override double WorkPerRepetition => ReadsPerRepetition;

    protected override ulong RunOnce() => Run((ulong*)_buffer.Pointer, _words);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Run(ulong* table, ulong words)
    {
        ulong x = Seed;
        ulong sum = 0;
        for (var r = 0; r < ReadsPerRepetition; r++)
        {
            x = unchecked((x * LcgMultiplier) + LcgIncrement);
            sum = unchecked(sum + table[((x >> 32) * words) >> 32]);
        }

        return sum;
    }

    protected override void Dispose(bool disposing) => _buffer.Dispose();
}
