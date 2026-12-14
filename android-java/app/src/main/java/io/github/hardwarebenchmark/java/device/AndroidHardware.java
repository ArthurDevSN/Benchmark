package io.github.hardwarebenchmark.java.device;

import android.app.ActivityManager;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.hardware.display.DisplayManager;
import android.os.BatteryManager;
import android.os.Build;
import android.os.PowerManager;
import android.os.Process;
import android.system.Os;
import android.system.OsConstants;
import android.view.Display;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.DisplayInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.OsThermalState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerSource;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.SystemInfo;

import java.io.File;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Android hardware information, as the .NET Android app reads it: what the Linux reader finds in /proc and /sys
 * inside the app sandbox, completed with public Android APIs that need no permission (device and SoC names from
 * Build, battery, battery saver and thermal status, displays and memory). Values Android does not expose stay null.
 */
public final class AndroidHardware {
    /** Plausible battery power of a phone or tablet; outside this range the reading is not trusted. */
    private static final double MINIMUM_PLAUSIBLE_WATTS = 0.01;
    private static final double MAXIMUM_PLAUSIBLE_WATTS = 150;

    private final Context context;
    private final LinuxHardware linux;
    private final RuntimeDescription runtime;

    public AndroidHardware(Context context, RuntimeDescription runtime) {
        this.context = context.getApplicationContext();
        this.runtime = runtime;
        // The host name is never collected: the .NET apps remove it from exports by default, and the report hash excludes it.
        this.linux = new LinuxHardware(LinuxPaths.LIVE, new LinuxHardware.RuntimeIdentity(
                runtime.osArchitecture, runtime.processArchitecture, runtime.frameworkDescription, runtime.runtimeIdentifier, null));
    }

    public RuntimeDescription runtime() {
        return runtime;
    }

    public HardwareSnapshot capture() {
        HardwareSnapshot snapshot = linux.capture();
        if (Build.VERSION.SDK_INT < 29) {
            snapshot.diagnostics.add("Android reports its thermal status to apps from Android 10 (API 29): on this version the stress tests rely on temperature sensors only.");
        }
        snapshot.cpu = withSystemOnChip(snapshot.cpu);
        if (snapshot.memory.totalBytes == null) {
            snapshot.memory = readMemory();
        }
        snapshot.system = readSystem(snapshot.system);
        snapshot.displays = readDisplays();
        snapshot.battery = readBattery();
        snapshot.power = readPowerState();
        return snapshot;
    }

    public MemoryInfo readMemory() {
        MemoryInfo memory = linux.readMemory();
        ActivityManager manager = (ActivityManager) context.getSystemService(Context.ACTIVITY_SERVICE);
        if (memory.totalBytes != null || manager == null) {
            return memory;
        }
        ActivityManager.MemoryInfo info = new ActivityManager.MemoryInfo();
        manager.getMemoryInfo(info);
        MemoryInfo result = new MemoryInfo();
        result.totalBytes = info.totalMem > 0 ? info.totalMem : null;
        result.availableBytes = info.availMem > 0 ? info.availMem : null;
        result.source = "ActivityManager.MemoryInfo";
        return result;
    }

    public PowerInfo readPowerState() {
        Battery battery = Battery.read(context);
        PowerManager power = (PowerManager) context.getSystemService(Context.POWER_SERVICE);
        OsThermalState thermal = OsThermalState.Unknown;
        if (power != null && Build.VERSION.SDK_INT >= 29) {
            // Android's seven levels on the four of the model: light and moderate throttling keep the user experience
            // intact (fair); severe is where Android asks apps to reduce their load (serious); critical and above mean
            // the platform is already shedding load (critical).
            switch (power.getCurrentThermalStatus()) {
                case PowerManager.THERMAL_STATUS_NONE:
                    thermal = OsThermalState.Nominal;
                    break;
                case PowerManager.THERMAL_STATUS_LIGHT:
                case PowerManager.THERMAL_STATUS_MODERATE:
                    thermal = OsThermalState.Fair;
                    break;
                case PowerManager.THERMAL_STATUS_SEVERE:
                    thermal = OsThermalState.Serious;
                    break;
                case PowerManager.THERMAL_STATUS_CRITICAL:
                case PowerManager.THERMAL_STATUS_EMERGENCY:
                case PowerManager.THERMAL_STATUS_SHUTDOWN:
                    thermal = OsThermalState.Critical;
                    break;
                default:
                    break;
            }
        }
        PowerInfo linuxPower = linux.readPowerState();
        PowerInfo result = new PowerInfo();
        result.source = battery != null && battery.externalPower ? PowerSource.Ac
                : battery != null && battery.present ? PowerSource.Battery : linuxPower.source;
        result.powerMode = linuxPower.powerMode;
        result.lowPowerMode = power == null ? null : power.isPowerSaveMode();
        result.thermalState = thermal;
        return result;
    }

    public BatteryInfo readBattery() {
        Battery battery = Battery.read(context);
        if (battery == null || !battery.present) {
            return null;
        }
        BatteryInfo info = new BatteryInfo();
        info.chargePercent = battery.chargePercent;
        info.state = battery.state;
        info.powerDrawWatts = battery.powerWatts;
        info.cycleCount = battery.cycleCount;
        return info;
    }

    /** Battery temperature in °C from the sticky broadcast, or null. */
    public Double batteryTemperatureCelsius() {
        Battery battery = Battery.read(context);
        return battery == null ? null : battery.temperatureCelsius;
    }

    public StorageDeviceInfo resolveStorageDevice(String path) {
        return linux.resolveStorageDevice(path);
    }

    public CacheSizes readCacheSizes() {
        return linux.readCacheSizes();
    }

    /**
     * What the tests need to know about this phone: the processors the .NET runtime would use, the memory the
     * system reports as available, the caches, the Java heap limit (largeHeap) and the page size.
     */
    public EngineEnvironment detectEnvironment() {
        MemoryInfo memory = readMemory();
        long pageSize = 4096;
        try {
            pageSize = Os.sysconf(OsConstants._SC_PAGESIZE);
        } catch (RuntimeException ignored) {
            // keep the common page size
        }
        CacheSizes caches;
        try {
            caches = readCacheSizes();
        } catch (RuntimeException ex) {
            caches = CacheSizes.UNKNOWN;
        }
        return new EngineEnvironment(true, linux.logicalProcessors(), memory.totalBytes == null ? 0 : memory.totalBytes,
                memory.availableBytes, caches, Runtime.getRuntime().maxMemory(), context.getFilesDir(), pageSize > 0 ? pageSize : 4096);
    }

    private SystemInfo readSystem(SystemInfo linuxSystem) {
        String hardware = known(Build.HARDWARE);
        SystemInfo system = new SystemInfo();
        system.osName = "Android";
        system.osVersion = Build.VERSION.RELEASE + " (API " + Build.VERSION.SDK_INT + ")";
        system.kernelVersion = linuxSystem.kernelVersion;
        system.osArchitecture = linuxSystem.osArchitecture;
        system.processArchitecture = linuxSystem.processArchitecture;
        system.deviceManufacturer = firstNonNull(known(Build.MANUFACTURER), linuxSystem.deviceManufacturer);
        system.deviceModel = firstNonNull(known(Build.MODEL), linuxSystem.deviceModel);
        system.motherboardVendor = linuxSystem.motherboardVendor;
        system.motherboardModel = firstNonNull(known(Build.BOARD), linuxSystem.motherboardModel);
        system.firmwareType = linuxSystem.firmwareType;
        system.firmwareVendor = linuxSystem.firmwareVendor;
        system.firmwareVersion = firstNonNull(known(Build.BOOTLOADER), linuxSystem.firmwareVersion);
        system.firmwareDate = linuxSystem.firmwareDate;
        system.uptimeTicks = linuxSystem.uptimeTicks;
        system.runtimeVersion = linuxSystem.runtimeVersion;
        system.runtimeIdentifier = linuxSystem.runtimeIdentifier;
        // "ranchu" and "goldfish" are the virtual boards of the Android emulator.
        system.isVirtualMachine = "ranchu".equals(hardware) || "goldfish".equals(hardware) ? Boolean.TRUE : linuxSystem.isVirtualMachine;
        system.hostName = linuxSystem.hostName;
        return system;
    }

    /** Adds the system-on-chip name that Android 12+ reports when the kernel files did not name it. */
    private static CpuInfo withSystemOnChip(CpuInfo cpu) {
        if (Build.VERSION.SDK_INT < 31) {
            return cpu;
        }
        String soc = known(Build.SOC_MODEL);
        if (soc == null || (cpu.model != null && cpu.model.toLowerCase(Locale.ROOT).contains(soc.toLowerCase(Locale.ROOT)))) {
            return cpu;
        }
        String maker = known(Build.SOC_MANUFACTURER);
        String name = maker != null ? maker + " " + soc : soc;
        cpu.model = cpu.model == null ? name : name + " (" + cpu.model + ")";
        cpu.source = cpu.source == null ? "Build.SOC_MODEL" : cpu.source + "; Build.SOC_MODEL";
        return cpu;
    }

    private List<DisplayInfo> readDisplays() {
        List<DisplayInfo> displays = new ArrayList<>();
        DisplayManager manager = (DisplayManager) context.getSystemService(Context.DISPLAY_SERVICE);
        if (manager == null) {
            return displays;
        }
        float density = context.getResources().getDisplayMetrics().density;
        for (Display display : manager.getDisplays()) {
            Display.Mode mode = display.getMode();
            if (mode == null) {
                continue;
            }
            boolean primary = display.getDisplayId() == Display.DEFAULT_DISPLAY;
            double refresh = mode.getRefreshRate();
            displays.add(new DisplayInfo(display.getName(), mode.getPhysicalWidth(), mode.getPhysicalHeight(),
                    refresh > 0 ? roundTo2(refresh) : null, primary && density > 0 ? (double) density : null, primary));
        }
        return displays;
    }

    /** Math.Round(value, 2) of .NET: banker's rounding of the value scaled by 100. */
    static double roundTo2(double value) {
        return Math.rint(value * 100) / 100;
    }

    /** Build fields hold "unknown" when the device maker left them empty. */
    static String known(String value) {
        if (value == null || TextFile.trim(value).isEmpty() || value.equalsIgnoreCase(Build.UNKNOWN)) {
            return null;
        }
        return TextFile.trim(value);
    }

    private static String firstNonNull(String first, String second) {
        return first != null ? first : second;
    }


    /** OS architecture in .NET's names (Arm64, Arm, X64, X86) from the kernel's machine name. */
    public static String osArchitecture() {
        String machine;
        try {
            machine = Os.uname().machine;
        } catch (RuntimeException ex) {
            machine = null;
        }
        if (machine != null) {
            machine = machine.toLowerCase(Locale.ROOT);
            if (machine.equals("aarch64") || machine.equals("arm64") || machine.startsWith("armv8") && Build.SUPPORTED_64_BIT_ABIS.length > 0) {
                return "Arm64";
            }
            if (machine.equals("x86_64") || machine.equals("amd64")) {
                return "X64";
            }
            if (machine.startsWith("arm")) {
                return "Arm";
            }
            if (machine.matches("i[3-6]86") || machine.equals("x86")) {
                return "X86";
            }
        }
        return processArchitecture();
    }

    /** Architecture of this process (a 32-bit build runs as Arm on a 64-bit phone). */
    public static String processArchitecture() {
        String arch = System.getProperty("os.arch", "").toLowerCase(Locale.ROOT);
        boolean is64 = Process.is64Bit();
        if (arch.contains("x86") || arch.contains("amd64") || arch.matches("i[3-6]86")) {
            return is64 ? "X64" : "X86";
        }
        if (arch.contains("aarch64") || arch.contains("arm")) {
            return is64 ? "Arm64" : "Arm";
        }
        return is64 ? "Arm64" : "Unknown";
    }

    /** Battery state from the sticky ACTION_BATTERY_CHANGED broadcast (reading it registers no receiver). */
    static final class Battery {
        final boolean present;
        final Double chargePercent;
        final BatteryState state;
        final boolean externalPower;
        final Double temperatureCelsius;
        final Double powerWatts;
        final Integer cycleCount;

        private Battery(boolean present, Double chargePercent, BatteryState state, boolean externalPower, Double temperatureCelsius,
                Double powerWatts, Integer cycleCount) {
            this.present = present;
            this.chargePercent = chargePercent;
            this.state = state;
            this.externalPower = externalPower;
            this.temperatureCelsius = temperatureCelsius;
            this.powerWatts = powerWatts;
            this.cycleCount = cycleCount;
        }

        static Battery read(Context context) {
            Intent intent;
            try {
                intent = context.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
            } catch (RuntimeException ex) {
                return null;
            }
            if (intent == null) {
                return null;
            }
            int level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
            int scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, -1);
            int status = intent.getIntExtra(BatteryManager.EXTRA_STATUS, -1);
            int plugged = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, -1);
            int tenthsCelsius = intent.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, Integer.MIN_VALUE);
            int millivolts = intent.getIntExtra(BatteryManager.EXTRA_VOLTAGE, -1);
            Integer cycles = null;
            if (Build.VERSION.SDK_INT >= 34) {
                int count = intent.getIntExtra(BatteryManager.EXTRA_CYCLE_COUNT, -1);
                cycles = count > 0 ? count : null;
            }
            Double percent = level >= 0 && scale > 0 ? Math.min(100, Math.max(0, level * 100.0 / scale)) : null;
            BatteryState state;
            switch (status) {
                case BatteryManager.BATTERY_STATUS_CHARGING:
                    state = BatteryState.Charging;
                    break;
                case BatteryManager.BATTERY_STATUS_DISCHARGING:
                    state = BatteryState.Discharging;
                    break;
                case BatteryManager.BATTERY_STATUS_FULL:
                    state = BatteryState.Full;
                    break;
                case BatteryManager.BATTERY_STATUS_NOT_CHARGING:
                    state = BatteryState.NotCharging;
                    break;
                default:
                    state = BatteryState.Unknown;
                    break;
            }
            return new Battery(intent.getBooleanExtra(BatteryManager.EXTRA_PRESENT, true), percent, state, plugged > 0,
                    tenthsCelsius > -400 && tenthsCelsius < 1500 ? tenthsCelsius / 10.0 : null, power(context, millivolts), cycles);
        }

        /**
         * Instantaneous battery power from BATTERY_PROPERTY_CURRENT_NOW (microamperes) and the voltage. Devices
         * disagree on the sign of the current, and a few report milliamperes: the magnitude is used, and a value
         * outside the plausible range is reported as unavailable instead of being rescaled by guesswork.
         */
        private static Double power(Context context, int millivolts) {
            BatteryManager manager = (BatteryManager) context.getSystemService(Context.BATTERY_SERVICE);
            if (millivolts <= 0 || manager == null) {
                return null;
            }
            long microamperes = manager.getLongProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW);
            if (microamperes == 0 || microamperes == Long.MIN_VALUE) {
                return null;
            }
            double watts = Math.abs(microamperes) / 1e6 * (millivolts / 1e3);
            return watts >= MINIMUM_PLAUSIBLE_WATTS && watts <= MAXIMUM_PLAUSIBLE_WATTS ? watts : null;
        }
    }

    /** Storage directory of the app (internal storage, no permission needed). */
    public File storageDirectory() {
        return context.getFilesDir();
    }
}
