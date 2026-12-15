package io.github.hardwarebenchmark.java.device;

import io.github.hardwarebenchmark.java.report.Json;

import java.util.ArrayList;
import java.util.List;

/**
 * Hardware and system description read from real platform interfaces, with the shape of the .NET HardwareSnapshot so
 * that both apps export the same JSON. Optional values are null when the platform does not expose them: nothing is
 * estimated or invented.
 */
public final class HardwareSnapshot {
    public long capturedAtMillis = System.currentTimeMillis();
    public CpuInfo cpu = new CpuInfo();
    public List<GpuInfo> gpus = new ArrayList<>();
    public MemoryInfo memory = new MemoryInfo();
    public List<StorageDeviceInfo> storage = new ArrayList<>();
    public SystemInfo system = new SystemInfo();
    public List<DisplayInfo> displays = new ArrayList<>();
    public BatteryInfo battery;
    public PowerInfo power = new PowerInfo();
    /** Non-fatal problems found while collecting information. */
    public List<String> diagnostics = new ArrayList<>();

    public enum GpuType { Unknown, Integrated, Discrete, Virtual, Software }

    public enum StorageMediaType { Unknown, Hdd, Ssd, Nvme, Emmc, Ufs, SdCard, Virtual, Network, Ram }

    public enum BatteryState { Unknown, Charging, Discharging, Full, NotCharging }

    public enum PowerSource { Unknown, Ac, Battery }

    /** Thermal pressure reported by the operating system (Android thermal status). */
    public enum OsThermalState { Unknown, Nominal, Fair, Serious, Critical }

    public Json.Obj toJson() {
        return new Json.Obj()
                .add("capturedAt", Json.formatUtc(capturedAtMillis))
                .add("cpu", cpu.toJson())
                .add("gpus", list(gpus))
                .add("memory", memory.toJson())
                .add("storage", list(storage))
                .add("system", system.toJson())
                .add("displays", list(displays))
                .add("battery", battery == null ? null : battery.toJson())
                .add("power", power.toJson())
                .add("diagnostics", new ArrayList<Object>(diagnostics));
    }

    static List<Object> list(List<? extends JsonModel> items) {
        List<Object> result = new ArrayList<>(items.size());
        for (JsonModel item : items) {
            result.add(item.toJson());
        }
        return result;
    }

    /** A part of the snapshot that has a JSON form. */
    public interface JsonModel {
        Json.Obj toJson();
    }

    public static final class CpuInfo implements JsonModel {
        public String vendor;
        public String model;
        public String architecture = "Unknown";
        public Integer physicalCores;
        public int logicalProcessors;
        public Integer packages;
        public Integer performanceCores;
        public Integer efficiencyCores;
        public Double baseFrequencyMHz;
        public Double maxFrequencyMHz;
        public Double currentFrequencyMHz;
        /** "Implementer 0x41, Part 0xd46, ..." style identification. */
        public String identification;
        public List<CacheInfo> caches = new ArrayList<>();
        /** Instruction set extensions usable by this process. */
        public List<String> instructionSets = new ArrayList<>();
        public String hypervisor;
        public String source;

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("vendor", vendor)
                    .add("model", model)
                    .add("architecture", architecture)
                    .add("physicalCores", physicalCores)
                    .add("logicalProcessors", logicalProcessors)
                    .add("packages", packages)
                    .add("performanceCores", performanceCores)
                    .add("efficiencyCores", efficiencyCores)
                    .add("baseFrequencyMHz", baseFrequencyMHz)
                    .add("maxFrequencyMHz", maxFrequencyMHz)
                    .add("currentFrequencyMHz", currentFrequencyMHz)
                    .add("identification", identification)
                    .add("caches", list(caches))
                    .add("instructionSets", new ArrayList<Object>(instructionSets))
                    .add("hypervisor", hypervisor)
                    .add("source", source);
        }
    }

    public static final class CacheInfo implements JsonModel {
        public final int level;
        public final String type;
        public final long sizeBytes;
        public final Integer instances;

        public CacheInfo(int level, String type, long sizeBytes, Integer instances) {
            this.level = level;
            this.type = type;
            this.sizeBytes = sizeBytes;
            this.instances = instances;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj().add("level", level).add("type", type).add("sizeBytes", sizeBytes).add("instances", instances);
        }
    }

    public static final class GpuInfo implements JsonModel {
        public String name;
        public String vendor;
        public String vendorId;
        public String deviceId;
        public String driverVersion;
        public Long dedicatedMemoryBytes;
        public Long sharedMemoryBytes;
        public GpuType type = GpuType.Unknown;
        /** How the type was determined ("API", "heuristic: ..."). */
        public String typeSource;
        public List<String> supportedApis = new ArrayList<>();
        public String maxResolution;
        public Boolean hardwareRayTracing;
        public String rayTracingDetails;
        public String source;

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("name", name)
                    .add("vendor", vendor)
                    .add("vendorId", vendorId)
                    .add("deviceId", deviceId)
                    .add("driverVersion", driverVersion)
                    .add("dedicatedMemoryBytes", dedicatedMemoryBytes)
                    .add("sharedMemoryBytes", sharedMemoryBytes)
                    .add("type", type)
                    .add("typeSource", typeSource)
                    .add("supportedApis", new ArrayList<Object>(supportedApis))
                    .add("maxResolution", maxResolution)
                    .add("hardwareRayTracing", hardwareRayTracing)
                    .add("rayTracingDetails", rayTracingDetails)
                    .add("source", source);
        }
    }

    public static final class MemoryInfo implements JsonModel {
        public Long totalBytes;
        public Long availableBytes;
        public String type;
        /** Data rate in MT/s as reported by the firmware tables. */
        public Double speedMTps;
        public Integer moduleCount;
        public Integer slotCount;
        /** Installed modules, where the platform exposes the firmware tables (Windows); empty otherwise. */
        public List<MemoryModuleInfo> modules = new ArrayList<>();
        public String source;

        public Long usedBytes() {
            return totalBytes != null && availableBytes != null ? totalBytes - availableBytes : null;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("totalBytes", totalBytes)
                    .add("availableBytes", availableBytes)
                    .add("usedBytes", usedBytes())
                    .add("type", type)
                    .add("speedMTps", speedMTps)
                    .add("moduleCount", moduleCount)
                    .add("slotCount", slotCount)
                    .add("modules", list(modules))
                    .add("source", source);
        }
    }

    /** One installed memory module (SMBIOS type 17), as the .NET MemoryModuleInfo. */
    public static final class MemoryModuleInfo implements JsonModel {
        public final String slot;
        public final Long capacityBytes;
        public final String manufacturer;
        public final String partNumber;
        public final Double speedMTps;
        public final String type;
        public final String formFactor;

        public MemoryModuleInfo(String slot, Long capacityBytes, String manufacturer, String partNumber, Double speedMTps, String type,
                String formFactor) {
            this.slot = slot;
            this.capacityBytes = capacityBytes;
            this.manufacturer = manufacturer;
            this.partNumber = partNumber;
            this.speedMTps = speedMTps;
            this.type = type;
            this.formFactor = formFactor;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("slot", slot)
                    .add("capacityBytes", capacityBytes)
                    .add("manufacturer", manufacturer)
                    .add("partNumber", partNumber)
                    .add("speedMTps", speedMTps)
                    .add("type", type)
                    .add("formFactor", formFactor);
        }
    }

    public static final class StorageDeviceInfo implements JsonModel {
        public String model;
        public String vendor;
        public String deviceName;
        public Long capacityBytes;
        public StorageMediaType mediaType = StorageMediaType.Unknown;
        public String interfaceName;
        public Boolean isRemovable;
        public Double temperatureCelsius;
        public String smartStatus;
        public List<VolumeInfo> volumes = new ArrayList<>();
        public String source;

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("model", model)
                    .add("vendor", vendor)
                    .add("deviceName", deviceName)
                    .add("capacityBytes", capacityBytes)
                    .add("mediaType", mediaType)
                    .add("interface", interfaceName)
                    .add("isRemovable", isRemovable)
                    .add("temperatureCelsius", temperatureCelsius)
                    .add("smartStatus", smartStatus)
                    .add("volumes", list(volumes))
                    .add("source", source);
        }
    }

    public static final class VolumeInfo implements JsonModel {
        public final String mountPoint;
        public final String fileSystem;
        public final Long totalBytes;
        public final Long freeBytes;

        public VolumeInfo(String mountPoint, String fileSystem, Long totalBytes, Long freeBytes) {
            this.mountPoint = mountPoint;
            this.fileSystem = fileSystem;
            this.totalBytes = totalBytes;
            this.freeBytes = freeBytes;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj().add("mountPoint", mountPoint).add("fileSystem", fileSystem).add("totalBytes", totalBytes).add("freeBytes", freeBytes);
        }
    }

    public static final class SystemInfo implements JsonModel {
        public String osName;
        public String osVersion;
        public String kernelVersion;
        public String osArchitecture = "Unknown";
        public String processArchitecture = "Unknown";
        public String deviceManufacturer;
        public String deviceModel;
        public String motherboardVendor;
        public String motherboardModel;
        public String firmwareType;
        public String firmwareVendor;
        public String firmwareVersion;
        public String firmwareDate;
        /** Uptime in 100 ns ticks (TimeSpan), null when unknown. */
        public Long uptimeTicks;
        public String runtimeVersion;
        public String runtimeIdentifier;
        public Boolean isVirtualMachine;
        /** Never exported (privacy): the .NET app removes it from exports too. */
        public String hostName;

        /** Name and version of the operating system for display, without repeating a version the name contains. */
        public String osDescription() {
            String name = osName == null ? null : osName.trim();
            String version = osVersion == null ? null : osVersion.trim();
            if (name == null || name.isEmpty()) {
                return version == null || version.isEmpty() ? null : version;
            }
            return version == null || version.isEmpty() || name.toLowerCase(java.util.Locale.ROOT).contains(version.toLowerCase(java.util.Locale.ROOT))
                    ? name
                    : name + " " + version;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("osName", osName)
                    .add("osVersion", osVersion)
                    .add("kernelVersion", kernelVersion)
                    .add("osArchitecture", osArchitecture)
                    .add("processArchitecture", processArchitecture)
                    .add("deviceManufacturer", deviceManufacturer)
                    .add("deviceModel", deviceModel)
                    .add("motherboardVendor", motherboardVendor)
                    .add("motherboardModel", motherboardModel)
                    .add("firmwareType", firmwareType)
                    .add("firmwareVendor", firmwareVendor)
                    .add("firmwareVersion", firmwareVersion)
                    .add("firmwareDate", firmwareDate)
                    .add("uptime", uptimeTicks == null ? null : Json.formatTimeSpan(uptimeTicks))
                    .add("runtimeVersion", runtimeVersion)
                    .add("runtimeIdentifier", runtimeIdentifier)
                    .add("isVirtualMachine", isVirtualMachine)
                    .add("hostName", hostName);
        }
    }

    public static final class DisplayInfo implements JsonModel {
        public final String name;
        public final int width;
        public final int height;
        public final Double refreshRateHz;
        public final Double scaleFactor;
        public final boolean isPrimary;

        public DisplayInfo(String name, int width, int height, Double refreshRateHz, Double scaleFactor, boolean isPrimary) {
            this.name = name;
            this.width = width;
            this.height = height;
            this.refreshRateHz = refreshRateHz;
            this.scaleFactor = scaleFactor;
            this.isPrimary = isPrimary;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("name", name)
                    .add("width", width)
                    .add("height", height)
                    .add("refreshRateHz", refreshRateHz)
                    .add("scaleFactor", scaleFactor)
                    .add("isPrimary", isPrimary);
        }
    }

    public static final class BatteryInfo implements JsonModel {
        public Double chargePercent;
        public BatteryState state = BatteryState.Unknown;
        public Double powerDrawWatts;
        public Double designCapacityWh;
        public Double fullChargeCapacityWh;
        public Integer cycleCount;

        public Double healthPercent() {
            return designCapacityWh != null && designCapacityWh > 0 && fullChargeCapacityWh != null
                    ? fullChargeCapacityWh / designCapacityWh * 100
                    : null;
        }

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("chargePercent", chargePercent)
                    .add("state", state)
                    .add("powerDrawWatts", powerDrawWatts)
                    .add("designCapacityWh", designCapacityWh)
                    .add("fullChargeCapacityWh", fullChargeCapacityWh)
                    .add("cycleCount", cycleCount)
                    .add("healthPercent", healthPercent());
        }
    }

    public static final class PowerInfo implements JsonModel {
        public PowerSource source = PowerSource.Unknown;
        /** Power profile or CPU governor, as reported by the platform. */
        public String powerMode;
        public Boolean lowPowerMode;
        public OsThermalState thermalState = OsThermalState.Unknown;

        @Override
        public Json.Obj toJson() {
            return new Json.Obj()
                    .add("source", source)
                    .add("powerMode", powerMode)
                    .add("lowPowerMode", lowPowerMode)
                    .add("thermalState", thermalState);
        }
    }
}
