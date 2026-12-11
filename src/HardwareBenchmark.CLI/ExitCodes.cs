namespace HardwareBenchmark.Cli;

/// <summary>Process exit codes (documented in README.md, "Command line").</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Error = 1;
    public const int InvalidUsage = 2;

    /// <summary>The run finished with failed tests or missing categories, or a stress test was stopped by a safety limit.</summary>
    public const int Incomplete = 3;

    /// <summary>A stress test found computation or memory errors.</summary>
    public const int StressErrors = 4;

    /// <summary>A report failed its integrity check.</summary>
    public const int IntegrityFailure = 5;

    public const int Cancelled = 130;
}
