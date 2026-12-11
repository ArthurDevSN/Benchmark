using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Cpu.Kernels;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Cpu;

/// <summary>Builds the CPU test plan. Every portable workload runs single-threaded and multi-threaded.</summary>
public static class CpuTestCatalog
{
    private sealed record Workload(string Key, string Name, string Unit, double Divisor, string Description, Func<KernelCreationContext, IComputeKernel> Factory, ParallelismModel MultiThreadModel = ParallelismModel.IndependentCopies, IReadOnlyDictionary<string, string>? Parameters = null);

    private static readonly Workload[] PortableWorkloads =
    [
        new("integer", "Integer arithmetic", "Mops/s", 1e6, "Hashing, rotations, division, popcount and unpredictable branches (16 nominal ops per element).", _ => new IntegerKernel(), Parameters: Params(("elements", IntegerKernel.Elements), ("rounds", IntegerKernel.Rounds))),
        new("nbody", "Floating point (N-body FP64)", "Minteractions/s", 1e6, "Gravitational N-body step in double precision (sqrt and division per interaction).", _ => new NBodyKernel(), Parameters: Params(("bodies", NBodyKernel.Bodies), ("steps", NBodyKernel.Steps))),
        new("fft", "Complex math (FFT)", "GFLOPS", 1e9, "Radix-2 complex FFT, forward and inverse, double precision (5·N·log2N flops).", _ => new FftKernel(), Parameters: Params(("points", FftKernel.Size))),
        new("sgemm", "Matrix multiplication (SGEMM)", "GFLOPS", 1e9, "Single precision 256×256×256 matrix product, register-blocked Vector<T> kernel.", _ => new SgemmKernel(), Parameters: Params(("n", SgemmKernel.Size))),
        new("compression", "Compression (LZ77)", "MB/s", 1e6, "Compress + decompress round trip of a 1 MiB text-like corpus.", _ => new CompressionKernel(), Parameters: Params(("corpusBytes", CompressionKernel.CorpusSize))),
        new("aes", "AES-256-CTR (portable)", "MB/s", 1e6, "AES-256 in counter mode with T-tables, pure managed code.", _ => new AesSoftwareKernel(), Parameters: Params(("bufferBytes", AesSoftwareKernel.BufferSize))),
        new("sha256", "SHA-256 (portable)", "MB/s", 1e6, "FIPS 180-4 SHA-256 over a 256 KiB buffer, pure managed code.", _ => new Sha256ManagedKernel(), Parameters: Params(("bufferBytes", Sha256ManagedKernel.BufferSize))),
        new("image", "Image processing", "Mpixels/s", 1e6, "Separable Gaussian blur (fixed point) and Sobel edge detection on a 1024×512 RGBA image.", _ => new ImageKernel(), Parameters: Params(("width", ImageKernel.Width), ("height", ImageKernel.Height))),
        new("raytrace", "CPU rendering (ray tracing)", "Mrays/s", 1e6, "Whitted ray tracer with shadows and reflections, 192×108, 2×2 supersampling.", _ => new RayTracerKernel(), Parameters: Params(("width", RayTracerKernel.Width), ("height", RayTracerKernel.Height))),
        new("sort", "Sorting (introsort)", "Mkeys/s", 1e6, "Introsort of 256K random 64-bit keys.", _ => new SortKernel(), Parameters: Params(("keys", SortKernel.Keys))),
        new("parallel", "Parallel tasks (N-Queens)", "Mnodes/s", 1e6, "N-Queens(11) backtracking split into subproblems; multi-threaded runs use fork/join work stealing.", ctx => new NQueensKernel(ctx.Threads), ParallelismModel.SharedWork, Params(("n", NQueensKernel.N))),
        new("simd", "SIMD vector math (Vector<T>)", "GFLOPS", 1e9, "Degree-15 polynomial evaluation with portable Vector<T> (width chosen by the runtime).", _ => new SimdPolynomialKernel(SimdPath.PortableVector), Parameters: Params(("length", SimdPolynomialKernel.Length), ("degree", SimdPolynomialKernel.Degree))),
    ];

    public static IReadOnlyList<IBenchmarkTest> Create(ExecutionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var tests = new List<IBenchmarkTest>();
        foreach (var w in PortableWorkloads)
        {
            tests.Add(Portable(w, ThreadingMode.SingleThread));
        }

        foreach (var w in PortableWorkloads)
        {
            tests.Add(Portable(w, ThreadingMode.MultiThread));
        }

        var threadings = profile.IncludeDeepAnalysis
            ? new[] { ThreadingMode.SingleThread, ThreadingMode.MultiThread }
            : new[] { ThreadingMode.SingleThread };
        foreach (var threading in threadings)
        {
            tests.Add(Simd(SimdPath.Vector128, "v128", "SIMD 128-bit (SSE / NEON)", threading));
            tests.Add(Simd(SimdPath.Avx2Fma, "avx2", "SIMD AVX2 + FMA3", threading));
            tests.Add(Simd(SimdPath.Avx512, "avx512", "SIMD AVX-512F", threading));
            tests.Add(Accelerated("aes", "AES-256-CTR (hardware AES)", "MB/s", 1e6, AesHardwareKernel.VariantName, threading,
                _ => new AesHardwareKernel(),
                _ => AesHardwareKernel.IsSupported ? TestAvailability.Supported : TestAvailability.Unsupported("The processor does not expose AES instructions (AES-NI / ARMv8 AES).")));
            tests.Add(Accelerated("sha256", "SHA-256 (OS crypto library)", "MB/s", 1e6, "Platform", threading,
                _ => new Sha256PlatformKernel(), null));
        }

        if (profile.IncludeDeepAnalysis)
        {
            tests.Add(new ThreadScalingTest());
        }

        return tests;
    }

    private static IBenchmarkTest Portable(Workload w, ThreadingMode threading)
    {
        var st = threading == ThreadingMode.SingleThread;
        var definition = new TestDefinition
        {
            Id = $"cpu.{(st ? "st" : "mt")}.{w.Key}",
            Version = 1,
            Category = BenchmarkCategory.Cpu,
            Name = $"{w.Name} ({(st ? "single-core" : "multi-core")})",
            Unit = w.Unit,
            Class = WorkloadClass.Portable,
            Threading = threading,
            ScoreKind = st ? ScoreKind.CpuSingleCore : ScoreKind.CpuMultiCore,
            Description = w.Description,
        };
        var spec = new KernelSpec
        {
            Factory = w.Factory,
            Parallelism = st ? ParallelismModel.IndependentCopies : w.MultiThreadModel,
            UnitDivisor = w.Divisor,
            Parameters = w.Parameters ?? new Dictionary<string, string>(),
        };
        return new KernelTest(definition, spec);
    }

    private static IBenchmarkTest Simd(SimdPath path, string key, string name, ThreadingMode threading) =>
        Accelerated(key, name, "GFLOPS", 1e9, SimdPolynomialKernel.IsSupported(path) ? SimdPolynomialKernel.Describe(path) : path.ToString(), threading,
            _ => new SimdPolynomialKernel(path),
            _ => SimdPolynomialKernel.IsSupported(path)
                ? TestAvailability.Supported
                : TestAvailability.Unsupported($"{SimdPolynomialKernel.Describe(path)} is not supported by this processor or runtime."));

    private static IBenchmarkTest Accelerated(string key, string name, string unit, double divisor, string variant, ThreadingMode threading,
        Func<KernelCreationContext, IComputeKernel> factory, Func<EngineEnvironment, TestAvailability>? availability)
    {
        var st = threading == ThreadingMode.SingleThread;
        var definition = new TestDefinition
        {
            Id = $"cpu.isa.{key}.{(st ? "st" : "mt")}",
            Version = 1,
            Category = BenchmarkCategory.Cpu,
            Name = $"{name} ({(st ? "single-core" : "multi-core")})",
            Unit = unit,
            Class = WorkloadClass.Accelerated,
            Threading = threading,
            ScoreKind = null,
            Variant = variant,
            Description = "Architecture-specific path. Reported separately and not part of the scores.",
        };
        var spec = new KernelSpec
        {
            Factory = factory,
            UnitDivisor = divisor,
            Parameters = new Dictionary<string, string> { ["variant"] = variant },
        };
        return new KernelTest(definition, spec, availability);
    }

    private static Dictionary<string, string> Params(params (string Key, int Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Thread scaling sweep of the ray tracer (1, 2, 4 ... N threads). Extended mode only, informational.</summary>
    private sealed class ThreadScalingTest : IBenchmarkTest
    {
        public TestDefinition Definition { get; } = new()
        {
            Id = "cpu.scaling.raytrace",
            Version = 1,
            Category = BenchmarkCategory.Cpu,
            Name = "Thread scaling efficiency (ray tracing)",
            Unit = "%",
            Class = WorkloadClass.Portable,
            Threading = ThreadingMode.MultiThread,
            ScoreKind = null,
            Description = "Throughput with 1, 2, 4 ... N threads; efficiency = speed-up / threads at N threads.",
        };

        public TestAvailability CheckAvailability(EngineEnvironment environment) =>
            environment.LogicalProcessors > 1 ? TestAvailability.Supported : TestAvailability.Unsupported("Only one logical processor is available.");

        public TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment)
        {
            var steps = (int)Math.Ceiling(Math.Log2(Math.Max(2, environment.LogicalProcessors))) + 1;
            return (profile.WarmUp + (profile.TargetIterationTime * 3)) * steps;
        }

        public Task<TestResult> RunAsync(TestExecutionContext context) =>
            Task.Factory.StartNew(() => Run(context), context.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        private TestResult Run(TestExecutionContext context)
        {
            var watch = Stopwatch.StartNew();
            var counts = new List<int>();
            for (var t = 1; t < context.ThreadCount; t *= 2)
            {
                counts.Add(t);
            }

            counts.Add(context.ThreadCount);
            var spec = new KernelSpec { Factory = _ => new RayTracerKernel(), UnitDivisor = 1e6 };
            var profile = context.Profile with { Iterations = 3 };
            var points = new List<DataPoint>();
            var efficiencies = new List<double>();
            double single = 0;
            var validation = KernelValidation.NotRun;
            for (var i = 0; i < counts.Count; i++)
            {
                var m = KernelRunner.Measure(spec, counts[i], profile, context.PinThreads, null, context.Log, context.CancellationToken);
                context.Progress?.Report((i + 1.0) / counts.Count);
                validation = KernelValidation.Combine(validation, m.Validation);
                var median = SampleStatistics.Compute(m.IterationValues).Median;
                if (counts[i] == 1)
                {
                    single = median;
                }

                var speedup = single > 0 ? median / single : 0;
                points.Add(new DataPoint(counts[i], speedup));
                efficiencies.Add(speedup / counts[i] * 100);
            }

            var final = efficiencies[^1];
            return new TestResult
            {
                TestId = Definition.Id,
                TestVersion = Definition.Version,
                Category = Definition.Category,
                Name = Definition.Name,
                Unit = Definition.Unit,
                Direction = MetricDirection.HigherIsBetter,
                Class = Definition.Class,
                Threading = Definition.Threading,
                Threads = context.ThreadCount,
                Samples = [final],
                Statistics = SampleStatistics.Compute([final]),
                Validation = validation.Status,
                ValidationMessage = validation.Message,
                Series =
                [
                    new DataSeries { Key = "speedup", Name = "Speed-up vs. threads", XUnit = "threads", YUnit = "×", Points = points },
                ],
                SecondaryMetrics = counts.Select((c, idx) => new SecondaryMetric($"efficiency.{c}", $"Efficiency @ {c} threads", efficiencies[idx], "%")).ToList(),
                Info = new Dictionary<string, string> { ["threadCounts"] = string.Join(",", counts) },
                Duration = watch.Elapsed,
            };
        }
    }
}
