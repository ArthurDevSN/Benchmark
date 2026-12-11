using HardwareBenchmark.Platform.Windows;

namespace HardwareBenchmark.UnitTests.Platform;

/// <summary>"% Processor Time" computed from raw PDH values (Windows CPU usage sensors).</summary>
public sealed class ProcessorTimeTests
{
    public static TheoryData<long, long, double> Cases => new()
    {
        // Idle time and elapsed time of the interval, in 100 ns units.
        { 2_500_000, 10_000_000, 75 },
        { 0, 10_000_000, 100 },
        { 10_000_000, 10_000_000, 0 },

        // Values PDH rejects, measured on an idle hybrid processor: a core that wakes up credits more idle time than
        // the interval lasted (PDH_CALC_NEGATIVE_DENOMINATOR), or takes one 15.625 ms tick back
        // (PDH_CALC_NEGATIVE_VALUE). Before, the core, and the total when it was "_Total", had no value at all.
        { 11_250_000, 10_217_142, 0 },
        { -156_250, 10_114_249, 100 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Percent_FollowsTheCounterFormula_ClampedToTheValidRange(long idle, long elapsed, double expected)
    {
        const long IdleBefore = 987_654_321;
        const long TimeBefore = 134_000_000_000_000_000;

        var percent = ProcessorTime.Percent(IdleBefore, TimeBefore, IdleBefore + idle, TimeBefore + elapsed);

        Assert.NotNull(percent);
        Assert.Equal(expected, percent.Value, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Percent_IsUnknown_WhenTheTimeBaseDidNotAdvance(long elapsed)
    {
        Assert.Null(ProcessorTime.Percent(100, 1_000, 200, 1_000 + elapsed));
    }
}
