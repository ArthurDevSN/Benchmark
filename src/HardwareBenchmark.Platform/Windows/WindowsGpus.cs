using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HardwareBenchmark.Domain.Hardware;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using D3D12Feature = Silk.NET.Direct3D12.Feature;

namespace HardwareBenchmark.Platform.Windows;

/// <summary>
/// Display adapters from DXGI, with Direct3D 12 capabilities (feature level, UMA, DXR tier). The COM interfaces
/// are Silk.NET's generated vtable structs; the two entry points are imported directly from dxgi.dll / d3d12.dll.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsGpus
{
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    /// <param name="Luid">Adapter LUID (matches the "luid_0x…_0x…" part of the GPU performance counter instances).</param>
    public sealed record Adapter(GpuInfo Info, long Luid, uint VendorId, uint DeviceId);

    public static IReadOnlyList<Adapter> Enumerate(List<string> diagnostics)
    {
        var adapters = new List<Adapter>();
        IDXGIFactory1* factory = null;
        try
        {
            var factoryGuid = IDXGIFactory1.Guid;
            if (CreateDXGIFactory1(&factoryGuid, (void**)&factory) < 0 || factory == null)
            {
                diagnostics.Add("DXGI factory could not be created: display adapters cannot be enumerated.");
                return adapters;
            }

            var d3d12Available = true;
            for (uint index = 0; ; index++)
            {
                IDXGIAdapter1* adapter = null;
                var hr = factory->EnumAdapters1(index, &adapter);
                if (hr == DxgiErrorNotFound || hr < 0 || adapter == null)
                {
                    break;
                }

                try
                {
                    AdapterDesc1 desc = default;
                    if (adapter->GetDesc1(&desc) < 0 || (desc.Flags & (uint)AdapterFlag.Software) != 0)
                    {
                        continue; // Microsoft Basic Render Driver (WARP) is a software rasterizer, not a GPU
                    }

                    adapters.Add(Describe(adapter, desc, ref d3d12Available, diagnostics));
                }
                finally
                {
                    adapter->Release();
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            diagnostics.Add($"DXGI is not available: {ex.Message}");
        }
        finally
        {
            if (factory != null)
            {
                factory->Release();
            }
        }

        return adapters;
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(Guid* riid, void** factory);

    [LibraryImport("d3d12.dll")]
    private static partial int D3D12CreateDevice(void* adapter, D3DFeatureLevel minimumFeatureLevel, Guid* riid, void** device);

    private static Adapter Describe(IDXGIAdapter1* adapter, AdapterDesc1 desc, ref bool d3d12Available, List<string> diagnostics)
    {
        var name = new string((char*)desc.Description).Trim();
        var luid = ((long)desc.AdapterLuid.High << 32) | desc.AdapterLuid.Low;
        var apis = new List<string>();
        bool? uma = null;
        bool? rayTracing = null;
        string? rayTracingDetails = null;
        string? driverVersion = null;

        // The user-mode driver version (the same number Device Manager shows).
        var deviceGuid = IDXGIDevice.Guid;
        long umd;
        if (adapter->CheckInterfaceSupport(&deviceGuid, &umd) >= 0)
        {
            driverVersion = string.Create(
                CultureInfo.InvariantCulture,
                $"{(umd >> 48) & 0xffff}.{(umd >> 32) & 0xffff}.{(umd >> 16) & 0xffff}.{umd & 0xffff}");
        }

        ID3D12Device* device = null;
        try
        {
            var d3d12Guid = ID3D12Device.Guid;
            if (d3d12Available && D3D12CreateDevice(adapter, D3DFeatureLevel.Level110, &d3d12Guid, (void**)&device) >= 0 && device != null)
            {
                var levels = stackalloc D3DFeatureLevel[] { D3DFeatureLevel.Level110, D3DFeatureLevel.Level111, D3DFeatureLevel.Level120, D3DFeatureLevel.Level121, D3DFeatureLevel.Level122 };
                var featureLevels = new FeatureDataFeatureLevels { NumFeatureLevels = 5, PFeatureLevelsRequested = levels };
                var level = device->CheckFeatureSupport(D3D12Feature.FeatureLevels, &featureLevels, (uint)sizeof(FeatureDataFeatureLevels)) >= 0
                    ? FeatureLevelName(featureLevels.MaxSupportedFeatureLevel)
                    : "11_0";
                apis.Add($"Direct3D 12 (feature level {level})");

                var architecture = new FeatureDataArchitecture1 { NodeIndex = 0 };
                if (device->CheckFeatureSupport(D3D12Feature.Architecture1, &architecture, (uint)sizeof(FeatureDataArchitecture1)) >= 0)
                {
                    uma = architecture.UMA;
                }

                var options5 = default(FeatureDataD3D12Options5);
                if (device->CheckFeatureSupport(D3D12Feature.D3D12Options5, &options5, (uint)sizeof(FeatureDataD3D12Options5)) >= 0)
                {
                    rayTracing = options5.RaytracingTier != RaytracingTier.TierNotSupported;
                    rayTracingDetails = options5.RaytracingTier switch
                    {
                        RaytracingTier.Tier10 => "DirectX Raytracing tier 1.0",
                        RaytracingTier.Tier11 => "DirectX Raytracing tier 1.1",
                        RaytracingTier.Tier12 => "DirectX Raytracing tier 1.2",
                        RaytracingTier.TierNotSupported => "DirectX Raytracing not supported",
                        _ => $"DirectX Raytracing tier {(int)options5.RaytracingTier}",
                    };
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            d3d12Available = false;
            diagnostics.Add("Direct3D 12 runtime not available: feature level and ray tracing support cannot be queried.");
        }
        finally
        {
            if (device != null)
            {
                device->Release();
            }
        }

        var dedicated = (long)(ulong)desc.DedicatedVideoMemory;
        var (type, typeSource) = uma switch
        {
            true => (GpuType.Integrated, "Direct3D 12: unified memory architecture"),
            false => (GpuType.Discrete, "Direct3D 12: dedicated memory architecture"),
            null when desc.VendorId is 0x1414 => (GpuType.Virtual, "Microsoft virtual adapter"),
            null => (GpuType.Unknown, "unknown (Direct3D 12 not available)"),
        };

        var info = new GpuInfo
        {
            Name = name.Length > 0 ? name : null,
            Vendor = Common.PciIds.VendorName((int)desc.VendorId),
            VendorId = desc.VendorId.ToString("x4", CultureInfo.InvariantCulture),
            DeviceId = desc.DeviceId.ToString("x4", CultureInfo.InvariantCulture),
            DriverVersion = driverVersion,
            DedicatedMemoryBytes = dedicated > 0 ? dedicated : null,
            SharedMemoryBytes = (long)(ulong)desc.SharedSystemMemory,
            Type = type,
            TypeSource = typeSource,
            SupportedApis = apis,
            HardwareRayTracing = rayTracing,
            RayTracingDetails = rayTracingDetails,
            Source = "DXGI" + (apis.Count > 0 ? " + Direct3D 12" : string.Empty),
        };
        return new Adapter(info, luid, desc.VendorId, desc.DeviceId);
    }

    private static string FeatureLevelName(D3DFeatureLevel level)
    {
        var value = (int)level;
        return string.Create(CultureInfo.InvariantCulture, $"{value >> 12}_{(value >> 8) & 0xf}");
    }
}
