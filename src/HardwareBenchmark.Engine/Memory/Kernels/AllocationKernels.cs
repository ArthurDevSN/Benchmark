using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Memory.Kernels;

/// <summary>
/// Deterministic allocation trace shared by the allocator kernels: a ring of live blocks where each operation
/// releases one block and allocates a new one of a log-uniform size between 16 bytes and 32 KiB.
/// Sizes stay below the 85,000-byte large object threshold of the .NET GC.
/// </summary>
internal sealed class AllocationTrace
{
    public const int LiveBlocks = 4096;
    public const int OperationsPerRepetition = 1 << 16;
    public const int MaxBlockBytes = 32 * 1024;

    public AllocationTrace(ulong seed)
    {
        Sizes = new int[OperationsPerRepetition];
        SlotIndexes = new int[OperationsPerRepetition];
        var random = new DeterministicRandom(seed);
        ulong sum = 0;
        for (var i = 0; i < OperationsPerRepetition; i++)
        {
            var baseSize = 16 << random.NextInt(11); // 16 B .. 16 KiB
            Sizes[i] = baseSize + random.NextInt(baseSize); // [base, 2·base)
            SlotIndexes[i] = random.NextInt(LiveBlocks);
            sum = unchecked(sum + (ulong)Sizes[i]);
        }

        SizeSum = sum;
    }

    public int[] Sizes { get; }
    public int[] SlotIndexes { get; }
    public ulong SizeSum { get; }
}

/// <summary>Native heap (malloc / free through <see cref="NativeMemory"/>) allocation and release throughput.</summary>
public sealed unsafe class NativeAllocationKernel : ComputeKernel
{
    private readonly AllocationTrace _trace = new(0xA110C_0001UL);
    private readonly nint[] _live = new nint[AllocationTrace.LiveBlocks];

    public NativeAllocationKernel()
    {
        for (var i = 0; i < _live.Length; i++)
        {
            _live[i] = (nint)NativeMemory.Alloc(64);
        }

        KnownAnswer = _trace.SizeSum;
    }

    public override double WorkPerRepetition => AllocationTrace.OperationsPerRepetition;

    [MethodImpl(MethodImplOptions.NoInlining)]
    protected override ulong RunOnce()
    {
        ulong sum = 0;
        var sizes = _trace.Sizes;
        var slots = _trace.SlotIndexes;
        for (var i = 0; i < sizes.Length; i++)
        {
            var slot = slots[i];
            NativeMemory.Free((void*)_live[slot]);
            var size = sizes[i];
            var block = (byte*)NativeMemory.Alloc((nuint)size);
            block[0] = (byte)i;
            block[size - 1] = (byte)i;
            _live[slot] = (nint)block;
            sum = unchecked(sum + (ulong)size);
        }

        return sum;
    }

    protected override void Dispose(bool disposing)
    {
        for (var i = 0; i < _live.Length; i++)
        {
            NativeMemory.Free((void*)_live[i]);
            _live[i] = 0;
        }
    }
}

/// <summary>
/// Managed allocation throughput: <c>new byte[n]</c> objects kept in a ring and reclaimed by the garbage collector.
/// The result includes the cost of the generation 0 collections the trace triggers (measured on purpose).
/// </summary>
public sealed class ManagedAllocationKernel : ComputeKernel
{
    private readonly AllocationTrace _trace = new(0xA110C_0002UL);
    private readonly byte[]?[] _live = new byte[AllocationTrace.LiveBlocks][];

    public ManagedAllocationKernel()
    {
        KnownAnswer = _trace.SizeSum;
    }

    public override double WorkPerRepetition => AllocationTrace.OperationsPerRepetition;

    [MethodImpl(MethodImplOptions.NoInlining)]
    protected override ulong RunOnce()
    {
        ulong sum = 0;
        var sizes = _trace.Sizes;
        var slots = _trace.SlotIndexes;
        for (var i = 0; i < sizes.Length; i++)
        {
            var size = sizes[i];
            var block = new byte[size];
            block[0] = (byte)i;
            block[size - 1] = (byte)i;
            _live[slots[i]] = block;
            sum = unchecked(sum + (ulong)block.Length);
        }

        return sum;
    }

    protected override void Dispose(bool disposing) => Array.Clear(_live);
}
