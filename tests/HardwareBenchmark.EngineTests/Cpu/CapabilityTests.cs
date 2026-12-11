using System.Runtime.Intrinsics;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.EngineTests.Cpu;

/// <summary>Capability detection must match what the runtime reports, and unsupported variants must say why.</summary>
public sealed class CapabilityTests
{
    [Fact]
    public void IsaFlags_MatchTheRuntimeIntrinsics()
    {
        var isa = IsaSupport.Detect();

        Assert.Equal(System.Runtime.Intrinsics.X86.Avx2.IsSupported, isa.Avx2);
        Assert.Equal(System.Runtime.Intrinsics.X86.Avx512F.IsSupported, isa.Avx512F);
        Assert.Equal(System.Runtime.Intrinsics.Arm.AdvSimd.IsSupported, isa.AdvSimd);
        Assert.Equal(Vector256.IsHardwareAccelerated, isa.Vector256Accelerated);
        Assert.Equal(isa.Avx2, isa.ToNames().Contains("AVX2"));
        Assert.Equal(isa.AdvSimd, isa.ToNames().Contains("NEON (AdvSIMD)"));
    }

    [Theory]
    [InlineData(BenchmarkMode.Quick)]
    [InlineData(BenchmarkMode.Standard)]
    [InlineData(BenchmarkMode.Extended)]
    public void EveryCpuTest_IsEitherSupported_OrExplainsWhyNot(BenchmarkMode mode)
    {
        var environment = EngineEnvironment.Detect();
        using var plan = new CpuTestPlanSource().CreatePlan(ExecutionProfile.For(mode), environment, new TestPlanOptions());

        Assert.NotEmpty(plan.Tests);
        Assert.Equal(plan.Tests.Count, plan.Tests.Select(t => t.Definition.VersionedId).Distinct().Count());
        foreach (var test in plan.Tests)
        {
            var availability = test.CheckAvailability(environment);
            Assert.True(availability.IsSupported || !string.IsNullOrWhiteSpace(availability.Reason), test.Definition.Id);
            Assert.True(test.EstimateDuration(ExecutionProfile.For(mode), environment) > TimeSpan.Zero, test.Definition.Id);
        }

        // Portable tests run everywhere; only accelerated variants may be unavailable.
        Assert.All(plan.Tests.Where(t => t.Definition.Class == WorkloadClass.Portable), t => Assert.True(t.CheckAvailability(environment).IsSupported || environment.LogicalProcessors == 1, t.Definition.Id));
    }
}
