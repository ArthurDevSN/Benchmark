using System.Globalization;
using System.Runtime.Versioning;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Platform.Common;

namespace HardwareBenchmark.Platform.Linux;

/// <summary>Block devices (sysfs), mount table (/proc/self/mountinfo) and path → device resolution.</summary>
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("android")]
internal sealed class LinuxBlockDevices
{
    private static readonly string[] IgnoredPrefixes = ["loop", "ram", "zram", "fd", "sr", "nbd", "dm-", "md"];

    private readonly LinuxPaths _paths;

    public LinuxBlockDevices(LinuxPaths paths)
    {
        _paths = paths;
    }

    public sealed record Mount(int Major, int Minor, string MountPoint, string FileSystem, string Source);

    /// <summary>Whole-disk names under /sys/block that represent storage devices (no loop, RAM or mapper devices).</summary>
    public IReadOnlyList<string> DiskNames() =>
        _paths.Directories("/sys/block")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(IsPhysicalDiskName)
            .ToList();

    public static bool IsPhysicalDiskName(string name) => !IgnoredPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));

    public IReadOnlyList<Mount> Mounts()
    {
        var mounts = new List<Mount>();
        foreach (var line in TextFile.ReadLines(_paths["/proc/self/mountinfo"]))
        {
            // id parent major:minor root mountpoint options [optional...] - fstype source superoptions
            var separator = line.IndexOf(" - ", StringComparison.Ordinal);
            if (separator < 0)
            {
                continue;
            }

            var left = line[..separator].Split(' ');
            var right = line[(separator + 3)..].Split(' ');
            if (left.Length < 5 || right.Length < 2)
            {
                continue;
            }

            var numbers = left[2].Split(':');
            if (numbers.Length != 2
                || !int.TryParse(numbers[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major)
                || !int.TryParse(numbers[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minor))
            {
                continue;
            }

            mounts.Add(new Mount(major, minor, Unescape(left[4]), right[0], Unescape(right[1])));
        }

        return mounts;
    }

    public StorageDeviceInfo? Describe(string disk, IReadOnlyList<Mount> mounts)
    {
        var sys = $"/sys/block/{disk}";
        var sectors = TextFile.ReadLong(_paths[$"{sys}/size"]);
        if (sectors is null or 0)
        {
            return null;
        }

        var model = Clean(TextFile.Read(_paths[$"{sys}/device/model"]) ?? TextFile.Read(_paths[$"{sys}/device/name"]));
        var vendor = Clean(TextFile.Read(_paths[$"{sys}/device/vendor"]));
        var rotational = TextFile.ReadLong(_paths[$"{sys}/queue/rotational"]) == 1;
        var removable = TextFile.ReadLong(_paths[$"{sys}/removable"]) is { } r ? r == 1 : (bool?)null;
        var devicePath = _paths.ResolveLink($"{sys}/device") ?? string.Empty;
        var blockPath = _paths.ResolveLink(sys) ?? string.Empty;
        var isUsb = blockPath.Contains("/usb", StringComparison.Ordinal) || devicePath.Contains("/usb", StringComparison.Ordinal);
        var mmcType = TextFile.Read(_paths[$"{sys}/device/type"]);
        var isUfs = blockPath.Contains("ufs", StringComparison.OrdinalIgnoreCase);

        StorageMediaType media;
        string? bus;
        if (disk.StartsWith("nvme", StringComparison.Ordinal))
        {
            media = StorageMediaType.Nvme;
            bus = "NVMe (PCIe)";
        }
        else if (disk.StartsWith("mmcblk", StringComparison.Ordinal))
        {
            media = string.Equals(mmcType, "SD", StringComparison.OrdinalIgnoreCase) ? StorageMediaType.SdCard : StorageMediaType.Emmc;
            bus = media == StorageMediaType.SdCard ? "SD" : "eMMC";
        }
        else if (disk.StartsWith("vd", StringComparison.Ordinal) || disk.StartsWith("xvd", StringComparison.Ordinal))
        {
            media = StorageMediaType.Virtual;
            bus = disk.StartsWith('x') ? "Xen virtual block device" : "virtio-blk";
            vendor = TextFile.ParseHex(vendor) is { } pciVendor ? PciIds.VendorName(pciVendor) ?? vendor : vendor;
        }
        else if (isUfs)
        {
            media = StorageMediaType.Ufs;
            bus = "UFS";
        }
        else
        {
            media = rotational ? StorageMediaType.Hdd : StorageMediaType.Ssd;
            bus = isUsb ? "USB" : blockPath.Contains("/ata", StringComparison.Ordinal) ? "SATA" : "SCSI";
            if (IsVirtualDiskModel(vendor, model))
            {
                media = StorageMediaType.Virtual;
            }
        }

        var partitions = new HashSet<string>(StringComparer.Ordinal) { disk };
        foreach (var entry in _paths.Directories(sys, $"{disk}*"))
        {
            partitions.Add(Path.GetFileName(entry));
        }

        var volumes = new List<VolumeInfo>();
        foreach (var mount in mounts)
        {
            var source = mount.Source.StartsWith("/dev/", StringComparison.Ordinal) ? mount.Source[5..] : null;
            if (source is null || !partitions.Contains(source))
            {
                continue;
            }

            long? total = null;
            long? free = null;
            if (_paths.IsLiveSystem)
            {
                try
                {
                    var drive = new DriveInfo(mount.MountPoint);
                    total = drive.TotalSize;
                    free = drive.AvailableFreeSpace;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }
            }

            volumes.Add(new VolumeInfo(mount.MountPoint, mount.FileSystem, total, free));
        }

        return new StorageDeviceInfo
        {
            Model = model,
            Vendor = vendor,
            DeviceName = $"/dev/{disk}",
            CapacityBytes = sectors * 512,
            MediaType = media,
            Interface = bus,
            IsRemovable = removable,
            TemperatureCelsius = NvmeTemperature(disk),
            SmartStatus = null,
            Volumes = volumes,
            Source = "sysfs",
        };
    }

    /// <summary>Device that holds <paramref name="path"/>: longest mount point prefix → major:minor → sysfs → whole disk.</summary>
    public StorageDeviceInfo? Resolve(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var mounts = Mounts();
        var mount = mounts
            .Where(m => IsUnder(full, m.MountPoint))
            .OrderByDescending(m => m.MountPoint.Length)
            .FirstOrDefault();
        if (mount is null)
        {
            return null;
        }

        if (mount.FileSystem is "tmpfs" or "ramfs")
        {
            return new StorageDeviceInfo { Model = $"{mount.FileSystem} (RAM)", MediaType = StorageMediaType.Ram, Interface = "memory", Source = "mountinfo" };
        }

        if (mount.FileSystem is "nfs" or "nfs4" or "cifs" or "smb3" or "sshfs" or "fuse.sshfs" or "9p" or "virtiofs")
        {
            return new StorageDeviceInfo { Model = mount.Source, MediaType = StorageMediaType.Network, Interface = mount.FileSystem, Source = "mountinfo" };
        }

        var disk = DiskOf(mount);
        return disk is null ? null : Describe(disk, mounts);
    }

    private string? DiskOf(Mount mount)
    {
        string? node = null;
        if (mount.Major != 0)
        {
            node = _paths.ResolveLink(string.Create(CultureInfo.InvariantCulture, $"/sys/dev/block/{mount.Major}:{mount.Minor}"));
        }

        if (node is null && mount.Source.StartsWith("/dev/", StringComparison.Ordinal))
        {
            var name = Path.GetFileName(_paths.IsLiveSystem ? LinuxPaths.ResolveMapped(mount.Source) ?? mount.Source : mount.Source);
            node = _paths.ResolveLink($"/sys/class/block/{name}");
        }

        for (var depth = 0; node is not null && depth < 4; depth++)
        {
            var name = Path.GetFileName(node.TrimEnd('/'));
            if (File.Exists(Path.Combine(node, "partition")))
            {
                return Path.GetFileName(Path.GetDirectoryName(node.TrimEnd('/')));
            }

            var slaves = Path.Combine(node, "slaves");
            if (Directory.Exists(slaves) && Directory.GetFileSystemEntries(slaves) is { Length: > 0 } entries)
            {
                // Device mapper / RAID: report the first underlying device.
                node = LinuxPaths.ResolveMapped(entries.Order(StringComparer.Ordinal).First());
                continue;
            }

            return IsPhysicalDiskName(name) ? name : null;
        }

        return null;
    }

    private double? NvmeTemperature(string disk)
    {
        if (!disk.StartsWith("nvme", StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var hwmon in _paths.Directories($"/sys/block/{disk}/device", "hwmon*"))
        {
            if (TextFile.ReadLong(Path.Combine(hwmon, "temp1_input")) is { } milli)
            {
                return milli / 1000.0;
            }
        }

        return null;
    }

    private static bool IsVirtualDiskModel(string? vendor, string? model)
    {
        var text = $"{vendor} {model}";
        return text.Contains("QEMU", StringComparison.OrdinalIgnoreCase)
            || text.Contains("VMware", StringComparison.OrdinalIgnoreCase)
            || text.Contains("VBOX", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Virtual Disk", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Msft", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnder(string path, string mountPoint) =>
        mountPoint == "/" || path == mountPoint || path.StartsWith(mountPoint.TrimEnd('/') + "/", StringComparison.Ordinal);

    internal static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    /// <summary>mountinfo escapes spaces and tabs as octal sequences (\040).</summary>
    private static string Unescape(string value)
    {
        if (!value.Contains('\\', StringComparison.Ordinal))
        {
            return value;
        }

        var builder = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 3 < value.Length
                && int.TryParse(value.AsSpan(i + 1, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var octal))
            {
                builder.Append((char)Convert.ToInt32(octal.ToString(CultureInfo.InvariantCulture), 8));
                i += 3;
            }
            else
            {
                builder.Append(value[i]);
            }
        }

        return builder.ToString();
    }
}
