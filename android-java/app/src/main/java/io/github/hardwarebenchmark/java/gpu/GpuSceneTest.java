package io.github.hardwarebenchmark.java.gpu;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.function.Supplier;

import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * Renders an animated scene offscreen at the chosen preset and resolution and measures the frame rate (see
 * {@link FrameLoop}). Validation: frame {@link #VALIDATION_FRAME} is rendered and read back before and after the
 * measurement; both must be identical and cover the expected part of the image, and scenes with a CPU reference (ray
 * tracing) must also match it.
 */
final class GpuSceneTest extends GpuTest {
    /** Frame used for validation: 1.5 s into the animation (every object is in view and moving). */
    static final int VALIDATION_FRAME = 90;

    private final Supplier<GpuScene> createScene;

    GpuSceneTest(TestDefinition definition, GpuFeature feature, GpuTestOptions options, GpuProbe.Result probe,
            Supplier<GpuScene> createScene) {
        super(definition, feature, options, probe);
        this.createScene = createScene;
    }

    @Override
    int[] frameSize() {
        return new int[] {options.resolution.width, options.resolution.height};
    }

    @Override
    boolean isScoredConfiguration() {
        return options.preset == GpuTestCatalog.SCORED_PRESET && options.resolution == GpuTestCatalog.SCORED_RESOLUTION;
    }

    @Override
    String notScoredReason() {
        return "GPU scores are defined for the " + GpuTestCatalog.SCORED_PRESET + " preset at " + GpuTestCatalog.SCORED_RESOLUTION.label
                + "; this " + options.preset + " " + options.resolution.label
                + " result is informational (compare it with results of the same preset and resolution).";
    }

    @Override
    Map<String, String> configurationParameters() {
        Map<String, String> parameters = new LinkedHashMap<>();
        parameters.put("preset", options.preset.name());
        parameters.put("resolution", options.resolution.width + "x" + options.resolution.height);
        return parameters;
    }

    @Override
    GpuMeasurement measure(GpuDevice device, TestContext context) {
        int width = options.resolution.width;
        int height = options.resolution.height;
        try (RenderTarget target = RenderTarget.create(device, width, height, true); GpuScene scene = createScene.get()) {
            scene.initialize(device, target);

            // Reference frame, rendered and checked before anything is measured.
            FrameCapture before = renderValidationFrame(device, target, scene);
            GpuScene.SceneCheck reference = scene.verify(before, VALIDATION_FRAME);
            String beforeHash = before.hash;
            double beforeCoverage = before.coverage;
            context.token.throwIfCancellationRequested();

            FrameLoop.Times frames = FrameLoop.run(scene::render, loopSettings(context.profile),
                    progressReporter(context.progress), context.token);
            device.checkError("Rendering the measured frames");
            String afterHash = renderValidationFrame(device, target, scene).hash;

            FrameStatistics statistics = FrameStatistics.compute(frames.seconds, context.profile.iterations);
            GpuMeasurement measurement = new GpuMeasurement();
            validate(measurement, scene, beforeHash, beforeCoverage, afterHash, reference);
            measurement.values = statistics.iterationRates;
            measurement.info.putAll(scene.info());
            measurement.info.put("frames", Integer.toString(statistics.frames));
            measurement.info.put("measuredSeconds", Fmt.f(frames.measuredSeconds, 3));
            measurement.info.put("warmUpFrames", Integer.toString(frames.warmUpFrames));
            measurement.info.put("warmUpSeconds", Fmt.f(frames.warmUpSeconds, 3));
            measurement.info.put("framesInFlight", Integer.toString(FrameLoop.MAX_FRAMES_IN_FLIGHT));
            measurement.info.put("presentation", "offscreen framebuffer, no swap (VSync cannot apply)");
            measurement.info.put("validationFrame", Integer.toString(VALIDATION_FRAME));
            measurement.info.put("validationFrameHash", beforeHash);
            measurement.info.put("validationFrameCoverage", Fmt.f(beforeCoverage, 4));
            if (frames.stoppedByTimeLimit) {
                measurement.warnings.add("Only " + statistics.frames
                        + " frames completed within the time limit: too few for stable statistics on this renderer (try a lower preset or resolution).");
            }
            measurement.metrics.addAll(statistics.frameMetrics());
            measurement.series.add(statistics.frameTimeSeries);
            return measurement;
        }
    }

    private static FrameCapture renderValidationFrame(GpuDevice device, RenderTarget target, GpuScene scene) {
        scene.render(VALIDATION_FRAME);
        FrameLoop.finish();
        device.checkError("Rendering the validation frame");
        return target.capture();
    }

    private static void validate(GpuMeasurement measurement, GpuScene scene, String beforeHash, double coverage,
            String afterHash, GpuScene.SceneCheck reference) {
        if (coverage < scene.minimumCoverage()) {
            measurement.validation = ValidationStatus.Failed;
            measurement.validationMessage = "Frame " + VALIDATION_FRAME + " has drawn pixels on " + Fmt.percent(coverage, 1)
                    + " of the image; a correct frame covers at least " + Fmt.percent(scene.minimumCoverage(), 0)
                    + " (the scene was not rendered correctly).";
        } else if (reference != null && !reference.passed) {
            measurement.validation = ValidationStatus.Failed;
            measurement.validationMessage = reference.message;
        } else if (!beforeHash.equals(afterHash)) {
            measurement.validation = ValidationStatus.Failed;
            measurement.validationMessage = "Frame " + VALIDATION_FRAME + " came out different after the measurement (" + beforeHash
                    + " then " + afterHash + "): the GPU did not produce the same image twice (possible instability or driver fault).";
        } else if (reference != null) {
            measurement.validation = ValidationStatus.Passed;
            measurement.validationMessage = reference.message + " Frame " + VALIDATION_FRAME + " identical before and after the measurement.";
        } else {
            measurement.validation = ValidationStatus.Unverified;
            measurement.validationMessage = "Frame " + VALIDATION_FRAME + " identical before and after the measurement ("
                    + Fmt.percent(coverage, 0) + " of the image drawn); this scene has no independent reference image.";
        }
    }
}
