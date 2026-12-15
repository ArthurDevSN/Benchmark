package io.github.hardwarebenchmark.java.desktop.cli;

import io.github.hardwarebenchmark.java.desktop.DesktopServices;
import io.github.hardwarebenchmark.java.desktop.platform.DesktopPlatform;
import io.github.hardwarebenchmark.java.desktop.platform.HostOs;
import io.github.hardwarebenchmark.java.desktop.platform.JvmCpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CacheInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.DisplayInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryModuleInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.OsThermalState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.SystemInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.VolumeInfo;
import io.github.hardwarebenchmark.java.gpu.GpuApiInfo;
import io.github.hardwarebenchmark.java.gpu.GpuProbe;
import io.github.hardwarebenchmark.java.report.Json;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/** {@code info}: the hardware description, as the .NET {@code info} command prints it. */
final class InfoCommand {
    private InfoCommand() {
    }

    static int run(Arguments arguments) {
        DesktopServices.initialize();
        DesktopPlatform platform = DesktopServices.platform();
        HardwareSnapshot hardware = platform.captureHardware();
        // Opens an offscreen context once (bounded by the probe timeout) to report what the driver itself says.
        GpuProbe.Result probe = GpuProbe.probe();
        if (arguments.has("--json")) {
            Json.Obj node = hardware.toJson();
            node.add("graphicsContext", graphicsContextJson(probe));
            ConsoleUi.out().println(Json.write(node));
            return Cli.SUCCESS;
        }
        print(hardware, platformName(platform.os()), probe);
        return Cli.SUCCESS;
    }

    static String platformName(HostOs os) {
        switch (os) {
            case WINDOWS:
                return "Windows";
            case MACOS:
                return "macOS";
            case LINUX:
                return "Linux";
            default:
                return System.getProperty("os.name", "Unix");
        }
    }

    private static void print(HardwareSnapshot hw, String platform, GpuProbe.Result probe) {
        CpuInfo cpu = hw.cpu;
        ConsoleUi.heading("Processor");
        ConsoleUi.keyValue("Model", cpu.model);
        ConsoleUi.keyValue("Vendor", cpu.vendor);
        ConsoleUi.keyValue("Architecture", cpu.architecture);
        ConsoleUi.keyValue("Identification", cpu.identification);
        ConsoleUi.keyValue("Packages", text(cpu.packages));
        ConsoleUi.keyValue("Physical cores", text(cpu.physicalCores));
        ConsoleUi.keyValue("Logical processors", Integer.toString(cpu.logicalProcessors));
        if (cpu.performanceCores != null || cpu.efficiencyCores != null) {
            ConsoleUi.keyValue("Performance / efficiency", orUnknown(cpu.performanceCores) + " P + " + orUnknown(cpu.efficiencyCores) + " E");
        }
        ConsoleUi.keyValue("Base frequency", mhz(cpu.baseFrequencyMHz));
        ConsoleUi.keyValue("Max frequency", mhz(cpu.maxFrequencyMHz));
        ConsoleUi.keyValue("Current frequency", mhz(cpu.currentFrequencyMHz));
        List<String> caches = new ArrayList<>();
        for (CacheInfo cache : cpu.caches) {
            caches.add("L" + cache.level + " " + cache.type + " " + Formats.bytes(cache.sizeBytes)
                    + (cache.instances != null && cache.instances > 1 ? " x" + cache.instances : ""));
        }
        ConsoleUi.keyValue("Caches", caches.isEmpty() ? null : String.join(", ", caches));
        ConsoleUi.keyValue("Instruction sets", cpu.instructionSets.isEmpty() ? null : String.join(" ", cpu.instructionSets));
        ConsoleUi.keyValue("Hypervisor", cpu.hypervisor != null ? cpu.hypervisor : "none detected");
        ConsoleUi.keyValue("Source", cpu.source);

        ConsoleUi.heading("Graphics");
        if (hw.gpus.isEmpty()) {
            ConsoleUi.line("  No GPU detected.");
        }
        for (GpuInfo gpu : hw.gpus) {
            ConsoleUi.keyValue("Name", gpu.name);
            ConsoleUi.keyValue("Vendor", gpu.vendor);
            ConsoleUi.keyValue("Type", gpu.type + (gpu.typeSource != null ? " (" + gpu.typeSource + ")" : ""));
            ConsoleUi.keyValue("PCI id", gpu.vendorId == null ? null : gpu.vendorId + ":" + gpu.deviceId);
            ConsoleUi.keyValue("Dedicated memory", gpu.dedicatedMemoryBytes == null ? null : Formats.bytes(gpu.dedicatedMemoryBytes));
            ConsoleUi.keyValue("Shared memory", gpu.sharedMemoryBytes == null ? null : Formats.bytes(gpu.sharedMemoryBytes));
            ConsoleUi.keyValue("Driver", gpu.driverVersion);
            ConsoleUi.keyValue("APIs", gpu.supportedApis.isEmpty() ? null : String.join(", ", gpu.supportedApis));
            ConsoleUi.keyValue("Hardware ray tracing", gpu.hardwareRayTracing == null ? null
                    : (gpu.hardwareRayTracing ? "yes" : "no") + (gpu.rayTracingDetails != null ? " (" + gpu.rayTracingDetails + ")" : ""));
            ConsoleUi.line();
        }
        printGraphicsContext(probe);

        MemoryInfo memory = hw.memory;
        ConsoleUi.heading("Memory");
        ConsoleUi.keyValue("Total", memory.totalBytes == null ? null : Formats.bytes(memory.totalBytes));
        ConsoleUi.keyValue("Available", memory.availableBytes == null ? null : Formats.bytes(memory.availableBytes));
        ConsoleUi.keyValue("Used", memory.usedBytes() == null ? null : Formats.bytes(memory.usedBytes()));
        ConsoleUi.keyValue("Type", memory.type);
        ConsoleUi.keyValue("Speed", memory.speedMTps == null ? null : String.format(Locale.ROOT, "%.0f MT/s", memory.speedMTps));
        ConsoleUi.keyValue("Modules / slots", memory.moduleCount == null && memory.slotCount == null ? null
                : orUnknown(memory.moduleCount) + " / " + orUnknown(memory.slotCount));
        for (MemoryModuleInfo module : memory.modules) {
            String speed = module.speedMTps == null ? "" : String.format(Locale.ROOT, "%.0f", module.speedMTps);
            ConsoleUi.keyValue("  " + (module.slot != null ? module.slot : "module"), (Formats.bytes(module.capacityBytes) + " " + blank(module.type) + " " + speed
                    + " MT/s " + blank(module.manufacturer) + " " + blank(module.partNumber)).trim());
        }

        ConsoleUi.heading("Storage");
        for (StorageDeviceInfo disk : hw.storage) {
            ConsoleUi.keyValue(disk.deviceName != null ? disk.deviceName : "device", (disk.model != null ? disk.model : ConsoleUi.UNAVAILABLE) + " — "
                    + disk.mediaType + (disk.interfaceName != null ? ", " + disk.interfaceName : "") + ", " + Formats.bytes(disk.capacityBytes)
                    + (Boolean.TRUE.equals(disk.isRemovable) ? ", removable" : ""));
            if (disk.smartStatus != null || disk.temperatureCelsius != null) {
                ConsoleUi.keyValue("  health", (disk.smartStatus != null ? disk.smartStatus : ConsoleUi.UNAVAILABLE)
                        + (disk.temperatureCelsius != null ? String.format(Locale.ROOT, ", %.0f °C", disk.temperatureCelsius) : ""));
            }
            for (VolumeInfo volume : disk.volumes) {
                ConsoleUi.keyValue("  " + volume.mountPoint, (volume.fileSystem != null ? volume.fileSystem : "?") + ", "
                        + Formats.bytes(volume.freeBytes) + " free of " + Formats.bytes(volume.totalBytes));
            }
        }

        SystemInfo system = hw.system;
        ConsoleUi.heading("System");
        ConsoleUi.keyValue("Platform", platform);
        ConsoleUi.keyValue("Operating system", system.osDescription());
        ConsoleUi.keyValue("Kernel", system.kernelVersion);
        ConsoleUi.keyValue("OS / process arch", system.osArchitecture + " / " + system.processArchitecture);
        ConsoleUi.keyValue("Manufacturer", system.deviceManufacturer);
        ConsoleUi.keyValue("Model", system.deviceModel);
        ConsoleUi.keyValue("Motherboard", system.motherboardVendor == null && system.motherboardModel == null ? null
                : (blank(system.motherboardVendor) + " " + blank(system.motherboardModel)).trim());
        ConsoleUi.keyValue("Firmware", system.firmwareType == null ? null : (system.firmwareType + " " + blank(system.firmwareVendor) + " "
                + blank(system.firmwareVersion) + " " + blank(system.firmwareDate)).trim().replaceAll(" +", " "));
        if (system.uptimeTicks != null) {
            long minutes = system.uptimeTicks / 600_000_000L;
            ConsoleUi.keyValue("Uptime", (minutes / 1440) + "d " + (minutes / 60 % 24) + "h " + (minutes % 60) + "m");
        } else {
            ConsoleUi.keyValue("Uptime", null);
        }
        ConsoleUi.keyValue("Virtual machine", system.isVirtualMachine == null ? null : system.isVirtualMachine ? "yes" : "no");
        ConsoleUi.keyValue("Runtime", system.runtimeVersion + " (" + system.runtimeIdentifier + ")");
        ConsoleUi.keyValue("Host name", "not collected");

        ConsoleUi.heading("Displays");
        if (hw.displays.isEmpty()) {
            ConsoleUi.line("  No display information (headless system or not exposed by the platform).");
        }
        for (DisplayInfo display : hw.displays) {
            ConsoleUi.keyValue(display.name != null ? display.name : "display", display.width + " x " + display.height
                    + (display.refreshRateHz != null ? " @ " + trim2(display.refreshRateHz) + " Hz" : "")
                    + (display.scaleFactor != null ? ", scale " + trim2(display.scaleFactor) : "")
                    + (display.isPrimary ? ", primary" : ""));
        }

        ConsoleUi.heading("Power");
        ConsoleUi.keyValue("Source", hw.power.source.name());
        ConsoleUi.keyValue("Power mode", hw.power.powerMode);
        ConsoleUi.keyValue("Low power mode", hw.power.lowPowerMode == null ? null : hw.power.lowPowerMode ? "on" : "off");
        ConsoleUi.keyValue("OS thermal state", hw.power.thermalState == OsThermalState.Unknown ? null : hw.power.thermalState.name());
        BatteryInfo battery = hw.battery;
        if (battery != null) {
            ConsoleUi.keyValue("Battery", (battery.chargePercent != null ? String.format(Locale.ROOT, "%.0f", battery.chargePercent) : "?") + " %, "
                    + battery.state);
            Double health = battery.healthPercent();
            ConsoleUi.keyValue("Battery health", health == null ? null : String.format(Locale.ROOT, "%.0f %% (%s of %s Wh)", health,
                    trim1(battery.fullChargeCapacityWh), trim1(battery.designCapacityWh)));
            ConsoleUi.keyValue("Charge cycles", text(battery.cycleCount));
        } else {
            ConsoleUi.keyValue("Battery", "none detected");
        }

        ConsoleUi.heading("Engine capabilities");
        List<String> isa = JvmCpuInfo.get().instructionSets("Arm64".equals(system.processArchitecture));
        ConsoleUi.keyValue("JVM CPU features", isa.isEmpty() ? null : String.join(" ", isa));
        ConsoleUi.keyValue("Vector code", "portable Java (the JIT auto-vectorizes; no SIMD API is used)");

        if (!hw.diagnostics.isEmpty()) {
            ConsoleUi.heading("Notes");
            for (String diagnostic : hw.diagnostics) {
                ConsoleUi.line("  - " + diagnostic);
            }
        }
    }

    private static void printGraphicsContext(GpuProbe.Result probe) {
        ConsoleUi.heading("Graphics API (offscreen context used by the GPU tests)");
        GpuApiInfo gl = probe.info;
        if (gl == null) {
            ConsoleUi.keyValue("Status", ConsoleUi.UNAVAILABLE + ": " + probe.error);
            return;
        }
        ConsoleUi.keyValue("API", gl.versionLabel() + " (" + gl.version + ")");
        ConsoleUi.keyValue("Shading language", gl.shadingLanguageVersion);
        ConsoleUi.keyValue("Renderer", gl.renderer);
        ConsoleUi.keyValue("Vendor", gl.vendor);
        ConsoleUi.keyValue("Renderer class", gl.rendererClass + " (" + gl.rendererClassReason + ")");
        ConsoleUi.keyValue("Context", gl.deviceName != null ? gl.platform + ", " + gl.deviceName : gl.platform);
        ConsoleUi.keyValue("Tessellation / compute", (gl.supportsTessellation() ? "yes" : "no") + " / " + (gl.supportsCompute() ? "yes" : "no"));
        ConsoleUi.keyValue("Largest render target", Math.min(gl.maxTextureSize, gl.maxRenderbufferSize) + " px");
        ConsoleUi.keyValue("Video memory (driver)", gl.dedicatedMemoryBytes != null ? Formats.bytes(gl.dedicatedMemoryBytes) : null);
        if (gl.isSoftware()) {
            ConsoleUi.line("  Software renderer: the GPU tests run only with --allow-software-renderer, and such results are never scored.");
        }
    }

    private static Json.Obj graphicsContextJson(GpuProbe.Result probe) {
        GpuApiInfo gl = probe.info;
        if (gl == null) {
            return new Json.Obj().add("available", false).add("error", probe.error);
        }
        return new Json.Obj()
                .add("available", true)
                .add("api", gl.apiName())
                .add("majorVersion", gl.major)
                .add("minorVersion", gl.minor)
                .add("version", gl.version)
                .add("shadingLanguageVersion", gl.shadingLanguageVersion)
                .add("vendor", gl.vendor)
                .add("renderer", gl.renderer)
                .add("rendererClass", gl.rendererClass.name())
                .add("rendererClassReason", gl.rendererClassReason)
                .add("platform", gl.platform)
                .add("device", gl.deviceName)
                .add("supportsTessellation", gl.supportsTessellation())
                .add("supportsCompute", gl.supportsCompute())
                .add("maxTextureSize", gl.maxTextureSize)
                .add("maxRenderbufferSize", gl.maxRenderbufferSize)
                .add("dedicatedMemoryBytes", gl.dedicatedMemoryBytes);
    }

    private static String mhz(Double value) {
        return value == null ? null : String.format(Locale.ROOT, "%.0f MHz", value);
    }

    private static String text(Integer value) {
        return value == null ? null : value.toString();
    }

    private static String orUnknown(Integer value) {
        return value == null ? "?" : value.toString();
    }

    private static String blank(String value) {
        return value == null ? "" : value;
    }

    /** "0.##". */
    private static String trim2(double value) {
        return new java.text.DecimalFormat("0.##", java.text.DecimalFormatSymbols.getInstance(Locale.ROOT)).format(value);
    }

    /** "0.#". */
    private static String trim1(Double value) {
        return value == null ? "" : new java.text.DecimalFormat("0.#", java.text.DecimalFormatSymbols.getInstance(Locale.ROOT)).format(value);
    }
}
