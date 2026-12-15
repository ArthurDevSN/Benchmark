package io.github.hardwarebenchmark.java.device;

import io.github.hardwarebenchmark.java.report.Json;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/**
 * Privacy preserving identity of a device: a SHA-256 fingerprint of stable hardware characteristics (no serial
 * numbers, MAC addresses or host names). Built exactly like the .NET DeviceIdentityFactory, so that the runs of
 * this app and of the .NET app on the same phone carry the same fingerprint.
 */
public final class DeviceIdentity {
    public final String fingerprint;
    public final String name;
    public final String platform;
    public final String architecture;

    public DeviceIdentity(String fingerprint, String name, String platform, String architecture) {
        this.fingerprint = fingerprint;
        this.name = name;
        this.platform = platform;
        this.architecture = architecture;
    }

    public static DeviceIdentity create(HardwareSnapshot hardware) {
        HardwareSnapshot.CpuInfo cpu = hardware.cpu;
        HardwareSnapshot.SystemInfo system = hardware.system;
        String memoryGiB = hardware.memory.totalBytes == null ? "?" : Long.toString((long) Math.rint(hardware.memory.totalBytes / (double) (1L << 30)));
        List<String> gpuNames = new ArrayList<>();
        for (HardwareSnapshot.GpuInfo gpu : hardware.gpus) {
            gpuNames.add(gpu.name == null ? "?" : gpu.name);
        }
        Collections.sort(gpuNames);
        String canonical = String.join("\n",
                "hb-device/1",
                orUnknown(cpu.vendor),
                orUnknown(cpu.model),
                orUnknown(cpu.identification),
                cpu.architecture,
                Integer.toString(cpu.logicalProcessors),
                cpu.physicalCores == null ? "?" : Integer.toString(cpu.physicalCores),
                orUnknown(system.deviceManufacturer),
                orUnknown(system.deviceModel),
                orUnknown(system.motherboardVendor),
                orUnknown(system.motherboardModel),
                memoryGiB,
                String.join("|", gpuNames),
                system.osArchitecture);
        byte[] hash = sha256(canonical.getBytes(StandardCharsets.UTF_8));
        StringBuilder hex = new StringBuilder(32);
        for (int i = 0; i < 16; i++) {
            hex.append(String.format(Locale.ROOT, "%02x", hash[i]));
        }
        return new DeviceIdentity(hex.toString(), defaultName(hardware), system.osName == null ? "Unknown" : system.osName, cpu.architecture);
    }

    /** "Manufacturer Model" when a real model is reported, otherwise the CPU model. Never the host name. */
    public static String defaultName(HardwareSnapshot hardware) {
        String manufacturer = hardware.system.deviceManufacturer == null ? null : TextFile.trim(hardware.system.deviceManufacturer);
        String model = hardware.system.deviceModel == null ? null : TextFile.trim(hardware.system.deviceModel);
        if (model != null && !model.isEmpty()) {
            return manufacturer != null && !manufacturer.isEmpty() && !model.toLowerCase(Locale.ROOT).startsWith(manufacturer.toLowerCase(Locale.ROOT))
                    ? manufacturer + " " + model
                    : model;
        }
        String cpu = hardware.cpu.model == null ? null : TextFile.trim(hardware.cpu.model);
        return cpu != null && !cpu.isEmpty() ? cpu : "Unknown device";
    }

    public Json.Obj toJson() {
        return new Json.Obj().add("fingerprint", fingerprint).add("name", name).add("platform", platform).add("architecture", architecture);
    }

    private static String orUnknown(String value) {
        return value == null ? "?" : value;
    }

    static byte[] sha256(byte[] data) {
        try {
            return MessageDigest.getInstance("SHA-256").digest(data);
        } catch (NoSuchAlgorithmException ex) {
            throw new IllegalStateException("SHA-256 is not available.", ex);
        }
    }
}
