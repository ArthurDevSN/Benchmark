using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Domain.Hardware;

namespace HardwareBenchmark.UnitTests.Benchmarking;

/// <summary>Warnings recorded with the execution conditions of a run.</summary>
public sealed class RunConditionsTests
{
    private const string HostPartition = "Microsoft Hyper-V (this system is the host partition: Hyper-V or virtualization-based security is enabled)";

    public static TheoryData<bool?, string?, bool> VirtualMachineCases => new()
    {
        // A physical Windows machine with Hyper-V or virtualization-based security runs under the hypervisor as its
        // root partition: the provider says it is not a guest, and the run must not be flagged.
        { false, HostPartition, false },
        { true, "KVM", true },
        { true, null, true },

        // The provider could not tell: a hypervisor is taken as a virtual machine.
        { null, "KVM", true },
        { null, null, false },
        { false, null, false },
    };

    [Theory]
    [MemberData(nameof(VirtualMachineCases))]
    public void VirtualMachineWarning_FollowsTheProvidersVerdict(bool? isVirtualMachine, string? hypervisor, bool expected)
    {
        var hardware = new HardwareSnapshot
        {
            Cpu = new CpuInfo { Hypervisor = hypervisor },
            System = new SystemInfo { IsVirtualMachine = isVirtualMachine },
        };

        var conditions = RunConditions.Capture(hardware, new PowerInfo { Source = PowerSource.Ac }, null, null, null, pinThreads: false);

        Assert.Equal(expected, conditions.Warnings.Any(w => w.StartsWith("Running in a virtual machine", StringComparison.Ordinal)));
    }
}
