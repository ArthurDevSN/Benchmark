using System.Globalization;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace HardwareBenchmark.Platform.Common;

/// <summary>Processor identification read directly from the CPUID instruction (x86 / x64, any operating system).</summary>
internal static class X86CpuId
{
    public static bool IsSupported => X86Base.IsSupported;

    public static string? Vendor()
    {
        if (!IsSupported)
        {
            return null;
        }

        var (_, ebx, ecx, edx) = X86Base.CpuId(0, 0);
        return Registers(ebx, edx, ecx).Trim();
    }

    /// <summary>Brand string (leaves 0x80000002–0x80000004), e.g. "Intel(R) Core(TM) i7-12700K".</summary>
    public static string? Brand()
    {
        if (!IsSupported || (uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax < 0x80000004)
        {
            return null;
        }

        var builder = new StringBuilder(48);
        for (var leaf = 0x80000002; leaf <= 0x80000004; leaf++)
        {
            var (eax, ebx, ecx, edx) = X86Base.CpuId(unchecked((int)leaf), 0);
            builder.Append(Registers(eax, ebx, ecx, edx));
        }

        var brand = builder.ToString().Trim('\0', ' ');
        while (brand.Contains("  ", StringComparison.Ordinal))
        {
            brand = brand.Replace("  ", " ", StringComparison.Ordinal);
        }

        return brand.Length == 0 ? null : brand;
    }

    /// <summary>Display family, model and stepping (leaf 1, with the extended fields applied).</summary>
    public static (int Family, int Model, int Stepping)? Signature()
    {
        if (!IsSupported)
        {
            return null;
        }

        var eax = X86Base.CpuId(1, 0).Eax;
        var stepping = eax & 0xF;
        var model = (eax >> 4) & 0xF;
        var family = (eax >> 8) & 0xF;
        if (family == 0xF)
        {
            family += (eax >> 20) & 0xFF;
        }

        if (family is 0x6 or >= 0xF)
        {
            model += ((eax >> 16) & 0xF) << 4;
        }

        return (family, model, stepping);
    }

    public static string? SignatureText() => Signature() is { } s
        ? string.Create(CultureInfo.InvariantCulture, $"Family {s.Family} (0x{s.Family:X}), Model {s.Model} (0x{s.Model:X}), Stepping {s.Stepping}")
        : null;

    /// <summary>Hypervisor name from leaf 0x40000000 when the "hypervisor present" bit is set; null on bare metal.</summary>
    public static string? Hypervisor()
    {
        if (!IsSupported || (X86Base.CpuId(1, 0).Ecx & (1 << 31)) == 0)
        {
            return null;
        }

        var (_, ebx, ecx, edx) = X86Base.CpuId(0x40000000, 0);
        var signature = Registers(ebx, ecx, edx).Trim('\0', ' ');
        return signature switch
        {
            "KVMKVMKVM" => "KVM",
            "Microsoft Hv" => "Microsoft Hyper-V",
            "VMwareVMware" => "VMware",
            "XenVMMXenVMM" => "Xen",
            "VBoxVBoxVBox" => "VirtualBox",
            "TCGTCGTCGTCG" => "QEMU (TCG)",
            "prl hyperv" or "lrpepyh  vr" or "lrpepyh vr" => "Parallels",
            "bhyve bhyve" => "bhyve",
            "ACRNACRNACRN" => "ACRN",
            "" => "Unknown hypervisor",
            _ => signature,
        };
    }

    /// <summary>
    /// True when Windows runs as the Hyper-V root partition (host with Hyper-V or virtualization-based security
    /// enabled): the hypervisor bit is set, but the operating system is not a guest virtual machine.
    /// Leaf 0x40000003 EBX bit 0 is the CreatePartitions privilege, granted only to the root partition.
    /// </summary>
    public static bool IsHyperVRootPartition()
    {
        if (Hypervisor() != "Microsoft Hyper-V" || (uint)X86Base.CpuId(0x40000000, 0).Eax < 0x40000003)
        {
            return false;
        }

        return (X86Base.CpuId(0x40000003, 0).Ebx & 1) != 0;
    }

    private static string Registers(params int[] registers)
    {
        Span<byte> bytes = stackalloc byte[registers.Length * 4];
        for (var i = 0; i < registers.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes[(i * 4)..], registers[i]);
        }

        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }
}
