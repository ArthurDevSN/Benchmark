package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.cpu.CpuTestCatalog;
import io.github.hardwarebenchmark.java.device.DeviceIdentity;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.gpu.GpuTestCatalog;
import io.github.hardwarebenchmark.java.memory.MemoryTestCatalog;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.storage.StorageTestCatalog;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Objects;
import java.util.function.Consumer;

/**
 * Runs a benchmark suite, as the .NET BenchmarkOrchestrator: captures the hardware and the execution conditions, runs
 * the tests one at a time (CPU, GPU, memory, storage), reports progress with an estimate of the remaining time,
 * honours cancellation, scores the results with the versioned scoring model and seals the run with an integrity
 * hash. Call it from a background thread: it blocks until the run is over.
 */
public final class BenchmarkOrchestrator {
    public static final String SUITE_VERSION = "HB-SUITE-1";
    private static final BenchmarkCategory[] CATEGORY_ORDER = {
        BenchmarkCategory.Cpu, BenchmarkCategory.Gpu, BenchmarkCategory.Memory, BenchmarkCategory.Storage,
    };
    private static final long PROGRESS_THROTTLE_NANOS = 100_000_000L;

    /** Receives progress reports on the thread that runs the benchmark. */
    public interface ProgressListener {
        void onProgress(BenchmarkProgress progress);
    }

    private final BenchmarkPlatform platform;
    private final ScoringModel scoring;
    private final Consumer<String> log;

    public BenchmarkOrchestrator(BenchmarkPlatform platform, ScoringModel scoring, Consumer<String> log) {
        this.platform = Objects.requireNonNull(platform);
        this.scoring = Objects.requireNonNull(scoring);
        this.log = log != null ? log : message -> { };
    }

    public ScoringModel scoring() {
        return scoring;
    }

    /** A test of a plan, with whether this device can run it. */
    public static final class PlannedTest {
        public final BenchmarkCategory category;
        public final TestDefinition definition;
        public final Availability availability;

        PlannedTest(BenchmarkCategory category, TestDefinition definition, Availability availability) {
            this.category = category;
            this.definition = definition;
            this.availability = availability;
        }
    }

    /**
     * The tests a request would run, in run order, with whether this device supports them: the plans are built (the GPU
     * context is probed, the storage folder is checked) but nothing is measured and no test file is written.
     */
    public List<PlannedTest> describePlan(BenchmarkRequest request) {
        ExecutionProfile profile = ExecutionProfile.of(request.mode);
        EngineEnvironment environment = platform.detectEnvironment();
        ExecutionConditions conditions = new ExecutionConditions();
        List<AutoCloseable> plans = new ArrayList<>();
        List<PlannedTest> planned = new ArrayList<>();
        try {
            for (BenchmarkCategory category : CATEGORY_ORDER) {
                if (!request.categories.contains(category)) {
                    continue;
                }
                List<BenchmarkTest> tests;
                try {
                    tests = createPlan(category, profile, environment, request, conditions, plans);
                } catch (Exception | OutOfMemoryError ex) {
                    log.accept("Could not prepare the " + category + " tests: " + ex);
                    continue;
                }
                for (BenchmarkTest test : tests) {
                    if (selected(request, test.definition())) {
                        planned.add(new PlannedTest(category, test.definition(), test.checkAvailability(environment)));
                    }
                }
            }
        } finally {
            for (AutoCloseable plan : plans) {
                try {
                    plan.close();
                } catch (Exception ex) {
                    log.accept("Cleanup of the storage tests failed: " + ex);
                }
            }
        }
        return planned;
    }

    public BenchmarkRun run(BenchmarkRequest request, ProgressListener progress, CancellationToken token) {
        ProgressListener listener = progress != null ? progress : value -> { };
        CancellationToken cancellation = token != null ? token : new CancellationToken();
        long startedAt = System.currentTimeMillis();
        long clock = System.nanoTime();
        List<String> runWarnings = new ArrayList<>();
        List<BenchmarkCategory> categories = new ArrayList<>();
        for (BenchmarkCategory category : CATEGORY_ORDER) {
            if (request.categories.contains(category)) {
                categories.add(category);
            }
        }
        ExecutionProfile profile = ExecutionProfile.of(request.mode);
        log.accept("Benchmark started: " + join(categories) + ", mode " + request.mode);

        listener.onProgress(BenchmarkProgress.simple(BenchmarkProgress.Phase.Preparing, "Reading hardware information", 0, elapsed(clock), null));
        HardwareSnapshot hardware = captureHardware(runWarnings);
        EngineEnvironment environment = platform.detectEnvironment();

        List<TestResult> results = new ArrayList<>();
        Map<String, Integer> planOrder = new HashMap<>();
        List<AutoCloseable> plans = new ArrayList<>();
        boolean cancelled = false;
        ExecutionConditions conditions = RunConditions.capture(hardware, safePower(new PowerInfo()), platform.runtime(),
                platform.debuggerAttached(), environment.logicalProcessors);
        conditions.warnings.addAll(runWarnings);
        try {
            List<BenchmarkTest> runnable = new ArrayList<>();
            List<Double> estimates = new ArrayList<>();
            for (BenchmarkCategory category : categories) {
                List<BenchmarkTest> tests;
                try {
                    tests = createPlan(category, profile, environment, request, conditions, plans);
                } catch (CancellationToken.CancelledException ex) {
                    throw ex;
                } catch (Exception | OutOfMemoryError ex) {
                    log.accept("Could not prepare the " + category + " tests: " + ex);
                    conditions.warnings.add(category + " tests could not be prepared: " + message(ex));
                    continue;
                }
                for (BenchmarkTest test : tests) {
                    TestDefinition definition = test.definition();
                    if (!selected(request, definition)) {
                        continue;
                    }
                    if (!planOrder.containsKey(definition.id)) {
                        planOrder.put(definition.id, planOrder.size());
                    }
                    Availability availability = test.checkAvailability(environment);
                    if (availability.supported) {
                        runnable.add(test);
                        estimates.add(test.estimateSeconds(profile, environment));
                    } else {
                        results.add(TestResult.notExecuted(definition, TestOutcome.Unsupported, availability.reason));
                    }
                }
            }
            cancelled = runTests(runnable, estimates, profile, environment, request, results, listener, clock, cancellation);
        } catch (CancellationToken.CancelledException ex) {
            if (!cancellation.isCancellationRequested()) {
                throw ex;
            }
            cancelled = true;
        } finally {
            for (AutoCloseable plan : plans) {
                try {
                    plan.close();
                } catch (Exception ex) {
                    log.accept("Cleanup of the storage tests failed: " + ex);
                }
            }
        }

        // Unsupported tests are recorded while the plans are built, the others when they run or are cancelled: list
        // every test in plan order (stable sort), so that the reports do not start with the unsupported ones.
        List<TestResult> ordered = new ArrayList<>(results);
        ordered.sort((a, b) -> Integer.compare(order(planOrder, a), order(planOrder, b)));

        listener.onProgress(BenchmarkProgress.simple(BenchmarkProgress.Phase.Finishing, "Computing scores", 1, elapsed(clock), null));
        conditions.powerAtEnd = safePower(null);

        BenchmarkRun run = new BenchmarkRun();
        run.startedAtMillis = startedAt;
        run.mode = request.mode;
        run.categories = categories;
        run.suiteVersion = SUITE_VERSION;
        run.scoringModelVersion = scoring.version();
        run.appVersion = platform.runtime().appVersion;
        run.device = DeviceIdentity.create(hardware);
        run.hardware = hardware;
        run.conditions = conditions;
        run.tests = ordered;
        run.scores = scoring.computeScores(ordered, request.mode, categories);
        run.status = determineStatus(cancelled, ordered, categories);
        run.notes = request.notes;
        if (!scoring.references.isCalibrated()) {
            run.statusMessage = "The scoring reference set is not calibrated: results are measured but not scored.";
        }
        run.finishedAtMillis = System.currentTimeMillis();
        run.integrityHash = ReportSerializer.computeIntegrityHash(run);
        log.accept("Benchmark finished: " + run.status + ", " + ordered.size() + " tests");
        listener.onProgress(BenchmarkProgress.simple(BenchmarkProgress.Phase.Completed, null, 1, elapsed(clock), 0.0));
        return run;
    }

    private List<BenchmarkTest> createPlan(BenchmarkCategory category, ExecutionProfile profile, EngineEnvironment environment,
            BenchmarkRequest request, ExecutionConditions conditions, List<AutoCloseable> plans) {
        switch (category) {
            case Cpu:
                return CpuTestCatalog.create(profile);
            case Gpu:
                GpuTestCatalog.Plan gpu = GpuTestCatalog.plan(environment, request.gpu, log);
                conditions.warnings.addAll(gpu.warnings);
                return gpu.tests;
            case Memory:
                return MemoryTestCatalog.create(profile, environment);
            case Storage:
                StorageTestCatalog.Plan storage = StorageTestCatalog.create(profile, environment, platform.storageIo(), request.storage, log);
                plans.add(storage);
                try {
                    conditions.storageTarget = platform.resolveStorageDevice(storage.session.directory.getAbsolutePath());
                } catch (RuntimeException ex) {
                    log.accept("The storage device could not be identified: " + ex);
                }
                return storage.tests;
            default:
                throw new IllegalArgumentException("Unknown category " + category);
        }
    }

    private boolean runTests(List<BenchmarkTest> runnable, List<Double> estimates, ExecutionProfile profile, EngineEnvironment environment,
            BenchmarkRequest request, List<TestResult> results, ProgressListener listener, long clock, CancellationToken token) {
        double totalEstimate = 0;
        for (double estimate : estimates) {
            totalEstimate += estimate;
        }
        double doneEstimate = 0;
        double doneActual = 0;
        int logical = Math.max(1, environment.logicalProcessors);
        int threads = Math.min(Math.max(request.threads != null ? request.threads : environment.logicalProcessors, 1), logical);
        for (int i = 0; i < runnable.size(); i++) {
            BenchmarkTest test = runnable.get(i);
            TestDefinition definition = test.definition();
            if (token.isCancellationRequested()) {
                markCancelled(runnable, i, results);
                return true;
            }
            ProgressSnapshot snapshot = new ProgressSnapshot(definition, i + 1, runnable.size(), estimates.get(i), totalEstimate,
                    doneEstimate, doneActual, clock);
            listener.onProgress(snapshot.at(0));
            long[] lastReport = {0};
            long testClock = System.nanoTime();
            TestContext context = new TestContext(profile, environment, token, threads, fraction -> {
                long now = System.nanoTime();
                synchronized (lastReport) {
                    if (now - lastReport[0] < PROGRESS_THROTTLE_NANOS) {
                        return;
                    }
                    lastReport[0] = now;
                }
                listener.onProgress(snapshot.at(fraction));
            }, log);

            TestResult result;
            try {
                log.accept("Running " + definition.versionedId());
                result = test.run(context);
            } catch (CancellationToken.CancelledException ex) {
                if (token.isCancellationRequested()) {
                    markCancelled(runnable, i, results);
                    return true;
                }
                result = TestResult.notExecuted(definition, TestOutcome.Failed, message(ex));
            } catch (Exception | OutOfMemoryError | StackOverflowError ex) {
                log.accept("Test " + definition.versionedId() + " failed: " + ex);
                result = TestResult.notExecuted(definition, TestOutcome.Failed, message(ex));
            }
            results.add(result);
            listener.onProgress(snapshot.at(1).withCompletedTest(result));
            doneEstimate += estimates.get(i);
            doneActual += (System.nanoTime() - testClock) / 1e9;
        }
        return false;
    }

    /** Progress of one test inside the whole run, with the remaining time corrected by the pace measured so far. */
    private static final class ProgressSnapshot {
        private final TestDefinition definition;
        private final int index;
        private final int count;
        private final double estimate;
        private final double totalEstimate;
        private final double doneEstimate;
        private final double doneActual;
        private final long clock;

        ProgressSnapshot(TestDefinition definition, int index, int count, double estimate, double totalEstimate, double doneEstimate,
                double doneActual, long clock) {
            this.definition = definition;
            this.index = index;
            this.count = count;
            this.estimate = estimate;
            this.totalEstimate = totalEstimate;
            this.doneEstimate = doneEstimate;
            this.doneActual = doneActual;
            this.clock = clock;
        }

        BenchmarkProgress at(double fraction) {
            fraction = Math.min(1, Math.max(0, fraction));
            double overall = totalEstimate > 0 ? (doneEstimate + fraction * estimate) / totalEstimate : 0;
            double pace = doneEstimate > 0 ? Math.min(4, Math.max(0.5, doneActual / doneEstimate)) : 1;
            double remaining = Math.max(0, totalEstimate - doneEstimate - fraction * estimate) * pace;
            return new BenchmarkProgress(BenchmarkProgress.Phase.Running, null, definition.id, definition.name, definition.category, index, count,
                    fraction, overall, elapsed(clock), remaining, null);
        }
    }

    private static void markCancelled(List<BenchmarkTest> runnable, int from, List<TestResult> results) {
        for (int i = from; i < runnable.size(); i++) {
            results.add(TestResult.notExecuted(runnable.get(i).definition(), TestOutcome.Cancelled, "The run was cancelled."));
        }
    }

    static RunStatus determineStatus(boolean cancelled, List<TestResult> results, List<BenchmarkCategory> categories) {
        if (cancelled) {
            return RunStatus.Cancelled;
        }
        int completed = 0;
        boolean failed = false;
        for (TestResult result : results) {
            completed += result.outcome == TestOutcome.Completed ? 1 : 0;
            failed |= result.outcome == TestOutcome.Failed;
        }
        if (completed == 0) {
            return RunStatus.Failed;
        }
        boolean missingCategory = false;
        for (BenchmarkCategory category : categories) {
            boolean any = false;
            for (TestResult result : results) {
                any |= result.definition.category == category && result.outcome == TestOutcome.Completed;
            }
            missingCategory |= !any;
        }
        return failed || missingCategory ? RunStatus.Partial : RunStatus.Completed;
    }

    private static boolean selected(BenchmarkRequest request, TestDefinition definition) {
        if (request.testFilter.isEmpty()) {
            return true;
        }
        String id = definition.id.toLowerCase(Locale.ROOT);
        for (String prefix : request.testFilter) {
            if (id.startsWith(prefix.toLowerCase(Locale.ROOT))) {
                return true;
            }
        }
        return false;
    }

    private HardwareSnapshot captureHardware(List<String> warnings) {
        try {
            return platform.captureHardware();
        } catch (RuntimeException ex) {
            log.accept("Hardware capture failed: " + ex);
            warnings.add("Hardware information could not be read: " + message(ex));
            return new HardwareSnapshot();
        }
    }

    private PowerInfo safePower(PowerInfo fallback) {
        try {
            return platform.readPowerState();
        } catch (RuntimeException ex) {
            log.accept("Platform query failed: " + ex);
            return fallback;
        }
    }

    private static int order(Map<String, Integer> planOrder, TestResult result) {
        Integer value = planOrder.get(result.definition.id);
        return value == null ? Integer.MAX_VALUE : value;
    }

    private static double elapsed(long clock) {
        return (System.nanoTime() - clock) / 1e9;
    }

    /** The exception's own message, as the .NET app records ex.Message. */
    static String message(Throwable ex) {
        String message = ex.getMessage();
        return message != null && !message.isEmpty() ? message : ex.getClass().getSimpleName();
    }

    private static String join(List<BenchmarkCategory> categories) {
        StringBuilder text = new StringBuilder();
        for (BenchmarkCategory category : categories) {
            if (text.length() > 0) {
                text.append(", ");
            }
            text.append(category);
        }
        return text.toString();
    }
}
