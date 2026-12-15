package io.github.hardwarebenchmark.java.gpu;

import java.util.ArrayList;
import java.util.Collections;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;

/**
 * Opens a context once per API preference and caches what the driver reports. The probe runs on its own thread with a timeout, so a
 * broken driver cannot block the caller (the information screen, the test plan...).
 */
public final class GpuProbe {
    public static final long TIMEOUT_MILLIS = 20_000;

    private static final Map<GpuApi, Result> CACHED = new EnumMap<>(GpuApi.class);
    private static Result cachedAutomatic;

    private GpuProbe() {
    }

    /** Outcome of opening a graphics context: the driver information, or why no context could be created. */
    public static final class Result {
        public final GpuApiInfo info;
        public final String error;

        /** Every attempt that failed before the result. */
        public final List<String> diagnostics;

        public final double durationSeconds;

        Result(GpuApiInfo info, String error, List<String> diagnostics, double durationSeconds) {
            this.info = info;
            this.error = error;
            this.diagnostics = Collections.unmodifiableList(new ArrayList<>(diagnostics));
            this.durationSeconds = durationSeconds;
        }

        public boolean isAvailable() {
            return info != null;
        }

        static Result of(GpuApiInfo info) {
            return new Result(info, null, Collections.emptyList(), 0);
        }
    }

    /** The probe with the platform's automatic API choice. */
    public static Result probe() {
        return probe(null);
    }

    /** The probe of one API (null = automatic choice). */
    public static synchronized Result probe(GpuApi preferred) {
        Result result = preferred == null ? cachedAutomatic : CACHED.get(preferred);
        if (result == null) {
            result = run(preferred);
            if (preferred == null) {
                cachedAutomatic = result;
            } else {
                CACHED.put(preferred, result);
            }
        }
        return result;
    }

    private static Result run(GpuApi preferred) {
        long start = System.nanoTime();
        try {
            // The diagnostics list is only read once the probe thread has finished with it.
            Result result = GpuThread.run("hb-gpu-probe", () -> {
                List<String> diagnostics = new ArrayList<>();
                try (GpuContext context = GpuContext.create(preferred, diagnostics)) {
                    return new Result(GpuApiInfo.query(context), null, diagnostics, 0);
                } catch (GpuUnavailableException e) {
                    return new Result(null, e.getMessage(), diagnostics, 0);
                }
            }, TIMEOUT_MILLIS);
            return new Result(result.info, result.error, result.diagnostics, (System.nanoTime() - start) / 1e9);
        } catch (Exception | LinkageError e) {
            return new Result(null, String.valueOf(e.getMessage()), Collections.emptyList(), (System.nanoTime() - start) / 1e9);
        }
    }
}
