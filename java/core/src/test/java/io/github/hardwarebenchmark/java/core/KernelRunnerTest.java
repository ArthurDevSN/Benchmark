package io.github.hardwarebenchmark.java.core;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

import java.util.concurrent.atomic.AtomicInteger;
import org.junit.Test;

public class KernelRunnerTest {
    /** A kernel whose checksum is known: the runner must pass it, scale it and agree across workers. */
    private static final class CountingKernel extends ComputeKernel {
        CountingKernel() {
            knownAnswer = 7L;
        }

        @Override
        protected long runOnce() {
            long x = 0;
            for (int i = 0; i < 1000; i++) {
                x += i;
            }
            return x == 499500 ? 7 : 0;
        }

        @Override
        public double workPerRepetition() {
            return 1000;
        }
    }

    @Test
    public void measuresEveryIterationAndPassesTheKnownAnswer() {
        KernelSpec spec = new KernelSpec(context -> new CountingKernel());
        KernelRunner.Measurement m = KernelRunner.measure(spec, 3, ExecutionProfile.forTests(4), v -> { }, s -> { }, CancellationToken.NONE);
        assertEquals(4, m.iterationValues.length);
        assertEquals(ValidationStatus.Passed, m.validation.status);
        assertEquals(3, m.threads);
        for (double value : m.iterationValues) {
            assertTrue(value > 0);
        }
    }

    @Test
    public void detectsWorkersThatDisagree() {
        AtomicInteger created = new AtomicInteger();
        KernelSpec spec = new KernelSpec(context -> {
            final long answer = created.getAndIncrement() == 0 ? 1 : 2;
            return new ComputeKernel() {
                @Override
                protected long runOnce() {
                    return answer;
                }

                @Override
                public double workPerRepetition() {
                    return 1;
                }
            };
        });
        KernelRunner.Measurement m = KernelRunner.measure(spec, 2, ExecutionProfile.forTests(2), v -> { }, s -> { }, CancellationToken.NONE);
        assertEquals(ValidationStatus.Failed, m.validation.status);
    }

    @Test
    public void timePerUnitScaleInvertsTheValue() {
        KernelSpec spec = new KernelSpec(context -> new CountingKernel());
        spec.timePerUnitScale = 1e9;
        KernelRunner.Measurement m = KernelRunner.measure(spec, 1, ExecutionProfile.forTests(2), v -> { }, s -> { }, CancellationToken.NONE);
        // Nanoseconds per unit of work: tiny, but positive and finite.
        assertTrue(m.iterationValues[0] > 0 && m.iterationValues[0] < 1e6);
    }

    @Test
    public void workerGroupRunsEveryWorker() {
        try (WorkerGroup group = new WorkerGroup(4)) {
            long nanos = group.run(w -> w * 10L);
            assertTrue(nanos >= 0);
            assertEquals(30L, group.results()[3]);
        }
    }

    @Test
    public void deterministicRandomIsStableAndBounded() {
        DeterministicRandom a = new DeterministicRandom(42);
        DeterministicRandom b = new DeterministicRandom(42);
        for (int i = 0; i < 1000; i++) {
            assertEquals(a.nextLong(), b.nextLong());
            int bounded = a.nextInt(17);
            assertEquals(bounded, b.nextInt(17));
            assertTrue(bounded >= 0 && bounded < 17);
            double d = a.nextDouble();
            assertEquals(d, b.nextDouble(), 0);
            assertTrue(d >= 0 && d < 1);
        }
    }

    @Test
    public void formattingIsInvariant() {
        assertEquals("1.23457", Fmt.g6(1.234567));
        assertEquals("0.000123457", Fmt.g6(0.0001234567));
        assertEquals("12.3 %", Fmt.percent(0.123, 1));
        assertEquals("16MiB", Fmt.sizeLabel(16L << 20));
        assertEquals("4KiB", Fmt.sizeLabel(4096));
    }
}
