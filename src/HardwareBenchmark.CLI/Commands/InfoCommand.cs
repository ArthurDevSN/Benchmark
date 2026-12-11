using System.CommandLine;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Cli.Output;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu;
using Microsoft.Extensions.DependencyInjection;

namespace HardwareBenchmark.Cli.Commands;

internal static class InfoCommand
{
    public static Command Create()
    {
        var json = new Option<bool>("--json") { Description = "Print the hardware description as JSON." };
        var sensors = new Option<bool>("--sensors") { Description = "Also list the sensors of this device with a live reading." };
        var includeHostName = new Option<bool>("--include-hostname") { Description = "Keep the computer name in the JSON output (removed by default for privacy)." };
        var command = new Command("info", "Show hardware and system information (values the platform does not expose are shown as unavailable).");
        command.Options.Add(json);
        command.Options.Add(sensors);
        command.Options.Add(includeHostName);
        command.SetAction(async (result, cancellationToken) =>
        {
            await using var cli = GlobalOptions.Open(result);
            var provider = cli.Get<IHardwareInfoProvider>();
            var hardware = await Task.Run(() => provider.Capture(cancellationToken), cancellationToken).ConfigureAwait(false);

            // Opens an offscreen context once (bounded by the probe timeout) to report what the driver itself says.
            var probe = await Task.Run(() => GpuProbe.Probe(), cancellationToken).ConfigureAwait(false);
            if (result.GetValue(json))
            {
                var node = JsonNode.Parse(ReportSerializer.Serialize(hardware))!;
                if (!result.GetValue(includeHostName))
                {
                    (node["system"] as JsonObject)?.Remove("hostName");
                }

                node["graphicsContext"] = GraphicsContextJson(probe);

                Console.Out.WriteLine(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                return ExitCodes.Success;
            }

            Print(hardware, provider.PlatformName, probe);
            if (result.GetValue(sensors))
            {
                await PrintSensorsAsync(cli.Get<MonitoringService>(), cancellationToken).ConfigureAwait(false);
            }

            return ExitCodes.Success;
        });
        return command;
    }

    private static void Print(HardwareSnapshot hw, string platform, GpuProbeResult probe)
    {
        var cpu = hw.Cpu;
        ConsoleUi.Heading("Processor");
        ConsoleUi.KeyValue("Model", cpu.Model);
        ConsoleUi.KeyValue("Vendor", cpu.Vendor);
        ConsoleUi.KeyValue("Architecture", cpu.Architecture);
        ConsoleUi.KeyValue("Identification", cpu.Identification);
        ConsoleUi.KeyValue("Packages", cpu.Packages?.ToString(CultureInfo.InvariantCulture));
        ConsoleUi.KeyValue("Physical cores", cpu.PhysicalCores?.ToString(CultureInfo.InvariantCulture));
        ConsoleUi.KeyValue("Logical processors", cpu.LogicalProcessors.ToString(CultureInfo.InvariantCulture));
        if (cpu.PerformanceCores is not null || cpu.EfficiencyCores is not null)
        {
            ConsoleUi.KeyValue("Performance / efficiency", $"{cpu.PerformanceCores?.ToString(CultureInfo.InvariantCulture) ?? "?"} P + {cpu.EfficiencyCores?.ToString(CultureInfo.InvariantCulture) ?? "?"} E");
        }

        ConsoleUi.KeyValue("Base frequency", Mhz(cpu.BaseFrequencyMHz));
        ConsoleUi.KeyValue("Max frequency", Mhz(cpu.MaxFrequencyMHz));
        ConsoleUi.KeyValue("Current frequency", Mhz(cpu.CurrentFrequencyMHz));
        ConsoleUi.KeyValue("Caches", cpu.Caches.Count == 0 ? null : string.Join(", ", cpu.Caches.Select(c => $"L{c.Level} {c.Type} {Formats.Bytes(c.SizeBytes)}{(c.Instances is > 1 ? $" x{c.Instances}" : string.Empty)}")));
        ConsoleUi.KeyValue("Instruction sets", cpu.InstructionSets.Count == 0 ? null : string.Join(" ", cpu.InstructionSets));
        ConsoleUi.KeyValue("Hypervisor", cpu.Hypervisor ?? "none detected");
        ConsoleUi.KeyValue("Source", cpu.Source);

        ConsoleUi.Heading("Graphics");
        if (hw.Gpus.Count == 0)
        {
            ConsoleUi.Line("  No GPU detected.");
        }

        foreach (var gpu in hw.Gpus)
        {
            ConsoleUi.KeyValue("Name", gpu.Name);
            ConsoleUi.KeyValue("Vendor", gpu.Vendor);
            ConsoleUi.KeyValue("Type", $"{gpu.Type}{(gpu.TypeSource is { } s ? $" ({s})" : string.Empty)}");
            ConsoleUi.KeyValue("PCI id", gpu.VendorId is null ? null : $"{gpu.VendorId}:{gpu.DeviceId}");
            ConsoleUi.KeyValue("Dedicated memory", gpu.DedicatedMemoryBytes is null ? null : Formats.Bytes(gpu.DedicatedMemoryBytes));
            ConsoleUi.KeyValue("Shared memory", gpu.SharedMemoryBytes is null ? null : Formats.Bytes(gpu.SharedMemoryBytes));
            ConsoleUi.KeyValue("Driver", gpu.DriverVersion);
            ConsoleUi.KeyValue("APIs", gpu.SupportedApis.Count == 0 ? null : string.Join(", ", gpu.SupportedApis));
            ConsoleUi.KeyValue("Hardware ray tracing", gpu.HardwareRayTracing is { } rt ? (rt ? "yes" : "no") + (gpu.RayTracingDetails is { } d ? $" ({d})" : string.Empty) : null);
            ConsoleUi.Line();
        }

        PrintGraphicsContext(probe);

        var memory = hw.Memory;
        ConsoleUi.Heading("Memory");
        ConsoleUi.KeyValue("Total", memory.TotalBytes is null ? null : Formats.Bytes(memory.TotalBytes));
        ConsoleUi.KeyValue("Available", memory.AvailableBytes is null ? null : Formats.Bytes(memory.AvailableBytes));
        ConsoleUi.KeyValue("Used", memory.UsedBytes is null ? null : Formats.Bytes(memory.UsedBytes));
        ConsoleUi.KeyValue("Type", memory.Type);
        ConsoleUi.KeyValue("Speed", memory.SpeedMTps is { } speed ? $"{speed:0} MT/s" : null);
        ConsoleUi.KeyValue("Modules / slots", memory.ModuleCount is null && memory.SlotCount is null ? null : $"{memory.ModuleCount?.ToString(CultureInfo.InvariantCulture) ?? "?"} / {memory.SlotCount?.ToString(CultureInfo.InvariantCulture) ?? "?"}");
        foreach (var module in memory.Modules)
        {
            ConsoleUi.KeyValue($"  {module.Slot ?? "module"}", $"{Formats.Bytes(module.CapacityBytes)} {module.Type} {module.SpeedMTps?.ToString("0", CultureInfo.InvariantCulture)} MT/s {module.Manufacturer} {module.PartNumber}".Trim());
        }

        ConsoleUi.Heading("Storage");
        foreach (var disk in hw.Storage)
        {
            ConsoleUi.KeyValue(disk.DeviceName ?? "device", $"{disk.Model ?? ConsoleUi.Unavailable} — {disk.MediaType}{(disk.Interface is { } i ? $", {i}" : string.Empty)}, {Formats.Bytes(disk.CapacityBytes)}{(disk.IsRemovable == true ? ", removable" : string.Empty)}");
            if (disk.SmartStatus is not null || disk.TemperatureCelsius is not null)
            {
                ConsoleUi.KeyValue("  health", $"{disk.SmartStatus ?? ConsoleUi.Unavailable}{(disk.TemperatureCelsius is { } t ? $", {t:0} °C" : string.Empty)}");
            }

            foreach (var volume in disk.Volumes)
            {
                ConsoleUi.KeyValue($"  {volume.MountPoint}", $"{volume.FileSystem ?? "?"}, {Formats.Bytes(volume.FreeBytes)} free of {Formats.Bytes(volume.TotalBytes)}");
            }
        }

        var system = hw.System;
        ConsoleUi.Heading("System");
        ConsoleUi.KeyValue("Platform", platform);
        ConsoleUi.KeyValue("Operating system", system.OsDescription());
        ConsoleUi.KeyValue("Kernel", system.KernelVersion);
        ConsoleUi.KeyValue("OS / process arch", $"{system.OsArchitecture} / {system.ProcessArchitecture}");
        ConsoleUi.KeyValue("Manufacturer", system.DeviceManufacturer);
        ConsoleUi.KeyValue("Model", system.DeviceModel);
        ConsoleUi.KeyValue("Motherboard", system.MotherboardVendor is null && system.MotherboardModel is null ? null : $"{system.MotherboardVendor} {system.MotherboardModel}".Trim());
        ConsoleUi.KeyValue("Firmware", system.FirmwareType is null ? null : $"{system.FirmwareType} {system.FirmwareVendor} {system.FirmwareVersion} {system.FirmwareDate}".Trim());
        ConsoleUi.KeyValue("Uptime", system.Uptime is { } up ? $"{(int)up.TotalDays}d {up.Hours}h {up.Minutes}m" : null);
        ConsoleUi.KeyValue("Virtual machine", system.IsVirtualMachine is { } vm ? (vm ? "yes" : "no") : null);
        ConsoleUi.KeyValue("Runtime", $"{system.RuntimeVersion} ({system.RuntimeIdentifier})");
        ConsoleUi.KeyValue("Host name", system.HostName);

        ConsoleUi.Heading("Displays");
        if (hw.Displays.Count == 0)
        {
            ConsoleUi.Line("  No display information (headless system or not exposed by the platform).");
        }

        foreach (var display in hw.Displays)
        {
            ConsoleUi.KeyValue(display.Name ?? "display", $"{display.Width} x {display.Height}{(display.RefreshRateHz is { } hz ? $" @ {hz:0.##} Hz" : string.Empty)}{(display.ScaleFactor is { } s ? $", scale {s:0.##}" : string.Empty)}{(display.IsPrimary ? ", primary" : string.Empty)}");
        }

        ConsoleUi.Heading("Power");
        ConsoleUi.KeyValue("Source", hw.Power.Source.ToString());
        ConsoleUi.KeyValue("Power mode", hw.Power.PowerMode);
        ConsoleUi.KeyValue("Low power mode", hw.Power.LowPowerMode is { } low ? (low ? "on" : "off") : null);
        ConsoleUi.KeyValue("OS thermal state", hw.Power.ThermalState == OsThermalState.Unknown ? null : hw.Power.ThermalState.ToString());
        if (hw.Battery is { } battery)
        {
            ConsoleUi.KeyValue("Battery", $"{battery.ChargePercent?.ToString("0", CultureInfo.InvariantCulture) ?? "?"} %, {battery.State}");
            ConsoleUi.KeyValue("Battery health", battery.HealthPercent is { } h ? $"{h:0} % ({battery.FullChargeCapacityWh:0.#} of {battery.DesignCapacityWh:0.#} Wh)" : null);
            ConsoleUi.KeyValue("Charge cycles", battery.CycleCount?.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            ConsoleUi.KeyValue("Battery", "none detected");
        }

        ConsoleUi.Heading("Engine capabilities");
        var isa = IsaSupport.Detect();
        ConsoleUi.KeyValue("Usable ISA (runtime)", string.Join(" ", isa.ToNames()));
        ConsoleUi.KeyValue("Vector<T> width", isa.VectorTBits > 0 ? $"{isa.VectorTBits} bits" : "not accelerated");

        if (hw.Diagnostics.Count > 0)
        {
            ConsoleUi.Heading("Notes");
            foreach (var diagnostic in hw.Diagnostics)
            {
                ConsoleUi.Line($"  - {diagnostic}");
            }
        }
    }

    private static async Task PrintSensorsAsync(MonitoringService monitoring, CancellationToken cancellationToken)
    {
        using var lease = await monitoring.AcquireAsync(new MonitoringRequest { Interval = TimeSpan.FromMilliseconds(500) }, cancellationToken).ConfigureAwait(false);
        var frames = 0;
        var done = new TaskCompletionSource();
        void OnFrame(object? sender, MonitoringFrame frame)
        {
            if (Interlocked.Increment(ref frames) >= 3)
            {
                done.TrySetResult();
            }
        }

        monitoring.FrameAvailable += OnFrame;
        try
        {
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
        finally
        {
            monitoring.FrameAvailable -= OnFrame;
        }

        ConsoleUi.Heading($"Sensors ({monitoring.Sensors.Count})");
        var latest = monitoring.Latest;
        ConsoleUi.Table(["Sensor", "Value", "Unit", "Source"],
            monitoring.Sensors.Select((s, i) => (IReadOnlyList<string>)[Formats.SensorLabel(s), latest is null || double.IsNaN(latest[i]) ? "-" : Formats.Measurement(latest[i]), s.Unit, s.Source]),
            new HashSet<int> { 1 });
        var overhead = monitoring.Overhead;
        ConsoleUi.Line($"  Sampling cost: {overhead.AverageSampleMilliseconds:0.###} ms per sample ({overhead.PercentOfOneCore:0.###} % of one core at {overhead.Interval.TotalMilliseconds:0} ms).");
        foreach (var diagnostic in monitoring.Diagnostics)
        {
            ConsoleUi.Line($"  - {diagnostic}");
        }
    }

    private static string? Mhz(double? value) => value is { } v ? $"{v:0} MHz" : null;

    private static void PrintGraphicsContext(GpuProbeResult probe)
    {
        ConsoleUi.Heading("Graphics API (offscreen context used by the GPU tests)");
        if (probe.Info is not { } gl)
        {
            ConsoleUi.KeyValue("Status", $"{ConsoleUi.Unavailable}: {probe.Error}");
            return;
        }

        ConsoleUi.KeyValue("API", $"{gl.VersionLabel} ({gl.Version})");
        ConsoleUi.KeyValue("Shading language", gl.ShadingLanguageVersion);
        ConsoleUi.KeyValue("Renderer", gl.Renderer);
        ConsoleUi.KeyValue("Vendor", gl.Vendor);
        ConsoleUi.KeyValue("Renderer class", $"{gl.RendererClass} ({gl.RendererClassReason})");
        ConsoleUi.KeyValue("Context", gl.DeviceName is { } device ? $"{gl.Platform}, {device}" : gl.Platform);
        ConsoleUi.KeyValue("Tessellation / compute", $"{(gl.SupportsTessellation ? "yes" : "no")} / {(gl.SupportsCompute ? "yes" : "no")}");
        ConsoleUi.KeyValue("Largest render target", $"{Math.Min(gl.MaxTextureSize, gl.MaxRenderbufferSize).ToString(CultureInfo.InvariantCulture)} px");
        ConsoleUi.KeyValue("Video memory (driver)", gl.DedicatedMemoryBytes is { } vram ? Formats.Bytes(vram) : null);
        if (gl.IsSoftware)
        {
            ConsoleUi.Line("  Software renderer: the GPU tests run only with --allow-software-renderer, and such results are never scored.");
        }
    }

    private static JsonObject GraphicsContextJson(GpuProbeResult probe)
    {
        if (probe.Info is not { } gl)
        {
            return new JsonObject { ["available"] = false, ["error"] = probe.Error };
        }

        return new JsonObject
        {
            ["available"] = true,
            ["api"] = gl.ApiName,
            ["majorVersion"] = gl.Major,
            ["minorVersion"] = gl.Minor,
            ["version"] = gl.Version,
            ["shadingLanguageVersion"] = gl.ShadingLanguageVersion,
            ["vendor"] = gl.Vendor,
            ["renderer"] = gl.Renderer,
            ["rendererClass"] = gl.RendererClass.ToString(),
            ["rendererClassReason"] = gl.RendererClassReason,
            ["platform"] = gl.Platform,
            ["device"] = gl.DeviceName,
            ["supportsTessellation"] = gl.SupportsTessellation,
            ["supportsCompute"] = gl.SupportsCompute,
            ["maxTextureSize"] = gl.MaxTextureSize,
            ["maxRenderbufferSize"] = gl.MaxRenderbufferSize,
            ["dedicatedMemoryBytes"] = gl.DedicatedMemoryBytes,
        };
    }
}
