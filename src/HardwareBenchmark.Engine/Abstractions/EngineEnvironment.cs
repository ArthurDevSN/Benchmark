using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace HardwareBenchmark.Engine.Abstractions;

/// <summary>What the engine can use on this device. Detected from the runtime, never assumed.</summary>
public sealed record EngineEnvironment
{
    public required int LogicalProcessors { get; init; }
    public required Architecture ProcessArchitecture { get; init; }
    public required IsaSupport Isa { get; init; }

    /// <summary>Physical memory (or container / job limit) visible to the runtime.</summary>
    public long TotalMemoryBytes { get; init; }

    /// <summary>
    /// Physical memory currently available, as reported by the platform provider. <c>null</c> when unknown: memory
    /// tests then size their buffers from <see cref="TotalMemoryBytes"/> with a stricter ratio.
    /// </summary>
    public long? AvailableMemoryBytes { get; init; }

    /// <summary>Android / iOS: stricter memory, duration and intensity limits.</summary>
    public bool IsMobile { get; init; }

    /// <summary>Cache sizes reported by the platform (per core for L1/L2, total for the last level). Null = unknown.</summary>
    public CacheSizes Caches { get; init; } = new();

    public static EngineEnvironment Detect(long? availableMemoryBytes = null, CacheSizes? caches = null)
    {
        var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long? available = availableMemoryBytes;
        if (available is not null && total > 0)
        {
            available = Math.Min(available.Value, total);
        }

        return new EngineEnvironment
        {
            LogicalProcessors = Environment.ProcessorCount,
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture,
            Isa = IsaSupport.Detect(),
            TotalMemoryBytes = total,
            AvailableMemoryBytes = available,
            IsMobile = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS(),
            Caches = caches ?? new CacheSizes(),
        };
    }
}

/// <summary>Data cache sizes in bytes. L1/L2 are per core; the last level is the largest (usually shared) cache.</summary>
public sealed record CacheSizes
{
    public long? L1DataBytes { get; init; }
    public long? L2Bytes { get; init; }
    public long? L3Bytes { get; init; }

    /// <summary>Largest known cache level.</summary>
    public long? LastLevelBytes => L3Bytes ?? L2Bytes ?? L1DataBytes;
}

/// <summary>Instruction set extensions the JIT/AOT compiler can use in this process.</summary>
public sealed record IsaSupport
{
    public bool Sse2 { get; init; }
    public bool Sse41 { get; init; }
    public bool Sse42 { get; init; }
    public bool Avx { get; init; }
    public bool Avx2 { get; init; }
    public bool Fma { get; init; }
    public bool Avx512F { get; init; }
    public bool Avx512BW { get; init; }
    public bool Avx512VL { get; init; }
    public bool AesNi { get; init; }
    public bool Popcnt { get; init; }
    public bool Bmi2 { get; init; }
    public bool AdvSimd { get; init; }
    public bool ArmAes { get; init; }
    public bool ArmSha256 { get; init; }
    public bool ArmCrc32 { get; init; }
    public bool ArmDotProd { get; init; }
    public bool Vector128Accelerated { get; init; }
    public bool Vector256Accelerated { get; init; }
    public bool Vector512Accelerated { get; init; }

    /// <summary>Width in bits of <see cref="Vector{T}"/> chosen by the runtime.</summary>
    public int VectorTBits { get; init; }

    public static IsaSupport Detect() => new()
    {
        Sse2 = System.Runtime.Intrinsics.X86.Sse2.IsSupported,
        Sse41 = System.Runtime.Intrinsics.X86.Sse41.IsSupported,
        Sse42 = System.Runtime.Intrinsics.X86.Sse42.IsSupported,
        Avx = System.Runtime.Intrinsics.X86.Avx.IsSupported,
        Avx2 = System.Runtime.Intrinsics.X86.Avx2.IsSupported,
        Fma = System.Runtime.Intrinsics.X86.Fma.IsSupported,
        Avx512F = System.Runtime.Intrinsics.X86.Avx512F.IsSupported,
        Avx512BW = System.Runtime.Intrinsics.X86.Avx512BW.IsSupported,
        Avx512VL = System.Runtime.Intrinsics.X86.Avx512F.VL.IsSupported,
        AesNi = System.Runtime.Intrinsics.X86.Aes.IsSupported,
        Popcnt = System.Runtime.Intrinsics.X86.Popcnt.IsSupported,
        Bmi2 = System.Runtime.Intrinsics.X86.Bmi2.IsSupported,
        AdvSimd = System.Runtime.Intrinsics.Arm.AdvSimd.IsSupported,
        ArmAes = System.Runtime.Intrinsics.Arm.Aes.IsSupported,
        ArmSha256 = System.Runtime.Intrinsics.Arm.Sha256.IsSupported,
        ArmCrc32 = System.Runtime.Intrinsics.Arm.Crc32.IsSupported,
        ArmDotProd = System.Runtime.Intrinsics.Arm.Dp.IsSupported,
        Vector128Accelerated = Vector128.IsHardwareAccelerated,
        Vector256Accelerated = Vector256.IsHardwareAccelerated,
        Vector512Accelerated = Vector512.IsHardwareAccelerated,
        VectorTBits = Vector.IsHardwareAccelerated ? Vector<byte>.Count * 8 : 0,
    };

    /// <summary>Human readable list (used by the hardware information screen and result conditions).</summary>
    public IReadOnlyList<string> ToNames()
    {
        var names = new List<string>();
        void Add(bool flag, string name)
        {
            if (flag)
            {
                names.Add(name);
            }
        }

        Add(Sse2, "SSE2");
        Add(Sse41, "SSE4.1");
        Add(Sse42, "SSE4.2");
        Add(Popcnt, "POPCNT");
        Add(AesNi, "AES-NI");
        Add(Avx, "AVX");
        Add(Avx2, "AVX2");
        Add(Fma, "FMA3");
        Add(Bmi2, "BMI2");
        Add(Avx512F, "AVX-512F");
        Add(Avx512BW, "AVX-512BW");
        Add(Avx512VL, "AVX-512VL");
        Add(AdvSimd, "NEON (AdvSIMD)");
        Add(ArmAes, "ARMv8 AES");
        Add(ArmSha256, "ARMv8 SHA-256");
        Add(ArmCrc32, "ARMv8 CRC32");
        Add(ArmDotProd, "ARMv8.2 DotProd");
        return names;
    }
}
