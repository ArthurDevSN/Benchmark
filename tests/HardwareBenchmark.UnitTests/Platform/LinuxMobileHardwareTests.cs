using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Platform.Linux;

namespace HardwareBenchmark.UnitTests.Platform;

/// <summary>
/// CPU topology, ARM features and GPU of phones read from a fixture /proc and /sys tree, as the Android head reads them
/// through the Linux provider. The layout is the one of a Snapdragon 8 Gen 3 (Galaxy S24 Ultra).
/// </summary>
public sealed class LinuxMobileHardwareTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hb-sysfs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Snapdragon_CoresNumberedWithinEachCluster_CountAsEightPhysicalCores()
    {
        // Four clusters (2 + 3 + 2 + 1) in one package; core_id restarts at 0 in each cluster. Counting distinct
        // (package, core) pairs found 3 cores on the device.
        (int Cluster, int Core, int Capacity)[] cpus =
        [
            (0, 0, 314), (0, 1, 314),
            (1, 0, 773), (1, 1, 773), (1, 2, 773),
            (2, 0, 900), (2, 1, 900),
            (3, 0, 1024),
        ];
        for (var i = 0; i < cpus.Length; i++)
        {
            WriteCpu(i, package: 0, cpus[i].Cluster, cpus[i].Core, cpus[i].Capacity);
        }

        WriteArmCpuInfo(cpus.Length);

        var cpu = Capture("Android").Cpu;

        Assert.Equal(8, cpu.PhysicalCores);
        Assert.Equal(8, cpu.LogicalProcessors);
        Assert.Equal(1, cpu.Packages);
        Assert.Equal(6, cpu.PerformanceCores);
        Assert.Equal(2, cpu.EfficiencyCores);
    }

    [Fact]
    public void SmtSiblings_InTheSameCluster_StillCountAsOneCore()
    {
        // x86 with SMT: two logical CPUs per core, cluster_id shared by the siblings.
        for (var i = 0; i < 8; i++)
        {
            WriteCpu(i, package: 0, cluster: i % 4 / 2, core: i % 4, capacity: null);
        }

        Write("proc/cpuinfo", string.Concat(Enumerable.Range(0, 8).Select(i => $"processor\t: {i}\nvendor_id\t: GenuineIntel\nmodel name\t: Test CPU\nflags\t\t: fpu sse2 aes avx2\n\n")));

        var cpu = Capture("Linux").Cpu;

        Assert.Equal(4, cpu.PhysicalCores);
        Assert.Contains("AES-NI", cpu.InstructionSets);
    }

    [Fact]
    public void ArmAesFeature_IsNamedArmv8Aes_NotTheX86AesNi()
    {
        WriteCpu(0, package: 0, cluster: 0, core: 0, capacity: null);
        WriteArmCpuInfo(1);

        var cpu = Capture("Android").Cpu;

        Assert.Contains("ARMv8 AES", cpu.InstructionSets);
        Assert.Contains("ARMv8 PMULL", cpu.InstructionSets);
        if (!System.Runtime.Intrinsics.X86.Aes.IsSupported)
        {
            // On an x86 test machine the process's own ISA (AES-NI) is merged in as well.
            Assert.DoesNotContain("AES-NI", cpu.InstructionSets);
        }
    }

    [Theory]
    [InlineData("sys/class/kgsl/kgsl-3d0/gpu_model", "Adreno750v2", "Qualcomm Adreno 750", "Qualcomm")]
    [InlineData("sys/class/misc/mali0/device/gpuinfo", "Mali-G715 10 cores r0p0 0xA862", "Arm Mali-G715 MC10", "Arm")]
    public void SystemOnChipGpu_WithoutDrm_IsNamedFromItsDriver(string file, string content, string name, string vendor)
    {
        WriteCpu(0, package: 0, cluster: 0, core: 0, capacity: null);
        WriteArmCpuInfo(1);
        Write(file, content + "\n");

        var gpu = Assert.Single(Capture("Android").Gpus);

        Assert.Equal(name, gpu.Name);
        Assert.Equal(vendor, gpu.Vendor);
        Assert.Equal(GpuType.Integrated, gpu.Type);
    }

    [Fact]
    public void NoGpuDriverReadable_LeavesTheGpuListEmpty()
    {
        WriteCpu(0, package: 0, cluster: 0, core: 0, capacity: null);
        WriteArmCpuInfo(1);

        Assert.Empty(Capture("Android").Gpus);
    }

    /// <summary>The provider reads the fixture tree with Linux path rules: the tests run on Linux only.</summary>
    private HardwareSnapshot Capture(string platformName)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux provider is tested on Linux.");
        return OperatingSystem.IsLinux()
            ? new LinuxHardwareInfoProvider(new LinuxPaths(_root), platformName).Capture(TestContext.Current.CancellationToken)
            : throw new PlatformNotSupportedException();
    }

    private void WriteCpu(int index, int package, int cluster, int core, int? capacity)
    {
        var dir = $"sys/devices/system/cpu/cpu{index}";
        Write($"{dir}/topology/physical_package_id", $"{package}\n");
        Write($"{dir}/topology/cluster_id", $"{cluster}\n");
        Write($"{dir}/topology/core_id", $"{core}\n");
        if (capacity is { } value)
        {
            Write($"{dir}/cpu_capacity", $"{value}\n");
        }
    }

    private void WriteArmCpuInfo(int count) =>
        Write("proc/cpuinfo", string.Concat(Enumerable.Range(0, count).Select(i =>
            $"processor\t: {i}\nBogoMIPS\t: 38.40\nFeatures\t: fp asimd evtstrm aes pmull sha1 sha2 crc32 atomics\nCPU implementer\t: 0x41\nCPU architecture: 8\nCPU variant\t: 0x0\nCPU part\t: 0xd80\nCPU revision\t: 1\n\n")));

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
