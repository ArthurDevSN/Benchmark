package io.github.hardwarebenchmark.java.device;

import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageMediaType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.VolumeInfo;

import java.io.File;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Block devices (sysfs), mount table (/proc/self/mountinfo) and path to device resolution, as in the .NET app. */
final class LinuxBlockDevices {
    private static final String[] IGNORED_PREFIXES = {"loop", "ram", "zram", "fd", "sr", "nbd", "dm-", "md"};

    private final LinuxPaths paths;

    LinuxBlockDevices(LinuxPaths paths) {
        this.paths = paths;
    }

    static final class Mount {
        final int major;
        final int minor;
        final String mountPoint;
        final String fileSystem;
        final String source;

        Mount(int major, int minor, String mountPoint, String fileSystem, String source) {
            this.major = major;
            this.minor = minor;
            this.mountPoint = mountPoint;
            this.fileSystem = fileSystem;
            this.source = source;
        }
    }

    /** Whole-disk names under /sys/block that represent storage devices (no loop, RAM or mapper devices). */
    List<String> diskNames() {
        List<String> names = new ArrayList<>();
        for (File entry : paths.directories("/sys/block")) {
            if (isPhysicalDiskName(entry.getName())) {
                names.add(entry.getName());
            }
        }
        return names;
    }

    static boolean isPhysicalDiskName(String name) {
        for (String prefix : IGNORED_PREFIXES) {
            if (name.startsWith(prefix)) {
                return false;
            }
        }
        return true;
    }

    List<Mount> mounts() {
        List<Mount> mounts = new ArrayList<>();
        for (String line : TextFile.readLines(paths.get("/proc/self/mountinfo"))) {
            // id parent major:minor root mountpoint options [optional...] - fstype source superoptions
            int separator = line.indexOf(" - ");
            if (separator < 0) {
                continue;
            }
            String[] left = line.substring(0, separator).split(" ", -1);
            String[] right = line.substring(separator + 3).split(" ", -1);
            if (left.length < 5 || right.length < 2) {
                continue;
            }
            String[] numbers = left[2].split(":", -1);
            Integer major = numbers.length == 2 ? TextFile.parseInt(numbers[0]) : null;
            Integer minor = numbers.length == 2 ? TextFile.parseInt(numbers[1]) : null;
            if (major == null || minor == null) {
                continue;
            }
            mounts.add(new Mount(major, minor, unescape(left[4]), right[0], unescape(right[1])));
        }
        return mounts;
    }

    // The volume's free space, as .NET reports it (getUsableSpace): not what could be freed by clearing caches.
    StorageDeviceInfo describe(String disk, List<Mount> mounts) {
        String sys = "/sys/block/" + disk;
        Long sectors = TextFile.readLong(paths.get(sys + "/size"));
        if (sectors == null || sectors == 0) {
            return null;
        }
        String modelText = TextFile.read(paths.get(sys + "/device/model"));
        String model = clean(modelText != null ? modelText : TextFile.read(paths.get(sys + "/device/name")));
        String vendor = clean(TextFile.read(paths.get(sys + "/device/vendor")));
        Long rotationalFlag = TextFile.readLong(paths.get(sys + "/queue/rotational"));
        boolean rotational = rotationalFlag != null && rotationalFlag == 1;
        Long removableFlag = TextFile.readLong(paths.get(sys + "/removable"));
        Boolean removable = removableFlag == null ? null : removableFlag == 1;
        String devicePath = orEmpty(paths.resolveLink(sys + "/device"));
        String blockPath = orEmpty(paths.resolveLink(sys));
        boolean isUsb = blockPath.contains("/usb") || devicePath.contains("/usb");
        String mmcType = TextFile.read(paths.get(sys + "/device/type"));
        boolean isUfs = TextFile.containsIgnoreCase(blockPath, "ufs");

        StorageMediaType media;
        String bus;
        if (disk.startsWith("nvme")) {
            media = StorageMediaType.Nvme;
            bus = "NVMe (PCIe)";
        } else if (disk.startsWith("mmcblk")) {
            media = "SD".equalsIgnoreCase(mmcType) ? StorageMediaType.SdCard : StorageMediaType.Emmc;
            bus = media == StorageMediaType.SdCard ? "SD" : "eMMC";
        } else if (disk.startsWith("vd") || disk.startsWith("xvd")) {
            media = StorageMediaType.Virtual;
            bus = disk.startsWith("x") ? "Xen virtual block device" : "virtio-blk";
            Integer pciVendor = TextFile.parseHex(vendor);
            if (pciVendor != null) {
                String name = LinuxGpus.vendorName(pciVendor);
                vendor = name != null ? name : vendor;
            }
        } else if (isUfs) {
            media = StorageMediaType.Ufs;
            bus = "UFS";
        } else {
            media = rotational ? StorageMediaType.Hdd : StorageMediaType.Ssd;
            bus = isUsb ? "USB" : blockPath.contains("/ata") ? "SATA" : "SCSI";
            if (isVirtualDiskModel(vendor, model)) {
                media = StorageMediaType.Virtual;
            }
        }

        Set<String> partitions = new HashSet<>();
        partitions.add(disk);
        for (File entry : paths.directories(sys, disk + "*")) {
            partitions.add(entry.getName());
        }

        List<VolumeInfo> volumes = new ArrayList<>();
        for (Mount mount : mounts) {
            String source = mount.source.startsWith("/dev/") ? mount.source.substring(5) : null;
            if (source == null || !partitions.contains(source)) {
                continue;
            }
            Long total = null;
            Long free = null;
            if (paths.isLiveSystem()) {
                try {
                    File point = new File(mount.mountPoint);
                    long totalSpace = point.getTotalSpace();
                    if (totalSpace > 0) {
                        total = totalSpace;
                        //noinspection UsableSpace
                        free = point.getUsableSpace();
                    }
                } catch (SecurityException ignored) {
                    // not readable from the app sandbox
                }
            }
            volumes.add(new VolumeInfo(mount.mountPoint, mount.fileSystem, total, free));
        }

        StorageDeviceInfo info = new StorageDeviceInfo();
        info.model = model;
        info.vendor = vendor;
        info.deviceName = "/dev/" + disk;
        info.capacityBytes = sectors * 512;
        info.mediaType = media;
        info.interfaceName = bus;
        info.isRemovable = removable;
        info.temperatureCelsius = nvmeTemperature(disk);
        info.volumes = volumes;
        info.source = "sysfs";
        return info;
    }

    /** Device that holds the path: longest mount point prefix, then major:minor, sysfs and the whole disk. */
    StorageDeviceInfo resolve(String path) {
        String full;
        try {
            full = normalize(new File(path).getAbsolutePath());
        } catch (SecurityException ex) {
            return null;
        }
        List<Mount> mounts = mounts();
        Mount mount = null;
        for (Mount candidate : mounts) {
            // Longest mount point wins; on equal lengths the first one listed (stable ordering).
            if (isUnder(full, candidate.mountPoint) && (mount == null || candidate.mountPoint.length() > mount.mountPoint.length())) {
                mount = candidate;
            }
        }
        if (mount == null) {
            return null;
        }
        if (mount.fileSystem.equals("tmpfs") || mount.fileSystem.equals("ramfs")) {
            StorageDeviceInfo ram = new StorageDeviceInfo();
            ram.model = mount.fileSystem + " (RAM)";
            ram.mediaType = StorageMediaType.Ram;
            ram.interfaceName = "memory";
            ram.source = "mountinfo";
            return ram;
        }
        switch (mount.fileSystem) {
            case "nfs":
            case "nfs4":
            case "cifs":
            case "smb3":
            case "sshfs":
            case "fuse.sshfs":
            case "9p":
            case "virtiofs":
                StorageDeviceInfo network = new StorageDeviceInfo();
                network.model = mount.source;
                network.mediaType = StorageMediaType.Network;
                network.interfaceName = mount.fileSystem;
                network.source = "mountinfo";
                return network;
            default:
                break;
        }
        String disk = diskOf(mount);
        return disk == null ? null : describe(disk, mounts);
    }

    private String diskOf(Mount mount) {
        String node = null;
        if (mount.major != 0) {
            node = paths.resolveLink("/sys/dev/block/" + mount.major + ":" + mount.minor);
        }
        if (node == null && mount.source.startsWith("/dev/")) {
            String device = paths.isLiveSystem() ? LinuxPaths.resolveMapped(new File(mount.source)) : null;
            String name = LinuxPaths.fileName(device != null ? device : mount.source);
            node = paths.resolveLink("/sys/class/block/" + name);
        }
        for (int depth = 0; node != null && depth < 4; depth++) {
            String name = LinuxPaths.fileName(node);
            File nodeDirectory = new File(node);
            if (new File(nodeDirectory, "partition").isFile()) {
                File parent = nodeDirectory.getParentFile();
                return parent == null ? null : parent.getName();
            }
            File slaves = new File(nodeDirectory, "slaves");
            List<File> entries = LinuxPaths.entries(slaves, "*");
            if (slaves.isDirectory() && !entries.isEmpty()) {
                // Device mapper / RAID: report the first underlying device.
                node = LinuxPaths.resolveMapped(entries.get(0));
                continue;
            }
            return isPhysicalDiskName(name) ? name : null;
        }
        return null;
    }

    private Double nvmeTemperature(String disk) {
        if (!disk.startsWith("nvme")) {
            return null;
        }
        for (File hwmon : paths.directories("/sys/block/" + disk + "/device", "hwmon*")) {
            Long milli = TextFile.readLong(new File(hwmon, "temp1_input"));
            if (milli != null) {
                return milli / 1000.0;
            }
        }
        return null;
    }

    private static boolean isVirtualDiskModel(String vendor, String model) {
        String text = (vendor == null ? "" : vendor) + " " + (model == null ? "" : model);
        return TextFile.containsIgnoreCase(text, "QEMU") || TextFile.containsIgnoreCase(text, "VMware") || TextFile.containsIgnoreCase(text, "VBOX")
                || TextFile.containsIgnoreCase(text, "Virtual Disk") || TextFile.containsIgnoreCase(text, "Msft");
    }

    private static boolean isUnder(String path, String mountPoint) {
        if (mountPoint.equals("/") || path.equals(mountPoint)) {
            return true;
        }
        String prefix = mountPoint;
        while (prefix.endsWith("/")) {
            prefix = prefix.substring(0, prefix.length() - 1);
        }
        return path.startsWith(prefix + "/");
    }

    /** Path.GetFullPath on an absolute path: "." and ".." removed, symbolic links kept (unlike getCanonicalPath). */
    static String normalize(String absolute) {
        List<String> parts = new ArrayList<>();
        for (String part : absolute.split("/")) {
            if (part.isEmpty() || part.equals(".")) {
                continue;
            }
            if (part.equals("..")) {
                if (!parts.isEmpty()) {
                    parts.remove(parts.size() - 1);
                }
                continue;
            }
            parts.add(part);
        }
        StringBuilder builder = new StringBuilder();
        for (String part : parts) {
            builder.append('/').append(part);
        }
        String result = builder.length() == 0 ? "/" : builder.toString();
        return absolute.endsWith("/") && !result.equals("/") ? result + "/" : result;
    }

    static String clean(String value) {
        if (value == null || TextFile.trim(value).isEmpty()) {
            return null;
        }
        return TextFile.trim(value);
    }

    private static String orEmpty(String value) {
        return value == null ? "" : value;
    }

    /** mountinfo escapes spaces and tabs as octal sequences (\040). */
    static String unescape(String value) {
        if (value.indexOf('\\') < 0) {
            return value;
        }
        StringBuilder builder = new StringBuilder(value.length());
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            if (c == '\\' && i + 3 < value.length() && isOctal(value.charAt(i + 1)) && isOctal(value.charAt(i + 2)) && isOctal(value.charAt(i + 3))) {
                builder.append((char) Integer.parseInt(value.substring(i + 1, i + 4), 8));
                i += 3;
            } else {
                builder.append(c);
            }
        }
        return builder.toString();
    }

    private static boolean isOctal(char c) {
        return c >= '0' && c <= '7';
    }
}
