using System.Runtime;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.UnitTests.Benchmarking;

/// <summary>
/// Regressions from a Galaxy S24 Ultra run: on Mono (Android) every CPU test failed before it started with
/// "Arg_PlatformNotSupported", because the GC latency mode setter is not supported there.
/// </summary>
public sealed class MonoRuntimeTests
{
    [Fact]
    public void LatencyMode_ThatTheRuntimeRejects_IsSkipped_NotAFailure()
    {
        Assert.False(KernelRunner.TrySetLatencyMode(GCLatencyMode.SustainedLowLatency, _ => throw new PlatformNotSupportedException("Arg_PlatformNotSupported")));
        Assert.False(KernelRunner.TrySetLatencyMode(GCLatencyMode.SustainedLowLatency, _ => throw new InvalidOperationException()));

        GCLatencyMode? applied = null;
        Assert.True(KernelRunner.TrySetLatencyMode(GCLatencyMode.SustainedLowLatency, m => applied = m));
        Assert.Equal(GCLatencyMode.SustainedLowLatency, applied);
    }

    [Fact]
    public void FailureMessage_NamesTheException_WhenTheMessageIsOnlyAResourceKey()
    {
        Assert.Equal("PlatformNotSupportedException: Arg_PlatformNotSupported", BenchmarkOrchestrator.FailureMessage(new PlatformNotSupportedException("Arg_PlatformNotSupported")));
        Assert.Equal("The file is locked by another process.", BenchmarkOrchestrator.FailureMessage(new IOException("The file is locked by another process.")));
    }
}
