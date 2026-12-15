package io.github.hardwarebenchmark.java.gpu;

import java.util.function.Supplier;

import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.SampleStatistics;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * Measures a compute or transfer workload. Steps are grouped into batches of about 10 ms between fences (so the
 * synchronization cost stays negligible) and the batches are timed by the same fence loop as the frames. The workload
 * is validated from a fixed state before and after the measurement; both checks must pass and agree.
 */
final class GpuComputeTest extends GpuTest {
    private static final double TARGET_BATCH_SECONDS = 0.010;
    private static final int MAX_STEPS_PER_BATCH = 4096;
    private static final int CALIBRATION_STEPS = 3;

    private final Supplier<GpuComputeWorkload> createWorkload;

    GpuComputeTest(TestDefinition definition, GpuFeature feature, GpuTestOptions options, GpuProbe.Result probe,
            Supplier<GpuComputeWorkload> createWorkload) {
        super(definition, feature, options, probe);
        this.createWorkload = createWorkload;
    }

    @Override
    GpuMeasurement measure(GpuDevice device, TestContext context) {
        try (GpuComputeWorkload workload = createWorkload.get()) {
            workload.initialize(device);
            GpuComputeWorkload.ComputeCheck before = checkedStep(device, workload);
            context.token.throwIfCancellationRequested();

            // Calibration: the fastest of a few single steps (each followed by glFinish) sizes the batches.
            double fastest = Double.MAX_VALUE;
            for (int i = 0; i < CALIBRATION_STEPS; i++) {
                long start = System.nanoTime();
                workload.step();
                FrameLoop.finish();
                fastest = Math.min(fastest, (System.nanoTime() - start) / 1e9);
            }

            device.checkError("Calibrating the workload");
            final int steps = (int) Math.max(1, Math.min(MAX_STEPS_PER_BATCH, Math.ceil(TARGET_BATCH_SECONDS / Math.max(fastest, 1e-7))));
            FrameLoop.Times batches = FrameLoop.run(batch -> {
                for (int s = 0; s < steps; s++) {
                    workload.step();
                }
            }, loopSettings(context.profile), progressReporter(context.progress), context.token);
            device.checkError("Running the measured steps");
            GpuComputeWorkload.ComputeCheck after = checkedStep(device, workload);

            FrameStatistics statistics = FrameStatistics.compute(batches.seconds, context.profile.iterations);
            double scale = steps * workload.workPerStep() / workload.unitDivisor();
            double[] values = new double[statistics.iterationRates.length];
            for (int i = 0; i < values.length; i++) {
                values[i] = statistics.iterationRates[i] * scale;
            }
            double median = SampleStatistics.compute(values).median;
            GpuMeasurement measurement = new GpuMeasurement();
            measurement.metrics.addAll(workload.extraMetrics(median, context.token));
            device.checkError("Measuring the additional metrics");

            double total = 0;
            for (double seconds : batches.seconds) {
                total += seconds;
            }
            measurement.values = values;
            measurement.parameters.putAll(workload.parameters());
            measurement.info.putAll(workload.info());
            measurement.info.put("stepsPerBatch", Integer.toString(steps));
            measurement.info.put("batches", Integer.toString(statistics.frames));
            measurement.info.put("secondsPerStep", Fmt.g6(total / (batches.seconds.length * (double) steps)));
            measurement.info.put("calibrationSecondsPerStep", Fmt.g6(fastest));
            measurement.info.put("measuredSeconds", Fmt.f(batches.measuredSeconds, 3));
            measurement.info.put("warmUpBatches", Integer.toString(batches.warmUpFrames));
            measurement.info.put("warmUpSeconds", Fmt.f(batches.warmUpSeconds, 3));
            measurement.info.put("validationHash", before.hash);
            if (batches.stoppedByTimeLimit) {
                measurement.warnings.add("Only " + statistics.frames
                        + " batches completed within the time limit: too few for stable statistics on this renderer.");
            }
            validate(measurement, before, after);
            return measurement;
        }
    }

    /** One step from the initial state, finished and checked (untimed). */
    private static GpuComputeWorkload.ComputeCheck checkedStep(GpuDevice device, GpuComputeWorkload workload) {
        workload.reset();
        workload.step();
        FrameLoop.finish();
        device.checkError("Running the validation step");
        return workload.validate();
    }

    private static void validate(GpuMeasurement measurement, GpuComputeWorkload.ComputeCheck before, GpuComputeWorkload.ComputeCheck after) {
        if (before.status == ValidationStatus.Failed) {
            measurement.validation = ValidationStatus.Failed;
            measurement.validationMessage = before.message;
        } else if (after.status == ValidationStatus.Failed) {
            measurement.validation = ValidationStatus.Failed;
            measurement.validationMessage = "After the measurement: " + after.message;
        } else if (!before.hash.equals(after.hash)) {
            measurement.validation = ValidationStatus.Failed;
            measurement.validationMessage = "The same step from the same data gave different results before and after the measurement ("
                    + before.hash + " then " + after.hash + "): possible instability or driver fault.";
        } else {
            measurement.validation = before.status;
            measurement.validationMessage = before.message + " Identical result before and after the measurement.";
        }
    }
}
