namespace HardwareBenchmark.Platform.Linux;

/// <summary>
/// Resolves /proc and /sys paths against a root directory. The default root is "/"; automated tests use fixture
/// trees that mirror the kernel interfaces of real machines.
/// </summary>
public sealed class LinuxPaths
{
    public LinuxPaths(string root = "/")
    {
        Root = string.IsNullOrEmpty(root) ? "/" : root;
    }

    public string Root { get; }

    public bool IsLiveSystem => Root == "/";

    /// <summary>Maps an absolute kernel path ("/proc/cpuinfo") into the root.</summary>
    public string this[string absolutePath] => IsLiveSystem ? absolutePath : Path.Combine(Root, absolutePath.TrimStart('/'));

    /// <summary>Resolves a sysfs symbolic link to the full path of its final target (the path itself when it is not a link).</summary>
    public string? ResolveLink(string absolutePath) => ResolveMapped(this[absolutePath]);

    /// <summary>Same as <see cref="ResolveLink"/> for a path that is already inside the root.</summary>
    public static string? ResolveMapped(string path)
    {
        try
        {
            var isDirectory = Directory.Exists(path);
            if (!isDirectory && !File.Exists(path))
            {
                return null;
            }

            var target = isDirectory
                ? Directory.ResolveLinkTarget(path, returnFinalTarget: true)
                : File.ResolveLinkTarget(path, returnFinalTarget: true);
            return target?.FullName ?? Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Name of the final component of a link target (for example the driver behind device/driver).</summary>
    public string? LinkName(string absolutePath)
    {
        var target = ResolveLink(absolutePath);
        return target is null ? null : Path.GetFileName(target.TrimEnd('/'));
    }

    public IEnumerable<string> Directories(string absolutePath, string pattern = "*")
    {
        var path = this[absolutePath];
        try
        {
            return Directory.Exists(path) ? Directory.GetFileSystemEntries(path, pattern).Order(StringComparer.Ordinal).ToArray() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
