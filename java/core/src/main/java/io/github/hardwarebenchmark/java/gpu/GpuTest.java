package io.github.hardwarebenchmark.java.gpu;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.function.DoubleConsumer;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelTest;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;

/**
 * Common part of the GPU tests. Every run opens its own context on a dedicated thread, checks the live driver again
 * (the plan was checked against a probe), measures, and labels the result with the renderer that produced it: the
 * renderer class (hardware, software, virtual) is a workload parameter, so results of different classes are never
 * compared, and software-rendered results never feed a score.
 */
abstract class GpuTest implements BenchmarkTest {
    private final TestDefinition definition;
    private final GpuFeature feature;
    private final GpuProbe.Result probe;
    protected final GpuTestOptions options;

    GpuTest(TestDefinition definition, GpuFeature feature, GpuTestOptions options, GpuProbe.Result probe) {
        this.definition = definition;
        this.feature = feature;
        this.options = options;
        this.probe = probe;
    }

    @Override
    public TestDefinition definition() {
        return definition;
    }

    /** Size of the rendered frames, or null for workloads without frames. */
    int[] frameSize() {
        return null;
    }

    /** Whether this configuration feeds the score of the definition's score group. */
    boolean isScoredConfiguration() {
        return true;
    }

    /** Reason recorded when {@link #isScoredConfiguration} is false. */
    String notScoredReason() {
        return null;
    }

    /** User options that change the work (preset, resolution...), recorded as parameters. */
    Map<String, String> configurationParameters() {
        return Collections.emptyMap();
    }

    @Override
    public Availability checkAvailability(EngineEnvironment environment) {
        return GpuAvailability.check(probe, options, feature, frameSize());
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return profile.gpuWarmUpSeconds + profile.gpuTestSeconds + 1.5;
    }

    @Override
    public TestResult run(TestContext context) throws Exception {
        return GpuThread.run("hb-gpu-test", () -> runWithContext(context), 0);
    }

    /** Runs on the test's GPU thread with the context current. */
    abstract GpuMeasurement measure(GpuDevice device, TestContext context);

    static FrameLoop.Settings loopSettings(ExecutionProfile profile) {
        return new FrameLoop.Settings(profile.gpuWarmUpSeconds, profile.gpuTestSeconds, profile.iterations * 3);
    }

    /** Forwards loop progress in steps of 0.5 % at most (the loop reports after every frame). */
    static DoubleConsumer progressReporter(DoubleConsumer progress) {
        final double[] last = {-1};
        return value -> {
            if (value - last[0] >= 0.005 || value >= 1) {
                last[0] = value;
                progress.accept(value);
            }
        };
    }

    private TestResult runWithContext(TestContext context) throws GpuUnavailableException {
        long start = System.nanoTime();
        context.token.throwIfCancellationRequested();
        List<String> diagnostics = new ArrayList<>();
        try (GpuContext gpu = GpuContext.create(options.preferredApi, diagnostics)) {
            GpuApiInfo info = GpuApiInfo.query(gpu);
            Availability availability = GpuAvailability.check(GpuProbe.Result.of(info), options, feature, frameSize());
            if (!availability.supported) {
                return TestResult.notExecuted(definition, TestOutcome.Unsupported, availability.reason);
            }

            GpuMeasurement measurement = measure(new GpuDevice(info), context);
            boolean scored = definition.scoreKind != null && !info.isSoftware() && isScoredConfiguration();
            TestResult result = new TestResult(definition);
            result.threads = 1;
            result.setSamples(measurement.values);
            result.validation = measurement.validation;
            result.validationMessage = measurement.validationMessage;
            result.scoreKindSuppressed = !scored;
            result.parameters.putAll(configurationParameters());
            result.parameters.putAll(measurement.parameters);
            result.parameters.put("renderer", info.rendererClass.name().toLowerCase(java.util.Locale.ROOT));

            switch (info.rendererClass) {
                case Software:
                    result.warnings.add("Software renderer (" + info.renderer
                            + "): measures the CPU, not a GPU; not scored, compared only with other software-rendered results.");
                    break;
                case Virtual:
                    result.warnings.add("Virtual GPU (" + info.renderer
                            + "): includes the virtualization overhead; compared only with other virtual-GPU results.");
                    break;
                default:
                    break;
            }
            String reason = notScoredReason();
            if (definition.scoreKind != null && !info.isSoftware() && !isScoredConfiguration() && reason != null) {
                result.warnings.add(reason);
            }
            result.warnings.addAll(measurement.warnings);
            KernelTest.addConsistencyWarnings(result, context.profile);

            result.info.put("api", info.versionLabel());
            result.info.put("apiVersion", info.version);
            result.info.put("shadingLanguage", info.shadingLanguageVersion);
            result.info.put("vendor", info.vendor);
            result.info.put("renderer", info.renderer);
            result.info.put("rendererClass", info.rendererClass.name());
            result.info.put("rendererClassReason", info.rendererClassReason);
            result.info.put("contextPlatform", info.platform);
            if (info.deviceName != null) {
                result.info.put("device", info.deviceName);
            }
            if (!diagnostics.isEmpty()) {
                result.info.put("contextAttempts", String.join(" | ", diagnostics));
            }
            result.info.putAll(measurement.info);
            result.secondaryMetrics.addAll(measurement.metrics);
            result.series.addAll(measurement.series);
            result.durationSeconds = (System.nanoTime() - start) / 1e9;
            return result;
        }
    }
}
