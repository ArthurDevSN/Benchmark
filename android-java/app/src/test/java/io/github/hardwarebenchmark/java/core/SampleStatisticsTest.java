package io.github.hardwarebenchmark.java.core;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertSame;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

/** The same cases as the .NET SampleStatisticsTests. */
public class SampleStatisticsTest {
    @Test
    public void computeMatchesHandCalculatedValues() {
        SampleStatistics stats = SampleStatistics.compute(new double[] {2, 4, 4, 4, 5, 5, 7, 9});
        double sd = Math.sqrt(32.0 / 7);
        assertEquals(8, stats.count);
        assertEquals(5, stats.mean, 1e-12);
        assertEquals(4.5, stats.median, 1e-12);
        assertEquals(sd, stats.standardDeviation, 1e-12);
        assertEquals(sd / 5, stats.coefficientOfVariation, 1e-12);
        assertEquals(2, stats.min, 0);
        assertEquals(9, stats.max, 0);
        double half = 2.365 * sd / Math.sqrt(8);
        assertEquals(5 - half, stats.confidenceLow95, 1e-12);
        assertEquals(5 + half, stats.confidenceHigh95, 1e-12);
    }

    @Test
    public void singleSampleHasNoSpread() {
        SampleStatistics stats = SampleStatistics.compute(new double[] {42});
        assertEquals(42, stats.median, 0);
        assertEquals(0, stats.standardDeviation, 0);
        assertEquals(42, stats.confidenceLow95, 0);
        assertEquals(42, stats.confidenceHigh95, 0);
    }

    @Test
    public void emptyInputGivesEmptyStatistics() {
        assertSame(SampleStatistics.EMPTY, SampleStatistics.compute(new double[0]));
        assertFalse(SampleStatistics.EMPTY.isConsistent(1));
    }

    @Test(expected = IllegalArgumentException.class)
    public void nonFiniteSamplesAreRejected() {
        SampleStatistics.compute(new double[] {1, Double.NaN});
    }

    @Test
    public void outliersAreCountedWithTheModifiedZScore() {
        assertEquals(1, SampleStatistics.compute(new double[] {10.0, 10.1, 9.9, 10.0, 10.2, 9.8, 20.0}).outlierCount);
        assertEquals(0, SampleStatistics.compute(new double[] {10.0, 10.1, 9.9, 50.0}).outlierCount);
        assertEquals(0, SampleStatistics.compute(new double[] {1000.0, 1000.001, 999.999, 1000.0, 1000.002, 1000.05}).outlierCount);
    }

    @Test
    public void percentileInterpolatesLinearlyBetweenRanks() {
        double[] sorted = {1, 2, 3, 4, 5};
        assertEquals(1, SampleStatistics.percentile(sorted, 0), 1e-12);
        assertEquals(2, SampleStatistics.percentile(sorted, 25), 1e-12);
        assertEquals(3, SampleStatistics.percentile(sorted, 50), 1e-12);
        assertEquals(4.6, SampleStatistics.percentile(sorted, 90), 1e-12);
        assertEquals(5, SampleStatistics.percentile(sorted, 100), 1e-12);
    }

    @Test
    public void isConsistentComparesTheCoefficientOfVariation() {
        SampleStatistics stats = SampleStatistics.compute(new double[] {100, 102, 98});
        assertTrue(stats.isConsistent(0.05));
        assertFalse(stats.isConsistent(0.01));
    }

    @Test
    public void studentTReturnsTabulatedCriticalValues() {
        assertEquals(12.706, SampleStatistics.twoSided95(1), 0);
        assertEquals(2.042, SampleStatistics.twoSided95(30), 0);
        assertEquals(2.021, SampleStatistics.twoSided95(35), 0);
        assertEquals(1.960, SampleStatistics.twoSided95(1000), 0);
    }
}
