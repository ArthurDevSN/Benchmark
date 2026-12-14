using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HardwareBenchmark.Engine.Runtime;

/// <summary>Describes how the current process executes code (recorded with every result).</summary>
public static class RuntimeInfo
{
    public static string FrameworkDescription => RuntimeInformation.FrameworkDescription;

    public static string RuntimeIdentifier => RuntimeInformation.RuntimeIdentifier;

    public static bool IsMono => Type.GetType("Mono.RuntimeStructs") is not null;

    /// <summary>True when the engine assembly was compiled with optimizations (Release).</summary>
    public static bool IsOptimizedBuild
    {
        get
        {
            var debuggable = typeof(RuntimeInfo).Assembly.GetCustomAttribute<DebuggableAttribute>();
            return debuggable is null || !debuggable.IsJITOptimizerDisabled;
        }
    }

    /// <summary>
    /// Set at start-up by an application head whose assemblies were compiled ahead of time while the runtime keeps its
    /// JIT (Android Release builds): the runtime itself cannot tell, and <see cref="CodeGeneration"/> would say JIT.
    /// </summary>
    public static bool AheadOfTimeWithJit { get; set; }

    public static string CodeGeneration
    {
        get
        {
            var runtime = IsMono ? "Mono" : "CoreCLR";
            if (!RuntimeFeature.IsDynamicCodeCompiled)
            {
                return RuntimeFeature.IsDynamicCodeSupported ? $"{runtime} AOT + interpreter" : "Native AOT";
            }

            if (AheadOfTimeWithJit)
            {
                return $"{runtime} AOT + JIT (code the AOT compiler could not generate)";
            }

            // Mono has neither tiered compilation nor dynamic PGO: those switches only describe CoreCLR.
            if (IsMono)
            {
                return "Mono JIT";
            }

            var tiered = AppContext.TryGetSwitch("System.Runtime.TieredCompilation", out var tc) ? tc : true;
            var pgo = AppContext.TryGetSwitch("System.Runtime.TieredPGO", out var p) ? p : true;
            return tiered ? $"{runtime} JIT (tiered{(pgo ? ", dynamic PGO" : string.Empty)})" : $"{runtime} JIT (full opt, non-tiered)";
        }
    }

    public static string GarbageCollector
    {
        get
        {
            var kind = GCSettings.IsServerGC ? "Server" : "Workstation";
            var concurrent = AppContext.GetData("System.GC.Concurrent") is not bool c || c;
            return $"{kind}{(concurrent ? ", concurrent" : string.Empty)}";
        }
    }

    public static bool DebuggerAttached => Debugger.IsAttached;

    public static bool HighResolutionTimer => Stopwatch.IsHighResolution;

    public static long TimerFrequency => Stopwatch.Frequency;

    public static string AppVersion =>
        typeof(RuntimeInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(RuntimeInfo).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";
}

/// <summary>Sink that prevents results from being optimized away.</summary>
public static class Blackhole
{
    private static ulong _sink;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Consume(ulong value) => Volatile.Write(ref _sink, _sink ^ value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Consume(double value) => Consume((ulong)BitConverter.DoubleToInt64Bits(value));
}

/// <summary>SplitMix64 / xoshiro256** generator: fast, deterministic on every platform.</summary>
public struct DeterministicRandom
{
    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    public DeterministicRandom(ulong seed)
    {
        _s0 = SplitMix(ref seed);
        _s1 = SplitMix(ref seed);
        _s2 = SplitMix(ref seed);
        _s3 = SplitMix(ref seed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong NextUInt64()
    {
        var result = ulong.RotateLeft(_s1 * 5, 7) * 9;
        var t = _s1 << 17;
        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = ulong.RotateLeft(_s3, 45);
        return result;
    }

    public uint NextUInt32() => (uint)(NextUInt64() >> 32);

    /// <summary>Uniform integer in [0, maxExclusive) (Lemire's method, deterministic).</summary>
    public int NextInt(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        return (int)((NextUInt64() >> 32) * (ulong)maxExclusive >> 32);
    }

    /// <summary>Uniform double in [0, 1) with 53 random bits.</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    public float NextSingle() => (NextUInt64() >> 40) * (1.0f / (1U << 24));

    public void Fill(Span<byte> buffer)
    {
        var i = 0;
        for (; i + 8 <= buffer.Length; i += 8)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(buffer[i..], NextUInt64());
        }

        if (i < buffer.Length)
        {
            var last = NextUInt64();
            for (; i < buffer.Length; i++)
            {
                buffer[i] = (byte)last;
                last >>= 8;
            }
        }
    }

    private static ulong SplitMix(ref ulong state)
    {
        var z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>FNV-1a 64-bit hashing helpers for output checksums.</summary>
public static class Fnv
{
    public const ulong OffsetBasis = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    public static ulong Hash(ReadOnlySpan<byte> data, ulong hash = OffsetBasis)
    {
        foreach (var b in data)
        {
            hash = (hash ^ b) * Prime;
        }

        return hash;
    }

    public static ulong Hash<T>(ReadOnlySpan<T> data, ulong hash = OffsetBasis)
        where T : unmanaged => Hash(MemoryMarshal.AsBytes(data), hash);
}
