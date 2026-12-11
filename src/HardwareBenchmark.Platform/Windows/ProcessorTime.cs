namespace HardwareBenchmark.Platform.Windows;

/// <summary>
/// "% Processor Time" from two raw PDH values of the counter (type PERF_100NSEC_TIMER_INV: the first value is the
/// idle time and the second the time base, both in 100 ns units).
/// </summary>
/// <remarks>
/// Windows credits idle time in clock ticks. A core that wakes up after a long sleep can credit more idle time than the
/// interval lasted, or take a tick back. PDH then rejects the value (PDH_CALC_NEGATIVE_DENOMINATOR or
/// PDH_CALC_NEGATIVE_VALUE), and when that happens to "_Total", PdhGetFormattedCounterArray fails as a whole. On an
/// idle hybrid processor this hid every core and the total in about one sample out of four. The result is the same as
/// PDH's whenever PDH accepts the values, and clamped to 0–100 % otherwise.
/// </remarks>
internal static class ProcessorTime
{
    /// <summary>100 × (1 − Δidle / Δtime), clamped to 0–100 %; null when the time base did not advance.</summary>
    public static double? Percent(long idleBefore, long timeBefore, long idleAfter, long timeAfter)
    {
        var elapsed = timeAfter - timeBefore;
        return elapsed > 0 ? Math.Clamp(100 * (1 - ((double)(idleAfter - idleBefore) / elapsed)), 0, 100) : null;
    }
}
