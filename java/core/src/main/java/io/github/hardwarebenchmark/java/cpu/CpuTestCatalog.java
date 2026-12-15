package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelRunner;
import io.github.hardwarebenchmark.java.core.KernelSpec;
import io.github.hardwarebenchmark.java.core.KernelTest;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.SampleStatistics;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import io.github.hardwarebenchmark.java.core.DataSeries;
import java.util.ArrayList;
import java.util.List;

/** The CPU tests, with the .NET engine's ids, units and parameters (so scores and comparisons line up). */
public final class CpuTestCatalog {
    private CpuTestCatalog() {
    }

    private static final class Workload {
        final String key;
        final String name;
        final String unit;
        final double divisor;
        final String description;
        final KernelSpec.Factory factory;
        final KernelSpec.Parallelism multiThreadModel;
        final String[] parameters;

        Workload(String key, String name, String unit, double divisor, String description, KernelSpec.Factory factory,
                KernelSpec.Parallelism multiThreadModel, String... parameters) {
            this.key = key;
            this.name = name;
            this.unit = unit;
            this.divisor = divisor;
            this.description = description;
            this.factory = factory;
            this.multiThreadModel = multiThreadModel;
            this.parameters = parameters;
        }
    }

    private static final KernelSpec.Parallelism COPIES = KernelSpec.Parallelism.IndependentCopies;

    private static final Workload[] PORTABLE = {
        new Workload("integer", "Integer arithmetic", "Mops/s", 1e6,
                "Hashing, rotations, division, popcount and unpredictable branches (16 nominal ops per element).",
                context -> new IntegerKernel(), COPIES,
                "elements", Integer.toString(IntegerKernel.ELEMENTS), "rounds", Integer.toString(IntegerKernel.ROUNDS)),
        new Workload("nbody", "Floating point (N-body FP64)", "Minteractions/s", 1e6,
                "Gravitational N-body step in double precision (sqrt and division per interaction).",
                context -> new NBodyKernel(), COPIES,
                "bodies", Integer.toString(NBodyKernel.BODIES), "steps", Integer.toString(NBodyKernel.STEPS)),
        new Workload("fft", "Complex math (FFT)", "GFLOPS", 1e9,
                "Radix-2 complex FFT, forward and inverse, double precision (5·N·log2N flops).",
                context -> new FftKernel(), COPIES, "points", Integer.toString(FftKernel.SIZE)),
        new Workload("sgemm", "Matrix multiplication (SGEMM)", "GFLOPS", 1e9,
                "Single precision 256×256×256 matrix product, row-blocked loop for the compiler's auto-vectorizer.",
                context -> new SgemmKernel(), COPIES, "n", Integer.toString(SgemmKernel.SIZE)),
        new Workload("compression", "Compression (LZ77)", "MB/s", 1e6,
                "Compress + decompress round trip of a 1 MiB text-like corpus.",
                context -> new CompressionKernel(), COPIES, "corpusBytes", Integer.toString(CompressionKernel.CORPUS_SIZE)),
        new Workload("aes", "AES-256-CTR (portable)", "MB/s", 1e6,
                "AES-256 in counter mode with T-tables, pure Java code.",
                context -> new AesKernels.Software(), COPIES, "bufferBytes", Integer.toString(AesKernels.BUFFER_SIZE)),
        new Workload("sha256", "SHA-256 (portable)", "MB/s", 1e6,
                "FIPS 180-4 SHA-256 over a 256 KiB buffer, pure Java code.",
                context -> new Sha256Kernels.Portable(), COPIES, "bufferBytes", Integer.toString(Sha256Kernels.BUFFER_SIZE)),
        new Workload("image", "Image processing", "Mpixels/s", 1e6,
                "Separable Gaussian blur (fixed point) and Sobel edge detection on a 1024×512 RGBA image.",
                context -> new ImageKernel(), COPIES,
                "width", Integer.toString(ImageKernel.WIDTH), "height", Integer.toString(ImageKernel.HEIGHT)),
        new Workload("raytrace", "CPU rendering (ray tracing)", "Mrays/s", 1e6,
                "Whitted ray tracer with shadows and reflections, 192×108, 2×2 supersampling.",
                context -> new RayTracerKernel(), COPIES,
                "width", Integer.toString(RayTracerKernel.WIDTH), "height", Integer.toString(RayTracerKernel.HEIGHT)),
        new Workload("sort", "Sorting (introsort)", "Mkeys/s", 1e6,
                "Introsort of 256K random 64-bit keys.",
                context -> new SortKernel(), COPIES, "keys", Integer.toString(SortKernel.KEYS)),
        new Workload("parallel", "Parallel tasks (N-Queens)", "Mnodes/s", 1e6,
                "N-Queens(11) backtracking split into subproblems; multi-threaded runs schedule them dynamically over a thread pool.",
                context -> new NQueensKernel(context.threads), KernelSpec.Parallelism.SharedWork, "n", Integer.toString(NQueensKernel.N)),
        new Workload("simd", "SIMD vector math (auto-vectorized)", "GFLOPS", 1e9,
                "Degree-15 polynomial evaluation written for the compiler's auto-vectorizer (no SIMD API is used).",
                context -> new SimdPolynomialKernel(), COPIES,
                "length", Integer.toString(SimdPolynomialKernel.LENGTH), "degree", Integer.toString(SimdPolynomialKernel.DEGREE)),
    };

    public static List<BenchmarkTest> create(ExecutionProfile profile) {
        List<BenchmarkTest> tests = new ArrayList<>();
        for (Workload w : PORTABLE) {
            tests.add(portable(w, ThreadingMode.SingleThread));
        }
        for (Workload w : PORTABLE) {
            tests.add(portable(w, ThreadingMode.MultiThread));
        }
        ThreadingMode[] threadings = profile.includeDeepAnalysis
                ? new ThreadingMode[] {ThreadingMode.SingleThread, ThreadingMode.MultiThread}
                : new ThreadingMode[] {ThreadingMode.SingleThread};
        for (ThreadingMode threading : threadings) {
            tests.add(accelerated("aes", "AES-256-CTR (platform crypto)", AesKernels.Platform.providerName(), threading,
                    context -> new AesKernels.Platform()));
            tests.add(accelerated("sha256", "SHA-256 (OS crypto library)", Sha256Kernels.Platform.providerName(), threading,
                    context -> new Sha256Kernels.Platform()));
        }
        if (profile.includeDeepAnalysis) {
            tests.add(new ThreadScalingTest());
        }
        return tests;
    }

    private static BenchmarkTest portable(Workload w, ThreadingMode threading) {
        boolean st = threading == ThreadingMode.SingleThread;
        TestDefinition definition = new TestDefinition("cpu." + (st ? "st" : "mt") + "." + w.key, BenchmarkCategory.Cpu,
                w.name + " (" + (st ? "single-core" : "multi-core") + ")", w.unit, MetricDirection.HigherIsBetter,
                WorkloadClass.Portable, threading, st ? ScoreKind.CpuSingleCore : ScoreKind.CpuMultiCore, w.description);
        KernelSpec spec = new KernelSpec(w.factory);
        spec.parallelism = st ? COPIES : w.multiThreadModel;
        spec.unitDivisor = w.divisor;
        for (int i = 0; i + 1 < w.parameters.length; i += 2) {
            spec.parameters.put(w.parameters[i], w.parameters[i + 1]);
        }
        return new KernelTest(definition, spec);
    }

    private static BenchmarkTest accelerated(String key, String name, String variant, ThreadingMode threading, KernelSpec.Factory factory) {
        boolean st = threading == ThreadingMode.SingleThread;
        TestDefinition definition = new TestDefinition("cpu.isa." + key + "." + (st ? "st" : "mt"), 1, BenchmarkCategory.Cpu,
                name + " (" + (st ? "single-core" : "multi-core") + ")", "MB/s", MetricDirection.HigherIsBetter,
                WorkloadClass.Accelerated, threading, null,
                "Platform crypto provider (hardware instructions where the provider uses them). Reported separately and not part of the scores.",
                variant);
        KernelSpec spec = new KernelSpec(factory);
        spec.unitDivisor = 1e6;
        spec.parameters.put("variant", variant);
        return new KernelTest(definition, spec);
    }

    /** Throughput with 1, 2, 4 ... N threads; efficiency = speed-up / threads at N threads (Extended mode). */
    static final class ThreadScalingTest implements BenchmarkTest {
        private final TestDefinition definition = new TestDefinition("cpu.scaling.raytrace", BenchmarkCategory.Cpu,
                "Thread scaling efficiency (ray tracing)", "%", MetricDirection.HigherIsBetter, WorkloadClass.Portable,
                ThreadingMode.MultiThread, null, "Throughput with 1, 2, 4 ... N threads; efficiency = speed-up / threads at N threads.");

        @Override
        public TestDefinition definition() {
            return definition;
        }

        @Override
        public Availability checkAvailability(EngineEnvironment environment) {
            return environment.logicalProcessors > 1 ? Availability.SUPPORTED : Availability.unsupported("Only one logical processor is available.");
        }

        @Override
        public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
            int steps = (int) Math.ceil(Math.log(Math.max(2, environment.logicalProcessors)) / Math.log(2)) + 1;
            return (profile.warmUpSeconds + (profile.targetIterationSeconds * 3)) * steps;
        }

        @Override
        public TestResult run(TestContext context) {
            long start = System.nanoTime();
            List<Integer> counts = new ArrayList<>();
            for (int t = 1; t < context.threadCount; t *= 2) {
                counts.add(t);
            }
            counts.add(context.threadCount);
            KernelSpec spec = new KernelSpec(c -> new RayTracerKernel());
            spec.unitDivisor = 1e6;
            ExecutionProfile profile = context.profile;
            List<double[]> points = new ArrayList<>();
            double[] efficiencies = new double[counts.size()];
            double single = 0;
            KernelValidation validation = KernelValidation.NOT_RUN;
            for (int i = 0; i < counts.size(); i++) {
                int threads = counts.get(i);
                KernelRunner.Measurement m = KernelRunner.measure(spec, threads, withIterations(profile, 3), v -> { }, context.log, context.token);
                final int done = i + 1;
                context.progress.accept(done / (double) counts.size());
                validation = KernelValidation.combine(validation, m.validation);
                double median = SampleStatistics.compute(m.iterationValues).median;
                if (threads == 1) {
                    single = median;
                }
                double speedup = single > 0 ? median / single : 0;
                points.add(new double[] {threads, speedup});
                efficiencies[i] = speedup / threads * 100;
            }
            TestResult result = new TestResult(definition);
            result.threads = context.threadCount;
            result.setSamples(new double[] {efficiencies[efficiencies.length - 1]});
            result.setValidation(validation);
            result.series.add(new DataSeries("speedup", "Speed-up vs. threads", "threads", "×", points));
            StringBuilder threadCounts = new StringBuilder();
            for (int i = 0; i < counts.size(); i++) {
                result.secondaryMetrics.add(new SecondaryMetric("efficiency." + counts.get(i), "Efficiency @ " + counts.get(i) + " threads", efficiencies[i], "%"));
                threadCounts.append(i == 0 ? "" : ",").append(counts.get(i));
            }
            result.info.put("threadCounts", threadCounts.toString());
            result.durationSeconds = (System.nanoTime() - start) / 1e9;
            return result;
        }

        private static ExecutionProfile withIterations(ExecutionProfile profile, int iterations) {
            return profile.withIterations(iterations);
        }
    }
}
